using System.Text;
using System.Text.Json;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>What one instrumented run did: the lines of the file it ran, in order, and the error it stopped with.</summary>
public sealed record Trace(IReadOnlyList<int> Lines, bool Cut, string? Error, string? Message, int? ErrorLine, IReadOnlyDictionary<string, string> Values)
{
    /// <summary>
    /// What the variables held each time one watched line was reached, in the order the run reached it.
    /// </summary>
    /// <remarks>
    /// Recorded during the run rather than worked out afterwards, so every value here is one the program actually
    /// held. Empty unless a line was asked about.
    /// </remarks>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> Watched { get; init; } = [];

    /// <summary>Whether the watched line was reached more times than were kept.</summary>
    public bool WatchedCut { get; init; }

    /// <summary>Whether the run ended at a call to sys.exit or exit, rather than at its end or with an error.</summary>
    public bool Exited { get; init; }

    /// <summary>
    /// For each variable of the frame that stopped with the error - the followed names, and every other one that held a value
    /// - the last changes to what it held, oldest first, up to the moment it stopped: given another value, or a list,
    /// dictionary or set that grew or shrank. Empty unless names were followed.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ValueChange>> Followed { get; init; } = new Dictionary<string, IReadOnlyList<ValueChange>>();

    /// <summary>How many times each line of the file ran, over the whole run, when names were followed.</summary>
    public IReadOnlyDictionary<int, int> TimesRun { get; init; } = new Dictionary<int, int>();

    /// <summary>The last calls to the file's own functions that gave back None, oldest first, when names were followed.</summary>
    public IReadOnlyList<NoneReturned> GaveNone { get; init; } = [];

    /// <summary>
    /// For each line asked about - an if, elif or while around the line it stopped on - what the variables of the call that
    /// stopped held the last time that call reached the line, as it was reached, before the line ran. A line that call did not
    /// reach is not here.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyDictionary<string, string>> Decided { get; init; } = new Dictionary<int, IReadOnlyDictionary<string, string>>();

    /// <summary>
    /// For a function called on its own, each parameter it needs that it was not given, and what the run gave it instead:
    /// what the first of the program's own calls to the function that passes it a value written out passes it, or else 0.
    /// </summary>
    public IReadOnlyList<FilledParameter> Filled { get; init; } = [];

    /// <summary>For a run that asked which functions can give back None: each, with the lines it gives back None on.</summary>
    public IReadOnlyList<GivesNone> GiversOfNone { get; init; } = [];

    /// <summary>
    /// For a run with one function's value made None: the call that was, or null when none of its calls gave back anything
    /// but None.
    /// </summary>
    public ForcedNone? Forced { get; init; }
}

/// <summary>A top-level function of the file, or a method of a class there, whose own returns give back a value and also None.</summary>
/// <param name="Function">The function's name, or the class's and the method's: Team.find.</param>
/// <param name="Lines">The lines of its returns that give back None - return None, or a return alone.</param>
public sealed record GivesNone(string Function, IReadOnlyList<int> Lines);

/// <summary>The call whose value a run made None.</summary>
/// <param name="CalledOn">The line of the file it was called from, or null when it was called from elsewhere.</param>
/// <param name="Gave">What it gave back, which was made None, as Python writes it, cut to 60 characters.</param>
public sealed record ForcedNone(int? CalledOn, string Gave);

/// <summary>A parameter a function called on its own was not given, and what the run gave it instead.</summary>
/// <param name="Name">The parameter's name.</param>
/// <param name="Value">What it was given, as Python writes it, cut to 60 characters.</param>
/// <param name="CalledOn">The line of the program's own call the value came from, or null when no call passes it as a value and it was given 0.</param>
public sealed record FilledParameter(string Name, string Value, int? CalledOn);

/// <summary>One change to what a followed name held.</summary>
/// <param name="Line">The line that ran just before the change was seen - the one that made it - or null when the name already held it as its frame began: a parameter.</param>
/// <param name="Value">What it held after the change, as Python writes it, cut to 60 characters.</param>
/// <param name="CalledFrom">For a parameter, the line of the file the call was made from, when it was made from the file.</param>
public sealed record ValueChange(int? Line, string Value, int? CalledFrom);

