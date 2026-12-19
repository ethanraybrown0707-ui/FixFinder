using System.Text;
using System.Text.Json;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>One function of the program that started in a counted run: its file, the line its code begins on, its name and how many times it started.</summary>
/// <param name="FirstLine">The line Python says its code begins on: its <c>def</c> line, or its first decorator's.</param>
public sealed record FunctionStarts(string File, int FirstLine, string Name, int Times);

/// <summary>
/// What a counted run of the program showed: how many times each of its functions started. A generator's or a coroutine's
/// function is counted once each time it starts, not each time it goes on after a <c>yield</c> or an <c>await</c>.
/// </summary>
public sealed class CountedRun
{
    private readonly Dictionary<IrFunction, int> _startsByFunction;

    private CountedRun(Dictionary<IrFunction, int> startsByFunction) => _startsByFunction = startsByFunction;

    /// <summary>How many times a function of the program started in the run: 0 for one that never did.</summary>
    public int CallsOf(IrFunction function) => _startsByFunction.GetValueOrDefault(function);

    /// <summary>
    /// The run's counts given to the program's functions: each count goes to the function of that name in that file whose
    /// line is the first at or below the line the count's code begins on - its <c>def</c> line, below any decorators.
    /// </summary>
    public static CountedRun Of(IrProgram program, IReadOnlyList<FunctionStarts> started)
    {
        var startsByFunction = new Dictionary<IrFunction, int>(ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
        var functionsByFileAndName = program.AllFunctions
            .Where(function => function.Name != IrFunction.ModuleBody)
            .ToLookup(function => (File: Path.GetFullPath(function.Span.File).ToUpperInvariant(), function.Name));

        foreach (var each in started)
        {
            var named = functionsByFileAndName[(Path.GetFullPath(each.File).ToUpperInvariant(), each.Name)]
                .Where(function => function.Span.Line >= each.FirstLine)
                .OrderBy(function => function.Span.Line)
                .FirstOrDefault();
            if (named is not null) startsByFunction[named] = startsByFunction.GetValueOrDefault(named) + each.Times;
        }

        return new CountedRun(startsByFunction);
    }
}

/// <summary>
/// How many times each function of a Python program starts in one run of a copy of it, given what the program's own run
/// was given - the V7 plan's runtime importance, the part of a function's criticality that says how much it runs. The
/// copy is run with Python's own monitoring of where functions start (sys.monitoring, from Python 3.12), which stops
/// watching code outside the program the first time it starts, or with its profiler before that, and the counts are
/// written when the program ends. The copy, made as a fix is tried in one, keeps the person's own folder from being
/// written to a second time.
/// </summary>
public static class CallCounts
{
    /// <summary>Why how much each function runs was not counted, when the run could not be counted.</summary>
    public const string RunNotFinished = "the run of a copy of the program counting each function's calls did not finish";

    /// <summary>
    /// Writes each function's starts when the program ends. A started code object is counted when it is a function's - one
    /// Python makes with its own variables, flag 0x1, so not a class body nor the file's own code - and is in a file of the
    /// copy: not one of the modules Python keeps inside itself, whose names, like &lt;frozen runpy&gt;, are no file's.
    /// From Python 3.12, sys.monitoring's PY_START fires once each time a function starts, and not when a generator goes on
    /// after a yield; code outside the program is never watched again once it has started. Before 3.12 the profiler's
    /// call event is counted only where the frame is on the line its code begins on, as a generator going on is not.
    /// </summary>
    private const string Counter = """
        import json, os, runpy, sys, threading
        out, copy, target = sys.argv[1], os.path.normcase(os.path.abspath(sys.argv[2])), os.path.abspath(sys.argv[3])
        sys.argv = sys.argv[3:]
        sys.path.insert(0, os.path.dirname(target))
        started, in_program = {}, {}
        def counted(code):
            if code not in in_program:
                in_program[code] = (bool(code.co_flags & 0x1) and not code.co_filename.startswith("<") and
                                    os.path.normcase(os.path.abspath(code.co_filename)).startswith(copy + os.sep))
            if in_program[code]:
                key = (os.path.abspath(code.co_filename), code.co_firstlineno, code.co_name)
                started[key] = started.get(key, 0) + 1
                return True
            return False
        monitoring = getattr(sys, "monitoring", None)
        if monitoring is not None:
            try:
                monitoring.use_tool_id(monitoring.PROFILER_ID, "axiom")
            except ValueError:
                monitoring = None
        if monitoring is not None:
            def function_started(code, offset):
                if not counted(code):
                    return monitoring.DISABLE
            monitoring.register_callback(monitoring.PROFILER_ID, monitoring.events.PY_START, function_started)
            monitoring.set_events(monitoring.PROFILER_ID, monitoring.events.PY_START)
        else:
            def profile(frame, event, arg):
                if event == "call" and frame.f_lineno == frame.f_code.co_firstlineno:
                    counted(frame.f_code)
            sys.setprofile(profile)
            threading.setprofile(profile)
        try:
            runpy.run_path(target, run_name="__main__")
        finally:
            if monitoring is not None:
                monitoring.set_events(monitoring.PROFILER_ID, 0)
            else:
                sys.setprofile(None)
            with open(out, "w", encoding="utf-8") as saved:
                json.dump([{"file": file, "line": line, "name": name, "times": times} for (file, line, name), times in started.items()], saved)
        """;

