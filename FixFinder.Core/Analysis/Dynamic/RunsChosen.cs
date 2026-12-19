using FixFinder.Core.Analysis.Checks;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// Which failing inputs worked out a check runs, when it runs only so many: the V8 plan's proof prioritisation - those whose
/// functions come highest in which to look at first before any run, see <see cref="Measures.Priority.BeforeAnyRun"/>, and
/// among equals those found first.
/// </summary>
public static class RunsChosen
{
    /// <param name="runnable">Whether a finding's failing input can be run in the language.</param>
    /// <param name="priorityOf">How high each finding's function comes before any run; null keeps the order they were found in.</param>
    /// <param name="mostRuns">The most a check runs.</param>
    public static IReadOnlyList<(AnalysisFinding Finding, int Index)> Of(IReadOnlyList<AnalysisFinding> findings, Func<AnalysisFinding, bool> runnable,
        Func<AnalysisFinding, int>? priorityOf, int mostRuns) =>
        [.. findings
            .Select((finding, index) => (Finding: finding, Index: index))
            .Where(item => runnable(item.Finding))
            .OrderByDescending(item => priorityOf?.Invoke(item.Finding) ?? 0)
            .Take(mostRuns)];
}
