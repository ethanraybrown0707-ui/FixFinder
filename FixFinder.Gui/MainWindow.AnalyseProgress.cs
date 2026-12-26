using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Checking;
using FixFinder.Gui.Pages;

namespace FixFinder.Gui;

/// <summary>
/// Analyse's progress card: the stage the analysis is at, the lines taken in beside the lines analysed for a file read in
/// parts, its speed and the time left at that speed, Axiom's memory now, what has been found so far - and, once it has
/// finished, where its time went.
/// </summary>
public partial class MainWindow
{
    /// <summary>How often Axiom's memory and the findings so far are read again while an analysis runs.</summary>
    private static readonly TimeSpan MeasuresReadEvery = TimeSpan.FromSeconds(1);

    /// <summary>Reads Axiom's memory and the findings so far again while an analysis runs; stopped when it ends.</summary>
    private DispatcherTimer? _measuresTimer;

    /// <summary>The latest progress of reading in parts the window has not shown yet; null once it has.</summary>
    private ReadingProgress? _readingProgressToShow;

    /// <summary>The progress card as an analysis starts: its stage, the measures it can show, and nothing yet of where its time went.</summary>
    private void ShowAnalysisStarting(string stage)
    {
        AnalysisStageText.Text = stage;
        LinesProgressPanel.Visibility = Visibility.Collapsed;
        AnalysisMeasuresPanel.Visibility = Visibility.Visible;
        StagesExpander.Visibility = Visibility.Collapsed;
        AnalysisSpeedText.Text = "—";
        AnalysisSpeedText.ToolTip = "Measured for a Java file read in parts. A file read whole is read at once.";
        AnalysisTimeLeftText.Text = "—";
        AnalysisTimeLeftText.ToolTip = "Worked out for a Java file read in parts, from the speed so far, once some of its lines are analysed.";
        AnalysisFoundText.Text = "0";
        ShowMeasuresNow();

        _measuresTimer ??= new DispatcherTimer(MeasuresReadEvery, DispatcherPriority.Background, (_, _) => ShowMeasuresNow(), Dispatcher);
        _measuresTimer.Start();
    }

    /// <summary>Axiom's memory now - its working set - and the findings so far.</summary>
    private void ShowMeasuresNow()
    {
        AnalysisMemoryText.Text = $"{Environment.WorkingSet / (1024 * 1024):N0} MB";
        if (_readingProgressToShow is null && LinesProgressPanel.Visibility != Visibility.Visible) AnalysisFoundText.Text = _findings.Count.ToString("N0");
    }

    /// <summary>A stage of the analysis said as it starts, by the build and run or by the reading of the code.</summary>
    private void ShowAnalysisStage(string message)
    {
        if (LinesProgressPanel.Visibility != Visibility.Visible) AnalysisStageText.Text = message;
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
        AnalysisStageText.Text = $"Reading {System.IO.Path.GetFileName(progress.File)} in parts: {progress.PartsDone.ToString("N0", culture)} of " +
                                 $"{progress.Parts.ToString("N0", culture)} parts analysed, {Shown.Took(progress.Elapsed)} so far.";
        LinesTakenInBar.Value = Share(progress.LinesTakenIn);
        LinesTakenInText.Text = $"{progress.LinesTakenIn.ToString("N0", culture)} of {progress.Lines.ToString("N0", culture)} ({Share(progress.LinesTakenIn):P0})";
        LinesAnalysedBar.Value = Share(progress.LinesAnalysed);
        LinesAnalysedText.Text = $"{progress.LinesAnalysed.ToString("N0", culture)} of {progress.Lines.ToString("N0", culture)} ({Share(progress.LinesAnalysed):P0})";

        AnalysisSpeedText.Text = progress.LinesAnalysedASecond > 0 ? $"{progress.LinesAnalysedASecond.ToString("N0", culture)} lines a second" : "—";
        AnalysisSpeedText.ToolTip = "Lines analysed a second so far, counting only those analysed in this analysis.";
        AnalysisTimeLeftText.Text = progress.EstimatedLeft is { } left ? $"about {Shown.Took(left)}" : "—";
        AnalysisTimeLeftText.ToolTip = "At the speed so far: an estimate, which changes as parts of other sizes and kinds are read.";
        AnalysisFoundText.Text = progress.Findings.ToString("N0", culture);
    }

    /// <summary>
    /// The progress card as an analysis ends: what came of it, and where its time and memory went, stage by stage, as
    /// measured - then the findings, in Findings, when the reader is still watching the progress.
    /// </summary>
    private void ShowAnalysisFinished(CheckReport? report, string ended)
    {
        _measuresTimer?.Stop();
        AnalysisStageText.Text = ended;
        if (report is null) return;

        AnalysisFoundText.Text = report.Findings.Count.ToString("N0");
        if (report.Profile is { } profile)
        {
            StagesText.Text = string.Join(Environment.NewLine, profile.Said());
            StagesExpander.Visibility = Visibility.Visible;
        }

        if (_placeShown == AppPlace.Analyse) ShowPlace(AppPlace.Findings);
    }
}
