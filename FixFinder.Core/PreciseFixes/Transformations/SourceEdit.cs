using System.Reflection;
using System.Security.Cryptography;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.PreciseFixes.Transformations;

/// <summary>How much of the code a change touches, from the least to the most.</summary>
public enum TransformationLevel
{
    /// <summary>Part of one line - `&lt;=` made `&lt;` - and the rest of the line, its comment and spacing, as they were.</summary>
    Token,

    /// <summary>Whole lines of one file put in, taken out or written again.</summary>
    Lines,

    /// <summary>Changes made together to more than one file of the program.</summary>
    MultipleFiles,
}

/// <summary>
/// One exact change to one file: the characters from <see cref="StartOffset"/> up to <see cref="EndOffset"/>, which must
/// still read <see cref="ExpectedOriginalText"/>, become <see cref="ReplacementText"/>.
/// </summary>
/// <remarks>
/// Offsets count the characters of the file's text as Axiom reads it - after any byte order mark, with the file's own line
/// endings - so a change is placed exactly, not by line number alone. <see cref="TextBefore"/> and <see cref="TextAfter"/>
/// are the characters either side as they were, so that a change can be found again when lines have been put in above it.
/// </remarks>
/// <param name="Line">The line the change starts on in the file as it was checked, for saying where it is.</param>
public sealed record SourceEdit(string FilePath, int StartOffset, int EndOffset, string ExpectedOriginalText, string ReplacementText, int Line)
{
    /// <summary>How many characters either side of a change are kept to find it again.</summary>
    public const int ContextKept = 40;

    public string TextBefore { get; init; } = "";

    public string TextAfter { get; init; } = "";

    /// <summary>Whether the change is all within one line, both as it was and as it leaves it.</summary>
    public bool WithinOneLine => !ExpectedOriginalText.Contains('\n') && !ReplacementText.Contains('\n');
}

/// <summary>
/// The exact changes a fix makes, with what each file held when they were worked out - its SHA-256 - and what worked them
/// out, so that a patch is never applied to a file that has changed under it without that being noticed.
/// </summary>
/// <param name="FileHashes">Each file's SHA-256, in hex, as it was when the changes were worked out from it.</param>
/// <param name="MadeBy">The Axiom that worked the changes out, and how it read the code: "Axiom 6.4.2, reading lines".</param>
public sealed record SourcePatch(IReadOnlyList<SourceEdit> Edits, IReadOnlyDictionary<string, string> FileHashes, string MadeBy)
{
    /// <summary>Each file the patch changes, in the order its first change comes.</summary>
    public IReadOnlyList<string> Files => [.. Edits.Select(edit => edit.FilePath).Distinct(StringComparer.OrdinalIgnoreCase)];

    public TransformationLevel Level => Files.Count > 1 ? TransformationLevel.MultipleFiles
        : Edits.Count == 1 && Edits[0].WithinOneLine ? TransformationLevel.Token
        : TransformationLevel.Lines;

    /// <summary>How the level is said in a report: "part of one line", "whole lines of one file", "3 files together".</summary>
    public string LevelSaid => Level switch
    {
        TransformationLevel.Token => "part of one line",
        TransformationLevel.Lines => "whole lines of one file",
        _ => $"{Files.Count} files together",
    };
}

/// <summary>
/// Turning Axiom's line-based fixes into exact changes, and making exact changes to text - each checked against what it
/// expects to find, and found again by the text around it when the file has moved under it.
/// </summary>
public static class SourceEdits
{
    /// <summary>What reads the code here, said with the Axiom that read it: kept with every patch.</summary>
    public static string MadeBy(string howRead) => $"Axiom {Version}, {howRead}";

    private static string Version =>
        typeof(SourceEdits).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(SourceEdits).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    /// <summary>A file's text as Axiom reads and writes it: its lines joined by its own line ending, and a last one if it had one.</summary>
    public static string TextOf(SourceFile source, IReadOnlyList<string>? lines = null) =>
        string.Join(source.LineEnding, lines ?? source.Lines) + (source.EndsWithNewline ? source.LineEnding : "");

    /// <summary>The SHA-256 of what Axiom would write for these lines - the file itself, when they are its own - in hex.</summary>
    public static string HashOf(SourceFile source, IReadOnlyList<string>? lines = null) =>
        Convert.ToHexString(SHA256.HashData(source.Render(lines ?? source.Lines)));

