using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Teaching;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>
/// The V8 plan's verification impact of one function: what the worst failure a run showed in it weighs, out of 100, what
/// that failure was, how it was shown and its line - 0, and none of those, when no run showed one.
/// </summary>
/// <param name="Score">100 for a security issue, data corruption or a financial error, 85 for state corruption, 70 for a value that was not there being used.</param>
/// <param name="Failure">What failed, as the plan names it: "a value that was not there being used".</param>
/// <param name="ShownBy">How the failure was shown: "shown by the program's own run".</param>
public sealed record VerificationImpact(int Score, string? Failure, string? ShownBy, int? Line)
{
    /// <summary>A function no run showed a failure in.</summary>
    public static VerificationImpact NoneShown { get; } = new(0, null, null, null);

    /// <summary>
    /// Why it weighs what it does, as the priority says it after the weight: " for a value that was not there being used,
    /// shown by the program's own run on line 9"; ", as no run showed a failure in it".
    /// </summary>
    public string Why => Failure is null ? ", as no run showed a failure in it" : $" for {Failure}, {ShownBy} on line {Line}";
}

/// <summary>
/// One function's priority: its criticality, its suspicion, its file's historical risk and its verification impact, each
/// by the V8 plan's weight, out of the weights of those that could be measured, as a score out of 100.
/// </summary>
/// <param name="HistoricalRisk">Its file's historical risk; null when it could not be measured.</param>
/// <param name="Verification">Its verification impact; null when nothing in the check was run to show a failure.</param>
public sealed record FunctionPriority(IrFunction Function, int Score, int Criticality, int Suspicion, int? HistoricalRisk, VerificationImpact? Verification)
{
    /// <summary>
    /// The function's line of the list: "`mark_of` on line 8: priority 54 of 100 - criticality 15 (weighed 45), suspicion 100
    /// (weighed 35), verification impact 70 (weighed 10) for a value that was not there being used, shown by the program's
    /// own run on line 9".
    /// </summary>
    public string Said
    {
        get
        {
            var parts = new List<string> { $"criticality {Criticality} (weighed {Priority.CriticalityWeight})", $"suspicion {Suspicion} (weighed {Priority.SuspicionWeight})" };
            if (HistoricalRisk is { } risk) parts.Add($"historical risk {risk} (weighed {Priority.HistoricalRiskWeight})");
            if (Verification is { } verification) parts.Add($"verification impact {verification.Score} (weighed {Priority.VerificationImpactWeight}){verification.Why}");
            return $"{CallGraph.NameOf(Function)} on line {Function.Span.Line}: priority {Score} of 100 - {string.Join(", ", parts)}";
        }
    }
}

/// <summary>
/// Which functions of the file checked to look at first - the V8 plan's priority: 0.45 of its criticality, 0.35 of its
/// suspicion, 0.10 of its file's historical risk and 0.10 of its verification impact, each a score out of 100. A part that
/// could not be measured - the historical risk of a program with neither git history nor an earlier check, the
/// verification impact of a check that ran nothing - is left out, and the score is the others' out of their weights, said
/// to be, never guessed.
/// </summary>
/// <remarks>
/// The verification impact is the plan's for a failure verified: 70 for a value that was not there being used - a null
/// dereference; 85 for state corruption - a change lost or overwritten unread, the plan's lost mutation and discarded state
/// change; 100 for a security issue - code, a command or SQL built from text - data corruption - a data race, a lost update,
/// memory used after it was freed - or a financial error, a failure in a function whose names say it handles money. A
/// failure of a kind the plan gives no impact for - dividing by zero, a position past the end, a trial's wrong answer - is
/// counted at the lowest it gives, 70, and said to be. Verified is shown by a run: a run of the failing input worked out,
/// a trial's wrong answer, or the program's own run stopping there; a function no run showed a failure in has 0.
/// </remarks>
public static class Priority
{
    public const int CriticalityWeight = 45;
    public const int SuspicionWeight = 35;
    public const int HistoricalRiskWeight = 10;
    public const int VerificationImpactWeight = 10;

