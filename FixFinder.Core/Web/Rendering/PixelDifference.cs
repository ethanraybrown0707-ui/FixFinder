using System.Globalization;
using System.Runtime.InteropServices;

namespace FixFinder.Core.Web.Rendering;

/// <summary>One colour a changed area's pixels had, the colour they have now, and how many of them changed so - #0066ff to #0067ff, 214.</summary>
public sealed record ColourChange(string Before, string Now, int Pixels)
{
    public string Said => $"{Before} to {Now} ({Pixels.ToString("N0", CultureInfo.InvariantCulture)} {(Pixels == 1 ? "pixel" : "pixels")})";
}

/// <summary>
/// One area of a page's first screen whose pixels changed: how many, the box they lie in - its right and bottom included -
/// the colours that changed most there, and whether the change is too faint to see, kept because every pixel of the area
/// changed from one colour to the same other one.
/// </summary>
public sealed record ChangedArea(int Pixels, int Left, int Top, int Right, int Bottom, IReadOnlyList<ColourChange> Colours, bool Faint)
{
    public int Width => Right - Left + 1;

    public int Height => Bottom - Top + 1;

    public string BoxSaid => $"({Left}, {Top}) to ({Right}, {Bottom})";
}

/// <summary>
/// Two pictures of a page's first screen compared pixel by pixel, with what looks like the browser's own noise set apart:
/// the pixels that changed in a way anyone could see, in areas; those left out as the smoothing of an edge or of text
/// (anti-aliasing); those changed too faintly to see, unless an area changed from one colour to another throughout; and
/// those that differed between two drawings of the page now, which the page changes itself.
/// </summary>
public sealed record PixelComparison(
    int PixelsInAll, int Counted, int AntiAliased, int FaintLeftOut, int FaintKept, int ChangingOnItsOwn, IReadOnlyList<ChangedArea> Areas, int AreasLeftOut)
{
    /// <summary>Whether any pixel changed that was not left out as noise.</summary>
    public bool Changed => Areas.Count > 0;

    /// <summary>Every pixel that differed, noise included.</summary>
    public int Differing => Counted + AntiAliased + FaintLeftOut + FaintKept + ChangingOnItsOwn;
}

/// <summary>
/// Compares two pictures of the same size pixel by pixel, as pixelmatch does: each pair of pixels by how differently they
/// would look - the distance between them in the YIQ colour space, weighted as Kotsarenko and Ramos measured people see it
/// ("Measuring perceived color difference using YIQ NTSC transmission color space in mobile applications", 2010) - and a
/// pixel that differs by more than the threshold left out when it is the smoothing of an edge, by Vyšniauskas's test
/// ("Anti-aliased pixel and intensity slope detector", 2009): it lies between a darker and a brighter neighbour, one of
/// which has three or more neighbours of its own colour in both pictures.
/// </summary>
/// <remarks>
/// Two choices are Axiom's own. A change fainter than the threshold - one channel up or down by one - is noise when it is
/// scattered, but not when a whole area changed from one exact colour to one other: that is a colour written differently,
/// as #0066FF becoming #0067FF, so such an area of <see cref="SmallestFaintArea"/> pixels or more is kept. And a pixel that
/// changed between two drawings of the page now is the page changing itself - a clock, an animation, a random picture -
/// and is left out whatever it did since the last check.
/// </remarks>
public static class PixelDifference
{
    /// <summary>How differently two pixels must look to count as changed, from 0 to 1 - pixelmatch's own default.</summary>
    public const double Threshold = 0.1;

    /// <summary>The fewest pixels an area changed throughout from one exact colour to one other must have to be kept although the change is too faint to see.</summary>
    public const int SmallestFaintArea = 50;

    /// <summary>How far apart, in pixels, two areas of change can be and still be taken as one.</summary>
    public const int Gap = 4;

    /// <summary>The most areas a comparison keeps - the largest; the rest are counted.</summary>
    public const int AreasKept = 20;

    /// <summary>The largest YIQ distance there is, between black and white, which the threshold is squared against as pixelmatch does.</summary>
    private const double LargestDistance = 35215;

    private enum PixelChange : byte { None, Seen, Faint }

