using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>One thing that raised or lowered a function's suspicion: the plan's name for it, its line, and its points.</summary>
/// <param name="Signal">The V8 plan's name for the signal: "proof candidate", "verified safe behaviour".</param>
/// <param name="Line">The line it was found on, or null for one of the whole function.</param>
/// <param name="Points">What the plan gives it: above zero raises the suspicion, below lowers it.</param>
public sealed record SuspicionSignal(string Signal, int? Line, int Points)
{
    /// <summary>As the list says it: "proof candidate on line 4 (+30)", "verified safe behaviour (-20)".</summary>
    public string Said => $"{Signal}{(Line is { } line ? $" on line {line}" : "")} ({(Points > 0 ? "+" : "")}{Points})";
}

/// <summary>How a failure was shown, which is the plan's proof of incorrectness.</summary>
public enum FailureShown
{
    /// <summary>A run of the failing input worked out broke as it was worked out to.</summary>
    ByARunOfWhatWasWorkedOut,

    /// <summary>A trial of an algorithm recognised got an answer wrong.</summary>
    ByATrial,

    /// <summary>The program's own run stopped there with an error.</summary>
    ByTheProgramsRun,
}

/// <summary>How suspicious one function is: its signals' points added up, kept from 0 to 100.</summary>
public sealed record FunctionSuspicion(IrFunction Function, int Score, IReadOnlyList<SuspicionSignal> Signals)
{
    /// <summary>The function's line of the list: "`average` on line 1: 75 of 100 - proof candidate on line 4 (+30), ...".</summary>
    public string Said => $"{CallGraph.NameOf(Function)} on line {Function.Span.Line}: {Score} of 100 - {string.Join(", ", Signals.Select(signal => signal.Said))}";
}

/// <summary>
/// How suspicious each function of the file checked looks - the V8 plan's suspicion engine: the signals the plan names, as
/// far as Axiom's findings and its reading of the code show them, each with the points the plan gives it, added up and kept
/// from 0 to 100. A failure shown - a run that broke as the analysis said, a trial that got an answer wrong, the program's
/// own run stopping there - is the plan's proof of incorrectness, +100; a run given every value a failure was worked out
/// for that went to its end is a proof failure, -15; an algorithm whose trial got every answer right is verified safe
/// behaviour, -20.
/// </summary>
/// <remarks>
/// Only the plan's signals count, each from what Axiom found: a mistake of a kind the plan gives no signal for - a loop that
/// never ends, numbers with fractions compared with == - adds nothing here, and a compiler's refusal neither, as code that
/// does not build is not suspicious but broken. What a signal is read from is said beside each: the findings' rules, a
/// failing input worked out, a run, a trial, a root cause followed, and how deep the function's code nests.
/// </remarks>
public static class Suspicion
{
    /// <summary>The most functions listed, the most suspicious first.</summary>
    public const int MostSaid = 5;

    /// <summary>
    /// How many levels deep a function's ifs, loops, switches and trys may nest before it nests deeply: 3, the most
    /// SonarQube's rule on nesting (S134) allows by default; an else if counts at the if's own level.
    /// </summary>
    public const int DeepestNestingAllowed = 3;

    private const int ProofCandidatePoints = 30;
    private const int FinancialErrorPoints = 40;
    private const int DeepNestingPoints = 10;

    public const string LostMutationSignal = "lost mutation";
    public const string DiscardedStateChangeSignal = "discarded state change";
    public const string SecuritySignal = "potential security issue";
    public const string DataCorruptionSignal = "potential data corruption";

    /// <summary>How the signal of a problem in a function whose names say money begins: the plan's potential financial error.</summary>
    public const string FinancialErrorSignal = "potential financial error";

    /// <summary>How the signal of a failure a run showed begins: the plan's proof of incorrectness.</summary>
    public const string ProofOfIncorrectnessSignal = "proof of incorrectness";

