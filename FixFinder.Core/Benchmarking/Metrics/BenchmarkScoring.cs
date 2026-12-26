using FixFinder.Core.Benchmarking.GroundTruth;
using FixFinder.Core.Benchmarking.Matching;
using FixFinder.Core.Benchmarking.Reporting;

namespace FixFinder.Core.Benchmarking.Metrics;

/// <summary>
/// The numbers of a run, worked out from its pairings alone: what was found and missed, how precise the findings were, how
/// near they were, how the fixes of the mistakes found were checked, and how the findings were grouped into actions.
/// </summary>
public static class BenchmarkScoring
{
    /// <summary>
    /// Detection: a mistake counts as found only when paired with a finding of a check that counts as finding its kind; one
    /// paired by place alone is counted apart. Precision over reviewed findings leaves out those still needing review; the
    /// least precision counts them, and the places found by the wrong kind of check, as wrong.
    /// </summary>
    public static BenchmarkScore Score(IReadOnlyList<ExpectedDefect> defects, MatchOutcome outcome)
    {
        var found = outcome.Matches.Count(match => match.Stage != MatchStage.PlaceOnly);
        var placeOnly = outcome.Matches.Count(match => match.Stage == MatchStage.PlaceOnly);
        int Count(UnmatchedVerdict verdict) => outcome.Unmatched.Count(finding => finding.Verdict == verdict);
        var falsePositives = Count(UnmatchedVerdict.FalsePositive);
        var needsReview = Count(UnmatchedVerdict.NeedsReview);

        double? Share(int part, int whole) => whole == 0 ? null : (double)part / whole;
        var strictRecall = Share(found, defects.Count);
        var validatedPrecision = Share(found, found + falsePositives);
        var leastPrecision = Share(found, found + falsePositives + needsReview + placeOnly);

        var foundMatches = outcome.Matches.Where(match => match.Stage != MatchStage.PlaceOnly).ToList();
        return new BenchmarkScore(
            defects.Count, found, placeOnly, defects.Count - found - placeOnly, Count(UnmatchedVerdict.Duplicate), falsePositives,
            Count(UnmatchedVerdict.RealButNotInTheKey), needsReview,
            strictRecall, Share(found + placeOnly, defects.Count), validatedPrecision, leastPrecision,
            F1(validatedPrecision, strictRecall), F1(leastPrecision, strictRecall),
            Share(foundMatches.Count(match => match.FindingLine == match.Line), foundMatches.Count),
            foundMatches.Count == 0 ? null : foundMatches.Average(match => Math.Abs(match.FindingLine - match.Line)),
            Share(found, found + placeOnly),
            GroupedBy(defects, outcome, defect => defect.Severity is { Length: > 0 } severity ? severity : "(none given)"),
            GroupedBy(defects, outcome, defect => defect.Defect),
            GroupedBy(defects, outcome, defect => defect.Class.ToString()),
            GroupedBy(defects, outcome, defect => defect.Category is { Length: > 0 } category ? category : "(none given)"));
    }

    private static double? F1(double? precision, double? recall) =>
        precision is { } p && recall is { } r ? p + r == 0 ? 0 : 2 * p * r / (p + r) : null;

    private static IReadOnlyList<GroupScore> GroupedBy(IReadOnlyList<ExpectedDefect> defects, MatchOutcome outcome, Func<ExpectedDefect, string> groupOf)
    {
        var stageOf = outcome.Matches.GroupBy(match => match.DefectId + "\n" + match.File + "\n" + match.Line)
            .ToDictionary(sameMistake => sameMistake.Key, sameMistake => sameMistake.First().Stage);
        return [.. defects.GroupBy(groupOf).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).Select(group =>
        {
            var stages = group.Select(defect => stageOf.TryGetValue(defect.Id + "\n" + defect.File + "\n" + defect.Line, out var stage) ? stage : (MatchStage?)null).ToList();
            var foundInGroup = stages.Count(stage => stage is MatchStage.Exact or MatchStage.Nearby);
            var placeOnlyInGroup = stages.Count(stage => stage is MatchStage.PlaceOnly);
            return new GroupScore(group.Key, group.Count(), foundInGroup, placeOnlyInGroup, group.Count() - foundInGroup - placeOnlyInGroup);
        })];
    }

    /// <summary>The fixes of the mistakes found, each counted by how its best fix was checked; rechecks are added by the runner.</summary>
    public static FixScore Fixes(MatchOutcome outcome, IReadOnlyList<BenchmarkFinding> findings)
    {
        var byId = findings.ToDictionary(finding => finding.Id);
        var foundFindings = outcome.Matches.Where(match => match.Stage != MatchStage.PlaceOnly).Select(match => byId[match.FindingId]).ToList();
        int Status(string status) => foundFindings.Count(finding => finding.FixStatus == status);
        return new FixScore(foundFindings.Count, foundFindings.Count(finding => finding.FixOffered),
            Status("VerifiedAgainstAvailableRequirements"), Status("Validated"), Status("Inconclusive"), Status("Suggested"), Status("Rejected"), []);
    }

    /// <summary>How the findings were grouped into actions, against the kinds of the known mistakes they were paired with.</summary>
    public static ActionScore Actions(IReadOnlyList<BenchmarkAction> actions, MatchOutcome outcome, int findingCount)
    {
        var kindOfFinding = outcome.Matches.Where(match => match.Stage != MatchStage.PlaceOnly).ToDictionary(match => match.FindingId, match => match.Defect);
        var inSomeAction = actions.SelectMany(action => action.FindingIds).ToHashSet();
        var mixing = actions.Count(action => action.FindingIds.Where(kindOfFinding.ContainsKey).Select(id => kindOfFinding[id]).Distinct().Count() > 1);
        var split = kindOfFinding.GroupBy(pair => pair.Value)
            .Count(kind => actions.Count(action => action.FindingIds.Any(id => kind.Any(pair => pair.Key == id))) > 1);
        return new ActionScore(findingCount, actions.Count, kindOfFinding.Keys.Count(inSomeAction.Contains), mixing, split);
    }
}
