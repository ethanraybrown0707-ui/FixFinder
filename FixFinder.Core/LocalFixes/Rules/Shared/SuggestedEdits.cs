using System.Text;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>What a compiler counts the columns of its suggested edits in.</summary>
internal enum ColumnsOf
{
    /// <summary>Unicode's characters, as rustc does: a letter outside the basic plane is one, not the two units .NET keeps it as.</summary>
    Characters,

    /// <summary>The bytes of the line in UTF-8, as swiftc does: é is two.</summary>
    Bytes,
}

/// <summary>Makes the edits a compiler suggested to the lines they are on, as one change.</summary>
internal static class SuggestedEdits
{
    /// <summary>The change, or null when the edits are not all in this file, are not where the file has text, or change nothing.</summary>
    public static LocalFix? Made(SourceFile source, SuggestedChange suggestion, ColumnsOf columns, string ruleId, string title, string explanation)
    {
        var first = suggestion.Edits.Min(edit => edit.LineStart);
        var last = suggestion.Edits.Max(edit => edit.LineEnd);

        // An edit that takes a whole line away ends at the start of the next, which a file's last line does not have.
        if (first < 1 || last > source.Lines.Count + 1) return null;
        last = Math.Min(last, source.Lines.Count);

        var original = string.Join("\n", source.Lines.Skip(first - 1).Take(last - first + 1));
        var changed = new StringBuilder(original);

        // From the last edit to the first, so the places of those still to make do not move.
        foreach (var edit in suggestion.Edits.OrderByDescending(edit => edit.LineStart).ThenByDescending(edit => edit.ColumnStart))
        {
            if (OffsetOf(source, first, edit.LineStart, edit.ColumnStart, columns) is not { } start ||
                OffsetOf(source, first, edit.LineEnd, edit.ColumnEnd, columns) is not { } end || end < start)
                return null;

            changed.Remove(start, end - start).Insert(start, edit.Replacement);
        }

        var newLines = changed.ToString().Split('\n');
        if (string.Join("\n", newLines) == original) return null;

        return new LocalFix { RuleId = ruleId, Title = title, Explanation = explanation, File = source.Path, StartLine = first, RemoveCount = last - first + 1, NewLines = newLines };
    }

    /// <summary>Where a line and a column, both counted from 1, fall in the lines joined from <paramref name="first"/>, each followed by \n.</summary>
    private static int? OffsetOf(SourceFile source, int first, int line, int column, ColumnsOf columns)
    {
        if (line < first) return null;

        var offset = 0;
        for (var number = first; number < line && number <= source.Lines.Count; number++) offset += source.Lines[number - 1].Length + 1;
        if (line > source.Lines.Count) return column == 1 ? offset - 1 : null;

        return OffsetIn(source.Lines[line - 1], column, columns) is { } within ? offset + within : null;
    }

    /// <summary>Where a column, counted from 1, falls in a line as .NET counts it; or null when the line is shorter.</summary>
    public static int? OffsetIn(string line, int column, ColumnsOf columns)
    {
        var (counted, at) = (1, 0);
        while (counted < column && at < line.Length)
        {
            var letter = char.IsHighSurrogate(line[at]) && at + 1 < line.Length && char.IsLowSurrogate(line[at + 1]) ? 2 : 1;
            counted += columns == ColumnsOf.Bytes ? Encoding.UTF8.GetByteCount(line.AsSpan(at, letter)) : 1;
            at += letter;
        }

        return counted == column ? at : null;
    }
}
