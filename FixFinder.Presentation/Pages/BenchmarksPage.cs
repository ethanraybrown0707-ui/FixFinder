using System.Globalization;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Benchmarking.Reporting;
using FixFinder.Core.Benchmarking.Runner;
using FixFinder.Core.Checking;

namespace FixFinder.Presentation;

/// <summary>One kind of known mistake in the run shown: how many there were, found, found by place only, and missed.</summary>
public sealed record BenchmarkKindRow(string Kind, string Known, string Found, string PlaceOnly, string Missed, string Recall);

/// <summary>One run kept in the results folder.</summary>
public sealed record BenchmarkRunRow(string Path, string Dataset, string Date, string Axiom, string Recall, string Precision, string Time);

/// <summary>A dataset whose mistakes are known, which Axiom can be measured on.</summary>
public sealed record DatasetChoice(string ManifestPath, string Name);

/// <summary>How accurately Axiom finds the mistakes of a dataset whose mistakes are known, run against run: measured on this computer, or not shown.</summary>
public sealed class BenchmarksPage : PageModel
{
    /// <summary>The most misses, and the most findings no known mistake explains, listed here; the full report has them all.</summary>
    private const int MostListed = 60;

    private readonly IDesktop _desktop;
    private CancellationTokenSource? _stop;
    private DatasetChoice? _dataset;
    private BenchmarkResult? _shown;
    private string? _reportShown;
    private string? _datasetFolder;
    private string _progressSaid = "";

    public BenchmarksPage(AnalysisSession session, IDesktop desktop) : base(session)
    {
        _desktop = desktop;
        Run = new Press(() => _ = RunAsync(), () => _stop is null && Dataset is not null);
        Stop = new Press(() => _stop?.Cancel(), () => _stop is not null);
        ChooseManifest = new Press(() => _ = ChooseManifestAsync());
        ChooseFolder = new Press(() => _ = ChooseFolderAsync());
        ShowRun = new Press(run => ShowResult(((BenchmarkRunRow)run!).Path));
        OpenReport = new Press(() => Open(_reportShown!), () => _reportShown is not null && File.Exists(_reportShown));
        OpenFolder = new Press(() =>
        {
            Directory.CreateDirectory(BenchmarkSession.ResultsFolder);
            Open(BenchmarkSession.ResultsFolder);
        });
    }

    public Press Run { get; }

    public Press Stop { get; }

    public Press ChooseManifest { get; }

    public Press ChooseFolder { get; }

    public Press ShowRun { get; }

    public Press OpenReport { get; }

    public Press OpenFolder { get; }

    private void Open(string path)
    {
        if (_desktop.Open(path) is { } problem) _ = _desktop.TellAsync(problem);
    }

    public IReadOnlyList<DatasetChoice> Datasets { get; private set; } = [];

    public DatasetChoice? Dataset
    {
        get => _dataset;
        set
        {
            if (!Set(ref _dataset, value)) return;
            Changed(nameof(DatasetSaid));
            Run.AskAgain();
        }
    }

    public string DatasetSaid
    {
        get
        {
            if (Dataset is null) return "No dataset is beside Axiom. Choose a manifest to use one.";
            var (manifest, problem) = BenchmarkManifest.Load(Dataset.ManifestPath);
            return manifest is null ? problem ?? ""
                : $"{manifest.Kind}, analysed at {manifest.Depth.ToString().ToLowerInvariant()} depth" +
                  (manifest.NeedsDatasetRoot ? "; its programs are elsewhere, so choose the folder they are in." : ".") + (manifest.Gate is null ? "" : " It has a gate.");
        }
    }

    public IReadOnlyList<string> Depths { get; } = ["As the dataset says", "Quick", "Standard", "Deep"];

    public int ChosenDepth { get; set; }

    public bool HoldToGate { get; set; }

    public string DatasetFolder => _datasetFolder ?? "None chosen";

    public string ProgressSaid { get => _progressSaid; private set => Set(ref _progressSaid, value); }

    public IReadOnlyList<BenchmarkRunRow> Runs { get; private set; } = [];

    public bool HasNoRuns => Runs.Count == 0;

    public bool HasResult => _shown is not null;

    public string ResultTitle => _shown?.Title ?? "No run yet";

    public string ResultSaid => _shown is not { } result ? "Run a dataset, and its numbers are shown here."
        : $"{result.DatasetId}, run {result.Environment.StartedUtc.ToLocalTime():d MMMM yyyy, HH:mm} by Axiom {result.Environment.Axiom} at " +
          $"{result.Environment.Depth.ToString().ToLowerInvariant()} depth: {Shown.Counted(result.Entries.Count, "program", "programs")}, {Count(result.Entries.Sum(entry => entry.Lines))} lines, " +
          $"{Count(result.Score.Expected)} known mistakes, {Count(result.Findings.Count)} findings grouped into {Count(result.Actions.Actions)} actions " +
          "(the actions are measured apart, never counted as mistakes found).";

