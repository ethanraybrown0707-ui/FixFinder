using FixFinder.Core.Fingerprinting;
using FixFinder.Core.Http;

namespace FixFinder.Core.Sources;

/// <summary>
/// Looks an error up in the Python documentation at docs.python.org: a built-in exception - ZeroDivisionError, KeyError -
/// on the page of built-in exceptions, and one a module of the standard library raises - json.JSONDecodeError - on that
/// module's page. What is shown is the documentation's own entry for the exception, found by the id the page gives it.
/// </summary>
public sealed class PythonDocumentationSource(FixFinderHttpClient http) : IFixSource
{
    public const string Bucket = "docs.python.org";

    /// <summary>The documentation of the current Python 3, which the site keeps at this address as versions come out.</summary>
    public const string DocumentationRoot = "https://docs.python.org/3/";

    /// <summary>The page of built-in exceptions; the site sends a reader on to wherever the current version keeps it.</summary>
    public const string BuiltInExceptionsPage = DocumentationRoot + "library/exceptions.html";

    public string Name => "Python documentation";

    public bool RequiresNetwork => true;

    public bool IsConfigured => true;

    public string QuotaBucket => Bucket;

    public QuotaStatus? Quota => null;

    public event Action<string>? Log;

    public async Task<FixSearchResult> SearchAsync(ErrorFingerprint fingerprint, SearchBudget budget, CancellationToken cancellationToken)
    {
        if (fingerprint.LanguageId != "python" || fingerprint.ExceptionType is not { Length: > 0 } thrown || !IsAPythonName(thrown))
            return OfficialDocumentation.NothingToLookUp(Name);

        var (page, ids) = WhereDocumented(thrown);
        var result = await http.GetAsync(page, Bucket, budget.Cache, ct: cancellationToken);
        var requests = result.FromCache ? 0 : 1;

        if (!result.Ok)
        {
            // A module from outside the standard library has no page here, and that is not a failure of the search.
            return result.Status == System.Net.HttpStatusCode.NotFound
                ? new FixSearchResult(Name, [], [page], requests)
                : FixSearchResult.Failed(Name, result.Failure ?? $"docs.python.org returned {(int)result.Status}.", [page]);
        }

        if (EntryFor(result.Body, page, ids) is not { } documented)
        {
            Log?.Invoke($"Python documentation: {page} has no entry for {thrown}.");
            return new FixSearchResult(Name, [], [page], requests);
        }

        Log?.Invoke($"Python documentation: the entry for {documented.Subject} on {page}.");
        return new FixSearchResult(Name, [OfficialDocumentation.Candidate(Name, Bucket, documented, OfficialDocumentation.PythonTags)], [page], requests);
    }

    /// <summary>
    /// The page an exception is documented on, and the ids its entry may have there: a built-in one by its own name on the
    /// page of built-in exceptions; json.decoder.JSONDecodeError on json's page, as json.decoder.JSONDecodeError or as
    /// json.JSONDecodeError, the name the module itself gives it.
    /// </summary>
    public static (string Page, IReadOnlyList<string> Ids) WhereDocumented(string thrown)
    {
        var parts = thrown.Split('.');
        if (parts.Length == 1) return (BuiltInExceptionsPage, [thrown]);
        if (parts is ["builtins", var builtIn]) return (BuiltInExceptionsPage, [builtIn]);

        var module = parts[0];
        var asTheModuleNamesIt = $"{module}.{parts[^1]}";
        return ($"{DocumentationRoot}library/{module}.html", thrown == asTheModuleNamesIt ? [thrown] : [thrown, asTheModuleNamesIt]);
    }

    /// <summary>
    /// The page's entry for the first of <paramref name="ids"/> it has - the &lt;dl&gt; holding the entry's signature and
    /// what the documentation says of it - or null when the page has none of them.
    /// </summary>
    public static DocumentedError? EntryFor(string html, string page, IReadOnlyList<string> ids)
    {
        foreach (var id in ids)
        {
            var signatureAt = MarkupElement.TagWith(html, $"id=\"{id}\"");
            if (signatureAt < 0 || !html.AsSpan(signatureAt).StartsWith("<dt", StringComparison.OrdinalIgnoreCase)) continue;

            var entryAt = html.LastIndexOf("<dl", signatureAt, StringComparison.OrdinalIgnoreCase);
            if (entryAt < 0 || MarkupElement.WholeAt(html, entryAt) is not { } entry || !entry.Contains($"id=\"{id}\"", StringComparison.Ordinal)) continue;

            var title = MarkupElement.TitleOf(html) ?? "Python documentation";
            return new DocumentedError(id, title, $"{page}#{id}", entry);
        }

        return null;
    }

    /// <summary>Whether a thrown type's name is one the documentation could have: dotted Python identifiers only.</summary>
    private static bool IsAPythonName(string thrown) =>
        thrown.Split('.').All(part => part.Length > 0 && (char.IsLetter(part[0]) || part[0] == '_') && part.All(c => char.IsLetterOrDigit(c) || c == '_'));
}
