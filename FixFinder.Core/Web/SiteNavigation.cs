using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web;

/// <summary>What reading a site's navigation found: the findings, how many pages were read, the page clicks were counted from, and the site's folder.</summary>
public sealed record NavigationRead(IReadOnlyList<AnalysisFinding> Findings, int PagesRead, string StartPage, bool PagesLeftOut, string SiteFolder);

/// <summary>
/// How someone moves through a site, read from its pages' links without a browser: pages no page links to, or that no
/// series of links reaches from the start page; pages many clicks deep; links to a part of a page that has no such part,
/// links that go nowhere, and forms sent to a page that is not there; the same page named differently in the site's
/// navigation; and pages with no link out. The site is the folder of the page checked, and the folders in it - or, when its
/// pages link to pages in a folder above it, up to <see cref="FoldersUpReached"/> folders up, the folder holding them all;
/// its start page is that folder's index.html, or the page checked when there is none.
/// </summary>
/// <remarks>
/// Only links written in the pages are read. A script can move to a page, or make a link, that this reading does not see -
/// so a page that runs scripts makes a page "no page links to" likely, not certain, and a link to "#" in such a page is
/// not said to go nowhere, as a script may handle its click. How deep is too deep is Axiom's own choice -
/// <see cref="DeepFrom"/> clicks - not a measured cost: the "three-click rule" often quoted for it is a rule of thumb.
/// </remarks>
public static class SiteNavigation
{
    public const string Orphaned = "web-page-orphaned";
    public const string Unreachable = "web-page-unreachable";
    public const string Deep = "web-page-deep";
    public const string MissingPart = "web-link-to-missing-part";
    public const string GoesNowhere = "web-link-goes-nowhere";
    public const string FormGoesNowhere = "web-form-goes-nowhere";
    public const string NamedDifferently = "web-nav-named-differently";
    public const string DeadEnd = "web-page-dead-end";

    public static readonly IReadOnlyList<string> All = [Orphaned, Unreachable, Deep, MissingPart, GoesNowhere, FormGoesNowhere, NamedDifferently, DeadEnd];

    public const string FoundBy = "reading the links of the site's pages";

    /// <summary>The fewest clicks from the start page that makes a page said to be deep.</summary>
    public const int DeepFrom = 4;

    /// <summary>How many pages of one kind - no link reaches them, deep, no link out - are said one by one before the rest are said together.</summary>
    public const int MostPagesSaidOneByOne = 5;

    /// <summary>The most pages read, and how many folders down from the site's own.</summary>
    public const int MostPages = 300, DeepestFolder = 4;

    /// <summary>
    /// How many folders above the page checked the site reaches when its pages link to pages there - as a page in
    /// docs/commands linking to ../configuring-npm/folders.html makes docs the site's folder.
    /// </summary>
    public const int FoldersUpReached = 2;

    private static readonly HashSet<string> FoldersPassedOver = new(StringComparer.OrdinalIgnoreCase) { "node_modules", "bin", "obj", "packages", "vendor" };

    /// <summary>One page of the site: its file, what it holds, and the links in it.</summary>
    private sealed record SitePage(SourceFile Source, HtmlPage Page)
    {
        public string Path => Source.Path;

        public string Name => System.IO.Path.GetFileName(Source.Path);
    }

    /// <summary>A link of a page: the element, the address, its line, the file it names - null for a part of the same page - and the part after #.</summary>
    private sealed record Link(HtmlElement Element, string Address, int Line, string? File, string? Part);

    /// <summary>Reads the site the page checked is in, and gives back what its navigation shows - nothing for a page that is not HTML.</summary>
    public static NavigationRead Check(string checkedPage)
    {
        if (!WebSources.IsHtml(checkedPage)) return new NavigationRead([], 0, checkedPage, false, System.IO.Path.GetDirectoryName(checkedPage) ?? "");

        var pageFolder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(checkedPage))!;
        var folder = pageFolder;
        var read = new Dictionary<string, SitePage?>(StringComparer.OrdinalIgnoreCase);
        List<SitePage> pages;
        bool leftOut;
        while (true)
        {
            var files = PagesIn(folder, out leftOut);
            if (!files.Contains(System.IO.Path.GetFullPath(checkedPage), StringComparer.OrdinalIgnoreCase)) files.Insert(0, System.IO.Path.GetFullPath(checkedPage));
            pages = [.. files.Select(file => read.TryGetValue(file, out var known) ? known : read[file] = ReadPage(file)).OfType<SitePage>()];
            if (FolderHoldingLinkedPages(pages, folder, pageFolder) is not { } higher) break;
            folder = higher;
        }

