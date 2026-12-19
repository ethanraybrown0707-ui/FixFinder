using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Reporting;
using FixFinder.Core.Web;
using FixFinder.Core.Web.Rendering;

namespace FixFinder.Tests.Web;

/// <summary>
/// The visual analysis that needs no browser: two pictures compared pixel by pixel with the noise set apart, two drawings'
/// elements compared, what kind of difference a change is and how it is said, the parts of a page's health, the site's
/// navigation, and the checks of ARIA, the keyboard and the focus outline.
/// </summary>
public sealed class VisualAnalysisTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Save(string relativePath, string content)
    {
        var path = Path.Combine(_temp.Path, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.ReplaceLineEndings("\n"));
        return path;
    }

    // ----- Pixels -----

    /// <summary>A picture of one colour, each pixel opaque.</summary>
    private static Pixels Filled(int width, int height, (byte Red, byte Green, byte Blue) colour)
    {
        var rgba = new byte[width * height * 4];
        for (var at = 0; at < rgba.Length; at += 4) (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = (colour.Red, colour.Green, colour.Blue, 255);
        return new Pixels(width, height, rgba);
    }

    /// <summary>A copy of a picture with a box of it painted one colour, its right and bottom included.</summary>
    private static Pixels Painted(Pixels picture, int left, int top, int right, int bottom, (byte Red, byte Green, byte Blue) colour)
    {
        var rgba = (byte[])picture.Rgba.Clone();
        for (var row = top; row <= bottom; row++)
            for (var column = left; column <= right; column++)
            {
                var at = (row * picture.Width + column) * 4;
                (rgba[at], rgba[at + 1], rgba[at + 2]) = (colour.Red, colour.Green, colour.Blue);
            }
        return picture with { Rgba = rgba };
    }

    private static readonly (byte, byte, byte) White = (255, 255, 255), Black = (0, 0, 0), Blue = (0, 102, 255), BlueByOne = (0, 103, 255), Grey = (128, 128, 128);

    [Fact]
    public void TwoPicturesTheSameDifferInNoPixel()
    {
        var comparison = PixelDifference.Compare(Filled(40, 30, White), Filled(40, 30, White))!;

        Assert.False(comparison.Changed);
        Assert.Equal((1200, 0), (comparison.PixelsInAll, comparison.Differing));
        Assert.Null(PixelDifference.Compare(Filled(40, 30, White), Filled(30, 40, White)));
    }

    [Fact]
    public void ABoxPaintedAnotherColourIsOneAreaWithItsBoxAndColours()
    {
        var before = Filled(100, 60, White);
        var now = Painted(before, 10, 20, 29, 29, Blue);

        var comparison = PixelDifference.Compare(before, now)!;

        var area = Assert.Single(comparison.Areas);
        Assert.Equal((200, 10, 20, 29, 29, false), (area.Pixels, area.Left, area.Top, area.Right, area.Bottom, area.Faint));
        Assert.Equal("#ffffff to #0066ff (200 pixels)", Assert.Single(area.Colours).Said);
        Assert.Equal((200, 0, 0), (comparison.Counted, comparison.AntiAliased, comparison.FaintLeftOut));
    }

    [Fact]
    public void TwoBoxesFarApartAreTwoAreasAndNearOnesAreOne()
    {
        var before = Filled(100, 60, White);

        Assert.Equal(2, PixelDifference.Compare(before, Painted(Painted(before, 0, 0, 4, 4, Black), 50, 30, 54, 34, Black))!.Areas.Count);
        Assert.Single(PixelDifference.Compare(before, Painted(Painted(before, 0, 0, 4, 4, Black), 8, 0, 12, 4, Black))!.Areas);
    }

    [Fact]
    public void TheSmoothingOfAnEdgeBetweenTwoColoursIsLeftOutAsAntiAliasing()
    {
        // Black on the left, white on the right; now the column between them is grey, as a browser smooths an edge.
        var before = Painted(Filled(11, 9, White), 0, 0, 4, 8, Black);
        var now = Painted(before, 5, 0, 5, 8, Grey);

        var comparison = PixelDifference.Compare(before, now)!;

        Assert.False(comparison.Changed);
        Assert.Equal(9, comparison.AntiAliased);
    }

    [Fact]
    public void AColourChangedTooFaintlyToSeeIsKeptOnlyWhenAWholeAreaChangedSo()
    {
        var before = Filled(40, 30, Blue);

        var drift = PixelDifference.Compare(before, Painted(before, 0, 0, 9, 9, BlueByOne))!;
        var area = Assert.Single(drift.Areas);
        Assert.Equal((100, true, "#0066ff to #0067ff (100 pixels)"), (area.Pixels, area.Faint, area.Colours[0].Said));
        Assert.Equal((100, 0), (drift.FaintKept, drift.FaintLeftOut));

        var scattered = PixelDifference.Compare(before, Painted(Painted(before, 0, 0, 0, 0, BlueByOne), 20, 20, 20, 20, BlueByOne))!;
        Assert.False(scattered.Changed);
        Assert.Equal(2, scattered.FaintLeftOut);
    }

    [Fact]
    public void PixelsThatChangeBetweenTwoDrawingsNowAreLeftOutAsThePageChangingItself()
    {
        var before = Filled(60, 40, White);
        var now = Painted(Painted(before, 0, 0, 9, 9, Black), 30, 20, 39, 29, Blue);
        var nowAgain = Painted(now, 0, 0, 9, 9, Grey);

        var comparison = PixelDifference.Compare(before, now, nowAgain)!;

        Assert.Equal(100, comparison.ChangingOnItsOwn);
        var area = Assert.Single(comparison.Areas);
        Assert.Equal((30, 20), (area.Left, area.Top));
    }

    // ----- Elements -----

    private static SnappedElement Snapped(string tag, string? id = null, string[]? classes = null, int occurrence = 1, double top = 0, double height = 40,
        string colour = "rgb(0, 0, 0)", bool imageBroken = false, double width = 300) =>
        new(tag, id, classes ?? [], tag, 1, occurrence, 8, top, width, height, new Dictionary<string, string> { ["color"] = colour }, imageBroken);

    [Fact]
    public void TwoDrawingsElementsAreComparedByHowEachIsWrittenAndWhichOfThoseItIs()
    {
        IReadOnlyList<SnappedElement> before =
        [
            Snapped("h1"), Snapped("p", classes: ["note"], top: 50), Snapped("p", classes: ["note"], occurrence: 2, top: 100), Snapped("img", id: "logo", top: 150),
        ];
        IReadOnlyList<SnappedElement> now =
        [
            Snapped("h1", colour: "rgb(255, 0, 0)"), Snapped("div", classes: ["banner"], top: 50, height: 20),
            Snapped("p", classes: ["note"], top: 70), Snapped("p", classes: ["note"], occurrence: 2, top: 120, height: 60),
        ];

        var changes = ElementSnapshot.Compare(before, now);

        Assert.Equal(["img#logo.|1"], changes.Gone.Select(gone => gone.Element.Key));
        Assert.Equal(["div#.banner|1"], changes.New.Select(added => added.Element.Key));
        Assert.Equal([(0, 20), (0, 20)], changes.Moved.Select(moved => (moved.Across, moved.Down)));
        Assert.Equal(["p#.note|2"], changes.Resized.Select(resized => resized.Now.Key));
        var restyled = Assert.Single(changes.Restyled);
        Assert.Equal(("h1", "color", "rgb(0, 0, 0)", "rgb(255, 0, 0)"), (restyled.Element.Tag, restyled.Property, restyled.Before, restyled.Now));
    }

    [Fact]
    public void ADrawingsElementsAreReadBackAsTheyWereKept()
    {
        var file = Path.Combine(_temp.Path, "1920x1080.elements.json.gz");
        IReadOnlyList<SnappedElement> kept = [Snapped("button", id: "buy", top: 12.5), Snapped("img", imageBroken: true)];

        ElementSnapshot.Write(file, kept);
        var read = ElementSnapshot.Read(file);

        Assert.Equal(kept.Select(element => (element.Key, element.Top, element.ImageBroken, element.Styles["color"])),
            read.Select(element => (element.Key, element.Top, element.ImageBroken, element.Styles["color"])));
        Assert.Empty(ElementSnapshot.Read(Path.Combine(_temp.Path, "none.elements.json.gz")));
    }

    // ----- What kind of difference, and how it is said -----

    [Theory]
    [InlineData("border-top-color", "border-color")]
    [InlineData("border-top-left-radius", "border-radius")]
    [InlineData("margin-left", "margin")]
    [InlineData("padding-bottom", "padding")]
    [InlineData("color", "color")]
    [InlineData("top", "top")]
    public void AChangeOnOneSideIsGroupedWithTheSameChangeOnTheOthers(string property, string family) =>
        Assert.Equal(family, VisualChanges.Family(property));

    private static readonly ScreenSize Desktop = ScreenSize.FourSizes[0];

    /// <summary>A page drawn at the desktop size only, with what changed there since a last drawing taken with the browser and files given.</summary>
    private DrawnPage Changed(string page, string browserThen, IReadOnlyDictionary<string, string>? filesThen, ElementChanges changes, PixelComparison? comparison = null,
        IReadOnlyList<TracedChange>? traces = null, IReadOnlyList<SnappedElement>? elements = null) =>
        new(page, "Microsoft Edge 159", [
            new DrawnAtSize(Desktop, 1920, 1080, [], [], [], [], [1], null, null)
            {
                ElementChanges = changes, Comparison = comparison, Traces = traces ?? [], Elements = elements ?? [],
            },
        ], 0, [])
        {
            Last = new SnapshotTaken(page, browserThen, new DateTimeOffset(2026, 12, 11, 9, 5, 0, TimeSpan.Zero)) { System = Snapshots.ThisSystem, Files = filesThen },
        };

    private static ElementChanges Restyled(params StyleChanged[] restyled) => new([], [], [], [], restyled, []);

    [Fact]
    public void ADifferenceIsExpectedWhenTheBrowserChangedConfirmedWhenAFileDidAndPossibleWhenNothingDid()
    {
        var page = Save("index.html", "<!doctype html><title>Shop</title><h1>Shop</h1>");
        var hashNow = Snapshots.HashOf(page)!;
        var restyled = Restyled(new StyleChanged(Snapped("h1"), "color", "rgb(0, 0, 0)", "rgb(255, 0, 0)"));

        Assert.Equal((DifferenceKind.Expected, DifferenceConfidence.Low),
            Head(VisualChanges.Judge(Changed(page, "Microsoft Edge 158", new Dictionary<string, string> { [page] = hashNow }, restyled))));
        Assert.Equal((DifferenceKind.Possible, DifferenceConfidence.Medium),
            Head(VisualChanges.Judge(Changed(page, "Microsoft Edge 159", new Dictionary<string, string> { [page] = hashNow }, restyled))));
        Assert.Equal((DifferenceKind.Confirmed, DifferenceConfidence.High),
            Head(VisualChanges.Judge(Changed(page, "Microsoft Edge 159", new Dictionary<string, string> { [page] = "0000" }, restyled))));
        Assert.Equal((DifferenceKind.Possible, DifferenceConfidence.Medium), Head(VisualChanges.Judge(Changed(page, "Microsoft Edge 159", null, restyled))));

        static (DifferenceKind, DifferenceConfidence) Head((DifferenceKind Kind, DifferenceConfidence Confidence, string Why) judged) => (judged.Kind, judged.Confidence);
    }

    [Fact]
    public void AChangeFollowedToADeclarationWhoseValueChangedIsConfirmedWithVeryHighConfidenceAndSaidWithIt()
    {
        var page = Save("index.html", "<!doctype html><title>Shop</title><link rel=\"stylesheet\" href=\"theme.css\"><button class=\"buy\">Buy</button>");
        var theme = Save("theme.css", ":root {\n  --primary-blue: #0067ff;\n}\n.buy {\n  background-color: var(--primary-blue);\n}\n");
        var button = Snapped("button", classes: ["buy"]);
        var change = new StyleChanged(button, "background-color", "rgb(0, 102, 255)", "rgb(0, 103, 255)");
        var trace = new TracedChange(VisualChanges.GroupKeyOf(change), "background-color",
            new StyleTraced("background-color", [
                new StyleStep(theme, 5, ".buy", "background-color", "var(--primary-blue)"),
                new StyleStep(theme, 2, ":root", "--primary-blue", "#0067ff"),
            ]),
            ["var(--primary-blue)", "#0066ff"], ["var(--primary-blue)", "#0067ff"]);
        var drawn = Changed(page, "Microsoft Edge 159", new Dictionary<string, string> { [Path.GetFullPath(page)] = Snapshots.HashOf(page)!, [Path.GetFullPath(theme)] = "0000" },
            Restyled(change), traces: [trace]) with { LoadedFiles = [theme] };

        var (kind, confidence, _) = VisualChanges.Judge(drawn);
        var said = VisualChanges.Said(drawn);

        Assert.Equal((DifferenceKind.Confirmed, DifferenceConfidence.VeryHigh), (kind, confidence));
        Assert.StartsWith("`index.html` against its drawing of ", said[0]);
        Assert.Contains("a confirmed difference, very high confidence that the page's own files made it: `theme.css` changed since then", said[0]);
        Assert.Contains("Severity low", said[0]);
        Assert.StartsWith("Colour: `button.buy` \"button\" - `background-color` went from `rgb(0, 102, 255) (#0066ff)` to `rgb(0, 103, 255) (#0067ff)`, at desktop.", said[1]);
        Assert.Contains("and `--primary-blue` there was `#0066ff` at the last check: that is the change.", said[1]);
    }

    [Fact]
    public void AnElementGoneIsHighSeverityAndMovedOnesAreSaidWithWhatPushedThem()
    {
        var page = Save("index.html", "<!doctype html><title>Shop</title>");
        var banner = Snapped("div", classes: ["banner"], top: 0, height: 20);
        var moved = new ElementMoved(Snapped("p", top: 50), Snapped("p", top: 70));
        var changes = new ElementChanges([new ElementGone(Snapped("img", id: "logo"))], [new ElementNew(banner)], [moved], [], [], []);

        var drawn = Changed(page, "Microsoft Edge 159", new Dictionary<string, string>(), changes);
        var said = VisualChanges.Said(drawn);

        Assert.Equal(ChangeSeverity.High, VisualChanges.SeverityOf(drawn));
        Assert.Contains("Gone: `img#logo` \"img\" was drawn at desktop at the last check, and is drawn nowhere on the page now.", said);
        Assert.Contains("New: `div.banner` \"div\" is drawn at desktop, and was not at the last check.", said);
        Assert.Contains("Moved: at desktop, 1 element moved 20 px down, `p` \"p\" first among them - after `div.banner` \"div\", new, above them.", said);
    }

    [Fact]
    public void PixelsNoElementsChangeAccountsForAreSaidWithTheElementTheyAreInAndTheNoiseLeftOut()
    {
        var page = Save("index.html", "<!doctype html><title>Shop</title>");
        var canvas = Snapped("canvas", id: "chart", top: 0, height: 100, width: 200);
        var area = new ChangedArea(150, 20, 10, 40, 30, [new ColourChange("#ffffff", "#ff0000", 150)], false);
        var comparison = new PixelComparison(1920 * 1080, 150, 12, 3, 0, 0, [area], 0);

        var said = VisualChanges.Said(Changed(page, "Microsoft Edge 159", new Dictionary<string, string>(), Restyled(), comparison, elements: [canvas]));

        Assert.Contains("Pixels: at desktop, 150 pixels changed from (20, 10) to (40, 30), within `canvas#chart` \"canvas\" - in a picture or icon: mostly #ffffff to #ff0000 " +
                        "(150 pixels) - no element there moved, or changed size or style, so it is in what an element draws itself: its text, a picture or a canvas.", said);
        Assert.Equal("Left out as noise: 12 pixels of smoothing at edges and text (anti-aliasing) and 3 pixels changed too faintly to see, and not as one colour over an area.", said[^1]);
    }

    [Fact]
    public void TheSameChangeAtEverySizeIsOneLineAndWhatHoldsItIsSaidOnce()
    {
        var page = Save("index.html", "<!doctype html><title>Shop</title>");
        var intro = Snapped("p", classes: ["intro"], top: 100, height: 34);
        var body = new ElementResized(Snapped("body", top: 0, height: 210), Snapped("body", top: 0, height: 176));
        var moved = new ElementMoved(Snapped("button", top: 145), Snapped("button", top: 111));
        var changes = new ElementChanges([new ElementGone(intro)], [], [moved], [body], [], []);
        var area = new ChangedArea(900, 8, 111, 300, 185, [new ColourChange("#ffffff", "#0066ff", 600)], false);
        var drawn = new DrawnPage(page, "Microsoft Edge 159", [.. ScreenSize.FourSizes.Select(size => new DrawnAtSize(size, size.Width, size.Height, [], [], [], [], [1], null, null)
        {
            ElementChanges = changes, Comparison = new PixelComparison(size.Width * size.Height, 900, 0, 0, 0, 0, [area], 0),
        })], 0, [])
        {
            Last = new SnapshotTaken(page, "Microsoft Edge 159", DateTimeOffset.Now) { System = Snapshots.ThisSystem, Files = new Dictionary<string, string>() },
        };

        var said = VisualChanges.Said(drawn);

        Assert.Contains("Moved: at all four sizes, 1 element moved 34 px up, `button` \"button\" first among them - after `p.intro` \"p\", gone from above them.", said);
        Assert.Contains("Resized: at all four sizes, `body` \"body\", which holds what changed, changed size with it.", said);
        Assert.DoesNotContain(said, line => line.StartsWith("Pixels:", StringComparison.Ordinal));
    }

    [Fact]
    public void APageNotDrawnBeforeHasNoChangeToSay() =>
        Assert.Empty(VisualChanges.Said(new DrawnPage(Save("index.html", "<title>x</title>"), "Edge", [], 0, [])));

    [Fact]
    public void AColourChangedTheSameWayOnTwoPagesIsSaidOnceAcrossThem()
    {
        var area = new ChangedArea(80, 0, 0, 9, 7, [new ColourChange("#0066ff", "#0067ff", 80)], true);
        var comparison = new PixelComparison(1920 * 1080, 0, 0, 0, 80, 0, [area], 0);
        var first = Changed(Save("index.html", "<title>a</title>"), "Edge", null, Restyled(), comparison);
        var second = Changed(Save("about.html", "<title>b</title>"), "Edge", null, Restyled(), comparison);

        var said = Assert.Single(VisualChanges.AcrossPages([first, second]));

        Assert.Equal("Across pages: the same colour change, #0066ff to #0067ff, on 2 pages - `index.html` and `about.html` - 160 pixels in all: a colour the site uses in many places changed.", said);
    }

    // ----- Health by part -----

    private static Finding Found(string rule, Severity severity = Severity.Warning, Confidence confidence = Confidence.Certain) =>
        FindingFactory.FromAnalysis(new AnalysisFinding(rule, new SourceSpan("index.html", 3), "message", severity, confidence, FindingKind.Logic, "a test"));

    [Fact]
    public void APagesHealthIsTheMeanOfItsFivePartsEachScoredOverItsOwnChecks()
    {
        IReadOnlyList<Finding> findings = [Found("html-image-without-alt"), Found(DrawnPageChecks.WiderThanScreen), Found("html-never-closed", Severity.Error)];

        var health = HealthScore.Of(findings, "index.html");

        Assert.Equal(["Code 80", "Visual 100", "Accessibility 92", "Responsiveness 92", "UX 100"], health.Areas.Select(area => $"{HealthScore.Name(area.Area)} {area.Health.Score}"));
        Assert.Equal(93, health.Score);
        Assert.StartsWith("93 out of 100 overall, the mean of the 5 parts measured - Code 80 out of 100: 1 error Axiom is certain of took off 20.", health.Said);
        Assert.Equal(4, HealthScore.Of(findings, "site.css").Areas.Count);
    }

    [Fact]
    public void AProgramsHealthIsTheOneScoreItWasBefore()
    {
        IReadOnlyList<Finding> findings = [Found("html-image-without-alt"), Found("python-something", Severity.Error)];

        Assert.Equal(HealthScore.Of(findings).Said, HealthScore.Of(findings, "main.py").Said);
        Assert.Empty(HealthScore.Of(findings, "main.py").Areas);
    }

    [Fact]
    public void AnActionSaysEachPartOfThePagesHealthItWouldRaise()
    {
        IReadOnlyList<Finding> findings = [Found("html-image-without-alt"), Found("html-image-without-alt"), Found(DrawnPageChecks.WiderThanScreen)];

        var actions = RecommendedActions.Of(findings, "index.html");

        var altText = actions.Single(action => action.Key == "html-image-without-alt");
        Assert.Equal("Accessibility 84 → 100 (+16)", Assert.Single(altText.AreaGains).Said);
        Assert.Equal(3, altText.HealthGain);
        Assert.Empty(RecommendedActions.Of(findings).Single(action => action.Key == "html-image-without-alt").AreaGains);
    }

    // ----- The site's navigation -----

    private static IReadOnlyList<string> Said(NavigationRead read, string checkId) =>
        read.Findings.Where(finding => finding.CheckId == checkId).Select(finding => $"{Path.GetFileName(finding.Span.File)}:{finding.Span.Line} {finding.Message}").ToList();

    [Fact]
    public void PagesNoLinkReachesAndPagesManyClicksDeepAreSaidWithThePathThatReachesThem()
    {
        var start = Save("index.html", "<title>Home</title>\n<nav><a href=\"a.html\">A</a></nav>\n");
        Save("a.html", "<title>A</title>\n<a href=\"b.html\">B</a>\n");
        Save("b.html", "<title>B</title>\n<a href=\"c.html\">C</a>\n");
        Save("c.html", "<title>C</title>\n<a href=\"d.html\">D</a>\n");
        Save("d.html", "<title>D</title>\n<a href=\"index.html\">Home</a>\n");
        Save("old.html", "<title>Old</title>\n<a href=\"index.html\">Home</a>\n");
        Save("island.html", "<title>Island</title>\n<a href=\"islet.html\">Islet</a>\n");
        Save("islet.html", "<title>Islet</title>\n<a href=\"index.html\">Home</a>\n");

        var read = SiteNavigation.Check(start);

        Assert.Equal(8, read.PagesRead);
        Assert.Equal([
            "d.html:1 `d.html` is 4 clicks from `index.html`, the fewest any series of links takes: `index.html` → `a.html` → `b.html` → `c.html` → `d.html` - " +
            "a link to it from `index.html` would make it 1 click (Axiom says a page 4 clicks deep or more; that is its own choice, not a measured cost)",
        ], Said(read, SiteNavigation.Deep));
        Assert.Equal(["island.html:1", "old.html:1"], Said(read, SiteNavigation.Orphaned).Select(said => said[..said.IndexOf(' ')]));
        Assert.Equal([
            "islet.html:1 No series of links from `index.html` reaches `islet.html` - only `island.html`, which `index.html` does not lead to either, link to it",
        ], Said(read, SiteNavigation.Unreachable));
    }

    [Fact]
    public void PagesLinkingToAFolderBesideTheirsMakeTheFolderAboveTheSite()
    {
        var checkedPage = Save("docs/commands/npm.html", "<title>npm</title>\n<a href=\"../configuring/folders.html\">Folders</a>\n");
        Save("docs/commands/npm-access.html", "<title>access</title>\n<a href=\"npm.html\">npm</a>\n");
        Save("docs/configuring/folders.html", "<title>Folders</title>\n<a href=\"../using/scripts.html\">Scripts</a>\n");
        Save("docs/using/scripts.html", "<title>Scripts</title>\n<a href=\"../commands/npm-access.html\">access</a>\n");
        Save("elsewhere/far.html", "<title>Far</title>\n");

        var read = SiteNavigation.Check(checkedPage);

        Assert.Equal(Path.Combine(_temp.Path, "docs"), read.SiteFolder);
        Assert.Equal(4, read.PagesRead);
        Assert.Empty(Said(read, SiteNavigation.Orphaned));
        Assert.Empty(Said(read, SiteNavigation.Unreachable));
    }

    [Fact]
    public void LinksToAMissingPartLinksThatGoNowhereAndFormsSentToNoPageAreSaidOnTheirLines()
    {
        var start = Save("index.html", """
            <title>Home</title>
            <a href="#prices">Prices</a>
            <a href="about.html#team">Team</a>
            <a href="#">Menu</a>
            <a href="#top">Top</a>
            <form action="thanks.html"><button>Send</button></form>
            <section id="price">Prices</section>
            <a href="https://example.org/guide.html#install">Install</a>
            <a href="notes.txt#line-4">Notes</a>
            """);
        Save("about.html", "<title>About</title>\n<h2 id=\"staff\">Staff</h2>\n<a href=\"index.html\">Home</a>\n");

        var read = SiteNavigation.Check(start);

        Assert.Equal([
            "index.html:2 `#prices` goes to the part of this page with the id `prices`, and this page has no element with that id - so the link opens it at its top, not at the part meant",
            "index.html:3 `about.html#team` goes to the part of `about.html` with the id `team`, and `about.html` has no element with that id - so the link opens it at its top, not at the part meant",
        ], Said(read, SiteNavigation.MissingPart));
        Assert.Equal(["index.html:4"], Said(read, SiteNavigation.GoesNowhere).Select(said => said[..said.IndexOf(' ')]));
        Assert.Equal(["index.html:6"], Said(read, SiteNavigation.FormGoesNowhere).Select(said => said[..said.IndexOf(' ')]));
    }

    [Fact]
    public void APageNamedDifferentlyInTheNavigationAndAPageWithNoLinkOutAreSaid()
    {
        var start = Save("index.html", "<title>Home</title>\n<nav><a href=\"contact.html\">Contact</a></nav>\n");
        Save("contact.html", "<title>Contact</title>\n<nav><a href=\"index.html\">Home</a> <a href=\"contact.html\">Get in touch</a></nav>\n<a href=\"end.html\">End</a>\n");
        Save("end.html", "<title>End</title>\n<p>That is all.</p>\n");

        var read = SiteNavigation.Check(start);

        Assert.Equal([
            "contact.html:2 The site's navigation names `contact.html` in 2 ways: \"Contact\" on `index.html`; \"Get in touch\" on `contact.html` - one name everywhere tells someone it is the same page",
        ], Said(read, SiteNavigation.NamedDifferently));
        Assert.Equal([
            "end.html:1 `end.html` has no link out - not to `index.html` nor any other page - so only the browser's Back button leaves it",
        ], Said(read, SiteNavigation.DeadEnd));
    }

    [Fact]
    public void ManyPagesNoLinkReachesAreSaidFiveOnTheirOwnAndTheRestTogether()
    {
        var start = Save("index.html", "<title>Home</title>\n<p>Welcome</p>\n");
        foreach (var number in Enumerable.Range(1, 8)) Save($"old{number}.html", $"<title>Old {number}</title>\n<a href=\"index.html\">Home</a>\n");

        var orphaned = Said(SiteNavigation.Check(start), SiteNavigation.Orphaned);

        Assert.Equal(6, orphaned.Count);
        Assert.Equal("index.html:1 3 more pages of the site no page links to, past the 5 said on their own: `old6.html`, `old7.html`, `old8.html`", orphaned[^1]);
    }

    [Fact]
    public void ALinkToHashInAPageThatRunsAScriptIsLeftToTheScript()
    {
        var start = Save("index.html", "<title>Home</title>\n<a href=\"#\">Menu</a>\n<script src=\"menu.js\"></script>\n");
        Assert.Empty(Said(SiteNavigation.Check(start), SiteNavigation.GoesNowhere));
    }

    // ----- ARIA, the keyboard and the focus outline -----

    private IReadOnlyList<(int Line, string Message)> Found(string checkId, string fileName, string code)
    {
        var source = SourceFile.Read(Save(fileName, code))!;
        return [.. LogicPatterns.All.Where(check => check.Id == checkId).SelectMany(check => check.Find(source)).Select(finding => (finding.Line, finding.Message))];
    }

    [Fact]
    public void ARoleWaiAriaDoesNotHaveIsFoundWithTheNearestItHas()
    {
        Assert.Equal([(2, "`buton` is not a role WAI-ARIA defines - `button` is the nearest that is, so browsers ignore `role=\"buton\"` and a screen reader says this `<div>` as it would without it")],
            Found("html-aria-role-unknown", "index.html", "<p>Hi</p>\n<div role=\"buton\">Save</div>\n"));
        Assert.Contains("abstract roles", Assert.Single(Found("html-aria-role-unknown", "index.html", "<div role=\"widget\">x</div>")).Message);
        Assert.Empty(Found("html-aria-role-unknown", "index.html", "<div role=\"alert\">x</div><div role=\"doc-chapter\">y</div><div role=\"made-up alert\">z</div>"));
    }

    [Fact]
    public void AnAriaAttributeSpelledAsWaiAriaDoesNotIsFound()
    {
        Assert.Equal([(1, "`aria-labeledby` is not an attribute WAI-ARIA defines, so browsers ignore it and a screen reader never hears it - `aria-labelledby` is the nearest that is")],
            Found("html-aria-attribute-unknown", "index.html", "<input aria-labeledby=\"name\">\n"));
        Assert.Empty(Found("html-aria-attribute-unknown", "index.html", "<input aria-labelledby=\"n\" aria-describedby=\"d\" aria-invalid=\"true\">"));
    }

    [Fact]
    public void AnAriaAttributeNamingAnIdNoElementHasIsFoundInAWholePage()
    {
        const string page = "<!doctype html>\n<html lang=\"en\"><head><title>x</title></head><body>\n<span id=\"hint\">Hint</span>\n<input aria-describedby=\"hint tip\">\n</body></html>\n";
        Assert.Equal([(4, "`aria-describedby` names `tip`, and no element in the page has the id `tip` - so it names nothing")], Found("html-aria-points-to-nothing", "index.html", page));
    }

    [Fact]
    public void SomethingHiddenFromScreenReadersThatTheKeyboardReachesIsFound()
    {
        Assert.Single(Found("html-aria-hidden-focusable", "index.html", "<div aria-hidden=\"true\">\n<a href=\"x.html\">X</a>\n</div>"));
        Assert.Empty(Found("html-aria-hidden-focusable", "index.html", "<div aria-hidden=\"true\"><a href=\"x.html\" tabindex=\"-1\">X</a><span>★</span></div>"));
    }

    [Fact]
    public void ATabindexAboveZeroAndAClickOnlyAMouseCanMakeAreFound()
    {
        Assert.Equal([2], Found("html-tabindex-positive", "index.html", "<p>x</p>\n<div tabindex=\"3\">x</div>\n<div tabindex=\"0\">y</div>").Select(found => found.Line));
        Assert.Equal([1, 4], Found("html-click-without-keyboard", "index.html",
                "<div onclick=\"go()\">Go</div>\n<button onclick=\"go()\">Go</button>\n<div role=\"button\" tabindex=\"0\" onclick=\"go()\">Go</div>\n<span role=\"button\" onclick=\"go()\">Go</span>")
            .Select(found => found.Line));
    }

    [Theory]
    [InlineData("a:focus {\n  outline: none;\n}\n", 2)]
    [InlineData(".menu button:focus-visible {\n  outline: 0;\n}\n", 2)]
    [InlineData("a:focus {\n  outline: none;\n  box-shadow: 0 0 0 3px #0050b3;\n}\n", 0)]
    [InlineData("a:focus {\n  outline: none;\n}\na:focus-visible {\n  outline: 2px solid #0050b3;\n}\n", 0)]
    [InlineData("a:focus:not(:focus-visible) {\n  outline: none;\n}\n", 0)]
    [InlineData("form:focus-within {\n  outline: none;\n}\n", 0)]
    public void AFocusOutlineTakenAwayWithNothingInItsPlaceIsFound(string css, int line) =>
        Assert.Equal(line == 0 ? [] : [line], Found("css-focus-outline-removed", "site.css", css).Select(found => found.Line));
}
