namespace FixFinder.Core.Engine;

/// <summary>A program Axiom has checked, as the pages list it: its last check, and how many of its checks are remembered.</summary>
/// <param name="File">The program's file, as it was checked.</param>
/// <param name="Last">Its newest check.</param>
/// <param name="Checks">How many of its checks the history holds.</param>
public sealed record CheckedProject(string File, CheckRecord Last, int Checks)
{
    public string Name => Path.GetFileName(File) is { Length: > 0 } name ? name : File;

    public string Folder => Path.GetDirectoryName(File) ?? "";
}

/// <summary>What the overview counts over the last check of every program in the history.</summary>
/// <param name="Projects">How many programs have been checked.</param>
/// <param name="CheckedInTheLastWeek">How many of them were last checked in the 7 days before now.</param>
/// <param name="AverageHealth">The average of their health scores, over those whose check kept one; null when none did.</param>
/// <param name="HealthMeasured">How many of their checks kept a health score - checks from before it was kept did not.</param>
/// <param name="Issues">Every finding of their last checks: errors, warnings and suggestions.</param>
/// <param name="Errors">The errors among them.</param>
/// <param name="Warnings">The warnings among them.</param>
/// <param name="Actions">The actions their last checks recommended, over those that kept a count; null when none did.</param>
/// <param name="ActionsMeasured">How many of their checks kept a count of actions.</param>
public sealed record ProjectTotals(
    int Projects, int CheckedInTheLastWeek, int? AverageHealth, int HealthMeasured, int Issues, int Errors, int Warnings, int? Actions, int ActionsMeasured);

/// <summary>The programs in the history of checks, each by its last check, the most recently checked first.</summary>
public static class ProjectList
{
    /// <summary>How far back "this week" reaches.</summary>
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);

    /// <summary>Each program checked, by its newest check, the most recently checked first.</summary>
    public static IReadOnlyList<CheckedProject> Of(IEnumerable<CheckRecord> checks) =>
        [.. checks
            .GroupBy(check => check.File, StringComparer.OrdinalIgnoreCase)
            .Select(checksOfOneProgram =>
            {
                var newest = checksOfOneProgram.MaxBy(check => check.When)!;
                return new CheckedProject(newest.File, newest, checksOfOneProgram.Count());
            })
            .OrderByDescending(project => project.Last.When)];

    /// <summary>The overview's counts over these programs' last checks, the week counted back from now.</summary>
    public static ProjectTotals TotalsOf(IReadOnlyList<CheckedProject> projects, DateTimeOffset now)
    {
        var healthScores = projects.Select(project => project.Last.Health).OfType<int>().ToList();
        var actionCounts = projects.Select(project => project.Last.Actions).OfType<int>().ToList();

        return new ProjectTotals(
            projects.Count,
            projects.Count(project => now - project.Last.When <= Week),
            healthScores.Count == 0 ? null : (int)Math.Round(healthScores.Average(), MidpointRounding.AwayFromZero),
            healthScores.Count,
            projects.Sum(project => project.Last.Errors + project.Last.Warnings + project.Last.Suggestions),
            projects.Sum(project => project.Last.Errors),
            projects.Sum(project => project.Last.Warnings),
            actionCounts.Count == 0 ? null : actionCounts.Sum(),
            actionCounts.Count);
    }
}