    /// <summary>The plan's signals, each with its points, and the rules - by the end of their name - that show it.</summary>
    private static readonly (string Signal, int Points, string[] RuleEndings)[] SignalsByRule =
    [
        ("wrong variable candidate", 15, ["-wrong-value-used", "-misspelt-name", "-operands-taken-backwards", "analysis-parameter-ignored"]),
        ("wrong object candidate", 15, ["-wrong-list"]),
        (LostMutationSignal, 15, ["-result-discarded", "-new-node-lost", "-swap-loses-value", "-memo-never-kept", "python-in-place-result", "python-sorted-not-sort"]),
        (DiscardedStateChangeSignal, 15, ["analysis-overwritten-before-read", "-best-overwritten", "-reset-in-loop", "-sum-never-started-again"]),
        ("unexpected return logic", 10, ["-returns-nothing-sometimes", "-print-instead-of-return", "-return-in-loop", "-return-print", "analysis-same-answer-always"]),
        ("invalid state transition", 20, ["analysis-used-after-close", "analysis-connection-used-after-close", "analysis-used-before-connect", "analysis-thread-started-twice",
                                          "analysis-join-before-start", "analysis-read-before-join", "analysis-lock-reacquired", "analysis-wait-without-lock"]),
        ("assumption violation", 20, ["analysis-contract-broken", "analysis-type-hint-broken", "analysis-assert-always-fails", "analysis-wrong-arguments"]),
        ("dead branch", 8, ["-branch-never-reached", "-handler-never-reached", "analysis-never-true"]),
        ("constant condition", 8, ["analysis-always-true", "-or-constant", "-duplicate-condition"]),
        ("unreachable code", 8, ["-unreachable-code", "-code-after-return"]),
        ("duplicate logic", 5, ["analysis-duplicate-function"]),
        ("abnormal dataflow", 15, ["analysis-uninitialised-read", "analysis-stale-read", "analysis-count-out-of-step", "analysis-flag-never-set",
                                   "analysis-changed-while-looping", "-modified-while-looping", "analysis-null-used", "analysis-division-by-zero",
                                   "analysis-index-out-of-range", "analysis-empty-collection", "analysis-not-a-number", "analysis-integer-overflow", "analysis-fixed-size-array",
                                   "analysis-below-zero"]),
        ("circular dependency", 10, ["analysis-circular-import"]),
        ("copy-paste candidate", 10, ["-copied-line"]),
        (SecuritySignal, 40, ["analysis-code-injection", "analysis-command-injection", "analysis-sql-injection", "analysis-page-injection"]),
        (DataCorruptionSignal, 40, ["analysis-data-race", "analysis-lost-update", "analysis-use-after-free", "analysis-double-free", "analysis-dangling-pointer"]),
    ];

    /// <summary>
    /// The functions of <paramref name="chosenFile"/> - every file's when none is named - the most suspicious first, at most
    /// <see cref="MostSaid"/>, and none whose signals came to nothing.
    /// </summary>
    public static IReadOnlyList<FunctionSuspicion> Of(IrProgram program, string? chosenFile, IReadOnlyList<Finding> findings, IReadOnlyList<AlgorithmSeen> recognised) =>
        [.. Measured(program, findings, recognised)
            .Where(measured => (chosenFile is null || SameFile(measured.Function.Span.File, chosenFile)) && measured.Score > 0)
            .OrderByDescending(measured => measured.Score).ThenBy(measured => measured.Function.Span.Line)
            .Take(MostSaid)];