    /// <summary>The SHA-256 of a file's bytes as they are now, in hex; null when it cannot be read.</summary>
    public static string? HashOfFile(string path)
    {
        try
        {
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The smallest exact change that turns the file's text into what <paramref name="fix"/> leaves - the characters the two
    /// share at either end left out of it, so a change to part of a line leaves the rest of the line, its comment and its
    /// spacing, outside the change. Null when the fix does not fit the file.
    /// </summary>
    public static SourceEdit? From(LocalFix fix, SourceFile source)
    {
        if (fix.ApplyTo(source) is not { } changed) return null;
        return Between(source.Path, TextOf(source), TextOf(source, changed));
    }

    /// <summary>The smallest exact change from one text to another, or null when they are the same.</summary>
    public static SourceEdit? Between(string path, string before, string after)
    {
        if (before == after) return null;

        var shared = 0;
        var most = Math.Min(before.Length, after.Length);
        while (shared < most && before[shared] == after[shared]) shared++;

        var sharedAtTheEnd = 0;
        while (sharedAtTheEnd < most - shared && before[before.Length - 1 - sharedAtTheEnd] == after[after.Length - 1 - sharedAtTheEnd]) sharedAtTheEnd++;

        var end = before.Length - sharedAtTheEnd;
        return new SourceEdit(path, shared, end, before[shared..end], after[shared..(after.Length - sharedAtTheEnd)], LineAt(before, shared))
        {
            TextBefore = before[Math.Max(0, shared - SourceEdit.ContextKept)..shared],
            TextAfter = before[end..Math.Min(before.Length, end + SourceEdit.ContextKept)],
        };
    }

    /// <summary>The patch for one or more line-based fixes, each file's hash taken from what the fixes were worked out from.</summary>
    public static SourcePatch? PatchOf(IReadOnlyList<(LocalFix Fix, SourceFile Source)> fixes, string howRead)
    {
        var edits = new List<SourceEdit>();
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in fixes.GroupBy(item => item.Source.Path, StringComparer.OrdinalIgnoreCase))
        {
            var source = group.First().Source;
            var lines = source.Lines;

            // Several fixes to one file are made one after another, from the last line up, so each is made to lines the others
            // have not moved; the file's change is then one exact change from the file as it was to the file with all of them.
            foreach (var (fix, _) in group.OrderByDescending(item => item.Fix.StartLine))
            {
                if (fix.ApplyTo(new SourceFile { Path = source.Path, Lines = lines, LineEnding = source.LineEnding, EndsWithNewline = source.EndsWithNewline,
                        HasByteOrderMark = source.HasByteOrderMark }) is not { } next) return null;
                lines = next;
            }

            if (Between(source.Path, TextOf(source), TextOf(source, lines)) is not { } edit) continue;
            edits.Add(edit);
            hashes[source.Path] = HashOf(source);
        }

        return edits.Count == 0 ? null : new SourcePatch(edits, hashes, MadeBy(howRead));
    }

    /// <summary>
    /// Makes <paramref name="edits"/> - every one of them to the same file - to <paramref name="text"/>, the last first. Each
    /// must still find the text it expects where it expects it; failing that it is looked for by the text that was around
    /// it, and made where that is found once. Null, with why, when any of them cannot be placed, and then none is made.
    /// </summary>
    /// <param name="moved">How many of the changes were found again somewhere other than where they were worked out.</param>
    public static (string? Changed, string? WhyNot, int Moved) Apply(string text, IReadOnlyList<SourceEdit> edits)
    {
        var placed = new List<(int Start, int End, string Replacement)>();
        var moved = 0;

        foreach (var edit in edits)
        {
            if (Place(text, edit) is not { } start)
                return (null, $"the code it changes on line {edit.Line} is no longer there as it was when it was checked", 0);
            if (start != edit.StartOffset) moved++;
            placed.Add((start, start + edit.ExpectedOriginalText.Length, edit.ReplacementText));
        }

        placed.Sort((first, second) => second.Start.CompareTo(first.Start));
        for (var index = 1; index < placed.Count; index++)
        {
            if (placed[index].End > placed[index - 1].Start) return (null, "two of its changes overlap", 0);
        }

        var changed = text;
        foreach (var (start, end, replacement) in placed) changed = changed[..start] + replacement + changed[end..];
        return (changed, null, moved);
    }

    /// <summary>
    /// Where an edit's expected text starts in <paramref name="text"/>: where it was, if it is still there; else the one place
    /// it is found with the text that was either side of it; null when it is found in no place, or in more than one.
    /// </summary>
    public static int? Place(string text, SourceEdit edit)
    {
        var length = edit.EndOffset - edit.StartOffset;
        if (edit.StartOffset >= 0 && edit.EndOffset <= text.Length && length >= 0 &&
            string.CompareOrdinal(text, edit.StartOffset, edit.ExpectedOriginalText, 0, length) == 0 && length == edit.ExpectedOriginalText.Length &&
            Surrounded(text, edit.StartOffset, edit)) return edit.StartOffset;

        var anchor = edit.TextBefore + edit.ExpectedOriginalText + edit.TextAfter;
        if (anchor.Length == 0) return null;

        var first = text.IndexOf(anchor, StringComparison.Ordinal);
        if (first < 0 || text.IndexOf(anchor, first + 1, StringComparison.Ordinal) >= 0) return null;
        return first + edit.TextBefore.Length;
    }

    /// <summary>Whether the text either side of a place is what was either side of the edit when it was worked out.</summary>
    private static bool Surrounded(string text, int start, SourceEdit edit)
    {
        var before = start - edit.TextBefore.Length;
        var after = start + edit.ExpectedOriginalText.Length;
        return before >= 0 && string.CompareOrdinal(text, before, edit.TextBefore, 0, edit.TextBefore.Length) == 0 &&
               after + edit.TextAfter.Length <= text.Length && string.CompareOrdinal(text, after, edit.TextAfter, 0, edit.TextAfter.Length) == 0;
    }

    /// <summary>The line, counted from 1, that a character of the text is on.</summary>
    public static int LineAt(string text, int offset)
    {
        var line = 1;
        for (var index = 0; index < offset && index < text.Length; index++)
        {
            if (text[index] == '\n') line++;
        }

        return line;
    }
}
