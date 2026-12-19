using System.Globalization;
using System.Text;

namespace FixFinder.Core.Reporting;

/// <summary>How a paragraph of a plain PDF is set: its font and size, and the room left above it.</summary>
public enum PdfTextStyle
{
    /// <summary>The document's title: 18-point Helvetica Bold.</summary>
    Title,

    /// <summary>A section's heading: 13-point Helvetica Bold.</summary>
    Heading,

    /// <summary>A part of a section: 10.5-point Helvetica Bold.</summary>
    Subheading,

    /// <summary>The name of a part of a section, over its text: 9-point Helvetica Bold.</summary>
    Label,

    /// <summary>Running text: 10-point Helvetica.</summary>
    Body,

    /// <summary>A line of code or of output: 8.5-point Courier, cut at the margin and carried on to the next line, never at a space.</summary>
    Code,

    /// <summary>A note beside the text: 8.5-point Helvetica, in grey.</summary>
    Note,
}

/// <summary>A paragraph of a plain PDF: its text, how it is set, and how many steps it is indented.</summary>
public sealed record PdfParagraph(string Text, PdfTextStyle Style, int Indent = 0);

/// <summary>
/// A PDF of text alone, written without any library: A4 pages, set in the three fonts every PDF reader has built in -
/// Helvetica, Helvetica Bold and Courier - so no font is embedded; each paragraph wrapped at its spaces by the fonts' own
/// widths, a new page begun whenever one is full, and each page's number at its foot.
/// </summary>
/// <remarks>
/// The built-in fonts have the Windows Latin characters only. A few others are written as their usual stand-ins - an arrow
/// as -&gt;, ≤ as &lt;= - and any other is written as a question mark, so a report in another script is better saved as a
/// web page.
/// </remarks>
public static class PlainPdf
{
    /// <summary>An A4 page's width, in points.</summary>
    public const double PageWidth = 595.28;

    /// <summary>An A4 page's height, in points.</summary>
    public const double PageHeight = 841.89;

    /// <summary>The margin on every side of the text: two centimetres.</summary>
    public const double Margin = 56.69;

    /// <summary>How far one step of indent moves a paragraph in, in points.</summary>
    public const double IndentStep = 14;

    /// <summary>Where the page number's line sits, above the foot of the page.</summary>
    private const double FooterBaseline = 30;

    /// <summary>The width the text is set in.</summary>
    public const double TextWidth = PageWidth - 2 * Margin;

    /// <summary>How each style is set: which of the three fonts, its size, the height of each of its lines, and the room above it.</summary>
    private sealed record Setting(string Font, double Size, double Leading, double RoomAbove, bool Grey);

    private const string Helvetica = "F1";
    private const string HelveticaBold = "F2";
    private const string Courier = "F3";

    private static Setting SettingOf(PdfTextStyle style) => style switch
    {
        PdfTextStyle.Title => new Setting(HelveticaBold, 18, 22, 0, false),
        PdfTextStyle.Heading => new Setting(HelveticaBold, 13, 17, 14, false),
        PdfTextStyle.Subheading => new Setting(HelveticaBold, 10.5, 14, 10, false),
        PdfTextStyle.Label => new Setting(HelveticaBold, 9, 12, 6, false),
        PdfTextStyle.Code => new Setting(Courier, 8.5, 10.5, 1, false),
        PdfTextStyle.Note => new Setting(Helvetica, 8.5, 11, 2, true),
        _ => new Setting(Helvetica, 10, 13.5, 4, false),
    };

    /// <summary>Writes the paragraphs as a PDF, titled <paramref name="title"/> in the reader's own title bar.</summary>
    public static byte[] Of(string title, IReadOnlyList<PdfParagraph> paragraphs)
    {
        var pages = SetOnPages(paragraphs);
        return Written(title, pages);
    }

