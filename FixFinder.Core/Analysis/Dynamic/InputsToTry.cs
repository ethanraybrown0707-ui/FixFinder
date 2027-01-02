using System.Globalization;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>One input tried, and what the program did with it.</summary>
/// <param name="Typed">The answers typed, one to each question the program asked.</param>
/// <param name="Printed">What it printed, as it printed it.</param>
/// <param name="StoppedWith">What stopped it, when something did: "ZeroDivisionError: division by zero".</param>
public sealed record InputTried(IReadOnlyList<string> Typed, IReadOnlyList<string> Printed, string? StoppedWith)
{
    /// <summary>For an input tried at an edge between two ways, which edge: "one below 70, where the way changes".</summary>
    public string? Edge { get; init; }

    /// <summary>The answers as a sentence says them: "70", "0 then 0", "an empty line" - with the edge, for one tried at one: "69 - one below 70, where the way changes -".</summary>
    public string TypedSaid => string.Join(" then ", Typed.Select(answer => answer.Length == 0 ? "an empty line" : answer)) + (Edge is { } edge ? $" - {edge} -" : "");
}

/// <summary>Answers typed at an edge between two ways: one below or one above an answer of one way, that takes another.</summary>
/// <param name="Answers">The answers, one to each question.</param>
/// <param name="Edge">Which edge it is: "one below 70, where the way changes".</param>
public sealed record EdgeAnswers(IReadOnlyList<string> Answers, string Edge);

/// <summary>
/// Inputs to try, to see what each way through a program does: for a program whose first code goes different ways on what
/// is typed, one set of answers for each way - worked out from the code, by following each way and solving for what takes
/// it - and the program run with each. For score = int(input()) and if score &gt;= 70 ... elif score &gt;= 50, the answers
/// are 70, 50 and 0, and the three runs print what each grade does. The first code is a Python file's or a C# file's
/// top-level code, else a C# Main or a Java main; what is typed is what input(), Console.ReadLine() and a Scanner's or a
/// reader's next, nextInt, nextDouble, nextLine or readLine give.
/// </summary>
/// <remarks>
/// Only for a program that asks all its questions in straight-line first code - not in a loop, a branch or another
/// function - so every way asks the same questions in the same order, and each answer goes to the question it was worked
/// out for. A way that the answers alone do not decide, one that goes through code FixFinder cannot see, and a run that
/// asks for more than it was given are left out.
/// </remarks>
public static class InputsToTry
{
    private const int MostTries = 6;

    /// <summary>The most answers tried at the edges between ways, after the ways' own.</summary>
    private const int MostEdgeTries = 6;

    /// <summary>How long one try is given: these are small runs, and there can be several.</summary>
    private static readonly TimeSpan TryTimeLimit = TimeSpan.FromSeconds(10);

    private static readonly ConstraintSolver Solver = new() { MostBranches = 60, MostPivots = 300 };

    /// <summary>The answers to type for each way through the file's first code that what is typed decides.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> AnswersFor(IrProgram program, string file) => WaysAndEdgesFor(program, file).Ways;

    /// <summary>
    /// The answers to type for each way through the file's first code that what is typed decides, and the answers at the
    /// edges between the ways: for each whole number a way's answers hold, the one below it and the one above it, when the
    /// answers with it take another way - by the ways' own constraints - and are not tried already. For if score &gt;= 70
    /// ... elif score &gt;= 50, the ways are 70, 50 and 0, and the edges 69 and 49 - one below each, where the way changes -
    /// and -1 nowhere, as 0 and -1 take the same way.
    /// </summary>
    public static (IReadOnlyList<IReadOnlyList<string>> Ways, IReadOnlyList<EdgeAnswers> Edges) WaysAndEdgesFor(IrProgram program, string file)
    {
        if (FirstCode(program, file) is not { } body || !AsksOnlyInStraightLine(program, body)) return ([], []);

        var isPython = program.Language == SourceLanguage.Python;
        var report = new SymbolicExecutor(CfgBuilder.Build(body), program.Language, IrWalk.LocalNames(body, isPython), Scopes.Volatile(program, body),
            isPython ? new Dictionary<string, IrType>() : AbstractChecks.DeclaredTypes(body))
        {
            KeepEnds = true,
            // The executor's steps and paths are what bound this search, as they did before the solver's work was counted
            // too; the time is only the executor's guard, a long one, so how busy the computer is does not decide how many
            // of the ways through are found.
            MostWork = long.MaxValue,
            Addresses = HandedAddresses.Of(body, program),
            OwnTypes = program.Classes.Select(type => type.Name).ToHashSet(StringComparer.Ordinal),
        }.Explore();
        if (report.Symbols is not { } symbols) return ([], []);

        var answerSets = new List<IReadOnlyList<string>>();
        var ways = new List<(IReadOnlyList<Constraint> Constraints, IReadOnlyDictionary<int, Rational> Model)>();
        foreach (var end in report.Ends)
        {
            if (answerSets.Count >= MostTries) break;
            if (end.Approximated || end.OutsideDecided) continue;
            // A way chosen by what is typed - at a branch, or at a line that fails for some answers and not others.
            if (!end.Constraints.SelectMany(constraint => constraint.Term.Symbols).Any(id => symbols[id].TypedAt is not null)) continue;

            var solved = Solver.Check(end.Constraints, symbols.IsWhole);
            if (!solved.IsSatisfiable || solved.Model is not { } model) continue;

            var answers = Answers(symbols, model);
            if (answers.Count > 0 && !answerSets.Any(known => known.SequenceEqual(answers)))
            {
                answerSets.Add(answers);
                ways.Add((end.Constraints, model));
            }
        }

        return answerSets.Count > 1 ? (answerSets, EdgesBetween(ways, symbols, answerSets)) : ([], []);
    }

