using System.Collections;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// A part of a file too large to read whole, cut between two members of a class or two statements of the file so no method or
/// function is ever split: its own lines, exactly as the file has them, and the lines Axiom writes round them for its
/// language's parser to read it as code of the file - the file's imports, and the classes its lines belong to.
/// </summary>
/// <param name="Number">Which part it is, from 1, in the order the file holds them.</param>
/// <param name="File">The file it is a part of, in full.</param>
/// <param name="FirstLine">The file's line number of the part's first own line.</param>
/// <param name="OwnLines">The part's own lines, as the file has them.</param>
/// <param name="Header">The lines Axiom writes before them: the file's imports, and each class open where the part starts.</param>
/// <param name="Footer">The lines Axiom writes after them: a brace for each Java class still open where the part ends; the imports a Python file makes past it.</param>
public sealed partial record FilePart(int Number, string File, int FirstLine, IReadOnlyList<string> OwnLines, IReadOnlyList<WrittenLine> Header, IReadOnlyList<WrittenLine> Footer)
{
    /// <summary>The file's line number of the part's last own line.</summary>
    public int LastLine => FirstLine + OwnLines.Count - 1;

    /// <summary>The lines written to the part's own file: the header, the own lines and the footer.</summary>
    public IReadOnlyList<string> Written() => [.. Header.Select(line => line.Text), .. OwnLines, .. Footer.Select(line => line.Text)];

    /// <summary>
    /// The file's line a line of the part's own file stands for: an own line's number in the file; for one Axiom wrote, the
    /// line the piece of it at <paramref name="column"/> is written on in the file - a field's declaration, a class's - or the
    /// innermost class's declaration when no column is known; and the line after the part's last for one the file does not
    /// have. Only an own line is in the part, so nothing found on another is kept as found in it.
    /// </summary>
    public int FileLineOf(int partLine, int column = 0)
    {
        if (WrittenAt(partLine) is { } written)
            return written.FileLineAt(column) ?? (partLine <= Header.Count ? Math.Max(FirstLine - 1, 1) : LastLine + 1);
        return FirstLine + Math.Clamp(partLine - 1 - Header.Count, 0, OwnLines.Count);
    }

    /// <summary>The line of the part's own file one of the part's own lines is written on, by its number in the file.</summary>
    public int WrittenLineOf(int ownFileLine) => ownFileLine - FirstLine + 1 + Header.Count;

    /// <summary>The line Axiom wrote at a line of the part's own file, or null when that is one of the part's own, or none.</summary>
    private WrittenLine? WrittenAt(int partLine)
    {
        if (partLine >= 1 && partLine <= Header.Count) return Header[partLine - 1];
        var inFooter = partLine - 1 - Header.Count - OwnLines.Count;
        return inFooter >= 0 && inFooter < Footer.Count ? Footer[inFooter] : null;
    }

    /// <summary>
    /// The lines of the file outside the part whose fields and imports Axiom wrote round it that hold any of the names, each
    /// with whether the part was given all of the line, so that it is known when an initialiser on it was left out as too long.
    /// </summary>
    public IReadOnlyDictionary<int, bool> DeclaringLines(IReadOnlyList<string> names)
    {
        var declaring = new Dictionary<int, bool>();
        foreach (var written in Header.Concat(Footer))
        {
            for (var index = 0; index < written.Places.Count; index++)
            {
                if (written.Places[index].IsClass) continue;
                var from = written.Places[index].Column - 1;
                var piece = written.Text[from..(index + 1 < written.Places.Count ? written.Places[index + 1].Column - 1 : written.Text.Length)];
                if (names.Any(name => Regex.IsMatch(piece, $@"(?<![\w$]){Regex.Escape(name)}(?![\w$])")))
                    declaring[written.Places[index].FileLine] = written.AsTheFileHasIt || piece.Contains('=');
            }
        }

        return declaring;
    }

    /// <summary>Whether a line of the file is one of the part's own, so a finding there was found in the part.</summary>
    public bool Holds(int fileLine) => fileLine >= FirstLine && fileLine <= LastLine;

    /// <summary>The part's own lines, by their line numbers in the file, for quoting the code a finding is about.</summary>
    public WindowLines Window() => new(FirstLine, OwnLines);

    /// <summary>
    /// A text a check wrote about the part, with every line it names given its number in the file: "line 12", "Line 12",
    /// "lines 12 and 14", "lines 12 to 20". Null when it names a line Axiom wrote that the file does not have as it is written -
    /// several of its lines joined in one, or a closing brace - which has no number of its own there.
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
                if (!Holds(fileLine) && WrittenAt(partLine) is not { AsTheFileHasIt: true }) namesAWrittenLine = true;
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