    /// <summary>
    /// Each page's drawing - its text, line by line, from the top - with the page's number at its foot once the number of
    /// pages is known.
    /// </summary>
    private static List<MemoryStream> SetOnPages(IReadOnlyList<PdfParagraph> paragraphs)
    {
        var pages = new List<MemoryStream>();
        MemoryStream? page = null;
        var top = PageHeight - Margin;
        var lineTop = top;

        foreach (var paragraph in paragraphs)
        {
            var setting = SettingOf(paragraph.Style);
            var lines = LinesOf(paragraph);

            // A heading is never left alone at the foot of a page: it moves to the next one with the line under it.
            var keptTogether = paragraph.Style is PdfTextStyle.Heading or PdfTextStyle.Subheading or PdfTextStyle.Label ? setting.Leading + 14 : setting.Leading;
            if (page is not null && lineTop != top) lineTop -= setting.RoomAbove;

            for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                var needed = lineIndex == 0 ? keptTogether : setting.Leading;
                if (page is null || lineTop - needed < Margin)
                {
                    page = new MemoryStream();
                    pages.Add(page);
                    lineTop = top;
                }

                lineTop -= setting.Leading;
                DrawLine(page, lines[lineIndex], setting, Margin + paragraph.Indent * IndentStep, lineTop + (setting.Leading - setting.Size) / 2);
            }
        }

        if (pages.Count == 0) pages.Add(new MemoryStream());

        for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
            DrawLine(pages[pageIndex], $"Page {pageIndex + 1} of {pages.Count}", SettingOf(PdfTextStyle.Note), Margin, FooterBaseline);

