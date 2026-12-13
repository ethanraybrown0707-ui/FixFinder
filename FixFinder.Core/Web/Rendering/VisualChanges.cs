using System.Globalization;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Web.Rendering;

/// <summary>What a difference since the last drawing is taken for, by what changed around it - see <see cref="VisualChanges.Judge"/>.</summary>
public enum DifferenceKind
{
    /// <summary>The page was drawn in another browser, or on another version of Windows, which draw text and edges their own way.</summary>
    Expected,

    /// <summary>Drawn the same way, and none of the page's own files changed: something else changed how it is drawn.</summary>
    Possible,

    /// <summary>Drawn the same way, and a file of the page's own changed since.</summary>
    Confirmed,
}

/// <summary>How sure Axiom is that a difference came from the page's own files - see <see cref="VisualChanges.Judge"/>.</summary>
public enum DifferenceConfidence { Low, Medium, High, VeryHigh }

/// <summary>How much a difference changes the page - see <see cref="VisualChanges.SeverityOf"/>.</summary>
public enum ChangeSeverity { Low, Medium, High }

/// <summary>
/// How a page's drawing changed since the last check's, said for a report: what kind of difference it is and how sure Axiom
/// is it came from the page's own files, by stated rules; the changes of style grouped by what changed - one line for a
/// colour that changed in seventeen elements at four sizes - each followed to the declaration that gave it; the elements that
/// went, came, moved or changed size; the pixels no element's change accounts for; and the noise left out.
/// </summary>
/// <remarks>
/// The rules. A difference is <see cref="DifferenceKind.Expected"/>, with low confidence that the page's files made it, when
/// the page was drawn then in another browser or version of one, or on another version of Windows. Otherwise it is
/// <see cref="DifferenceKind.Confirmed"/> when a file of the page's own - the page, or a stylesheet, script or picture it
/// loaded - changed since: high confidence, or very high when a declaration whose value changed in such a file was followed
/// from a style that changed. Otherwise it is <see cref="DifferenceKind.Possible"/>, medium confidence: none of its files
/// changed, so something else did - a script drawing by the date or at random, a font installed or taken away. How severe
/// a change is: high when an element drawn then is drawn nowhere now, or an image no longer draws; medium when elements
/// moved, changed size or were added; low when only colours, text, borders or spacing changed where they were.
/// </remarks>
public static partial class VisualChanges
{
    /// <summary>The most elements, groups or areas said of one kind before the rest are counted.</summary>
    private const int MostSaid = 5;

    /// <summary>The fewest areas one colour change must be found in to be said as a colour the page uses throughout - a theme colour.</summary>
    public const int ThemeAreas = 3;

    /// <summary>What a change of style is grouped by: the property - its four sides taken as one - and its value before and now.</summary>
    public static string GroupKeyOf(StyleChanged change) => $"{Family(change.Property)}|{change.Before}|{change.Now}";

    /// <summary>A property with its side taken out - border-top-color as border-color, margin-left as margin - so a change on all four sides is one.</summary>
    public static string Family(string property) => SideOfBox().Replace(property, "");

    /// <summary>The files of the page's own that changed since the last check, came or went - null when the last check kept no record of them.</summary>
    public static IReadOnlyList<string>? FilesChanged(DrawnPage drawn)
    {
        if (drawn.Last?.Files is not { } before) return null;

        var now = drawn.LoadedFiles.Prepend(drawn.Page).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var changed = new List<string>();
        foreach (var file in now)
        {
            if (!before.TryGetValue(file, out var hashThen)) changed.Add(file);
            else if (Snapshots.HashOf(file) != hashThen) changed.Add(file);
        }

        changed.AddRange(before.Keys.Where(file => !now.Contains(file, StringComparer.OrdinalIgnoreCase)));
        return changed;
    }

