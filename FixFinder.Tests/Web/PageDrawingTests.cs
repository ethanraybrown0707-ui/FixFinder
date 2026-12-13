using System.Buffers.Binary;
using System.IO.Compression;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Sources;
using FixFinder.Core.Web;
using FixFinder.Core.Web.Rendering;

namespace FixFinder.Tests.Web;

/// <summary>
/// Drawing a page: reading the browser's pictures, comparing two, the findings and notes made from what was measured, and -
/// when a Chromium browser is installed - drawing real pages at the four sizes. The tests that need a browser pass over when
/// there is none, as Axiom downloads none.
/// </summary>
public sealed class PageDrawingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-drawing-tests-" + Guid.NewGuid().ToString("N"));

    public PageDrawingTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A browser's helper can hold a file a moment longer; the temporary folder is cleared in time.
        }
    }

    private string Save(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static readonly ScreenSize Desktop = ScreenSize.FourSizes[0], Laptop = ScreenSize.FourSizes[1], Tablet = ScreenSize.FourSizes[2], Phone = ScreenSize.FourSizes[3];

    // ----- Reading and comparing pictures -----

    /// <summary>A PNG of the pixels given, each row written with the filter its number gives - none, sub, up, average, Paeth in turn - as PNG's own rules make them.</summary>
    private static byte[] Png(int width, int height, byte[] rgb)
    {
        static int Paeth(int left, int above, int aboveLeft)
        {
            var estimate = left + above - aboveLeft;
            var (toLeft, toAbove, toAboveLeft) = (Math.Abs(estimate - left), Math.Abs(estimate - above), Math.Abs(estimate - aboveLeft));
            return toLeft <= toAbove && toLeft <= toAboveLeft ? left : toAbove <= toAboveLeft ? above : aboveLeft;
        }

        var rowLength = width * 3;
        var filtered = new List<byte>();
        for (var row = 0; row < height; row++)
        {
            var filter = row % 5;
            filtered.Add((byte)filter);
            for (var column = 0; column < rowLength; column++)
            {
                int raw = rgb[row * rowLength + column];
                int left = column >= 3 ? rgb[row * rowLength + column - 3] : 0;
                int above = row > 0 ? rgb[(row - 1) * rowLength + column] : 0;
                int aboveLeft = row > 0 && column >= 3 ? rgb[(row - 1) * rowLength + column - 3] : 0;
                var predicted = filter switch { 0 => 0, 1 => left, 2 => above, 3 => (left + above) / 2, _ => Paeth(left, above, aboveLeft) };
                filtered.Add((byte)(raw - predicted));
            }
        }

        using var compressed = new MemoryStream();
        using (var deflating = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) deflating.Write(filtered.ToArray());

        using var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Chunk(string kind, byte[] data)
        {
            var length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            png.Write(length);
            png.Write(System.Text.Encoding.ASCII.GetBytes(kind));
            png.Write(data);
            png.Write(new byte[4]); // The check sum, which the reader does not need.
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 2);
        Chunk("IHDR", header);
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();
    }

    [Fact]
    public void APictureWrittenWithEachOfPngsFiltersIsReadBackPixelForPixel()
    {
        var (width, height) = (7, 10);
        var rgb = Enumerable.Range(0, width * height * 3).Select(at => (byte)(at * 37 % 251)).ToArray();

        var pixels = PngPixels.Read(Png(width, height, rgb));

        Assert.NotNull(pixels);
        Assert.Equal((width, height), (pixels.Width, pixels.Height));
        for (var pixel = 0; pixel < width * height; pixel++)
            Assert.Equal([rgb[pixel * 3], rgb[pixel * 3 + 1], rgb[pixel * 3 + 2], 255], pixels.Rgba.AsSpan(pixel * 4, 4).ToArray());
    }

    [Fact]
    public void WhatIsNotAPngOfTheKindReadIsNotRead()
    {
        Assert.Null(PngPixels.Read("not a picture"u8.ToArray()));
        var sixteenBits = Png(2, 2, new byte[12]);
        sixteenBits[8 + 8 + 8] = 16; // The bit depth in IHDR.
        Assert.Null(PngPixels.Read(sixteenBits));
    }

    [Fact]
    public void TwoPicturesAreComparedPixelByPixel()
    {
        var before = new Pixels(4, 3, new byte[4 * 3 * 4]);
        var now = new Pixels(4, 3, (byte[])before.Rgba.Clone());
        Assert.Null(PngPixels.Compare(before, now));

        now.Rgba[(1 * 4 + 1) * 4] = 9;      // (1, 1)
        now.Rgba[(2 * 4 + 3) * 4 + 2] = 9;  // (3, 2)
        Assert.Equal(new PixelsChanged(2, 1, 1, 3, 2), PngPixels.Compare(before, now));
        Assert.Null(PngPixels.Compare(before, new Pixels(3, 3, new byte[3 * 3 * 4])));
    }

    // ----- Findings and notes from what was measured -----

    private const string PageWritten = """
        <!doctype html>
        <html lang="en">
        <head><title>Shop</title></head>
        <body>
        <div class="banner">Sale</div>
        <button id="buy">Buy</button>
        <p class="note">One</p>
        <p class="note">Two</p>
        </body>
        </html>
        """;

    private static DrawnAtSize At(ScreenSize size, IReadOnlyList<StickingOut>? stickingOut = null, IReadOnlyList<OutOfReach>? outOfReach = null,
        IReadOnlyList<CutOff>? cutOff = null, IReadOnlyList<Covered>? covered = null, ScreenChange? change = null) =>
        new(size, size.Width, size.Width, stickingOut ?? [], outOfReach ?? [], cutOff ?? [], covered ?? [], [1], change, null);

    private static DrawnElement Element(string tag, string? id = null, string[]? classes = null, string text = "", int alike = 1) =>
        new(tag, id, classes ?? [], text, alike);

    private SourceFile Written() => SourceFile.Read(Save("index.html", PageWritten))!;

    [Fact]
    public void AnElementIsGivenItsLineWhenItIsTheOnlyOneWrittenAndDrawnLikeIt()
    {
        var source = Written();
        var banner = Element("div", classes: ["banner"], text: "Sale");
        var buy = Element("button", id: "buy", text: "Buy");
        var drawn = new DrawnPage(source.Path, "Edge", [
            At(Desktop, outOfReach: [new OutOfReach(buy, -200, 10, 50, 20)]),
            At(Laptop, outOfReach: [new OutOfReach(buy, -200, 10, 50, 20)]),
            At(Tablet, stickingOut: [new StickingOut(banner, 908)], outOfReach: [new OutOfReach(buy, -200, 10, 50, 20)]),
            At(Phone, stickingOut: [new StickingOut(banner with { Classes = ["banner"] }, 908)], outOfReach: [new OutOfReach(buy, -200, 10, 50, 20)]),
        ], 0, []);

        var findings = DrawnPageChecks.Check(drawn, source);

        Assert.Equal([
            $"{DrawnPageChecks.WiderThanScreen}:5 Certain `div.banner` \"Sale\" reaches past the right of the screen, so the page scrolls sideways: at " +
            "tablet (768×1024) to 908 px of 768, at phone (390×844) to 908 px of 390 - it is where the page starts being too wide, as the element it is in fits",
            $"{DrawnPageChecks.ControlOutOfReach}:6 Certain `button#buy` \"Buy\" is drawn where no one can scroll to it: at all four sizes 200 px left of " +
            "the page - none of it can be seen or clicked, and focusing it does not bring it back",
        ], findings.Select(finding => $"{finding.CheckId}:{finding.Span.Line} {finding.Confidence} {finding.Message}"));
    }

    [Theory]
    [InlineData("p", "note", 1, " (the file has 2 elements written like it, so no line is given)")]
    [InlineData("div", "banner", 3, " (the drawn page has 3 elements like it, so which is meant is not known, and no line is given)")]
    [InlineData("section", "made", 1, " (not written in the file as it is drawn - a script made or changed it - so no line is given)")]
    public void AnElementNotKnownForOneOfTheFileIsSaidAtTheBodyWithWhy(string tag, string className, int alike, string why)
    {
        var source = Written();
        var element = Element(tag, classes: [className], alike: alike);
        var drawn = new DrawnPage(source.Path, "Edge", [At(Phone, cutOff: [new CutOff(element, 0, 2)])], 0, ["https://example.com/a.css"]);

        var finding = Assert.Single(DrawnPageChecks.Check(drawn, source));

        Assert.Equal((4, Confidence.Likely), (finding.Span.Line, finding.Confidence));
        Assert.Equal($"`{tag}.{className}`{why} cuts off its own text: at phone (390×844) 2 lines below its bottom - its overflow is hidden, so that text " +
                     "is not drawn, and no ellipsis (…) shows that it is cut", finding.Message);
    }

    [Fact]
    public void ControlsDrawnOverEachOtherAreSaidAtTheOneCovered()
    {
        var source = Written();
        var (under, over) = (Element("button", id: "buy", text: "Buy"), Element("div", classes: ["banner"], text: "Sale"));
        var drawn = new DrawnPage(source.Path, "Edge", [At(Tablet, covered: [new Covered(under, over, 80, 40)]), At(Phone, covered: [new Covered(under, over, 80, 40)])], 0, []);

        var finding = Assert.Single(DrawnPageChecks.Check(drawn, source));

        Assert.Equal(6, finding.Span.Line);
        Assert.Equal("`div.banner` \"Sale\" is drawn over `button#buy` \"Buy\", covering at tablet (768×1024) and phone (390×844) 80×40 px of it - a click " +
                     "there reaches `div.banner` \"Sale\", not the one under it", finding.Message);
    }

    [Fact]
    public void ElementsWrittenAlikeMeasuredTheSameAtOneSizeSayThatSizeOnce()
    {
        var source = Written();
        var faint = Element("b", text: "Contents", alike: 3);
        var measured = new LowContrast(faint, 4.26, 4.5, "#527bbd", "#ffffff");
        var drawn = new DrawnPage(source.Path, "Edge", [
            At(Desktop) with { LowContrast = [measured, measured, measured] },
            At(Phone) with { LowContrast = [measured, measured] },
        ], 0, []);

        var finding = Assert.Single(DrawnPageChecks.Check(drawn, source));

        Assert.Contains("at desktop (1920×1080) and phone (390×844) #527bbd on #ffffff, 4.26 to 1 - WCAG 2.2", finding.Message);
    }

    [Fact]
    public async Task AtATabletsAndAPhonesSizeTheFadingScrollbarIsNotInThePicture()
    {
        if (Browsers.Find() is not { } browser) return;
        var page = Save("index.html", """
            <!doctype html>
            <html lang="en">
            <head><meta name="viewport" content="width=device-width, initial-scale=1"><title>Long</title></head>
            <body style="margin: 0; background: #ffffff"><p style="max-width: 200px">Top</p><div style="height: 5000px"></div></body>
            </html>
            """);

        var drawn = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None);

        foreach (var size in drawn.Sizes.Where(size => size.Size.IsMobile))
        {
            var picture = PngPixels.Read(size.FirstScreen!)!;
            for (var row = 0; row < picture.Height; row++)
            {
                for (var column = picture.Width - 8; column < picture.Width; column++)
                {
                    var at = (row * picture.Width + column) * 4;
                    Assert.Equal([255, 255, 255], picture.Rgba.AsSpan(at, 3).ToArray());
                }
            }
        }
    }

    [Fact]
    public async Task LinksWrappedOntoTwoLinesAreNotSaidToBeDrawnOverEachOther()
    {
        if (Browsers.Find() is not { } browser) return;
        var links = string.Join(",\n", Enumerable.Range(1, 40).Select(number => $"<a href=\"page{number}.html\">git-command-number-{number}(1)</a>"));
        var page = Save("index.html", $"""
            <!doctype html>
            <html lang="en">
            <head><meta name="viewport" content="width=device-width, initial-scale=1"><title>Commands</title></head>
            <body><p style="max-width: 300px">See {links}.</p></body>
            </html>
            """);

        var drawn = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None);

        Assert.All(drawn.Sizes, size => Assert.Null(size.Problem));
        Assert.DoesNotContain(DrawnPageChecks.Check(drawn, SourceFile.Read(page)!), finding => finding.CheckId == DrawnPageChecks.ControlsOverlap);
    }

    [Fact]
    public void TheNotesSayHowItWasDrawnAndWhereThePicturesAreKept()
    {
        var source = Written();
        var buy = Element("button", id: "buy", text: "Buy");
        var drawn = new DrawnPage(source.Path, "Microsoft Edge 159", [
            At(Desktop), At(Laptop), At(Tablet),
            At(Phone, change: new ScreenChange(324, 329_160, 10, 40, 200, 80, buy)),
        ], 4, ["https://example.com/a.css", "https://example.com/b.js"]);
        var taken = new SnapshotTaken(source.Path, "Microsoft Edge 158", new DateTimeOffset(2026, 12, 11, 9, 5, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 11))));

        var notes = DrawnPageChecks.Notes(drawn, source, taken, @"C:\kept");

        Assert.Equal([
            "index.html was drawn in Microsoft Edge 159 with no window, at desktop (1920×1080), laptop (1366×768), tablet (768×1024) and phone (390×844) sizes, " +
            "with nothing fetched from the internet, and measured there. It asked for 2 addresses on the internet, which were blocked, so the page may look " +
            "different where they are used: https://example.com/a.css, https://example.com/b.js.",
            "The page opened 4 alert, confirm or prompt dialogs over its 4 loads - it is loaded afresh at each size - and each was closed with OK.",
            "Pressing Tab at desktop (1920×1080) reached no control - the page has none the keyboard reaches, and the browser's accessibility tree was read for elements with a role and no name.",
            @"The first screen at each size is kept in C:\kept, for the next check of the page to compare with.",
        ], notes);
    }

    [Fact]
    public void ThePicturesKeptAreTheOnesReadBackForThatPage()
    {
        var page = Save("index.html", PageWritten);
        var drawn = new DrawnPage(page, "Edge", ScreenSize.FourSizes.Select(size => At(size) with { FirstScreen = [(byte)size.Width, 1] }).ToList(), 0, []);
        var taken = DateTimeOffset.Now;

        var keptIn = Snapshots.Keep(drawn, taken, Path.Combine(_folder, "snapshots"));
        var (screens, about) = Snapshots.Last(page, Path.Combine(_folder, "snapshots"));

        Assert.Equal(Snapshots.FolderOf(page, Path.Combine(_folder, "snapshots")), keptIn);
        Assert.Equal(ScreenSize.FourSizes.Select(size => (byte)size.Width), ScreenSize.FourSizes.Select(size => screens[size][0]));
        Assert.Equal(("Edge", taken), (about!.Browser, about.Taken));
        Assert.Empty(Snapshots.Last(Save("other.html", PageWritten), Path.Combine(_folder, "snapshots")).Screens);
    }

    // ----- Drawing real pages, when a browser is installed -----

    private const string PageWithEachMistake = """
        <!doctype html>
        <html lang="en">
        <head>
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Shop</title>
        <link rel="stylesheet" href="https://example.com/theme.css">
        <style>
          .skip { position: absolute; left: -9999px; }
          .skip:focus { left: 8px; }
          .banner { width: 900px; height: 40px; }
          .gone { position: relative; left: -200px; }
          .name { width: 120px; white-space: nowrap; overflow: hidden; }
          .stack { position: relative; height: 60px; }
          .stack button { position: absolute; top: 0; width: 120px; height: 40px; }
          #second { left: 40px; }
        </style>
        </head>
        <body>
        <a class="skip" href="#main">Skip to content</a>
        <div class="banner">Sale</div>
        <button class="gone">Hidden button</button>
        <div class="name">A very long product name that does not fit</div>
        <div class="stack"><button id="first">First</button><button id="second">Second</button></div>
        <main id="main"><p>Hello</p></main>
        <script>alert('Welcome');</script>
        </body>
        </html>
        """;

    private const string PageWithNoMistake = """
        <!doctype html>
        <html lang="en">
        <head><meta name="viewport" content="width=device-width, initial-scale=1"><title>Shop</title></head>
        <body>
        <a class="skip" href="#main" style="position: absolute; left: -9999px;" onfocus="this.style.left = '8px'">Skip to content</a>
        <main id="main"><h1>Shop</h1><p>Everything fits.</p><button>Buy</button></main>
        </body>
        </html>
        """;

    [Fact]
    public async Task EachMistakeOnlyDrawingShowsIsFoundOnItsLine()
    {
        if (Browsers.Find() is not { } browser) return;
        var page = Save("index.html", PageWithEachMistake);

        var drawn = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None);
        var findings = DrawnPageChecks.Check(drawn, SourceFile.Read(page)!);

        Assert.All(drawn.Sizes, size => Assert.Null(size.Problem));
        Assert.Equal(4, drawn.DialogsClosed);
        Assert.Equal(["https://example.com/theme.css"], drawn.Blocked);
        Assert.Equal([
            $"{DrawnPageChecks.WiderThanScreen}:20", $"{DrawnPageChecks.ControlOutOfReach}:21", $"{DrawnPageChecks.TextCutOff}:22", $"{DrawnPageChecks.ControlsOverlap}:23",
        ], findings.Select(finding => $"{finding.CheckId}:{finding.Span.Line}"));
        Assert.Contains("at tablet (768×1024) to 908 px of 768, at phone (390×844) to 908 px of 390", findings[0].Message);
        Assert.Contains("at all four sizes 192 px left of the page - none of it can be seen or clicked", findings[1].Message);
        Assert.Contains("px of a line past its edge", findings[2].Message);
        Assert.StartsWith("`button#second` \"Second\" is drawn over `button#first` \"First\", covering at all four sizes 80×40 px of it", findings[3].Message);
    }

    [Fact]
    public async Task APageWithNoMistakeIsDrawnTheSameTwiceAndFindsNothing()
    {
        if (Browsers.Find() is not { } browser) return;
        var page = Save("index.html", PageWithNoMistake);

        var first = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None);
        var again = await PageDrawing.DrawAsync(browser, page, first.Sizes.ToDictionary(size => size.Size, size => size.FirstScreen!), CancellationToken.None);

        Assert.Empty(DrawnPageChecks.Check(first, SourceFile.Read(page)!));
        Assert.All(first.Sizes, size => Assert.Equal((size.Size.Width, size.Size.Height), (PngPixels.Read(size.FirstScreen!)!.Width, PngPixels.Read(size.FirstScreen!)!.Height)));
        Assert.All(again.Sizes, size => Assert.Null(size.Change));
    }

    [Fact]
    public async Task AChangeToThePageIsFoundInItsFirstScreenWithTheElementDrawnThere()
    {
        if (Browsers.Find() is not { } browser) return;
        var page = Save("index.html", PageWithNoMistake);
        var first = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None);

        File.WriteAllText(page, PageWithNoMistake.Replace("<button>Buy</button>", "<button style=\"color: red\">Buy</button>"));
        var again = await PageDrawing.DrawAsync(browser, page, first.Sizes.ToDictionary(size => size.Size, size => size.FirstScreen!), CancellationToken.None);

        Assert.All(again.Sizes, size =>
        {
            Assert.NotNull(size.Change);
            Assert.InRange(size.Change.PixelsChanged, 1, 2000);
            Assert.Equal("button", size.Change.DrawnThere?.Tag);
        });
    }

    [Fact]
    public async Task APageThatNeverFinishesLoadingIsGivenUpOnAndSaidSo()
    {
        if (Browsers.Find() is not { } browser) return;
        var page = Save("index.html", "<!doctype html><html><head><title>Loop</title></head><body><script>while (true) {}</script></body></html>");

        var drawn = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None, TimeSpan.FromSeconds(3));

        Assert.Equal("the page did not finish loading and drawing within 3 seconds", drawn.Sizes[0].Problem);
        Assert.All(drawn.Sizes.Skip(1), size => Assert.Equal("not drawn, as the page did not draw at desktop (1920×1080)", size.Problem));
    }

    [Fact]
    public async Task ACheckOfAPageDrawsItKeepsItsPicturesAndSaysSo()
    {
        if (Browsers.Find() is null) return;
        var page = Save("index.html", PageWithEachMistake);
        var snapshots = Path.Combine(_folder, "snapshots");
        using var http = new FixFinderHttpClient();

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Html, SnapshotFolder = snapshots }
            .CheckAsync(Core.Execution.TargetFactory.FromFile(page));

        Assert.Equal("Drawn in a browser at four sizes - nothing fetched from the internet", report.SyntaxSummary);
        Assert.Contains(report.Findings, finding => finding.RuleId == DrawnPageChecks.WiderThanScreen && finding.Line == 20);
        Assert.Contains(report.Notes, note => note.StartsWith("index.html was drawn in ", StringComparison.Ordinal));
        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith("Drawing it: drawn in ", StringComparison.Ordinal));
        Assert.Equal(4, Directory.GetFiles(Snapshots.FolderOf(page, snapshots), "*.png").Length);
    }

    private const string PageWithAccessibilityMistakes = """
        <!doctype html>
        <html lang="en">
        <head>
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Shop</title>
        <style>
          .faint { color: #aaaaaa; }
          #plain:focus { outline: none; }
          .icon { display: inline-block; width: 40px; height: 40px; }
        </style>
        </head>
        <body>
        <p class="faint">Hard to read</p>
        <button id="plain">Plain</button>
        <div class="icon" role="button" tabindex="0"></div>
        <img src="broken.png" alt="Broken" width="40" height="40">
        <p>Easy to read</p>
        </body>
        </html>
        """;

    [Fact]
    public async Task TextInTooLittleContrastAFocusNotShownAControlWithNoNameAndAnImageThatCannotDrawAreFound()
    {
        if (Browsers.Find() is not { } browser) return;
        var page = Save("index.html", PageWithAccessibilityMistakes);
        Save("broken.png", "this is not a picture");

        var drawn = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None);
        var findings = DrawnPageChecks.Check(drawn, SourceFile.Read(page)!);

        Assert.Null(drawn.AccessibilityNotLooked);
        Assert.Equal([
            $"{DrawnPageChecks.ContrastTooLow}:13", $"{DrawnPageChecks.ImageNotDrawn}:16", $"{DrawnPageChecks.FocusNotVisible}:14", $"{DrawnPageChecks.NoAccessibleName}:15",
        ], findings.Select(finding => $"{finding.CheckId}:{finding.Span.Line}"));
        Assert.Contains("#aaaaaa", findings[0].Message.Replace("rgb(170, 170, 170)", "#aaaaaa"));
        Assert.Contains("2.32 to 1", findings[0].Message);
        Assert.Equal(2, drawn.ControlsTabbed);
    }

    [Fact]
    public async Task AControlTheTabKeyCannotLeaveIsFound()
    {
        if (Browsers.Find() is not { } browser) return;
        var page = Save("index.html", """
            <!doctype html>
            <html lang="en">
            <head><meta name="viewport" content="width=device-width, initial-scale=1"><title>Form</title></head>
            <body>
            <button>First</button>
            <input id="trap" aria-label="Name">
            <button>Last</button>
            <script>
              document.getElementById('trap').addEventListener('keydown', pressed => { if (pressed.key === 'Tab') pressed.preventDefault(); });
            </script>
            </body>
            </html>
            """);

        var drawn = await PageDrawing.DrawAsync(browser, page, new Dictionary<ScreenSize, byte[]>(), CancellationToken.None);
        var trapped = Assert.Single(DrawnPageChecks.Check(drawn, SourceFile.Read(page)!), finding => finding.CheckId == DrawnPageChecks.KeyboardTrap);

        Assert.Equal(6, trapped.Span.Line);
        Assert.Equal(Severity.Error, trapped.Severity);
    }

    [Fact]
    public async Task AColourChangedInAStylesheetIsFollowedToTheDeclarationThatChangedIt()
    {
        if (Browsers.Find() is not { } browser) return;
        var snapshots = Path.Combine(_folder, "snapshots");
        var page = Save("index.html", """
            <!doctype html>
            <html lang="en">
            <head><meta name="viewport" content="width=device-width, initial-scale=1"><title>Shop</title><link rel="stylesheet" href="theme.css"></head>
            <body><button class="buy">Buy now</button></body>
            </html>
            """);
        var theme = Save("theme.css", ":root {\n  --brand: #0066ff;\n}\n.buy {\n  background-color: var(--brand);\n  color: #ffffff;\n  padding: 12px 24px;\n}\n");

        var first = await PageDrawing.DrawAsync(browser, page, Snapshots.LastDrawing(page, snapshots), CancellationToken.None);
        Snapshots.Keep(first, DateTimeOffset.Now, snapshots);
        File.WriteAllText(theme, File.ReadAllText(theme).Replace("#0066ff", "#0067ff"));
        var again = await PageDrawing.DrawAsync(browser, page, Snapshots.LastDrawing(page, snapshots), CancellationToken.None);

        var (kind, confidence, _) = VisualChanges.Judge(again);
        var said = VisualChanges.Said(again);
        Assert.Equal((DifferenceKind.Confirmed, DifferenceConfidence.VeryHigh), (kind, confidence));
        Assert.Contains(said, line => line.StartsWith("Colour: `button.buy` \"Buy now\" - `background-color` went from `rgb(0, 102, 255) (#0066ff)` to `rgb(0, 103, 255) (#0067ff)`", StringComparison.Ordinal)
                                      && line.Contains("`theme.css` line 5", StringComparison.Ordinal)
                                      && line.Contains("and `--brand` there was `#0066ff` at the last check: that is the change.", StringComparison.Ordinal));
        Assert.All(again.Sizes, size => Assert.True(size.Comparison is { Changed: true }));
    }

    [Fact]
    public async Task ACheckOfAPageDrawsThePagesItLinksToAndReadsHowTheSiteIsMovedThrough()
    {
        if (Browsers.Find() is null) return;
        var page = Save("index.html", PageWithNoMistake.Replace("<button>Buy</button>", "<a href=\"about.html\">About</a><button>Buy</button>"));
        Save("about.html", PageWithNoMistake.Replace("<h1>Shop</h1>", "<h1>About</h1>").Replace("<button>Buy</button>", "<p class=\"faint\" style=\"color: #bbbbbb\">Pale</p>"));
        using var http = new FixFinderHttpClient();

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Html, SnapshotFolder = Path.Combine(_folder, "snapshots") }
            .CheckAsync(Core.Execution.TargetFactory.FromFile(page));

        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith("Drawing `about.html`, which it links to: drawn in ", StringComparison.Ordinal));
        Assert.Contains(report.Findings, finding => finding.RuleId == DrawnPageChecks.ContrastTooLow && Path.GetFileName(finding.File) == "about.html");
        Assert.Contains(report.Findings, finding => finding.RuleId == SiteNavigation.DeadEnd && Path.GetFileName(finding.File) == "about.html");
        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith("How the site is moved through: the links of 2 pages in its folder read, from `index.html`", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithNoBrowserThePageIsReadAsItWasSavedAndTheReportSaysWhy()
    {
        var page = Save("index.html", PageWithEachMistake);
        using var http = new FixFinderHttpClient();

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Html, DrawingBrowser = null, SnapshotFolder = _folder }
            .CheckAsync(Core.Execution.TargetFactory.FromFile(page));

        Assert.Equal("Not opened in a browser - read as it was saved", report.SyntaxSummary);
        Assert.Contains(report.Coverage.NotLookedFor, said => said.StartsWith("Opening it in a browser: no Microsoft Edge, Google Chrome or Chromium is installed", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Findings, finding => DrawnPageChecks.All.Contains(finding.RuleId));
    }
}