/// <summary>One call to a function of the file that gave back None, other than by stopping with an error.</summary>
/// <param name="Function">The function's name.</param>
/// <param name="Line">The line the call ended on: its return, or the last line it ran when it reached its end.</param>
/// <param name="CalledFrom">The line of the file the call was made from, or null when it was called from elsewhere.</param>
/// <param name="Given">What each of its parameters held as the call began.</param>
/// <param name="TimesRun">How many times each line ran during that call.</param>
public sealed record NoneReturned(string Function, int Line, int? CalledFrom, IReadOnlyDictionary<string, string> Given, IReadOnlyDictionary<int, int> TimesRun);

/// <summary>
/// Dynamic instrumentation for Python: runs the program, or one of its functions, under sys.settrace and records every
/// line of the file it runs, and - if it stops with an error - the error, the line and the values of that frame's
/// variables. Calling one function loads only the file's definitions, imports and constants, so its top-level code
/// does not run.
/// </summary>
public static class PythonProbe
{
    private const int MostLines = 5000;

    /// <summary>How many visits to a watched line are kept. A loop over a large list is common and a table of it is not readable.</summary>
    private const int MostStates = 200;

    private const string Script = """
        import ast, collections, inspect, json, os, runpy, sys, threading, types
        out, target, mode = sys.argv[1], os.path.abspath(sys.argv[2]), sys.argv[3]
        wanted = os.path.normcase(target)
        lines, state = [], {"cut": False, "watchcut": False}
        most = int(os.environ.get("FIXFINDER_MOST_LINES", "5000"))
        watch = int(os.environ.get("FIXFINDER_WATCH", "0"))
        moststates = int(os.environ.get("FIXFINDER_MOST_STATES", "200"))
        watched = []
        def note(line):
            if len(lines) < most:
                lines.append(line)
            else:
                state["cut"] = True
        missing = object()
        follow = [name for name in os.environ.get("FIXFINDER_FOLLOW", "").split(",") if name]
        follow_scope = os.environ.get("FIXFINDER_FOLLOW_IN", "<module>")
        follow_line = int(os.environ.get("FIXFINDER_FOLLOW_LINE", "0"))
        decisions = {int(line) for line in os.environ.get("FIXFINDER_DECISIONS", "").split(",") if line}
        decided, decided_when_raised, decided_at_error = {}, {}, {}
        times_run = collections.Counter()
        held, changes, previous_line, times_run_in_call, started_with, unwinding = {}, {}, {}, {}, {}, set()
        gave_none = collections.deque(maxlen=50)
        followed_at_error = {}
        not_values = (types.ModuleType, types.FunctionType, types.BuiltinFunctionType, type)
        sizes = {}
        def names_in(frame):
            # Every variable of the frame that holds a value - not a module, a function or a class it can see - as many as
            # a timeline can show, and the ones asked about whatever else there is.
            own = [name for name, value in list(frame.f_locals.items()) if not name.startswith("__") and not isinstance(value, not_values)]
            return list(dict.fromkeys(follow + own[:30]))
        def resized(key, name, value):
            # A list, dictionary or set that grew or shrank has changed, though the name still holds the same one.
            if not isinstance(value, (list, dict, set)):
                return False
            size, sizes[(key, name)] = sizes.get((key, name)), len(value)
            return size is not None and size != len(value)
        def caller_line(frame):
            caller = frame.f_back
            return caller.f_lineno if caller is not None and os.path.normcase(caller.f_code.co_filename) == wanted else None
        def followed(frame, event, arg):
            key, scope = id(frame), frame.f_code.co_name
            if event == "line":
                times_run[frame.f_lineno] += 1
                unwinding.discard(key)
                if scope != "<module>":
                    times_run_in_call.setdefault(key, collections.Counter())[frame.f_lineno] += 1
                    if key not in previous_line:
                        code = frame.f_code
                        parameters = code.co_varnames[:code.co_argcount + code.co_kwonlyargcount]
                        started_with[key] = {name: repr(frame.f_locals.get(name))[:60] for name in parameters}
            if scope == follow_scope:
                if event == "line" and frame.f_lineno in decisions:
                    # What the call held as it reached the condition, kept for this call alone: in a function that calls
                    # itself, the last time any call reached the line need not be the call that stopped.
                    decided[(key, frame.f_lineno)] = {name: repr(frame.f_locals[name])[:60] for name in names_in(frame) if name in frame.f_locals}
                if event == "exception":
                    # Each call the error passes through is told of it; the one it stopped in is picked from the traceback below.
                    decided_when_raised[key] = {str(line): held_then for (owner, line), held_then in decided.items() if owner == key}
                for name in names_in(frame):
                    value = frame.f_locals.get(name, missing)
                    grew = resized(key, name, value)
                    if value is not held.get((key, name), missing) or grew:
                        held[(key, name)] = value
                        if value is not missing:
                            made_by = previous_line.get(key)
                            changes.setdefault((key, name), collections.deque(maxlen=50)).append(
                                {"line": made_by, "value": repr(value)[:60], "from": caller_line(frame) if made_by is None else None})
                if event == "exception" and frame.f_lineno == follow_line:
                    followed_at_error.clear()
                    followed_at_error.update({name: list(said) for (owner, name), said in changes.items() if owner == key})

            if event == "line":
                previous_line[key] = frame.f_lineno
            elif event == "exception":
                unwinding.add(key)
            elif event == "return":
                ran, given = times_run_in_call.pop(key, None), started_with.pop(key, {})
                if arg is None and key not in unwinding and scope != "<module>":
                    gave_none.append({"function": scope, "line": frame.f_lineno, "from": caller_line(frame), "given": given,
                                      "ran": {str(line): times for line, times in (ran or {}).items()}})
                unwinding.discard(key)
                previous_line.pop(key, None)
                for owner, name in [each for each in changes if each[0] == key]:
                    changes.pop((owner, name), None)
                for owner, name in [each for each in held if each[0] == key]:
                    held.pop((owner, name), None)
                    sizes.pop((owner, name), None)
                for owner, line in [each for each in decided if each[0] == key]:
                    decided.pop((owner, line), None)
        def local(frame, event, arg):
            if event == "line":
                note(frame.f_lineno)
                if watch and frame.f_lineno == watch:
                    if len(watched) < moststates:
                        watched.append({k: repr(v)[:60] for k, v in list(frame.f_locals.items())[:12] if not k.startswith("__")})
                    else:
                        state["watchcut"] = True
            if follow_line:
                followed(frame, event, arg)
            return local
        def calls(frame, event, arg):
            if os.path.normcase(frame.f_code.co_filename) == wanted:
                if frame.f_code.co_name != "<module>":
                    note(frame.f_code.co_firstlineno)
                return local
            return None
        def kept(node):
            if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef, ast.Import, ast.ImportFrom)):
                return True
            if isinstance(node, ast.Assign):
                try:
                    ast.literal_eval(node.value)
                    return True
                except Exception:
                    return False
            return False
        result = {"error": None}
        sys.path.insert(0, os.path.dirname(target))
        try:
            if mode == "call":
                name, arguments = sys.argv[4], ast.literal_eval(sys.argv[5])
                with open(target, encoding="utf-8") as source:
                    tree = ast.parse(source.read(), target)
                calls_to_it = [node for node in ast.walk(tree) if isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id == name]
                tree.body = [node for node in tree.body if kept(node)]
                space = {"__name__": "fixfinder_probe", "__file__": target}
                exec(compile(tree, target, "exec"), space)
                function = space[name]
                # A parameter the failing input leaves free - one the failing way does not turn on - is given what the first
                # of the program's own calls to the function that passes it a value written out passes it, or else 0.
                filled = {}
                try:
                    parameters = list(inspect.signature(function).parameters.values())
                except (TypeError, ValueError):
                    parameters = []
                positional = [each.name for each in parameters if each.kind in (each.POSITIONAL_ONLY, each.POSITIONAL_OR_KEYWORD)]
                for parameter in parameters:
                    if parameter.name in arguments or parameter.default is not parameter.empty or parameter.kind not in (parameter.POSITIONAL_OR_KEYWORD, parameter.KEYWORD_ONLY):
                        continue
                    value, called_on = 0, None
                    for call in sorted(calls_to_it, key=lambda node: (node.lineno, node.col_offset)):
                        written = [keyword.value for keyword in call.keywords if keyword.arg == parameter.name]
                        place = positional.index(parameter.name) if parameter.name in positional else None
                        if not written and place is not None and place < len(call.args) and not any(isinstance(each, ast.Starred) for each in call.args[:place + 1]):
                            written = [call.args[place]]
                        try:
                            value, called_on = ast.literal_eval(written[0]), call.lineno
                            break
                        except (IndexError, ValueError, TypeError, SyntaxError, MemoryError, RecursionError):
                            continue
                    arguments[parameter.name] = value
                    filled[parameter.name] = {"value": repr(value)[:60], "line": called_on}
                result["filled"] = filled
                sys.settrace(calls)
                try:
                    function(**arguments)
                finally:
                    sys.settrace(None)
            elif mode == "givesnone":
                # Each function at the file's top level, and each method of a class there, whose own returns give back a value
                # and also None - return None, or a return alone - not counting those of a function, lambda or class written
                # inside it, and not a generator, which gives its values with yield.
                with open(target, encoding="utf-8") as source:
                    tree = ast.parse(source.read(), target)
                def own_returns(node):
                    for child in ast.iter_child_nodes(node):
                        if isinstance(child, (ast.FunctionDef, ast.AsyncFunctionDef, ast.Lambda, ast.ClassDef)):
                            continue
                        if isinstance(child, ast.Return):
                            yield child
                        yield from own_returns(child)
                def yields(node):
                    return any(isinstance(child, (ast.Yield, ast.YieldFrom)) or
                               not isinstance(child, (ast.FunctionDef, ast.AsyncFunctionDef, ast.Lambda, ast.ClassDef)) and yields(child)
                               for child in ast.iter_child_nodes(node))
                givers = []
                for owner, node in ((owner, node) for top in tree.body for owner, node in
                                    ([(top.name + ".", each) for each in top.body] if isinstance(top, ast.ClassDef) else [("", top)])):
                    if not isinstance(node, ast.FunctionDef) or yields(node):
                        continue
                    returns = list(own_returns(node))
                    none_lines = sorted(each.lineno for each in returns if each.value is None or isinstance(each.value, ast.Constant) and each.value.value is None)
                    if none_lines and len(none_lines) < len(returns):
                        givers.append({"function": owner + node.name, "lines": none_lines})
                result["givesnone"] = givers
            elif mode == "whatif":
                # The program run as itself, with the function named wrapped as soon as it is defined: the first of its calls to
                # give back anything but None gives back None instead, and where it was called from and what it gave are kept.
                name = sys.argv[4]
                with open(target, encoding="utf-8") as source:
                    tree = ast.parse(source.read(), target)
                def what_if(function):
                    def given_none(*args, **kwargs):
                        value = function(*args, **kwargs)
                        if "forced" in result or value is None:
                            return value
                        caller = sys._getframe(1)
                        same_file = os.path.normcase(caller.f_code.co_filename) == wanted
                        result["forced"] = {"line": caller.f_lineno if same_file else None, "gave": repr(value)[:60]}
                        return None
                    given_none.__name__, given_none.__wrapped__ = function.__name__, function
                    return given_none
                body = []
                for node in tree.body:
                    body.append(node)
                    # A method is wrapped where it is written, under @staticmethod, @property and the like, which then take
                    # the wrapped one as they would have taken the method.
                    if isinstance(node, ast.ClassDef):
                        for method in node.body:
                            if isinstance(method, ast.FunctionDef) and node.name + "." + method.name == name:
                                method.decorator_list.append(ast.copy_location(ast.Name(id="__fixfinder_what_if__", ctx=ast.Load()), method))
                    if isinstance(node, ast.FunctionDef) and node.name == name:
                        wrapping = ast.Assign(targets=[ast.Name(id=name, ctx=ast.Store())],
                                              value=ast.Call(func=ast.Name(id="__fixfinder_what_if__", ctx=ast.Load()), args=[ast.Name(id=name, ctx=ast.Load())], keywords=[]))
                        body.append(ast.fix_missing_locations(ast.copy_location(wrapping, node)))
                tree.body = body
                import builtins
                builtins.__fixfinder_what_if__ = what_if
                sys.argv = [target]
                main = types.ModuleType("__main__")
                main.__file__ = target
                sys.modules["__main__"] = main
                exec(compile(tree, target, "exec"), main.__dict__)
            else:
                sys.argv = [target]
                sys.settrace(calls)
                threading.settrace(calls)
                try:
                    runpy.run_path(target, run_name="__main__")
                finally:
                    sys.settrace(None)
        except SystemExit:
            result["exited"] = True
        except BaseException as error:
            trace, line, values = error.__traceback__, None, {}
            while trace is not None:
                if os.path.normcase(trace.tb_frame.f_code.co_filename) == wanted:
                    line = trace.tb_lineno
                    values = {k: repr(v)[:60] for k, v in list(trace.tb_frame.f_locals.items())[:30] if not k.startswith("__")}
                    decided_at_error = decided_when_raised.get(id(trace.tb_frame), {})
                trace = trace.tb_next
            result["error"] = {"type": type(error).__name__, "message": str(error)[:300], "line": line, "values": values}
        finally:
            result["lines"] = lines
            result["cut"] = state["cut"]
            result["watched"] = watched
            result["watchcut"] = state["watchcut"]
            if follow_line:
                result["followed"] = followed_at_error
                result["times_run"] = {str(line): times for line, times in times_run.items()}
                result["gave_none"] = list(gave_none)
                result["decided"] = decided_at_error
            with open(out, "w", encoding="utf-8") as saved:
                json.dump(result, saved)
        """;

