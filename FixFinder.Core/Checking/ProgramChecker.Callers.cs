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
        Analysis.Measures.ChangeHistory? changeHistory, string? chosenFile)
    {
        lock (_gate)
        {
            if (_callGraph is not { } read) return ([], null, [], []);

            var problemLines = _findings.Where(finding => finding.Line is not null).Select(finding => (finding.File, finding.Line!.Value)).ToList();
            var measured = Criticality.Of(read.Program, read.Graph, chosenFile, changeHistory?.TimesByFile, problemLines);
            var byFile = Criticality.ByFile(read.Program, read.Graph, changeHistory?.TimesByFile, problemLines);
            var map = Criticality.Map(read.Program, read.Graph, changeHistory?.TimesByFile, problemLines);
            return measured.Count == 0
                ? ([], null, byFile, map)
                : ([.. measured.Select(function => function.Said)], Criticality.OutOfSaid(changeHistory is not null, Criticality.ReadsWhereTextRunsIn(read.Program.Language)), byFile, map);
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
    private string? HistoricalRiskNow(Analysis.Measures.ChangeHistory? changeHistory, string? chosenFile, bool ran)
    {
        if (chosenFile is null) return null;

        lock (_gate)
        {
            var thisCheck = Engine.CheckRecord.Of(chosenFile, [.. _findings], ran: ran);
            return Analysis.Measures.HistoricalRisk.Of(chosenFile, changeHistory, PastChecks, thisCheck)?.Said;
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