    /// <summary>What kind of difference a page's is, how sure Axiom is that its own files made it, and why - by the rules above.</summary>
    public static (DifferenceKind Kind, DifferenceConfidence Confidence, string Why) Judge(DrawnPage drawn)
    {
        var last = drawn.Last!;
        var changed = FilesChanged(drawn);
        var browserDiffers = last.Browser != drawn.Browser;
        var systemDiffers = last.System is not null && last.System != drawn.System;
        if (browserDiffers || systemDiffers)
        {
            var then = last.System is null ? last.Browser : $"{last.Browser} on {last.System}";
            return (DifferenceKind.Expected, DifferenceConfidence.Low,
                $"it was drawn then in {then}, and now in {drawn.Browser} on {drawn.System} - a browser or a system can draw text, edges and fonts its own way" +
                (changed is { Count: > 0 } ? $"; {Listed(changed.Select(Path.GetFileName).ToList()!)} changed too" : ""));
        }

        if (changed is null)
            return (DifferenceKind.Possible, DifferenceConfidence.Medium,
                "the last drawing was kept by an earlier Axiom, which kept no record of the page's files, so whether they changed is not known");

        if (changed.Count == 0)
            return (DifferenceKind.Possible, DifferenceConfidence.Medium,
                "none of the page's own files changed, and it was drawn in the same browser on the same system - so something else changed how it is " +
                "drawn: a script drawing by the date or at random, or a font installed or taken away");

        var traced = drawn.Sizes.SelectMany(size => size.Traces).Any(trace => ChangedStep(trace) is not null);
        return (DifferenceKind.Confirmed, traced ? DifferenceConfidence.VeryHigh : DifferenceConfidence.High,
            $"{Listed(changed.Select(file => $"`{Path.GetFileName(file)}`").ToList())} changed since then" +
            (traced ? ", and a declaration whose value changed in it was followed from a style that changed" : ""));
    }

    /// <summary>How severe a page's change is, by the rule above.</summary>
    public static ChangeSeverity SeverityOf(DrawnPage drawn)
    {
        var changes = drawn.Sizes.Select(size => size.ElementChanges).OfType<ElementChanges>().ToList();
        if (changes.Any(change => change.Gone.Count > 0 || change.ImagesBroken.Count > 0)) return ChangeSeverity.High;
        if (changes.Any(change => change.Moved.Count > 0 || change.Resized.Count > 0 || change.New.Count > 0)) return ChangeSeverity.Medium;
        return ChangeSeverity.Low;
    }

    /// <summary>The first step of a trace whose declaration's value changed since the last check, with its value then and now - or null.</summary>
    public static (StyleStep Step, string Was, string Is)? ChangedStep(TracedChange traced)
    {
        for (var index = 0; index < traced.Trace.Steps.Count; index++)
        {
            if (traced.WasBefore[index] is { } was && traced.IsNow[index] is { } now && was != now)
                return (traced.Trace.Steps[index], was, now);
        }

        return null;
    }

    /// <summary>Whether any size of a page drawn now differs from its last drawing - in pixels past the noise, or in its elements.</summary>
    public static bool Changed(DrawnPage drawn) =>
        drawn.Sizes.Any(size => size.Comparison is { Changed: true } || size.ElementChanges is { Any: true });

    /// <summary>The lines a report gives a page's changes since its last drawing - none when it was not drawn before.</summary>
    public static IReadOnlyList<string> Said(DrawnPage drawn)
    {
        if (drawn.Last is not { } last || !drawn.Sizes.Any(size => size.Comparison is not null || size.ElementChanges is not null)) return [];

        var name = Path.GetFileName(drawn.Page);
        var when = last.Taken.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        var lines = new List<string>();
        var noise = Noise(drawn);
        if (!Changed(drawn))
        {
            lines.Add($"`{name}` against its drawing of {when}: the same at every size compared - no pixel changed but noise, and no element went, came, " +
                      "moved, or changed size or style." + (noise is null ? "" : $" {noise}"));
            return lines;
        }

        var (kind, confidence, why) = Judge(drawn);
        var changedAt = drawn.Sizes.Where(size => size.Comparison is { Changed: true } || size.ElementChanges is { Any: true }).Select(size => size.Size.Name).ToList();
        var severity = SeverityOf(drawn);
        lines.Add($"`{name}` against its drawing of {when}: changed at {Listed(changedAt)} - {Article(kind)} {KindSaid(kind)} difference, " +
                  $"{ConfidenceSaid(confidence)} confidence that the page's own files made it: {why}. Severity {severity.ToString().ToLowerInvariant()}: " +
                  severity switch
                  {
                      ChangeSeverity.High => "an element drawn then is drawn nowhere now, or an image no longer draws.",
                      ChangeSeverity.Medium => "elements moved, changed size or were added.",
                      _ => "only colours, text, borders or spacing changed where they were.",
                  });

        lines.AddRange(StylesSaid(drawn));
        lines.AddRange(ElementsSaid(drawn));
        lines.AddRange(PixelsSaid(drawn));
        if (noise is not null) lines.Add(noise);
        return lines;
    }