    /// <summary>Runs the whole program with <paramref name="input"/> typed in.</summary>
    public static Task<Trace?> RunAsync(string interpreter, string file, string input, TimeSpan timeout, CancellationToken cancellationToken,
        int watchLine = 0) =>
        TraceAsync(interpreter, file, ["program"], input, timeout, cancellationToken, watchLine);

    /// <summary>
    /// Runs the whole program with <paramref name="input"/> typed in, following what each of <paramref name="names"/> holds in
    /// the frames of <paramref name="scope"/> - a function's name, or &lt;module&gt; for the file's own top level - up to the
    /// moment it stops with an error on <paramref name="line"/>; how many times each line runs; and which calls to the file's
    /// functions give back None.
    /// </summary>
    /// <param name="decisions">The lines whose values the call that stops is to be recorded at - the ifs, elifs and whiles around <paramref name="line"/>.</param>
    public static Task<Trace?> FollowAsync(string interpreter, string file, string input, IReadOnlyList<string> names, string scope, int line,
        TimeSpan timeout, CancellationToken cancellationToken, IReadOnlyList<int>? decisions = null) =>
        TraceAsync(interpreter, file, ["program"], input, timeout, cancellationToken, following: new Dictionary<string, string>
        {
            ["FIXFINDER_FOLLOW"] = string.Join(",", names),
            ["FIXFINDER_FOLLOW_IN"] = scope,
            ["FIXFINDER_FOLLOW_LINE"] = line.ToString(),
            ["FIXFINDER_DECISIONS"] = string.Join(",", decisions ?? []),
        });

