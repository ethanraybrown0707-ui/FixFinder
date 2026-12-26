using System.Globalization;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Benchmarking.Runner;
using FixFinder.Core.Engine;

namespace FixFinder.Core.Benchmarking.Reporting;

/// <summary>What one benchmark session came to: the result and where it was written, or why there is none.</summary>
public sealed record BenchmarkOutcome(BenchmarkResult? Result, string? Problem, string? JsonPath, string? HtmlPath);

/// <summary>
/// A benchmark run as the command line and the window make one: run, compared with the run given or else the last one of the
/// same dataset in the folder, held to its gate when asked, and written there as JSON and as a web page.
/// </summary>
public static class BenchmarkSession
{
    /// <summary>Where the window keeps its benchmark results: in Axiom's data folder.</summary>
    public static string ResultsFolder => Path.Combine(DataFolder.Root, "benchmarks");

    public static async Task<BenchmarkOutcome> RunAndSaveAsync(BenchmarkManifest manifest, BenchmarkRunner runner, string folder, string? comparePath, bool holdToGate,
        CancellationToken cancellationToken = default)
    {
        var (result, problem) = await runner.RunAsync(manifest, cancellationToken);
        if (result is null) return new BenchmarkOutcome(null, problem, null, null);

        var previous = comparePath is { Length: > 0 } ? BenchmarkResult.Load(comparePath) : Saved(folder).FirstOrDefault(saved => saved.Result.DatasetId == manifest.Id).Result;
        if (comparePath is { Length: > 0 } && previous is null) return new BenchmarkOutcome(null, $"{Path.GetFileName(comparePath)} is not a benchmark result", null, null);
        if (previous is not null) result = result with { Comparison = result.ComparedWith(previous) };
        if (holdToGate && manifest.Gate is { } gate) result = result with { Gate = result.Checked(gate) };

        var stem = $"{manifest.Id}-{result.Environment.StartedUtc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
        var jsonPath = Path.Combine(folder, stem + ".json");
        var htmlPath = Path.Combine(folder, stem + ".html");
        result.Save(jsonPath);
        await File.WriteAllTextAsync(htmlPath, BenchmarkPage.Of(result), cancellationToken);
        return new BenchmarkOutcome(result, null, jsonPath, htmlPath);
    }

    /// <summary>The results written in a folder, the newest first.</summary>
    public static IReadOnlyList<(string Path, BenchmarkResult Result)> Saved(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return [.. Directory.EnumerateFiles(folder, "*.json")
            .Select(path => (Path: path, Result: BenchmarkResult.Load(path)))
            .Where(saved => saved.Result is { DatasetId.Length: > 0 })
            .Select(saved => (saved.Path, Result: saved.Result!))
            .OrderByDescending(saved => saved.Result.Environment.StartedUtc)];
    }

    /// <summary>The headline numbers of a run, a line each, as the command line prints them.</summary>
    public static IReadOnlyList<string> Summary(BenchmarkResult result)
    {
        var score = result.Score;
        var invariant = CultureInfo.InvariantCulture;
        string Count(int count) => count.ToString("N0", invariant);
        var lines = new List<string>
        {
            $"benchmark {result.DatasetId}: {Count(result.Entries.Count)} {(result.Entries.Count == 1 ? "program" : "programs")}, " +
            $"{Count(result.Entries.Sum(entry => entry.Lines))} lines, checked at {result.Environment.Depth.ToString().ToLowerInvariant()} depth",
        };
        if (result.Entries.Where(entry => entry.Reach is not null).Select(entry => entry.Reach!).ToList() is { Count: > 0 } reached)
            lines.Add($"  functions: {Count(reached.Sum(reach => reach.Functions))} read, {Count(reached.Sum(reach => reach.CouldSettle))} holding a possible mistake " +
                      $"or a step that can fail, {Count(reached.Sum(reach => reach.FollowedOfThoseThatCouldSettle))} of those followed");
        lines.Add($"  {Count(score.Expected)} known mistakes: {Count(score.Found)} found, {Count(score.PlaceOnly)} at the place by another kind of check, {Count(score.Missed)} missed");
        lines.Add($"  {Count(result.Findings.Count)} findings: {Count(score.Found + score.PlaceOnly)} paired, {Count(score.Duplicates)} duplicates, " +
                  $"{Count(score.ValidatedFalsePositives)} confirmed false positives, {Count(score.RealButNotInTheKey)} real but not in the key, {Count(score.NeedsReview)} needing review");
        lines.Add($"  recall {BenchmarkResult.Percent(score.StrictRecall)}, precision {BenchmarkResult.Percent(score.ValidatedPrecision)} of reviewed findings " +
                  $"(at the least {BenchmarkResult.Percent(score.LeastPrecision)}), F1 {(score.F1 is { } f1 ? f1.ToString("0.000", invariant) : "not measured")}");
        lines.Add($"  {Count(result.Actions.Actions)} recommended actions group the findings; actions are measured apart, never counted as mistakes found");
        lines.Add($"  fixes: {Count(result.Fixes.FoundWithFix)} of {Count(result.Fixes.Found)} mistakes found came with one; {Count(result.Fixes.Verified)} verified, " +
                  $"{Count(result.Fixes.Validated)} validated, {Count(result.Fixes.Rejected)} rejected, {Count(result.Fixes.NotChecked)} not checked by the fix engine" +
                  (result.Fixes.Rechecks.Count > 0 ? $"; {Count(result.Fixes.RecheckedGoneCleanly)} of {Count(result.Fixes.Rechecks.Count)} rechecked made the finding go cleanly" : ""));
        lines.Add($"  time {result.Seconds.ToString("0.#", invariant)} s, peak memory {(result.PeakWorkingSetBytes / 1048576.0).ToString("N0", invariant)} MB (Axiom's own process)");
        foreach (var step in result.Setup) lines.Add($"  setup: {step}");
        foreach (var problem in result.KeyProblems) lines.Add($"  answer key: {problem}");
        if (result.KeyCheck.Checked > 0)
            lines.Add($"  answer key against the programs: {Count(result.KeyCheck.AtTheLine)} of {Count(result.KeyCheck.Checked)} on the line given, " +
                      $"{Count(result.KeyCheck.Nearby)} nearby, {Count(result.KeyCheck.NotFound.Count)} not found");
        if (result.Comparison is { } comparison)
            lines.Add($"  against the run of {comparison.PreviousStartedUtc.ToString("yyyy-MM-dd HH:mm", invariant)} UTC: recall {BenchmarkResult.Percent(comparison.RecallBefore)} " +
                      $"-> {BenchmarkResult.Percent(comparison.RecallNow)}, {Count(comparison.NewlyFound.Count)} found now, {Count(comparison.NewlyMissed.Count)} missed now");
        if (result.Gate is { } gate)
            lines.Add($"  gate {(gate.Passed ? "passed" : "failed")}: {string.Join("; ", gate.Failed.Concat(gate.Met))}");
        return lines;
    }
}
