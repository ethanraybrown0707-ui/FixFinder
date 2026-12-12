using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web.Rendering;

/// <summary>
/// The mistakes a page shows only when it is drawn, read from what was measured at each size: a page wider than its screen,
/// a control out of reach, text its box cuts off, and controls drawn over each other - each said once for an element, with
/// every size it shows at. An element is given the line of its start tag only when exactly one element of the file and one
/// of the drawn page are written like it; otherwise the finding is at the body's line and says why no line is given.
/// </summary>
public static partial class DrawnPageChecks
{
    public const string WiderThanScreen = "web-wider-than-screen";
    public const string ControlOutOfReach = "web-control-out-of-reach";
    public const string TextCutOff = "web-text-cut-off";
    public const string ControlsOverlap = "web-controls-overlap";

    public static readonly IReadOnlyList<string> All = [WiderThanScreen, ControlOutOfReach, TextCutOff, ControlsOverlap];

    private const string FoundBy = "the page drawn and measured in a browser";

    /// <summary>The findings of a drawn page, read against the file it was drawn from.</summary>
    public static IReadOnlyList<AnalysisFinding> Check(DrawnPage drawn, SourceFile source)
    {
        var page = WebSources.PageOf(source) ?? HtmlPage.Read(source.Lines);
        // Measured in a browser, so certain - unless the page asked for something on the internet, which was not drawn.
        var confidence = drawn.Blocked.Count == 0 ? Confidence.Certain : Confidence.Likely;
        var findings = new List<AnalysisFinding>();
        var drawnSizes = drawn.Sizes.Where(size => size.Problem is null).ToList();

        // Wider than the screen: each element where it starts, with each size and how far it reaches.
        foreach (var element in drawnSizes.SelectMany(size => size.StickingOut.Select(each => (size, each))).GroupBy(pair => pair.each.Element, ByKey))
        {
            var (line, why) = Where(element.Key, page);
            var reaches = AtSizes(element.Select(pair => (pair.size.Size, $"to {pair.each.Right} px of {pair.size.ScreenWidth}")));
            findings.Add(Finding(WiderThanScreen, source.Path, line, confidence,
                $"{element.Key.Said}{why} reaches past the right of the screen, so the page scrolls sideways: {reaches} - it is where the page starts " +
                "being too wide, as the element it is in fits"));
        }

        foreach (var size in drawnSizes.Where(size => size.PageWidth > size.ScreenWidth + 1 && size.StickingOut.Count == 0))
        {
            findings.Add(Finding(WiderThanScreen, source.Path, BodyLine(page), confidence,
                $"at {size.Size.Said} the page is {size.PageWidth} px wide, wider than the screen's {size.ScreenWidth}, so it scrolls sideways - no " +
                "element was found reaching past the screen while the one it is in fits, so it may be a margin or a ::before or ::after"));
        }

        foreach (var element in drawnSizes.SelectMany(size => size.OutOfReach.Select(each => (size, each))).GroupBy(pair => pair.each.Element, ByKey))
        {
            var (line, why) = Where(element.Key, page);
            var first = element.First().each;
            var wholly = first.Left + first.Width <= 0 || first.Top + first.Height <= 0;
            var where = AtSizes(element.Select(pair => (pair.size.Size, Beyond(pair.each))));
            findings.Add(Finding(ControlOutOfReach, source.Path, line, confidence,
                $"{element.Key.Said}{why} is drawn where no one can scroll to it: {where} - " +
                (wholly ? "none of it can be seen or clicked" : "part of it is cut off") + ", and focusing it does not bring it back"));
        }

        foreach (var element in drawnSizes.SelectMany(size => size.CutOff.Select(each => (size, each))).GroupBy(pair => pair.each.Element, ByKey))
        {
            var (line, why) = Where(element.Key, page);
            var hidden = AtSizes(element.Select(pair => (pair.size.Size, Hidden(pair.each))));
            findings.Add(Finding(TextCutOff, source.Path, line, confidence,
                $"{element.Key.Said}{why} cuts off its own text: {hidden} - its overflow is hidden, so that text is not drawn, and no ellipsis (…) " +
                "shows that it is cut"));
        }

        foreach (var pair in drawnSizes.SelectMany(size => size.Covered.Select(each => (size, each)))
                     .GroupBy(pair => pair.each.Under.Key + "\n" + pair.each.Over.Key)
                     .Select(group => (Key: (group.First().each.Under, group.First().each.Over), Sizes: group.ToList())))
        {
            var (line, why) = Where(pair.Key.Under, page);
            var covering = AtSizes(pair.Sizes.Select(each => (each.size.Size, $"{each.each.Width}×{each.each.Height} px of it")));
            findings.Add(Finding(ControlsOverlap, source.Path, line, confidence,
                $"{pair.Key.Over.Said} is drawn over {pair.Key.Under.Said}{why}, covering {covering} - a click there reaches {pair.Key.Over.Said}, not the one under it"));
        }

        return findings;
    }

