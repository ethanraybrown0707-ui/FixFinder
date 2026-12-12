using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// Each check of a stylesheet and a page: what it finds, the line it names and what it says - and the code it leaves alone,
/// written the way that is right, or the way that only looks like the mistake: a fallback for older browsers, the usual way to
/// hide something from the eye but not from a screen reader, a z-index on an element some other rule positions.
/// </summary>
public class WebPatternTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What one check finds in the code saved as a file of that name.</summary>
    private IReadOnlyList<LogicFinding> Found(string checkId, string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        var source = SourceFile.Read(path)!;
        return LogicPatterns.All.Where(check => check.Id == checkId).SelectMany(check => check.Find(source)).ToList();
    }

    private void AssertFound(string checkId, string fileName, string code, int line, string message)
    {
        var finding = Assert.Single(Found(checkId, fileName, code));
        Assert.Equal((line, message), (finding.Line, finding.Message));
    }

    private void AssertNotFound(string checkId, string fileName, string code) => Assert.Empty(Found(checkId, fileName, code));

    /// <summary>
    /// Mistakes written over several lines, as they are in a file, each found on its own line - rows that name their kind of
    /// file, so the tests that change a program harmlessly try every change on them too.
    /// </summary>
    [Theory]
    [InlineData("site.css", "css-unknown-property", ".banner {\n  colour: red;\n}\n", 2)]
    [InlineData("site.css", "css-length-without-unit", "body {\n  margin: 0;\n  padding: 10;\n}\n", 3)]
    [InlineData("site.css", "css-missing-semicolon", ".box {\n  color: red\n  background: blue;\n}\n", 2)]
    [InlineData("site.css", "css-block-never-closed", ".menu {\n  color: red;\n\n.footer {\n  color: gray;\n}\n", 1)]
    [InlineData("site.css", "css-brace-closes-nothing", "a {\n  color: red;\n}\n}\n.after {\n  color: black;\n}\n", 4)]
    [InlineData("site.css", "css-property-set-twice", ".title {\n  color: red;\n  color: blue;\n}\n", 2)]
    [InlineData("site.css", "css-wider-than-phone", ".panel {\n  width: 600px;\n}\n", 2)]
    [InlineData("site.css", "css-low-contrast", ".faint {\n  color: #999;\n  background-color: #fff;\n}\n", 2)]
    [InlineData("index.html", "html-never-closed", "<div>\n  <span>open\n</div>\n", 2)]
    [InlineData("index.html", "html-id-used-twice", "<div id=\"main\"></div>\n<div id=\"main\"></div>\n", 2)]
    [InlineData("index.html", "html-heading-level-skipped", "<h1>Shop</h1>\n<h3>Today</h3>\n", 2)]
    [InlineData("index.html", "html-image-without-alt", "<p>Our logo:</p>\n<img src=\"logo.png\">\n", 2)]
    [InlineData("index.html", "html-block-inside-paragraph", "<p>We sell:\n<ul>\n  <li>Bread</li>\n</ul>\n</p>\n", 2)]
    public void AMistakeWrittenOverSeveralLinesIsFoundOnItsOwnLine(string fileName, string checkId, string code, int line) =>
        Assert.Equal(line, Assert.Single(Found(checkId, fileName, code)).Line);

    [Fact]
    public void APropertyCssDoesNotHaveIsFoundWithTheNearestItHas() =>
        AssertFound("css-unknown-property", "site.css", ".banner {\n  colour: red;\n}",
            2, "`colour` is not a CSS property, so browsers skip `colour: red` - the nearest property is `color`");

    [Theory]
    [InlineData("a { word-wrap: break-word; text-rendering: auto; touch-action: none; stroke-width: 2; --brand: x; -webkit-appearance: none; }")]
    [InlineData("@font-face { font-family: Body; src: url(body.woff2); font-display: swap; }")]
    public void PropertiesOtherSpecificationsDefineAndCustomOrPrefixedOnesAreKnown(string css) =>
        AssertNotFound("css-unknown-property", "site.css", css);

    [Fact]
    public void ACssCheckReadsAPagesStyleElementsAndStyleAttributes()
    {
        var found = Found("css-unknown-property", "index.html", """
            <style>
              .note { widht: 10px; }
            </style>
            <p style="fnot-size: 12px">x</p>
            """);

        Assert.Equal([2, 4], found.Select(finding => finding.Line));
    }

    [Fact]
    public void ADeclarationWithNoColonIsFound() =>
        AssertFound("css-no-colon", "site.css", "p {\n  color red;\n}", 2, "`color red` has no colon between `color` and its value, so browsers skip it");

    [Fact]
    public void ALengthWithNoUnitIsFoundButZeroAndNumbersThatNeedNoneAreNot()
    {
        AssertFound("css-length-without-unit", "site.css", "body { padding: 10; }", 1,
            "`10` in `padding: 10` has no unit, so browsers skip the declaration in any page with <!DOCTYPE html> - a length other than 0 needs one, such as px");
        AssertNotFound("css-length-without-unit", "site.css", "body { margin: 0; line-height: 1.5; z-index: 3; opacity: 0.5; width: calc(100% - 10px); }");
    }

    [Theory]
    [InlineData("a { color: #12345; }", "#12345")]
    [InlineData("a { background: #ggg; }", "#ggg")]
    public void AHashColourOfTheWrongLengthIsFound(string css, string colour) =>
        Assert.Contains($"`{colour}` is not a colour", Assert.Single(Found("css-hex-colour-wrong-length", "site.css", css)).Message);

    [Fact]
    public void AHashInAnAddressOrInQuotesIsNotAColour() =>
        AssertNotFound("css-hex-colour-wrong-length", "site.css", "a { color: #fff; fill: url(#gradient); content: \"#1\"; background: #ffffff80; }");

    [Fact]
    public void AWordThatIsNotAColourIsFoundWithTheNearestName()
    {
        AssertFound("css-unknown-colour", "site.css", "a { color: grren; }", 1,
            "`grren` is not a colour, so browsers skip `color: grren` - the nearest colour name is `green`");
        AssertNotFound("css-unknown-colour", "site.css", "a { color: currentcolor; background-color: transparent; border-left-color: inherit; color: Canvas; }");
    }

    [Fact]
    public void AMissingSemicolonNamesTheLineWithoutIt() =>
        AssertFound("css-missing-semicolon", "site.css", ".box {\n  color: red\n  background: blue;\n}", 2,
            "this line has no ; at its end, so `color` and `background` on the line after are read as one declaration, and browsers skip both");

    [Fact]
    public void ABlockNeverClosedIsFoundOnlyWhenARuleFollowsIt()
    {
        AssertFound("css-block-never-closed", "site.css", ".menu {\n  color: red;\n\n.footer { color: gray; }\n", 1,
            "the { of `.menu` on this line is never closed, so `.footer` on line 4 and every rule after it are read as inside it");
        AssertNotFound("css-block-never-closed", "site.css", ".menu {\n  color: red;\n");
    }

    [Fact]
    public void ABraceThatClosesNothingNamesTheRuleItSpoils() =>
        AssertFound("css-brace-closes-nothing", "site.css", "a { color: red; }\n}\n.after { color: black; }", 2,
            "this } closes nothing, so browsers read it as part of the next rule's selector and skip that rule - `.after` on line 3");

    [Fact]
    public void APropertySetTwiceSaysWhichWins()
    {
        AssertFound("css-property-set-twice", "site.css", ".t { color: red; color: blue; }", 1,
            "`color` is set again on line 1 of this rule, so `color: red` has no effect - `color: blue` wins, as it comes later");
        AssertFound("css-property-set-twice", "site.css", ".t {\n  color: red !important;\n  color: blue;\n}", 3,
            "`color` is set again on line 2 of this rule, so `color: blue` has no effect - `color: red !important` wins, as it is !important");
    }

    [Theory]
    [InlineData(".a { display: block; display: grid; }")]
    [InlineData(".a { height: 100vh; height: 100dvh; }")]
    [InlineData(".a { text-align: left; text-align: start; }")]
    [InlineData(".a { background: red; background: linear-gradient(red, blue); }")]
    public void ASecondValueAnOlderBrowserMayNotKnowIsAFallbackAndIsLeftAlone(string css) =>
        AssertNotFound("css-property-set-twice", "site.css", css);

    [Fact]
    public void ARuleOverriddenLaterIsFoundOnlyInTheSamePlace()
    {
        AssertFound("css-rule-overridden-later", "site.css", ".box { color: red; }\n.box { color: green; }", 1,
            "`.box` sets `color` again on line 2, so `color: red` here has no effect - the later rule wins");
        AssertNotFound("css-rule-overridden-later", "site.css", ".box { color: red; }\n@media (max-width: 600px) { .box { color: green; } }");
    }

    [Fact]
    public void AWidthWiderThanAPhoneIsFoundUnlessSomethingKeepsItNarrower()
    {
        AssertFound("css-wider-than-phone", "site.css", ".panel { width: 600px; }", 1,
            "`width: 600px` is wider than a phone screen 390 pixels across, and no @media rule here changes it, so in a page made for phones - with a viewport meta tag - it cannot fit on such a phone");
        AssertNotFound("css-wider-than-phone", "site.css", ".panel { width: 600px; max-width: 100%; }");
        AssertNotFound("css-wider-than-phone", "site.css", ".panel { width: 600px; }\n@media (max-width: 600px) { .panel { width: auto; } }");
        AssertNotFound("css-wider-than-phone", "site.css", ".panel { width: 390px; }");
    }

    [Fact]
    public void AMinWidthWiderThanAPhoneIsFoundEvenWithAMaxWidthWhichItWinsOver() =>
        Assert.Equal(1, Assert.Single(Found("css-wider-than-phone", "site.css", ".panel { min-width: 500px; max-width: 100%; }")).Line);

    [Fact]
    public void AZIndexOnNothingPositionedIsFound() =>
        AssertFound("css-z-index-unpositioned", "site.css", ".tip { z-index: 5; }", 1,
            "`z-index: 5` does nothing unless the element is positioned - given position: relative, absolute, fixed or sticky - or is a flex or grid item, and no rule in this stylesheet positions `.tip` or lays anything out as flex or grid");

    [Theory]
    [InlineData(".tip { position: relative; }\n.tip:hover { z-index: 5; }")]
    [InlineData(".group > .control { position: relative; }\n.group > .control:focus { z-index: 3; }")]
    [InlineData(".row { display: flex; }\n.cell { z-index: 2; }")]
    [InlineData(".tip { z-index: auto; }")]
    public void AZIndexOnSomethingPositionedOrPerhapsAFlexItemIsLeftAlone(string css) =>
        AssertNotFound("css-z-index-unpositioned", "site.css", css);

    [Fact]
    public void AZIndexFarAboveTheRestNamesTheNextLargest()
    {
        AssertFound("css-z-index-far-above", "site.css", ".a { position: relative; z-index: 2; }\n.b { position: fixed; z-index: 99999; }", 2,
            "`z-index: 99999` is more than ten times every other z-index in this stylesheet - the next largest is 2");
        AssertNotFound("css-z-index-far-above", "site.css", ".a { position: relative; z-index: 200; }\n.b { position: fixed; z-index: 1000; }");
    }

    [Fact]
    public void AnElementMovedFarOffTheScreenIsFound()
    {
        AssertFound("css-moved-off-screen", "site.css", ".hide { position: absolute; left: -9999px; }", 1,
            "`left: -9999px` moves it 9999 pixels to the left, off the screen: no one sees it there, but a screen reader still reads it out");
        AssertNotFound("css-moved-off-screen", "site.css", ".hide { left: -9999px; }");
        AssertNotFound("css-moved-off-screen", "site.css", ".nudge { position: relative; left: -20px; }");
    }

    [Fact]
    public void AFixedHeightThatClipsIsFoundButTheVisuallyHiddenRuleIsNot()
    {
        AssertFound("css-fixed-height-clips", "site.css", ".panel { height: 120px; overflow: hidden; }", 1,
            "`height: 120px` with `overflow: hidden` cuts off anything that needs more than 120px, with no scroll bar to reach it");
        AssertNotFound("css-fixed-height-clips", "site.css", ".sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }");
        AssertNotFound("css-fixed-height-clips", "site.css", ".panel { min-height: 120px; overflow: hidden; }");
    }

    [Fact]
    public void LowContrastIsWorkedOutWithWcagsFormula()
    {
        // #999 on white: (1.05) / (0.3185 + 0.05) = 2.849 to 1, said as 2.84 - never rounded up past a limit.
        AssertFound("css-low-contrast", "site.css", ".faint { color: #999; background-color: #fff; }", 1,
            "`#999` text on `#fff` has a contrast of 2.84 to 1 - WCAG 2.2 asks for 4.5 to 1 for ordinary text, and 3 to 1 even for large text");
        AssertNotFound("css-low-contrast", "site.css", ".ok { color: #333; background-color: white; }");
        AssertNotFound("css-low-contrast", "site.css", ".hero { color: #999; background: #fff url(sky.jpg); }");
        AssertNotFound("css-low-contrast", "site.css", "hr { color: #ddd; background: #ddd; }");
    }

    [Theory]
    [InlineData("#000000", "#ffffff", 21.0)]
    [InlineData("#767676", "#ffffff", 4.54)]
    [InlineData("#777777", "#ffffff", 4.48)]
    public void TheContrastOfTwoColoursIsWcagsRatio(string text, string background, double ratio) =>
        Assert.Equal(ratio, Colours.Contrast(Colours.Opaque(text)!.Value, Colours.Opaque(background)!.Value), 2);

    [Fact]
    public void AnElementNeverClosedSaysWhatEndedIt() =>
        AssertFound("html-never-closed", "index.html", "<div>\n  <span>open\n</div>", 2, "`<span>` here is never closed - `</div>` on line 3 ends it instead");

    [Fact]
    public void AnEndTagThatClosesNothingIsFound() =>
        AssertFound("html-closes-nothing", "index.html", "<p>a</p>\n</span>", 2, "`</span>` closes nothing - no `<span>` is open here - so browsers ignore it");

    [Fact]
    public void AStrayParagraphEndIsSaidToMakeAnEmptyParagraph() =>
        AssertFound("html-closes-nothing", "index.html", "<p>a</p>\n</p>", 2,
            "`</p>` closes nothing - no `<p>` is open here - so browsers put an empty paragraph here, as if `<p></p>` were written");

    [Fact]
    public void ABlockInsideAParagraphIsFoundWhereTheBlockStarts()
    {
        AssertFound("html-block-inside-paragraph", "index.html", "<p>We sell:\n<ul><li>Bread</li></ul>\n</p>", 2,
            "`<ul>` here ends the `<p>` on line 1 - a paragraph cannot hold a `<ul>`, so browsers close the paragraph before it, and the `</p>` on line 3 makes a second, empty paragraph");
        AssertFound("html-block-inside-paragraph", "index.html", "<p>One\n<p>Two</p>\n</p>", 2,
            "`<p>` here ends the `<p>` on line 1 - a paragraph cannot hold another paragraph, so browsers close the paragraph before it, and the `</p>` on line 3 makes a second, empty paragraph");
        AssertNotFound("html-block-inside-paragraph", "index.html", "<p>We sell:</p>\n<ul><li>Bread</li></ul>");
    }

    [Fact]
    public void ASlashOnANonVoidElementIsFoundButNotOnAVoidOneOrInSvg()
    {
        AssertFound("html-slash-does-not-close", "index.html", "<div />\n<p>x</p>", 1,
            "`<div />` is not closed by its / - HTML ignores a / at the end of a start tag that has an end tag, so the `<div>` stays open and takes in what comes after it");
        AssertNotFound("html-slash-does-not-close", "index.html", "<br />\n<img src=\"a.png\" alt=\"A\" />\n<svg><path d=\"M0 0\"/></svg>");
    }

    [Fact]
    public void AnAttributeWrittenTwiceSaysWhichIsKept() =>
        AssertFound("html-attribute-twice", "index.html", "<p class=\"note\" class=\"other\">x</p>", 1,
            "`class` is written twice on this `<p>` - browsers keep the first, `class=\"note\"`, and ignore `class=\"other\"`");

    [Fact]
    public void AnIdUsedTwiceNamesWhereItWasFirstUsed() =>
        AssertFound("html-id-used-twice", "index.html", "<div id=\"main\"></div>\n<div id=\"main\"></div>", 2,
            "the id `main` is already used on line 1 - an id must belong to one element only, and getElementById, a <label for=\"main\"> and a link to #main find only the first");

    [Fact]
    public void ALabelForNothingIsFoundInAWholePageOnly()
    {
        AssertFound("html-label-for-nothing", "index.html", "<html><body>\n<label for=\"agre\">Agree</label>\n<input type=\"checkbox\" id=\"agree\">\n</body></html>", 2,
            "this label is for `agre`, but no element in the page has the id `agre`, so the label is joined to nothing");
        AssertNotFound("html-label-for-nothing", "part.html", "<label for=\"agre\">Agree</label>");
    }

    [Fact]
    public void ALinkInsideALinkIsFound() =>
        AssertFound("html-control-inside-control", "index.html", "<a href=\"a.html\">\n<a href=\"b.html\">b</a>\n</a>", 2,
            "a link inside another link, the one on line 1 - HTML does not allow it, and browsers end the outer link where this one starts");

    [Fact]
    public void ALinkAfterOneWrittenWithASlashIsLeftToTheSlashsOwnFinding() =>
        AssertNotFound("html-control-inside-control", "index.html", "<a href=\"a.html\"/>\n<a href=\"b.html\"/>");

    [Fact]
    public void AListItemOutsideAListIsFound()
    {
        AssertFound("html-list-item-outside-list", "index.html", "<div>\n<li>stray</li>\n</div>", 2,
            "this list item is inside a `<div>`, not a `<ul>` or an `<ol>`, so it is part of no list - and screen readers are not told it is an item of one");
        AssertNotFound("html-list-item-outside-list", "index.html", "<ol><li>a</li></ol>\n<menu><li>b</li></menu>");
    }

    [Fact]
    public void AHeadingLevelSkippedIsFound()
    {
        AssertFound("html-heading-level-skipped", "index.html", "<h1>Shop</h1>\n<h3>Today</h3>", 2,
            "this `<h3>` comes after an `<h1>`, with no `<h2>` between them, so a level of headings is skipped");
        AssertNotFound("html-heading-level-skipped", "index.html", "<h1>a</h1><h2>b</h2><h3>c</h3><h2>d</h2>");
    }

    [Fact]
    public void AnImageWithNoAltIsFoundButAnEmptyAltIsNot()
    {
        AssertFound("html-image-without-alt", "index.html", "<img src=\"logo.png\">", 1, "this image has no alt text, so a screen reader cannot say what it shows");
        AssertNotFound("html-image-without-alt", "index.html", "<img src=\"line.png\" alt=\"\">\n<img src=\"a.png\" aria-label=\"A\">");
    }

    [Fact]
    public void APagesScriptIsSaidToBeAbleToChangeWhatTheCheckSays() =>
        AssertFound("html-image-without-alt", "index.html", "<script src=\"app.js\"></script>\n<img src=\"logo.png\">", 2,
            "this image has no alt text, so a screen reader cannot say what it shows - unless a script gives it some");

    [Fact]
    public void AControlWithNoLabelIsFoundAndAPlaceholderIsSaidNotToBeOne()
    {
        AssertFound("html-control-without-label", "index.html", "<input type=\"checkbox\">", 1, "this checkbox has no label, so a screen reader cannot say what it is for");
        AssertFound("html-control-without-label", "index.html", "<input placeholder=\"Your name\">", 1,
            "this text box has no label, only a placeholder - which goes from the screen as soon as something is typed, leaving nothing there to say what it is for");
        AssertNotFound("html-control-without-label", "index.html",
            "<label>Name <input></label>\n<label for=\"e\">Email</label><input id=\"e\">\n<input aria-label=\"Search\">\n<input type=\"hidden\">\n<input type=\"submit\">");
    }

    [Fact]
    public void AButtonOrALinkWithNothingToSayIsFound()
    {
        AssertFound("html-button-without-text", "index.html", "<button><img src=\"x.svg\"></button>", 1,
            "this button has no text, so a screen reader can say only that it is a button, not what it does");
        AssertFound("html-link-without-text", "index.html", "<a href=\"#top\"></a>", 1, "this link has no text, so a screen reader cannot say where it goes");
        AssertNotFound("html-button-without-text", "index.html", "<button><img src=\"x.svg\" alt=\"Close\"></button>\n<button>&nbsp;Save</button>\n<button aria-label=\"Menu\"></button>");
        AssertNotFound("html-link-without-text", "index.html", "<a href=\"a.html\"><svg><title>Home</title></svg></a>\n<a name=\"anchor\"></a>");
    }

    [Fact]
    public void AWholePageMissingItsDoctypeLanguageTitleAndViewportHasEachFound()
    {
        const string page = "<html>\n<head>\n</head>\n<body></body>\n</html>";

        Assert.Equal(1, Assert.Single(Found("html-no-doctype", "index.html", page)).Line);
        Assert.Equal(1, Assert.Single(Found("html-no-language", "index.html", page)).Line);
        Assert.Equal(2, Assert.Single(Found("html-no-title", "index.html", page)).Line);
        Assert.Equal(2, Assert.Single(Found("html-no-viewport", "index.html", page)).Line);
    }

    [Theory]
    [InlineData("html-no-doctype")]
    [InlineData("html-no-language")]
    [InlineData("html-no-title")]
    [InlineData("html-no-viewport")]
    public void APartOfAPageHasNoWholePageFindings(string checkId) =>
        AssertNotFound(checkId, "header.html", "<nav><a href=\"index.html\">Home</a></nav>");
}