        bool InTheSitesFolder(SitePage page) => string.Equals(System.IO.Path.GetDirectoryName(page.Path), folder, StringComparison.OrdinalIgnoreCase);
        var start = pages.FirstOrDefault(page => InTheSitesFolder(page) && page.Name.Equals("index.html", StringComparison.OrdinalIgnoreCase))
                    ?? pages.FirstOrDefault(page => InTheSitesFolder(page) && page.Name.Equals("index.htm", StringComparison.OrdinalIgnoreCase))
                    ?? pages.First(page => string.Equals(page.Path, System.IO.Path.GetFullPath(checkedPage), StringComparison.OrdinalIgnoreCase));

        var links = pages.ToDictionary(page => page.Path, LinksOf, StringComparer.OrdinalIgnoreCase);
        var findings = new List<AnalysisFinding>();
        findings.AddRange(PartsMissing(pages, links));
        findings.AddRange(LinksGoingNowhere(pages, links));
        findings.AddRange(FormsGoingNowhere(pages));
        if (pages.Count >= 2)
        {
            var pagesFound = PagesNoOneReaches(pages, links, start).Concat(DeadEnds(pages, links, start)).ToList();
            foreach (var kind in pagesFound.GroupBy(finding => finding.CheckId))
                findings.AddRange(SaidTogetherPastTheFirst(kind.Key, [.. kind], start));
            findings.AddRange(NamedDifferentlyInNavigation(pages, links, start));
        }

