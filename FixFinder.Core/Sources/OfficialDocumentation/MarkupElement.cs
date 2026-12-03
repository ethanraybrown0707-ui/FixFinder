using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Sources;

/// <summary>
/// Cuts one element out of a documentation page - from its opening tag to the closing tag that ends it, however many
/// elements of the same name are nested inside - so the part of a page about one error ends where the page ends it,
/// not where a guess at its length would.
/// </summary>
public static partial class MarkupElement
{
    [GeneratedRegex(@"\G<(?<name>[A-Za-z][A-Za-z0-9]*)")]
    private static partial Regex OpeningNamePattern();

    [GeneratedRegex(@"<title>(?<title>[^<]*)</title>", RegexOptions.IgnoreCase)]
    private static partial Regex TitlePattern();

    private static readonly ConcurrentDictionary<string, Regex> TagsByName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every opening and closing tag of one element name - &lt;div ...&gt; and &lt;/div&gt; - and never a longer name that starts the same.</summary>
    private static Regex TagsNamed(string name) =>
        TagsByName.GetOrAdd(name, key => new Regex($@"<(?<closing>/)?{Regex.Escape(key)}(?=[\s>/])[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled));

    /// <summary>
    /// The whole element whose opening tag begins at <paramref name="openingAt"/>; null when nothing opens there, or the
    /// page never closes it.
    /// </summary>
    public static string? WholeAt(string html, int openingAt)
    {
        if (openingAt < 0 || openingAt >= html.Length) return null;
        if (OpeningNamePattern().Match(html, openingAt) is not { Success: true } opening) return null;

        var depth = 0;
        foreach (Match tag in TagsNamed(opening.Groups["name"].Value).Matches(html, openingAt))
        {
            if (tag.Value.EndsWith("/>", StringComparison.Ordinal)) continue;

            depth += tag.Groups["closing"].Success ? -1 : 1;
            if (depth == 0) return html[openingAt..(tag.Index + tag.Length)];
        }

        return null;
    }

    /// <summary>What an element holds: everything between its opening tag and its closing one.</summary>
    public static string Inside(string element)
    {
        var openingEnds = element.IndexOf('>', StringComparison.Ordinal);
        var closingStarts = element.LastIndexOf("</", StringComparison.Ordinal);

        return openingEnds < 0 || closingStarts <= openingEnds ? "" : element[(openingEnds + 1)..closingStarts];
    }

    /// <summary>
    /// Where the tag carrying <paramref name="attribute"/> - id="ZeroDivisionError" - begins, from
    /// <paramref name="from"/> on; -1 when no tag on the page carries it.
    /// </summary>
    public static int TagWith(string html, string attribute, int from = 0)
    {
        var at = html.IndexOf(attribute, from, StringComparison.Ordinal);
        return at < 0 ? -1 : html.LastIndexOf('<', at);
    }

    /// <summary>The whole of the first element carrying <paramref name="attribute"/>; null when there is none.</summary>
    public static string? WholeWith(string html, string attribute, int from = 0) =>
        TagWith(html, attribute, from) is var at and >= 0 ? WholeAt(html, at) : null;

    /// <summary>
    /// The part of a page from the heading that opens a section up to the next heading of the same level or higher - an
    /// &lt;h2&gt; section ends at the next &lt;h2&gt; or &lt;h1&gt; - or the end of <paramref name="html"/>.
    /// </summary>
    public static string SectionFrom(string html, int headingAt)
    {
        if (headingAt < 0 || headingAt >= html.Length ||
            OpeningNamePattern().Match(html, headingAt) is not { Success: true } opening ||
            opening.Groups["name"].Value is not ['h' or 'H', >= '1' and <= '6']) return "";

        var level = opening.Groups["name"].Value[1];
        var next = new Regex($@"<h[1-{level}][\s>]", RegexOptions.IgnoreCase).Match(html, headingAt + opening.Length);
        return next.Success ? html[headingAt..next.Index] : html[headingAt..];
    }

    /// <summary>The page's own title, its entities read: "Built-in Exceptions — Python 3.15.2 documentation".</summary>
    public static string? TitleOf(string html) =>
        TitlePattern().Match(html) is { Success: true } title ? WebUtility.HtmlDecode(title.Groups["title"].Value).Trim() : null;
}