    /// <summary>Every function of the program that can be scored - not the code at the top of a file, nor a lambda - with its signals.</summary>
    public static IReadOnlyList<FunctionSuspicion> Measured(IrProgram program, IReadOnlyList<Finding> findings, IReadOnlyList<AlgorithmSeen> recognised)
    {
        var signalsOf = program.AllFunctions.Where(Scorable).ToDictionary(function => function, _ => new List<SuspicionSignal>(),
            ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);

        foreach (var finding in findings.Where(finding => finding.Line is not null && finding.Kind != FindingKind.Syntax))
        {
            if (CallGraph.FunctionAt(program, finding.File, finding.Line!.Value) is not { } function || !signalsOf.TryGetValue(function, out var signals)) continue;
            signals.AddRange(SignalsOf(finding, function));
        }

        foreach (var (function, signals) in signalsOf)
        {
            if (DeepestNesting(function.Body) is var depth && depth > DeepestNestingAllowed)
                signals.Insert(0, new SuspicionSignal($"deep nesting, {depth} levels", null, DeepNestingPoints));

            // An algorithm its trial found right in every answer - no finding of a wrong answer on its line - is verified safe.
            if (recognised.Any(seen => seen.Tried is { Length: > 0 } && seen.Function == function.Name && SameFile(seen.File, function.Span.File) &&
                                       !findings.Any(finding => finding.RuleId.StartsWith("algorithm-", StringComparison.Ordinal) && finding.Line == seen.Line &&
                                                                SameFile(finding.File, seen.File))))
                signals.Add(new SuspicionSignal("verified safe behaviour, its trial right in every answer", null, -20));
        }

        return [.. signalsOf.Select(each => new FunctionSuspicion(each.Key, Math.Clamp(each.Value.Sum(signal => signal.Points), 0, 100), each.Value))];
    }

    /// <summary>How a failure in the finding was shown - by a run, a trial or the program's own run - or null when none was.</summary>
    public static FailureShown? ShownBy(Finding finding) =>
        finding.Confirmation is { Length: > 0 } ? FailureShown.ByARunOfWhatWasWorkedOut
        : finding.RuleId.StartsWith("algorithm-", StringComparison.Ordinal) && finding.RuleId.EndsWith("-wrong", StringComparison.Ordinal) ? FailureShown.ByATrial
        : finding.Error is not null && finding.Severity == Severity.Error ? FailureShown.ByTheProgramsRun
        : null;

    /// <summary>The plan's signals a finding's rule shows, by their names: "lost mutation".</summary>
    public static IEnumerable<string> SignalsOfRule(string ruleId) =>
        SignalsByRule.Where(signal => RuleShows(ruleId, signal.RuleEndings)).Select(signal => signal.Signal);

    private static bool RuleShows(string ruleId, string[] ruleEndings) =>
        ruleEndings.Any(ending => ruleId == ending || ruleId.EndsWith(ending, StringComparison.Ordinal));

    /// <summary>The signals one finding shows, in the plan's names and points.</summary>
    private static IEnumerable<SuspicionSignal> SignalsOf(Finding finding, IrFunction function)
    {
        var line = finding.Line;

        // A failure shown by a run: the plan's emergency, proof of incorrectness generated.
        switch (ShownBy(finding))
        {
            case FailureShown.ByARunOfWhatWasWorkedOut:
                yield return new SuspicionSignal($"{ProofOfIncorrectnessSignal}, a run broke as worked out", line, 100);
                break;
            case FailureShown.ByATrial:
                yield return new SuspicionSignal("behavioural contradiction", line, 20);
                yield return new SuspicionSignal($"{ProofOfIncorrectnessSignal}, a trial's answer wrong", line, 100);
                break;
            case FailureShown.ByTheProgramsRun:
                yield return new SuspicionSignal($"{ProofOfIncorrectnessSignal}, the program's run stopped here", line, 100);
                break;
        }

        if (finding.Contested is { Length: > 0 }) yield return new SuspicionSignal("proof failure, a run with every value worked out went to its end", line, -15);
        else if (finding.Witness is { Length: > 0 } && finding.Confirmation is null) yield return new SuspicionSignal("proof candidate", line, ProofCandidatePoints);

        if (finding.RootCause is not null) yield return new SuspicionSignal("root cause candidate", finding.RootCause.IntroducedLine, 25);

        foreach (var (signal, points, endings) in SignalsByRule)
            if (RuleShows(finding.RuleId, endings))
                yield return new SuspicionSignal(signal, line, points);

        // A problem in a function whose names say it handles money is the plan's potential financial error.
        if (finding.Severity is Severity.Error or Severity.Warning && Sensitivity.NamedIn(function).FirstOrDefault(kind => kind.Kind == "money") is { } money)
            yield return new SuspicionSignal($"{FinancialErrorSignal}, its names say money (`{money.Name}`)", line, FinancialErrorPoints);
    }

