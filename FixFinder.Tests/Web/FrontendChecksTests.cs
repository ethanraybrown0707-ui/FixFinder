using System.Reflection;
using System.Text.RegularExpressions;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Logic;
using FixFinder.Core.PreciseFixes.Intake;
using FixFinder.Core.PreciseFixes.Rules;
using FixFinder.Core.Web;

namespace FixFinder.Tests;

/// <summary>
/// Every check of a page, a stylesheet or an app's components is known as one wherever Axiom says what found a finding, files a
/// rule under a kind of mistake, or sends a reader to documentation. The checks are found here without any list of them - every
/// WebPattern, every logic check that reads a kind of file Axiom only reads, and every check id a class of FixFinder.Core.Web
/// names - so the next framework's checks fail these tests until FrontendChecks has a family for them.
/// </summary>
public class FrontendChecksTests
{
    /// <summary>What a check's id looks like - words joined by hyphens - and a constant naming a setting, a folder or a sentence does not.</summary>
    private static readonly Regex CheckIdShape = new("^[a-z]+(-[a-z0-9]+)+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Every check of a page, a stylesheet or an app's components, found without a list of them: each logic check that is a
    /// WebPattern, or that reads a file of a language Axiom only reads - a page, a stylesheet, a component - and each check id a
    /// class of FixFinder.Core.Web names in a constant.
    /// </summary>
    private static List<string> EveryFrontendCheck()
    {
        var onlyRead = CodeLanguage.All.Where(language => language.IsOnlyRead).SelectMany(language => language.Extensions).ToList();
        var logicChecks = LogicPatterns.All.Where(check => check is WebPattern || check.Extensions.Overlaps(onlyRead)).Select(check => check.Id);
        var namedInWeb = typeof(SiteChecks).Assembly.GetTypes()
            .Where(type => type.Namespace is "FixFinder.Core.Web" || type.Namespace?.StartsWith("FixFinder.Core.Web.", StringComparison.Ordinal) == true)
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .Where(value => CheckIdShape.IsMatch(value));

        return [.. logicChecks.Concat(namedInWeb).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static Finding Found(string ruleId, string file = @"C:\work\index.html") => new()
    {
        Kind = FindingKind.Logic, Severity = Severity.Warning, Confidence = Confidence.Certain, File = file, Line = 1,
        Title = "t", Explanation = "e", WhyItMatters = "w", SuggestedFix = "f", CorrectedExample = "", RuleId = ruleId,
    };

    [Fact]
    public void TheFrontendChecksAreFoundEachWayAndNoOtherCheckIs()
    {
        var every = EveryFrontendCheck();

        // A WebPattern that reads only TypeScript, which is not a kind of file Axiom only reads.
        Assert.Contains("angular-file-not-there", every);
        Assert.Contains("tailwind-classes-clash", every);
        // Named by the classes of FixFinder.Core.Web, which read a site's or an app's files together.
        Assert.Contains(SiteNavigation.Orphaned, every);
        Assert.Contains(ComponentChecks.ImportsInACircle, every);
        // JavaScript's own checks read a JSX file's JavaScript, and are not a page's.
        Assert.DoesNotContain("logic-js-loose-equality", every);
    }

    /// <summary>A precise fix's evidence and the report's JSON say each one's finding was found by a check of the page, never by "another of Axiom's checks".</summary>
    [Fact]
    public void EveryFrontendChecksFindingIsSaidToBeFoundByACheckOfThePage()
    {
        var saidOtherwise = EveryFrontendCheck().Where(id => FixIntake.SourceOf(Found(id)) != FindingSource.Frontend).ToList();

        Assert.Empty(saidOtherwise);
    }

    /// <summary>axiom --fix-rules counts each one under Frontend, whatever other words its name holds - class, import, value.</summary>
    [Fact]
    public void EveryFrontendCheckIsCountedAsFrontend()
    {
        var every = EveryFrontendCheck();
        var countedOtherwise = every.Where(id => FixRuleRegistry.CategoryOf(id) != FixRuleCategory.Frontend).ToList();

        Assert.Empty(countedOtherwise);
        // The catalogue's Frontend rules are those of its logic checks that are frontend checks, and nothing else.
        Assert.Equal(LogicPatterns.All.Count(check => every.Contains(check.Id)),
            FixRuleRegistry.Catalogue.Count(entry => entry.Metadata.Category == FixRuleCategory.Frontend));
    }

    /// <summary>The families hold every frontend check, each in one family, and nothing that is not one.</summary>
    [Fact]
    public void TheFamiliesHoldEveryFrontendCheckOnce()
    {
        var inMoreThanOne = FrontendChecks.Families.SelectMany(family => family.Ids.Select(id => (Id: id, family.About)))
            .GroupBy(each => each.Id, StringComparer.Ordinal).Where(same => same.Count() > 1)
            .Select(same => $"{same.Key} is in {string.Join(" and in ", same.Select(each => each.About))}").ToList();

        Assert.Empty(inMoreThanOne);
        Assert.Equal(EveryFrontendCheck(), FrontendChecks.Families.SelectMany(family => family.Ids).Order(StringComparer.Ordinal).ToList());
        Assert.All(FrontendChecks.Families, family => Assert.NotEmpty(family.Ids));
    }

    /// <summary>
    /// A framework's own check is sent to no documentation, in a page, a JSX file or a Vue component alike: MDN documents the
    /// HTML, CSS and JavaScript around it, not the framework.
    /// </summary>
    [Theory]
    [InlineData(@"C:\work\index.html")]
    [InlineData(@"C:\work\App.jsx")]
    [InlineData(@"C:\work\Card.vue")]
    public void AFrameworksOwnCheckIsSentToNoDocumentation(string file)
    {
        var frameworksOwn = FrontendChecks.Families.Where(family => family.IsFrameworksOwn).SelectMany(family => family.Ids).ToList();
        var sentSomewhere = frameworksOwn.Where(id => Documentation.For(Found(id, file)) is not null).ToList();

        Assert.Contains("tailwind-classes-clash", frameworksOwn);
        Assert.Contains(ComponentChecks.ImportsInACircle, frameworksOwn);
        Assert.Empty(sentSomewhere);
    }

    /// <summary>A check of the HTML, CSS or pages MDN documents is no framework's own, and is sent there - a Vue template's HTML check too.</summary>
    [Theory]
    [InlineData("html-image-without-alt", @"C:\work\Card.vue")]
    [InlineData("css-unknown-property", @"C:\work\site.css")]
    [InlineData("web-class-unused", @"C:\work\index.html")]
    [InlineData("web-page-orphaned", @"C:\work\index.html")]
    [InlineData("web-wider-than-screen", @"C:\work\index.html")]
    public void ACheckOfTheHtmlCssOrPagesIsSentToMdn(string ruleId, string file) =>
        Assert.Equal("MDN Web Docs", Documentation.For(Found(ruleId, file))?.SiteName);
}
