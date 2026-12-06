using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;

namespace FixFinder.Core.Checking;

/// <summary>
/// What calls the function each finding is in: read from the program's own calls once its code has been read, and given
/// to each finding with a line in one of its functions before the report is made.
/// </summary>
public sealed partial class ProgramChecker
{
    /// <summary>The program as its code was read, and which of its functions call which; null until it is read, or when it could not be.</summary>
    private (IrProgram Program, CallGraph Graph)? _callGraph;

    /// <summary>The functions of the file checked that the rest of the program relies on most, in words, most first.</summary>
    private IReadOnlyList<string> _reliedOn = [];

    /// <summary>
    /// Keeps which of the program's functions call which, from the program as its code was read, and which functions of
    /// the file checked the rest relies on most.
    /// </summary>
    private void KeepCallGraph(IrProgram program, string? chosenFile)
    {
        var graph = CallGraph.Of(program);
        var reliedOn = graph.MostReliedOn(program, chosenFile);
        lock (_gate)
        {
            _callGraph = (program, graph);
            _reliedOn = reliedOn;
        }
    }

    /// <summary>
    /// How critical each function of the file checked is, in words, the most first, and what the scores are out of: from
    /// the program's call graph, each function's complexity, how often its file changed, the problems this check found in
    /// it, and - when a run of the program counted them - how many times it started. Nothing when the code was not read, or
    /// no function scored anything.
    /// </summary>
    /// <param name="started">What started in a run of a copy of the program with each function's calls counted; null when none was counted.</param>
    /// <param name="runtimeNotMeasuredBecause">Why how much each function runs was not measured; null when it was.</param>
    /// <returns>
    /// Also every function of the program scored, for the priority to weigh and the importance map to show - so a check
    /// scores them once, not once for each way it says them.
    /// </returns>
    private (IReadOnlyList<string> Said, string? OutOf, IReadOnlyList<string> ByFile, IReadOnlyList<FunctionCriticality> Scored)
        CriticalityNow(Analysis.Measures.ChangeHistory? changeHistory, string? chosenFile, bool ran,
            IReadOnlyList<Analysis.Dynamic.FunctionStarts>? started, string? runtimeNotMeasuredBecause)
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return ([], null, [], []);

