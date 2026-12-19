using FixFinder.Core.Web;

namespace FixFinder.Tests;

/// <summary>
/// A page and a stylesheet read as a browser reads them: which tag ends an element, as the HTML standard says - an end tag
/// that may be left out, an element ended by one around it, an end tag that closes nothing - and what a stylesheet's braces,
/// at-rules, nested rules and addresses are, as CSS Syntax Level 3 says.
/// </summary>
public class WebReaderTests
{
    private static HtmlPage Page(string html) => HtmlPage.Read(html.ReplaceLineEndings("\n").Split('\n'));

    [Fact]
    public void AnEndTagHtmlLetsBeLeftOutIsNotMissed()
    {
        var page = Page("""
            <ul>
              <li>Bread
              <li>Milk
            </ul>
            <p>One
            <p>Two
            <table><tr><td>a<td>b</table>
            """);

        Assert.Empty(page.NeverClosedElements);
        Assert.Empty(page.EndTagsClosingNothing);
        Assert.Equal(2, page.ElementsNamed("li").Count(item => item.Parent?.Name == "ul"));
        Assert.Equal(2, page.ElementsNamed("p").Count());
    }

    [Fact]
    public void AnElementEndedByTheEndTagOfOneAroundItIsNeverClosedAndSaysWhatEndedIt()
    {
        var page = Page("""
            <div>
              <span>open
            </div>
            """);

        var missing = Assert.Single(page.NeverClosedElements);
        Assert.Equal(("span", 2, "</div>", 3), (missing.Element.Name, missing.Element.Line, missing.EndedBy, missing.EndedOnLine));
    }

    [Fact]
    public void AnElementOpenAtTheEndOfTheFileRunsToItsEnd()
    {
        var missing = Assert.Single(Page("<section>\n<h2>Title</h2>\n").NeverClosedElements);

        Assert.Equal(("section", (string?)null), (missing.Element.Name, missing.EndedBy));
    }

    [Fact]
    public void AnEndTagWithNothingOfItsNameOpenClosesNothing()
    {
        var page = Page("<p>Hi <span>there</span></span></p>\n</div>");

        Assert.Equal(["span 1", "div 2"], page.EndTagsClosingNothing.Select(stray => $"{stray.Name} {stray.Line}"));
    }

    [Fact]
    public void ABlockInsideAParagraphEndsItAndTheEndTagWrittenForItMakesAnEmptyOne()
    {
        var page = Page("<p>We sell:\n<ul><li>Bread</li></ul>\n</p>");

        var ended = Assert.Single(page.ParagraphsEndedByABlock);
        Assert.Equal(("ul", 2, 1, 3), (ended.Block, ended.BlockLine, ended.Paragraph.Line, ended.EndTagLine));
        Assert.Empty(page.EndTagsClosingNothing);
    }

    [Fact]
    public void AnEndTagWrittenForTheOuterOfTwoParagraphsIsKnownForItsOwn()
    {
        var page = Page("<p>Intro\n<div><p>inner</p></div>\n</p>");

        var ended = Assert.Single(page.ParagraphsEndedByABlock);
        Assert.Equal(("div", 2, 1, 3), (ended.Block, ended.BlockLine, ended.Paragraph.Line, ended.EndTagLine));
    }

    [Fact]
    public void AParagraphWhoseParentHasClosedHasNoEndTagWrittenForItAfter()
    {
        var page = Page("<section><p>Intro\n<div>a</div></section>\n</p>");

        Assert.Empty(page.ParagraphsEndedByABlock);
        Assert.Equal(["p 3"], page.EndTagsClosingNothing.Select(stray => $"{stray.Name} {stray.Line}"));
    }

    [Fact]
    public void AParagraphABlockEndsWithNoEndTagWrittenForItIsAsHtmlAllows()
    {
        Assert.Empty(Page("<p>Intro\n<div>a</div>").ParagraphsEndedByABlock);
        Assert.Empty(Page("<p>One\n<p>Two</p>").ParagraphsEndedByABlock);
    }

    [Fact]
    public void InQuirksModeATableStaysInsideTheParagraphItIsWrittenIn()
    {
        const string paragraphHoldingATable = "<p>Marks\n<table><tr><td>70</td></tr></table>\n</p>";

        Assert.Empty(Page(paragraphHoldingATable).ParagraphsEndedByABlock);
        Assert.Single(Page("<!DOCTYPE html>\n" + paragraphHoldingATable).ParagraphsEndedByABlock);
    }

    [Fact]
    public void ASlashClosesOnlyAVoidElementOrOneInsideSvg()
    {
        var page = Page("""
            <br/>
            <svg><circle r="4"/></svg>
            <div/>
            <p>after</p>
            """);

        var div = Assert.Single(page.ElementsNamed("div"));
        Assert.True(div.WrittenSelfClosing);
        Assert.Contains(page.ElementsNamed("p").Single().Ancestors(), above => above == div);
        Assert.DoesNotContain(page.NeverClosedElements, missing => missing.Element.Name is "br" or "circle");
    }

    [Fact]
    public void WhatIsInsideAScriptOrAStyleIsNotReadAsTags()
    {
        var page = Page("""
            <script>if (a < b) document.write("<div>");</script>
            <style>p > a { color: red; }</style>
            """);

        Assert.Empty(page.ElementsNamed("div"));
        Assert.Empty(page.NeverClosedElements);
        Assert.Equal("p > a { color: red; }", Assert.Single(page.StyleSheets).Css);
    }

