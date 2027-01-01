using System.IO;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Reporting;

namespace FixFinder.Gui.Pages;

/// <summary>What the pages say where Axiom has nothing measured to show.</summary>
public static class Shown
{
    /// <summary>A number a check before this version did not keep, or one that was not measured.</summary>
    public const string NotKept = "—";

    /// <summary>
    /// "2 days ago", "a moment ago" - how long ago a check finished, as the history says it - or, two weeks ago or more,
    /// the day it finished.
    /// </summary>
    public static string Ago(DateTimeOffset when) =>
        DateTimeOffset.Now - when is { TotalDays: >= 14 } ? when.ToLocalTime().ToString("d MMM yyyy") : CheckHistory.Ago(DateTimeOffset.Now - when);

    /// <summary>The band a health score's bar is coloured by: green from 80, amber from 60, red below; none when not kept.</summary>
    public static string BandOf(int? health) => health switch
    {
        null => "None",
        >= 80 => "Good",
        >= 60 => "Fair",
        _ => "Poor",
    };

    /// <summary>"45 seconds", "12 minutes", "3 hours 20 minutes": how long, to the second under a minute and to the minute past it.</summary>
    public static string Took(TimeSpan time) => time.TotalSeconds switch
    {
        < 1 => "under a second",
        < 60 => Counted((int)time.TotalSeconds, "second", "seconds"),
        < 3600 => Counted((int)time.TotalMinutes, "minute", "minutes"),
        _ => $"{Counted((int)time.TotalHours, "hour", "hours")} {Counted(time.Minutes, "minute", "minutes")}",
    };

    /// <summary>A length of time to the second, for one that is going on: "1 min 32 s", "2 h 5 min".</summary>
    public static string TookExactly(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min"
        : time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes} min {time.Seconds} s"
        : $"{(int)time.TotalSeconds} s";

    /// <summary>"3 issues", and "1 issue" rather than "1 issues".</summary>
    public static string Counted(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";

    /// <summary>A severity as the tables name it.</summary>
    public static string SeverityOf(Severity severity) => severity switch
    {
        Severity.Error => "Error",
        Severity.Warning => "Warning",
        _ => "Suggestion",
    };

    /// <summary>How sure Axiom is of a finding, in its own word for it.</summary>
    public static string ConfidenceOf(Confidence confidence) => confidence switch
    {
        Confidence.Certain => "Certain",
        Confidence.Likely => "Likely",
        _ => "Possible",
    };

    public static string DepthOf(CheckDepth? depth) => depth switch
    {
        CheckDepth.Quick => "Quick",
        CheckDepth.Standard => "Standard",
        CheckDepth.Deep => "Deep",
        _ => NotKept,
    };
}

/// <summary>A program checked, as a row of the projects' table: its last check's health, issues and actions.</summary>
public sealed class ProjectRow(CheckedProject project, int number)
{
    public CheckedProject Project { get; } = project;

    public int Number { get; } = number;

    public string Name => Project.Name;

    public string Folder => Project.Folder;

    public string File => Project.File;

    public string LastAnalysed => Shown.Ago(Project.Last.When);

    public string LastAnalysedExactly => Project.Last.When.ToLocalTime().ToString("d MMMM yyyy, HH:mm");

    public int HealthValue => Project.Last.Health ?? 0;

    public string Health => Project.Last.Health?.ToString() ?? Shown.NotKept;

    public string HealthBand => Shown.BandOf(Project.Last.Health);

    public string Issues => (Project.Last.Errors + Project.Last.Warnings + Project.Last.Suggestions).ToString();

    public string Actions => Project.Last.Actions?.ToString() ?? Shown.NotKept;

    public string Depth => Shown.DepthOf(Project.Last.Depth);

    public string Checks => Shown.Counted(Project.Checks, "check", "checks");

    /// <summary>Why the health and actions are not shown, for a check from before they were kept; null otherwise, which shows no tip.</summary>
    public string? NotKeptTip => Project.Last.Health is null
        ? "This program's last check was made before Axiom kept a health score and a count of actions with each check. Check it again to see them."
        : null;
}

/// <summary>A recommended action, as a row of the actions' table, with the sources behind it.</summary>
public sealed class ActionRow(RecommendedAction action, string projectFile, int number, IReadOnlyList<EvidenceSource> evidence)
{
    public RecommendedAction Action { get; } = action;

