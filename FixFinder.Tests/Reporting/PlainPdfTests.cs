using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// The PDF Axiom writes itself: a file any reader can open - every object where its table says, every drawing as long as it
/// says - its text escaped and in the fonts' own encoding, wrapped inside the page, and carried on to as many pages as it needs.
/// </summary>
public class PlainPdfTests
{
    /// <summary>The file read byte for byte as characters, as a PDF's structure is ASCII and its text one byte a character.</summary>
    private static string BytesOf(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    [Fact]
    public void EveryObjectStartsWhereTheTableSays()
    {
        var file = BytesOf(PlainPdf.Of("Marks.java",
        [
            new("Marks.java", PdfTextStyle.Title),
            new("Summary", PdfTextStyle.Heading),
            new("int total = 0;", PdfTextStyle.Code),
        ]));

        Assert.StartsWith("%PDF-1.4\n", file, StringComparison.Ordinal);
        Assert.EndsWith("%%EOF\n", file, StringComparison.Ordinal);

        var tableStart = int.Parse(file[(file.LastIndexOf("startxref\n", StringComparison.Ordinal) + "startxref\n".Length)..].Split('\n')[0]);
        var tableLines = file[tableStart..].Split('\n');
        Assert.Equal("xref", tableLines[0]);

        var objects = int.Parse(tableLines[1].Split(' ')[1]);
        Assert.Equal("0000000000 65535 f ", tableLines[2]);
        for (var number = 1; number < objects; number++)
        {
            var entry = tableLines[2 + number];
            Assert.Equal(19, entry.Length);
            Assert.StartsWith($"{number} 0 obj\n", file[int.Parse(entry[..10])..], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryDrawingIsAsLongAsItSays()
    {
        var file = BytesOf(PlainPdf.Of("Marks.java", [new("Café – naïve…", PdfTextStyle.Body), new("x = 1", PdfTextStyle.Code)]));

        var drawings = Regex.Matches(file, @"/Length (\d+) >>\nstream\n");
        Assert.NotEmpty(drawings);
        foreach (Match drawing in drawings)
        {
            var end = drawing.Index + drawing.Length + int.Parse(drawing.Groups[1].Value);
            Assert.StartsWith("\nendstream", file[end..], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AFullPageCarriesOnToTheNextAndEveryPageIsNumbered()
    {
        var paragraphs = Enumerable.Range(1, 150).Select(number => new PdfParagraph($"Paragraph {number}.", PdfTextStyle.Body)).ToList();

        var file = BytesOf(PlainPdf.Of("Long", paragraphs));

        var pages = int.Parse(Regex.Match(file, @"/Count (\d+)").Groups[1].Value);
        Assert.True(pages > 1, $"{pages} page");
        Assert.Equal(pages, Regex.Matches(file, @"/Type /Page /Parent").Count);
        for (var page = 1; page <= pages; page++) Assert.Contains($"(Page {page} of {pages}) Tj", file, StringComparison.Ordinal);
        Assert.Contains("(Paragraph 1.) Tj", file, StringComparison.Ordinal);
        Assert.Contains("(Paragraph 150.) Tj", file, StringComparison.Ordinal);
    }

    [Fact]
    public void BracketsAndBackslashesAreEscaped()
    {
        var file = BytesOf(PlainPdf.Of("Escapes", [new(@"print(f(x)) \ done", PdfTextStyle.Code)]));

        Assert.Contains(@"(print\(f\(x\)\) \\ done) Tj", file, StringComparison.Ordinal);
    }

    [Fact]
    public void TextIsWrittenInTheFontsOwnEncoding()
    {
        Assert.Equal(0x85, PlainPdf.WinAnsi('…'));
        Assert.Equal(0x97, PlainPdf.WinAnsi('—'));
        Assert.Equal(0x96, PlainPdf.WinAnsi('–'));
        Assert.Equal(0x92, PlainPdf.WinAnsi('\u2019'));
        Assert.Equal(0xE9, PlainPdf.WinAnsi('é'));
        Assert.Equal((byte)'A', PlainPdf.WinAnsi('A'));
        Assert.Equal((byte)'?', PlainPdf.WinAnsi('中'));

        Assert.Equal("a -> b <= c", PlainPdf.Normalised("a → b ≤ c", PdfTextStyle.Body));
        Assert.Equal("use total here", PlainPdf.Normalised("use `total` here", PdfTextStyle.Body));
        Assert.Equal("use `total` here", PlainPdf.Normalised("use `total` here", PdfTextStyle.Code));
        Assert.Equal("an odd ` one", PlainPdf.Normalised("an odd ` one", PdfTextStyle.Body));
        Assert.Equal("a    b", PlainPdf.Normalised("a\tb", PdfTextStyle.Code));
    }

    [Fact]
    public void NoLineIsSetWiderThanThePageAndNoWordIsLost()
    {
        var words = string.Join(" ", Enumerable.Range(1, 120).Select(number => number % 7 == 0 ? "Wide-words-WWWW" : $"word{number}"));
        var lines = PlainPdf.LinesOf(new PdfParagraph(words, PdfTextStyle.Body));

        Assert.True(lines.Count > 1);
        Assert.All(lines, line => Assert.True(PlainPdf.WidthOf(line, PdfTextStyle.Body) <= PlainPdf.TextWidth, line));
        Assert.Equal(words, string.Join(" ", lines));

        var indented = PlainPdf.LinesOf(new PdfParagraph(words, PdfTextStyle.Body, Indent: 2));
        Assert.All(indented, line => Assert.True(PlainPdf.WidthOf(line, PdfTextStyle.Body) <= PlainPdf.TextWidth - 2 * PlainPdf.IndentStep, line));
    }

    [Fact]
    public void AWordWiderThanTheLineIsCutAndCodeIsCarriedOn()
    {
        var path = string.Concat(Enumerable.Repeat("C:/coursework/", 30));
        var pathLines = PlainPdf.LinesOf(new PdfParagraph(path, PdfTextStyle.Body));
        Assert.True(pathLines.Count > 1);
        Assert.All(pathLines, line => Assert.True(PlainPdf.WidthOf(line, PdfTextStyle.Body) <= PlainPdf.TextWidth, line));
        Assert.Equal(path, string.Concat(pathLines));

        var code = new string('x', 250);
        var codeLines = PlainPdf.LinesOf(new PdfParagraph(code, PdfTextStyle.Code));
        Assert.True(codeLines.Count > 1);
        Assert.All(codeLines, line => Assert.True(PlainPdf.WidthOf(line, PdfTextStyle.Code) <= PlainPdf.TextWidth, line));
        Assert.Equal(code, string.Concat(codeLines));
    }

    [Fact]
    public void TheTitleIsKeptInFull()
    {
        var file = BytesOf(PlainPdf.Of("Notenübersicht – Marks", [new("x", PdfTextStyle.Body)]));

        var expected = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes("Notenübersicht – Marks"));
        Assert.Contains($"/Title <FEFF{expected}>", file, StringComparison.Ordinal);
    }
}
