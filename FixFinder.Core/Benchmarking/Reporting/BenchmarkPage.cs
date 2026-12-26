using FixFinder.Core.Checking;
using System.Globalization;
using System.Net;
using System.Text;

namespace FixFinder.Core.Benchmarking.Reporting;

/// <summary>
/// A benchmark result as one web page needing nothing else - no script, nothing fetched - to keep beside its JSON: the
/// headline numbers, each group, every mistake missed, every finding left unexplained, the fixes and how the run was made.
/// </summary>
public static class BenchmarkPage
{
    public static string Of(BenchmarkResult result)
    {
        var page = new StringBuilder();
        var score = result.Score;
        page.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><title>Axiom benchmark: ").Append(Text(result.Title)).Append("</title>\n<style>")
            .Append("body{font-family:Segoe UI,Arial,sans-serif;margin:2rem auto;max-width:72rem;color:#1d2330;line-height:1.45}")
            .Append("h1{font-size:1.6rem}h2{font-size:1.2rem;margin-top:2rem;border-bottom:1px solid #d5d9e0;padding-bottom:.25rem}")
            .Append("table{border-collapse:collapse;width:100%;margin:.5rem 0}th,td{border:1px solid #d5d9e0;padding:.3rem .5rem;text-align:left;vertical-align:top}")
            .Append("th{background:#f2f4f7}.tiles{display:flex;flex-wrap:wrap;gap:.75rem}.tile{border:1px solid #d5d9e0;border-radius:8px;padding:.6rem .9rem;min-width:10rem}")
            .Append(".tile b{display:block;font-size:1.4rem}.passed{color:#17663a}.failed{color:#a3231a}code{background:#f2f4f7;padding:0 .2rem}")
            .Append("</style></head><body>\n");

        page.Append("<h1>").Append(Text(result.Title)).Append("</h1>\n<p>Dataset <code>").Append(Text(result.DatasetId)).Append("</code> (").Append(result.Kind)
            .Append("), checked at ").Append(result.Environment.Depth.ToString().ToLowerInvariant()).Append(" depth by Axiom ").Append(Text(result.Environment.Axiom))
            .Append(" on ").Append(result.Environment.StartedUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" UTC.</p>\n");

        if (result.Gate is { } gate)
            page.Append("<p class=\"").Append(gate.Passed ? "passed" : "failed").Append("\"><b>Gate ").Append(gate.Passed ? "passed" : "failed").Append(".</b> ")
                .Append(Text(string.Join("; ", gate.Failed.Concat(gate.Met)))).Append("</p>\n");

        page.Append("<div class=\"tiles\">");
        Tile(page, "Known mistakes", Count(score.Expected));
        Tile(page, "Found", $"{Count(score.Found)} ({BenchmarkResult.Percent(score.StrictRecall)})");
        Tile(page, "Place only, other check", Count(score.PlaceOnly));
        Tile(page, "Missed", Count(score.Missed));
        Tile(page, "Precision, reviewed findings", BenchmarkResult.Percent(score.ValidatedPrecision));
        Tile(page, "Precision, at the least", BenchmarkResult.Percent(score.LeastPrecision));
        Tile(page, "F1", score.F1 is { } f1 ? f1.ToString("0.000", CultureInfo.InvariantCulture) : "not measured");
        Tile(page, "Confirmed false positives", Count(score.ValidatedFalsePositives));
        Tile(page, "Needing review", Count(score.NeedsReview));
        Tile(page, "Time", $"{result.Seconds:0.#} s");
        Tile(page, "Peak memory", $"{result.PeakWorkingSetBytes / 1048576.0:N0} MB");
        page.Append("</div>\n");

        page.Append("<p>A mistake counts as found only when a finding of a check that counts as finding its kind is within ")
            .Append("the line tolerance. Precision over reviewed findings leaves out the ").Append(Count(score.NeedsReview))
            .Append(" findings nobody has decided on; the least precision counts them, and the places found by another kind of check, as wrong. ")
            .Append("Exact line: ").Append(BenchmarkResult.Percent(score.ExactLineShare)).Append(" of the mistakes found; mean distance ")
            .Append(score.MeanLineDistance is { } distance ? distance.ToString("0.##", CultureInfo.InvariantCulture) : "not measured").Append(" lines. ")
            .Append("Kind right where the place was found: ").Append(BenchmarkResult.Percent(score.CategoryAccuracy)).Append(".</p>\n");

        if (result.Comparison is { } comparison)
        {
            page.Append("<h2>Since the run compared with</h2>\n<table><tr><th></th><th>Before (").Append(Text(comparison.PreviousAxiom)).Append(", ")
                .Append(comparison.PreviousStartedUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(" UTC)</th><th>Now</th></tr>\n");
            Row(page, "Recall", BenchmarkResult.Percent(comparison.RecallBefore), BenchmarkResult.Percent(comparison.RecallNow));
            Row(page, "Precision, reviewed findings", BenchmarkResult.Percent(comparison.PrecisionBefore), BenchmarkResult.Percent(comparison.PrecisionNow));
            Row(page, "Confirmed false positives", Count(comparison.FalsePositivesBefore), Count(comparison.FalsePositivesNow));
            Row(page, "Needing review", Count(comparison.NeedsReviewBefore), Count(comparison.NeedsReviewNow));
            Row(page, "Time", $"{comparison.SecondsBefore:0.#} s", $"{comparison.SecondsNow:0.#} s");
            Row(page, "Peak memory", $"{comparison.PeakBefore / 1048576.0:N0} MB", $"{comparison.PeakNow / 1048576.0:N0} MB");
            page.Append("</table>\n<p>Found now, missed before: ").Append(Text(Listed(comparison.NewlyFound))).Append(". Missed now, found before: ")
                .Append(Text(Listed(comparison.NewlyMissed))).Append(".</p>\n");
        }

        Groups(page, "By kind of mistake", score.ByDefect);
        Groups(page, "By severity", score.BySeverity);
        Groups(page, "By how the mistake is known", score.ByClass);
        Groups(page, "By category", score.ByCategory);

        page.Append("<h2>Fixes of the mistakes found</h2>\n<p>").Append(Count(result.Fixes.FoundWithFix)).Append(" of the ").Append(Count(result.Fixes.Found))
            .Append(" mistakes found came with a fix: ").Append(Count(result.Fixes.Verified)).Append(" verified against the available requirements, ")
            .Append(Count(result.Fixes.Validated)).Append(" validated against the available checks, ").Append(Count(result.Fixes.Inconclusive)).Append(" inconclusive, ")
            .Append(Count(result.Fixes.Suggested)).Append(" suggested, ").Append(Count(result.Fixes.Rejected)).Append(" rejected, ")
            .Append(Count(result.Fixes.NotChecked)).Append(" not checked by the fix engine, which works through the first ")
            .Append(CheckLimits.Standard.FixesFollowed).Append(" findings of a report, ").Append(CheckLimits.Deep.FixesFollowed).Append(" at deep depth.</p>\n");
        if (result.Fixes.Rechecks.Count > 0)
        {
            page.Append("<p>Applied in a copy and read again at quick depth: ").Append(Count(result.Fixes.RecheckedGoneCleanly)).Append(" of ")
                .Append(Count(result.Fixes.Rechecks.Count)).Append(" made the finding go without any rule finding more.</p>\n<table><tr><th>Mistake</th><th>Rule</th><th>Line</th><th>What came of it</th></tr>\n");
            foreach (var recheck in result.Fixes.Rechecks) Row(page, recheck.DefectId, recheck.Rule, recheck.Line.ToString(CultureInfo.InvariantCulture), recheck.Said);
            page.Append("</table>\n");
        }

        page.Append("<h2>Findings and actions</h2>\n<p>").Append(Count(result.Actions.Findings)).Append(" findings were grouped into ").Append(Count(result.Actions.Actions))
            .Append(" recommended actions; the actions are measured apart and never counted as mistakes found. ").Append(Count(result.Actions.DefectsCovered))
            .Append(" mistakes found are in some action; ").Append(Count(result.Actions.ActionsMixingKinds)).Append(" actions group mistakes of more than one kind; ")
            .Append(Count(result.Actions.DefectsSplitAcrossActions)).Append(" kinds of mistake are spread over more than one action.</p>\n");

        page.Append("<h2>Missed (").Append(Count(result.Missed.Count)).Append(")</h2>\n<table><tr><th>Id</th><th>Kind</th><th>File</th><th>Line</th><th>Code</th></tr>\n");
        foreach (var missed in result.Missed) Row(page, missed.Id, missed.Defect, missed.File, missed.Line.ToString(CultureInfo.InvariantCulture), missed.Statement ?? "");
        page.Append("</table>\n");

        var unexplained = result.Unmatched.Where(unmatched => unmatched.Verdict != UnmatchedVerdict.Duplicate).ToList();
        page.Append("<h2>Findings no known mistake explains (").Append(Count(unexplained.Count)).Append(")</h2>\n<table><tr><th>Taken as</th><th>Rule</th><th>File</th><th>Line</th><th>Title</th><th>Why</th></tr>\n");
        foreach (var unmatched in unexplained)
            Row(page, unmatched.Verdict.ToString(), unmatched.Finding.Rule, unmatched.Finding.File, unmatched.Finding.Line?.ToString(CultureInfo.InvariantCulture) ?? "",
                unmatched.Finding.Title, unmatched.Why);
        page.Append("</table>\n");

        page.Append("<h2>Found (").Append(Count(result.Matches.Count)).Append(")</h2>\n<table><tr><th>Id</th><th>Kind</th><th>Line</th><th>Paired</th><th>Rule</th><th>Finding's line</th></tr>\n");
        foreach (var match in result.Matches)
            Row(page, match.DefectId, match.Defect, match.Line.ToString(CultureInfo.InvariantCulture), match.Stage.ToString(), match.Rule, match.FindingLine.ToString(CultureInfo.InvariantCulture));
        page.Append("</table>\n");

        page.Append("<h2>How the run was made</h2>\n<ul>");
        foreach (var step in result.Setup) page.Append("<li>").Append(Text(step)).Append("</li>");
        foreach (var problem in result.KeyProblems) page.Append("<li>Answer key: ").Append(Text(problem)).Append("</li>");
        page.Append("<li>Answer key checked against the programs: of ").Append(Count(result.KeyCheck.Checked)).Append(" mistakes giving their code, ")
            .Append(Count(result.KeyCheck.AtTheLine)).Append(" hold it on the line given, ").Append(Count(result.KeyCheck.Nearby)).Append(" within the tolerance, ")
            .Append(Count(result.KeyCheck.NotFound.Count)).Append(" not at all").Append(result.KeyCheck.NotFound.Count > 0 ? $" ({Text(Listed(result.KeyCheck.NotFound))})" : "").Append(".</li>");
        page.Append("<li>").Append(Text($"{result.Environment.OperatingSystem}, {result.Environment.Runtime}, {result.Environment.Processors} processors" +
                                         (result.Environment.Processor is { } processor ? $" ({processor})" : "") + $", {result.Environment.MemoryBytes / 1073741824.0:0.#} GB of memory")).Append("</li>");
        page.Append("<li>Large files: ").Append(result.Environment.Budget.MaxConcurrentUnits).Append(" checks at once, ").Append(result.Environment.Budget.MaxUnitTimeSeconds)
            .Append(" seconds each, ").Append(result.Environment.Budget.MaxAnalysisMemoryMB.ToString("N0", CultureInfo.InvariantCulture)).Append(" MB, solver work ")
            .Append(result.Environment.Budget.MaxSolverWork.ToString("N0", CultureInfo.InvariantCulture)).Append("</li>");
        foreach (var toolchain in result.Environment.Toolchains) page.Append("<li>").Append(Text(toolchain)).Append("</li>");
        page.Append("</ul>\n");

        foreach (var entry in result.Entries)
        {
            page.Append("<h2>").Append(Text(entry.File)).Append("</h2>\n<p>").Append(Count(entry.Lines)).Append(" lines, ").Append($"{entry.Bytes / 1048576.0:0.00}")
                .Append(" MB, checked in ").Append($"{entry.Seconds:0.#}").Append(" s, ").Append(Count(entry.Findings)).Append(" findings.")
                .Append(entry.CouldNotCheck is { } why ? $" It could not be checked: {Text(why)}." : "");
            if (entry.Reach is { } reach)
                page.Append(" Functions read: ").Append(Count(reach.Functions)).Append("; holding a possible mistake or a step that can fail: ").Append(Count(reach.CouldSettle))
                    .Append("; of those followed: ").Append(Count(reach.FollowedOfThoseThatCouldSettle)).Append('.');
            page.Append("</p>\n<ul>");
            foreach (var line in entry.Coverage) page.Append("<li>").Append(Text(line)).Append("</li>");
            foreach (var line in entry.NotCovered) page.Append("<li><b>Not looked at:</b> ").Append(Text(line)).Append("</li>");
            page.Append("</ul>\n");
        }

        page.Append("</body></html>\n");
        return page.ToString();
    }

    private static void Tile(StringBuilder page, string label, string value) =>
        page.Append("<div class=\"tile\">").Append(Text(label)).Append("<b>").Append(Text(value)).Append("</b></div>");

    private static void Row(StringBuilder page, params string[] cells)
    {
        page.Append("<tr>");
        foreach (var cell in cells) page.Append("<td>").Append(Text(cell)).Append("</td>");
        page.Append("</tr>\n");
    }

    private static void Groups(StringBuilder page, string heading, IReadOnlyList<GroupScore> groups)
    {
        page.Append("<h2>").Append(Text(heading)).Append("</h2>\n<table><tr><th>Group</th><th>Known</th><th>Found</th><th>Place only</th><th>Missed</th><th>Recall</th></tr>\n");
        foreach (var group in groups)
            Row(page, group.Group, Count(group.Expected), Count(group.Found), Count(group.PlaceOnly), Count(group.Missed), BenchmarkResult.Percent(group.Recall));
        page.Append("</table>\n");
    }

    private static string Listed(IReadOnlyList<string> items) => items.Count == 0 ? "none" : string.Join(", ", items.Take(40)) + (items.Count > 40 ? $" and {items.Count - 40} more" : "");

    private static string Count(int count) => count.ToString("N0", CultureInfo.InvariantCulture);

    private static string Text(string text) => WebUtility.HtmlEncode(text);
}
