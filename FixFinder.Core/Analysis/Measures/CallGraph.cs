using System.Runtime.CompilerServices;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>A call the code makes plainly to one of the program's own functions: the function it is in, the one it runs, and where.</summary>
public sealed record CallMade(IrFunction Caller, IrFunction Callee, SourceSpan At);

/// <summary>One function that comes to call another: itself, or through the functions it calls - and the call it makes on the way.</summary>
/// <param name="Through">The function it calls on the way, when it calls the one asked about through another; null when it calls it itself.</param>
public sealed record CalledBy(IrFunction Caller, SourceSpan At, IrFunction? Through);

/// <summary>
/// Which of the program's own functions call which, from the calls the code makes plainly, as <see cref="CallTargets"/>
/// resolves them: a function called by name, a method called on self or this, a class's static method, and those another
/// file of the program has imported. A call it leaves unresolved - two functions of one name, a name given another value,
/// a function handed in as a value - is not in the graph, so the graph holds only calls that are certainly made where the
/// code says; a function calling itself is left out, as that reaches nothing beyond it. A call inside a Python
/// comprehension or lambda is one the function it is written in makes - [mark(v) for v in values] and key=lambda v:
/// mark(v) are calls of mark - but not one through the comprehension's own variable or the lambda's parameter, f(v) for
/// f in steps or lambda f: f(1). A call in a parameter's default is made where the language works the default out: in
/// JavaScript, each time the function is called, so by the function itself; in Python, once, as the def, the class or
/// the lambda is run, so by the code it is written in - which Python's reader keeps beside that code.
/// </summary>
public sealed class CallGraph
{
    /// <summary>How many calls away a caller is looked for: far enough for a chain of helpers, near enough to stay readable.</summary>
    public const int FarthestCaller = 4;

    /// <summary>The most callers said of one function; past it, they are counted.</summary>
    public const int MostCallersSaid = 6;

    private readonly ILookup<IrFunction, CallMade> _callsInto;

    private CallGraph(IReadOnlyList<CallMade> calls)
    {
        Calls = calls;
        _callsInto = calls.ToLookup(call => call.Callee, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
    }

    /// <summary>Every call the graph holds, in the order the functions and their code are written.</summary>
    public IReadOnlyList<CallMade> Calls { get; }

    public static CallGraph Of(IrProgram program)
    {
        var targets = new CallTargets(program);
        var calls = new List<CallMade>();

        foreach (var function in program.AllFunctions)
        {
            var locals = IrWalk.LocalNames(function, assigningDeclares: program.Language == SourceLanguage.Python);
            var inItsDefaults = DefaultsWorkedOutAtEachCall(program, function).SelectMany(IrWalk.WithinAndApart)
                .DistinctBy(each => each.Expression, ReferenceEqualityComparer.Instance as IEqualityComparer<Expr>);
            var callsInIt = inItsDefaults.Concat(IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.WithinAndApart))
                .Where(each => each.Expression is Call);

            foreach (var (expression, boundAround) in callsInIt)
            {
                var call = (Call)expression;

                // A call through a comprehension's own variable or a lambda's parameter - f(x) for f in steps, lambda f: f(1) - runs a value, not a function named so.
                if (boundAround.Count > 0 && NameItStartsFrom(call.Callee) is { } name && boundAround.Contains(name)) continue;
                if (targets.Resolve(call, function, locals) is not { } target || ReferenceEquals(target.Function, function)) continue;
                calls.Add(new CallMade(function, target.Function, call.Span));
            }
        }

        return new CallGraph(calls);
    }

    /// <summary>
    /// The defaults of a function's parameters that are worked out each time it is called, in the order written - every
    /// one but in Python, which works a def's defaults out once, where the def is written; C#'s are constants, with no call
    /// in them. One default given to a parameter written as a pattern, function show({ size, colour } = settings()), is
    /// each of its names' default, and is the same call each time, so the calls found are taken once each.
    /// </summary>
    private static IEnumerable<Expr> DefaultsWorkedOutAtEachCall(IrProgram program, IrFunction function) =>
        program.Language == SourceLanguage.Python ? [] : function.Parameters.Select(parameter => parameter.Default).OfType<Expr>();

