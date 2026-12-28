using System.Collections;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// A part of a file too large to read whole, cut between two members of a class so no method is ever split: its own lines,
/// exactly as the file has them, and - for every part but the file's first - one line before them, written by Axiom, that
/// declares the classes they belong to, and a closing brace after them for each class that goes on past the part.
/// </summary>
/// <param name="Number">Which part it is, from 1, in the order the file holds them.</param>
/// <param name="File">The file it is a part of, in full.</param>
/// <param name="FirstLine">The file's line number of the part's first own line.</param>
/// <param name="OwnLines">The part's own lines, as the file has them.</param>
/// <param name="Header">The line Axiom puts before them - the file's package and imports, and each class open where the part starts - or null for a part that starts with the file's first line.</param>
/// <param name="HeaderPlaces">Where each piece of the header starts on it, and the file's line that piece is written on: the imports, each class's declaration, each field's.</param>
/// <param name="Closers">How many classes are still open where the part ends: Axiom closes each with a brace of its own after the part's lines.</param>
public sealed partial record FilePart(int Number, string File, int FirstLine, IReadOnlyList<string> OwnLines, string? Header, IReadOnlyList<HeaderPlace> HeaderPlaces, int Closers)
{
    /// <summary>The file's line number of the part's last own line.</summary>
    public int LastLine => FirstLine + OwnLines.Count - 1;

    /// <summary>The lines written to the part's own file: the header when there is one, the own lines, and a closing brace for each class left open.</summary>
    public IReadOnlyList<string> Written()
    {
        var written = new List<string>(OwnLines.Count + 1 + Closers);
        if (Header is not null) written.Add(Header);
        written.AddRange(OwnLines);
        for (var closer = 0; closer < Closers; closer++) written.Add("}");
        return written;
    }

    /// <summary>How many lines Axiom wrote before the own lines: 1 for a header, 0 for none.</summary>
    public int HeaderCount => Header is null ? 0 : 1;

    /// <summary>
    /// The file's line a line of the part's own file stands for: an own line's number in the file; for the header, the line
    /// the piece of it at <paramref name="column"/> is written on in the file - a field's declaration, a class's - or the
    /// innermost class's declaration when no column is known; and the line after the part's last for a closing brace Axiom
    /// added. Only an own line is in the part, so nothing found on another is kept as found in it.
    /// </summary>
    public int FileLineOf(int partLine, int column = 0)
    {
        if (Header is not null && partLine == 1) return HeaderLineAt(column);
        var ownIndex = partLine - 1 - HeaderCount;
        if (ownIndex >= OwnLines.Count) return LastLine + 1;
        return FirstLine + Math.Max(ownIndex, 0);
    }

    /// <summary>The file's line the piece of the header at a column (from 1) is written on; the innermost class's for no column.</summary>
    private int HeaderLineAt(int column)
    {
        if (HeaderPlaces.Count == 0) return Math.Max(FirstLine - 1, 1);
        if (column <= 0) return HeaderPlaces.LastOrDefault(place => place.IsClass)?.FileLine ?? HeaderPlaces[^1].FileLine;
        var line = HeaderPlaces[0].FileLine;
        foreach (var place in HeaderPlaces)
        {
            if (place.Column > column) break;
            line = place.FileLine;
        }

        return line;
    }

    /// <summary>
    /// The lines of the file outside the part whose fields the header declares that hold any of the names, each with whether
    /// the header has an initialiser for it, so that it is known when one on the line itself was left out as too long.
    /// </summary>
    public IReadOnlyDictionary<int, bool> DeclaringLines(IReadOnlyList<string> names)
    {
        var declaring = new Dictionary<int, bool>();
        if (Header is not { } header) return declaring;

        for (var index = 0; index < HeaderPlaces.Count; index++)
        {
            if (HeaderPlaces[index].IsClass) continue;
            var from = HeaderPlaces[index].Column - 1;
            var piece = header[from..(index + 1 < HeaderPlaces.Count ? HeaderPlaces[index + 1].Column - 1 : header.Length)];
            if (names.Any(name => Regex.IsMatch(piece, $@"(?<![\w$]){Regex.Escape(name)}(?![\w$])")))
                declaring[HeaderPlaces[index].FileLine] = piece.Contains('=');
        }

        return declaring;
    }

    /// <summary>Whether a line of the file is one of the part's own, so a finding there was found in the part.</summary>
    public bool Holds(int fileLine) => fileLine >= FirstLine && fileLine <= LastLine;

    /// <summary>The part's own lines, by their line numbers in the file, for quoting the code a finding is about.</summary>
    public WindowLines Window() => new(FirstLine, OwnLines);

    /// <summary>
    /// A text a check wrote about the part, with every line it names given its number in the file: "line 12", "Line 12",
    /// "lines 12 and 14", "lines 12 to 20". Null when it names a line Axiom wrote - the header or the closing brace - which
    /// has no number of its own in the file.
    /// </summary>
    public string? Renumbered(string text)
    {
        var namesAWrittenLine = false;
        var renumbered = LineReference().Replace(text, reference =>
        {
            var numbers = WholeNumber().Replace(reference.Groups["numbers"].Value, number =>
            {
                if (!int.TryParse(number.Value, out var partLine)) return number.Value;
                var fileLine = FileLineOf(partLine);
                if (!Holds(fileLine)) namesAWrittenLine = true;
                return fileLine.ToString(System.Globalization.CultureInfo.InvariantCulture);
            });
            return reference.Groups["word"].Value + numbers;
        });
        return namesAWrittenLine ? null : renumbered;
    }

    /// <summary>
    /// "line" or "lines", either case, then a number and any more joined to it by a comma, "and", "or", "to" or a dash -
    /// the ways the checks name lines.
    /// </summary>
    [GeneratedRegex(@"(?<word>\b[Ll]ines?\s+)(?<numbers>\d+(?:(?:\s*,\s*|\s+and\s+|\s+or\s+|\s+to\s+|\s*[-–]\s*)\d+)*)")]
    private static partial Regex LineReference();

    [GeneratedRegex(@"\d+")]
    private static partial Regex WholeNumber();
}

/// <summary>Where a piece of a part's header starts on it, from column 1, and the file's line that piece is written on.</summary>
/// <param name="IsClass">Whether the piece is a class's declaration, rather than the imports or a field.</param>
public sealed record HeaderPlace(int Column, int FileLine, bool IsClass);

/// <summary>
/// A file's lines as far as a part holds them, by their line numbers in the file: a line of the part gives its text, any
/// other an empty one. Going through them gives the part's own lines alone, never the empty lines before them - so a
/// check looking through "every line" looks through what Axiom holds of the file, not a billion empty lines.
/// </summary>
public sealed class WindowLines(int firstLine, IReadOnlyList<string> ownLines) : IReadOnlyList<string>
{
    /// <summary>The file's line number of the first line held.</summary>
    public int FirstLine => firstLine;

    /// <summary>Where to start going through lines by number: at the first held, for a part's lines; at the first, for any other.</summary>
    public static int FirstIndexHeld(IReadOnlyList<string> lines) => lines is WindowLines window ? window.FirstLine - 1 : 0;

    /// <summary>As many lines as the file has up to the last one held, so a line is found at its own number.</summary>
    public int Count => firstLine - 1 + ownLines.Count;

    public string this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            var ownIndex = index - (firstLine - 1);
            return ownIndex >= 0 ? ownLines[ownIndex] : "";
        }
    }

    public IEnumerator<string> GetEnumerator() => ownLines.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