    /// <summary>
    /// The answers one below and one above each whole number typed on each way, that the constraints of another way, and
    /// not its own, hold for - the edges where the way changes - none of them answers already tried.
    /// </summary>
    private static IReadOnlyList<EdgeAnswers> EdgesBetween(IReadOnlyList<(IReadOnlyList<Constraint> Constraints, IReadOnlyDictionary<int, Rational> Model)> ways,
        SymbolTable symbols, IReadOnlyList<IReadOnlyList<string>> answerSets)
    {
        var edges = new List<EdgeAnswers>();
        for (var wayIndex = 0; wayIndex < ways.Count && edges.Count < MostEdgeTries; wayIndex++)
        {
            var (constraints, model) = ways[wayIndex];
            var wholeTyped = model.Keys.Where(id => symbols[id] is { TypedAt: not null, Origin: SymbolOrigin.Input, IsWhole: true }).Order();

            foreach (var id in wholeTyped)
            {
                foreach (var step in new[] { -1, 1 })
                {
                    if (edges.Count >= MostEdgeTries) break;

                    var neighbour = new Dictionary<int, Rational>(model) { [id] = model[id] + (Rational)step };
                    var takesItsOwnWay = constraints.All(constraint => constraint.HoldsFor(neighbour));
                    var takesAnotherWay = ways.Where((_, other) => other != wayIndex).Any(other => other.Constraints.All(constraint => constraint.HoldsFor(neighbour)));
                    if (takesItsOwnWay || !takesAnotherWay) continue;

                    var answers = Answers(symbols, neighbour);
                    if (answerSets.Any(known => known.SequenceEqual(answers)) || edges.Any(known => known.Answers.SequenceEqual(answers))) continue;

                    var value = model[id].Numerator.ToString(CultureInfo.InvariantCulture);
                    edges.Add(new EdgeAnswers(answers, $"one {(step < 0 ? "below" : "above")} {value}, where the way changes"));
                }
            }
        }

        return edges;
    }

    /// <summary>
    /// Runs the program once with each set of answers, as the check ran it - its own Python, Java or .NET, folder and
    /// environment - and keeps what each printed. A try that ran out of answers, or out of time, is left out: it shows
    /// nothing about its way.
    /// </summary>
    /// <param name="edges">Answers at the edges between the ways, tried after them, each said with its edge.</param>
    public static async Task<IReadOnlyList<InputTried>> TryAsync(TargetSpec spec, IReadOnlyList<IReadOnlyList<string>> answerSets, CancellationToken cancellation,
        IReadOnlyList<EdgeAnswers>? edges = null)
    {
        var tried = new List<InputTried>();
        var toTry = answerSets.Select(answers => (Answers: answers, Edge: (string?)null)).Concat((edges ?? []).Select(edge => (edge.Answers, (string?)edge.Edge)));

        foreach (var (answers, edge) in toTry)
        {
            var typed = spec.WithInput(string.Concat(answers.Select(answer => answer + "\n")));
            var run = await new TargetRunner().RunAsync(typed.WithTimeout(TryTimeLimit), cancellation);

            // On a busy computer even a small run can be stopped for time - a CI runner once took longer than ten seconds over
            // one - which shows nothing of the way it takes: it is run again, once, with three times as long. One that still
            // does not finish is left out.
            if (run.Outcome == RunOutcome.TimedOut) run = await new TargetRunner().RunAsync(typed.WithTimeout(TryTimeLimit * 3), cancellation);
            if (run.Outcome == RunOutcome.TimedOut) continue;

            // A run that never started the program shows nothing of what it does: Windows refusing what was built, or a launcher
            // that could not find it. Nor does one that asked for more than it was given - an EOFError, a Scanner's
            // NoSuchElementException, a ReadLine that gave null.
            if (run.Outcome == RunOutcome.LaunchFailed || Engine.FixFinderSession.WindowsRefused(run) is not null ||
                run.Error?.ShortExceptionType == Parsing.Parsers.JavaStackTraceParser.LauncherError ||
                run.Error is { } failure && Engine.FixFinderSession.AskedForInput(failure, run.Lines, typed.WorkingDirectory, nothingTyped: false)) continue;

            var printed = run.Lines.Where(line => line.Stream == StreamKind.StdOut).Select(line => line.Text).ToList();
            var stopped = run.Error is { } error ? (error.Message is { Length: > 0 } message ? $"{error.ShortExceptionType ?? error.ExceptionType}: {message}" : error.Summary) : null;
            tried.Add(new InputTried(answers, printed, stopped) { Edge = edge });
        }

        // Inputs that all did the same show nothing a reader could compare.
        return tried.Select(each => (string.Join("\n", each.Printed), each.StoppedWith)).Distinct().Count() > 1 ? tried : [];
    }

