using System.Text.Json;
using System.Text.RegularExpressions;
using FixFinder.Core.Engine;
using FixFinder.Core.Fingerprinting;
using FixFinder.Core.Http;

namespace FixFinder.Core.Sources;

/// <summary>
/// Looks a thrown Java exception up in Oracle's documentation of the Java SE API, at docs.oracle.com: the class's own
/// page - java.util.InputMismatchException - found by the module the documentation's index of packages puts its package
/// in, and of that page the documentation's description of the class, which says when it is thrown.
/// </summary>
public sealed partial class OracleJavaDocumentationSource(FixFinderHttpClient http) : IFixSource
{
    public const string Bucket = "docs.oracle.com";

    /// <summary>The Java SE whose documentation is read: 25, the long-term release current when this was written.</summary>
    public const int JavaVersion = 25;

    public static readonly string ApiRoot = $"https://docs.oracle.com/en/java/javase/{JavaVersion}/docs/api/";

    /// <summary>The documentation's index of its packages, each with the module it is in.</summary>
    public static readonly string PackageIndex = ApiRoot + "package-search-index.js";

    [GeneratedRegex(@"^(?<package>[a-z][a-z0-9_]*(?:\.[a-z][a-z0-9_]*)+)\.(?<type>[A-Z][A-Za-z0-9_$]*)$")]
    private static partial Regex QualifiedTypePattern();

    public string Name => "Oracle Java documentation";

    public bool RequiresNetwork => true;

    public bool IsConfigured => true;

    public string QuotaBucket => Bucket;

    public QuotaStatus? Quota => null;

    public event Action<string>? Log;

    public async Task<FixSearchResult> SearchAsync(ErrorFingerprint fingerprint, SearchBudget budget, CancellationToken cancellationToken)
    {
        if (fingerprint.LanguageId != "java" || fingerprint.ExceptionType is not { Length: > 0 } thrown ||
            QualifiedTypePattern().Match(thrown) is not { Success: true } named)
            return OfficialDocumentation.NothingToLookUp(Name);

        var package = named.Groups["package"].Value;
        var type = named.Groups["type"].Value.Replace('$', '.');

        var index = await http.GetAsync(PackageIndex, Bucket, budget.Cache, ct: cancellationToken);
        var requests = index.FromCache ? 0 : 1;
        if (!index.Ok) return FixSearchResult.Failed(Name, index.Failure ?? $"docs.oracle.com returned {(int)index.Status}.", [PackageIndex]);

        if (ModuleOf(package, index.Body) is not { } module)
        {
            // A library's own exception - org.junit, com.fasterxml - is not part of Java SE, and is documented elsewhere if at all.
            Log?.Invoke($"Oracle Java documentation: {package} is not a package of Java SE {JavaVersion}.");
            return new FixSearchResult(Name, [], [PackageIndex], requests);
        }

        var classPage = $"{ApiRoot}{module}/{package.Replace('.', '/')}/{type}.html";
        var page = await http.GetAsync(classPage, Bucket, budget.Cache, ct: cancellationToken);
        requests += page.FromCache ? 0 : 1;

        if (!page.Ok)
        {
            return page.Status == System.Net.HttpStatusCode.NotFound
                ? new FixSearchResult(Name, [], [PackageIndex, classPage], requests)
                : FixSearchResult.Failed(Name, page.Failure ?? $"docs.oracle.com returned {(int)page.Status}.", [PackageIndex, classPage]);
        }

        if (DescriptionOf(page.Body, classPage, $"{package}.{type}") is not { } documented)
        {
            Log?.Invoke($"Oracle Java documentation: {classPage} has no description of {type} that could be found.");
            return new FixSearchResult(Name, [], [PackageIndex, classPage], requests);
        }

        Log?.Invoke($"Oracle Java documentation: {classPage}.");
        return new FixSearchResult(Name, [OfficialDocumentation.Candidate(Name, Bucket, documented, OfficialDocumentation.JavaTags)], [PackageIndex, classPage], requests);
    }

    /// <summary>
    /// The module the documentation's index of packages puts a package in - java.base for java.util - or null when the
    /// package is not one of Java SE's. The index is a script setting packageSearchIndex to a JSON list.
    /// </summary>
    public static string? ModuleOf(string package, string index)
    {
        var listAt = index.IndexOf('[', StringComparison.Ordinal);
        var listEnds = index.LastIndexOf(']');
        if (listAt < 0 || listEnds <= listAt) return null;

        try
        {
            using var packages = JsonDocument.Parse(index[listAt..(listEnds + 1)]);
            return packages.RootElement.EnumerateArray()
                .Where(entry => entry.StringOrNull("l") == package)
                .Select(entry => entry.StringOrNull("m"))
                .FirstOrDefault(module => module is { Length: > 0 });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The documentation's description of the class - the first block of its class description, which says what it is
    /// and when it is thrown - when the page is the class's own: its name is the page's type name.
    /// </summary>
    public static DocumentedError? DescriptionOf(string html, string classPage, string qualifiedType)
    {
        var simpleName = qualifiedType[(qualifiedType.LastIndexOf('.') + 1)..];
        if (!html.Contains($"type-name-label\">{simpleName}</span>", StringComparison.Ordinal)) return null;

        var descriptionAt = MarkupElement.TagWith(html, "id=\"class-description\"");
        if (descriptionAt < 0 || MarkupElement.WholeAt(html, descriptionAt) is not { } description) return null;
        if (MarkupElement.WholeWith(description, "class=\"block\"") is not { } block) return null;

        var title = MarkupElement.TitleOf(html) ?? $"Java SE {JavaVersion} documentation";
        return new DocumentedError(qualifiedType, title, $"{classPage}#class-description", block);
    }
}