    /// <summary>The most functions listed, those to look at first first.</summary>
    public const int MostSaid = 5;

    private const int NullDereferenceImpact = 70;
    private const int StateCorruptionImpact = 85;
    private const int GravestImpact = 100;

    /// <summary>
    /// The functions of <paramref name="chosenFile"/> - every file's when none is named - those to look at first first, at
    /// most <see cref="MostSaid"/>, and none whose priority came to nothing.
    /// </summary>
    /// <param name="historicalRiskOf">Each file's historical risk score out of 100, by its full path; null for a file it could not be measured for.</param>
    /// <param name="programRan">Whether the check ran the program itself.</param>
    /// <param name="criticality">
    /// The program's functions already scored for criticality with <paramref name="historicalRiskOf"/>, by
    /// <see cref="Criticality.Measured"/>; scored here when not given.
    /// </param>
    public static IReadOnlyList<FunctionPriority> Of(IrProgram program, CallGraph graph, string? chosenFile, IReadOnlyList<Finding> findings,
        IReadOnlyList<AlgorithmSeen> recognised, Func<string, int?> historicalRiskOf, bool programRan,
        IReadOnlyList<FunctionCriticality>? criticality = null) =>
        Of(Every(criticality ?? Criticality.Measured(program, graph, historicalRiskOf), Suspicion.Measured(program, findings, recognised),
                 FindingsByFunction(program, findings), historicalRiskOf, VerificationMeasured(findings, recognised, programRan)),
           chosenFile);

    /// <summary>
    /// The functions of <paramref name="chosenFile"/> - every file's when none is named - those to look at first first, at
    /// most <see cref="MostSaid"/>, and none whose priority came to nothing, from every function already weighed by <see cref="Every"/>.
    /// </summary>
    public static IReadOnlyList<FunctionPriority> Of(IReadOnlyList<FunctionPriority> everyWeighed, string? chosenFile) =>
        [.. everyWeighed
            .Where(weighed => (chosenFile is null || SameFile(weighed.Function.Span.File, chosenFile)) && weighed.Score > 0)
            .OrderByDescending(weighed => weighed.Score).ThenBy(weighed => weighed.Function.Span.Line)
            .Take(MostSaid)];

    /// <summary>
    /// Every function of the program weighed - its criticality, suspicion, historical risk and verification impact - in the
    /// order its criticality was scored: what <see cref="Of(IReadOnlyList{FunctionPriority}, string)"/> lists the first of, and
    /// what the heat map shows beside each function.
    /// </summary>
    /// <param name="criticality">The program's functions scored for criticality, by <see cref="Criticality.Measured"/>.</param>
    /// <param name="suspicion">The program's functions scored for suspicion, by <see cref="Suspicion.Measured"/>.</param>
    /// <param name="findingsIn">The check's findings in each function, by <see cref="FindingsByFunction"/>.</param>
    /// <param name="historicalRiskOf">Each file's historical risk score out of 100, by its full path; null for a file it could not be measured for.</param>
    /// <param name="verificationMeasured">Whether the check ran anything that could show a failure - see <see cref="VerificationMeasured"/>.</param>
    public static IReadOnlyList<FunctionPriority> Every(IReadOnlyList<FunctionCriticality> criticality, IReadOnlyList<FunctionSuspicion> suspicion,
        ILookup<IrFunction, Finding> findingsIn, Func<string, int?> historicalRiskOf, bool verificationMeasured)
    {
        var suspicionOf = suspicion
            .ToDictionary(measured => measured.Function, measured => measured.Score, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);

        var historicalRiskByFile = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        int? HistoricalRiskOfFile(string file) =>
            historicalRiskByFile.TryGetValue(Path.GetFullPath(file), out var known) ? known : historicalRiskByFile[Path.GetFullPath(file)] = historicalRiskOf(Path.GetFullPath(file));

        return [.. criticality
            .Where(measured => suspicionOf.ContainsKey(measured.Function))
            .Select(measured => Weighed(measured.Function, measured.Score, suspicionOf[measured.Function], HistoricalRiskOfFile(measured.Function.Span.File),
                                        verificationMeasured ? VerificationImpactOf(measured.Function, findingsIn[measured.Function]) : null))];
    }

