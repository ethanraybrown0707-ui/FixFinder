using System.Reflection;
using System.Text.RegularExpressions;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.PreciseFixes.Intake;
using FixFinder.Core.PreciseFixes.Rules;
using FixFinder.Core.Web;

namespace FixFinder.Tests;

/// <summary>
/// Every check of a page, a stylesheet or an app's components is known as one wherever Axiom says what found a finding, files a
/// rule under a kind of mistake, or sends a reader to documentation. The checks are found here without any list of them - every
/// WebPattern, every logic check that reads a kind of file Axiom only reads, and every check id a class of FixFinder.Core.Web
/// names - so the next framework's checks fail these tests until FrontendChecks has a family for them; and what the classes of
/// FixFinder.Core.Web say found their findings is found the same way, so a new one fails them until a family says it.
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
        var namedInWeb = ConstantsOfFixFinderCoreWeb().Select(constant => constant.Value).Where(value => CheckIdShape.IsMatch(value));

        return [.. logicChecks.Concat(namedInWeb).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Everything the classes of FixFinder.Core.Web keep as what their findings say found them - a constant named FoundBy, or
    /// beginning with it - found without a list of them.
    /// </summary>
    private static List<string> EveryFoundByOfFixFinderCoreWeb() =>
        [.. ConstantsOfFixFinderCoreWeb().Where(constant => constant.Name.StartsWith("FoundBy", StringComparison.Ordinal))
            .Select(constant => constant.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>Every text constant of the classes of FixFinder.Core.Web and of the namespaces in it, public or not, with its name.</summary>
    private static IEnumerable<(string Name, string Value)> ConstantsOfFixFinderCoreWeb() =>
        typeof(SiteChecks).Assembly.GetTypes()
            .Where(type => type.Namespace is "FixFinder.Core.Web" || type.Namespace?.StartsWith("FixFinder.Core.Web.", StringComparison.Ordinal) == true)
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (field.Name, (string)field.GetRawConstantValue()!));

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

    /// <summary>
    /// A family of checks that are not logic checks - which read a site's or an app's files together, or draw the page - says
    /// what found their findings, and a family of logic checks says nothing, as its findings name no more than the check.
    /// </summary>
    [Fact]
    public void AFamilyOfChecksThatAreNotLogicChecksSaysWhatFoundTheirFindings()
    {
        var logicChecks = LogicPatterns.All.Select(check => check.Id).ToHashSet(StringComparer.Ordinal);
        var saidWrongly = FrontendChecks.Families
            .Where(family => family.Ids.All(logicChecks.Contains) == (family.FoundBy is not null))
            .Select(family => family.FoundBy is null
                ? $"{family.About}: its checks are not logic checks, and it says nothing found their findings"
                : $"{family.About}: its checks are logic checks, and it says \"{family.FoundBy}\" found their findings")
            .ToList();

        Assert.Empty(saidWrongly);
    }

    /// <summary>
    /// Every class of FixFinder.Core.Web that keeps what its findings say found them has that said by a family - so a new one
    /// fails here until a family says it - and no family says what no class's findings say.
    /// </summary>
    [Fact]
    public void WhatEveryClassOfFixFinderCoreWebSaysFoundItsFindingsIsAFamilys()
    {
        var everyFoundBy = EveryFoundByOfFixFinderCoreWeb();

        Assert.Contains(SiteNavigation.FoundBy, everyFoundBy);
        Assert.Equal(everyFoundBy, FrontendChecks.Families.Select(family => family.FoundBy).OfType<string>().Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// What found a finding by reading a site's or an app's files together, or by drawing the page, is said beside it as it is,
    /// and never as values followed through the code, which these do not follow.
    /// </summary>
    [Fact]
    public void WhatEveryClassOfFixFinderCoreWebSaysFoundItsFindingsIsSaidAsItIs()
    {
        var saidOtherwise = new List<string>();
        foreach (var foundBy in EveryFoundByOfFixFinderCoreWeb())
        {
            var finding = Found("") with { FoundBy = foundBy };
            var source = Evidence.Source(finding);
            var behind = Evidence.For(finding);
            if (source is not ("files read together" or "page drawn and measured") || behind != $"{char.ToUpperInvariant(foundBy[0])}{foundBy[1..]} showed it.")
                saidOtherwise.Add($"\"{foundBy}\" is said as \"{source}\": {behind}");
        }

        Assert.Empty(saidOtherwise);
    }

    /// <summary>
    /// The findings a site's pages, its links and an app's components read together really make say what their family says
    /// found them, and are said to come from the files read together.
    /// </summary>
    [Fact]
    public void TheFindingsOfFilesReadTogetherSayWhatTheirFamilySaysFoundThem()
    {
        using var temp = new TempFolder();
        string Save(string name, string content)
        {
            var path = Path.Combine(temp.Path, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content.ReplaceLineEndings("\n"));
            return path;
        }

        var page = Save("site/index.html", "<title>Home</title>\n<link rel=\"stylesheet\" href=\"css/missing.css\">\n<a href=\"about.html\">About</a>\n");
        Save("site/about.html", "<title>About</title>\n<a href=\"index.html\">Home</a>\n");
        Save("site/old.html", "<title>Old</title>\n<a href=\"index.html\">Home</a>\n");
        var app = SourceFile.Read(Save("app/src/App.jsx", "import { Header } from \"./Header\";\n\nexport const title = \"Marks\";\n\nexport default function App() {\n  return <Header />;\n}\n"))!;
        var header = SourceFile.Read(Save("app/src/Header.jsx", "import { title } from \"./App\";\n\nexport function Header() {\n  return <h1>{title}</h1>;\n}\n"))!;

        var found = SiteChecks.Check([page]).Concat(SiteNavigation.Check(page).Findings).Concat(ComponentChecks.Check([app, header])).ToList();

        Assert.Contains(found, finding => finding.CheckId == SiteChecks.MissingFile);
        Assert.Contains(found, finding => finding.CheckId == SiteNavigation.Orphaned);
        Assert.Contains(found, finding => finding.CheckId == ComponentChecks.ImportsInACircle);
        Assert.All(found, finding =>
        {
            var family = Assert.Single(FrontendChecks.Families, family => family.Ids.Contains(finding.CheckId));
            Assert.Equal(family.FoundBy, finding.FoundBy);
            Assert.Equal("files read together", Evidence.Source(FindingFactory.FromAnalysis(finding)));
        });
    }
}
