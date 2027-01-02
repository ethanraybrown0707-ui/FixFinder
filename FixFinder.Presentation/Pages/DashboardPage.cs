using System.Globalization;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Presentation;

/// <summary>The Dashboard: where the programs analysed stand, what is open to put right, the analysis now or last, and this computer.</summary>
public sealed class DashboardPage(AnalysisSession session, ProgressModel progress) : PageModel(session)
{
    private IReadOnlyList<CheckedProject> _programs = [];
    private ProjectTotals _totals = ProjectList.TotalsOf([], DateTimeOffset.Now);
    private MemoryNow _memory = new(0, 0);

    public ProgressModel Progress { get; } = progress;

    public override void Refresh()
    {
        _programs = Session.Programs;
        _totals = ProjectList.TotalsOf(_programs, DateTimeOffset.Now);
        _memory = MemoryNow.Read();
        base.Refresh();
    }

    public bool HasAnalysed => _programs.Count > 0;

    public bool HasNotAnalysed => !HasAnalysed;

    public bool HasHealth => _totals.AverageHealth is not null;

    public int Health => _totals.AverageHealth ?? 0;

    /// <summary>How much of the ring is drawn, in degrees.</summary>
    public double HealthAngle => Health * 3.6;

    public string HealthSaid => _totals.AverageHealth?.ToString(CultureInfo.CurrentCulture) ?? "Not yet";

    public string HealthBand => Shown.BandOf(_totals.AverageHealth);

    public string HealthCountedOver => _totals.Projects == 0 ? "Analyse a program and its health is shown here."
        : _totals.HealthMeasured == 0 ? "No program analysed has a health score kept."
        : _totals.HealthMeasured < _totals.Projects ? $"Average over {_totals.HealthMeasured} of {Shown.Counted(_totals.Projects, "program", "programs")}: the rest have no score kept."
        : $"Average over the last analysis of {Shown.Counted(_totals.Projects, "program", "programs")}.";

    /// <summary>How the average stands against the one a week ago, over the programs analysed by then; empty where there was none.</summary>
    public string HealthSinceAWeekAgo
    {
        get
        {
            var aWeekAgo = DateTimeOffset.Now - ProjectList.Week;
            var then = ProjectList.TotalsOf(ProjectList.Of(Session.History.All.Where(check => check.When <= aWeekAgo)), aWeekAgo).AverageHealth;
            if (then is not { } before || _totals.AverageHealth is not { } now) return "";
            return now == before ? $"The same as a week ago" : $"{(now > before ? "Up" : "Down")} from {before} a week ago";
        }
    }

    public bool HasHealthAWeekAgo => HealthSinceAWeekAgo.Length > 0;

    public string AnalysedLately => $"{Shown.Counted(_totals.CheckedInTheLastWeek, "program", "programs")} analysed in the last 7 days";

    public string Issues => _totals.Issues.ToString("N0", CultureInfo.CurrentCulture);

    public string Errors => Shown.Counted(_totals.Errors, "Error", "Errors");

    public string Warnings => Shown.Counted(_totals.Warnings, "Warning", "Warnings");

    public string Suggestions => Shown.Counted(_totals.Issues - _totals.Errors - _totals.Warnings, "Suggestion", "Suggestions");

    public bool HasErrors => _totals.Errors > 0;

    public bool HasWarnings => _totals.Warnings > 0;

    public bool HasSuggestions => _totals.Issues > _totals.Errors + _totals.Warnings;

    /// <summary>The fixes of this session that one press applies, each allowed by the same rule Fix Studio's button asks.</summary>
    private int FixesReady => Session.Held.Where(held => held.OneClickFixesOffered).Sum(held => held.Findings.Count(finding => OneClickFix.WhyNot(finding) is null));

    public bool HasFixesReady => FixesReady > 0;

    public string FixesReadySaid => $"{Shown.Counted(FixesReady, "fix", "fixes")} ready to apply in Fix Studio";

    public string IssuesCountedOver => _totals.Projects == 0 ? "Nothing analysed yet."
        : $"Found by the last analysis of each program{(_totals.Actions is { } actions ? $", and put right by {Shown.Counted(actions, "action", "actions")}" : "")}.";

    private CheckedProject? Latest => _programs.Count > 0 ? _programs[0] : null;

    public string? LatestFile => Latest?.File;

    /// <summary>The name of the program being analysed now, or of the last one.</summary>
    public string CheckTitle => Progress.IsAnalysing || EndedWithoutAReport ? Progress.Title : Latest is { } latest ? Session.NameOf(latest.File) : "Nothing analysed yet";

    private bool EndedWithoutAReport => Progress.Now.State is Core.Progress.ActivityState.Stopped or Core.Progress.ActivityState.Failed;

    public string CheckHeading => Progress.IsAnalysing ? "Being analysed now" : "Latest analysis";

    public string CheckSaid
    {
        get
        {
            if (Progress.IsAnalysing) return Progress.Stage;
            if (EndedWithoutAReport) return $"{Progress.Stage} It has no report.";
            if (Latest is not { Last: var last } latest) return "Choose a program in Analyse and its analysis is shown here as it runs.";
            return $"{Shown.IssuesOf(last)}{(last.Health is { } health ? $", health {health} out of 100" : "")}. Analysed {Shown.Ago(last.When)}. " +
                   $"{Shown.Counted(latest.Checks, "analysis", "analyses")} of it kept.";
        }
    }

    public string CheckLink => Progress.IsAnalysing ? "View its progress" : Latest is null || EndedWithoutAReport ? "Go to Analyse" : "View its findings";

    public bool CheckLinkOpensFindings => !Progress.IsAnalysing && !EndedWithoutAReport && Latest is not null;

    private const double Gigabyte = 1024.0 * 1024 * 1024;

    public string Processors => Shown.Counted(Environment.ProcessorCount, "CPU core", "CPU cores");

    public string MemoryFree => _memory.TotalBytes > 0 ? $"{_memory.FreeBytes / Gigabyte:0.0} GB of RAM free" : "Free RAM not known";

    public string MemoryTotal => _memory.TotalBytes > 0 ? $"Of {_memory.TotalBytes / Gigabyte:0.0} GB. CPU cores are logical processors, as the system counts them." : "The system did not say how much memory there is.";

    /// <summary>How a large file would be read if one were analysed now, as the budget itself works it out.</summary>
    public string LargeFilesPlan => $"A large Java file would be read now {Session.Preferences.LargeFiles.PlanNow().Why}.";

    /// <summary>What changes as an analysis goes, without reading the history and the memory again.</summary>
    public void FollowProgress()
    {
        foreach (var property in new[] { nameof(CheckTitle), nameof(CheckHeading), nameof(CheckSaid), nameof(CheckLink), nameof(CheckLinkOpensFindings) }) Changed(property);
    }
}
