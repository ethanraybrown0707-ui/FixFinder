namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>Where a piece of a line Axiom writes round a part starts on it, from column 1, and the file's line that piece is written on.</summary>
/// <param name="IsClass">Whether the piece is a class's declaration, rather than the imports or a field.</param>
public sealed record HeaderPlace(int Column, int FileLine, bool IsClass);

/// <summary>
/// A line Axiom writes before or after a part's own, for its language's parser to read the part as code of the file: the
/// file's imports, a class whose body goes on into the part, a brace that closes one going on past it.
/// </summary>
/// <param name="Text">The line as it is written.</param>
/// <param name="Places">Where each piece of it starts, and the file's line that piece is written on; none for a line the file does not have.</param>
/// <param name="AsTheFileHasIt">Whether it is one line of the file, letter for letter, so the number that line has in the file can be said of it.</param>
public sealed record WrittenLine(string Text, IReadOnlyList<HeaderPlace> Places, bool AsTheFileHasIt = false)
{
    /// <summary>A brace that closes a class whose body goes on past the part.</summary>
    public static WrittenLine ClosingBrace { get; } = new("}", []);

    /// <summary>One line of the file, as it is there.</summary>
    public static WrittenLine Of(KeptLine kept, bool isClass) => new(kept.Text, [new HeaderPlace(1, kept.Line, isClass)], AsTheFileHasIt: true);

    /// <summary>
    /// The file's line the piece at a column (from 1) is written on; the innermost class's for no column; null for a line the
    /// file does not have.
    /// </summary>
    public int? FileLineAt(int column)
    {
        if (Places.Count == 0) return null;
        if (column <= 0) return Places.LastOrDefault(place => place.IsClass)?.FileLine ?? Places[^1].FileLine;
        var line = Places[0].FileLine;
        foreach (var place in Places)
        {
            if (place.Column > column) break;
            line = place.FileLine;
        }

        return line;
    }
}

/// <summary>A line of a file kept to be written round a part that does not hold it, as the file has it, with its number there.</summary>
public sealed record KeptLine(string Text, int Line);
