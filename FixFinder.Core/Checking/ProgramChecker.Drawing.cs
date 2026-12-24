using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;
using FixFinder.Core.Web.Rendering;

namespace FixFinder.Core.Checking;

/// <summary>
/// A web page checked as it was saved is also drawn, when a Chromium browser is installed - with the pages it links to, up
/// to <see cref="MostLinkedPagesDrawn"/> - at the four sizes, with nothing fetched from the internet, measured there for the
/// mistakes only drawing shows, and its first screen and elements at each size kept and compared with the last check's.
/// </summary>
public sealed partial class ProgramChecker
{
    /// <summary>The browser pages are drawn in - the one installed, as <see cref="Browsers.Find"/> finds it - or null to draw none.</summary>
    public string? DrawingBrowser { get; init; } = Browsers.Find();

    /// <summary>The folder the pictures of each page's first screens are kept in.</summary>
    public string SnapshotFolder { get; init; } = Snapshots.Folder;

    /// <summary>Whether the page checked was drawn at one size at least.</summary>
    private bool _pageDrawn;

    /// <summary>What each page drawn changed since its last drawing, for the report - see <see cref="CheckReport.VisualChanges"/>.</summary>
    private IReadOnlyList<string> _visualChanges = [];

    /// <summary>The most pages the page checked links to that are drawn with it.</summary>
    public const int MostLinkedPagesDrawn = 8;

    /// <summary>How long drawing the page checked and those it links to may take, after which the rest are not drawn.</summary>
    public static readonly TimeSpan AllPagesTime = TimeSpan.FromSeconds(90);

    /// <summary>
    /// The page checked, then the whole pages of this computer it links to and they link to in turn, nearest first, up to
    /// <see cref="MostLinkedPagesDrawn"/> of them - each drawn too, so that what it shows only drawn is looked for there as well.
    /// </summary>
    private static List<string> PagesToDraw(string page)
    {
        var pages = new List<string> { page };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(page) };
        var waiting = new Queue<string>([page]);
        while (waiting.Count > 0 && pages.Count <= MostLinkedPagesDrawn)
        {
            if (SourceFile.Read(waiting.Dequeue()) is not { } read || WebSources.PageOf(read) is not { } written) continue;
            foreach (var link in WebSources.AddressesIn(written).Where(each => each.Element.Name is "a" or "area" && each.Attribute == "href"))
            {
                if (WebSources.FileNamed(link.Address, read.Path) is not { } linked || !WebSources.IsHtml(linked) || !File.Exists(linked) || !seen.Add(linked)) continue;
                if (SourceFile.Read(linked) is not { } linkedSource || WebSources.PageOf(linkedSource) is not { IsWholePage: true }) continue;

                pages.Add(linked);
                waiting.Enqueue(linked);
                if (pages.Count > MostLinkedPagesDrawn) break;
            }
        }

