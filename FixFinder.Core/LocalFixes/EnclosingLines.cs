using System.Runtime.CompilerServices;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// The lines heading the blocks a line is in, by indentation: the nearest line above it that is indented less, then the
/// nearest above that one indented less again, and so on out to the edge of the file. Worked out once for all of a file's
/// lines, in one pass, and kept while the lines are: a check that walked up from each line it asked about went through a
/// class of 35,000 lines once for every line of it.
/// </summary>
internal static class EnclosingLines
{
    private const int None = -1;

    /// <summary>Each line's nearest less indented line above it, or <see cref="None"/>: over every line of code, and over those that are more than a { alone.</summary>
    private sealed class HeadingsRead
    {
        public int[]? OverEveryLine;

        public int[]? PastBracesAlone;
    }

    private static readonly ConditionalWeakTable<IReadOnlyList<string>, HeadingsRead> ReadBefore = new();

    /// <summary>
    /// The lines heading each block <paramref name="line"/> is in, the closest first. With <paramref name="pastBracesAlone"/>, a {
    /// on a line of its own is passed over for the line above it that it opens the block of, as C# writes it.
    /// </summary>
    public static IEnumerable<int> Of(IReadOnlyList<string> masked, int line, bool pastBracesAlone = false)
    {
        var headings = HeadingsOf(masked, pastBracesAlone);
        for (var heading = headings[line]; heading != None; heading = headings[heading]) yield return heading;
    }

    /// <summary>The line heading the closest block <paramref name="line"/> is in, or -1 when nothing above it is indented less.</summary>
    public static int Closest(IReadOnlyList<string> masked, int line) => HeadingsOf(masked, pastBracesAlone: false)[line];

    private static int[] HeadingsOf(IReadOnlyList<string> masked, bool pastBracesAlone)
    {
        var read = ReadBefore.GetOrCreateValue(masked);
        return pastBracesAlone
            ? read.PastBracesAlone ??= HeadingOfEachLine(masked, pastBracesAlone: true)
            : read.OverEveryLine ??= HeadingOfEachLine(masked, pastBracesAlone: false);
    }

    private static int[] HeadingOfEachLine(IReadOnlyList<string> masked, bool pastBracesAlone)
    {
        var headings = new int[masked.Count];
        // The lines so far that a line below could still be in the block of, each indented more than the one before it.
        var open = new List<(int Line, int Width)>();

        for (var line = 0; line < masked.Count; line++)
        {
            var text = masked[line];
            var width = WidthBeforeCode(text);
            // Nor does a line that goes on with a statement begun above it, however it is indented.
            var headsNothing = width == text.Length || pastBracesAlone && text.AsSpan(width).TrimEnd() is "{" || CodeText.GoesOnWithAStatement(text.AsSpan(width));

            var closest = open.Count - 1;
            while (closest >= 0 && open[closest].Width >= width) closest--;
            headings[line] = closest < 0 ? None : open[closest].Line;

            if (headsNothing) continue;
            open.RemoveRange(closest + 1, open.Count - closest - 1);
            open.Add((line, width));
        }

        return headings;
    }

    /// <summary>How many characters of space are before the line's code: all of them, for a line of nothing else.</summary>
    private static int WidthBeforeCode(string text) => text.Length - text.AsSpan().TrimStart().Length;
}