    /// <summary>
    /// The check's findings in each function of the program, in the order they were found: each finding's function looked up
    /// once, for the verification impact of every function and the findings the heat map counts in each.
    /// </summary>
    public static ILookup<IrFunction, Finding> FindingsByFunction(IrProgram program, IReadOnlyList<Finding> findings) =>
        findings
            .Where(finding => finding.Line is not null)
            .Select(finding => (Function: CallGraph.FunctionAt(program, finding.File, finding.Line!.Value), Finding: finding))
            .Where(placed => placed.Function is not null)
            .ToLookup(placed => placed.Function!, placed => placed.Finding, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);

    /// <summary>
    /// How high each analysis finding's function comes in which to look at first before anything is run, for choosing which
    /// failing inputs to run when there are more than a check runs: its criticality, without its historical risk, and its
    /// suspicion from the analysis's findings in it alone - see <see cref="Suspicion.BeforeAnyRun"/> - weighed 45 and 35, out
    /// of 80. A finding in no function that can be scored comes last.
    /// </summary>
    public static Func<AnalysisFinding, int> BeforeAnyRun(IrProgram program, CallGraph graph, IReadOnlyList<AnalysisFinding> findings)
    {
        var criticalityOf = Criticality.Measured(program, graph, _ => null)
            .ToDictionary(measured => measured.Function, measured => measured.Score, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
        IrFunction? ScoredFunctionOf(AnalysisFinding finding) =>
            finding.Span.File.Length > 0 && CallGraph.FunctionAt(program, finding.Span.File, finding.Span.Line) is { } function && criticalityOf.ContainsKey(function)
                ? function : null;

        var findingsIn = findings
            .Select(finding => (Finding: finding, Function: ScoredFunctionOf(finding)))
            .Where(each => each.Function is not null)
            .ToLookup(each => each.Function!, each => each.Finding, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
        var priorityOf = criticalityOf.Keys.Where(function => findingsIn.Contains(function)).ToDictionary(
            function => function,
            function => Weighed(function, criticalityOf[function], Suspicion.BeforeAnyRun(function, [.. findingsIn[function]]), null, null).Score,
            ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);

        return finding => ScoredFunctionOf(finding) is { } function && priorityOf.TryGetValue(function, out var priority) ? priority : 0;
    }

    /// <summary>One function's priority: each part measured by its weight, out of the weights of the parts measured, as a score out of 100.</summary>
    public static FunctionPriority Weighed(IrFunction function, int criticality, int suspicion, int? historicalRisk, VerificationImpact? verification)
    {
        var weighedParts = new List<(int Score, int Weight)> { (criticality, CriticalityWeight), (suspicion, SuspicionWeight) };
        if (historicalRisk is { } risk) weighedParts.Add((risk, HistoricalRiskWeight));
        if (verification is { } verified) weighedParts.Add((verified.Score, VerificationImpactWeight));

        var score = (int)Math.Round((double)weighedParts.Sum(part => part.Score * part.Weight) / weighedParts.Sum(part => part.Weight), MidpointRounding.AwayFromZero);
        return new FunctionPriority(function, score, criticality, suspicion, historicalRisk, verification);
    }

    /// <summary>
    /// Whether the check ran anything that could show a failure, so that a function none was shown in has a verification
    /// impact of 0: the program's own run, a run of a failing input worked out - one that broke, or one that went to its end
    /// - or a trial of an algorithm recognised.
    /// </summary>
    public static bool VerificationMeasured(IReadOnlyList<Finding> findings, IReadOnlyList<AlgorithmSeen> recognised, bool programRan) =>
        programRan || findings.Any(finding => finding.Confirmation is { Length: > 0 } || finding.Contested is { Length: > 0 }) ||
        recognised.Any(seen => seen.Tried is { Length: > 0 });

    /// <summary>The worst failure a run showed in the function, by the plan's verification impact; 0 when none was shown.</summary>
    public static VerificationImpact VerificationImpactOf(IrProgram program, IrFunction function, IReadOnlyList<Finding> findings) =>
        VerificationImpactOf(function, findings.Where(finding => finding.Line is not null &&
                                                                 ReferenceEquals(CallGraph.FunctionAt(program, finding.File, finding.Line!.Value), function)));

    /// <summary>The worst failure a run showed in the function, from the check's findings in it; 0 when none was shown.</summary>
    public static VerificationImpact VerificationImpactOf(IrFunction function, IEnumerable<Finding> findingsInIt) =>
        findingsInIt
            .Where(finding => finding.Kind != FindingKind.Syntax)
            .Select(finding => ImpactOf(finding, function))
            .OfType<VerificationImpact>()
            .OrderByDescending(impact => impact.Score).ThenBy(impact => impact.Line)
            .FirstOrDefault() ?? VerificationImpact.NoneShown;

    /// <summary>What one finding weighs, when a run showed its failure: the plan's impact for its kind; null when none showed it.</summary>
    private static VerificationImpact? ImpactOf(Finding finding, IrFunction function)
    {
        if (Suspicion.ShownBy(finding) is not { } shownBy) return null;

        var shown = shownBy switch
        {
            FailureShown.ByARunOfWhatWasWorkedOut => "shown by a run of what was worked out",
            FailureShown.ByATrial => "shown by a trial's wrong answer",
            _ => "shown by the program's own run",
        };
        var signals = Suspicion.SignalsOfRule(finding.RuleId).ToList();

        var (impact, failure) =
            signals.Contains(Suspicion.SecuritySignal) ? (GravestImpact, "a security issue")
            : signals.Contains(Suspicion.DataCorruptionSignal) ? (GravestImpact, "data corruption")
            : Sensitivity.NamedIn(function).FirstOrDefault(kind => kind.Kind == "money") is { } money ? (GravestImpact, $"a financial error, as its names say money (`{money.Name}`)")
            : signals.Contains(Suspicion.LostMutationSignal) || signals.Contains(Suspicion.DiscardedStateChangeSignal) ? (StateCorruptionImpact, "state corruption")
            : ConceptMap.Of(finding) == Concepts.NothingThere ? (NullDereferenceImpact, "a value that was not there being used")
            : (NullDereferenceImpact, "a failure of a kind the plan gives no impact for, counted at the lowest it gives");
        return new VerificationImpact(impact, failure, shown, finding.Line);
    }

    /// <summary>What the list is out of: the plan's weights, and the parts not measured.</summary>
    /// <param name="historicalRiskMeasured">Whether the historical risk of the file checked could be measured.</param>
    /// <param name="verificationMeasured">Whether the check ran anything that could show a failure.</param>
    public static string OutOfSaid(bool historicalRiskMeasured, bool verificationMeasured)
    {
        var mostMeasured = CriticalityWeight + SuspicionWeight + (historicalRiskMeasured ? HistoricalRiskWeight : 0) + (verificationMeasured ? VerificationImpactWeight : 0);
        var notMeasuredHere = new List<string>();
        if (!historicalRiskMeasured) notMeasuredHere.Add("its historical risk was not measured, as the program has neither git history nor an earlier check");
        if (!verificationMeasured) notMeasuredHere.Add("its verification impact was not measured, as no run in this check gave an answer - neither the program's own, one of a failing input worked out, nor a trial");

        var said = $"Each priority is the function's criticality, suspicion, historical risk and verification impact, each out of 100, weighed " +
                   $"{CriticalityWeight}, {SuspicionWeight}, {HistoricalRiskWeight} and {VerificationImpactWeight} as the V8 plan gives them, out of the " +
                   $"{mostMeasured} of those weights that could be measured, as a score out of 100";
        return notMeasuredHere.Count == 0 ? $"{said}." : $"{said} - {string.Join(", and ", notMeasuredHere)}.";
    }

    private static bool SameFile(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
}