    /// <summary>The name a callee starts from: total of total(), item of item.total() or item.parts.total(); null for anything else.</summary>
    private static string? NameItStartsFrom(Expr callee) => callee switch
    {
        Name { Identifier: var name } => name,
        Member { Target: var holder } => NameItStartsFrom(holder),
        _ => null,
    };

    /// <summary>The calls made into a function, each where it is made.</summary>
    public IReadOnlyList<CallMade> CallsInto(IrFunction function) => [.. _callsInto[function]];

    /// <summary>
    /// The functions that come to call this one - those that call it themselves first, then those that call them, out to
    /// <see cref="FarthestCaller"/> calls away - each once, at the first call of it found.
    /// </summary>
    public IReadOnlyList<CalledBy> CallersOf(IrFunction function)
    {
        var found = new List<CalledBy>();
        var seen = new HashSet<IrFunction>(ReferenceEqualityComparer.Instance) { function };
        var reached = new List<IrFunction> { function };

        for (var distance = 1; distance <= FarthestCaller && reached.Count > 0; distance++)
        {
            var next = new List<IrFunction>();
            foreach (var called in reached)
            {
                foreach (var call in _callsInto[called])
                {
                    if (!seen.Add(call.Caller)) continue;
                    found.Add(new CalledBy(call.Caller, call.At, ReferenceEquals(called, function) ? null : called));
                    next.Add(call.Caller);
                }
            }

            reached = next;
        }

        return found;
    }

    /// <summary>
    /// The function of the program a line of a file is in: the innermost one whose code holds it, or the code at the top
    /// of the file when no function does; null for a file the program does not hold. One that begins on the line itself -
    /// a lambda written on it, (a, b) =&gt; a + b - is taken only when no function holding the line begins above it, as a
    /// line tells no more than that, and the line is the enclosing function's too.
    /// </summary>
    public static IrFunction? FunctionAt(IrProgram program, string file, int line)
    {
        var functionsByFile = FunctionsByFileOf(program);
        if (functionsByFile.Count == 0 || !functionsByFile.TryGetValue(Path.GetFullPath(file), out var inFile)) return null;

        var holding = inFile.Where(functionInFile => functionInFile.Function.Name != IrFunction.ModuleBody && functionInFile.Function.Span.Line <= line && line <= functionInFile.LastLine)
            .OrderBy(functionInFile => functionInFile.Function.Span.Line == line).ThenByDescending(functionInFile => functionInFile.Function.Span.Line).Select(functionInFile => functionInFile.Function).FirstOrDefault();

        return holding ?? inFile.Select(functionInFile => functionInFile.Function).FirstOrDefault(function => function.Name == IrFunction.ModuleBody);
    }

    /// <summary>
    /// Each program's functions by the full path of their file, in the order the program lists them, each with its last
    /// line: worked out once for a program, as a check asks which function a line is in for every finding it has.
    /// </summary>
    private static readonly ConditionalWeakTable<IrProgram, Dictionary<string, List<(IrFunction Function, int LastLine)>>> FunctionsByFile = new();

