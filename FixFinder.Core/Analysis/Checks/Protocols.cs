using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Temporal logic checking. Two properties about the order things happen in, each checked as a small automaton run over
/// every way through a function:
/// <list type="bullet">
/// <item>□(close → □¬use) - once a file, stream, database connection or socket is closed it is never used again;</item>
/// <item>□(send → connected) - a socket that is made and not yet connected is not sent on or received from;</item>
/// <item>□(acquire → ◇release) - a lock that is taken is always let go before the function is left.</item>
/// </list>
/// Each variable's possible states are carried forward through the graph and joined where ways meet; a violation is
/// reported only where every way into it agrees.
/// </summary>
public sealed class Protocols(
    ControlFlowGraph graph, SourceLanguage language, Func<Expr, string> quote, Action<string, SourceSpan, string, Severity, Confidence> report,
    IReadOnlySet<string>? threadClasses = null, Func<Call, Protocols.Opener?>? openers = null, Protocols.ElsewhereInTheProgram? elsewhere = null)
{
    /// <summary>What the rest of the program settles about the locks and files of each function.</summary>
    /// <param name="LetGoOnly">Locks some function lets go of without ever taking: one function takes such a lock for another to let go of.</param>
    /// <param name="OpenIsItsOwn">Whether the program has an open of its own, which need not give back a file.</param>
    /// <param name="NeverClosed">The private fields that no code of their class closes, or hands to anything that might.</param>
    public sealed record ElsewhereInTheProgram(IReadOnlySet<string> LetGoOnly, bool OpenIsItsOwn, IReadOnlySet<string> NeverClosed)
    {
        /// <summary>Each fact in words, so that a function's kept findings are only used again while all of them still hold.</summary>
        public IEnumerable<string> InWords => LetGoOnly.Select(name => $"let go of without being taken: {name}").Concat(NeverClosed.Select(name => $"never closed: {name}"))
            .Append($"open is its own: {OpenIsItsOwn}");

        /// <param name="isAllOfIt">Whether the program holds all the code there is to read, and not one part of a large file.</param>
        public static ElsewhereInTheProgram Of(IrProgram program, bool isAllOfIt = true) => new(
            program.AllFunctions.SelectMany(function => LocksOf(function, program.Language, Releases).Except(LocksOf(function, program.Language, Acquires))).ToHashSet(StringComparer.Ordinal),
            program.Language == SourceLanguage.Python && (
                program.Functions.Any(function => function is { Name: "open", Owner: null }) ||
                program.Functions.Where(function => function.Name == IrFunction.ModuleBody).SelectMany(module => IrWalk.Statements(module.Body))
                    .Any(statement => statement is Assign { Target: Name { Identifier: "open" }, Value: Name or Member or Call })),
            isAllOfIt ? LeftOpenByAll(program) : new HashSet<string>());

        private static HashSet<string> LeftOpenByAll(IrProgram program)
        {
            var held = program.Classes.SelectMany(type => type.Fields).ToLookup(field => field.Name, StringComparer.Ordinal)
                .Where(fields => fields.All(field => field.IsPrivate && field.Initial is null)).Select(fields => fields.Key).ToHashSet(StringComparer.Ordinal);
            if (held.Count == 0) return held;

            foreach (var function in program.AllFunctions)
            {
                held.ExceptWith(function.ReadUnseen);
                foreach (var statement in IrWalk.Statements(function.Body))
                    foreach (var expression in statement is Assign { Target: var target, Value: var given } && Owner(target) is not null ? [given] : IrWalk.Expressions(statement)) Visit(expression);
            }

            return held;

            // writer.println(line) and writer != null leave it open. Whatever else is done with it may close it, or let something close it.
            void Visit(Expr expression)
            {
                switch (expression)
                {
                    case Member { Target: var holder, MemberName: var asked } when Owner(holder) is { } used && held.Contains(used):
                        if (MayLetGo.Contains(asked)) held.Remove(used);
                        break;
                    case Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual, Left: var compared, Right: Literal { Kind: LiteralKind.Null } } when Owner(compared) is not null:
                        break;
                    case Name or Member when Owner(expression) is { } mentioned:
                        held.Remove(mentioned);
                        break;
                    default:
                        foreach (var child in IrWalk.Children(expression)) Visit(child);
                        break;
                }
            }
        }

        /// <summary>What closes a file, or sees that what was written has reached it.</summary>
        private static readonly IReadOnlySet<string> MayLetGo = new HashSet<string>(StringComparer.Ordinal)
        {
            "close", "Close", "Dispose", "DisposeAsync", "flush", "Flush", "FlushAsync", "AutoFlush", "checkError", "disconnect", "shutdown", "stop",
        };
    }

    private static IEnumerable<string> LocksOf(IrFunction function, SourceLanguage language, Func<string, SourceLanguage, bool> does) =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
            .Select(expression => expression is Call { Callee: Member { Target: var owner, MemberName: var method } } && does(method, language) ? Owner(owner) : null)
            .OfType<string>();

    /// <summary>
    /// One of the program's own functions that gives back a file it has just opened, on every way it returns: a call to it
    /// opens a file as surely as open(...) does, so the caller owns what it gives back and must close it.
    /// </summary>
    /// <param name="Function">The function, as the program names it.</param>
    /// <param name="OpensOnLine">The line where it opens the file it gives back - the first, when it has several ways.</param>
    /// <param name="Writes">Whether it opens the file for writing.</param>
    public sealed record Opener(string Function, int OpensOnLine, bool Writes);

    private enum Phase { Open, Closed, Held, Released, Untracked, ThreadNew, ThreadStarted, Unconnected }

    /// <summary>What a variable that is opened and closed holds: a file or stream, a database connection, or a socket.</summary>
    private enum Resource { File, Database, Socket }

    /// <summary>Where a tracked variable is in its protocol, and the line that put it there.</summary>
    private sealed record Mark(Phase Phase, int Line, SourceSpan At)
    {
        /// <summary>Whether the file was opened for writing, so leaving it open can lose what was written.</summary>
        public bool Writes { get; init; }

        public Resource Kind { get; init; } = Resource.File;

        /// <summary>Whether a file, or a connection, stays open until this is closed: a reader of a text or of the keyboard keeps none.</summary>
        public bool KeepsOpen { get; init; } = true;

        /// <summary>When a call to one of the program's own functions opened it, which function and where it opens it.</summary>
        public Opener? OpenedBy { get; init; }
    }

    private sealed class State : Dictionary<string, HashSet<Mark>>
    {
        public State() : base(StringComparer.Ordinal) { }

        public State Copy()
        {
            var copy = new State();
            foreach (var (name, marks) in this) copy[name] = [.. marks];
            return copy;
        }

        /// <summary>Joins another way in; a variable tracked on only one of them may be untracked here.</summary>
        public bool Join(State other)
        {
            var changed = false;
            foreach (var name in Keys.Union(other.Keys).ToList())
            {
                if (!TryGetValue(name, out var mine)) this[name] = mine = [new Mark(Phase.Untracked, 0, SourceSpan.None)];
                var theirs = other.TryGetValue(name, out var found) ? found : [new Mark(Phase.Untracked, 0, SourceSpan.None)];
                foreach (var mark in theirs) changed |= mine.Add(mark);
            }

            return changed;
        }
    }

    private bool IsPython => language == SourceLanguage.Python;

    private WhatAReaderReads? _reads;

    private WhatAReaderReads Reads => _reads ??= new WhatAReaderReads(language, AbstractChecks.DeclaredTypes(graph.Function));

    private readonly HashSet<SourceSpan> _reported = [];

    /// <summary>
    /// What was still open where a throw left the function, held until every return has been looked at: a file that a
    /// return also leaves open is reported for the return, the plainer mistake, and only one that every return closes is
    /// reported for the throw.
    /// </summary>
    private readonly List<(State Open, string WayOut)> _leftByAThrow = [];

    /// <summary>
    /// Locks and files handed to other code - put in a list, passed to a call, returned, or returned inside the object a
    /// call makes, as return _ProxyFile(f) - which may well release them.
    /// </summary>
    private readonly HashSet<string> _handedOn = HandedOn(graph);

    private static HashSet<string> HandedOn(ControlFlowGraph graph)
    {
        var handed = new HashSet<string>(StringComparer.Ordinal);

        void Visit(Expr expression)
        {
            // Handed to a call, which may close it - or to a new object, such as a BufferedReader around a FileReader,
            // which owns it from then on and closes it when it is itself closed.
            var arguments = expression switch
            {
                Call call => call.Arguments,
                NewObject made => made.Arguments,
                _ => [],
            };

            foreach (var argument in arguments)
                if (argument.Value is Name { Identifier: var passed }) handed.Add(passed);

            // Put in a tuple, a list or a dictionary, given back by one arm of a choice, or yielded: whoever gets it can close it.
            var given = expression switch
            {
                CollectionLiteral items => items.Items,
                Conditional choice => [choice.WhenTrue, choice.WhenFalse],
                Opaque { What: "yield" } yielded => yielded.Parts,
                AssignValue assigned => [assigned.Value],
                _ => [],
            };
            handed.UnionWith(given.OfType<Name>().Select(name => name.Identifier));

            foreach (var child in IrWalk.Children(expression)) Visit(child);
        }

        foreach (var block in graph.Blocks)
        {
            foreach (var instruction in block.Instructions)
            {
                if (instruction is AssignInstruction { Value: Name { Identifier: var copied } }) handed.Add(copied);
                if (instruction is AssignInstruction assign) Visit(assign.Value);
                if (instruction is EvaluateInstruction evaluate) Visit(evaluate.Value);
            }

            if (block.Terminator is Leave { Value: Name { Identifier: var returned } }) handed.Add(returned);
            if (block.Terminator is Leave { Value: { } returnedValue }) Visit(returnedValue);
        }

        return handed;
    }

    public void Check()
    {
        var entry = new Dictionary<int, State> { [graph.Entry] = new State() };
        var pending = new Queue<int>([graph.Entry]);

        while (pending.Count > 0)
        {
            var block = graph.Blocks[pending.Dequeue()];
            var state = entry[block.Id].Copy();
            State? thrown = null;

            foreach (var instruction in block.Instructions)
            {
                if (MayThrow(instruction))
                {
                    if (thrown is null) thrown = state.Copy();
                    else thrown.Join(state);
                }

                Step(state, instruction, block, reporting: false);
            }

            Ending(state, block, reporting: false);

            foreach (var next in graph.Successors(block.Id))
            {
                var byException = block.ExceptionTargets.Contains(next) && block.Terminator is not Raise;
                if (byException && thrown is null) continue;
                var carried = byException ? thrown! : block.Terminator is Branch branch ? NarrowedFor(branch, next, state) : state;

                if (!entry.TryGetValue(next, out var known))
                {
                    entry[next] = carried.Copy();
                    pending.Enqueue(next);
                }
                else if (known.Join(carried))
                {
                    pending.Enqueue(next);
                }
            }
        }

        foreach (var block in graph.Blocks)
        {
            if (!entry.TryGetValue(block.Id, out var start)) continue;

            var state = start.Copy();
            foreach (var instruction in block.Instructions) Step(state, instruction, block, reporting: true);
            Ending(state, block, reporting: true);
        }

        foreach (var (open, wayOut) in _leftByAThrow) StillOpen(open, wayOut);
    }

    /// <summary>
    /// The state carried along one way out of a branch. On the way where a tracked variable is the very object it is compared
    /// with - f is None, writer == null, target is sys.stdout - it cannot hold a file this function opened or a thread it
    /// made: open and new never give back None, null or an object the program already had. So the usual cleanup,
    /// if (writer != null) writer.close() in a finally block, is not read as leaving the file open on the way it skips.
    /// </summary>
    private State NarrowedFor(Branch branch, int next, State state)
    {
        if (branch.WhenTrue == branch.WhenFalse || SameObjectTest(branch.Condition, state) is not { } test) return state;
        if (next != (test.SameWhenTrue ? branch.WhenTrue : branch.WhenFalse)) return state;

        var narrowed = state.Copy();
        narrowed[test.Name] = [new Mark(Phase.Untracked, 0, SourceSpan.None)];
        return narrowed;
    }

    /// <summary>
    /// A test of whether a tracked variable is one object - by identity (is, is not) with anything that is not itself made in
    /// this function, or by == and != with null or None - and whether it is that object when the test is true.
    /// </summary>
    private (string Name, bool SameWhenTrue)? SameObjectTest(Expr condition, State state)
    {
        // A file or a thread is always true in these languages, so where if ($log) or if log: comes out false the variable holds none.
        if (language is SourceLanguage.PowerShell or SourceLanguage.Python or SourceLanguage.JavaScript or SourceLanguage.Php)
        {
            if (condition is Name { Identifier: var asked } && MadeHere(state, asked)) return (asked, false);
            if (condition is Unary { Operator: UnaryOperator.Not, Operand: Name { Identifier: var denied } } && MadeHere(state, denied)) return (denied, true);
        }

        if (condition is not Binary { Operator: var comparison, Left: var left, Right: var right }) return null;

        var sameWhenTrue = comparison switch
        {
            BinaryOperator.Is or BinaryOperator.Equal => true,
            BinaryOperator.IsNot or BinaryOperator.NotEqual => false,
            _ => (bool?)null,
        };
        if (sameWhenTrue is null) return null;

        foreach (var (tested, other) in new[] { (left, right), (right, left) })
        {
            if (tested is not Name { Identifier: var name } || !MadeHere(state, name)) continue;

            // PHP's fopen gives false when the file cannot be opened.
            var nothing = other is Literal { Kind: LiteralKind.Null } || language == SourceLanguage.Php && other is Literal { Value: false };
            var alreadyThere = comparison is BinaryOperator.Is or BinaryOperator.IsNot && !IrWalk.Names(other).Any(named => MadeHere(state, named));
            if (nothing || alreadyThere) return (name, sameWhenTrue.Value);
        }

        return null;
    }

    /// <summary>Whether a variable may hold something this function opened or made, on some way here.</summary>
    private static bool MadeHere(State state, string name) =>
        !name.StartsWith("monitor ", StringComparison.Ordinal) && state.TryGetValue(name, out var marks) && marks.Any(mark => mark.Phase != Phase.Untracked);

    private void Step(State state, Instruction instruction, BasicBlock block, bool reporting)
    {
        switch (instruction)
        {
            case AssignInstruction { Target: Name { Identifier: var name }, Value: var value } assign:
                Uses(state, value, reporting);
                if (Opened(value) is { } opened)
                    state[name] = [new Mark(opened.Connected ? Phase.Open : Phase.Unconnected, assign.Span.Line, assign.Span)
                    {
                        Writes = OpensForWriting(value),
                        Kind = opened.Kind,
                        KeepsOpen = opened.Kind != Resource.File || Reads.IsAFile(value, name => state.TryGetValue(name, out var marks) && marks.Any(mark => mark.KeepsOpen && mark.Phase == Phase.Open)),
                        OpenedBy = value is Call call ? openers?.Invoke(call) : null,
                    }];
                else if (MakesThread(value)) state[name] = [new Mark(Phase.ThreadNew, assign.Span.Line, assign.Span)];
                else state.Remove(name);
                if (language == SourceLanguage.Php) GivenAnother(state, value);
                break;

            case AssignInstruction assign:
                Uses(state, assign.Value, reporting);
                Uses(state, assign.Target, reporting);
                break;

            case EvaluateInstruction { Value: var value }:
                if (!Moves(state, value, block, reporting)) Uses(state, value, reporting);
                if (language == SourceLanguage.Php) GivenAnother(state, value);
                break;

            // unset($file), or $file given its value by taking an array apart.
            case ForgetInstruction forget when language == SourceLanguage.Php:
                foreach (var gone in forget.Names) state.Remove(gone);
                break;

            // The end of a with block closes a file or a socket - but not a sqlite3 connection: its with block commits, or rolls
            // back, and leaves it open, as Python 3.13 did, reading from it after the block.
            case ReleaseInstruction { Resource: Name { Identifier: var released } } release when state.ContainsKey(released) && KindOf(state, released) != Resource.Database:
                state[released] = [new Mark(Phase.Closed, release.Span.Line, release.Span) { Kind = KindOf(state, released) }];
                break;
        }
    }

    /// <summary>A variable given a value inside an expression, or handed to a call that may give it one, need not hold the file it did.</summary>
    private static void GivenAnother(State state, Expr expression)
    {
        foreach (var given in IrWalk.Within(expression).OfType<AssignValue>())
            if (given.Target is Name { Identifier: var name }) state.Remove(name);
    }

    private void Ending(State state, BasicBlock block, bool reporting)
    {
        switch (block.Terminator)
        {
            case Branch branch:
                if (branch.Condition is MoreItems { Items: Name { Identifier: var items } } more) Use(state, items, more.Span, $"the loop over `{IrText.AsWritten(items)}`", reporting);
                Uses(state, branch.Condition, reporting);
                if (language == SourceLanguage.Php) GivenAnother(state, branch.Condition);
                break;

            case Leave leave:
                if (leave.Value is { } value) Uses(state, value, reporting);
                if (reporting) StillHeld(state, leave);
                if (reporting) StillOpen(state, $"when the function returns on line {leave.Span.Line}");
                break;

            case Raise { Exception: { } thrown } raise when ThrownOutOfTheFunction(block, thrown):
                Uses(state, thrown, reporting);
                if (reporting) _leftByAThrow.Add((state.Copy(), $"when line {raise.Span.Line} {ThrowWord} `{quote(thrown)}` out of the function"));
                break;
        }
    }

    /// <summary>
    /// Whether a raise written in the code leaves the function at once: nothing in the function catches it, and it is not a
    /// failed assert, whose program is stopping, nor a call that ends the program, such as sys.exit or System.exit, after
    /// which the operating system closes every file the program had open.
    /// </summary>
    private static bool ThrownOutOfTheFunction(BasicBlock block, Expr thrown) =>
        block.ExceptionTargets.Count == 0 && thrown is not Opaque { What: "AssertionError" } && !ProgramStops.Stops(thrown);

    private string ThrowWord => IsPython ? "raises" : "throws";

    /// <summary>
    /// Resource ownership: a file or stream this function opened - itself, or through one of the program's own functions
    /// that gives back a file it has just opened - belongs to it until it is closed or handed to other code: returned,
    /// stored, given to a call or to an object that wraps it. One still open and still its own on a way out of the
    /// function is never closed. Python's own top-level code is left out: the interpreter closes its files at exit. So is PHP,
    /// which was seen to close a file as soon as no variable holds it, and Bash, where a function named open is the script's own.
    /// </summary>
    /// <param name="wayOut">How the function is left, said after "is still open": when it returns on a line, or when a line throws.</param>
    private void StillOpen(State state, string wayOut)
    {
        if (IsPython && graph.Function.Name == IrFunction.ModuleBody || language is SourceLanguage.Php or SourceLanguage.Bash) return;

        foreach (var (name, marks) in state)
        {
            if (name.StartsWith("monitor ", StringComparison.Ordinal) || _handedOn.Contains(name)) continue;

            // One kept in a field, or in a variable of the code around, is for other code to close - if any does.
            var isItsOwn = Own.Contains(name);
            if (!isItsOwn && elsewhere?.NeverClosed.Contains(name) != true) continue;

            var everyWay = marks.All(m => m.Phase == Phase.Open);
            foreach (var opened in marks.Where(m => m is { Phase: Phase.Open, KeepsOpen: true }))
            {
                if (!_reported.Add(opened.At)) continue;

                var consequence = opened.Kind != Resource.File ? "so the connection stays open until the program ends"
                    : opened.Writes ? "so what was written to it may never reach the file"
                    : "so the file stays open until the program ends";

                var openedHow = opened.OpenedBy is { } opener ? $"opened here - `{opener.Function}` opens it on line {opener.OpensOnLine} and gives it back -" : "opened here,";
                report(opened.Kind == Resource.File ? "analysis-resource-not-closed" : "analysis-connection-not-closed", opened.At,
                    isItsOwn
                        ? $"`{IrText.AsWritten(name)}`, {openedHow} is still open {(everyWay ? "" : "on some ways ")}{wayOut}, and nothing " +
                          $"else was given it to close - {consequence}. {CloseAdviceFor(opened.Kind)}"
                        : $"`{IrText.AsWritten(name)}`, {openedHow} is kept in a field, and nothing in the program closes it - {consequence}. {CloseAdviceForAField}",
                    IsPython ? Severity.Suggestion : Severity.Warning, Confidence.Likely);
            }
        }
    }

    /// <summary>
    /// A thread's life as a state machine: made, then started, once. start() on a thread already started is an error in
    /// every language; join() on one never started is an error in Python and C#, and in Java returns at once, waiting for
    /// nothing. What makes a thread: new Thread(...), threading.Thread(...), or a class of the program's own that is one.
    /// </summary>
    private bool MakesThread(Expr value) => value switch
    {
        NewObject { Type.Name: var type } when !IsPython => type == "Thread" || threadClasses?.Contains(type) == true,
        Call { CalleeName: "Thread" } when IsPython => true,
        Call { Callee: Name { Identifier: var type } } when IsPython => threadClasses?.Contains(type) == true,
        _ => false,
    };

    /// <summary>Whether a name holds a thread on every way to here - one tracked on some ways only is left alone.</summary>
    private static bool IsThread(State state, string name) =>
        state.TryGetValue(name, out var marks) && marks.Count > 0 && marks.All(m => m.Phase is Phase.ThreadNew or Phase.ThreadStarted);

    private void StartedAgain(State state, string thread, Call start)
    {
        var earlier = state[thread].Where(m => m.Phase == Phase.ThreadStarted).ToList();
        if (earlier.Count == 0 || !_reported.Add(start.Span)) return;

        var lines = string.Join(" or ", earlier.Select(m => m.Line).Distinct().Order());
        var failure = language switch
        {
            SourceLanguage.Python => "RuntimeError: threads can only be started once",
            SourceLanguage.CSharp => "a ThreadStateException",
            _ => "an IllegalThreadStateException",
        };

        if (earlier.Count == state[thread].Count)
        {
            report("analysis-thread-started-twice", start.Span,
                $"`{quote(start)}` starts `{IrText.AsWritten(thread)}` again, but it was already started on line {lines}, and a thread can only be started once - this fails with {failure}. " +
                "Make a new thread for each piece of work", Severity.Error, Confidence.Certain);
        }
        else
        {
            report("analysis-thread-started-twice", start.Span,
                $"`{quote(start)}` can start `{IrText.AsWritten(thread)}` a second time - it may already have been started on line {lines}, as on a second time round a loop - and a " +
                $"thread can only be started once: that fails with {failure}. Make a new thread for each piece of work", Severity.Error, Confidence.Likely);
        }
    }

    private void JoinedBeforeStart(State state, string thread, Call join)
    {
        if (!state[thread].All(m => m.Phase == Phase.ThreadNew) || !_reported.Add(join.Span)) return;

        var (what, severity) = language switch
        {
            SourceLanguage.Python => ("this fails with RuntimeError: cannot join thread before it is started", Severity.Error),
            SourceLanguage.CSharp => ("this fails with a ThreadStateException", Severity.Error),
            _ => ("so it returns at once without waiting for anything, and the code after it runs as if the work were done", Severity.Warning),
        };

        report("analysis-join-before-start", join.Span,
            $"`{quote(join)}` waits for `{IrText.AsWritten(thread)}`, which has not been started - {what}. Call `{IrText.AsWritten(thread)}.{(language == SourceLanguage.CSharp ? "Start" : "start")}()` first",
            severity, Confidence.Certain);
    }

    /// <summary>
    /// Whether what opens a file opens it for writing: a writer or output stream, File.CreateText and its like, or Python's
    /// open with a mode that writes, appends, creates or updates.
    /// </summary>
    private bool OpensForWriting(Expr value) =>
        value is Call call && openers?.Invoke(call) is { } opener ? opener.Writes : OpensForWritingIn(value, language);

    private static bool OpensForWritingIn(Expr value, SourceLanguage language) => value switch
    {
        Call { Callee: Name { Identifier: "open" } } opened when language == SourceLanguage.Python =>
            (opened.Arguments.FirstOrDefault(a => a.Name == "mode") ?? opened.Arguments.Where(a => a.Name is null).Skip(1).FirstOrDefault()) is
                { Value: Literal { Value: string mode } } && mode.IndexOfAny(['w', 'a', 'x', '+']) >= 0,
        NewObject { Type.Name: "FileWriter" or "BufferedWriter" or "FileOutputStream" or "PrintWriter" or "ObjectOutputStream" or "StreamWriter" or "BinaryWriter" } => true,
        Call { Callee: Member { Target: Name { Identifier: "File" }, MemberName: "OpenWrite" or "CreateText" or "AppendText" or "Create" } } => true,
        _ => false,
    };

    /// <summary>How to close what is left open: a sqlite3 connection's own with block does not close it.</summary>
    private string CloseAdviceFor(Resource kind) => (kind, language) switch
    {
        (Resource.Database, _) => "Close it in a finally, or open it with `with contextlib.closing(sqlite3.connect(...)) as conn:` - " +
                                  "`with sqlite3.connect(...)` on its own commits, but leaves the connection open",
        (Resource.Socket, SourceLanguage.Python) => "Make it with `with socket.socket(...) as s:`, which closes it however the function ends",
        _ => CloseAdvice,
    };

    /// <summary>The names the function binds for itself: in a language that declares its variables, one it only gives a value to is a field or belongs to the code around.</summary>
    private HashSet<string> Own => _own ??= IrWalk.LocalNames(graph.Function,
        assigningDeclares: language is SourceLanguage.Python or SourceLanguage.PowerShell or SourceLanguage.Php or SourceLanguage.Bash);

    private HashSet<string>? _own;

    private string CloseAdviceForAField => language == SourceLanguage.CSharp
        ? "Give the class a `Dispose()` that disposes of it, and call that when the object is done with"
        : "Give the class a `close()` that closes it, and call that when the object is done with";

    private string CloseAdvice => language switch
    {
        SourceLanguage.Python => "Open it with `with open(...) as f:`, which closes it however the function ends",
        SourceLanguage.CSharp => "Declare it with `using`, which disposes of it however the method ends",
        SourceLanguage.PowerShell => "Close it in a finally block, which runs however the function ends",
        SourceLanguage.Kotlin => "Read or write it inside `.use { ... }`, which closes it however the function ends",
        _ => "Open it in a try-with-resources - try (var reader = ...) { ... } - which closes it however the method ends",
    };

    /// <summary>Calls that move a variable along its protocol: close, lock and unlock. False when the value is none of them.</summary>
    private bool Moves(State state, Expr value, BasicBlock block, bool reporting)
    {
        switch (value)
        {
            case Call { Callee: Member { Target: var thread, MemberName: "start" or "Start" }, Arguments.Count: 0 } start
                when Owner(thread) is { } started && IsThread(state, started):
                if (reporting) StartedAgain(state, started, start);
                state[started] = [new Mark(Phase.ThreadStarted, start.Span.Line, start.Span)];
                return true;

            case Call { Callee: Member { Target: var thread, MemberName: "join" or "Join" } } join when Owner(thread) is { } joined && IsThread(state, joined):
                if (reporting) JoinedBeforeStart(state, joined, join);
                return true;

            case Call { Callee: Member { Target: var closed, MemberName: "close" or "Close" or "Dispose" } } close when Owner(closed) is { } owner && state.ContainsKey(owner):
                state[owner] = [new Mark(Phase.Closed, close.Span.Line, close.Span) { Kind = KindOf(state, owner) }];
                return true;

            // PHP's fclose($file), which refuses a file already closed as every other use of one is refused.
            case Call { Callee: Name { Identifier: "\\fclose" }, Arguments: [{ Value: Name { Identifier: var shut } }] } close when language == SourceLanguage.Php && state.ContainsKey(shut):
                Use(state, shut, close.Span, $"`{quote(close)}`", reporting);
                state[shut] = [new Mark(Phase.Closed, close.Span.Line, close.Span)];
                return true;

            // A socket made and not yet connected is connected - and counts as open from the line that made it.
            case Call { Callee: Member { Target: var socket, MemberName: "connect" or "connect_ex" or "Connect" } } when
                Owner(socket) is { } owner && state.TryGetValue(owner, out var made) && made.Count > 0 && made.All(m => m.Phase == Phase.Unconnected):
                state[owner] = [.. made.Select(m => m with { Phase = Phase.Open })];
                return true;

            // Go's defer mu.Lock() takes the lock back as the function ends, for whoever called it: what lets go of it after that has it.
            case Opaque { What: DeferredLock, Parts: [Call { Callee: Member { Target: var takenBack } }] } when Owner(takenBack) is { } owner:
                state.Remove(owner);
                return true;

            case Call { Callee: Member { Target: var taken, MemberName: var method } } call when Acquires(method) && !IsOfCoroutines(taken) && Owner(taken) is { } owner && !_handedOn.Contains(owner):
                state[owner] = [new Mark(Phase.Held, call.Span.Line, call.Span)];
                return true;

            case Call { Callee: Member { Target: Name { Identifier: "Monitor" }, MemberName: "Enter" }, Arguments: [{ Value: Name { Identifier: var guarded } }, ..] } enter:
                state["monitor " + guarded] = [new Mark(Phase.Held, enter.Span.Line, enter.Span)];
                return true;

            case Call { Callee: Member { Target: var released, MemberName: var method } } release when Releases(method) && !IsOfCoroutines(released) && Owner(released) is { } owner && state.ContainsKey(owner):
                if (reporting) ReleasedAgain(state, owner, IrText.AsWritten(owner), release, method);
                state[owner] = [new Mark(Phase.Released, release.Span.Line, release.Span)];
                return true;

            case Call { Callee: Member { Target: Name { Identifier: "Monitor" }, MemberName: "Exit" }, Arguments: [{ Value: Name { Identifier: var guarded } }, ..] } exit:
                if (reporting && state.ContainsKey("monitor " + guarded)) ReleasedAgain(state, "monitor " + guarded, IrText.AsWritten(guarded), exit, "Exit");
                state["monitor " + guarded] = [new Mark(Phase.Released, exit.Span.Line, exit.Span)];
                return true;

            case Call call when reporting && block.ExceptionTargets.Count == 0:
                LeftByException(state, call);
                return false;

            default:
                return false;
        }
    }

    /// <summary>
    /// □(release → held): a lock released where every way here has released it already, and taken it again on none - so it
    /// is let go when it is not held, which every language stops: Python's threading raises RuntimeError, Java's locks
    /// throw IllegalMonitorStateException, .NET's Monitor.Exit throws SynchronizationLockException, and Go stops the
    /// whole program with a fatal error, which nothing can recover from.
    /// </summary>
    private void ReleasedAgain(State state, string tracked, string shown, Call release, string method)
    {
        if (!state.TryGetValue(tracked, out var marks) || marks.Count == 0 || !marks.All(m => m.Phase == Phase.Released && m.Line > 0) || !_reported.Add(release.Span)) return;

        var lines = marks.Select(m => m.Line).Distinct().Order().ToList();
        var before = lines.Count == 1 ? $"line {lines[0]}" : $"lines {string.Join(", ", lines.Take(lines.Count - 1))} and {lines[^1]}";
        var consequence = (language, method) switch
        {
            (SourceLanguage.Python, _) => "Python's threading raises RuntimeError",
            (SourceLanguage.Java or SourceLanguage.Kotlin, _) => "it throws IllegalMonitorStateException",
            (SourceLanguage.CSharp, _) => "Monitor.Exit throws SynchronizationLockException",
            (SourceLanguage.Go, "RUnlock") => "Go stops the whole program with \"fatal error: sync: RUnlock of unlocked RWMutex\"",
            (SourceLanguage.Go, _) => "Go stops the whole program with \"fatal error: sync: unlock of unlocked mutex\"",
            _ => "it fails",
        };

        report("analysis-lock-released-twice", release.Span,
            $"`{quote(release)}` lets go of `{shown}` when it is no longer held - every way here let go of it already, on {before}, and none took it again - so {consequence}",
            Severity.Error, Confidence.Certain);
    }

    /// <summary>
    /// An instruction an exception can come out of: one that makes a call - other than the protocol's own lock, unlock
    /// and close, which are what is being followed. An exception carries the state from just before it.
    /// </summary>
    private bool MayThrow(Instruction instruction) => instruction switch
    {
        EvaluateInstruction { Value: Call { Callee: Member { MemberName: var method } } } when Acquires(method) || Releases(method) ||
            method is "close" or "Close" or "Dispose" or "Enter" or "Exit" => false,
        EvaluateInstruction { Value: Opaque { What: DeferredLock } } => false,
        AssignInstruction assign => Calls(assign.Value) || Calls(assign.Target),
        EvaluateInstruction evaluate => Calls(evaluate.Value),
        _ => false,
    };

    /// <summary>What Go's reader calls defer mu.Lock().</summary>
    internal const string DeferredLock = "deferred lock";

    private static bool Calls(Expr expression) => expression is Call or NewObject || IrWalk.Children(expression).Any(Calls);

    /// <summary>What a lock or file is held under: its own name, or the field's name when it belongs to this object.</summary>
    private static string? Owner(Expr receiver) => receiver switch
    {
        Name name => name.Identifier,
        Member { Target: Name { Identifier: "this" or "self" }, MemberName: var field } => field,
        _ => null,
    };

    /// <summary>
    /// The locks this function releases somewhere. A function that only takes a lock is taking it for whoever called it
    /// - threading's _acquire_restore does exactly that - so being left holding it is not a mistake.
    /// </summary>
    private HashSet<string> Released => _released ??= LocksOf(graph.Function, language, Releases).ToHashSet(StringComparer.Ordinal);

    private HashSet<string>? _released;

    /// <summary>
    /// Whether a lock left held is meant to be: another function is there to let go of it, or this one was called with it
    /// held - it lets go of it first, and takes it back before it returns, as a condition's wait does.
    /// </summary>
    private bool LeftHeldOnPurpose(string lockName) => elsewhere?.LetGoOnly.Contains(lockName) == true || HeldWhenCalled.Contains(lockName);

    private HashSet<string> HeldWhenCalled => _heldWhenCalled ??= IrWalk.Statements(graph.Function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within)
        .Select(expression => expression is Call { Callee: Member { Target: var owner, MemberName: var method } } && Owner(owner) is { } name && (Acquires(method) || Releases(method))
            ? (Lock: name, LetGo: Releases(method))
            : (Lock: "", LetGo: false))
        .Where(step => step.Lock.Length > 0)
        .GroupBy(step => step.Lock, StringComparer.Ordinal)
        .Where(steps => steps.First().LetGo)
        .Select(steps => steps.Key)
        .ToHashSet(StringComparer.Ordinal);

    private HashSet<string>? _heldWhenCalled;

    private bool Acquires(string method) => Acquires(method, language);

    private bool Releases(string method) => Releases(method, language);

    /// <summary>
    /// Whether a lock is not known to be one of Java's: a Mutex of Kotlin's coroutines has a lock and an unlock too, is let go of by whoever
    /// names its owner, and is not in the library Kotlin comes with.
    /// </summary>
    private bool IsOfCoroutines(Expr held) => language == SourceLanguage.Kotlin &&
        !(Owner(held) is { } name && AbstractChecks.DeclaredTypes(graph.Function).TryGetValue(name, out var type) && type.Name is "ReentrantLock" or "Lock" or "ReadLock" or "WriteLock");

    private static bool Acquires(string method, SourceLanguage language) =>
        language == SourceLanguage.Python ? method == "acquire" : method is "lock" or "lockInterruptibly" or "Lock" or "RLock";

    private static bool Releases(string method, SourceLanguage language) =>
        language == SourceLanguage.Python ? method == "release" : method is "unlock" or "Unlock" or "RUnlock";

    /// <summary>What a variable holds once it is closed: what it held before, the same on every way to here, or a file.</summary>
    private static Resource KindOf(State state, string name) =>
        state.TryGetValue(name, out var marks) && marks.Select(m => m.Kind).Distinct().ToList() is [var kind] ? kind : Resource.File;

    /// <summary>
    /// What opens something that has to be closed, and whether it is ready to use when made: a file or stream; a database
    /// connection, sqlite3.connect(...); or a socket - connected when made with where to connect to, socket.create_connection,
    /// new Socket(host, port), new TcpClient(host, port), and not yet connected when made with nothing, socket.socket(),
    /// new Socket(), new TcpClient().
    /// </summary>
    private (Resource Kind, bool Connected)? Opened(Expr value) => value switch
    {
        _ when Opens(value) => (Resource.File, true),
        Call call when openers?.Invoke(call) is not null => (Resource.File, true),
        Call { Callee: Member { Target: Name { Identifier: "sqlite3" }, MemberName: "connect" } } when IsPython => (Resource.Database, true),
        Call { Callee: Member { Target: Name { Identifier: "socket" }, MemberName: "socket" } } when IsPython => (Resource.Socket, false),
        Call { Callee: Member { Target: Name { Identifier: "socket" }, MemberName: "create_connection" } } when IsPython => (Resource.Socket, true),
        NewObject { Type.Name: "Socket", Arguments.Count: var given } when language == SourceLanguage.Java => (Resource.Socket, given > 0),
        NewObject { Type.Name: "TcpClient", Arguments.Count: var given } when language == SourceLanguage.CSharp => (Resource.Socket, given > 0),
        NewObject { Type.Name: "Socket" } when language == SourceLanguage.CSharp => (Resource.Socket, false),
        _ => null,
    };

    private bool Opens(Expr value) => OpensAFile(value, language) && !(elsewhere?.OpenIsItsOwn == true && value is Call { Callee: Name { Identifier: "open" } });

    /// <summary>
    /// Whether a function gives back a file it has just opened on every way it returns - return open(path), or a variable
    /// given open(path) once and returned, never closed and never made the file of a with or using block - and so is an
    /// <see cref="Opener"/>. A generator, an async function and a constructor are never one.
    /// </summary>
    public static Opener? OpenerOf(IrFunction function, SourceLanguage language)
    {
        if (function.IsGenerator || function.IsAsync || function.IsConstructor) return null;

        var statements = IrWalk.Statements(function.Body).ToList();
        var returns = statements.OfType<Return>().ToList();
        if (returns.Count == 0) return null;

        var (firstLine, writes) = (int.MaxValue, false);
        foreach (var returned in returns)
        {
            var opening = returned.Value switch
            {
                { } value when OpensAFile(value, language) => value,
                Name { Identifier: var name } => OpenedOnceAndKept(statements, name, language),
                _ => null,
            };
            if (opening is null || !new WhatAReaderReads(language, AbstractChecks.DeclaredTypes(function)).IsAFile(opening, _ => false)) return null;

            firstLine = Math.Min(firstLine, opening.Span.Line);
            writes |= OpensForWritingIn(opening, language);
        }

        return new Opener(IrText.AsWritten(function.FullName), firstLine, writes);
    }

    /// <summary>The value that opens a file, when the variable is given one once in the function and nothing there closes it or hands it to a with or using block.</summary>
    private static Expr? OpenedOnceAndKept(IReadOnlyList<Stmt> statements, string name, SourceLanguage language)
    {
        var given = statements.Select(statement => statement switch
            {
                Assign { Target: Name { Identifier: var target }, Value: var value } when target == name => value,
                Declare { Initial: { } initial } declared when declared.Variable == name => initial,
                Evaluate { Value: AssignValue { Target: Name { Identifier: var target }, Value: var value } } when target == name => value,
                _ => null,
            })
            .OfType<Expr>()
            .ToList();
        if (given is not [var opening] || !OpensAFile(opening, language)) return null;

        var closedOrBlocked = statements.Any(statement =>
            statement is Using used && (IrWalk.Names(used.Resource).Contains(name) || used.Variable is { } variable && IrWalk.Names(variable).Contains(name)) ||
            IrWalk.Expressions(statement).SelectMany(IrWalk.Within).Any(expression =>
                expression is Call { Callee: Member { Target: Name { Identifier: var owner }, MemberName: "close" or "Close" or "Dispose" } } && owner == name));
        return closedOrBlocked ? null : opening;
    }

    /// <summary>What opens a file or stream: open(...), new FileReader(...), File.OpenText(...) and their like.</summary>
    private static bool OpensAFile(Expr value, SourceLanguage language) => value switch
    {
        Call { Callee: Name { Identifier: "open" } } => language == SourceLanguage.Python,
        Call { Callee: Name { Identifier: "\\fopen" } } => language == SourceLanguage.Php,
        NewObject { Type.Name: "Scanner", Arguments: [{ Value: Member { Target: Name { Identifier: "System" }, MemberName: "in" } }] } => false,
        NewObject { Type.Name: "FileReader" or "FileWriter" or "BufferedReader" or "BufferedWriter" or "FileInputStream" or "FileOutputStream"
            or "PrintWriter" or "InputStreamReader" or "ObjectInputStream" or "ObjectOutputStream" or "Scanner" or "RandomAccessFile"
            or "StreamReader" or "StreamWriter" or "FileStream" or "BinaryReader" or "BinaryWriter" } =>
            // A browser's FileReader reads what it is handed: it holds no file open, and has no close.
            language is not (SourceLanguage.Python or SourceLanguage.JavaScript),
        Call { Callee: Member { Target: Name { Identifier: "File" }, MemberName: "OpenRead" or "OpenWrite" or "OpenText" or "CreateText" or "AppendText" or "Open" or "Create" } } =>
            language == SourceLanguage.CSharp,
        _ => false,
    };

    /// <summary>PHP's functions that work on an open file, each seen to refuse one that is closed with the same words.</summary>
    private static readonly HashSet<string> OnAnOpenFile = new(StringComparer.Ordinal)
    {
        "\\fgets", "\\fgetc", "\\fgetcsv", "\\fread", "\\fwrite", "\\fputs", "\\fputcsv", "\\feof", "\\ftell", "\\fseek", "\\rewind", "\\fflush",
        "\\ftruncate", "\\flock", "\\fstat", "\\fpassthru", "\\stream_get_contents", "\\stream_get_line", "\\fclose",
    };

    /// <summary>Every use of a tracked file inside an expression: a method called on it, or in PHP a function given it.</summary>
    private void Uses(State state, Expr expression, bool reporting)
    {
        if (language == SourceLanguage.Php && expression is Call { Callee: Name { Identifier: var works }, Arguments: [{ Value: Name { Identifier: var given } }, ..] } onIt && OnAnOpenFile.Contains(works))
            Use(state, given, onIt.Span, $"`{quote(onIt)}`", reporting);

        if (expression is Call { Callee: Member { Target: Name { Identifier: var owner }, MemberName: var method } } call)
            Use(state, owner, call.Span, $"`{quote(call)}`", reporting && method is not ("close" or "Close" or "Dispose" or "closed"), method);

        if (expression is NextItem { Items: Name { Identifier: var items } } next) Use(state, items, next.Span, $"the loop over `{IrText.AsWritten(items)}`", reporting);

        foreach (var child in IrWalk.Children(expression)) Uses(state, child, reporting);
    }

    private void Use(State state, string name, SourceSpan span, string what, bool reporting, string? method = null)
    {
        if (!reporting || !state.TryGetValue(name, out var marks) || marks.Count == 0) return;

        if (marks.All(m => m.Phase == Phase.Unconnected) && method is { } talking && SendsOrReceives(talking) && _reported.Add(span))
        {
            report("analysis-used-before-connect", span,
                $"`{IrText.AsWritten(name)}` was made on line {marks.Min(m => m.Line)} and is not connected yet, so {what} fails with {NotConnected(talking)}",
                Severity.Error, Confidence.Certain);
            return;
        }

        if (!marks.All(m => m.Phase == Phase.Closed)) return;
        if (!_reported.Add(span)) return;

        var closedAt = marks.Select(m => m.Line).Distinct().Order().ToList();
        var kind = KindOf(state, name);
        var failure = (kind, language) switch
        {
            (Resource.Database, _) => "sqlite3.ProgrammingError: Cannot operate on a closed database.",
            (Resource.Socket, SourceLanguage.Python) => "OSError",
            (Resource.Socket, SourceLanguage.Java) => "a SocketException (Socket is closed)",
            (_, SourceLanguage.Python) => "ValueError: I/O operation on closed file",
            (_, SourceLanguage.CSharp) => "an ObjectDisposedException",
            (_, SourceLanguage.Php) => "a TypeError: \"supplied resource is not a valid stream resource\"",
            (_, SourceLanguage.PowerShell) => "an ObjectDisposedException: \"Cannot read from a closed TextReader.\" or \"Cannot write to a closed TextWriter.\"",
            _ => "an IOException (Stream closed)",
        };

        report(kind == Resource.File ? "analysis-used-after-close" : "analysis-connection-used-after-close", span,
            $"`{IrText.AsWritten(name)}` was closed on line {string.Join(" or ", closedAt)}, so {what} fails with {failure}", Severity.Error, Confidence.Certain);
    }

    /// <summary>What sends or receives on a socket - which a socket not yet connected refuses; bind, listen and their like do not.</summary>
    private bool SendsOrReceives(string method) => language switch
    {
        SourceLanguage.Python => method is "send" or "sendall" or "recv" or "recv_into",
        SourceLanguage.Java => method is "getOutputStream" or "getInputStream",
        SourceLanguage.CSharp => method is "Send" or "Receive" or "GetStream",
        _ => false,
    };

    /// <summary>What sending or receiving on a socket not yet connected fails with, as Python 3.13, Java 21 and .NET 10 gave it.</summary>
    private string NotConnected(string method) => language switch
    {
        SourceLanguage.Python => "OSError",
        SourceLanguage.Java => "a SocketException (Socket is not connected)",
        _ when method == "GetStream" => "an InvalidOperationException (The operation is not allowed on non-connected sockets.)",
        _ => "a SocketException",
    };

    private void StillHeld(State state, Leave leave)
    {
        foreach (var (name, marks) in state)
        {
            var lockedFor = name.StartsWith("monitor ", StringComparison.Ordinal) ? name["monitor ".Length..] : name;
            if (!Released.Contains(lockedFor) || LeftHeldOnPurpose(lockedFor)) continue;

            foreach (var held in marks.Where(m => m.Phase == Phase.Held))
            {
                if (LetGoUnderTheSameTest(held.At, lockedFor) || !_reported.Add(held.At)) continue;
                var lockName = name.StartsWith("monitor ", StringComparison.Ordinal) ? name["monitor ".Length..] : name;
                report("analysis-lock-not-released", held.At,
                    $"The lock `{IrText.AsWritten(lockName)}` taken here is still held when the function returns on line {leave.Span.Line}, so everything else that needs it waits for ever",
                    Severity.Warning, Confidence.Likely);
            }
        }
    }

    /// <summary>
    /// Whether a lock taken inside an if is let go of inside a later one that asks the same: if (shared) mu.Lock(), and further down
    /// if (shared) mu.Unlock(). The way that takes it and passes the second by is not one the program goes.
    /// </summary>
    private bool LetGoUnderTheSameTest(SourceSpan takenAt, string lockName)
    {
        var (around, letGo) = (new List<(If Branch, bool Holds)>(), new List<(If Branch, bool Holds)>());

        void Look(IReadOnlyList<Stmt> statements, IReadOnlyList<(If Branch, bool Holds)> tests)
        {
            foreach (var statement in statements)
            {
                foreach (var call in IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<Call>())
                {
                    if (call.Span == takenAt) around.AddRange(tests);
                    if (call.Callee is Member { Target: var owner, MemberName: var method } && Releases(method) && Owner(owner) == lockName) letGo.AddRange(tests);
                }

                if (statement is If branch)
                {
                    Look(branch.Then, [.. tests, (branch, true)]);
                    Look(branch.Else, [.. tests, (branch, false)]);
                }
                else
                {
                    foreach (var inside in IrWalk.Blocks(statement)) Look(inside, tests);
                }
            }
        }

        Look(graph.Function.Body, []);
        return around.Any(taken => letGo.Any(released => released.Holds == taken.Holds && !ReferenceEquals(released.Branch, taken.Branch) &&
                                                         IrText.Of(released.Branch.Condition) == IrText.Of(taken.Branch.Condition)));
    }

    /// <summary>A call made while holding a lock, outside any try: if it throws, the unlock after it never runs.</summary>
    private void LeftByException(State state, Call call)
    {
        if (!Failures.CallsCanThrow(language)) return;

        foreach (var (name, marks) in state)
        {
            if (marks.Count == 0 || !marks.All(m => m.Phase == Phase.Held) || LeftHeldOnPurpose(name)) continue;

            var held = marks.First();
            if (!_reported.Add(held.At)) continue;

            var lockName = name.StartsWith("monitor ", StringComparison.Ordinal) ? name["monitor ".Length..] : name;
            report("analysis-lock-not-released", held.At,
                $"If `{quote(call)}` throws, the lock `{IrText.AsWritten(lockName)}` taken here is never released - release it in a finally block",
                Severity.Warning, Confidence.Possible);
        }
    }
}