    /// <summary>
    /// How suspicious a function looks before anything is run, from the analysis's findings in it alone: a failing input worked
    /// out, a proof candidate, +30; the plan's signals each finding's rule shows; a problem in a function whose names say
    /// money, +40; and code nested too deep, +10 - kept from 0 to 100. What only a run, a trial or a root cause followed shows
    /// is not known yet.
    /// </summary>
    public static int BeforeAnyRun(IrFunction function, IReadOnlyList<AnalysisFinding> findingsInIt)
    {
        var namedForMoney = Sensitivity.NamedIn(function).Any(kind => kind.Kind == "money");
        var points = findingsInIt.Where(finding => finding.Kind != FindingKind.Syntax).Sum(finding =>
            (finding.Witness is { Length: > 0 } ? ProofCandidatePoints : 0) +
            SignalsByRule.Where(signal => RuleShows(finding.CheckId, signal.RuleEndings)).Sum(signal => signal.Points) +
            (namedForMoney && finding.Severity is Severity.Error or Severity.Warning ? FinancialErrorPoints : 0));
        if (DeepestNesting(function.Body) > DeepestNestingAllowed) points += DeepNestingPoints;
        return Math.Clamp(points, 0, 100);
    }

    /// <summary>
    /// The first of the V8 plan's emergencies a function shows before anything is run, from the analysis's findings in it
    /// alone - a potential security issue or potential data corruption its rule shows, or a potential financial error, a
    /// problem in a function whose names say money - or null when it shows none. A proof of incorrectness needs a run.
    /// </summary>
    public static string? EmergencyBeforeAnyRun(IrFunction function, IReadOnlyList<AnalysisFinding> findingsInIt)
    {
        var problems = findingsInIt.Where(finding => finding.Kind != FindingKind.Syntax).ToList();
        if (problems.SelectMany(finding => SignalsOfRule(finding.CheckId)).FirstOrDefault(signal => signal is SecuritySignal or DataCorruptionSignal) is { } shown)
            return shown;

        return problems.Any(finding => finding.Severity is Severity.Error or Severity.Warning) &&
               Sensitivity.NamedIn(function).FirstOrDefault(kind => kind.Kind == "money") is { } money
            ? $"{FinancialErrorSignal}, its names say money (`{money.Name}`)"
            : null;
    }

    /// <summary>How many levels deep a block's ifs, loops, switches and trys nest; an else if counts at its if's own level.</summary>
    public static int DeepestNesting(IReadOnlyList<Stmt> block) => block.Select(statement => statement switch
    {
        If branch when branch.Else is [If elseIf] => Math.Max(1 + DeepestNesting(branch.Then), DeepestNesting([elseIf])),
        If branch => 1 + Math.Max(DeepestNesting(branch.Then), DeepestNesting(branch.Else)),
        While loop => 1 + Math.Max(DeepestNesting(loop.Body), DeepestNesting(loop.Else)),
        For loop => 1 + DeepestNesting(loop.Body),
        ForEach loop => 1 + Math.Max(DeepestNesting(loop.Body), DeepestNesting(loop.Else)),
        Switch choice => 1 + choice.Cases.Select(@case => DeepestNesting(@case.Body)).DefaultIfEmpty(0).Max(),
        Try attempt => 1 + new[] { DeepestNesting(attempt.Body), DeepestNesting(attempt.Else), DeepestNesting(attempt.Finally) }
            .Concat(attempt.Handlers.Select(handler => DeepestNesting(handler.Body))).Max(),
        Using used => DeepestNesting(used.Body),
        Labeled labeled => DeepestNesting(labeled.Body),
        _ => 0,
    }).DefaultIfEmpty(0).Max();

    private static bool Scorable(IrFunction function) => function.Name != IrFunction.ModuleBody && !function.Name.Contains(' ', StringComparison.Ordinal);

    private static bool SameFile(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
}