    private static Dictionary<string, List<(IrFunction Function, int LastLine)>> FunctionsByFileOf(IrProgram program) =>
        FunctionsByFile.GetValue(program, indexedProgram => indexedProgram.AllFunctions
            .GroupBy(function => Path.GetFullPath(function.Span.File), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(file => file.Key, file => file.Select(function => (function, LastLine(function))).ToList(), StringComparer.OrdinalIgnoreCase));

    /// <summary>The last line of a function's code: where its reader says it ends, or the last line any of its statements is on.</summary>
    public static int LastLine(IrFunction function)
    {
        var lastStatement = IrWalk.Statements(function.Body).Select(statement => Math.Max(statement.Span.Line, statement.Span.EndLine)).DefaultIfEmpty(function.Span.Line).Max();
        return Math.Max(function.Span.EndLine, lastStatement);
    }

    /// <summary>
    /// What calls the function a finding's line is in, in words, nearest first: "`report`, on line 14", or "the code at the
    /// top of grades.py, on line 20, through `report`" - nothing when the line is in no function, or nothing calls it.
    /// </summary>
    public IReadOnlyList<string> CallersSaid(IrProgram program, string file, int line)
    {
        if (FunctionAt(program, file, line) is not { } function || function.Name == IrFunction.ModuleBody) return [];

        var callers = CallersOf(function);
        var said = callers.Take(MostCallersSaid).Select(caller =>
            $"{NameOf(caller.Caller)}, on line {caller.At.Line}{(Path.GetFullPath(caller.At.File).Equals(Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase) ? "" : $" of {Path.GetFileName(caller.At.File)}")}" +
            (caller.Through is { } through ? $", through {NameOf(through)}" : "")).ToList();
        if (callers.Count > MostCallersSaid) said.Add($"and {callers.Count - MostCallersSaid} more");
        return said;
    }

    /// <summary>The most functions listed as relied on.</summary>
    public const int MostReliedOnSaid = 5;

    /// <summary>The most callers of a function named in its line of the list; past it, they are counted.</summary>
    private const int MostCallersNamed = 3;

    /// <summary>
    /// The functions of <paramref name="chosenFile"/> the rest of the program relies on most, most first, each in words -
    /// "`average` on line 1: called from 3 places, by `report` and `main`, and through them by 1 more" - ranked by how much
    /// of the program reaches them, out to <see cref="FarthestCaller"/> calls away, then by how many places call them. Only
    /// a function called from two places or more, or reached by two callers or more, is listed.
    /// </summary>
    public IReadOnlyList<string> MostReliedOn(IrProgram program, string? chosenFile)
    {
        bool InChosenFile(IrFunction function) => chosenFile is null ||
            string.Equals(Path.GetFullPath(function.Span.File), Path.GetFullPath(chosenFile), StringComparison.OrdinalIgnoreCase);

        var measured = program.AllFunctions
            .Where(function => function.Name != IrFunction.ModuleBody && InChosenFile(function))
            .Select(function => (Function: function, Calls: _callsInto[function].ToList(), Reached: CallersOf(function)))
            .Where(relied => relied.Calls.Count >= 2 || relied.Reached.Count >= 2)
            .OrderByDescending(relied => relied.Reached.Count).ThenByDescending(relied => relied.Calls.Count).ThenBy(relied => relied.Function.Span.Line)
            .Take(MostReliedOnSaid);

        return [.. measured.Select(relied => ReliedOnSaid(relied.Function, relied.Calls, relied.Reached))];
    }

    private static string ReliedOnSaid(IrFunction function, IReadOnlyList<CallMade> calls, IReadOnlyList<CalledBy> reached)
    {
        var direct = reached.Where(caller => caller.Through is null).Select(caller => NameOf(caller.Caller)).ToList();
        var named = direct.Count > MostCallersNamed
            ? $"{string.Join(", ", direct.Take(MostCallersNamed))} and {direct.Count - MostCallersNamed} more"
            : direct.Count == 1 ? direct[0] : $"{string.Join(", ", direct.SkipLast(1))} and {direct[^1]}";
        var through = reached.Count - direct.Count;

        return $"{NameOf(function)} on line {function.Span.Line}: called from {calls.Count} {(calls.Count == 1 ? "place" : "places")}, by {named}" +
               (through > 0 ? $", and through {(direct.Count == 1 ? "it" : "them")} by {through} more" : "");
    }

    /// <summary>A function as a person reads it: its name as code - with its class, for a method - or the code at the top of its file.</summary>
    public static string NameOf(IrFunction function) => function.Name == IrFunction.ModuleBody
        ? $"the code at the top of {Path.GetFileName(function.Span.File)}"
        : function.Name.Contains(' ', StringComparison.Ordinal) ? $"the {function.Name}" : $"`{function.FullName}`";
}
