using System.Text.Json;
using FixFinder.Core.Checking;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// The report as a PDF and as JSON: the same check as the web page says, each of its findings with its cause and fix - and,
/// in the PDF, what it leaves to the web page said at its end.
/// </summary>
public class ReportPdfAndJsonTests
{
    private static Finding Found(string title, Severity severity = Severity.Error, FindingKind kind = FindingKind.Syntax) => new()
    {
        Kind = kind,
        Severity = severity,
        Confidence = Confidence.Certain,
        File = @"C:\coursework\Marks.java",
        Line = 7,
        Title = title,
        Explanation = "The student wording, with `total` in it.",
        WhyItMatters = "Nothing runs.",
        SuggestedFix = "Put a semicolon at the end.",
        CorrectedExample = "int total = 0;",
        ExampleIsFromYourCode = true,
    };

    private static ReportPage Page(IReadOnlyList<Finding> findings, string? health = null, IReadOnlyList<string>? output = null) => new()
    {
        Program = "Marks.java",
        Language = "Java",
        CheckedAt = new DateTimeOffset(2026, 10, 3, 14, 5, 0, TimeSpan.Zero),
        HowItRan = "Building it with javac, then running it with java.",
        SyntaxSummary = "1 error stops it building",
        LogicSummary = "No logic mistakes found",
        Notes = ["A note about the run."],
        Findings = findings,
        Health = health,
        Output = output ?? [],
    };

    [Fact]
    public void ThePdfHasTheSummaryEachFindingAndWhatItLeavesOut()
    {
        var paragraphs = Page([Found("';' expected"), Found("A loop that does more work than it needs", Severity.Suggestion, FindingKind.Performance)],
            output: ["Total: 12"]).PdfParagraphs();

        Assert.Contains(paragraphs, said => said is { Text: "Marks.java", Style: PdfTextStyle.Title });
        Assert.Contains(paragraphs, said => said is { Text: "Syntax: 1 error stops it building", Style: PdfTextStyle.Body });
        Assert.Contains(paragraphs, said => said is { Text: "How it was checked: Building it with javac, then running it with java.", Style: PdfTextStyle.Body });
        Assert.Contains(paragraphs, said => said is { Text: "Found: 1 error, no warnings and no suggestions; 1 way to do less work" });
        Assert.Contains(paragraphs, said => said is { Text: "• A note about the run." });
        Assert.Contains(paragraphs, said => said is { Text: "Problems (1)", Style: PdfTextStyle.Heading });
        Assert.Contains(paragraphs, said => said is { Text: "1. ';' expected", Style: PdfTextStyle.Subheading });
        Assert.Contains(paragraphs, said => said is { Text: "Corrected code, from your file", Style: PdfTextStyle.Label });
        Assert.Contains(paragraphs, said => said is { Text: "int total = 0;", Style: PdfTextStyle.Code });
        Assert.Contains(paragraphs, said => said is { Text: "Efficiency (1)", Style: PdfTextStyle.Heading });
        Assert.Contains(paragraphs, said => said is { Text: "Total: 12", Style: PdfTextStyle.Code });
        Assert.EndsWith(ReportPage.PdfLeavesOut, paragraphs[^1].Text, StringComparison.Ordinal);

        Assert.DoesNotContain(paragraphs, said => said.Text.StartsWith("Health:", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePdfIsAFileAReaderOpens()
    {
        var pdf = Page([Found("';' expected")]).ToPdf();

        Assert.Equal("%PDF-1.4", System.Text.Encoding.ASCII.GetString(pdf, 0, 8));
        Assert.Equal("Marks.java - Axiom report.pdf", Page([]).SuggestedPdfFileName);
    }

    [Fact]
    public void TheJsonSaysWhatWasFoundAndWhere()
    {
        using var report = JsonDocument.Parse(Page([Found("';' expected"), Found("Unused variable", Severity.Warning)], health: "70 out of 100").ToJson());
        var root = report.RootElement;

        Assert.Equal("Marks.java", root.GetProperty("program").GetString());
        Assert.Equal("Java", root.GetProperty("language").GetString());
        Assert.Equal(new DateTimeOffset(2026, 10, 3, 14, 5, 0, TimeSpan.Zero), root.GetProperty("checkedAt").GetDateTimeOffset());
        Assert.Equal("70 out of 100", root.GetProperty("health").GetString());
        Assert.Equal(1, root.GetProperty("found").GetProperty("errors").GetInt32());
        Assert.Equal(1, root.GetProperty("found").GetProperty("warnings").GetInt32());
        Assert.Equal(0, root.GetProperty("found").GetProperty("efficiency").GetInt32());

        var first = root.GetProperty("findings")[0];
        Assert.Equal("';' expected", first.GetProperty("title").GetString());
        Assert.Equal("Error", first.GetProperty("severity").GetString());
        Assert.Equal(@"C:\coursework\Marks.java", first.GetProperty("file").GetString());
        Assert.Equal(7, first.GetProperty("line").GetInt32());
        Assert.Equal("int total = 0;", first.GetProperty("correctedExample").GetString());
        Assert.Equal("Nothing runs.", first.GetProperty("whyItMatters").GetString());
        Assert.False(first.TryGetProperty("sinceLastCheck", out _));
        Assert.Equal("Marks.java - Axiom report.json", Page([]).SuggestedJsonFileName);
    }

    [Fact]
    public void TheJsonLeavesOutWhatWasNotFound()
    {
        using var report = JsonDocument.Parse(Page([]).ToJson());

        Assert.False(report.RootElement.TryGetProperty("health", out _));
        Assert.False(report.RootElement.TryGetProperty("sinceLastCheck", out _));
        Assert.Equal(0, report.RootElement.GetProperty("findings").GetArrayLength());
    }
}