    /// <summary>What the report notes about the drawing: where and how it was drawn, what could not be, the dialogs closed, how the first screens changed and where they are kept.</summary>
    public static IReadOnlyList<string> Notes(DrawnPage drawn, SourceFile source, SnapshotTaken? last, string? keptIn)
    {
        var notes = new List<string>();
        var blocked = drawn.Blocked.Count;
        notes.Add($"{Path.GetFileName(drawn.Page)} was drawn in {drawn.Browser} with no window, at " +
                  $"{string.Join(", ", ScreenSize.FourSizes.SkipLast(1).Select(size => size.Said))} and {ScreenSize.FourSizes[^1].Said} sizes, " +
                  "with nothing fetched from the internet, and measured there." +
                  (blocked == 0 ? "" : $" It asked for {Count(blocked, "address", "addresses")} on the internet, which {(blocked == 1 ? "was" : "were")} " +
                                       $"blocked, so the page may look different where {(blocked == 1 ? "it is" : "they are")} used: " +
                                       $"{string.Join(", ", drawn.Blocked.Take(5))}{(blocked > 5 ? $" and {blocked - 5} more" : "")}."));

        foreach (var size in drawn.Sizes.Where(size => size.Problem is not null))
            notes.Add($"At {size.Size.Said} it was not drawn: {size.Problem}.");
        if (drawn.DialogsClosed > 0)
            notes.Add($"The page opened {Count(drawn.DialogsClosed, "alert, confirm or prompt dialog", "alert, confirm or prompt dialogs")} over its " +
                      $"{Count(drawn.Sizes.Count(size => size.FirstScreen is not null), "load", "loads")} - it is loaded afresh at each size - and each was closed with OK.");

        if (last is not null)
        {
            var when = last.Taken.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
            var browserChanged = last.Browser != drawn.Browser ? $" That one was drawn in {last.Browser}, so part of the change may be the browser's own." : "";
            foreach (var size in drawn.Sizes.Where(size => size.Change is not null))
            {
                var change = size.Change!;
                notes.Add($"At {size.Size.Said} the first screen is not the same as the last check's, taken {when}: " +
                          $"{change.PixelsChanged.ToString("N0", CultureInfo.InvariantCulture)} of {change.PixelsInAll.ToString("N0", CultureInfo.InvariantCulture)} " +
                          $"pixels changed, from ({change.Left}, {change.Top}) to ({change.Right}, {change.Bottom})" +
                          (change.DrawnThere is { } there ? $", all within {there.Said}" : "") + "." + browserChanged);
            }

            var same = drawn.Sizes.Where(size => size.FirstScreen is not null && size.Change is null).Select(size => size.Size.Said).ToList();
            if (same.Count > 0)
                notes.Add($"At {Listed(same)} the first screen is the same as the last check's, taken {when}, pixel for pixel.");
        }

        if (keptIn is not null)
            notes.Add($"The first screen at each size is kept in {keptIn}, for the next check of the page to compare with.");
        return notes;
    }

    /// <summary>The line of an element's start tag when exactly one element of the file and one of the drawn page are written like it, and else the body's line with why no line is given.</summary>
    private static (int Line, string Why) Where(DrawnElement element, HtmlPage page)
    {
        List<HtmlElement> written;
        if (element.Id is { Length: > 0 } id)
        {
            written = page.Elements.Where(each => each.Attribute("id") == id).ToList();
            if (written.Count == 1 && written[0].Name == element.Tag) return (written[0].Line, "");
        }
        else
        {
            var classes = element.Classes.Order(StringComparer.Ordinal).ToList();
            written = page.Elements.Where(each => each.Name == element.Tag && ClassesOf(each).SequenceEqual(classes)).ToList();
            if (written.Count == 1 && element.Alike == 1) return (written[0].Line, "");
        }

        var why = written.Count switch
        {
            0 => " (not written in the file as it is drawn - a script made or changed it - so no line is given)",
            1 => $" (the drawn page has {element.Alike} elements like it, so which is meant is not known, and no line is given)",
            _ => $" (the file has {written.Count} elements written like it, so no line is given)",
        };
        return (BodyLine(page), why);
    }

    /// <summary>Elements compared by how they are said, as the same element drawn at two sizes is two records whose class lists are not the same list.</summary>
    private static readonly IEqualityComparer<DrawnElement> ByKey = EqualityComparer<DrawnElement>.Create((first, second) => first?.Key == second?.Key, element => element.Key.GetHashCode());

    private static IEnumerable<string> ClassesOf(HtmlElement element) =>
        (element.Attribute("class") ?? "").Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private static int BodyLine(HtmlPage page) => page.Elements.FirstOrDefault(element => element.Name == "body")?.Line ?? 1;

    private static string Beyond(OutOfReach control) => (control.Left < -1, control.Top < -1) switch
    {
        (true, true) => $"{-control.Left} px left of the page and {-control.Top} px above it",
        (true, false) => $"{-control.Left} px left of the page",
        _ => $"{-control.Top} px above the page",
    };

    private static string Hidden(CutOff cut) => (cut.HiddenAcross > 0, cut.LinesHidden > 0) switch
    {
        (true, true) => $"{cut.HiddenAcross} px of a line past its edge and {Count(cut.LinesHidden, "line", "lines")} below it",
        (true, false) => $"{cut.HiddenAcross} px of a line past its edge",
        _ => $"{Count(cut.LinesHidden, "line", "lines")} below its bottom",
    };

    /// <summary>
    /// What was measured at each size, each detail said once with the sizes it was measured at - "at all four sizes 151 px of
    /// a line past its edge", or "at tablet (768×1024) to 908 px of 768, at phone (390×844) to 908 px of 390".
    /// </summary>
    private static string AtSizes(IEnumerable<(ScreenSize Size, string Detail)> measured) =>
        string.Join(", ", measured.GroupBy(each => each.Detail).Select(group =>
            group.Count() == ScreenSize.FourSizes.Count
                ? $"at all four sizes {group.Key}"
                : $"at {Listed(group.Select(each => each.Size.Said).ToList())} {group.Key}"));

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    private static string Listed(IReadOnlyList<string> items) => items.Count == 1 ? items[0] : string.Join(", ", items.SkipLast(1)) + " and " + items[^1];

    private static AnalysisFinding Finding(string check, string file, int line, Confidence confidence, string message) =>
        new(check, new SourceSpan(file, line), message, Severity.Warning, confidence, FindingKind.Logic, FoundBy);
}