    /// <summary>
    /// The file's top-level functions, and the methods of its top-level classes, whose own returns give back a value and also
    /// None - return None, or a return alone - each with the lines of those that give back None. Reads the file; runs none of it.
    /// </summary>
    public static async Task<IReadOnlyList<GivesNone>?> GiversOfNoneAsync(string interpreter, string file, TimeSpan timeout, CancellationToken cancellationToken) =>
        (await TraceAsync(interpreter, file, ["givesnone"], "", timeout, cancellationToken))?.GiversOfNone;

    /// <summary>
    /// Runs the whole program with <paramref name="input"/> typed in, with the first call of <paramref name="function"/> to give
    /// back anything but None made to give back None instead - see <see cref="Trace.Forced"/>.
    /// </summary>
    public static Task<Trace?> WhatIfAsync(string interpreter, string file, string function, string input, TimeSpan timeout, CancellationToken cancellationToken) =>
        TraceAsync(interpreter, file, ["whatif", function], input, timeout, cancellationToken);

    /// <summary>Calls one top-level function of the file with keyword arguments written as a Python dict literal.</summary>
    /// <param name="watchLine">A line to record the variables at every time the run reaches it, or 0 for none.</param>
    public static Task<Trace?> CallAsync(string interpreter, string file, string function, string arguments, string input, TimeSpan timeout,
        CancellationToken cancellationToken, int watchLine = 0) =>
        TraceAsync(interpreter, file, ["call", function, arguments], input, timeout, cancellationToken, watchLine);

