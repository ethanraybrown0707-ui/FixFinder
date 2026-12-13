using FixFinder.Core.Sources;

namespace FixFinder.Core.Reporting;

/// <summary>The kinds of source an action's evidence comes from, as the action's page groups them.</summary>
public enum EvidenceKind
{
    /// <summary>One of Axiom's own rules, or the language's own suggestion in its error.</summary>
    Axiom,

    /// <summary>
    /// The documentation the makers of the language publish: docs.python.org, Microsoft Learn, docs.oracle.com, go.dev - and for
    /// the web, the standards themselves and those who write them: the W3C (HTML, CSS, WCAG, ARIA), the WHATWG's HTML standard,
    /// the CSS Working Group's drafts, react.dev, sass-lang.com, nodejs.org and typescriptlang.org.
    /// </summary>
    OfficialDocumentation,

    /// <summary>A reference others publish about the language: MDN Web Docs, cppreference.</summary>
    Reference,

    GitHub,

    StackOverflow,
}

/// <summary>One source behind an action: what it is, and where to read it when it is a page.</summary>
public sealed record EvidenceSource(EvidenceKind Kind, string Name, string? Url);

/// <summary>
/// Where an action's fixes and explanations come from: the rules of Axiom's that found its findings and wrote their fixes,
/// the documentation each finding points to, and the pages Search online found for them in this session - each once.
/// </summary>
public static class ActionEvidence
{
    /// <summary>The hosts of the documentation the makers of a language publish.</summary>
    private static readonly HashSet<string> OfficialHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "docs.python.org", "learn.microsoft.com", "docs.oracle.com", "pkg.go.dev", "go.dev",
        "www.w3.org", "w3.org", "html.spec.whatwg.org", "whatwg.org", "drafts.csswg.org", "react.dev", "sass-lang.com", "nodejs.org",
        "www.typescriptlang.org", "typescriptlang.org",
    };

    /// <summary>
    /// The sources behind an action, Axiom's own first, then documentation, then what was found online; each source once.
    /// </summary>
    /// <param name="foundOnline">The pages Search online found for the action's findings, when it was pressed for any of them.</param>
    public static IReadOnlyList<EvidenceSource> Of(RecommendedAction action, IReadOnlyList<FixCandidate> foundOnline)
    {
        var sources = new List<EvidenceSource>();

        foreach (var issue in action.Issues)
        {
            if (issue.CameFrom is { } origin)
            {
                sources.Add(origin.HasLink
                    ? new EvidenceSource(KindOf(origin.Url!), $"{origin.SourceName}: {origin.Title}", origin.Url)
                    : new EvidenceSource(EvidenceKind.Axiom, origin.Describe, null));
            }

            if (issue.FurtherReading is { } reading)
                sources.Add(new EvidenceSource(KindOf(reading.Url), $"A search of {reading.SiteName} for {reading.Term}", reading.Url));
        }

        foreach (var page in foundOnline)
            sources.Add(new EvidenceSource(page.IsOfficialDocumentation ? EvidenceKind.OfficialDocumentation : KindOf(page.Url), $"{page.SourceName}: {page.Title}", page.Url));

        return [.. sources
            .DistinctBy(source => (source.Kind, source.Url ?? source.Name))
            .OrderBy(source => source.Kind)];
    }

    /// <summary>What kind of source a page is, by its host.</summary>
    public static EvidenceKind KindOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return EvidenceKind.Reference;

        var host = uri.Host;
        if (OfficialHosts.Contains(host)) return EvidenceKind.OfficialDocumentation;
        if (host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase))
            return EvidenceKind.GitHub;
        if (host.Equals("stackoverflow.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".stackexchange.com", StringComparison.OrdinalIgnoreCase))
            return EvidenceKind.StackOverflow;
        return EvidenceKind.Reference;
    }

    /// <summary>A kind of source as the action's page names it.</summary>
    public static string Said(EvidenceKind kind) => kind switch
    {
        EvidenceKind.Axiom => "Axiom's own checks",
        EvidenceKind.OfficialDocumentation => "Official documentation",
        EvidenceKind.Reference => "Other references",
        EvidenceKind.GitHub => "GitHub",
        _ => "Stack Overflow",
    };
}
