using FixFinder.Core.Parsing;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// What is left to put right in a copy of a program with one of its compile errors fixed. A program with two mistakes does not build
/// until both are gone, so a copy that does not build says nothing against a fix by itself: what counts is which errors it still has.
/// </summary>
internal static class ErrorsLeft
{
    /// <summary>The part of a file a change is in, and where the lines after it went.</summary>
    /// <param name="First">The first changed line, counted from 1, in the file and in the copy.</param>
    /// <param name="LastBefore">The last line of that part in the file - one before <paramref name="First"/> when lines were only added.</param>
    /// <param name="LastAfter">The last line of that part in the copy.</param>
    internal sealed record Changed(int First, int LastBefore, int LastAfter)
    {
        public static Changed Between(IReadOnlyList<string> before, IReadOnlyList<string> after)
        {
            var same = 0;
            while (same < before.Count && same < after.Count && before[same] == after[same]) same++;
            var sameAtTheEnd = 0;
            while (sameAtTheEnd < before.Count - same && sameAtTheEnd < after.Count - same && before[^(sameAtTheEnd + 1)] == after[^(sameAtTheEnd + 1)]) sameAtTheEnd++;
            return new Changed(same + 1, before.Count - sameAtTheEnd, after.Count - sameAtTheEnd);
        }

        public static Changed By(LocalFix fix) => new(fix.StartLine, fix.StartLine + fix.RemoveCount - 1, fix.StartLine + fix.NewLines.Count - 1);

        public bool HoldsInTheCopy(int line) => line >= First && line <= LastAfter;

        /// <summary>The line of the copy that a line of the file is, or null for one the change is in.</summary>
        public int? InTheCopy(int line) => line < First ? line : line > LastBefore ? line + LastAfter - LastBefore : null;
    }

    public static bool IsACompileError(ParsedError error) =>
        LocalFixEngine.IsSyntaxPhase(error) || LocalFixEngine.IsCompileError(error) || error.ExceptionType == "compile error";

    /// <summary>
    /// How many errors a copy still has when the one the change was for is gone and the change brought none of its own - or null when that
    /// is not so. An error that was not said before counts as the change's own, unless what was fixed kept the compiler from reading on.
    /// </summary>
    /// <param name="file">The name of the file that was changed.</param>
    public static int? OthersThan(ParsedError mended, IReadOnlyList<ParsedError> before, IReadOnlyList<ParsedError> after, string file, Changed changed)
    {
        if (after.Count == 0 || !IsACompileError(mended)) return null;

        var known = before.Append(mended).Select(error => PlaceOf(error, file, changed)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var itsPlace = PlaceOf(mended, file, changed);
        foreach (var error in after)
        {
            if (LineIn(error, file) is { } line && changed.HoldsInTheCopy(line)) return null;

            var place = $"{FileOf(error, file)}|{LineOf(error)}|{LocalFixEngine.KeyOf(error)}";
            if (place == itsPlace || !known.Contains(place) && !LocalFixEngine.IsSyntaxPhase(mended)) return null;
        }

        return after.Count;
    }

    /// <summary>Whether an error of the copy was there before the change, on the same line of the code.</summary>
    public static bool WasThere(ParsedError error, IReadOnlyList<ParsedError> before, string file, Changed changed)
    {
        var place = $"{FileOf(error, file)}|{LineOf(error)}|{LocalFixEngine.KeyOf(error)}";
        return before.Any(each => PlaceOf(each, file, changed) == place);
    }

    public static string Said(int others) => others == 1 ? "1 other error" : $"{others} other errors";

    /// <summary>Where an error of the program would stand in the copy, and what it says, or null for one on a line the change took out.</summary>
    private static string? PlaceOf(ParsedError error, string file, Changed changed)
    {
        var line = LineIn(error, file) is { } own ? changed.InTheCopy(own) : LineOf(error);
        return line is null && LineOf(error) is not null ? null : $"{FileOf(error, file)}|{line}|{LocalFixEngine.KeyOf(error)}";
    }

    private static int? LineOf(ParsedError error) => (error.CulpritFrame ?? error.Frames.FirstOrDefault())?.Line;

    /// <summary>The line an error is on when it is in the changed file, and null when it is in another.</summary>
    private static int? LineIn(ParsedError error, string file) => FileOf(error, file).Equals(file, StringComparison.OrdinalIgnoreCase) ? LineOf(error) : null;

    private static string FileOf(ParsedError error, string file) => Path.GetFileName((error.CulpritFrame ?? error.Frames.FirstOrDefault())?.File ?? file);
}