    private static async Task<Trace?> TraceAsync(string interpreter, string file, IReadOnlyList<string> how, string input, TimeSpan timeout,
        CancellationToken cancellationToken, int watchLine = 0, IReadOnlyDictionary<string, string>? following = null)
    {
        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-probe", Guid.NewGuid().ToString("N")[..12]);

        try
        {
            Directory.CreateDirectory(folder);
            var script = Path.Combine(folder, "fixfinder_probe.py");
            var output = Path.Combine(folder, "trace.json");
            await File.WriteAllTextAsync(script, Script, new UTF8Encoding(false), cancellationToken);

            var arguments = string.Join(" ", new[] { "-X utf8", Quote(script), Quote(output), Quote(file) }.Concat(how.Select(Quote)));
            var environment = new Dictionary<string, string>
            {
                ["FIXFINDER_MOST_LINES"] = MostLines.ToString(),
                ["FIXFINDER_WATCH"] = watchLine.ToString(),
                ["FIXFINDER_MOST_STATES"] = MostStates.ToString(),
            };
            foreach (var (setting, value) in following ?? new Dictionary<string, string>()) environment[setting] = value;

            // A notebook's code runs from the notebook's folder, where its data and its own modules are, not the script's; a
            // file in a folder of its own imports the program's modules from the folders the program runs it with.
            var folderOfCode = NotebookScript.FolderOfCode(file);
            var importFolders = ProgramLayout.PythonImportFolders(file, interpreter).ToList();
            if (!string.Equals(folderOfCode, Path.GetDirectoryName(Path.GetFullPath(file)), StringComparison.OrdinalIgnoreCase)) importFolders.Insert(0, folderOfCode);
            if (importFolders.Count > 0) environment["PYTHONPATH"] = ProgramLayout.PythonPathWith(importFolders);

            await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = interpreter,
                Arguments = arguments,
                WorkingDirectory = folderOfCode,
                Timeout = timeout,
            }.WithInput(input).WithEnvironment(environment), cancellationToken);

