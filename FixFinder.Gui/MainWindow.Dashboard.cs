using System.Globalization;
using System.Windows;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Benchmarking.Reporting;
using FixFinder.Core.Engine;
using FixFinder.Core.Progress;
using FixFinder.Gui.Pages;

namespace FixFinder.Gui;

/// <summary>One benchmark dataset's latest run, as the Dashboard lists it.</summary>
public sealed record AccuracyRow(string Dataset, string Said);

/// <summary>The Dashboard: where the programs analysed stand, the latest analysis, this computer now, and the accuracy measured.</summary>
public partial class MainWindow
{
    /// <summary>Every program analysed, by its last analysis, the most recent first: those the history keeps, and those of this session it was told not to.</summary>
    private IReadOnlyList<CheckedProject> Projects() => ProjectList.Of(_history.All);

    /// <summary>Fills the Dashboard with what is known now: the history's totals, its latest analysis, this computer's memory and processors, and the benchmark runs kept.</summary>
    private void RefreshDashboard()
    {
        var projects = Projects();
        ShowTotals(projects);
        _latestKept = projects.FirstOrDefault();
        ShowCurrentAnalysis(_activity.Now);
        ShowThisComputer();
        ShowAccuracy();
    }

    /// <summary>The totals over every program's last analysis, each saying what it is counted over.</summary>
    private void ShowTotals(IReadOnlyList<CheckedProject> projects)
    {
        var totals = ProjectList.TotalsOf(projects, DateTimeOffset.Now);

        AverageHealthValue.Text = totals.AverageHealth?.ToString() ?? Shown.NotKept;
        AverageHealthValueBar.Value = totals.AverageHealth ?? 0;
        AverageHealthValueBar.Tag = Shown.BandOf(totals.AverageHealth);
        AverageHealthNote.Text = totals.Projects == 0 ? "Nothing analysed yet"
            : totals.HealthMeasured == 0 ? "Not kept: every program was last analysed before Axiom kept a health score"
            : totals.HealthMeasured < totals.Projects
                ? $"Over {totals.HealthMeasured} of {Shown.Counted(totals.Projects, "program", "programs")}: the rest were last analysed before Axiom kept a health score"
                : $"Out of 100, over the last analysis of {Shown.Counted(totals.Projects, "program", "programs")}";

        TotalIssuesValue.Text = totals.Projects == 0 ? Shown.NotKept : totals.Issues.ToString();
        TotalIssuesNote.Text = totals.Projects == 0 ? "Nothing analysed yet"
            : $"{Shown.Counted(totals.Errors, "error", "errors")}, {Shown.Counted(totals.Warnings, "warning", "warnings")} and " +
              $"{Shown.Counted(totals.Issues - totals.Errors - totals.Warnings, "suggestion", "suggestions")}";

        TotalActionsValue.Text = totals.Actions?.ToString() ?? Shown.NotKept;
        TotalActionsNote.Text = totals.Projects == 0 ? "Nothing analysed yet"
            : totals.ActionsMeasured == 0 ? "Not kept: every program was last analysed before Axiom counted actions"
            : totals.ActionsMeasured < totals.Projects
                ? $"Over {totals.ActionsMeasured} of {Shown.Counted(totals.Projects, "program", "programs")}: the rest were last analysed before Axiom counted actions"
                : "Each one fix for every finding one rule made";

        ProjectsAnalysedValue.Text = totals.Projects.ToString();
        ProjectsAnalysedNote.Text = totals.Projects == 0 ? "Nothing analysed yet"
            : $"{totals.CheckedInTheLastWeek} analysed in the last 7 days" + (_preferences.KeepHistory ? "" : " - the history is not being saved");
    }

    /// <summary>The program analysed last of those the history holds, as the Dashboard was last filled.</summary>
    private CheckedProject? _latestKept;

