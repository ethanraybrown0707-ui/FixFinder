using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Checking;
using FixFinder.Core.Progress;
using FixFinder.Gui.Pages;

namespace FixFinder.Gui;

/// <summary>
/// The analysis running, as every page shows it: Analyse's progress card - its stage, the speed and time left of the step under
/// way, Axiom's memory and what has been found so far - and the Dashboard's card of the program being analysed. All of it is
/// read from <see cref="AnalysisActivity"/>, whichever page the analysis was started from and whichever is on screen.
/// </summary>
public partial class MainWindow
{
    /// <summary>How often the analysis running is read and shown again.</summary>
    private static readonly TimeSpan ShownAgainEvery = TimeSpan.FromSeconds(1);

    /// <summary>The analysis running, or the last one that ran: the one place every page takes it from.</summary>
    internal readonly AnalysisActivity _activity = new();

    /// <summary>Shows the analysis again while it runs; stopped when it ends.</summary>
    private DispatcherTimer? _activityTimer;

    /// <summary>The latest progress of reading in parts the window has not shown yet; null once it has.</summary>
    private ReadingProgress? _readingProgressToShow;

    /// <summary>How many parts of a file read in parts are analysed, in words; empty for a file read whole.</summary>
    private string _partsSaid = "";

    /// <summary>Has what a checker says of its analysis kept in the one state the pages read.</summary>
    private static void FollowIn(AnalysisActivity activity, int analysis, ProgramChecker checker)
    {
        checker.Progress += (_, message) => activity.Say(analysis, message);
        checker.WorkCounted += work => activity.Count(analysis, work);
        checker.FindingsChanged += findings => activity.Found(analysis, findings.Count);
    }

    /// <summary>The analysis just begun, on every page, with nothing left of the one before.</summary>
    private void ShowAnalysisStarting()
    {
        _partsSaid = "";
        LinesProgressPanel.Visibility = Visibility.Collapsed;
        StagesExpander.Visibility = Visibility.Collapsed;
        AnalysisMeasuresPanel.Visibility = Visibility.Visible;
        ShowActivity(true, $"Analysing {_activity.Now.Name}…");
        ShowActivityNow();

        _activityTimer ??= new DispatcherTimer(ShownAgainEvery, DispatcherPriority.Normal, (_, _) => ShowActivityNow(), Dispatcher);
        _activityTimer.Start();
    }

    /// <summary>The analysis as it stands, in Analyse and on the Dashboard: read once, so the two never differ.</summary>
    private void ShowActivityNow()
    {
        var now = _activity.Now;
        AnalysisStageText.Text = now.IsRunning ? $"{StageSaid(now)}. {Shown.TookExactly(now.Took)} so far." : now.Stage;
        AnalysisSpeedPanel.Visibility = AnalysisTimeLeftPanel.Visibility = now.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        (AnalysisSpeedText.Text, AnalysisSpeedText.ToolTip) = PaceWords.Speed(now);
        (AnalysisTimeLeftText.Text, AnalysisTimeLeftText.ToolTip) = PaceWords.TimeLeft(now);
        AnalysisMemoryText.Text = $"{Environment.WorkingSet / (1024 * 1024):N0} MB";
        AnalysisFoundText.Text = now.Found.ToString("N0", CultureInfo.CurrentCulture);
        ShowCurrentAnalysis(now);
    }

    /// <summary>The step under way, with how much of it is done - which the two bars say of a file read in parts.</summary>
    private string StageSaid(ActivityNow now)
    {
        var stage = now.Stage.TrimEnd('.', '…', ' ');
        if (now.Work is not { } work) return stage;
        if (work.One == "line") return stage + _partsSaid;

        var culture = CultureInfo.CurrentCulture;
        return $"{stage}: {work.Done.ToString("N0", culture)} of {work.Total.ToString("N0", culture)} {(work.Total == 1 ? work.One : work.Many)}";
    }

    /// <summary>
    /// How far reading a file in parts has got, shown once the window is free. Each part said sends it again, and a file
    /// of 50,000 parts would send it 50,000 times, so the window shows the latest it was given rather than each in turn.
    /// </summary>
    private void OnReadingProgressed(ReadingProgress progress)
    {
        if (Interlocked.Exchange(ref _readingProgressToShow, progress) is null)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => ShowReadingProgress(Interlocked.Exchange(ref _readingProgressToShow, null)!));
    }

    private void ShowReadingProgress(ReadingProgress progress)
    {
        var culture = CultureInfo.CurrentCulture;
        double Share(long part) => progress.Lines > 0 ? Math.Clamp((double)part / progress.Lines, 0, 1) : 0;

        LinesProgressPanel.Visibility = Visibility.Visible;
        _partsSaid = $": {progress.PartsDone.ToString("N0", culture)} of {progress.Parts.ToString("N0", culture)} parts reported";
        LinesTakenInBar.Value = Share(progress.LinesTakenIn);
        LinesTakenInText.Text = $"{progress.LinesTakenIn.ToString("N0", culture)} of {progress.Lines.ToString("N0", culture)} ({Share(progress.LinesTakenIn):P0})";
        LinesAnalysedBar.Value = Share(progress.LinesAnalysed);
        LinesAnalysedText.Text = $"{progress.LinesAnalysed.ToString("N0", culture)} of {progress.Lines.ToString("N0", culture)} ({Share(progress.LinesAnalysed):P0})";
    }

    /// <summary>The analysis over, on every page, and the Dashboard's totals with what it found.</summary>
    private void ShowAnalysisEnded()
    {
        _activityTimer?.Stop();
        ShowActivityNow();
        RefreshDashboard();
    }

    /// <summary>
    /// One program's analysis over: what came of it, and where its time and memory went, stage by stage, as measured -
    /// then the findings, in Findings, when the reader is still watching the progress.
    /// </summary>
    private void ShowAnalysisFinished(CheckReport? report)
    {
        ShowAnalysisEnded();
        if (report is null) return;

        if (report.Profile is { } profile)
        {
            StagesText.Text = string.Join(Environment.NewLine, profile.Said());
            StagesExpander.Visibility = Visibility.Visible;
        }

        if (_placeShown == AppPlace.Analyse) ShowPlace(AppPlace.Findings);
    }
}
