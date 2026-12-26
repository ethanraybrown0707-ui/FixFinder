using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Benchmarking.Reporting;
using FixFinder.Core.Benchmarking.Runner;
using FixFinder.Core.Checking;
using FixFinder.Core.Http;
using Microsoft.Win32;

namespace FixFinder.Gui.Pages;

/// <summary>One kind of known mistake in the run shown: how many there were, found, found by place only, and missed.</summary>
public sealed record BenchmarkKindRow(string Kind, string Known, string Found, string PlaceOnly, string Missed, string Recall);

/// <summary>One run kept in the results folder.</summary>
public sealed record BenchmarkRunRow(string Path, string Dataset, string Date, string Axiom, string Recall, string Precision, string Time);

/// <summary>
/// The benchmark dashboard: a dataset chosen and run in the background, the run's headline numbers against the run before
/// it, each kind of mistake found and missed, the findings no known mistake explains, and every run kept.
/// </summary>
public partial class BenchmarksPage : UserControl
{
    private FixFinderHttpClient? _http;

    private LargeFileBudget _budget = LargeFileBudget.Default;

    private CancellationTokenSource? _running;

    private string? _reportShown;

    private string? _datasetFolder;

    public BenchmarksPage()
    {
        InitializeComponent();
    }

    /// <summary>Fills the datasets found beside Axiom and the runs kept, ready to run another.</summary>
    public void Show(FixFinderHttpClient http, LargeFileBudget budget)
    {
        _http = http;
        _budget = budget;
        if (DatasetBox.Items.Count == 0)
        {
            foreach (var manifest in ManifestsNearby()) AddDataset(manifest);
            if (DatasetBox.Items.Count > 0) DatasetBox.SelectedIndex = 0;
            if (BenchmarkDepthBox.SelectedIndex < 0) BenchmarkDepthBox.SelectedIndex = 0;
        }

        DatasetFolderText.Text = _datasetFolder ?? "none chosen";
        ShowRuns();
        if (_reportShown is null && BenchmarkSession.Saved(BenchmarkSession.ResultsFolder).FirstOrDefault() is { Path: { } newest })
            ShowResult(newest);
    }

    /// <summary>
    /// The manifests in a benchmarks folder beside Axiom, or above it - the repository's own, when Axiom runs from a build of
    /// it - each benchmarks/*/manifest.json.
    /// </summary>
    private static IEnumerable<string> ManifestsNearby()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        for (var step = 0; folder is not null && step < 6; step++, folder = folder.Parent)
        {
            var benchmarks = Path.Combine(folder.FullName, "benchmarks");
            if (!Directory.Exists(benchmarks)) continue;
            return Directory.EnumerateFiles(benchmarks, "manifest.json", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }

        return [];
    }

    private void AddDataset(string manifestPath)
    {
        var (manifest, _) = BenchmarkManifest.Load(manifestPath);
        if (manifest is null) return;
        foreach (ComboBoxItem existing in DatasetBox.Items)
            if (string.Equals(existing.Tag as string, manifestPath, StringComparison.OrdinalIgnoreCase)) return;
        DatasetBox.Items.Add(new ComboBoxItem { Content = $"{manifest.Id} - {manifest.Title}", Tag = manifestPath, ToolTip = manifestPath });
    }