    /// <summary>
    /// Lines for what changed the same way on more than one page: a declaration whose value changed, said once with every
    /// page it changed, and a colour that changed to the same other colour on more than one page.
    /// </summary>
    public static IReadOnlyList<string> AcrossPages(IReadOnlyList<DrawnPage> pages)
    {
        if (pages.Count < 2) return [];

        var lines = new List<string>();
        var declarations = pages
            .SelectMany(page => page.Sizes.SelectMany(size => size.Traces).Select(trace => (Page: page, Trace: trace, Changed: ChangedStep(trace))))
            .Where(each => each.Changed is not null)
            .GroupBy(each => (File: Path.GetFullPath(each.Changed!.Value.Step.File).ToLowerInvariant(), each.Changed!.Value.Step.Selector, each.Changed!.Value.Step.Property,
                each.Changed!.Value.Was, each.Changed!.Value.Is))
            .Select(group => (group.Key, Pages: group.Select(each => each.Page).DistinctBy(page => page.Page).ToList(),
                Elements: group.Sum(each => ElementsOfGroup(each.Page, each.Trace.GroupKey))))
            .Where(group => group.Pages.Count >= 2);
        foreach (var (key, changedPages, elements) in declarations)
        {
            lines.Add($"Across pages: `{Path.GetFileName(key.File)}`, `{key.Selector}` - `{key.Property}` went from `{key.Was}` to `{key.Is}` since the last check, " +
                      $"changing how {Count(elements, "element is", "elements are")} drawn on {changedPages.Count} pages: " +
                      $"{Listed(changedPages.Select(page => $"`{Path.GetFileName(page.Page)}`").ToList())} - one change to put right, or to keep.");
        }

        var colours = pages
            .SelectMany(page => page.Sizes.Where(size => size.Comparison is not null)
                .SelectMany(size => size.Comparison!.Areas.Where(area => area.Colours.Count > 0).Select(area => (Page: page.Page, Colour: area.Colours[0]))))
            .GroupBy(each => (each.Colour.Before, each.Colour.Now))
            .Select(group => (group.Key, Pages: group.Select(each => each.Page).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Pixels: group.Sum(each => each.Colour.Pixels)))
            .Where(group => group.Pages.Count >= 2)
            .OrderByDescending(group => group.Pixels)
            .Take(MostSaid);
        foreach (var (key, colourPages, pixels) in colours)
        {
            lines.Add($"Across pages: the same colour change, {key.Before} to {key.Now}, on {colourPages.Count} pages - " +
                      $"{Listed(colourPages.Select(page => $"`{Path.GetFileName(page)}`").ToList())} - {Count(pixels, "pixel", "pixels")} in all: a colour the site " +
                      "uses in many places changed.");
        }

        return lines;
    }

    /// <summary>How many elements changed in one group of style changes on a page, over every size.</summary>
    private static int ElementsOfGroup(DrawnPage page, string groupKey) =>
        page.Sizes.Select(size => size.ElementChanges).OfType<ElementChanges>()
            .SelectMany(changes => changes.Restyled.Where(change => GroupKeyOf(change) == groupKey).Select(change => change.Element.Key))
            .Distinct(StringComparer.Ordinal).Count();

