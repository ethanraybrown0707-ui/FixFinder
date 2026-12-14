using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web.Rendering;

/// <summary>
/// The mistakes a page shows only when it is drawn, read from what was measured at each size: a page wider than its screen,
/// a control out of reach, text its box cuts off, and controls drawn over each other; text in too little contrast, by WCAG
/// 2.2's contrast ratio; an image of its own the browser could not draw; and, from pressing Tab through it and reading the
/// browser's accessibility tree, a control whose focus draws nothing, a control the Tab key cannot leave, and an element
/// with a role and no name to say - each said once for an element, with every size it shows at. An element is given the
/// line of its start tag only when exactly one element of the file and one of the drawn page are written like it;
/// otherwise the finding is at the body's line and says why no line is given.
/// </summary>
public static partial class DrawnPageChecks
{
    public const string WiderThanScreen = "web-wider-than-screen";
    public const string ControlOutOfReach = "web-control-out-of-reach";
    public const string TextCutOff = "web-text-cut-off";
    public const string ControlsOverlap = "web-controls-overlap";
    public const string ContrastTooLow = "web-contrast-too-low";
    public const string ImageNotDrawn = "web-image-not-drawn";
    public const string FocusNotVisible = "web-focus-not-visible";
    public const string KeyboardTrap = "web-keyboard-trap";
    public const string NoAccessibleName = "web-no-accessible-name";

    public static readonly IReadOnlyList<string> All =
        [WiderThanScreen, ControlOutOfReach, TextCutOff, ControlsOverlap, ContrastTooLow, ImageNotDrawn, FocusNotVisible, KeyboardTrap, NoAccessibleName];

    /// <summary>The static checks of a page that say what <see cref="NoAccessibleName"/> says, of the same element, from its HTML.</summary>
    public static readonly IReadOnlySet<string> NamedFromTheHtml = new HashSet<string>(StringComparer.Ordinal)
    {
        "html-image-without-alt", "html-control-without-label", "html-button-without-text", "html-link-without-text",
    };

    public const string FoundByDrawing = "the page drawn and measured in a browser";

    private const string FoundBy = FoundByDrawing;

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

        foreach (var element in drawnSizes.SelectMany(size => size.LowContrast.Select(each => (size, each))).GroupBy(pair => pair.each.Element, ByKey))
        {
            var (line, why) = Where(element.Key, page);
            var first = element.First().each;
            var measured = AtSizes(element.Select(pair => (pair.size.Size, $"{pair.each.Text} on {pair.each.Background}, {Ratio(pair.each.Ratio)}")));
            findings.Add(Finding(ContrastTooLow, source.Path, line, confidence,
                $"{element.Key.Said}{why} is text drawn in too little contrast with what is behind it: {measured} - WCAG 2.2 asks at least " +
                $"{Ratio(first.Needed)} of text its size, so people who see less sharply or less colour, or read in bright light, may not read it"));
        }

        foreach (var image in drawnSizes.SelectMany(size => size.BrokenImages.Select(each => (size, each))).GroupBy(pair => pair.each.Element, ByKey))
        {
            // A file that is not there is said by the site's checks; this is an image whose file is there and still does not draw.
            var address = image.First().each.Address;
            if (!Uri.TryCreate(address, UriKind.Absolute, out var named) || !named.IsFile || !File.Exists(named.LocalPath)) continue;
            var (line, why) = Where(image.Key, page);
            findings.Add(Finding(ImageNotDrawn, source.Path, line, confidence,
                $"{image.Key.Said}{why} names `{Path.GetFileName(named.LocalPath)}`, which is there, but the browser could not draw it at " +
                $"{Listed(image.Select(pair => pair.size.Size.Name).Distinct().ToList())} - the file is not a picture it can read, or it is damaged"));
        }

        foreach (var control in drawn.FocusNotShown.DistinctBy(each => each.Element.Key))
        {
            var (line, why) = Where(control.Element, page);
            findings.Add(Finding(FocusNotVisible, source.Path, line, confidence,
                $"{control.Element.Said}{why}: the Tab key reaches it, and being focused changes nothing drawn around it - none of its styles that " +
                "draw a focus indicator, and no pixel - so someone using the keyboard cannot see where they are"));
        }