            int? HistoricalRiskOf(string file) => HistoricalRiskScore(changeHistory, file, chosenFile, ran)?.Score;
            var counted = started is null ? null : Analysis.Dynamic.CountedRun.Of(read.Program, started);
            var scored = Criticality.Measured(read.Program, read.Graph, HistoricalRiskOf, counted);
            var measured = Criticality.Of(scored, chosenFile);
            var byFile = Criticality.ByFile(scored);
            var historicalRiskMeasured = chosenFile is not null && HistoricalRiskOf(chosenFile) is not null;
            return measured.Count == 0
                ? ([], null, byFile, scored)
                : ([.. measured.Select(function => function.Said)],
                   Criticality.OutOfSaid(historicalRiskMeasured, Criticality.ReadsWhereTextRunsIn(read.Program.Language),
                       counted is null ? runtimeNotMeasuredBecause ?? Criticality.CountedOnlyInADeepCheck : null),
                   byFile, scored);
        }
    }

    /// <summary>
    /// The order the failing inputs worked out are run in, and how many are run, the V8 plan's proof prioritisation: those in
    /// functions at the proof level before any run first, and every one of them, past the check's limit, up to a deep
    /// check's; then the rest by how high their function comes in which to look at first, as many as the check's limit
    /// allows. Says how many ran past the limit, and how many were not run.
    /// </summary>
    private (Func<Analysis.Checks.AnalysisFinding, int> RunFirst, int MostRuns) RunsFor(
        IrProgram program, IReadOnlyList<Analysis.Checks.AnalysisFinding> findings, Func<Analysis.Checks.AnalysisFinding, bool> runnable)
    {
        CallGraph graph;
        lock (_gate) graph = _callGraph?.Graph ?? CallGraph.Of(program);
        var priorityOf = Priority.BeforeAnyRun(program, graph, findings);
        var atProof = Escalation.AtProofBeforeAnyRun(program, findings);

        // A priority is at most 100, so a run at the proof level always comes before every other.
        const int ProofFirst = 1000;
        int RunFirst(Analysis.Checks.AnalysisFinding finding) => (atProof(finding) ? ProofFirst : 0) + priorityOf(finding);

        var proofRuns = findings.Count(finding => runnable(finding) && atProof(finding));
        var mostRuns = Math.Max(Limits.FailingInputsRun, Math.Min(proofRuns, CheckLimits.Deep.FailingInputsRun));
        NoteRunsChosen(findings.Count(runnable), proofRuns, mostRuns);
        return (RunFirst, mostRuns);
    }

    /// <summary>
    /// Says how many failing inputs worked out ran past the check's limit, being in functions at the proof level, and how
    /// many were not run, when there were more than were run.
    /// </summary>
    private void NoteRunsChosen(int workedOut, int proofRuns, int mostRuns)
    {
        var run = Math.Min(workedOut, mostRuns);
        if (run > Limits.FailingInputsRun)
            Note($"{proofRuns} of the failing inputs worked out were in functions at the V8 plan's proof level before any run, so they were run first, " +
                 $"{(proofRuns <= mostRuns ? "every one of them" : $"the first {mostRuns} of them")} - {run - Limits.FailingInputsRun} more than the " +
                 $"{Limits.FailingInputsRun} a check runs.");

        if (workedOut <= mostRuns) return;

        var leftOut = workedOut - mostRuns == 1 ? "the other one was not" : $"the other {workedOut - mostRuns} were not";
        Note($"{workedOut} failing inputs were worked out, more than the {mostRuns} a check runs, so the {mostRuns} in the functions to look at " +
             $"first - {(proofRuns > 0 ? "those at the proof level, then the others " : "")}by their criticality and how suspicious the analysis " +
             $"found them, before any run - were run, and {leftOut}.");
    }

    /// <summary>
    /// The V8 plan's escalation level of each function of the file checked at the enhanced level or above, or lowered by
    /// what verification showed, in words, the highest first. Nothing when the code was not read, or no function came to that.
    /// </summary>
    private IReadOnlyList<string> EscalationNow(string? chosenFile)
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return [];
            return [.. Escalation.Of(Suspicion.Measured(read.Program, [.. _findings], _recognised), chosenFile).Select(function => function.Said)];
        }
    }

    /// <summary>
    /// Which functions of the file checked to look at first, in words, and what the list is out of: the V8 plan's priority,
    /// from each one's criticality, suspicion, historical risk and verification impact - nothing when the code was not read,
    /// or no function's priority came to anything; and from the same weighing the importance map, with each function's
    /// suspicion, priority and findings beside its criticality - the V8 plan's heat map.
    /// </summary>
    /// <param name="criticality">Every function of the program scored for criticality, by <see cref="CriticalityNow"/> with the same history.</param>
    private (IReadOnlyList<string> Said, string? OutOf, IReadOnlyList<HeatOfFile> Map) PriorityAndHeatMapNow(Analysis.Measures.ChangeHistory? changeHistory,
        string? chosenFile, bool ran, IReadOnlyList<FunctionCriticality> criticality)
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return ([], null, []);

            int? HistoricalRiskOf(string file) => HistoricalRiskScore(changeHistory, file, chosenFile, ran)?.Score;
            var findings = _findings.ToList();
            var scored = criticality.Count > 0 ? criticality : Criticality.Measured(read.Program, read.Graph, HistoricalRiskOf);
            var findingsIn = Priority.FindingsByFunction(read.Program, findings);
            var verificationMeasured = Priority.VerificationMeasured(findings, _recognised, programRan: ran);
            var everyWeighed = Priority.Every(scored, Suspicion.Measured(read.Program, findings, _recognised), findingsIn, HistoricalRiskOf, verificationMeasured);

            var weighedOf = everyWeighed.ToDictionary(weighed => weighed.Function, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
            var heatMap = Criticality.Map(scored, function => weighedOf.TryGetValue(function, out var weighed) ? HeatBeside.Of(weighed, [.. findingsIn[function]]) : null);

            var prioritised = Priority.Of(everyWeighed, chosenFile);
            if (prioritised.Count == 0) return ([], null, heatMap);

            var historicalRiskMeasured = chosenFile is not null && HistoricalRiskOf(chosenFile) is not null;
            return ([.. prioritised.Select(function => function.Said)], Priority.OutOfSaid(historicalRiskMeasured, verificationMeasured), heatMap);
        }
    }

    /// <summary>
    /// How suspicious each function of the file checked looks, in words, the most first: the V8 plan's signals its findings,
    /// its trials and its code show. Nothing when the code was not read, or no function showed a signal.
    /// </summary>
    private IReadOnlyList<string> SuspicionNow(string? chosenFile)
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return [];
            return [.. Suspicion.Of(read.Program, chosenFile, [.. _findings], _recognised).Select(function => function.Said)];
        }
    }

    /// <summary>
    /// The program's historical risk in words, from git's history of its file, Axiom's earlier checks of it and this check;
    /// null with no file chosen, or nothing to read it from.
    /// </summary>
    private string? HistoricalRiskNow(Analysis.Measures.ChangeHistory? changeHistory, string? chosenFile, bool ran) =>
        chosenFile is null ? null : HistoricalRiskScore(changeHistory, chosenFile, chosenFile, ran)?.Said;

    /// <summary>
    /// One file's historical risk: git's history of it, and for the file checked Axiom's earlier checks of it and this one
    /// - another file of the program has no checks of its own; null when nothing could be measured.
    /// </summary>
    private Analysis.Measures.HistoricalRiskScore? HistoricalRiskScore(Analysis.Measures.ChangeHistory? changeHistory, string file, string? chosenFile, bool ran)
    {
        var isTheFileChecked = chosenFile is not null && string.Equals(Path.GetFullPath(file), Path.GetFullPath(chosenFile), StringComparison.OrdinalIgnoreCase);
        lock (_gate)
        {
            var thisCheck = Engine.CheckRecord.Of(file, isTheFileChecked ? [.. _findings] : [], ran: ran);
            return Analysis.Measures.HistoricalRisk.Of(file, changeHistory, isTheFileChecked ? PastChecks : [], thisCheck);
        }
    }

    /// <summary>
    /// Gives each finding whose line is in one of the program's functions what calls that function, nearest first - so a
    /// mistake in a helper says what else it reaches.
    /// </summary>
    private void LinkWhatCallsEachFinding()
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return;

            for (var index = 0; index < _findings.Count; index++)
            {
                var finding = _findings[index];
                if (finding.Line is not { } line || finding.CalledBy.Count > 0) continue;

                var callers = read.Graph.CallersSaid(read.Program, finding.File, line);
                if (callers.Count > 0) _findings[index] = finding with { CalledBy = callers };
            }
        }
    }
}
