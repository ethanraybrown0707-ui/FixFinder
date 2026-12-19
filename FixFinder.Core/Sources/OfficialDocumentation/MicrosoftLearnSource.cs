using System.Text.Json;
using System.Text.RegularExpressions;
using FixFinder.Core.Engine;
using FixFinder.Core.Fingerprinting;
using FixFinder.Core.Http;

namespace FixFinder.Core.Sources;

/// <summary>
/// Looks an error up on Microsoft Learn, the documentation of C#, F#, .NET and Visual C++: a compiler's code - CS0103,
/// FS0001, C2065, LNK2019, NETSDK1004 - or the .NET exception that was thrown. A code's page is found by Learn's own
/// search, and only Microsoft's documentation of those tools is taken from it, never its questions and answers, which are
/// people's; an exception's page is its own in the .NET API reference, which keeps every type at an address made from
/// its name. Of the page only the part about the error is shown - a page about many codes links each to its own section.
/// </summary>
public sealed partial class MicrosoftLearnSource(FixFinderHttpClient http) : IFixSource
{
    public const string Bucket = "learn.microsoft.com";

    /// <summary>The search Learn's own pages use, which answers in JSON.</summary>
    public const string SearchApi = "https://learn.microsoft.com/api/search";

    /// <summary>How many of Learn's results are read for the page about the error.</summary>
    public const int ResultsRead = 10;

    /// <summary>The .NET API reference, where each type has a page of its own: /dotnet/api/system.nullreferenceexception.</summary>
    public const string ApiReference = "https://learn.microsoft.com/en-us/dotnet/api/";

    /// <summary>The documentation of the tools Axiom runs, by where Learn keeps it.</summary>
    private static readonly string[] DocumentationOfTheTools = ["/en-us/dotnet/", "/en-us/cpp/", "/en-us/nuget/", "/en-us/visualstudio/msbuild/"];

    /// <summary>The kinds of Learn result that are Microsoft's documentation - not a question, an answer, or a course.</summary>
    private static readonly string[] DocumentationKinds = ["Documentation", "Reference"];

    [GeneratedRegex(@"^(?:CS|FS|BC|C|LNK|NETSDK|NU|MSB)\d{4}$")]
    private static partial Regex DocumentedCodePattern();

    [GeneratedRegex(@"^(?:System|Microsoft)(?:\.[A-Za-z_][A-Za-z0-9_]*)+$")]
    private static partial Regex DotNetTypePattern();

    public string Name => "Microsoft Learn";

    public bool RequiresNetwork => true;

    public bool IsConfigured => true;

    public string QuotaBucket => Bucket;

    public QuotaStatus? Quota => null;

    public event Action<string>? Log;

    public async Task<FixSearchResult> SearchAsync(ErrorFingerprint fingerprint, SearchBudget budget, CancellationToken cancellationToken)
    {
        if (Subject(fingerprint) is not { } subject) return OfficialDocumentation.NothingToLookUp(Name);

        if (subject.Contains('.')) return await ReferenceOfAsync(subject, budget, cancellationToken);

        var query = SearchAddress(subject);
        var search = await http.GetAsync(query, Bucket, budget.Cache, ct: cancellationToken);
        var requests = search.FromCache ? 0 : 1;

        if (!search.Ok) return FixSearchResult.Failed(Name, search.Failure ?? $"Microsoft Learn returned {(int)search.Status}.", [query]);

        LearnResult? chosen;
        try
        {
            using var answer = JsonDocument.Parse(search.Body);
            chosen = PageAbout(subject, [.. answer.RootElement.ArrayOrEmpty("results").Select(LearnResult.Read)]);
        }
        catch (JsonException)
        {
            return FixSearchResult.Failed(Name, "Microsoft Learn's search answered with something that was not JSON.", [query]);
        }

        if (chosen is null)
        {
            Log?.Invoke($"Microsoft Learn: none of the documentation its search found is about {subject}.");
            return new FixSearchResult(Name, [], [query], requests);
        }

        var page = await http.GetAsync(chosen.Url, Bucket, budget.Cache, ct: cancellationToken);
        requests += page.FromCache ? 0 : 1;

        if (!page.Ok) return FixSearchResult.Failed(Name, page.Failure ?? $"Microsoft Learn returned {(int)page.Status}.", [query]);

        if (PartAbout(page.Body, chosen.Url, subject, chosen.Updated) is not { } documented)
        {
            Log?.Invoke($"Microsoft Learn: {chosen.Url} does not say anything about {subject} that could be found.");
            return new FixSearchResult(Name, [], [query], requests);
        }

        Log?.Invoke($"Microsoft Learn: {documented.Url} for {subject}.");
        var tags = subject.StartsWith('C') && !subject.StartsWith("CS", StringComparison.Ordinal) || subject.StartsWith("LNK", StringComparison.Ordinal)
            ? OfficialDocumentation.CppTags
            : OfficialDocumentation.DotNetTags;

        return new FixSearchResult(Name, [OfficialDocumentation.Candidate(Name, Bucket, documented, tags)], [query], requests);
    }