    /// <summary>The changes of style, one line a group - the property, its value before and now, the elements and the sizes - with where it was followed to.</summary>
    private static IEnumerable<string> StylesSaid(DrawnPage drawn)
    {
        var groups = drawn.Sizes
            .Where(size => size.ElementChanges is not null)
            .SelectMany(size => size.ElementChanges!.Restyled.Select(change => (Size: size.Size, Change: change)))
            .GroupBy(each => GroupKeyOf(each.Change))
            .OrderByDescending(group => group.Select(each => each.Change.Element.Key).Distinct().Count())
            .ToList();
        var traces = drawn.Sizes.SelectMany(size => size.Traces).GroupBy(trace => trace.GroupKey).ToDictionary(group => group.Key, group => group.First());

        foreach (var group in groups.Take(MostSaid * 2))
        {
            var first = group.First().Change;
            var elements = group.Select(each => each.Change.Element).DistinctBy(element => element.Key).ToList();
            var sizes = group.Select(each => each.Size.Name).Distinct().ToList();
            var property = Family(first.Property);
            var line = $"{Kind(first.Property)}: {ElementsListed(elements)} - `{property}` went from `{WithHex(first.Before)}` to `{WithHex(first.Now)}`, at {Listed(sizes)}.";
            if (traces.TryGetValue(group.Key, out var traced)) line += " " + TraceSaid(traced);
            yield return line;
        }

        if (groups.Count > MostSaid * 2)
            yield return $"And {Count(groups.Count - MostSaid * 2, "other change of style", "other changes of style")}, each said in the elements kept with the pictures.";
    }

    /// <summary>Where a change of style was followed to, and what its declarations were at the last check.</summary>
    private static string TraceSaid(TracedChange traced)
    {
        if (traced.Trace.Steps.Count == 0) return $"Not followed to a declaration: {traced.Trace.NotFollowed}.";

        var chain = string.Join(", then ", traced.Trace.Steps.Select(step => step.Said));
        var said = $"It comes from {chain}";
        if (traced.Trace.NotFollowed is { } stopped) said += $" ({stopped})";
        if (ChangedStep(traced) is { } changed)
            return said + $" - and `{changed.Step.Property}` there was `{changed.Was}` at the last check: that is the change.";
        if (traced.WasBefore.All(was => was is null))
            return said + " - no copy of those files was kept at the last check, so what they said then is not known.";
        return said + " - none of these declarations changed since the last check, so something else did: a rule added, taken away or matching it now that did not.";
    }

    /// <summary>The elements that went, came, moved, changed size or stopped drawing their image.</summary>
    private static IEnumerable<string> ElementsSaid(DrawnPage drawn)
    {
        var compared = drawn.Sizes.Where(size => size.ElementChanges is not null).ToList();

        var gone = compared.SelectMany(size => size.ElementChanges!.Gone.Select(each => (size.Size, each.Element))).GroupBy(each => each.Element.Key).ToList();
        foreach (var element in gone.Take(MostSaid))
            yield return $"Gone: {element.First().Element.Said} was drawn at {Listed(element.Select(each => each.Size.Name).ToList())} at the last check, and is drawn nowhere on the page now.";
        if (gone.Count > MostSaid) yield return $"And {Count(gone.Count - MostSaid, "other element", "other elements")} gone.";

        var added = compared.SelectMany(size => size.ElementChanges!.New.Select(each => (size.Size, each.Element))).GroupBy(each => each.Element.Key).ToList();
        foreach (var element in added.Take(MostSaid))
            yield return $"New: {element.First().Element.Said} is drawn at {Listed(element.Select(each => each.Size.Name).ToList())}, and was not at the last check.";
        if (added.Count > MostSaid) yield return $"And {Count(added.Count - MostSaid, "other new element", "other new elements")}.";

        var perSize = new List<(ScreenSize Size, string Kind, string Said)>();
        foreach (var size in compared)
        {
            var changes = size.ElementChanges!;
            foreach (var shift in changes.Moved.GroupBy(move => (move.Across, move.Down)).OrderByDescending(group => group.Count()).Take(3))
            {
                var firstMoved = shift.OrderBy(move => move.Now.Top).ThenBy(move => move.Now.Left).First();
                var (topBefore, topNow) = (shift.Min(move => move.Before.Top), shift.Min(move => move.Now.Top));
                var pushedBy = changes.New.Select(each => each.Element).Where(element => element.Top + element.Height <= topNow + 1)
                    .Select(element => $"{element.Said}, new, above them")
                    .Concat(changes.Gone.Select(each => each.Element).Where(element => element.Top + element.Height <= topBefore + 1)
                        .Select(element => $"{element.Said}, gone from above them"))
                    .Concat(changes.Resized.Where(each => each.Now.Top + each.Now.Height <= topNow + 1 && Math.Abs(each.Now.Height - each.Before.Height) >= 1)
                        .Where(each => !Holds(each, changes))
                        .Select(each => $"{each.Now.Said}, which went from {Math.Round(each.Before.Height)} to {Math.Round(each.Now.Height)} px tall"))
                    .FirstOrDefault();
                perSize.Add((size.Size, "Moved", $"{Count(shift.Count(), "element", "elements")} moved {Offset(shift.Key.Across, shift.Key.Down)}, " +
                                                 $"{firstMoved.Now.Said} first among them" + (pushedBy is null ? "." : $" - after {pushedBy}.")));
            }

            var holding = changes.Resized.Where(each => Holds(each, changes)).ToList();
            foreach (var resized in changes.Resized.Except(holding).OrderByDescending(each => Math.Abs(each.Now.Width * each.Now.Height - each.Before.Width * each.Before.Height)).Take(3))
                perSize.Add((size.Size, "Resized", $"{resized.Now.Said} went from {Math.Round(resized.Before.Width)}×{Math.Round(resized.Before.Height)} " +
                                                   $"to {Math.Round(resized.Now.Width)}×{Math.Round(resized.Now.Height)} px."));
            if (holding.Count > 0)
                perSize.Add((size.Size, "Resized", $"{ElementsListed([.. holding.Select(each => each.Now)])}, which {(holding.Count == 1 ? "holds" : "hold")} what changed, " +
                                                   "changed size with it."));

            foreach (var broken in changes.ImagesBroken.Take(MostSaid))
                perSize.Add((size.Size, "Broken image", $"{broken.Said} drew its picture at the last check, and the browser cannot draw it now."));
        }

        foreach (var line in AcrossSizes(perSize)) yield return line;
    }