        return pages;
    }

    /// <summary>
    /// Whether a drawn finding of an element with no name is already said, of the same line, by a check reading the HTML - the
    /// static finding says the same and is kept, as it gives the fix.
    /// </summary>
    private bool SaidFromTheHtml(AnalysisFinding found)
    {
        if (found.CheckId != DrawnPageChecks.NoAccessibleName) return false;
        lock (_gate)
            return _findings.Any(finding => DrawnPageChecks.NamedFromTheHtml.Contains(finding.RuleId)
                                            && string.Equals(finding.File, found.Span.File, StringComparison.OrdinalIgnoreCase) && finding.Line == found.Span.Line);
    }

    /// <summary>
    /// Draws the page checked, when it is a whole page and a browser is installed, adding what drawing it found and noting how
    /// it was drawn - or says in the coverage why it was not drawn.
    /// </summary>
    private async Task DrawThePageAsync(LaunchPlan launch, CancellationToken cancellationToken)
    {
        const string notDrawn = "so a mistake only seeing the page drawn shows - how it looks - was not looked for.";
        if (launch.ChosenFile is { } jsx && Analysis.Frontends.JsxReader.HoldsJsx(jsx))
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: JSX is turned into JavaScript by a build tool before a browser can run it, and Axiom builds none - it was read as it was saved, {notDrawn}");
            return;
        }

        if (launch.ChosenFile is { } component && Web.VueFile.IsVue(component))
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: a Vue component is compiled to JavaScript by Vue's compiler before a browser can draw it, and Axiom compiles none - it was read as it was saved, {notDrawn}");
            return;
        }

        if (launch.ChosenFile is { } sass && SassModules.IsScss(sass))
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: a Sass stylesheet is compiled to CSS before a browser can use it, and Axiom compiles none - it was read as it was saved, {notDrawn}");
            return;
        }

        if (launch.ChosenFile is not { } page || !WebSources.IsHtml(page))
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: a stylesheet is drawn only through a page that loads it, and it was read as it was saved, {notDrawn}");
            return;
        }

        if (SourceFile.Read(page) is not { } source || WebSources.PageOf(source) is not { IsWholePage: true })
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: only a whole page - one with <html>, <head> or <body> - is drawn, and this is a part of one, read as it was saved, {notDrawn}");
            return;
        }

        if (DrawingBrowser is not { } browser)
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: no Microsoft Edge, Google Chrome or Chromium is installed - Axiom downloads none - so it was read as it was saved, {notDrawn}");
            return;
        }

        try
        {
            var pages = PagesToDraw(page);
            var drawnPages = await PageDrawing.DrawPagesAsync(browser, pages, drawnPage => Snapshots.LastDrawing(drawnPage, SnapshotFolder), cancellationToken,
                allPagesTime: AllPagesTime);
            var visualChanges = new List<string>();
            foreach (var drawn in drawnPages)
            {
                var isTheChosenPage = string.Equals(Path.GetFullPath(drawn.Page), Path.GetFullPath(page), StringComparison.OrdinalIgnoreCase);
                var drawnSource = isTheChosenPage ? source : SourceFile.Read(drawn.Page);
                if (drawnSource is null) continue;

                foreach (var found in DrawnPageChecks.Check(drawn, drawnSource).Where(found => !SaidFromTheHtml(found))) AddFoundInTheCode(FindingFactory.FromAnalysis(found));

                var keptIn = drawn.Sizes.Any(size => size.FirstScreen is not null) ? Snapshots.Keep(drawn, DateTimeOffset.Now, SnapshotFolder) : null;
                // A linked page's notes are said with its name, unless a note starts with it already.
                var name = Path.GetFileName(drawn.Page);
                foreach (var note in DrawnPageChecks.Notes(drawn, drawnSource, drawn.Last, keptIn))
                    Note(isTheChosenPage || note.StartsWith(name, StringComparison.Ordinal) ? note : $"`{name}`, a page this one links to: {note}");
                visualChanges.AddRange(VisualChanges.Said(drawn));

                var drawnSizes = drawn.Sizes.Where(size => size.Problem is null).Select(size => size.Size.Said).ToList();
                var what = isTheChosenPage ? "Drawing it" : $"Drawing `{name}`, which it links to";
                var keyboardWhat = isTheChosenPage ? "Using it" : $"Using `{name}`, which it links to,";
                if (drawnSizes.Count > 0)
                {
                    _pageDrawn = true;
                    LookedFor(CoveragePart.Running, $"{what}: drawn in {drawn.Browser} at {string.Join(", ", drawnSizes)}, with nothing fetched from the internet, " +
                                                    "and measured there - how wide the page is against its screen, controls out of reach, text cut off, controls drawn " +
                                                    "over each other, the contrast of its text, and images that do not draw" +
                                                    (drawn.Last is null ? "." : $" - and compared with its drawing at the last check, pixel by pixel and element by element."));
                    if (drawn.AccessibilityNotLooked is { } notLooked)
                        NotLookedFor(CoveragePart.Running, $"{keyboardWhat} with the keyboard and a screen reader's view: {notLooked}.");
                    else
                        LookedFor(CoveragePart.Running, $"{keyboardWhat} with the keyboard and a screen reader's view: Tab pressed through its controls - whether each shows " +
                                                        "it has the focus, and whether focus can leave each - and the browser's accessibility tree read for elements with a role and no name.");
                }

                foreach (var size in drawn.Sizes.Where(size => size.Problem is not null))
                    NotLookedFor(CoveragePart.Running, $"{what} at {size.Size.Said}: {size.Problem}, so how it looks at that size was not looked at.");
            }

            visualChanges.AddRange(VisualChanges.AcrossPages(drawnPages));
            _visualChanges = visualChanges;
            var leftOut = pages.Skip(drawnPages.Count).Select(Path.GetFileName).ToList();
            if (leftOut.Count > 0)
                NotLookedFor(CoveragePart.Running, $"Drawing {string.Join(", ", leftOut.Select(name => $"`{name}`"))}, which it links to: the pages drawn before them took " +
                                                   $"{AllPagesTime.TotalSeconds:0} seconds, the most a check gives drawing them.");
        }
        catch (DevToolsException ex)
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: {Browsers.NameOf(browser)} could not draw it ({ex.Message}), so it was read as it was saved, {notDrawn}");
        }
    }
}