    /// <summary>
    /// The code a run of the file starts with: a Python file's top-level code; a C# file's top-level statements, or else
    /// its static Main; a Java file's static main. Null for any other language, or a file without it.
    /// </summary>
    private static IrFunction? FirstCode(IrProgram program, string file)
    {
        var fullPath = Path.GetFullPath(file);
        var inFile = program.AllFunctions.Where(function => string.Equals(Path.GetFullPath(function.Span.File), fullPath, StringComparison.OrdinalIgnoreCase)).ToList();
        IrFunction? StaticNamed(string name) => inFile.FirstOrDefault(function => function.Name == name && function.IsStatic && function.Owner is not null);

        return program.Language switch
        {
            SourceLanguage.Python => inFile.FirstOrDefault(function => function.Name == IrFunction.ModuleBody),
            SourceLanguage.CSharp => inFile.FirstOrDefault(function => function.Name == IrFunction.ModuleBody) ?? StaticNamed("Main"),
            SourceLanguage.Java => StaticNamed("main"),
            SourceLanguage.Kotlin => inFile.FirstOrDefault(function => function.Name == "main" && function.IsStatic),
            SourceLanguage.Swift => inFile.FirstOrDefault(function => function.Name == IrFunction.ModuleBody) ?? StaticNamed("main"),
            _ => null,
        };
    }

    /// <summary>Whether an expression asks for what is typed, in the program's own language: the reads the executor follows.</summary>
    internal static bool Asks(Expr expression, SourceLanguage language) => (language, expression) switch
    {
        (SourceLanguage.Python, Call { Callee: Name { Identifier: "input" } }) => true,
        (SourceLanguage.CSharp, Call { Callee: Member { Target: Name { Identifier: "Console" }, MemberName: "ReadLine" } }) => true,
        (SourceLanguage.Kotlin, Call { Callee: Name { Identifier: "readln" or "readLine" or "readlnOrNull" }, Arguments.Count: 0 }) => true,
        (SourceLanguage.Swift, Call { Callee: Name { Identifier: "readLine" }, Arguments.Count: 0 }) => true,
        (SourceLanguage.Java or SourceLanguage.Kotlin, Call { Callee: Member { MemberName: var read }, ReadsIn: ReadIn.NotSaid }) =>
            read is "next" or "nextInt" or "nextLong" or "nextShort" or "nextByte" or "nextDouble" or "nextFloat" or "nextLine" or "readLine",
        _ => false,
    };

    /// <summary>
    /// Whether every question the program asks is asked in its first code, in a statement that runs once: not in a loop, a
    /// branch's body, or another function, where how many are asked, and in what order, depends on the way.
    /// </summary>
    private static bool AsksOnlyInStraightLine(IrProgram program, IrFunction body)
    {
        int Asked(IEnumerable<Expr> expressions) => expressions.SelectMany(IrWalk.Within).Count(expression => Asks(expression, program.Language));

        var everywhere = Asked(IrWalk.Statements(body.Body).SelectMany(IrWalk.Expressions));
        var straight = Asked(body.Body.Where(statement => statement is Evaluate or Assign or Declare or If).SelectMany(IrWalk.Expressions));
        var elsewhere = program.AllFunctions.Where(function => function != body)
            .Sum(function => Asked(IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions)));

        return everywhere > 0 && everywhere == straight && elsewhere == 0;
    }

    /// <summary>
    /// One answer to each question, in the order they are asked: the number a question was turned into when there is one -
    /// int(input()) - else text of the length worked out, else an empty line.
    /// </summary>
    private static List<string> Answers(SymbolTable symbols, IReadOnlyDictionary<int, Rational> model)
    {
        var typed = Enumerable.Range(0, symbols.Count).Select(id => symbols[id]).Where(symbol => symbol.TypedAt is not null)
            .GroupBy(symbol => (Line: symbol.TypedAt!.Value, symbol.Occurrence))
            .OrderBy(question => question.Key.Line).ThenBy(question => question.Key.Occurrence);

        var answers = new List<string>();
        foreach (var question in typed)
        {
            var number = question.FirstOrDefault(symbol => symbol.Origin == SymbolOrigin.Input);
            var length = question.FirstOrDefault(symbol => symbol.Origin == SymbolOrigin.TextLength);

            if (number is not null)
            {
                var value = model.GetValueOrDefault(number.Id, Rational.Zero);
                answers.Add(number.IsWhole || value.IsInteger
                    ? value.Numerator.ToString(CultureInfo.InvariantCulture)
                    : value.ToDouble().ToString("R", CultureInfo.InvariantCulture));
            }
            else
            {
                var characters = length is null ? 0 : (int)Math.Min(20, Math.Max(0, model.GetValueOrDefault(length.Id, Rational.Zero).ToDouble()));
                answers.Add(new string('x', characters));
            }
        }

        return answers;
    }
}
