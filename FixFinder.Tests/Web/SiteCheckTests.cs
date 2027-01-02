using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Sources;
using FixFinder.Core.Web;

namespace FixFinder.Tests;

/// <summary>
/// A site's pages and stylesheets read together, as saved, and never opened: a file one names that is not there - or is there
/// under other capitals, which a Linux web server tells apart - and a class a stylesheet styles that no page has. A page
/// is read, never run: no browser is opened, and nothing it names is fetched.
/// </summary>
public class SiteCheckTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The file saved in the site's folder, under the path given, with the folders it needs.</summary>
    private string Save(string relativePath, string content)
    {
        var path = Path.Combine(_temp.Path, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.ReplaceLineEndings("\n"));
        return path;
    }

    private static IReadOnlyList<string> Said(IEnumerable<Core.Analysis.Checks.AnalysisFinding> findings, string checkId) =>
        findings.Where(finding => finding.CheckId == checkId).Select(finding => $"{Path.GetFileName(finding.Span.File)}:{finding.Span.Line} {finding.Message}").ToList();

    [Fact]
    public void AFileAPageNamesThatIsNotThereIsSaidWithWhatGoesWithoutIt()
    {
        Save("css/style.css", "p { color: navy; }");
        var page = Save("index.html", """
            <link rel="stylesheet" href="css/style.css">
            <link rel="stylesheet" href="css/missing.css">
            <script src="app.js"></script>
            <img src="img/cat.png" alt="A cat">
            <a href="about.html#team">About</a>
            <a href="https://example.com/x.html">Away</a>
            <a href="#top">Top</a>
            <a href="mailto:someone@example.com">Mail</a>
            """);

        Assert.Equal([
            "index.html:2 `css/missing.css` names css/missing.css, which is not there, so the browser loads nothing for it",
            "index.html:3 `app.js` names app.js, which is not there, so its script never runs",
            "index.html:4 `img/cat.png` names img/cat.png, which is not there, so the image is missing from the page",
            "index.html:5 `about.html#team` names about.html, which is not there, so following the link leads to a page saying the file was not found",
        ], Said(SiteChecks.Check([page]), SiteChecks.MissingFile));
    }

    [Fact]
    public void AnAddressWithOtherCapitalsThanTheFilesNameIsSaid()
    {
        Save("css/style.css", "p { color: navy; }");
        var page = Save("index.html", "<link rel=\"stylesheet\" href=\"css/Style.css\">");

        var findings = SiteChecks.Check([page]);

        Assert.Empty(Said(findings, SiteChecks.MissingFile));
        // Windows finds it whatever its capitals, and so does macOS as it is installed; Linux does not.
        var said = File.Exists(Path.Combine(Path.GetDirectoryName(page)!, "css", "Style.css"))
            ? $"{(OperatingSystem.IsWindows() ? "Windows" : "this computer")} does not mind the different capitals, but a web server that tells capitals apart, as Linux ones do, finds no such file"
            : "this computer tells capitals apart, as a web server on Linux does, and finds no such file, so the browser loads nothing for it";
        Assert.Equal([$"index.html:1 `css/Style.css` is named css/style.css on disk - {said}"], Said(findings, SiteChecks.CapitalsDiffer));
    }

    [Fact]
    public void AStylesheetsAddressesAreReadFromItsOwnFolder()
    {
        Save("img/logo.png", "png");
        var sheet = Save("css/style.css", ".logo { background-image: url(../img/logo.png); }\n.hero { background-image: url(\"hero.jpg\"); }");

        Assert.Equal(["style.css:2 `hero.jpg` names hero.jpg, which is not there, so the browser loads nothing for it"],
            Said(SiteChecks.Check([sheet]), SiteChecks.MissingFile));
    }

    [Fact]
    public void OfFilesTheBrowserChoosesBetweenAMissingOneIsSaidOnlyWhenNoneIsThere()
    {
        Save("fonts/body.woff2", "font");
        var kept = Save("kept.css", "@font-face { font-family: Body; src: url(fonts/body.woff2) format(\"woff2\"), url(fonts/body.woff) format(\"woff\"); }");
        var lost = Save("lost.css", "@font-face { font-family: Head; src: url(fonts/head.woff2), url(fonts/head.woff); }");

        Assert.Equal(["lost.css:1 none of the 2 files the browser can choose between here is there - `fonts/head.woff2`, `fonts/head.woff` - so it loads none of them"],
            Said(SiteChecks.Check([kept, lost]), SiteChecks.MissingFile));
    }

    [Fact]
    public void AVideosSourcesAreAlternativesTooButTwoVideosAreNot()
    {
        Save("clip.mp4", "video");
        var page = Save("index.html", """
            <video controls><source src="clip.webm" type="video/webm"><source src="clip.mp4" type="video/mp4"></video>
            <video controls><source src="talk.webm"><source src="talk.mp4"></video>
            """);

        Assert.Equal(["index.html:2 none of the 2 files the browser can choose between here is there - `talk.webm`, `talk.mp4` - so it loads none of them"],
            Said(SiteChecks.Check([page]), SiteChecks.MissingFile));
    }

    [Theory]
    [InlineData("<img src=\"{{ user.avatar }}\" alt=\"\">")]
    [InlineData("<img src=\"data:image/png;base64,iVBORw0KGgo=\" alt=\"\">")]
    [InlineData("<a href=\"/docs/\">Docs</a>")]
    [InlineData("<a href=\"page.html?x=1\">x</a>")]
    public void AnAddressThatNamesNoFileHereIsNotLookedFor(string html)
    {
        Save("page.html", "<p>x</p>");
        var page = Save("index.html", html);

        Assert.Empty(Said(SiteChecks.Check([page]), SiteChecks.MissingFile));
    }

    [Fact]
    public void AnEncodedAddressIsLookedForAsTheBrowserReadsIt()
    {
        Save("my page.html", "<p>x</p>");
        Save("git-web--browse.html", "<p>x</p>");
        var page = Save("index.html", "<a href=\"my%20page.html\">a</a>\n<a href=\"git-web&#x2d;&#x2d;browse.html\">b</a>");

        Assert.Empty(Said(SiteChecks.Check([page]), SiteChecks.MissingFile));
    }

    [Fact]
    public void AClassAStylesheetStylesThatNoPageHasIsSaid()
    {
        var sheet = Save("style.css", ".card { color: navy; }\n.crad:hover { color: red; }\n.box:not(.open) { color: gray; }");
        var page = Save("index.html", "<link rel=\"stylesheet\" href=\"style.css\">\n<div class=\"card box\">x</div>");

        Assert.Equal(["style.css:2 `.crad` is styled here, but no element in the pages read - index.html - has the class crad"],
            Said(SiteChecks.Check([page, sheet]), SiteChecks.ClassUnused));
    }

    [Fact]
    public void ManyUnusedClassesInOneStylesheetAreSaidOnce()
    {
        var sheet = Save("style.css", ".a { color: red; }\n.b { color: red; }\n.c { color: red; }\n.d { color: red; }\n.e { color: red; }");
        var page = Save("index.html", "<link rel=\"stylesheet\" href=\"style.css\">\n<p>x</p>");

        Assert.Equal(["style.css:1 5 classes styled in this stylesheet are on no element in the pages read - index.html: `.a`, `.b`, `.c` and 2 more"],
            Said(SiteChecks.Check([page, sheet]), SiteChecks.ClassUnused));
    }

    [Theory]
    [InlineData("<script src=\"app.js\"></script>")]
    [InlineData("<button onclick=\"this.className='open'\">x</button>")]
    [InlineData("<p class=\"{{ state }}\">x</p>")]
    public void NoUnusedClassIsSaidWhenAPageCouldAddOne(string html)
    {
        Save("app.js", "");
        var sheet = Save("style.css", ".open { color: red; }");
        var page = Save("index.html", "<link rel=\"stylesheet\" href=\"style.css\">\n" + html);

        Assert.Empty(Said(SiteChecks.Check([page, sheet]), SiteChecks.ClassUnused));
    }

    [Fact]
    public void AStylesheetNoPageReadLoadsIsNotSaidToHaveUnusedClasses()
    {
        var sheet = Save("print.css", ".only-in-print { color: black; }");
        var page = Save("index.html", "<p>x</p>");

        Assert.Empty(Said(SiteChecks.Check([page, sheet]), SiteChecks.ClassUnused));
    }

    /// <summary>A whole page loading the stylesheets named, so that everything that could define a custom property is read.</summary>
    private string PageLoading(params string[] stylesheets) =>
        Save("index.html", "<html><head>\n" + string.Concat(stylesheets.Select(sheet => $"<link rel=\"stylesheet\" href=\"{sheet}\">\n")) + "</head><body><p class=\"a\">x</p></body></html>");

    [Fact]
    public void AVarNamingACustomPropertyNothingTheWholePageLoadsDefinesIsSaid()
    {
        var theme = Save("css/theme.css", ":root {\n  --primary: #0066ff;\n}");
        var sheet = Save("css/site.css", ".title {\n  color: var(--primray);\n}\n.note {\n  color: var(--accent, black);\n}");
        var page = PageLoading("css/theme.css", "css/site.css");

        Assert.Equal([
            "site.css:2 `--primray` is not defined in index.html or any stylesheet it loads - `--primary` is, on line 2 of theme.css - so browsers " +
            "treat `color` here as unset: it takes its parent's value, or CSS's starting value for a property not passed down, and no other rule's " +
            "`color` is used for the element instead",
            "site.css:5 `--accent` is not defined in index.html or any stylesheet it loads, so browsers use the fallback written after its comma instead",
        ], Said(SiteChecks.Check([page, theme, sheet]), SiteChecks.VariableNotDefined));
    }

    [Fact]
    public void AStylesheetReadWithoutAPageThatLoadsItMayHaveItsCustomPropertiesFromElsewhere()
    {
        var sheet = Save("site.css", ":root { --primary: blue; }\n.a { color: var(--primray); }");

        Assert.Empty(Said(SiteChecks.Check([sheet]), SiteChecks.VariableNotDefined));
    }

    [Fact]
    public void ACustomPropertyAStyleAttributeDefinesIsDefined()
    {
        var sheet = Save("site.css", ":root { --primary: blue; }\n.a { color: var(--primery); }");
        var page = Save("index.html", "<html><head><link rel=\"stylesheet\" href=\"site.css\"></head>\n<body><p class=\"a\" style=\"--primery: red\">x</p></body></html>");

        Assert.Empty(Said(SiteChecks.Check([page, sheet]), SiteChecks.VariableNotDefined));
    }

    [Theory]
    [InlineData("<script>document.body.style.setProperty('--primray', 'red');</script>")]
    [InlineData("<button onclick=\"this.style.setProperty('--primray', 'red')\">x</button>")]
    public void NoCustomPropertyIsSaidNotDefinedWhenAPageRunsCodeThatCouldDefineIt(string code)
    {
        var sheet = Save("site.css", ":root { --primary: blue; }\n.a { color: var(--primray); }");
        var page = Save("index.html", "<html><head><link rel=\"stylesheet\" href=\"site.css\"></head>\n<body>" + code + "</body></html>");

        Assert.Empty(Said(SiteChecks.Check([page, sheet]), SiteChecks.VariableNotDefined));
    }

    [Fact]
    public void AColourAllButTheOneACustomPropertyHoldsIsSaid()
    {
        var sheet = Save("site.css", ":root {\n  --primary: #0066ff;\n}\n.button {\n  border: 1px solid #0067ff;\n  color: #0066ff;\n  background: #0070ff;\n}");

        Assert.Equal(["site.css:5 `#0067ff` is within 2 of 255 in each of red, green and blue of `#0066ff`, the colour `--primary` holds on line 2, " +
                      "but not the same - `var(--primary)` would keep the two the same"],
            Said(SiteChecks.Check([sheet]), SiteChecks.ColourNearAVariable));
    }

    [Fact]
    public void AColourIsSaidOnlyInAStylesheetThatUsesThatVeryCustomProperty()
    {
        var framework = Save("framework.css", ":root { --table-striped: #ecedee; --border: #dee2e6; }");
        var own = Save("own.css", ".code { background-color: #eee; }");
        var usesAnother = Save("another.css", ".box { border-color: var(--border); background-color: #eee; }");
        var usesThatOne = Save("uses.css", ".row { color: var(--table-striped); background-color: #eee; }");

        Assert.Equal(["uses.css:1"], SiteChecks.Check([framework, own, usesAnother, usesThatOne])
            .Where(finding => finding.CheckId == SiteChecks.ColourNearAVariable).Select(finding => $"{Path.GetFileName(finding.Span.File)}:{finding.Span.Line}"));
    }

    [Fact]
    public void AColourAllButTheSameAsTwoCustomPropertiesIsNotSaidToBeEither()
    {
        var sheet = Save("site.css", ":root { --primary: #0066ff; --link: #0068ff; }\n.button { color: #0067ff; }");

        Assert.Empty(Said(SiteChecks.Check([sheet]), SiteChecks.ColourNearAVariable));
    }

    [Fact]
    public void HowTheStylesheetsGiveTheirColoursIsCountedAndNotScored()
    {
        var sheet = Save("site.css", ":root { --primary: #0066ff; --text: #222; }\n.a { color: var(--text); background-color: var(--primary); }\n" +
                                     ".b { color: #333; border-color: red; }\n.c { color: #333; fill: currentcolor; }");

        Assert.Equal("Colours in the stylesheets read: 6 declarations set one - 2 through var(), from 2 custom properties, and 3 written out as " +
                     "one colour, in 2 different colours. The other one gives a keyword such as inherit or currentcolor, a see-through colour, a colour " +
                     "written other than as #, rgb() or a name, or more than one colour, and is counted as neither.",
            SiteChecks.ColoursCounted([SourceFile.Read(sheet)!]));
        Assert.Null(SiteChecks.ColoursCounted([SourceFile.Read(Save("plain.css", "p { margin: 0; }"))!]));
    }

    [Fact]
    public void DeclarationsWrittenAlikeAreEachCounted()
    {
        var minified = Save("min.css", ".a{color:#333;padding:4px}.b{color:#333;padding:4px}");
        var page = Save("index.html", "<p style=\"color: #333\">x</p>");
        var samePage = Save("about.html", "<p style=\"color: #333\">x</p>");
        var read = new[] { minified, page, samePage }.Select(file => SourceFile.Read(file)!).ToList();

        Assert.StartsWith("Colours in the stylesheets read: 4 declarations set one - 0 through var(), from 0 custom properties, and 4 written out " +
                          "as one colour, in 1 colour.", SiteChecks.ColoursCounted(read));
        Assert.StartsWith("Spacing in the stylesheets read: 2 declarations of a margin, padding or gap - 0 through var(), from 0 custom properties, " +
                          "and 2 written out, in 1 length.", Assert.Single(SiteChecks.DesignValuesCounted(read)));
    }

    [Fact]
    public void FontsSpacingRadiiAndShadowsAreCountedTheWayColoursAre()
    {
        var sheet = Save("site.css",
            ":root { --step: 8px; --body: Arial, sans-serif; }\n" +
            "h1 { font-size: 2rem; font-family: \"Georgia\", serif; margin: 0 0 var(--step); }\n" +
            "h2 { font-size: 1.5rem; font-family: georgia,serif; padding: 8px 16px; border-radius: 4px / 2px; }\n" +
            "p { font-size: inherit; font-family: var(--body); margin: 0 auto; gap: calc(1rem + 2px); box-shadow: none; }\n" +
            ".card { padding: 16px; border-radius: 0; box-shadow: 0 1px 2px rgba(0,0,0,.2); text-shadow: 0 1px  2px rgba(0,0,0,.2); }");

        Assert.Equal([
            "Font sizes in the stylesheets read: 3 declarations of font-size - 0 through var(), from 0 custom properties, and 2 written out, " +
            "in 2 different sizes. The other one gives only a keyword such as inherit, and is counted as neither.",
            "Font families in the stylesheets read: 3 declarations of font-family - 1 through var(), from 1 custom property, and 2 written out, " +
            "in 1 list of fonts.",
            "Spacing in the stylesheets read: 5 declarations of a margin, padding or gap - 1 through var(), from 1 custom property, and 3 written " +
            "out, in 3 different lengths. The other one gives only 0, auto or a keyword, and is counted as neither.",
            "Corner radii in the stylesheets read: 2 declarations of a border radius - 0 through var(), from 0 custom properties, and 1 written " +
            "out, in 2 different lengths. The other one gives only 0 or a keyword, and is counted as neither.",
            "Shadows in the stylesheets read: 3 declarations of box-shadow or text-shadow - 0 through var(), from 0 custom properties, and 2 " +
            "written out, in 1 shadow. The other one gives none or a keyword, and is counted as neither.",
        ], SiteChecks.DesignValuesCounted([SourceFile.Read(sheet)!]));
        Assert.Empty(SiteChecks.DesignValuesCounted([SourceFile.Read(Save("plain.css", "p { color: red; }"))!]));
    }

    [Fact]
    public void APageIsPlannedToBeReadAndNeverRun()
    {
        var page = Save("index.html", "<p>x</p>");

        var launch = TargetFactory.FromFile(page);

        Assert.True(launch.Ok, launch.Problem);
        Assert.True(launch.OnlyRead);
        Assert.Equal("Reading index.html as it was saved - a web page is read, never run or opened in a browser.", launch.Explanation);
        Assert.True(TargetFactory.FromFile(Save("site.css", "p { color: navy; }")).OnlyRead);
    }

    [Fact]
    public async Task ThePlaceThatRunsProgramsRefusesAPage()
    {
        var page = Save("index.html", "<p>x</p>");

        var run = await new TargetRunner().RunAsync(new TargetSpec { ExecutablePath = page, WorkingDirectory = _temp.Path }, CancellationToken.None);

        Assert.Equal(RunOutcome.LaunchFailed, run.Outcome);
        Assert.Equal("A web page or a stylesheet is read as it was saved, never run.", run.LaunchError);
    }

    [Fact]
    public async Task CheckingAPageReadsItAndTheStylesheetItLoadsAndOpensNothing()
    {
        Save("css/style.css", ".note { colour: red; }\n.title { color: navy; }");
        var page = Save("index.html", """
            <!DOCTYPE html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>Marks</title>
              <link rel="stylesheet" href="css/style.css">
            </head>
            <body>
              <h1 class="title">Marks</h1>
              <p class="note">70</p>
              <img src="chart.png" alt="Marks by week">
            </body>
            </html>
            """);

        var launch = TargetFactory.FromFile(page);
        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Html, DrawingBrowser = null }.CheckAsync(launch);

        Assert.Null(report.Run);
        Assert.Equal("Not opened in a browser - read as it was saved", report.SyntaxSummary);
        Assert.Contains(report.Findings, finding => finding.RuleId == "css-unknown-property" && Path.GetFileName(finding.File) == "style.css" && finding.Line == 1);
        Assert.Contains(report.Findings, finding => finding.RuleId == SiteChecks.MissingFile && Path.GetFileName(finding.File) == "index.html" && finding.Line == 12);
        Assert.DoesNotContain(report.Findings, finding => finding.RuleId == SiteChecks.ClassUnused);
        Assert.Contains(report.Coverage.NotLookedFor, said => said.StartsWith("Opening it in a browser", StringComparison.Ordinal));
    }
}