        return pages;
    }

    /// <summary>Draws one line of text with its left end at (<paramref name="left"/>, <paramref name="baseline"/>).</summary>
    private static void DrawLine(MemoryStream page, string line, Setting setting, double left, double baseline)
    {
        if (line.Length == 0) return;

        Ascii(page, setting.Grey ? "0.4 g\n" : "0 g\n");
        Ascii(page, $"BT /{setting.Font} {Number(setting.Size)} Tf {Number(left)} {Number(baseline)} Td (");
        foreach (var character in line)
        {
            var code = WinAnsi(character);
            if (code is (byte)'(' or (byte)')' or (byte)'\\') page.WriteByte((byte)'\\');
            page.WriteByte(code);
        }
        Ascii(page, ") Tj ET\n");
    }

    /// <summary>The lines a paragraph is set in: as wide as the page's text, less its indent.</summary>
    internal static IReadOnlyList<string> LinesOf(PdfParagraph paragraph) =>
        Wrapped(Normalised(paragraph.Text, paragraph.Style), SettingOf(paragraph.Style), TextWidth - paragraph.Indent * IndentStep);

    /// <summary>How wide a line is set in a style, in points.</summary>
    internal static double WidthOf(string line, PdfTextStyle style) => WidthOf(line, SettingOf(style));

    /// <summary>
    /// The paragraph's lines, each no wider than <paramref name="width"/>: running text broken at its spaces - a word wider
    /// than the line cut where it must be - and code cut at the margin, as code has no spaces to be broken at safely.
    /// </summary>
    private static List<string> Wrapped(string text, Setting setting, double width)
    {
        var lines = new List<string>();
        foreach (var givenLine in text.Split('\n'))
        {
            if (setting.Font == Courier)
            {
                var perLine = Math.Max(1, (int)(width / (600 * setting.Size / 1000)));
                if (givenLine.Length == 0) lines.Add("");
                for (var start = 0; start < givenLine.Length; start += perLine)
                    lines.Add(givenLine.Substring(start, Math.Min(perLine, givenLine.Length - start)));
                continue;
            }

            var current = new StringBuilder();
            foreach (var word in givenLine.Split(' '))
            {
                var withWord = current.Length == 0 ? word : $"{current} {word}";
                if (WidthOf(withWord, setting) <= width)
                {
                    current.Clear().Append(withWord);
                    continue;
                }

                if (current.Length > 0) lines.Add(current.ToString());
                current.Clear();

                // A word wider than the whole line - a long path or address - is cut where it reaches the margin.
                var rest = word;
                while (WidthOf(rest, setting) > width)
                {
                    var fits = 1;
                    while (fits < rest.Length && WidthOf(rest[..(fits + 1)], setting) <= width) fits++;
                    lines.Add(rest[..fits]);
                    rest = rest[fits..];
                }
                current.Append(rest);
            }

            lines.Add(current.ToString());
        }

        return lines;
    }

    /// <summary>How wide a line is set in a style, in points, by the font's own character widths.</summary>
    private static double WidthOf(string line, Setting setting)
    {
        double thousandths = 0;
        foreach (var character in line) thousandths += CharacterWidth(WinAnsi(character), setting.Font);
        return thousandths * setting.Size / 1000;
    }

    /// <summary>
    /// A character's width in thousandths of the font's size, from Adobe's metrics for Helvetica and Helvetica Bold; Courier's
    /// are all 600. A character beyond ASCII that is not listed is taken as wide as a capital W would nearly be, so a line is
    /// never set wider than the page.
    /// </summary>
    private static int CharacterWidth(byte code, string font)
    {
        if (font == Courier) return 600;

        if (code is >= 32 and <= 126)
            return font == HelveticaBold ? HelveticaBoldWidths[code - 32] : HelveticaWidths[code - 32];

        return code switch
        {
            0x85 or 0x89 or 0x8C or 0x97 or 0x99 or 0xC6 => 1000,
            0x9C => 944,
            0xE6 => 889,
            0xD7 => 584,
            0x96 => 556,
            0x95 => 350,
            0xA0 or 0xB7 => 278,
            _ => 722,
        };
    }

    /// <summary>Helvetica's widths for space to tilde, in thousandths of its size.</summary>
    private static readonly int[] HelveticaWidths =
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
    ];

    /// <summary>Helvetica Bold's widths for space to tilde, in thousandths of its size.</summary>
    private static readonly int[] HelveticaBoldWidths =
    [
        278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 333, 333, 584, 584, 584, 611,
        975, 722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 333, 278, 333, 584, 556,
        333, 556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611,
        611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500, 389, 280, 389, 584,
    ];

    /// <summary>
    /// The text as the built-in fonts can set it: line ends made one kind, tabs made spaces, the arrows and comparisons the
    /// fonts lack written as their usual stand-ins - and, outside code, the backticks the findings mark code with taken out
    /// where they pair up, as the web page shows what is between them as code rather than showing them.
    /// </summary>
    internal static string Normalised(string text, PdfTextStyle style)
    {
        var written = new StringBuilder(text.Replace("\r\n", "\n").Replace('\r', '\n'))
            .Replace("\t", "    ")
            .Replace("→", "->").Replace("←", "<-").Replace("⇒", "=>")
            .Replace("≤", "<=").Replace("≥", ">=").Replace("≠", "!=")
            .Replace("✓", "").Replace("✗", "x")
            .ToString();

        if (style == PdfTextStyle.Code) return written;

        var parts = written.Split('`');
        return parts.Length % 2 == 1 ? string.Concat(parts) : written;
    }

    /// <summary>
    /// The character's code in the Windows Latin encoding the built-in fonts are set in: ASCII and the Latin-1 letters as
    /// themselves, the curly quotes, dashes and the rest of Windows' own at its codes, and anything else a question mark.
    /// </summary>
    internal static byte WinAnsi(char character) => character switch
    {
        >= ' ' and <= '~' => (byte)character,
        >= ' ' and <= 'ÿ' => (byte)character,
        '€' => 0x80,
        '‚' => 0x82,
        'ƒ' => 0x83,
        '„' => 0x84,
        '…' => 0x85,
        '†' => 0x86,
        '‡' => 0x87,
        'ˆ' => 0x88,
        '‰' => 0x89,
        'Š' => 0x8A,
        '‹' => 0x8B,
        'Œ' => 0x8C,
        'Ž' => 0x8E,
        '‘' => 0x91,
        '’' => 0x92,
        '“' => 0x93,
        '”' => 0x94,
        '•' => 0x95,
        '–' => 0x96,
        '—' => 0x97,
        '˜' => 0x98,
        '™' => 0x99,
        'š' => 0x9A,
        '›' => 0x9B,
        'œ' => 0x9C,
        'ž' => 0x9E,
        'Ÿ' => 0x9F,
        _ => (byte)'?',
    };

    /// <summary>
    /// The PDF file: its catalogue, its pages and their drawings, the three fonts, the title, and the table saying where
    /// each of them starts - which is how a reader finds them.
    /// </summary>
    private static byte[] Written(string title, List<MemoryStream> pages)
    {
        const int CatalogueNumber = 1, PagesNumber = 2, HelveticaNumber = 3, HelveticaBoldNumber = 4, CourierNumber = 5, InfoNumber = 6;
        const int FirstPageNumber = 7;

        using var file = new MemoryStream();
        var startOf = new SortedDictionary<int, long>();

        void StartObject(int number)
        {
            startOf[number] = file.Position;
            Ascii(file, $"{number} 0 obj\n");
        }

        // The second line's four bytes above 127 tell any program that moves the file that it is not plain text.
        Ascii(file, "%PDF-1.4\n%");
        file.Write([0xE2, 0xE3, 0xCF, 0xD3]);
        Ascii(file, "\n");

        StartObject(CatalogueNumber);
        Ascii(file, $"<< /Type /Catalog /Pages {PagesNumber} 0 R >>\nendobj\n");

        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(pageIndex => $"{FirstPageNumber + 2 * pageIndex} 0 R"));
        StartObject(PagesNumber);
        Ascii(file, $"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\nendobj\n");

        foreach (var (number, name) in new[] { (HelveticaNumber, "Helvetica"), (HelveticaBoldNumber, "Helvetica-Bold"), (CourierNumber, "Courier") })
        {
            StartObject(number);
            Ascii(file, $"<< /Type /Font /Subtype /Type1 /BaseFont /{name} /Encoding /WinAnsiEncoding >>\nendobj\n");
        }

        StartObject(InfoNumber);
        Ascii(file, $"<< /Title {Utf16(title)} /Producer {Utf16("Axiom")} >>\nendobj\n");

        for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            var pageNumber = FirstPageNumber + 2 * pageIndex;
            var drawing = pages[pageIndex].ToArray();

            StartObject(pageNumber);
            Ascii(file, $"<< /Type /Page /Parent {PagesNumber} 0 R /MediaBox [0 0 {Number(PageWidth)} {Number(PageHeight)}] " +
                        $"/Resources << /Font << /{Helvetica} {HelveticaNumber} 0 R /{HelveticaBold} {HelveticaBoldNumber} 0 R /{Courier} {CourierNumber} 0 R >> >> " +
                        $"/Contents {pageNumber + 1} 0 R >>\nendobj\n");

            StartObject(pageNumber + 1);
            Ascii(file, $"<< /Length {drawing.Length} >>\nstream\n");
            file.Write(drawing);
            Ascii(file, "\nendstream\nendobj\n");
        }

        // Each entry of the table is exactly twenty bytes, as the format asks: ten digits of where, five of generation, a flag.
        var tableStart = file.Position;
        var objects = startOf.Count + 1;
        Ascii(file, $"xref\n0 {objects}\n0000000000 65535 f \n");
        foreach (var start in startOf.Values) Ascii(file, $"{start:D10} 00000 n \n");
        Ascii(file, $"trailer\n<< /Size {objects} /Root {CatalogueNumber} 0 R /Info {InfoNumber} 0 R >>\nstartxref\n{tableStart}\n%%EOF\n");

        return file.ToArray();
    }

    /// <summary>A string for the file's own fields - its title - in UTF-16 with its byte-order mark, which any reader shows in full.</summary>
    private static string Utf16(string text) => $"<FEFF{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))}>";

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static void Ascii(Stream stream, string text) => stream.Write(Encoding.ASCII.GetBytes(text));
}