    private static string Count(int count) => count.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>The run's headline numbers, each with what it is of.</summary>
    public IReadOnlyList<ProgramFact> Numbers => _shown is not { Score: var score } result ? []
        :
        [
            new("Recall", BenchmarkResult.Percent(score.StrictRecall), $"{Count(score.Found)} found, {Count(score.PlaceOnly)} by place only, {Count(score.Missed)} missed"),
            new("Precision", BenchmarkResult.Percent(score.ValidatedPrecision),
                $"Of reviewed findings; at the least {BenchmarkResult.Percent(score.LeastPrecision)}. {Count(score.ValidatedFalsePositives)} false positives, {Count(score.NeedsReview)} needing review"),
            new("Fixes", $"{Count(result.Fixes.FoundWithFix)} of {Count(result.Fixes.Found)}",
                $"Mistakes found came with a fix: {Count(result.Fixes.Verified)} verified, {Count(result.Fixes.Validated)} validated, {Count(result.Fixes.Rejected)} rejected, " +
                $"{Count(result.Fixes.NotChecked)} not checked" +
                (result.Fixes.Rechecks.Count > 0 ? $"; {Count(result.Fixes.RecheckedGoneCleanly)} of {Count(result.Fixes.Rechecks.Count)} rechecked went cleanly" : "")),
            new("Time and memory", $"{result.Seconds:0.#} s", $"Peak {result.PeakWorkingSetBytes / 1048576.0:N0} MB in Axiom's own process"),
        ];

    public string ComparisonSaid => _shown is null ? ""
        : _shown.Comparison is { } comparison
            ? $"Against the run of {comparison.PreviousStartedUtc.ToLocalTime():d MMM yyyy, HH:mm} (Axiom {comparison.PreviousAxiom}): recall " +
              $"{BenchmarkResult.Percent(comparison.RecallBefore)} to {BenchmarkResult.Percent(comparison.RecallNow)}, precision {BenchmarkResult.Percent(comparison.PrecisionBefore)} " +
              $"to {BenchmarkResult.Percent(comparison.PrecisionNow)}; found now: {Listed(comparison.NewlyFound)}; missed now: {Listed(comparison.NewlyMissed)}."
            : "No earlier run of this dataset with the same answer key to compare with.";

    public string GateSaid => _shown is null ? ""
        : _shown.Gate is { } gate ? $"Gate {(gate.Passed ? "passed" : "failed")}: {string.Join("; ", gate.Failed.Concat(gate.Met))}." : "Not held to a gate.";

    public IReadOnlyList<BenchmarkKindRow> Kinds => _shown is null ? []
        :
        [
            .. _shown.Score.ByDefect.Select(group =>
                new BenchmarkKindRow(group.Group, Count(group.Expected), Count(group.Found), Count(group.PlaceOnly), Count(group.Missed), BenchmarkResult.Percent(group.Recall))),
        ];

    public IReadOnlyList<string> Missed => ListedOrNone([.. (_shown?.Missed ?? []).Select(missed =>
        $"{missed.Id}: {missed.Defect}, {missed.File} line {missed.Line}{(missed.Statement is { } code ? $": {code}" : "")}")]);

    public IReadOnlyList<string> Unexplained => ListedOrNone([.. (_shown?.Unmatched ?? []).Where(unmatched => unmatched.Verdict != UnmatchedVerdict.Duplicate).Select(unmatched =>
        $"{VerdictSaid(unmatched.Verdict)}: {unmatched.Finding.Title} ({unmatched.Finding.Rule}), {unmatched.Finding.File} line {unmatched.Finding.Line}")]);

    private static IReadOnlyList<string> ListedOrNone(IReadOnlyList<string> lines) =>
        lines.Count == 0 ? ["None."] : lines.Count <= MostListed ? lines : [.. lines.Take(MostListed), $"and {lines.Count - MostListed} more, in the full report."];

    private static string VerdictSaid(UnmatchedVerdict verdict) => verdict switch
    {
        UnmatchedVerdict.FalsePositive => "False positive",
        UnmatchedVerdict.RealButNotInTheKey => "Real, not in the key",
        _ => "Needs review",
    };

    private static string Listed(IReadOnlyList<string> items) => items.Count == 0 ? "none" : string.Join(", ", items.Take(12)) + (items.Count > 12 ? $" and {items.Count - 12} more" : "");