    [Fact]
    public void AnAttributesCharacterReferencesAreReadAsTheCharactersTheyStandFor()
    {
        var link = Assert.Single(Page("""<a href="git-web&#x2d;&#x2d;browse.html">x &amp; y</a>""").ElementsNamed("a"));

        Assert.Equal("git-web--browse.html", link.Attribute("href"));
        Assert.Equal("x & y", link.Text);
    }

    [Fact]
    public void OfAnAttributeWrittenTwiceTheFirstIsTheOneKept()
    {
        var paragraph = Assert.Single(Page("""<p class="note" CLASS="other">x</p>""").ElementsNamed("p"));

        Assert.Equal("note", paragraph.Attribute("class"));
        Assert.Equal(2, paragraph.Attributes.Count(attribute => attribute.Name == "class"));
    }

    [Theory]
    [InlineData("<!DOCTYPE html>\n<html><head></head><body></body></html>", true, 1)]
    [InlineData("<html><body></body></html>", true, null)]
    [InlineData("<div>a part of a page</div>", false, null)]
    public void AWholePageIsOneWithAnHtmlHeadOrBodyTag(string html, bool whole, int? doctypeLine)
    {
        var page = Page(html);

        Assert.Equal((whole, doctypeLine), (page.IsWholePage, page.DoctypeLine));
    }

    [Fact]
    public void AStylesheetsCommentsAndQuotedTextHideTheirBraces()
    {
        var sheet = StyleSheet.Read("""
            /* a { } */
            a::before { content: "}"; color: red; }
            p { color: blue; }
            """);

        Assert.Equal(["a::before 2", "p 3"], sheet.Rules.Select(rule => $"{rule.Selector} {rule.Line}"));
        Assert.Empty(sheet.StrayCloseBraces);
        Assert.Empty(sheet.UnclosedBlocks);
    }

    [Fact]
    public void AStrayBraceSpoilsTheRuleAfterIt()
    {
        var sheet = StyleSheet.Read("a { color: red; }\n}\n.after { color: black; }\n");

        var stray = Assert.Single(sheet.StrayCloseBraces);
        Assert.Equal((2, ".after"), (stray.Line, stray.Spoiled?.Selector));
        Assert.True(stray.Spoiled!.DroppedForStrayBrace);
    }

    [Fact]
    public void ABlockNeverClosedTakesInTheRulesAfterIt()
    {
        var sheet = StyleSheet.Read("@media (max-width: 600px) {\n  .box { width: 100%; }\n.open { color: red; }\n");

        var unclosed = Assert.Single(sheet.UnclosedBlocks);
        Assert.Equal(("@media (max-width: 600px)", 1, ".box"), (unclosed.Opener, unclosed.Line, unclosed.FirstInside?.Selector));
        Assert.All(sheet.Rules, rule => Assert.True(rule.IsInMedia));
    }

    [Fact]
    public void ANestedMediaRulesDeclarationsAreForTheRuleItIsIn()
    {
        var sheet = StyleSheet.Read(".viewer{--filter: none;@media (forced-colors:active){--filter: invert(100%)}&.copyAll{cursor:wait}}");

        Assert.Empty(sheet.UnclosedBlocks);
        Assert.Equal([".viewer ", ".viewer @media (forced-colors:active)", "&.copyAll "],
            sheet.Rules.Select(rule => $"{rule.Selector} {string.Join(" ", rule.Inside)}"));
    }

    [Fact]
    public void ADeclarationsPropertyValueAndImportanceAreRead()
    {
        var rule = Assert.Single(StyleSheet.Read("a {\n  Color : Red !important;\n  colour red;\n}").Rules);

        Assert.Equal(["color=Red! line 2", "colour red=(no colon) line 3"],
            rule.Declarations.Select(declaration => declaration.HasColon
                ? $"{declaration.Property}={declaration.Value}{(declaration.Important ? "!" : "")} line {declaration.Line}"
                : $"{declaration.Property}=(no colon) line {declaration.Line}"));
    }

    [Fact]
    public void AFontsFilesAreAlternativesAndAnImportIsNot()
    {
        var sheet = StyleSheet.Read("""
            @import url("base.css");
            @font-face { font-family: Body; src: url(body.woff2) format("woff2"), url(body.woff) format("woff"); }
            .logo { background-image: url('logo.png'); }
            """);

        Assert.Equal(["base.css 1 -", "body.woff2 2 group", "body.woff 2 group", "logo.png 3 -"],
            sheet.References.Select(reference => $"{reference.Address} {reference.Line} {(reference.Alternatives is null ? "-" : "group")}"));
        Assert.Equal(CssRuleKind.Descriptors, sheet.Rules.Single(rule => rule.Selector.StartsWith("@font-face", StringComparison.Ordinal)).Kind);
    }

    [Fact]
    public void AStyleAttributeIsReadAsTheRuleOfTheElementItIsOn()
    {
        var rule = Assert.Single(StyleSheet.ReadDeclarations("width: 100; color: grren", 7, "<p>").Rules);

        Assert.Equal(("<p>", 7), (rule.Selector, rule.Line));
        Assert.Equal(["width", "color"], rule.Declarations.Select(declaration => declaration.Property));
    }

    [Fact]
    public void AKeyframesStepsAreNotRulesForElements()
    {
        var sheet = StyleSheet.Read("@keyframes spin { from { transform: rotate(0deg); } to { transform: rotate(360deg); } }");

        Assert.All(sheet.Rules, rule => Assert.Equal(CssRuleKind.Keyframe, rule.Kind));
        Assert.Equal(["from", "to"], sheet.Rules.Select(rule => rule.Selector));
    }
}