            return File.Exists(output) ? Read(await File.ReadAllTextAsync(output, cancellationToken)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Quotes one command-line argument the way the Windows C runtime splits them, backslashes and all.</summary>
    private static string Quote(string argument)
    {
        var quoted = new StringBuilder("\"");
        var backslashes = 0;

        foreach (var c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }

    private static Trace Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        var lines = root.GetProperty("lines").EnumerateArray().Select(l => l.GetInt32()).ToList();
        var cut = root.GetProperty("cut").GetBoolean();

        var watched = root.TryGetProperty("watched", out var visits) && visits.ValueKind == JsonValueKind.Array
            ? visits.EnumerateArray()
                .Select(visit => (IReadOnlyDictionary<string, string>)visit.EnumerateObject()
                    .ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.Ordinal))
                .ToList()
            : [];

        var watchedCut = root.TryGetProperty("watchcut", out var more) && more.ValueKind == JsonValueKind.True;
        var exited = root.TryGetProperty("exited", out var ended) && ended.ValueKind == JsonValueKind.True;

        var followed = root.TryGetProperty("followed", out var names) && names.ValueKind == JsonValueKind.Object
            ? names.EnumerateObject().ToDictionary(
                name => name.Name,
                name => (IReadOnlyList<ValueChange>)name.Value.EnumerateArray()
                    .Select(change => new ValueChange(NumberOrNull(change, "line"), change.GetProperty("value").GetString() ?? "", NumberOrNull(change, "from")))
                    .ToList(),
                StringComparer.Ordinal)
            : new Dictionary<string, IReadOnlyList<ValueChange>>();

        var timesRun = root.TryGetProperty("times_run", out var counted) && counted.ValueKind == JsonValueKind.Object ? LineCounts(counted) : new Dictionary<int, int>();

        var gaveNone = root.TryGetProperty("gave_none", out var returns) && returns.ValueKind == JsonValueKind.Array
            ? returns.EnumerateArray()
                .Select(call => new NoneReturned(
                    call.GetProperty("function").GetString() ?? "",
                    call.GetProperty("line").GetInt32(),
                    NumberOrNull(call, "from"),
                    call.GetProperty("given").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.Ordinal),
                    LineCounts(call.GetProperty("ran"))))
                .ToList()
            : [];