    /// <summary>
    /// Lines said of each size, one for each thing said, with every size it was said of - "Moved: at all four sizes, 5 elements
    /// moved 34 px up" - so a change seen the same at each size is one line, not four.
    /// </summary>
    private static IEnumerable<string> AcrossSizes(IEnumerable<(ScreenSize Size, string Kind, string Said)> perSize)
    {
        foreach (var same in perSize.GroupBy(each => (each.Kind, each.Said)))
        {
            var sizes = same.Select(each => each.Size).Distinct().ToList();
            var sizesSaid = sizes.Count == ScreenSize.FourSizes.Count ? "all four sizes" : Listed(sizes.Select(size => size.Name).ToList());
            yield return $"{same.Key.Kind}: at {sizesSaid}, {same.Key.Said}";
        }
    }

    /// <summary>
    /// Whether an element that changed size holds another that went, came, moved or changed size - and so changed size with
    /// it, as a page's body does when a paragraph in it goes.
    /// </summary>
    private static bool Holds(ElementResized holder, ElementChanges changes) =>
        changes.Gone.Any(each => Contains(holder.Before, each.Element))
        || changes.New.Any(each => Contains(holder.Now, each.Element))
        || changes.Moved.Any(each => Contains(holder.Now, each.Now) || Contains(holder.Before, each.Before))
        || changes.Resized.Any(each => !ReferenceEquals(each, holder) && Contains(holder.Now, each.Now) && each.Now.Width * each.Now.Height < holder.Now.Width * holder.Now.Height);

    /// <summary>Whether one element's box holds another's, to within a pixel.</summary>
    private static bool Contains(SnappedElement outer, SnappedElement inner) =>
        outer.Left <= inner.Left + 1 && outer.Top <= inner.Top + 1
        && outer.Left + outer.Width >= inner.Left + inner.Width - 1 && outer.Top + outer.Height >= inner.Top + inner.Height - 1;

