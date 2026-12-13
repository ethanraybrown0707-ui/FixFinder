using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;
using FixFinder.Core.Web.Rendering;

namespace FixFinder.Core.Checking;

/// <summary>
/// A web page checked as it was saved is also drawn, when a Chromium browser is installed: at the four sizes, with nothing
/// fetched from the internet, measured there for the mistakes only drawing shows, and its first screen at each size kept
/// and compared with the last check's.
/// </summary>
public sealed partial class ProgramChecker
{
    /// <summary>The browser pages are drawn in - the one installed, as <see cref="Browsers.Find"/> finds it - or null to draw none.</summary>
    public string? DrawingBrowser { get; init; } = Browsers.Find();

    /// <summary>The folder the pictures of each page's first screens are kept in.</summary>
    public string SnapshotFolder { get; init; } = Snapshots.Folder;

    /// <summary>Whether the page checked was drawn at one size at least.</summary>
    private bool _pageDrawn;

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
            var (lastScreens, lastTaken) = Snapshots.Last(page, SnapshotFolder);
            var drawn = await PageDrawing.DrawAsync(browser, page, lastScreens, cancellationToken);
            foreach (var found in DrawnPageChecks.Check(drawn, source)) Add(FindingFactory.FromAnalysis(found));

            var drawnSizes = drawn.Sizes.Where(size => size.Problem is null).Select(size => size.Size.Said).ToList();
            var keptIn = drawn.Sizes.Any(size => size.FirstScreen is not null) ? Snapshots.Keep(drawn, DateTimeOffset.Now, SnapshotFolder) : null;
            foreach (var note in DrawnPageChecks.Notes(drawn, source, lastTaken, keptIn)) Note(note);

            if (drawnSizes.Count > 0)
            {
                _pageDrawn = true;
                LookedFor(CoveragePart.Running, $"Drawing it: drawn in {drawn.Browser} at {string.Join(", ", drawnSizes)}, with nothing fetched from the internet, " +
                                                "and measured there - how wide the page is against its screen, controls out of reach, text cut off and controls drawn over each other.");
            }

            foreach (var size in drawn.Sizes.Where(size => size.Problem is not null))
                NotLookedFor(CoveragePart.Running, $"Drawing it at {size.Size.Said}: {size.Problem}, so how it looks at that size was not looked at.");
        }
        catch (DevToolsException ex)
        {
            NotLookedFor(CoveragePart.Running, $"Opening it in a browser: {Browsers.NameOf(browser)} could not draw it ({ex.Message}), so it was read as it was saved, {notDrawn}");
        }
    }
}
