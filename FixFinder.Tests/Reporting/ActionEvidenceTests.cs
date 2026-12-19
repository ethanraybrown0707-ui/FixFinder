using FixFinder.Core.Checking;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// The sources behind an action, as its page lists them: the rules of Axiom's that found its findings, the documentation
/// each finding points to, and what Search online found - each once, grouped by kind, Axiom's own first; and what kind of
/// source a page is, by its host.
/// </summary>
public class ActionEvidenceTests
{
    private static Finding FoundByRule(string rule, int line) => new()
    {
        Kind = FindingKind.Logic,
        Severity = Severity.Warning,
        Confidence = Confidence.Likely,
        File = "marks.py",
        Line = line,
        Title = $"{rule} on line {line}",
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = rule,
        CameFrom = FixOrigin.OwnRule(rule),
    };

    private static FixCandidate PageFound(string sourceName, string title, string url, bool official = false) => new()
    {
        SourceName = sourceName,
        Id = url,
        Title = title,
        Url = url,
        IsOfficialDocumentation = official,
    };

    [Theory]
    [InlineData("https://docs.python.org/3/library/exceptions.html#ZeroDivisionError", EvidenceKind.OfficialDocumentation)]
    [InlineData("https://learn.microsoft.com/en-us/dotnet/api/system.dividebyzeroexception", EvidenceKind.OfficialDocumentation)]
    [InlineData("https://docs.oracle.com/en/java/javase/25/docs/api/java.base/java/lang/ArithmeticException.html", EvidenceKind.OfficialDocumentation)]
    [InlineData("https://pkg.go.dev/errors", EvidenceKind.OfficialDocumentation)]
    [InlineData("https://github.com/owner/repository/issues/12", EvidenceKind.GitHub)]
    [InlineData("https://api.github.com/repos/owner/repository/issues/12", EvidenceKind.GitHub)]
    [InlineData("https://stackoverflow.com/questions/12/division-by-zero", EvidenceKind.StackOverflow)]
    [InlineData("https://api.stackexchange.com/2.3/search", EvidenceKind.StackOverflow)]
    [InlineData("https://developer.mozilla.org/en-US/search?q=TypeError", EvidenceKind.Reference)]
    [InlineData("https://en.cppreference.com/w/index.php?search=vector", EvidenceKind.Reference)]
    [InlineData("not a page at all", EvidenceKind.Reference)]
    public void APageIsTheKindOfSourceItsHostSays(string url, EvidenceKind expectedKind) =>
        Assert.Equal(expectedKind, ActionEvidence.KindOf(url));

    /// <summary>A host that only ends like an official one is not taken for it: docs.python.org.example.com is somebody else's.</summary>
    [Fact]
    public void AHostThatOnlyEndsLikeAnOfficialOneIsNotOfficial() =>
        Assert.Equal(EvidenceKind.Reference, ActionEvidence.KindOf("https://docs.python.org.example.com/3/library/exceptions.html"));

    /// <summary>
    /// Two divisions by zero are one action: the rule that found both is named once, and so is the documentation search both
    /// point to; then what Search online found - the official page first, as official documentation comes before GitHub.
    /// </summary>
    [Fact]
    public void EachSourceIsNamedOnceAxiomsOwnFirstThenDocumentationThenWhatWasFoundOnline()
    {
        var findings = new[] { FoundByRule("analysis-division-by-zero", 4), FoundByRule("analysis-division-by-zero", 9) };
        var action = Assert.Single(RecommendedActions.Of(findings));
        var reading = findings[0].FurtherReading;
        Assert.NotNull(reading);

        var foundOnline = new[]
        {
            PageFound("GitHub", "Average of an empty list divides by zero", "https://github.com/owner/repository/issues/12"),
            PageFound("Python documentation", "ZeroDivisionError", "https://docs.python.org/3/library/exceptions.html#ZeroDivisionError", official: true),
            PageFound("GitHub", "Average of an empty list divides by zero", "https://github.com/owner/repository/issues/12"),
        };

        var sources = ActionEvidence.Of(action, foundOnline);

        Assert.Equal(
            [EvidenceKind.Axiom, EvidenceKind.OfficialDocumentation, EvidenceKind.OfficialDocumentation, EvidenceKind.GitHub],
            sources.Select(source => source.Kind));
        Assert.Equal("Axiom's rule analysis-division-by-zero", sources[0].Name);
        Assert.Null(sources[0].Url);
        Assert.Contains(sources, source => source.Url == reading.Url && source.Name == $"A search of {reading.SiteName} for {reading.Term}");
        Assert.Contains(sources, source => source.Name == "Python documentation: ZeroDivisionError");
        Assert.Equal("https://github.com/owner/repository/issues/12", sources[^1].Url);
    }

    /// <summary>A page Search online marked as official documentation is counted as that, whatever its host.</summary>
    [Fact]
    public void APageSearchOnlineMarkedOfficialIsOfficialDocumentation()
    {
        var action = Assert.Single(RecommendedActions.Of([FoundByRule("analysis-division-by-zero", 4)]));

        var sources = ActionEvidence.Of(action, [PageFound("Java SE documentation", "ArithmeticException", "https://example.org/ArithmeticException.html", official: true)]);

        Assert.Contains(sources, source => source.Kind == EvidenceKind.OfficialDocumentation && source.Url == "https://example.org/ArithmeticException.html");
    }

    [Fact]
    public void NothingFoundOnlineLeavesAxiomsOwnRuleAndTheDocumentation()
    {
        var finding = FoundByRule("analysis-division-by-zero", 4);
        var action = Assert.Single(RecommendedActions.Of([finding]));

        var sources = ActionEvidence.Of(action, []);

        Assert.Equal(finding.FurtherReading is null ? 1 : 2, sources.Count);
        Assert.Equal(EvidenceKind.Axiom, sources[0].Kind);
    }

    [Theory]
    [InlineData(EvidenceKind.Axiom, "Axiom's own checks")]
    [InlineData(EvidenceKind.OfficialDocumentation, "Official documentation")]
    [InlineData(EvidenceKind.Reference, "Other references")]
    [InlineData(EvidenceKind.GitHub, "GitHub")]
    [InlineData(EvidenceKind.StackOverflow, "Stack Overflow")]
    public void EachKindIsNamedAsTheActionsPageGroupsIt(EvidenceKind kind, string expectedName) =>
        Assert.Equal(expectedName, ActionEvidence.Said(kind));
}