        var decided = root.TryGetProperty("decided", out var conditions) && conditions.ValueKind == JsonValueKind.Object
            ? conditions.EnumerateObject()
                .Where(condition => int.TryParse(condition.Name, out _))
                .ToDictionary(
                    condition => int.Parse(condition.Name),
                    condition => (IReadOnlyDictionary<string, string>)condition.Value.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.Ordinal))
            : new Dictionary<int, IReadOnlyDictionary<string, string>>();

        var giversOfNone = root.TryGetProperty("givesnone", out var givers) && givers.ValueKind == JsonValueKind.Array
            ? givers.EnumerateArray()
                .Select(giver => new GivesNone(giver.GetProperty("function").GetString() ?? "", [.. giver.GetProperty("lines").EnumerateArray().Select(line => line.GetInt32())]))
                .ToList()
            : [];

        var forced = root.TryGetProperty("forced", out var made) && made.ValueKind == JsonValueKind.Object
            ? new ForcedNone(NumberOrNull(made, "line"), made.GetProperty("gave").GetString() ?? "")
            : null;

        var filled = root.TryGetProperty("filled", out var given) && given.ValueKind == JsonValueKind.Object
            ? given.EnumerateObject()
                .Select(parameter => new FilledParameter(parameter.Name, parameter.Value.GetProperty("value").GetString() ?? "", NumberOrNull(parameter.Value, "line")))
                .ToList()
            : [];

        if (root.GetProperty("error") is not { ValueKind: JsonValueKind.Object } error)
        {
            return new Trace(lines, cut, null, null, null, new Dictionary<string, string>())
            {
                Watched = watched,
                WatchedCut = watchedCut,
                Exited = exited,
                Followed = followed,
                TimesRun = timesRun,
                GaveNone = gaveNone,
                Decided = decided,
                Filled = filled,
                GiversOfNone = giversOfNone,
                Forced = forced,
            };
        }

        var values = error.GetProperty("values").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "", StringComparer.Ordinal);
        return new Trace(lines, cut, error.GetProperty("type").GetString(), error.GetProperty("message").GetString(),
            error.GetProperty("line") is { ValueKind: JsonValueKind.Number } line ? line.GetInt32() : null, values)
        {
            Watched = watched,
            WatchedCut = watchedCut,
            Followed = followed,
            TimesRun = timesRun,
            GaveNone = gaveNone,
            Decided = decided,
            Filled = filled,
            GiversOfNone = giversOfNone,
            Forced = forced,
        };
    }

    private static int? NumberOrNull(JsonElement holder, string property) =>
        holder.TryGetProperty(property, out var number) && number.ValueKind == JsonValueKind.Number ? number.GetInt32() : null;

    /// <summary>A line-to-count table the script wrote with each line number as a key in quotes.</summary>
    private static Dictionary<int, int> LineCounts(JsonElement counts) =>
        counts.EnumerateObject()
            .Where(entry => int.TryParse(entry.Name, out _))
            .ToDictionary(entry => int.Parse(entry.Name), entry => entry.Value.GetInt32());
}
