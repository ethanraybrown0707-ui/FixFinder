using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace FixFinder.Core.Http;

/// <summary>
/// Serves GET requests from <c>HttpCache</c> before they reach the network. What is kept: a successful text response, and
/// a server's word that there is no such page - 404 Not Found or 410 Gone - which HTTP lets be kept without being told to
/// (RFC 9111, section 4.2.2), so that a source looking a page up by its address does not ask again at every check. A
/// refusal, a rate limit or a server's error is never kept: none says anything that lasts.
/// </summary>
public sealed class HttpCacheHandler(HttpCache cache) : DelegatingHandler
{
    private const int MaximumCachedBytes = 4 * 1024 * 1024;

    public HttpCache Cache { get; } = cache;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var mode = request.Options.TryGetValue(FixFinderRequestOptions.Cache, out var requested)
            ? requested
            : CacheMode.Normal;

        if (request.Method != HttpMethod.Get || request.RequestUri is null)
            return Stamp(await base.SendAsync(request, cancellationToken), "bypass");

        var key = HttpCache.KeyFor(request.Method, request.RequestUri);

        if (mode != CacheMode.Refresh)
        {
            var stored = Cache.TryRead(key, ignoreAge: mode == CacheMode.CacheOnly);
            if (stored is not null) return Stamp(ToResponse(stored, request), "hit");
        }

        if (mode == CacheMode.CacheOnly)
        {
            return Stamp(new HttpResponseMessage(HttpStatusCode.GatewayTimeout)
            {
                RequestMessage = request,
                ReasonPhrase = "Not in the Axiom cache",
                Content = new StringContent(
                    "Cached results only is switched on, and this request has no stored response. " +
                    "Untick it to fetch this one from the network.",
                    Encoding.UTF8, "text/plain"),
            }, "miss");
        }

        var response = await base.SendAsync(request, cancellationToken);
        var isText = IsText(response.Content.Headers.ContentType);
        var noSuchPage = SaysThereIsNoSuchPage(response.StatusCode);

        if (response.IsSuccessStatusCode && isText || noSuchPage)
        {
            var body = isText ? await response.Content.ReadAsStringAsync(cancellationToken) : "";
            var bodyFits = Encoding.UTF8.GetByteCount(body) <= MaximumCachedBytes;

            // A page that does not exist is kept even when what came with it is not text, or too long - without it then, as
            // what matters is that the page is not there.
            if (bodyFits || noSuchPage)
            {
                Cache.Write(key, new CachedResponse(
                    HttpCache.Canonicalize(request.RequestUri),
                    request.Method.Method,
                    (int)response.StatusCode,
                    isText && bodyFits ? response.Content.Headers.ContentType?.MediaType : null,
                    bodyFits ? body : "",
                    DateTimeOffset.UtcNow));
            }

            if (isText)
            {
                var replacement = new StringContent(body, Encoding.UTF8,
                    response.Content.Headers.ContentType?.MediaType ?? "text/plain");

                response.Content.Dispose();
                response.Content = replacement;
            }
        }

        return Stamp(response, "miss");
    }

    private static bool SaysThereIsNoSuchPage(HttpStatusCode status) => status is HttpStatusCode.NotFound or HttpStatusCode.Gone;

    private static bool IsText(MediaTypeHeaderValue? contentType)
    {
        var media = contentType?.MediaType;
        if (media is null) return false;

        return media.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("json", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("xml", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("diff", StringComparison.OrdinalIgnoreCase) ||
               media.Contains("patch", StringComparison.OrdinalIgnoreCase);
    }

    private static HttpResponseMessage ToResponse(CachedResponse entry, HttpRequestMessage request) =>
        new((HttpStatusCode)entry.StatusCode)
        {
            RequestMessage = request,
            Content = new StringContent(entry.Body, Encoding.UTF8, entry.ContentType ?? "text/plain"),
        };

    private static HttpResponseMessage Stamp(HttpResponseMessage response, string status)
    {
        response.Headers.TryAddWithoutValidation(FixFinderRequestOptions.CacheStatusHeader, status);
        return response;
    }
}