    /// <summary>
    /// The pixels that changed from <paramref name="before"/> to <paramref name="now"/>, with the noise left out - null when
    /// the two are not the same size, as then no pixel lines up with one. <paramref name="nowAgain"/>, a second picture taken
    /// now, sets apart the pixels the page changes itself.
    /// </summary>
    public static PixelComparison? Compare(Pixels before, Pixels now, Pixels? nowAgain = null)
    {
        if (before.Width != now.Width || before.Height != now.Height) return null;
        if (nowAgain is not null && (nowAgain.Width != now.Width || nowAgain.Height != now.Height)) nowAgain = null;

        var (width, height) = (now.Width, now.Height);
        var beforeWords = MemoryMarshal.Cast<byte, uint>(before.Rgba.AsSpan());
        var nowWords = MemoryMarshal.Cast<byte, uint>(now.Rgba.AsSpan());
        var againWords = nowAgain is null ? default : MemoryMarshal.Cast<byte, uint>(nowAgain.Rgba.AsSpan());
        var largestSame = LargestDistance * Threshold * Threshold;

        var changes = new PixelChange[width * height];
        int antiAliased = 0, changingOnItsOwn = 0, faint = 0;
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var at = row * width + column;
                if (beforeWords[at] == nowWords[at]) continue;
                if (nowAgain is not null && againWords[at] != nowWords[at])
                {
                    changingOnItsOwn++;
                    continue;
                }

                var distance = Distance(before.Rgba, at * 4, now.Rgba, at * 4, brightnessOnly: false);
                if (Math.Abs(distance) <= largestSame)
                {
                    changes[at] = PixelChange.Faint;
                    faint++;
                    continue;
                }

                if (IsSmoothing(before.Rgba, column, row, width, height, beforeWords, nowWords) || IsSmoothing(now.Rgba, column, row, width, height, nowWords, beforeWords))
                {
                    antiAliased++;
                    continue;
                }

                changes[at] = PixelChange.Seen;
            }
        }

        var areas = new List<ChangedArea>();
        var counted = 0;
        foreach (var area in Areas(changes, width, height, PixelChange.Seen, before, now, sameColoursOnly: false, reach: Gap))
        {
            counted += area.Pixels;
            areas.Add(area);
        }

        var faintKept = 0;
        if (faint >= SmallestFaintArea)
        {
            foreach (var area in Areas(changes, width, height, PixelChange.Faint, before, now, sameColoursOnly: true, reach: 1).Where(area => area.Pixels >= SmallestFaintArea))
            {
                faintKept += area.Pixels;
                areas.Add(area);
            }
        }

        var largestFirst = areas.OrderByDescending(area => area.Pixels).ThenBy(area => area.Top).ThenBy(area => area.Left).ToList();
        return new PixelComparison(width * height, counted, antiAliased, faint - faintKept, faintKept, changingOnItsOwn,
            [.. largestFirst.Take(AreasKept)], Math.Max(0, largestFirst.Count - AreasKept));
    }

    /// <summary>
    /// The areas of pixels of one kind of change, each with the colours that changed most in it: two pixels are in one area
    /// when they are no more than <paramref name="reach"/> pixels apart across and down - a word's letters, a button's border
    /// and its text. With <paramref name="sameColoursOnly"/> an area holds only pixels that changed between the same two colours.
    /// </summary>
    private static IEnumerable<ChangedArea> Areas(
        PixelChange[] changes, int width, int height, PixelChange kind, Pixels before, Pixels now, bool sameColoursOnly, int reach)
    {
        var taken = new bool[changes.Length];
        var waiting = new Stack<int>();
        for (var start = 0; start < changes.Length; start++)
        {
            if (changes[start] != kind || taken[start]) continue;

            var colourOfArea = sameColoursOnly ? ColourPair(before, now, start) : 0UL;
            int pixels = 0, left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
            var colours = new Dictionary<ulong, int>();
            taken[start] = true;
            waiting.Push(start);
            while (waiting.Count > 0)
            {
                var at = waiting.Pop();
                var (x, y) = (at % width, at / width);
                pixels++;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                var pair = ColourPair(before, now, at);
                colours[pair] = colours.GetValueOrDefault(pair) + 1;

                for (var aboveOrBelow = -reach; aboveOrBelow <= reach; aboveOrBelow++)
                {
                    for (var leftOrRight = -reach; leftOrRight <= reach; leftOrRight++)
                    {
                        var (nextX, nextY) = (x + leftOrRight, y + aboveOrBelow);
                        if (nextX < 0 || nextY < 0 || nextX >= width || nextY >= height) continue;
                        var next = nextY * width + nextX;
                        if (taken[next] || changes[next] != kind) continue;
                        if (sameColoursOnly && ColourPair(before, now, next) != colourOfArea) continue;
                        taken[next] = true;
                        waiting.Push(next);
                    }
                }
            }

            yield return new ChangedArea(pixels, left, top, right, bottom, MostChanged(colours), kind == PixelChange.Faint);
        }
    }

    /// <summary>The three colour changes with the most pixels, the most first.</summary>
    private static IReadOnlyList<ColourChange> MostChanged(Dictionary<ulong, int> colours) =>
        [.. colours.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Take(3)
            .Select(pair => new ColourChange(Hex((uint)(pair.Key >> 32)), Hex((uint)pair.Key), pair.Value))];

    /// <summary>The colour a pixel had and the colour it has now, as one number: red, green and blue of each, alpha left out.</summary>
    private static ulong ColourPair(Pixels before, Pixels now, int at) => ((ulong)Rgb(before.Rgba, at * 4) << 32) | Rgb(now.Rgba, at * 4);

    private static uint Rgb(byte[] rgba, int at) => (uint)(rgba[at] << 16 | rgba[at + 1] << 8 | rgba[at + 2]);

    private static string Hex(uint rgb) => "#" + rgb.ToString("x6", CultureInfo.InvariantCulture);

    /// <summary>
    /// How differently two pixels look: the squared YIQ distance between them, as Kotsarenko and Ramos weight it, negative
    /// when the second is the brighter - or only the difference in brightness. A pixel not wholly opaque is laid over white.
    /// </summary>
    internal static double Distance(byte[] first, int firstAt, byte[] second, int secondAt, bool brightnessOnly)
    {
        var (red1, green1, blue1) = OverWhite(first, firstAt);
        var (red2, green2, blue2) = OverWhite(second, secondAt);
        if (red1 == red2 && green1 == green2 && blue1 == blue2) return 0;

        var brightness1 = Brightness(red1, green1, blue1);
        var brightness2 = Brightness(red2, green2, blue2);
        var brightness = brightness1 - brightness2;
        if (brightnessOnly) return brightness;

        var inPhase = red1 * 0.59597799 - green1 * 0.2741761 - blue1 * 0.32180189 - (red2 * 0.59597799 - green2 * 0.2741761 - blue2 * 0.32180189);
        var quadrature = red1 * 0.21147017 - green1 * 0.52261711 + blue1 * 0.31114694 - (red2 * 0.21147017 - green2 * 0.52261711 + blue2 * 0.31114694);
        var distance = 0.5053 * brightness * brightness + 0.299 * inPhase * inPhase + 0.1957 * quadrature * quadrature;
        return brightness1 > brightness2 ? -distance : distance;
    }

    private static double Brightness(double red, double green, double blue) => red * 0.29889531 + green * 0.58662247 + blue * 0.11448223;

    private static (double Red, double Green, double Blue) OverWhite(byte[] rgba, int at)
    {
        var alpha = rgba[at + 3] / 255.0;
        return alpha >= 1
            ? (rgba[at], rgba[at + 1], rgba[at + 2])
            : (255 + (rgba[at] - 255) * alpha, 255 + (rgba[at + 1] - 255) * alpha, 255 + (rgba[at + 2] - 255) * alpha);
    }

    /// <summary>
    /// Whether a pixel of <paramref name="picture"/> is the smoothing of an edge, by Vyšniauskas's test: no more than two of its
    /// neighbours are its own colour, it has a darker and a brighter one, and the darkest or the brightest of them has three
    /// or more neighbours of its own colour in both pictures - a solid colour on each side of the edge.
    /// </summary>
    private static bool IsSmoothing(byte[] picture, int column, int row, int width, int height, ReadOnlySpan<uint> pictureWords, ReadOnlySpan<uint> otherWords)
    {
        var (left, top, right, bottom) = (Math.Max(column - 1, 0), Math.Max(row - 1, 0), Math.Min(column + 1, width - 1), Math.Min(row + 1, height - 1));
        var at = (row * width + column) * 4;
        var sameColour = column == left || column == right || row == top || row == bottom ? 1 : 0;
        double darkest = 0, brightest = 0;
        int darkestColumn = 0, darkestRow = 0, brightestColumn = 0, brightestRow = 0;

        for (var nextColumn = left; nextColumn <= right; nextColumn++)
        {
            for (var nextRow = top; nextRow <= bottom; nextRow++)
            {
                if (nextColumn == column && nextRow == row) continue;

                var brightness = Distance(picture, at, picture, (nextRow * width + nextColumn) * 4, brightnessOnly: true);
                if (brightness == 0)
                {
                    if (++sameColour > 2) return false;
                }
                else if (brightness < darkest)
                {
                    (darkest, darkestColumn, darkestRow) = (brightness, nextColumn, nextRow);
                }
                else if (brightness > brightest)
                {
                    (brightest, brightestColumn, brightestRow) = (brightness, nextColumn, nextRow);
                }
            }
        }

        if (darkest == 0 || brightest == 0) return false;
        return (HasThreeAlike(pictureWords, darkestColumn, darkestRow, width, height) && HasThreeAlike(otherWords, darkestColumn, darkestRow, width, height))
               || (HasThreeAlike(pictureWords, brightestColumn, brightestRow, width, height) && HasThreeAlike(otherWords, brightestColumn, brightestRow, width, height));
    }

    /// <summary>Whether three or more of a pixel's neighbours are exactly its colour - one past the picture's edge counted as one.</summary>
    private static bool HasThreeAlike(ReadOnlySpan<uint> words, int column, int row, int width, int height)
    {
        var (left, top, right, bottom) = (Math.Max(column - 1, 0), Math.Max(row - 1, 0), Math.Min(column + 1, width - 1), Math.Min(row + 1, height - 1));
        var colour = words[row * width + column];
        var alike = column == left || column == right || row == top || row == bottom ? 1 : 0;
        for (var nextColumn = left; nextColumn <= right; nextColumn++)
        {
            for (var nextRow = top; nextRow <= bottom; nextRow++)
            {
                if (nextColumn == column && nextRow == row) continue;
                if (words[nextRow * width + nextColumn] == colour && ++alike > 2) return true;
            }
        }

        return false;
    }
}