    /// <summary>
    /// The areas of pixels that changed where no element's kept style or box changed - in what an element draws itself: text, a
    /// picture, a canvas - each with the element it lies in, the colour that changed most there and what kind of area it is;
    /// and a colour change found in <see cref="ThemeAreas"/> such areas or more at one size said once, as a colour used
    /// throughout. An area an element's own change accounts for is said with that change, not here.
    /// </summary>
    private static IEnumerable<string> PixelsSaid(DrawnPage drawn)
    {
        var unexplained = new List<(ScreenSize Size, ChangedArea Area)>();
        var perSize = new List<(ScreenSize Size, string Kind, string Said)>();
        foreach (var size in drawn.Sizes.Where(size => size.Comparison is { Changed: true }))
        {
            var restyled = size.ElementChanges?.Restyled.Select(change => change.Element.Key).ToHashSet(StringComparer.Ordinal) ?? [];
            var boxesThatChanged = BoxesThatChanged(size.ElementChanges);
            var said = 0;
            foreach (var area in size.Comparison!.Areas)
            {
                var inside = SmallestAround(size.Elements, area);
                if (inside is not null && restyled.Contains(inside.Key)) continue;
                if (boxesThatChanged.Any(box => Overlaps(box, area))) continue;
                unexplained.Add((size.Size, area));
                if (said++ >= MostSaid) continue;

                var where = inside is null ? "" : $", within {inside.Said}";
                var what = area.Faint
                    ? $"a change of colour too faint to see - every pixel went from {area.Colours[0].Before} to {area.Colours[0].Now}"
                    : $"mostly {area.Colours[0].Said}";
                perSize.Add((size.Size, "Pixels", $"{Count(area.Pixels, "pixel", "pixels")} changed from {area.BoxSaid}{where}{AreaKind(area, inside)}: {what} - " +
                                                  "no element there moved, or changed size or style, so it is in what an element draws itself: its text, a picture or a canvas."));
            }

            if (size.Comparison.AreasLeftOut > 0)
                perSize.Add((size.Size, "Pixels", $"{Count(size.Comparison.AreasLeftOut, "smaller area", "smaller areas")} of pixels changed too."));
        }

        foreach (var line in AcrossSizes(perSize)) yield return line;

        var themes = unexplained.Where(each => each.Area.Colours.Count > 0)
            .GroupBy(each => (each.Area.Colours[0].Before, each.Area.Colours[0].Now))
            .Select(group => (group.Key, Most: group.GroupBy(each => each.Size).MaxBy(atSize => atSize.Count())!))
            .Where(theme => theme.Most.Count() >= ThemeAreas)
            .OrderByDescending(theme => theme.Most.Count())
            .Take(3);
        foreach (var (colours, most) in themes)
        {
            yield return $"The same colour change, {colours.Before} to {colours.Now}, in {most.Count()} separate areas at {most.Key.Name} that no element's change " +
                         "accounts for - a colour the page uses in many places, as a theme colour, changed.";
        }
    }

    /// <summary>
    /// Where the elements that went, came, moved or changed size are, or were - the pixels there changed with them; an element
    /// that changed size only around another is left out, as its box would take in every change inside it.
    /// </summary>
    private static List<SnappedElement> BoxesThatChanged(ElementChanges? changes)
    {
        if (changes is null) return [];
        return [.. changes.Gone.Select(each => each.Element)
            .Concat(changes.New.Select(each => each.Element))
            .Concat(changes.Moved.SelectMany(each => new[] { each.Before, each.Now }))
            .Concat(changes.Resized.Where(each => !Holds(each, changes)).SelectMany(each => new[] { each.Before, each.Now }))
            .Concat(changes.ImagesBroken)];
    }

    /// <summary>Whether an area of pixels and an element's box share any pixel.</summary>
    private static bool Overlaps(SnappedElement box, ChangedArea area) =>
        box.Width > 0 && box.Height > 0
        && box.Left <= area.Right && box.Left + box.Width >= area.Left && box.Top <= area.Bottom && box.Top + box.Height >= area.Top;

    /// <summary>The smallest element drawn now whose box holds an area, the body left out.</summary>
    private static SnappedElement? SmallestAround(IReadOnlyList<SnappedElement> elements, ChangedArea area) =>
        elements.Where(element => element.Tag != "body"
                                  && element.Left <= area.Left + 1 && element.Top <= area.Top + 1
                                  && element.Left + element.Width >= area.Right - 1 && element.Top + element.Height >= area.Bottom - 1)
            .MinBy(element => element.Width * element.Height);