    public override void Refresh()
    {
        if (Datasets.Count == 0)
        {
            Datasets = [.. ManifestsNearby().Select(ChoiceOf).OfType<DatasetChoice>()];
            _dataset = Datasets.FirstOrDefault();
        }

        ReadRuns();
        if (_shown is null && Runs is [var newest, ..]) ShowResult(newest.Path);
        foreach (var press in new[] { Run, Stop, OpenReport }) press.AskAgain();
        base.Refresh();
    }

    /// <summary>The manifests in a benchmarks folder beside Axiom, or above it, as the repository's own are when Axiom runs from a build of it.</summary>
    private static IEnumerable<string> ManifestsNearby()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        for (var step = 0; folder is not null && step < 6; step++, folder = folder.Parent)
        {
            var benchmarks = Path.Combine(folder.FullName, "benchmarks");
            if (Directory.Exists(benchmarks))
                return Directory.EnumerateFiles(benchmarks, "manifest.json", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).ToList();
        }

        return [];
    }

    private static DatasetChoice? ChoiceOf(string manifestPath) => BenchmarkManifest.Load(manifestPath).Manifest is { } manifest ? new DatasetChoice(manifestPath, $"{manifest.Id}: {manifest.Title}") : null;

    private async Task ChooseManifestAsync()
    {
        if (await _desktop.ChooseFileAsync("Choose a benchmark manifest", new FileKind("Benchmark manifest", [".json"])) is not { } path) return;
        if (ChoiceOf(path) is not { } choice)
        {
            await _desktop.TellAsync($"It is not a benchmark manifest: {BenchmarkManifest.Load(path).Problem}");
            return;
        }

        if (Datasets.FirstOrDefault(known => AnalysisSession.SameFile(known.ManifestPath, path)) is { } known) choice = known;
        else Datasets = [.. Datasets, choice];
        Changed(nameof(Datasets));
        Dataset = choice;
    }

    private async Task ChooseFolderAsync()
    {
        if (await _desktop.ChooseFolderAsync("Choose the folder the dataset's programs are in") is not { } folder) return;
        _datasetFolder = folder;
        Changed(nameof(DatasetFolder));
    }

    /// <summary>Runs the dataset chosen away from the window, saying what it is doing, and shows the run once it has finished.</summary>
    private async Task RunAsync()
    {
        var (manifest, problem) = BenchmarkManifest.Load(Dataset!.ManifestPath);
        if (manifest is null)
        {
            ProgressSaid = problem ?? "";
            return;
        }

        var runner = new BenchmarkRunner(Session.Http)
        {
            Depth = ChosenDepth > 0 ? (CheckDepth)(ChosenDepth - 1) : null, Budget = Session.Preferences.LargeFiles, DatasetRoot = _datasetFolder,
        };
        runner.Progress += said => _desktop.OnTheWindow(() => ProgressSaid = said);

        using var stop = new CancellationTokenSource();
        _stop = stop;
        Run.AskAgain();
        Stop.AskAgain();
        ProgressSaid = $"Running {manifest.Id}…";
        try
        {
            var outcome = await Task.Run(() => BenchmarkSession.RunAndSaveAsync(manifest, runner, BenchmarkSession.ResultsFolder, null, HoldToGate, stop.Token), stop.Token);
            if (outcome.JsonPath is { } saved)
            {
                ProgressSaid = $"Finished: kept as {Path.GetFileName(saved)}, with a web page beside it.";
                ReadRuns();
                ShowResult(saved);
            }
            else ProgressSaid = $"It could not run: {outcome.Problem}";
        }
        catch (OperationCanceledException)
        {
            ProgressSaid = "Stopped. Nothing was kept from the run.";
        }
        finally
        {
            _stop = null;
            Run.AskAgain();
            Stop.AskAgain();
        }
    }

    private void ReadRuns() =>
        Runs =
        [
            .. BenchmarkSession.Saved(BenchmarkSession.ResultsFolder).Select(saved => new BenchmarkRunRow(saved.Path, saved.Result.DatasetId,
                saved.Result.Environment.StartedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm"), saved.Result.Environment.Axiom, BenchmarkResult.Percent(saved.Result.Score.StrictRecall),
                BenchmarkResult.Percent(saved.Result.Score.ValidatedPrecision), $"{saved.Result.Seconds:0.#} s")),
        ];

    private void ShowResult(string jsonPath)
    {
        if (BenchmarkResult.Load(jsonPath) is not { } result) return;
        (_shown, _reportShown) = (result, Path.ChangeExtension(jsonPath, ".html"));
        OpenReport.AskAgain();
        AllChanged();
    }
}