    /// <summary>
    /// The .NET API reference's page of an exception type, when it has one: its title names the type and its namespace -
    /// "NullReferenceException Class (System)" - so a page that is not the type's own is never taken for it.
    /// </summary>
    private async Task<FixSearchResult> ReferenceOfAsync(string type, SearchBudget budget, CancellationToken cancellationToken)
    {
        var address = ReferencePageOf(type);
        var page = await http.GetAsync(address, Bucket, budget.Cache, ct: cancellationToken);
        var requests = page.FromCache ? 0 : 1;

        if (!page.Ok)
        {
            return page.Status == System.Net.HttpStatusCode.NotFound
                ? new FixSearchResult(Name, [], [address], requests)
                : FixSearchResult.Failed(Name, page.Failure ?? $"Microsoft Learn returned {(int)page.Status}.", [address]);
        }

        var lastDot = type.LastIndexOf('.');
        var ownTitle = $"{type[(lastDot + 1)..]} Class ({type[..lastDot]})";
        if (MarkupElement.TitleOf(page.Body) is not { } title || !title.StartsWith(ownTitle, StringComparison.Ordinal) ||
            PartAbout(page.Body, address, type) is not { } documented)
        {
            Log?.Invoke($"Microsoft Learn: {address} is not the reference page of {type}.");
            return new FixSearchResult(Name, [], [address], requests);
        }

        Log?.Invoke($"Microsoft Learn: {address} for {type}.");
        return new FixSearchResult(Name, [OfficialDocumentation.Candidate(Name, Bucket, documented, OfficialDocumentation.DotNetTags)], [address], requests);
    }

    /// <summary>Where the .NET API reference keeps a type's page: its full name in lower case.</summary>
    public static string ReferencePageOf(string type) => ApiReference + type.ToLowerInvariant();

    /// <summary>
    /// What Learn is searched for: the compiler's code, when it is one Learn documents, or else the .NET exception thrown -
    /// only for the languages Learn documents, and never the error's message.
    /// </summary>
    public static string? Subject(ErrorFingerprint fingerprint)
    {
        if (fingerprint.LanguageId is not ("csharp" or "fsharp" or "msvc")) return null;

        if (fingerprint.ErrorCode is { Length: > 0 } code && DocumentedCodePattern().IsMatch(code)) return code;

        return fingerprint.ExceptionType is { Length: > 0 } thrown && DotNetTypePattern().IsMatch(thrown) ? thrown : null;
    }

