using System.Globalization;
using System.Runtime.CompilerServices;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// Which lines of a file hold each word: a name's lines, found without looking through the file. Worked out once for a
/// file's lines, in one pass, and kept while the lines are. A check that asks of each name in a file whether any line reads
/// it, changes it or calls it looked through every line for every name, which for a file of 24,000 lines took seconds.
/// </summary>
/// <remarks>
/// A word is a run of letters, digits and underscores with none of them on either side, as \w reads them. So a pattern that
/// has a name whole - not as a part of a longer one - can match only on the lines given for it; which of those lines it does
/// match is for the pattern to say.
/// </remarks>
internal static class WordLines
{
    /// <summary>The lines holding each word, in order: by the word as written, and by the word in any case.</summary>
    private sealed class WordsRead
    {
        public Dictionary<string, List<int>>? AsWritten;

        public Dictionary<string, List<int>>? InAnyCase;
    }

    private static readonly ConditionalWeakTable<IReadOnlyList<string>, WordsRead> ReadBefore = new();

    /// <summary>
    /// The lines that can hold a name, from the first to the last: those holding its word, or, for a name of more than one -
    /// Get-Item - the one the fewest lines hold. Every line, for a name with no word in it.
    /// </summary>
    public static IReadOnlyList<int> Holding(IReadOnlyList<string> lines, string name, bool inAnyCase = false)
    {
        var read = ReadBefore.GetOrCreateValue(lines);
        var linesOfWords = inAnyCase
            ? read.InAnyCase ??= LinesOfEachWord(lines, StringComparer.OrdinalIgnoreCase)
            : read.AsWritten ??= LinesOfEachWord(lines, StringComparer.Ordinal);

        List<int>? fewest = null;
        foreach (var (start, length) in WordsOf(name))
        {
            if (!linesOfWords.TryGetValue(name.Substring(start, length), out var holding)) return [];
            if (fewest is null || holding.Count < fewest.Count) fewest = holding;
        }

        return fewest ?? [.. Enumerable.Range(0, lines.Count)];
    }

    /// <summary>The lines from <paramref name="first"/> up to, but not including, <paramref name="end"/> that hold a name's word, in order.</summary>
    public static IEnumerable<int> HoldingBetween(IReadOnlyList<string> lines, string name, int first, int end, bool inAnyCase = false)
    {
        var holding = Holding(lines, name, inAnyCase);
        for (var at = FirstAtOrAfter(holding, first); at < holding.Count && holding[at] < end; at++) yield return holding[at];
    }

    /// <summary>Every different word of the lines from <paramref name="first"/> up to, but not including, <paramref name="end"/>.</summary>
    public static HashSet<string> Between(IReadOnlyList<string> lines, int first, int end, StringComparer comparer)
    {
        var words = new HashSet<string>(comparer);
        var bySpan = words.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var line = first; line < end; line++)
            foreach (var (start, length) in WordsOf(lines[line]))
                bySpan.Add(lines[line].AsSpan(start, length));
        return words;
    }

    private static Dictionary<string, List<int>> LinesOfEachWord(IReadOnlyList<string> lines, StringComparer comparer)
    {
        var linesOfWords = new Dictionary<string, List<int>>(comparer);
        var bySpan = linesOfWords.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var line = 0; line < lines.Count; line++)
        {
            foreach (var (start, length) in WordsOf(lines[line]))
            {
                var word = lines[line].AsSpan(start, length);
                if (!bySpan.TryGetValue(word, out var holding)) bySpan[word] = holding = [];
                if (holding.Count == 0 || holding[^1] != line) holding.Add(line);
            }
        }

        return linesOfWords;
    }

    /// <summary>Where each word of a line starts, and how long it is.</summary>
    private static IEnumerable<(int Start, int Length)> WordsOf(string text)
    {
        for (var at = 0; at < text.Length;)
        {
            if (!IsInAWord(text[at]))
            {
                at++;
                continue;
            }

            var start = at;
            while (at < text.Length && IsInAWord(text[at])) at++;
            yield return (start, at - start);
        }
    }

    /// <summary>Whether a character is one \w matches: a letter, a digit, a mark that joins a letter, or an underscore and its kind.</summary>
    private static bool IsInAWord(char character) => char.IsAscii(character)
        ? char.IsAsciiLetterOrDigit(character) || character == '_'
        : char.IsLetter(character) || char.GetUnicodeCategory(character) is
            UnicodeCategory.NonSpacingMark or UnicodeCategory.DecimalDigitNumber or UnicodeCategory.ConnectorPunctuation;

    private static int FirstAtOrAfter(IReadOnlyList<int> holding, int line)
    {
        var (low, high) = (0, holding.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (holding[middle] < line) low = middle + 1;
            else high = middle;
        }

        return low;
    }
}
