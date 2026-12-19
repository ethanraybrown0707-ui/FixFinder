using FixFinder.Core.Engine;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>One factor of a program's historical risk: what was measured, in words, its score out of 100, and the plan's weight for it.</summary>
public sealed record HistoricalFactor(string Measured, int Score, int Weight);

/// <summary>
/// A program's historical risk: its factors' scores, each by the plan's weight, out of the weights of those that could be
/// measured, as a score out of 100, and the factors that could not be.
/// </summary>
public sealed record HistoricalRiskScore(string File, int Score, IReadOnlyList<HistoricalFactor> Factors, IReadOnlyList<string> NotMeasured)
{
    /// <summary>
    /// "Historical risk of `grades.py`: 46 of 100 - changed in 14 of the 200 commits read (7 of 100, weighed 25), ...; not
    /// measured: ...".
    /// </summary>
    public string Said =>
        $"Historical risk of `{Path.GetFileName(File)}`: {Score} of 100 - " +
        string.Join(", ", Factors.Select(factor => $"{factor.Measured} ({factor.Score} of 100, weighed {factor.Weight})")) +
        (NotMeasured.Count > 0 ? $"; not measured: {string.Join(", ", NotMeasured)}" : "");
}

/// <summary>
/// How risky a program's history makes it - the V8 plan's historical risk engine: how often its file has changed, how often
/// its checks have found problems, how many of its changes were fixes, how many of its findings came back after going away,
/// and how many people have changed it, weighed 25, 25, 20, 20 and 10 as the plan gives them. The changes, fixes and people
/// are read from the git history of its repository; the problems and the findings that came back from Axiom's own checks of
/// it, kept by the window. A factor with nothing to read it from is left out of the score, and said to be - never guessed.
/// </summary>
public static class HistoricalRisk
{
    private const int FrequentChangesWeight = 25;
    private const int BugFrequencyWeight = 25;
    private const int PriorFixesWeight = 20;
    private const int RegressionWeight = 20;
    private const int DeveloperChurnWeight = 10;

    /// <summary>
    /// The historical risk of <paramref name="file"/>; null when none of its factors could be measured - no git history and
    /// no earlier check.
    /// </summary>
    /// <param name="changeHistory">What the git history says of the program's files; null for one in no repository.</param>
    /// <param name="pastChecks">Axiom's earlier checks of the program, in any order.</param>
    /// <param name="thisCheck">This check, as it will be kept.</param>
    public static HistoricalRiskScore? Of(string file, Measures.ChangeHistory? changeHistory, IReadOnlyList<CheckRecord> pastChecks, CheckRecord thisCheck)
    {
        var factors = new List<HistoricalFactor>();
        var notMeasured = new List<string>();

        // From git: how much of the history read changed the file, how much of its own history was fixing, and who changed it.
        var changed = changeHistory?.Files.FirstOrDefault(each => string.Equals(Path.GetFullPath(each.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase));
        if (changeHistory is { CommitsRead: > 0 } history)
        {
            var times = changed?.Times ?? 0;
            factors.Add(new HistoricalFactor($"changed in {times} of the {Count(history.CommitsRead, "commit")} read", Percent(times, history.CommitsRead), FrequentChangesWeight));

            if (changed is { Times: > 0 } its)
                factors.Add(new HistoricalFactor($"{its.Fixes} of its {Count(its.Times, "commit")} {(its.Fixes == 1 ? "says" : "say")} {(its.Fixes == 1 ? "it fixes" : "they fix")} something",
                    Percent(its.Fixes, its.Times), PriorFixesWeight));
            else notMeasured.Add("its fixes, as no commit read changed it");

            if (history.AuthorsRead == 1) factors.Add(new HistoricalFactor("made by the one person who made the commits read", 0, DeveloperChurnWeight));
            else if (history.AuthorsRead > 1 && changed is { Times: > 0 } byPeople)
                factors.Add(new HistoricalFactor($"changed by {byPeople.Authors} of the {history.AuthorsRead} people who made the commits read",
                    Percent(byPeople.Authors - 1, history.AuthorsRead - 1), DeveloperChurnWeight));
            else notMeasured.Add("how many people changed it");
        }
        else
        {
            notMeasured.Add("how often it changed, its fixes and how many people changed it, as it is in no git history");
        }

        // From Axiom's own checks of it, this one with them.
        var checks = pastChecks.Append(thisCheck).OrderBy(check => check.When).ToList();
        if (checks.Count >= 2)
        {
            var withProblems = checks.Count(check => check.Problems > 0);
            factors.Add(new HistoricalFactor($"problems found in {withProblems} of its {Count(checks.Count, "check")}", Percent(withProblems, checks.Count), BugFrequencyWeight));
        }
        else notMeasured.Add("how often its checks found problems, as this is its first check");

        // A check kept before findings were fingerprinted has none though it found some, and cannot say what came back.
        var fingerprinted = checks.Where(check => check.Fingerprints.Count > 0 || check.Problems + check.Suggestions == 0).ToList();
        if (fingerprinted.Count >= 3)
        {
            var (cameBack, everSeen) = CameBack(fingerprinted);
            factors.Add(new HistoricalFactor($"{cameBack} of the {Count(everSeen, "finding")} it has had came back after going away", Percent(cameBack, everSeen), RegressionWeight));
        }
        else notMeasured.Add("findings that came back, which takes 3 checks");

        if (factors.Count == 0) return null;
        var score = (int)Math.Round((double)factors.Sum(factor => factor.Score * factor.Weight) / factors.Sum(factor => factor.Weight), MidpointRounding.AwayFromZero);
        return new HistoricalRiskScore(file, score, factors, notMeasured);
    }

    /// <summary>
    /// How many of the findings the checks had - by fingerprint - were there, then gone from a check that could have found
    /// them, then there again; and how many there were in all. A finding only a run finds is gone only from a check that ran.
    /// </summary>
    private static (int CameBack, int EverSeen) CameBack(IReadOnlyList<CheckRecord> checksInOrder)
    {
        var everSeen = checksInOrder.SelectMany(check => check.Fingerprints).Distinct(StringComparer.Ordinal).ToList();
        var cameBack = everSeen.Count(fingerprint =>
        {
            var onlyARunFinds = fingerprint.StartsWith(CheckRecord.RunPrefix, StringComparison.Ordinal);
            var seen = false;
            var gone = false;
            foreach (var check in checksInOrder)
            {
                var there = check.Fingerprints.Contains(fingerprint, StringComparer.Ordinal);
                if (there && gone) return true;
                if (there) seen = true;
                else if (seen && (!onlyARunFinds || check.Ran)) gone = true;
            }

            return false;
        });
        return (cameBack, everSeen.Count);
    }

    private static int Percent(int part, int whole) => whole <= 0 ? 0 : (int)Math.Round(100.0 * part / whole, MidpointRounding.AwayFromZero);

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