        if (drawn.KeyboardTrap is { } trapped)
        {
            var (line, why) = Where(trapped, page);
            findings.Add(Finding(KeyboardTrap, source.Path, line, confidence,
                $"{trapped.Said}{why}: pressing Tab leaves focus on it, so someone using the keyboard cannot reach the rest of the page from it") with
            {
                Severity = Severity.Error,
            });
        }

        foreach (var nameless in drawn.Unnamed.DistinctBy(each => each.Element.Key))
        {
            var (line, why) = Where(nameless.Element, page);
            findings.Add(Finding(NoAccessibleName, source.Path, line, confidence,
                $"{nameless.Element.Said}{why} has the role {nameless.Role} and no name a screen reader can say - no text, alt, label, aria-label, " +
                $"aria-labelledby or title gives it one, so it is read out only as \"{nameless.Role}\""));
        }

        return findings;
    }

    /// <summary>A contrast ratio as the CSS check says one: 2.85 to 1, cut, not rounded, to two places - 4.499 is not 4.5.</summary>
    private static string Ratio(double ratio) => $"{(Math.Floor(ratio * 100) / 100).ToString("0.00", CultureInfo.InvariantCulture)} to 1";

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

        foreach (var size in drawn.Sizes.Where(size => size.LowContrastCount > size.LowContrast.Count))
            notes.Add($"At {size.Size.Said}, {Count(size.LowContrastCount, "piece of text was", "pieces of text were")} drawn in too little contrast; the " +
                      $"{size.LowContrast.Count} with the least are said.");
        var notMeasured = drawn.Sizes.Max(size => size.ContrastNotMeasured);
        if (notMeasured > 0)
            notes.Add($"The contrast of up to {Count(notMeasured, "piece of text", "pieces of text")} a size was not measured: it is over a picture or a gradient, " +
                      "in an element see-through as a whole, blended or filtered, has a shadow, or is in a colour CSS writes another way than rgb().");
        if (drawn.AccessibilityNotLooked is { } notLooked)
            notes.Add($"The keyboard and the accessibility tree were not looked at: {notLooked}.");
        else if (drawn.Sizes.Any(size => size.Problem is null))
        {
            var reached = drawn.ControlsTabbed == 0
                ? "no control - the page has none the keyboard reaches"
                : $"{Count(drawn.ControlsTabbed, "control", "controls")} one after another" +
                  (drawn.ControlsTabbed >= PageDrawing.MostTabbed ? $", the most Axiom presses Tab ({PageDrawing.MostTabbed})" : "");
            notes.Add($"Pressing Tab at {drawn.Sizes.First(size => size.Problem is null).Size.Said} reached {reached}, and the browser's accessibility tree was read " +
                      "for elements with a role and no name.");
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
    /// <summary>
    /// What was measured at each size, each detail once with the sizes it was measured at - several elements written alike
    /// can each give the same detail at one size, and the size is said once.
    /// </summary>
    private static string AtSizes(IEnumerable<(ScreenSize Size, string Detail)> measured) =>
        string.Join(", ", measured.GroupBy(each => each.Detail).Select(group =>
        {
            var sizes = group.Select(each => each.Size).Distinct().ToList();
            return sizes.Count == ScreenSize.FourSizes.Count
                ? $"at all four sizes {group.Key}"
                : $"at {Listed(sizes.Select(size => size.Said).ToList())} {group.Key}";
        }));

    private static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";

    private static string Listed(IReadOnlyList<string> items) => items.Count == 1 ? items[0] : string.Join(", ", items.SkipLast(1)) + " and " + items[^1];

    private static AnalysisFinding Finding(string check, string file, int line, Confidence confidence, string message) =>
        new(check, new SourceSpan(file, line), message, Severity.Warning, confidence, FindingKind.Logic, FoundBy);
}