    public IReadOnlyList<EvidenceSource> Evidence { get; } = evidence;

    public string Sources => Evidence.Count.ToString();

    public string SourcesTip => Evidence.Count == 0
        ? "No source is named for its fixes."
        : string.Join(Environment.NewLine, Evidence.Select(source => $"{ActionEvidence.Said(source.Kind)}: {source.Name}"));

    public string ProjectFile { get; } = projectFile;

    public int Number { get; } = number;

    public string Title => Action.Title;

    public string Project => Path.GetFileName(ProjectFile);

    public string Impact => Action.ImpactSaid;

    public string Effort => Action.LinesToChange is { } lines ? Shown.Counted(lines, "line", "lines") : Shown.NotKept;

    public string EffortTip => $"Lines its fixes change: {Action.EffortSaid}.";

    public string Issues => Action.Issues.Count.ToString();

    /// <summary>"3 issues", as the recommended actions list them.</summary>
    public string IssuesSaid => Shown.Counted(Action.Issues.Count, "issue", "issues");

    public string Confidence => Shown.ConfidenceOf(Action.Confidence);

    public string HealthGain => Action.HealthGain > 0 ? $"+{Action.HealthGain}" : "0";

    /// <summary>Whether it was marked done in this session; checking the program again says whether it really is.</summary>
    public bool MarkedDone { get; set; }

    public string Status => MarkedDone ? "Done" : "";
}

/// <summary>A finding, as a row of the issues' table: where it stands against the last check of its program.</summary>
public sealed class IssueRow(Finding finding, string projectFile, int number, string status)
{
    public Finding Finding { get; } = finding;

    public string ProjectFile { get; } = projectFile;

    public int Number { get; } = number;

    public string Title => Finding.Title;

    public string Project => Path.GetFileName(ProjectFile);

    public string Severity => Shown.SeverityOf(Finding.Severity);

    /// <summary>New, Still there, or Fixed - against the last check of the same program - or Found, for a first check.</summary>
    public string Status { get; } = status;

    public string Location => Finding.Location;

    public string Confidence => Shown.ConfidenceOf(Finding.Confidence);
}

/// <summary>A check in the history, as a row of the reports' table.</summary>
/// <param name="heldInFull">Whether its findings are still to hand - the last check of a program made in this session.</param>
/// <param name="isLatest">Whether it is the last check of its program.</param>
public sealed class ReportRow(CheckRecord check, bool heldInFull, bool isLatest)
{
    public CheckRecord Check { get; } = check;

    /// <summary>Whether the check's findings are still to hand - one made in this session - so its whole report can be opened.</summary>
    public bool HeldInFull { get; } = heldInFull;

    public bool IsLatest { get; } = isLatest;

    public string Name => IsLatest ? $"{Project} (latest)" : $"{Project} - {Check.When.ToLocalTime():d MMM, HH:mm}";

    public string WhenExactly => Check.When.ToLocalTime().ToString("d MMMM yyyy, HH:mm");

    /// <summary>What Open shows: its own report when it is held in full, and otherwise only the program, as the history keeps no findings.</summary>
    public string OpenTip => HeldInFull
        ? "Opens the program with this analysis's report."
        : "The history keeps each analysis's counts and fingerprints, never its findings, so this opens the program, to be analysed again for a full report.";

    public string Project => Path.GetFileName(Check.File);

    public string Date => Shown.Ago(Check.When);

    public int HealthValue => Check.Health ?? 0;

    public string Health => Check.Health?.ToString() ?? Shown.NotKept;

    public string HealthBand => Shown.BandOf(Check.Health);

    public string Issues => (Check.Errors + Check.Warnings + Check.Suggestions).ToString();

    public string Actions => Check.Actions?.ToString() ?? Shown.NotKept;

    public string Depth => Shown.DepthOf(Check.Depth);

    public string Ran => Check.Ran ? "Ran" : "Not run";

    /// <summary>What a choice of check in the compare boxes says: when, to the second, as two can be made in one minute, and what it found.</summary>
    public override string ToString() =>
        $"{Check.When.ToLocalTime():d MMM yyyy, HH:mm:ss} - {Shown.Counted(Check.Errors + Check.Warnings + Check.Suggestions, "issue", "issues")}";
}