    /// <summary>What kind of area of pixels it is, as Phase 6 of the roadmap names them: on a border, or in a picture or an icon.</summary>
    private static string AreaKind(ChangedArea area, SnappedElement? inside)
    {
        if (inside is null) return "";
        if (inside.Tag is "img" or "svg" or "picture" or "canvas" or "video"
            || (inside.Width <= 64 && inside.Height <= 64 && inside.Styles.GetValueOrDefault("background-image") is { } picture && picture != "none"))
            return " - in a picture or icon";

        var border = new[] { "border-top-width", "border-right-width", "border-bottom-width", "border-left-width" }
            .Select(side => double.TryParse(inside.Styles.GetValueOrDefault(side)?.Replace("px", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var width) ? width : 0)
            .Max();
        if (border <= 0) return "";
        var band = border + 1;
        var onTheEdge = area.Left <= inside.Left + band || area.Top <= inside.Top + band
                        || area.Right >= inside.Left + inside.Width - band || area.Bottom >= inside.Top + inside.Height - band;
        var thin = area.Width <= band * 2 || area.Height <= band * 2;
        return onTheEdge && thin ? " - on its border" : "";
    }

    /// <summary>The pixels left out as noise, over every size compared - null when there were none.</summary>
    private static string? Noise(DrawnPage drawn)
    {
        var compared = drawn.Sizes.Select(size => size.Comparison).OfType<PixelComparison>().ToList();
        var (smoothing, faint, moving) = (compared.Sum(each => each.AntiAliased), compared.Sum(each => each.FaintLeftOut), compared.Sum(each => each.ChangingOnItsOwn));
        if (smoothing + faint + moving == 0) return null;

        var parts = new List<string>();
        if (smoothing > 0) parts.Add($"{Count(smoothing, "pixel", "pixels")} of smoothing at edges and text (anti-aliasing)");
        if (faint > 0) parts.Add($"{Count(faint, "pixel", "pixels")} changed too faintly to see, and not as one colour over an area");
        if (moving > 0) parts.Add($"{Count(moving, "pixel", "pixels")} that changed between two drawings of the page now - it changes itself there");
        return $"Left out as noise: {Listed(parts)}.";
    }

    private static string Kind(string property) =>
        ElementSnapshot.IsColour(property) ? "Colour" : ElementSnapshot.IsFont(property) ? "Text" : ElementSnapshot.IsSpacing(property) ? "Spacing"
        : ElementSnapshot.IsBorder(property) ? "Border" : "Style";

    private static string ElementsListed(IReadOnlyList<SnappedElement> elements) =>
        elements.Count <= 3
            ? Listed(elements.Select(element => element.Said).ToList())
            : $"{string.Join(", ", elements.Take(3).Select(element => element.Said))} and {elements.Count - 3} more";

    /// <summary>A computed colour with its hexadecimal written after it - rgb(0, 102, 255) as rgb(0, 102, 255) (#0066ff) - and anything else as it is.</summary>
    private static string WithHex(string value)
    {
        var match = RgbColour().Match(value);
        if (!match.Success) return value;
        var channels = new[] { "red", "green", "blue" }.Select(channel => (int)Math.Round(double.Parse(match.Groups[channel].Value, CultureInfo.InvariantCulture))).ToList();
        return $"{value} (#{channels[0]:x2}{channels[1]:x2}{channels[2]:x2})";
    }

    private static string Offset(int across, int down)
    {
        var parts = new List<string>();
        if (down != 0) parts.Add($"{Math.Abs(down)} px {(down > 0 ? "down" : "up")}");
        if (across != 0) parts.Add($"{Math.Abs(across)} px {(across > 0 ? "right" : "left")}");
        return string.Join(" and ", parts);
    }

    private static string KindSaid(DifferenceKind kind) => kind.ToString().ToLowerInvariant();

    private static string Article(DifferenceKind kind) => kind == DifferenceKind.Expected ? "an" : "a";

    private static string ConfidenceSaid(DifferenceConfidence confidence) => confidence == DifferenceConfidence.VeryHigh ? "very high" : confidence.ToString().ToLowerInvariant();

    private static string Count(int count, string one, string many) => $"{count.ToString("N0", CultureInfo.InvariantCulture)} {(count == 1 ? one : many)}";

    private static string Listed(IReadOnlyList<string> items) =>
        items.Count switch { 0 => "", 1 => items[0], _ => string.Join(", ", items.SkipLast(1)) + " and " + items[^1] };

    [GeneratedRegex(@"-(top|right|bottom|left)(?=-|$)")]
    private static partial Regex SideOfBox();

    [GeneratedRegex(@"^rgba?\((?<red>[\d.]+),\s*(?<green>[\d.]+),\s*(?<blue>[\d.]+)")]
    private static partial Regex RgbColour();
}
