using System.Text.RegularExpressions;
using FixFinder.Core.Fingerprinting;

namespace FixFinder.Core.Sources;

/// <summary>
/// What a language's own documentation says about one error, as it was found on the page: the error it is about, the
/// page, the part of the page about the error, and when the site says the page last changed, if it says.
/// </summary>
/// <param name="Subject">The error as the documentation names it: ZeroDivisionError, CS0103, java.lang.NullPointerException.</param>
/// <param name="PageTitle">The page's own title.</param>
/// <param name="Url">The page, with the anchor of the part about the error when it has one.</param>
/// <param name="SectionHtml">The part of the page about the error, cut out where the page ends it.</param>
public sealed record DocumentedError(string Subject, string PageTitle, string Url, string SectionHtml, DateTimeOffset? Updated = null)
{
    /// <summary>The part of the page about the error, as plain text.</summary>
    public string Text => HtmlText.ToPlainText(OfficialDocumentation.WithoutHeaderLinks(SectionHtml));
}

/// <summary>
/// The official documentation of the languages Axiom checks - the Python documentation, Microsoft Learn and Oracle's Java
/// documentation - as places to look for a fix beside GitHub and Stack Overflow. Each is a reference the makers of the
/// language wrote, not a question somebody asked: it is looked up by the error's own name or code, never by its message,
/// and what it says is shown only when the page was fetched and names that very error.
/// </summary>
public static partial class OfficialDocumentation
{
    /// <summary>The tags a documentation result carries, so the ranker can tell it is about the right language.</summary>
    public static readonly IReadOnlyList<string> PythonTags = ["python"];

    public static readonly IReadOnlyList<string> DotNetTags = ["c#", ".net"];

    public static readonly IReadOnlyList<string> CppTags = ["c++", "visual-studio"];

    public static readonly IReadOnlyList<string> JavaTags = ["java"];

    [GeneratedRegex(@"<a class=""headerlink""[^>]*>.*?</a>", RegexOptions.Singleline)]
    private static partial Regex HeaderLinkPattern();

    /// <summary>
    /// A page's text without the links Sphinx puts after every heading and entry - a lone ¶ that only means "link to
    /// here" and reads as nothing.
    /// </summary>
    public static string WithoutHeaderLinks(string html) => HeaderLinkPattern().Replace(html, "");

    /// <summary>A result that found nothing to look up: not this source's language, or an error with no name to look up by.</summary>
    public static FixSearchResult NothingToLookUp(string source) => new(source, [], [], 0);

    /// <summary>
    /// A documented error as a candidate fix, in the shape the ranker and the window use for every source. It is advice to
    /// read, never a change Axiom makes, and its code examples are offered as the page wrote them.
    /// </summary>
    /// <param name="site">The site, named as a reader would know it: docs.python.org.</param>
    public static FixCandidate Candidate(string source, string site, DocumentedError documented, IReadOnlyList<string> tags) => new()
    {
        SourceName = source,
        Id = $"{site} {documented.Subject}",
        Title = $"{documented.Subject} - {documented.PageTitle}",
        Url = documented.Url,
        BodyText = documented.Text,
        RawBody = documented.SectionHtml,
        RawBodyIsHtml = true,
        Tags = tags,
        LastActivityAt = documented.Updated,
        IsOfficialDocumentation = true,
        Attribution = $"{source}, {site} - {documented.Url}",
        Tier = FixTier.Advisory,
    };

    /// <summary>
    /// The error a fingerprint names, if it names one by more than its message: a compiler's code, or the type of what was
    /// thrown - the documentation is looked up by that and nothing else, so only a name is sent.
    /// </summary>
    public static string? NameOf(ErrorFingerprint fingerprint) =>
        fingerprint.ErrorCode is { Length: > 0 } code ? code
        : fingerprint.ExceptionType is { Length: > 0 } thrown && thrown is not ("compile error" or "compile warning" or "link error" or "launcher error") ? thrown
        : null;
}