    /// <summary>Whether a program's calls can be counted: one run from a Python file, not as a module with -m.</summary>
    public static bool CanCount(LaunchPlan launch) =>
        launch.ChosenFile is { } chosen && Path.GetExtension(chosen).Equals(".py", StringComparison.OrdinalIgnoreCase) &&
        launch.Spec is { } spec && !spec.Arguments.Contains("-m ", StringComparison.Ordinal);

    /// <summary>
    /// Why a check that ran the program did not count its calls: one that is not deep, or not of a Python program, never
    /// does; a deep check of one run as a module, with -m, does not either.
    /// </summary>
    public static string WhyNotCounted(LaunchPlan launch, CheckLimits limits) =>
        limits.CountsCalls && launch.ChosenFile is { } chosen && Path.GetExtension(chosen).Equals(".py", StringComparison.OrdinalIgnoreCase)
            ? "a Python program run as a module, with -m, is not run again to count each function's calls"
            : Measures.Criticality.CountedOnlyInADeepCheck;

    /// <summary>
    /// Runs a copy of the program with each function's starts counted, given what <paramref name="launch"/> gives its own
    /// run - what is typed, its arguments and its time limit - and gives back what started, by the program's own files.
    /// Null when the copy could not be made or started, or the run did not finish, so no count is ever guessed.
    /// </summary>
    public static async Task<IReadOnlyList<FunctionStarts>?> CountAsync(LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (!CanCount(launch)) return null;

        var chosen = launch.ChosenFile!;
        var folder = Path.Combine(FixRun.Root, Guid.NewGuid().ToString("N")[..12]);
        var counterFolder = Path.Combine(Path.GetTempPath(), "FixFinder-calls", Guid.NewGuid().ToString("N")[..12]);

        try
        {
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(counterFolder);

            var (copy, _) = FixRun.CopyProgram(chosen, folder);
            if (TargetFactory.FromFile(copy).Spec is not { } copied) return null;

            var counter = Path.Combine(counterFolder, "axiom_count_calls.py");
            var counts = Path.Combine(counterFolder, "calls.json");
            await File.WriteAllTextAsync(counter, Counter, new UTF8Encoding(false), cancellationToken);

            var spec = new TargetSpec
            {
                ExecutablePath = copied.ExecutablePath,
                Arguments = $"-X utf8 \"{counter}\" \"{counts}\" \"{folder}\" \"{copy}\"",
                WorkingDirectory = copied.WorkingDirectory,
                Timeout = launch.Spec!.Timeout,
            }.WithArguments(launch.Spec.ProgramArguments).WithInput(launch.Spec.StandardInput).WithEnvironment(copied.ExtraEnvironment);

            var run = await new TargetRunner().RunAsync(spec, cancellationToken);
            if (run.Outcome is RunOutcome.TimedOut or RunOutcome.Cancelled or RunOutcome.LaunchFailed || !File.Exists(counts)) return null;

            using var saved = JsonDocument.Parse(await File.ReadAllTextAsync(counts, cancellationToken));
            return [.. saved.RootElement.EnumerateArray().Select(each => new FunctionStarts(
                ProgramCopy.OriginalOf(each.GetProperty("file").GetString() ?? ""), each.GetProperty("line").GetInt32(),
                each.GetProperty("name").GetString() ?? "", each.GetProperty("times").GetInt32()))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            return null;
        }
        finally
        {
            foreach (var made in new[] { folder, counterFolder })
            {
                try { if (Directory.Exists(made)) Directory.Delete(made, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            ProgramCopy.Forget(folder);
        }
    }
}
