using System.IO.Compression;
using System.Text.Json;

namespace FixFinder.Core.Web.Rendering;

/// <summary>
/// An element of a drawn page as it was drawn: its name, id, classes and first words; which of the elements written like it
/// it is, counted in the page's order from 1; its box on the page; what its styles came to - the browser's computed values of
/// <see cref="ElementSnapshot.Properties"/>; and, for an image, whether it failed to draw.
/// </summary>
public sealed record SnappedElement(
    string Tag, string? Id, IReadOnlyList<string> Classes, string Text, int Alike, int Occurrence,
    double Left, double Top, double Width, double Height, IReadOnlyDictionary<string, string> Styles, bool ImageBroken = false)
{
    /// <summary>What the same element is known by in another drawing of the page: how it is written, and which of those written so it is.</summary>
    public string Key => $"{Tag}#{Id}.{string.Join('.', Classes.Order(StringComparer.Ordinal))}|{Occurrence}";

    /// <summary>The element as the drawn page's checks say it.</summary>
    public DrawnElement Drawn => new(Tag, Id, Classes, Text, Alike);

    /// <summary>Whether any of it lies on a first screen of the width and height given, the page scrolled to its top.</summary>
    public bool OnFirstScreen(int width, int height) => Left < width && Top < height && Left + Width > 0 && Top + Height > 0;

    /// <summary>The element said as a selector names it, and which of those written like it it is when there are more.</summary>
    public string Said => Alike > 1 ? $"{Drawn.Said} (number {Occurrence} of {Alike} written so)" : Drawn.Said;
}

/// <summary>An element of the page at the last check that is drawn nowhere on the page now.</summary>
public sealed record ElementGone(SnappedElement Element);

/// <summary>An element drawn on the page now that the page at the last check did not have.</summary>
public sealed record ElementNew(SnappedElement Element);

/// <summary>An element drawn at another place: how far right and down it moved, in pixels - left and up when less than 0.</summary>
public sealed record ElementMoved(SnappedElement Before, SnappedElement Now)
{
    public int Across => (int)Math.Round(Now.Left - Before.Left);

    public int Down => (int)Math.Round(Now.Top - Before.Top);
}

/// <summary>An element drawn at another size: its width and height before and now, in pixels.</summary>
public sealed record ElementResized(SnappedElement Before, SnappedElement Now);

/// <summary>One of an element's styles whose computed value changed: the property, its value before and now.</summary>
public sealed record StyleChanged(SnappedElement Element, string Property, string Before, string Now);

/// <summary>How the elements of a page at one size changed since the last check's drawing of it.</summary>
public sealed record ElementChanges(
    IReadOnlyList<ElementGone> Gone, IReadOnlyList<ElementNew> New, IReadOnlyList<ElementMoved> Moved,
    IReadOnlyList<ElementResized> Resized, IReadOnlyList<StyleChanged> Restyled, IReadOnlyList<SnappedElement> ImagesBroken)
{
    public bool Any => Gone.Count + New.Count + Moved.Count + Resized.Count + Restyled.Count + ImagesBroken.Count > 0;
}

/// <summary>
/// The elements a drawn page is made of - the first <see cref="MostKept"/> drawn, in the page's order - kept beside each
/// picture of its first screen, and compared with the next check's: which went, which came, which moved, changed size or
/// were drawn with other styles. Each element is matched with the one written the same way - same name, id and classes -
/// that comes at the same place among those written so.
/// </summary>
public static class ElementSnapshot
{
    /// <summary>The most elements kept of one drawing.</summary>
    public const int MostKept = 1500;

    /// <summary>The styles kept of each element: those that decide how it looks - its colours, borders, text, spacing and whether it shows.</summary>
    public static readonly IReadOnlyList<string> Properties =
    [
        "color", "background-color", "background-image",
        "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
        "border-top-width", "border-right-width", "border-bottom-width", "border-left-width", "border-top-left-radius",
        "box-shadow", "outline-color", "outline-style", "outline-width",
        "font-family", "font-size", "font-weight", "font-style", "line-height", "letter-spacing", "text-decoration-line", "text-transform",
        "margin-top", "margin-right", "margin-bottom", "margin-left", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "opacity", "visibility", "display",
    ];