    /// <summary>
    /// The card of the analysis running now - which program, what is being done and what it has found - or, when none is, of
    /// the last one: how it ended where it was stopped or failed, as nothing is kept of it, and what it found where it finished.
    /// </summary>
    private void ShowCurrentAnalysis(ActivityNow now)
    {
        LatestCheckHeading.Text = now.IsRunning ? "Being analysed now" : "Latest analysis";
        FollowAnalysisButton.Visibility = now.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        if (now.State is ActivityState.None or ActivityState.Finished)
        {
            ShowLatestAnalysis(_latestKept);
            return;
        }

        OpenLatestFindingsButton.Visibility = Visibility.Collapsed;
        LatestCheckTitle.Text = now.Name;
        LatestCheckSaid.Text = now.IsRunning
            ? $"{now.Stage.TrimEnd('.', '…')}. {Shown.Counted(now.Found, "finding", "findings")} so far, {Shown.TookExactly(now.Took)} in."
            : $"{now.Stage} It has no report.";
    }

    /// <summary>The analysis running now, opened in Analyse, where its progress is.</summary>
    private void FollowAnalysis_Click(object sender, RoutedEventArgs e) => ShowPlace(AppPlace.Analyse);

    /// <summary>The program analysed last: its name, health and findings, and when.</summary>
    private void ShowLatestAnalysis(CheckedProject? latest)
    {
        if (latest is null)
        {
            LatestCheckTitle.Text = "Nothing analysed yet";
            LatestCheckSaid.Text = "Analyse a program in Analyse, and it appears here.";
            OpenLatestFindingsButton.Visibility = Visibility.Collapsed;
            return;
        }

        var last = latest.Last;
        LatestCheckTitle.Text = latest.Name;
        LatestCheckSaid.Text =
            $"{last.When.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture)}: " +
            $"{Shown.Counted(last.Errors, "error", "errors")}, {Shown.Counted(last.Warnings, "warning", "warnings")} and " +
            $"{Shown.Counted(last.Suggestions, "suggestion", "suggestions")}" +
            (last.Health is { } health ? $", health {health} out of 100" : ", no health score kept") +
            $". {Shown.Counted(latest.Checks, "analysis", "analyses")} of it kept.";
        OpenLatestFindingsButton.Tag = latest.File;
        OpenLatestFindingsButton.Visibility = Visibility.Visible;
    }

    /// <summary>This computer as it is now: its processors, its memory and what is free, and how a file read in parts would be paced.</summary>
    private void ShowThisComputer()
    {
        var memory = MemoryNow.Read();
        const double Gigabyte = 1024.0 * 1024 * 1024;
        ResourcesSaid.Text = memory.TotalBytes > 0
            ? $"{Environment.ProcessorCount} logical processors and {memory.TotalBytes / Gigabyte:0.0} GB of memory, {memory.FreeBytes / Gigabyte:0.0} GB of it free now."
            : $"{Environment.ProcessorCount} logical processors. Windows did not say how much memory this computer has.";

        var budget = _preferences.LargeFiles;
        ResourcesPlanSaid.Text = $"A Java file read in parts now, at the {budget.Profile} pace chosen in Settings, would be read {budget.PlanNow().Why}; " +
                                 $"a Python one, {budget.PlanNow(PartsCost.OfPython).Why}.";
    }

    /// <summary>The latest run of each benchmark dataset kept, with its recall and precision as measured.</summary>
    private void ShowAccuracy()
    {
        var latestRuns = BenchmarkSession.Saved(BenchmarkSession.ResultsFolder)
            .GroupBy(saved => saved.Result.DatasetId, StringComparer.Ordinal)
            .Select(runs => runs.First())
            .OrderBy(saved => saved.Result.DatasetId, StringComparer.Ordinal)
            .Select(saved => new AccuracyRow(saved.Result.DatasetId,
                $"recall {BenchmarkResult.Percent(saved.Result.Score.StrictRecall)}, precision {BenchmarkResult.Percent(saved.Result.Score.ValidatedPrecision)} - " +
                $"{saved.Result.Seconds.ToString("0.#", CultureInfo.CurrentCulture)} s, " +
                $"{saved.Result.Environment.StartedUtc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture)}"))
            .ToList();
        AccuracyList.ItemsSource = latestRuns;
        AccuracyEmptyText.Visibility = latestRuns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The latest analysis's program opened in Findings.</summary>
    private void OpenLatestFindings_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string file) OpenProject(file, AppPlace.Findings);
    }
}