    private void Dataset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if ((DatasetBox.SelectedItem as ComboBoxItem)?.Tag is not string manifestPath) return;
        var (manifest, problem) = BenchmarkManifest.Load(manifestPath);
        DatasetSaidText.Text = manifest is null ? problem
            : $"{manifest.Kind}, checked at {manifest.Depth.ToString().ToLowerInvariant()} depth" +
              (manifest.NeedsDatasetRoot ? "; its programs are outside the repository, so choose the folder they are in." : ".") +
              (manifest.Gate is null ? "" : " It has a gate.");
    }

    private void ChooseManifest_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose a benchmark manifest", Filter = "Benchmark manifest (*.json)|*.json" };
        if (dialog.ShowDialog() != true) return;
        AddDataset(dialog.FileName);
        foreach (ComboBoxItem item in DatasetBox.Items)
            if (string.Equals(item.Tag as string, dialog.FileName, StringComparison.OrdinalIgnoreCase)) DatasetBox.SelectedItem = item;
        if (DatasetBox.SelectedItem is null) DatasetSaidText.Text = BenchmarkManifest.Load(dialog.FileName).Problem;
    }

    private void ChooseDatasetFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder the dataset's programs are in" };
        if (dialog.ShowDialog() != true) return;
        _datasetFolder = dialog.FolderName;
        DatasetFolderText.Text = _datasetFolder;
    }

    /// <summary>Runs the dataset chosen in the background, saying what it is doing, and shows the run once it has finished.</summary>
    private async void RunBenchmark_Click(object sender, RoutedEventArgs e)
    {
        if (_http is null || (DatasetBox.SelectedItem as ComboBoxItem)?.Tag is not string manifestPath) return;
        var (manifest, problem) = BenchmarkManifest.Load(manifestPath);
        if (manifest is null)
        {
            BenchmarkProgressText.Text = problem;
            return;
        }

        var depth = BenchmarkDepthBox.SelectedIndex > 0 ? (CheckDepth?)(BenchmarkDepthBox.SelectedIndex - 1) : null;
        var runner = new BenchmarkRunner(_http) { Depth = depth, Budget = _budget, DatasetRoot = _datasetFolder };
        runner.Progress += said => Dispatcher.BeginInvoke(() => BenchmarkProgressText.Text = said);

        _running = new CancellationTokenSource();
        RunBenchmarkButton.IsEnabled = false;
        StopBenchmarkButton.IsEnabled = true;
        BenchmarkProgressText.Text = $"Running {manifest.Id}...";
        var holdToGate = HoldToGateBox.IsChecked == true;
        try
        {
            var stop = _running.Token;
            var outcome = await Task.Run(() => BenchmarkSession.RunAndSaveAsync(manifest, runner, BenchmarkSession.ResultsFolder, null, holdToGate, stop), stop);
            if (outcome.JsonPath is { } saved)
            {
                BenchmarkProgressText.Text = $"Finished: kept as {Path.GetFileName(saved)} and a web page beside it.";
                ShowRuns();
                ShowResult(saved);
            }
            else BenchmarkProgressText.Text = $"It could not run: {outcome.Problem}";
        }
        catch (OperationCanceledException)
        {
            BenchmarkProgressText.Text = "Stopped: nothing was kept from the run.";
        }
        finally
        {
            _running.Dispose();
            _running = null;
            RunBenchmarkButton.IsEnabled = true;
            StopBenchmarkButton.IsEnabled = false;
        }
    }

    private void StopBenchmark_Click(object sender, RoutedEventArgs e) => _running?.Cancel();

    private void ShowRuns()
    {
        var invariant = CultureInfo.InvariantCulture;
        var runs = BenchmarkSession.Saved(BenchmarkSession.ResultsFolder)
            .Select(saved => new BenchmarkRunRow(saved.Path, saved.Result.DatasetId, saved.Result.Environment.StartedUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", invariant),
                saved.Result.Environment.Axiom, BenchmarkResult.Percent(saved.Result.Score.StrictRecall), BenchmarkResult.Percent(saved.Result.Score.ValidatedPrecision),
                $"{saved.Result.Seconds.ToString("0.#", invariant)} s"))
            .ToList();
        RunRows.ItemsSource = runs;
        NoRunsText.Visibility = runs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowRun_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is BenchmarkRunRow row) ShowResult(row.Path);
    }

    /// <summary>Shows one kept run: its numbers, against the run it was compared with, its kinds, misses and unexplained findings.</summary>
    private void ShowResult(string jsonPath)
    {
        if (BenchmarkResult.Load(jsonPath) is not { } result) return;
        _reportShown = Path.ChangeExtension(jsonPath, ".html");
        OpenReportButton.IsEnabled = File.Exists(_reportShown);

        var invariant = CultureInfo.InvariantCulture;
        var score = result.Score;
        string Count(int count) => count.ToString("N0", invariant);
        ResultTitleText.Text = result.Title;
        ResultSaidText.Text = $"{result.DatasetId}, run {result.Environment.StartedUtc.ToLocalTime().ToString("d MMMM yyyy 'at' HH:mm", invariant)} by Axiom " +
                              $"{result.Environment.Axiom} at {result.Environment.Depth.ToString().ToLowerInvariant()} depth: {Count(result.Entries.Count)} " +
                              $"{(result.Entries.Count == 1 ? "program" : "programs")}, {Count(result.Entries.Sum(entry => entry.Lines))} lines, " +
                              $"{Count(score.Expected)} known mistakes, {Count(result.Findings.Count)} findings grouped into {Count(result.Actions.Actions)} actions " +
                              "(the actions are measured apart, never counted as mistakes found).";

        RecallValue.Text = BenchmarkResult.Percent(score.StrictRecall);
        RecallNote.Text = $"{Count(score.Found)} found, {Count(score.PlaceOnly)} by place only, {Count(score.Missed)} missed";
        PrecisionValue.Text = BenchmarkResult.Percent(score.ValidatedPrecision);
        PrecisionNote.Text = $"of reviewed findings; at the least {BenchmarkResult.Percent(score.LeastPrecision)}. " +
                             $"{Count(score.ValidatedFalsePositives)} false positives, {Count(score.NeedsReview)} needing review";
        FixesValue.Text = $"{Count(result.Fixes.FoundWithFix)} of {Count(result.Fixes.Found)}";
        FixesNote.Text = $"mistakes found came with a fix: {Count(result.Fixes.Verified)} verified, {Count(result.Fixes.Validated)} validated, " +
                         $"{Count(result.Fixes.Rejected)} rejected, {Count(result.Fixes.NotChecked)} not checked" +
                         (result.Fixes.Rechecks.Count > 0 ? $"; {Count(result.Fixes.RecheckedGoneCleanly)} of {Count(result.Fixes.Rechecks.Count)} rechecked went cleanly" : "");
        TimeValue.Text = $"{result.Seconds.ToString("0.#", invariant)} s";
        TimeNote.Text = $"peak {(result.PeakWorkingSetBytes / 1048576.0).ToString("N0", invariant)} MB in Axiom's own process";

        ComparisonText.Text = result.Comparison is { } comparison
            ? $"Against the run of {comparison.PreviousStartedUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", invariant)} (Axiom {comparison.PreviousAxiom}): recall " +
              $"{BenchmarkResult.Percent(comparison.RecallBefore)} to {BenchmarkResult.Percent(comparison.RecallNow)}, precision {BenchmarkResult.Percent(comparison.PrecisionBefore)} " +
              $"to {BenchmarkResult.Percent(comparison.PrecisionNow)}; found now: {Listed(comparison.NewlyFound)}; missed now: {Listed(comparison.NewlyMissed)}."
            : "No earlier run of this dataset with the same answer key to compare with.";
        GateText.Text = result.Gate is { } gate
            ? $"Gate {(gate.Passed ? "passed" : "failed")}: {string.Join("; ", gate.Failed.Concat(gate.Met))}."
            : "Not held to a gate.";

        KindRows.ItemsSource = score.ByDefect
            .Select(group => new BenchmarkKindRow(group.Group, Count(group.Expected), Count(group.Found), Count(group.PlaceOnly), Count(group.Missed), BenchmarkResult.Percent(group.Recall)))
            .ToList();
        MissedText.Text = result.Missed.Count == 0 ? "None."
            : string.Join(Environment.NewLine, result.Missed.Take(60).Select(missed => $"{missed.Id}: {missed.Defect}, {missed.File} line {missed.Line}" +
                                                                                       (missed.Statement is { } code ? $" - {code}" : ""))) +
              (result.Missed.Count > 60 ? $"{Environment.NewLine}and {result.Missed.Count - 60} more, in the full report." : "");
        var unexplained = result.Unmatched.Where(unmatched => unmatched.Verdict != UnmatchedVerdict.Duplicate).ToList();
        UnmatchedText.Text = unexplained.Count == 0 ? "None."
            : string.Join(Environment.NewLine, unexplained.Take(60).Select(unmatched =>
                $"{VerdictSaid(unmatched.Verdict)}: {unmatched.Finding.Title} ({unmatched.Finding.Rule}), {unmatched.Finding.File} line {unmatched.Finding.Line}"));
    }

    private static string VerdictSaid(UnmatchedVerdict verdict) => verdict switch
    {
        UnmatchedVerdict.FalsePositive => "False positive",
        UnmatchedVerdict.RealButNotInTheKey => "Real, not in the key",
        _ => "Needs review",
    };

    private static string Listed(IReadOnlyList<string> items) => items.Count == 0 ? "none" : string.Join(", ", items.Take(12)) + (items.Count > 12 ? $" and {items.Count - 12} more" : "");

    private void OpenReport_Click(object sender, RoutedEventArgs e)
    {
        if (_reportShown is { } page && File.Exists(page)) Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
    }

    private void OpenResultsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(BenchmarkSession.ResultsFolder);
        Process.Start(new ProcessStartInfo(BenchmarkSession.ResultsFolder) { UseShellExecute = true });
    }
}