    /// <summary>The properties a change of which is a change of colour.</summary>
    public static bool IsColour(string property) => property.EndsWith("color", StringComparison.Ordinal) || property == "background-image" || property == "box-shadow";

    /// <summary>The properties a change of which is a change of how text is written.</summary>
    public static bool IsFont(string property) => property.StartsWith("font-", StringComparison.Ordinal) || property is "line-height" or "letter-spacing" or "text-decoration-line" or "text-transform";

    /// <summary>The properties a change of which is a change of spacing.</summary>
    public static bool IsSpacing(string property) => property.StartsWith("margin-", StringComparison.Ordinal) || property.StartsWith("padding-", StringComparison.Ordinal);

    /// <summary>The properties a change of which is a change of a border or an outline.</summary>
    public static bool IsBorder(string property) => property.StartsWith("border-", StringComparison.Ordinal) && !property.EndsWith("color", StringComparison.Ordinal)
                                                     || property.StartsWith("outline-", StringComparison.Ordinal) && property != "outline-color";

    /// <summary>How the elements changed from one drawing to the other.</summary>
    public static ElementChanges Compare(IReadOnlyList<SnappedElement> before, IReadOnlyList<SnappedElement> now)
    {
        var beforeByKey = before.GroupBy(element => element.Key).ToDictionary(group => group.Key, group => group.First());
        var nowByKey = now.GroupBy(element => element.Key).ToDictionary(group => group.Key, group => group.First());

        var gone = before.Where(element => !nowByKey.ContainsKey(element.Key)).Select(element => new ElementGone(element)).ToList();
        var added = now.Where(element => !beforeByKey.ContainsKey(element.Key)).Select(element => new ElementNew(element)).ToList();
        var moved = new List<ElementMoved>();
        var resized = new List<ElementResized>();
        var restyled = new List<StyleChanged>();
        var broken = new List<SnappedElement>();

        foreach (var element in now)
        {
            if (!beforeByKey.TryGetValue(element.Key, out var was)) continue;

            if (Math.Abs(element.Left - was.Left) >= 1 || Math.Abs(element.Top - was.Top) >= 1) moved.Add(new ElementMoved(was, element));
            if (Math.Abs(element.Width - was.Width) >= 1 || Math.Abs(element.Height - was.Height) >= 1) resized.Add(new ElementResized(was, element));
            foreach (var property in Properties)
            {
                var (styleBefore, styleNow) = (was.Styles.GetValueOrDefault(property), element.Styles.GetValueOrDefault(property));
                if (styleBefore is null || styleNow is null || styleBefore == styleNow) continue;
                restyled.Add(new StyleChanged(element, property, styleBefore, styleNow));
            }

            if (element.ImageBroken && !was.ImageBroken) broken.Add(element);
        }

        return new ElementChanges(gone, added, moved, resized, restyled, broken);
    }

    /// <summary>Writes a drawing's elements to a file, compressed with gzip.</summary>
    public static void Write(string file, IReadOnlyList<SnappedElement> elements)
    {
        using var stream = File.Create(file);
        using var zipped = new GZipStream(stream, CompressionLevel.Fastest);
        JsonSerializer.Serialize(zipped, elements);
    }

    /// <summary>The elements a file written by <see cref="Write"/> holds - none when there is no such file, or it cannot be read.</summary>
    public static IReadOnlyList<SnappedElement> Read(string file)
    {
        try
        {
            if (!File.Exists(file)) return [];
            using var stream = File.OpenRead(file);
            using var unzipped = new GZipStream(stream, CompressionMode.Decompress);
            return JsonSerializer.Deserialize<List<SnappedElement>>(unzipped) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            return [];
        }
    }
}