    /// <summary>Learn's search for the subject as one quoted term, so a page that names it is found and not one about its words.</summary>
    public static string SearchAddress(string subject) =>
        $"{SearchApi}?search={Uri.EscapeDataString($"\"{subject}\"")}&locale=en-us&%24top={ResultsRead}";

    /// <summary>One result of Learn's search, as much of it as is read.</summary>
    public sealed record LearnResult(string Title, string Url, string Kind, string Description, DateTimeOffset? Updated)
    {
        public static LearnResult Read(JsonElement result) => new(
            result.StringOrEmpty("title"),
            result.StringOrEmpty("url"),
            result.StringOrEmpty("category"),
            string.Join(" ", result.ArrayOrEmpty("descriptions").Select(description => description.StringOrEmpty("content"))),
            result.DateOrNull("lastUpdatedDate"));

        /// <summary>The page's path on the site, without its query: /en-us/dotnet/api/system.nullreferenceexception.</summary>
        public string Path => Uri.TryCreate(Url, UriKind.Absolute, out var page) && page.Host == Bucket ? page.AbsolutePath : "";
    }

    /// <summary>
    /// Of Learn's results, the page of Microsoft's documentation about a code: the page whose title names it, or else a page
    /// of compiler or tool errors that mentions it - a page about many codes, as Learn keeps most of C#'s newer ones; null
    /// when no result is either.
    /// </summary>
    public static LearnResult? PageAbout(string subject, IReadOnlyList<LearnResult> results)
    {
        var documentation = results
            .Where(result => DocumentationKinds.Contains(result.Kind, StringComparer.OrdinalIgnoreCase))
            .Where(result => DocumentationOfTheTools.Any(tool => result.Path.StartsWith(tool, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var named = Named(subject);
        return documentation.FirstOrDefault(result => named.IsMatch(result.Title))
            ?? documentation.FirstOrDefault(result => named.IsMatch(result.Description) && result.Path.Contains("error", StringComparison.OrdinalIgnoreCase))
            ?? documentation.FirstOrDefault(result => named.IsMatch(result.Description) && result.Path.Contains("/compiler-messages/", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The part of a Learn page about the subject: for an exception, the reference's summary of it and its remarks; on a page
    /// about many codes, the section its list of codes links the code to; on a page about the code alone, the whole of its
    /// text. Null when what was cut out does not name the subject.
    /// </summary>
    public static DocumentedError? PartAbout(string html, string url, string subject, DateTimeOffset? updated = null)
    {
        var mainAt = html.IndexOf("<main", StringComparison.OrdinalIgnoreCase);
        var main = mainAt >= 0 ? MarkupElement.WholeAt(html, mainAt) ?? html[mainAt..] : html;
        var title = (MarkupElement.TitleOf(html) ?? "Microsoft Learn").Replace(" | Microsoft Learn", "", StringComparison.Ordinal);
        var address = url.Split('#')[0];
        string section;

        if (subject.Contains('.'))
        {
            var summary = MarkupElement.WholeWith(main, "class=\"summaryHolder\"") ?? "";
            var remarks = MarkupElement.SectionFrom(main, MarkupElement.TagWith(main, "id=\"remarks\""));
            section = summary + remarks;
            if (!section.Contains(subject.Split('.')[^1], StringComparison.Ordinal)) return null;
        }
        else if (LinkToSection(subject).Match(main) is { Success: true } link &&
                 MarkupElement.SectionFrom(main, MarkupElement.TagWith(main, $"id=\"{link.Groups["anchor"].Value}\"")) is { Length: > 0 } ownSection)
        {
            section = ownSection;
            address = $"{address}#{link.Groups["anchor"].Value}";
        }
        else
        {
            section = Contents(main).MaxBy(content => content.Length) ?? "";
            if (!Named(subject).IsMatch(title) && !Named(subject).IsMatch(HtmlText.ToPlainText(section))) return null;
        }

        return section.Length == 0 ? null : new DocumentedError(subject, title, address, section, updated);
    }

    /// <summary>The subject as a word of its own: CS0103, and not CS01031.</summary>
    private static Regex Named(string subject) => new($@"(?<![A-Za-z0-9]){Regex.Escape(subject)}(?![A-Za-z0-9])", RegexOptions.IgnoreCase);

    /// <summary>A page's list of codes, each a link to its section: &lt;a href="#nonnullable-reference-not-initialized"&gt;&lt;strong&gt;CS8618&lt;/strong&gt;&lt;/a&gt;.</summary>
    private static Regex LinkToSection(string code) =>
        new($@"<a href=""#(?<anchor>[^""]+)""[^>]*>\s*<strong>{Regex.Escape(code)}</strong>\s*</a>", RegexOptions.IgnoreCase);

    /// <summary>The page's blocks of text - Learn puts its heading in one and the article in another.</summary>
    private static IEnumerable<string> Contents(string main)
    {
        const string ContentClass = "class=\"content\"";

        for (var classAt = main.IndexOf(ContentClass, StringComparison.Ordinal); classAt >= 0;
             classAt = main.IndexOf(ContentClass, classAt + ContentClass.Length, StringComparison.Ordinal))
        {
            if (MarkupElement.WholeAt(main, main.LastIndexOf('<', classAt)) is { } content) yield return content;
        }
    }
}
