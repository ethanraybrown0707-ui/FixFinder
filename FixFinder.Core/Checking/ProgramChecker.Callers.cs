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
    /// the program's call graph, each function's complexity, how often its file changed, and the problems this check
    /// found in it. Nothing when the code was not read, or no function scored anything.
    /// </summary>
    private (IReadOnlyList<string> Said, string? OutOf, IReadOnlyList<string> ByFile, IReadOnlyList<HeatOfFile> Map) CriticalityNow(
        Analysis.Measures.ChangeHistory? changeHistory, string? chosenFile, bool ran)
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return ([], null, [], []);

            int? HistoricalRiskOf(string file) => HistoricalRiskScore(changeHistory, file, chosenFile, ran)?.Score;
            var measured = Criticality.Of(read.Program, read.Graph, chosenFile, HistoricalRiskOf);
            var byFile = Criticality.ByFile(read.Program, read.Graph, HistoricalRiskOf);
            var map = Criticality.Map(read.Program, read.Graph, HistoricalRiskOf);
            var historicalRiskMeasured = chosenFile is not null && HistoricalRiskOf(chosenFile) is not null;
            return measured.Count == 0
                ? ([], null, byFile, map)
                : ([.. measured.Select(function => function.Said)], Criticality.OutOfSaid(historicalRiskMeasured, Criticality.ReadsWhereTextRunsIn(read.Program.Language)), byFile, map);
        }
    }

    /// <summary>
    /// How high each analysis finding's function comes in which to look at first before any run, so that its failing input
    /// is run in that order when there are more than a check runs.
    /// </summary>
    private Func<Analysis.Checks.AnalysisFinding, int> RunFirstIn(IrProgram program, IReadOnlyList<Analysis.Checks.AnalysisFinding> findings)
    {
        CallGraph graph;
        lock (_gate) graph = _callGraph?.Graph ?? CallGraph.Of(program);
        return Priority.BeforeAnyRun(program, graph, findings);
    }

    /// <summary>Says how many failing inputs worked out were not run, when there were more than a check runs.</summary>
    private void NoteRunsLeftOut(IReadOnlyList<Analysis.Checks.AnalysisFinding> findings, Func<Analysis.Checks.AnalysisFinding, bool> runnable, int mostRuns)
    {
        var workedOut = findings.Count(runnable);
        if (workedOut <= mostRuns) return;

        var leftOut = workedOut - mostRuns == 1 ? "the other one was not" : $"the other {workedOut - mostRuns} were not";
        Note($"{workedOut} failing inputs were worked out, more than the {mostRuns} a check runs, so the {mostRuns} in the functions to look at " +
             $"first - by their criticality and how suspicious the analysis found them, before any run - were run, and {leftOut}.");
    }

    /// <summary>
    /// Which functions of the file checked to look at first, in words, and what the list is out of: the V8 plan's priority,
    /// from each one's criticality, suspicion, historical risk and verification impact. Nothing when the code was not read,
    /// or no function's priority came to anything.
    /// </summary>
    private (IReadOnlyList<string> Said, string? OutOf) PriorityNow(Analysis.Measures.ChangeHistory? changeHistory, string? chosenFile, bool ran)
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return ([], null);

            int? HistoricalRiskOf(string file) => HistoricalRiskScore(changeHistory, file, chosenFile, ran)?.Score;
            var findings = _findings.ToList();
            var prioritised = Priority.Of(read.Program, read.Graph, chosenFile, findings, _recognised, HistoricalRiskOf, programRan: ran);
            if (prioritised.Count == 0) return ([], null);

            var historicalRiskMeasured = chosenFile is not null && HistoricalRiskOf(chosenFile) is not null;
            return ([.. prioritised.Select(function => function.Said)],
                    Priority.OutOfSaid(historicalRiskMeasured, Priority.VerificationMeasured(findings, _recognised, programRan: ran)));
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