        return new NavigationRead(findings, pages.Count, start.Path, leftOut, folder);
    }

    /// <summary>A page of the site read from its file - null when it cannot be read as HTML.</summary>
    private static SitePage? ReadPage(string file) =>
        SourceFile.Read(file) is { } source && WebSources.PageOf(source) is { } page ? new SitePage(source, page) : null;

    /// <summary>
    /// The folder above the site's that holds every page its pages link to above it - no more than
    /// <see cref="FoldersUpReached"/> folders above the page checked, and never a drive's own folder - or null when its pages
    /// link to none above it.
    /// </summary>
    private static string? FolderHoldingLinkedPages(IReadOnlyList<SitePage> pages, string folder, string pageFolder)
    {
        var highest = (string?)null;
        foreach (var file in pages.SelectMany(LinksOf).Select(link => link.File).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!WebSources.IsHtml(file) || Within(file, folder) || !File.Exists(file)) continue;
            var holding = System.IO.Path.GetDirectoryName(file);
            while (holding is not null && !Within(folder, holding)) holding = System.IO.Path.GetDirectoryName(holding);
            if (holding is null || System.IO.Path.GetPathRoot(holding) == holding || FoldersBetween(holding, pageFolder) > FoldersUpReached) continue;
            if (highest is null || holding.Length < highest.Length) highest = holding;
        }

        return highest;
    }

    /// <summary>Whether a path is a folder's own or inside it.</summary>
    private static bool Within(string path, string folder) =>
        string.Equals(path.TrimEnd('\\', '/'), folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folder.TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>How many folders up from a folder inside it another is.</summary>
    private static int FoldersBetween(string above, string below)
    {
        var count = 0;
        for (var folder = below; folder is not null && !string.Equals(folder, above, StringComparison.OrdinalIgnoreCase); folder = System.IO.Path.GetDirectoryName(folder)) count++;
        return count;
    }

    /// <summary>The site's pages: the HTML files in its folder and those in it, a few folders down, leaving out hidden folders and those of packages and builds.</summary>
    private static List<string> PagesIn(string folder, out bool leftOut)
    {
        var found = new List<string>();
        var waiting = new Queue<(string Folder, int Depth)>([(folder, 0)]);
        leftOut = false;
        while (waiting.Count > 0)
        {
            var (here, depth) = waiting.Dequeue();
            try
            {
                foreach (var file in Directory.EnumerateFiles(here).Where(WebSources.IsHtml).Order(StringComparer.OrdinalIgnoreCase))
                {
                    if (found.Count >= MostPages)
                    {
                        leftOut = true;
                        return found;
                    }

                    found.Add(System.IO.Path.GetFullPath(file));
                }

                if (depth >= DeepestFolder) continue;
                foreach (var inside in Directory.EnumerateDirectories(here).Order(StringComparer.OrdinalIgnoreCase))
                {
                    var name = System.IO.Path.GetFileName(inside);
                    if (name.StartsWith('.') || FoldersPassedOver.Contains(name)) continue;
                    waiting.Enqueue((inside, depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A folder that cannot be listed is passed over.
            }
        }

        return found;
    }

    /// <summary>The links written in a page: each a or area with an href.</summary>
    private static List<Link> LinksOf(SitePage page) =>
        [.. WebSources.AddressesIn(page.Page)
            .Where(each => each.Element.Name is "a" or "area" && each.Attribute == "href")
            .Select(each =>
            {
                var hash = each.Address.IndexOf('#');
                var part = hash >= 0 ? Uri.UnescapeDataString(each.Address[(hash + 1)..]) : null;
                var file = each.Address.TrimStart().StartsWith('#') ? null : WebSources.FileNamed(each.Address, page.Path);
                return new Link(each.Element, each.Address, each.Line, file, part);
            })];

    /// <summary>The pages a page's links lead to - pages of the site, by their full paths.</summary>
    private static IEnumerable<string> LinkedPages(IEnumerable<Link> links, IReadOnlyDictionary<string, List<Link>> site) =>
        links.Select(link => link.File).OfType<string>().Where(site.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>A link to #part - of the same page, or another of the site - where that page has no element with that id, nor an a with that name.</summary>
    private static IEnumerable<AnalysisFinding> PartsMissing(IReadOnlyList<SitePage> pages, IReadOnlyDictionary<string, List<Link>> links)
    {
        var byPath = pages.ToDictionary(page => page.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            foreach (var link in links[page.Path])
            {
                // # alone and #top go to the top of a page, as the HTML standard says; #:~: is a text fragment, not an id.
                if (link.Part is not { Length: > 0 } part || part.Equals("top", StringComparison.OrdinalIgnoreCase) || part.StartsWith(":~:", StringComparison.Ordinal)) continue;
                // A part of this page only when the address is the part alone; an address on the internet, or of a file not in
                // the site, names a part of a page that is not read.
                var ofThisPage = link.Address.TrimStart().StartsWith('#');
                var target = ofThisPage ? page : link.File is null ? null : byPath.GetValueOrDefault(link.File);
                if (target is null) continue;
                if (target.Page.Elements.Any(element => element.Attribute("id") == part || (element.Name == "a" && element.Attribute("name") == part))) continue;

                var where = ReferenceEquals(target, page) ? "this page" : $"`{target.Name}`";
                yield return Finding(MissingPart, page.Path, link.Line, Severity.Warning,
                    $"`{link.Address}` goes to the part of {where} with the id `{part}`, and {where} has no element with that id - so the link opens it at its top, " +
                    "not at the part meant", target.Page.RunsScripts ? Confidence.Likely : Confidence.Certain);
            }
        }
    }

    /// <summary>A link that goes nowhere - href="#" or a javascript: address that does nothing - in a page that runs no script to handle its click.</summary>
    private static IEnumerable<AnalysisFinding> LinksGoingNowhere(IReadOnlyList<SitePage> pages, IReadOnlyDictionary<string, List<Link>> links)
    {
        foreach (var page in pages.Where(page => !page.Page.RunsScripts))
        {
            foreach (var link in links[page.Path].Where(link => link.Element.Name == "a" && !link.Element.Attributes.Any(attribute => attribute.Name.StartsWith("on", StringComparison.Ordinal))))
            {
                var address = link.Address.Trim();
                var nowhere = address == "#" || address.Replace(" ", "").ToLowerInvariant() is "javascript:void(0)" or "javascript:void(0);" or "javascript:;" or "javascript:" or "javascript:void0";
                if (!nowhere) continue;

                yield return Finding(GoesNowhere, page.Path, link.Line, Severity.Warning,
                    $"`<a href=\"{link.Address}\">` goes nowhere - the page runs no script to handle its click - so clicking it does nothing but move to the top " +
                    "of the page, or nothing at all");
            }
        }
    }

    /// <summary>A form - or a button's formaction - that sends to a page of this site that is not there.</summary>
    private static IEnumerable<AnalysisFinding> FormsGoingNowhere(IReadOnlyList<SitePage> pages)
    {
        foreach (var page in pages)
        {
            foreach (var element in page.Page.Elements)
            {
                var attribute = element.Name == "form" ? "action" : element.Name is "button" or "input" ? "formaction" : null;
                if (attribute is null || element.Attributes.FirstOrDefault(each => each.Name == attribute) is not { Value: { } address } written) continue;
                if (WebSources.FileNamed(address, page.Path) is not { } file || !WebSources.IsHtml(file) || File.Exists(file)) continue;

                yield return Finding(FormGoesNowhere, page.Path, written.Line, Severity.Error,
                    $"`<{element.Name} {attribute}=\"{address}\">` sends the form to `{address}`, and there is no such page - so sending it ends on a page saying " +
                    "the file was not found");
            }
        }
    }

    /// <summary>
    /// The pages of the site no page links to, the pages links lead to that no series of links reaches from the start page,
    /// and the pages <see cref="DeepFrom"/> clicks or more from it - each with the path that reaches it.
    /// </summary>
    private static IEnumerable<AnalysisFinding> PagesNoOneReaches(IReadOnlyList<SitePage> pages, IReadOnlyDictionary<string, List<Link>> links, SitePage start)
    {
        var anyScripts = pages.Any(page => page.Page.RunsScripts);
        var confidence = anyScripts ? Confidence.Likely : Confidence.Certain;
        var linkedTo = pages.SelectMany(page => LinkedPages(links[page.Path], links).Where(target => !string.Equals(target, page.Path, StringComparison.OrdinalIgnoreCase)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Clicks from the start page: a breadth-first walk over the links, keeping the page each was first reached from.
        var cameFrom = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { [start.Path] = null };
        var depth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [start.Path] = 0 };
        var waiting = new Queue<string>([start.Path]);
        while (waiting.Count > 0)
        {
            var here = waiting.Dequeue();
            foreach (var next in LinkedPages(links[here], links))
            {
                if (depth.ContainsKey(next)) continue;
                depth[next] = depth[here] + 1;
                cameFrom[next] = here;
                waiting.Enqueue(next);
            }
        }

        var startName = start.Name;
        foreach (var page in pages.Where(page => !ReferenceEquals(page, start)))
        {
            var line = TitleLine(page);
            if (!linkedTo.Contains(page.Path))
            {
                yield return Finding(Orphaned, page.Path, line, Severity.Suggestion,
                    $"No page of the site links to `{page.Name}` - someone can open it only by typing its address - so either link to it, from `{startName}` " +
                    "or a page that leads to it, or take it out of the site" + (anyScripts ? " (a script may link to it, which this reading does not see)" : ""), confidence);
                continue;
            }

            if (!depth.TryGetValue(page.Path, out var clicks))
            {
                var from = pages.Where(other => LinkedPages(links[other.Path], links).Contains(page.Path, StringComparer.OrdinalIgnoreCase)).Select(other => $"`{other.Name}`").Take(3).ToList();
                yield return Finding(Unreachable, page.Path, line, Severity.Warning,
                    $"No series of links from `{startName}` reaches `{page.Name}` - only {string.Join(", ", from)}, which `{startName}` does not lead to either, link to it", confidence);
                continue;
            }

            if (clicks < DeepFrom) continue;
            var path = new List<string>();
            for (string? step = page.Path; step is not null; step = cameFrom[step]) path.Insert(0, $"`{System.IO.Path.GetFileName(step)}`");
            yield return Finding(Deep, page.Path, line, Severity.Suggestion,
                $"`{page.Name}` is {clicks} clicks from `{startName}`, the fewest any series of links takes: {string.Join(" → ", path)} - a link to it from " +
                $"`{startName}` would make it 1 click (Axiom says a page {DeepFrom} clicks deep or more; that is its own choice, not a measured cost)", confidence);
        }
    }

    /// <summary>
    /// The same page named differently in the navigation of the site's pages - links in a nav element to one page with other
    /// words - and one name given to links to different pages. The name the start page gives it - or, when it gives none, the
    /// name most links give it - is taken as the page's name, and the finding is at the first link that names it otherwise.
    /// </summary>
    private static IEnumerable<AnalysisFinding> NamedDifferentlyInNavigation(IReadOnlyList<SitePage> pages, IReadOnlyDictionary<string, List<Link>> links, SitePage start)
    {
        var navigation = pages
            .SelectMany(page => links[page.Path]
                .Where(link => link.File is not null && link.Element.Ancestors().Any(above => above.Name == "nav"))
                .Select(link => (Page: page, Link: link, Words: Words(link.Element.Text))))
            .Where(each => each.Words.Length > 0)
            .ToList();

        foreach (var target in navigation.GroupBy(each => each.Link.File!, StringComparer.OrdinalIgnoreCase))
        {
            var names = target.GroupBy(each => each.Words, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(name => name.Any(each => ReferenceEquals(each.Page, start)))
                .ThenByDescending(name => name.Count())
                .ToList();
            if (names.Count < 2) continue;

            var first = names[1].First();
            var said = string.Join("; ", names.Select(name => $"\"{name.First().Words}\" on {string.Join(", ", name.Select(each => $"`{each.Page.Name}`").Distinct().Take(3))}"));
            yield return Finding(NamedDifferently, first.Page.Path, first.Link.Line, Severity.Suggestion,
                $"The site's navigation names `{System.IO.Path.GetFileName(target.Key)}` in {names.Count} ways: {said} - one name everywhere tells someone it is the same page");
        }

        foreach (var name in navigation.GroupBy(each => each.Words, StringComparer.OrdinalIgnoreCase))
        {
            var targets = name.Select(each => each.Link.File!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (targets.Count < 2) continue;

            var first = name.First();
            yield return Finding(NamedDifferently, first.Page.Path, first.Link.Line, Severity.Suggestion,
                $"\"{first.Words}\" in the site's navigation leads to {targets.Count} different pages: " +
                $"{string.Join(", ", targets.Select(target => $"`{System.IO.Path.GetFileName(target)}`").Take(4))} - one name for one page tells someone where it goes");
        }
    }

    /// <summary>A page, other than the start page, with no link out of it at all - only the browser's Back button leaves it.</summary>
    private static IEnumerable<AnalysisFinding> DeadEnds(IReadOnlyList<SitePage> pages, IReadOnlyDictionary<string, List<Link>> links, SitePage start)
    {
        foreach (var page in pages.Where(page => !ReferenceEquals(page, start) && !page.Page.RunsScripts))
        {
            if (links[page.Path].Any(link => !link.Address.TrimStart().StartsWith('#'))) continue;
            yield return Finding(DeadEnd, page.Path, TitleLine(page), Severity.Suggestion,
                $"`{page.Name}` has no link out - not to `{start.Name}` nor any other page - so only the browser's Back button leaves it");
        }
    }

    /// <summary>
    /// The first <see cref="MostPagesSaidOneByOne"/> pages of one kind, each said on its own, and the rest - a large site's
    /// many pages no link reaches - said once, together, at the start page.
    /// </summary>
    private static IEnumerable<AnalysisFinding> SaidTogetherPastTheFirst(string checkId, IReadOnlyList<AnalysisFinding> found, SitePage start)
    {
        foreach (var finding in found.Take(MostPagesSaidOneByOne)) yield return finding;
        if (found.Count <= MostPagesSaidOneByOne) yield break;

        var rest = found.Skip(MostPagesSaidOneByOne).Select(finding => $"`{System.IO.Path.GetFileName(finding.Span.File)}`").ToList();
        var named = string.Join(", ", rest.Take(3)) + (rest.Count > 3 ? $" and {rest.Count - 3} more" : "");
        var what = checkId switch
        {
            Orphaned => "no page links to",
            Unreachable => $"no series of links from `{start.Name}` reaches",
            Deep => $"{DeepFrom} clicks or more from `{start.Name}`",
            _ => "with no link out",
        };
        yield return found[0] with
        {
            Span = new SourceSpan(start.Path, TitleLine(start)),
            Message = $"{rest.Count} more pages of the site {what}, past the {MostPagesSaidOneByOne} said on their own: {named}",
        };
    }

    /// <summary>A link's words, with runs of spaces made one.</summary>
    private static string Words(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The line a finding about a whole page is put on: its title's, or its body's, or its first.</summary>
    private static int TitleLine(SitePage page) =>
        page.Page.Elements.FirstOrDefault(element => element.Name == "title")?.Line
        ?? page.Page.Elements.FirstOrDefault(element => element.Name == "body")?.Line ?? 1;

    private static AnalysisFinding Finding(string checkId, string file, int line, Severity severity, string message, Confidence confidence = Confidence.Certain) =>
        new(checkId, new SourceSpan(file, line), message, severity, confidence, FindingKind.Logic, FoundBy);
}
