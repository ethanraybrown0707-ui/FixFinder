using System.Text;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// A finding that is true only if no other line of the file names something - "no line of the file ever adds anything to
/// `visited`" - made in a part, which holds only some of the file's lines: held until the others have been looked through.
/// </summary>
/// <param name="PartNumber">The part it was made in.</param>
/// <param name="Names">The names no other line may hold.</param>
/// <param name="DeclaredOn">
/// The lines outside the part that declare fields of those names, which the part was given and its checks have read - each
/// with whether it was given all of the declaration, or, for one too long to keep, the declaration without its initialiser.
/// </param>
/// <param name="Reported">The finding, as the report says it.</param>
internal sealed record HeldFinding(int PartNumber, IReadOnlyList<string> Names, IReadOnlyDictionary<int, bool> DeclaredOn, Finding Reported);

/// <summary>
/// Looks through the lines of a file outside a part for the names a finding made in the part says no other line holds. A
/// name counts whatever it names there - another class's field of the same name too, as a check of the whole file would
/// count it - and in a text beside code, so nothing is said that another line may show to be wrong.
/// </summary>
internal static class OtherLines
{
    /// <summary>For each finding held, whether a line outside its part names what it says no other line does. The file is read once for all of them.</summary>
    public static async Task<IReadOnlyList<bool>> NameWhatEachRestsOnAsync(FileOutline outline, string commentMark, IReadOnlyList<HeldFinding> held, CancellationToken stop)
    {
        var named = new bool[held.Count];
        var waitingByName = held.SelectMany((finding, index) => finding.Names.Select(name => (Name: name, Index: index)))
            .GroupBy(waiting => waiting.Name, waiting => waiting.Index, StringComparer.Ordinal)
            .ToDictionary(waiting => waiting.Key, waiting => waiting.Distinct().ToArray(), StringComparer.Ordinal);

        await using var stream = new FileStream(outline.File, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 20);

        foreach (var part in outline.Parts)
        {
            for (var line = part.FirstLine; line <= part.LastLine; line++)
            {
                var text = await reader.ReadLineAsync(stop) ?? "";
                foreach (var index in WaitingOnANameOf(text, commentMark, waitingByName))
                {
                    var finding = held[index];
                    if (finding.PartNumber == part.Number) continue;
                    if (finding.DeclaredOn.TryGetValue(line, out var givenWhole) && (givenWhole || !text.Contains('='))) continue;
                    named[index] = true;
                }
            }
        }

        return named;
    }

    /// <summary>The findings waiting on any name a line holds.</summary>
    private static IReadOnlyList<int> WaitingOnANameOf(string text, string commentMark, Dictionary<string, int[]> waitingByName)
    {
        List<int>? found = null;
        var waitingBySpan = waitingByName.GetAlternateLookup<ReadOnlySpan<char>>();
        var code = WithoutItsComment(text, commentMark);

        for (var at = 0; at < code.Length;)
        {
            var start = at;
            while (at < code.Length && (char.IsLetterOrDigit(code[at]) || code[at] is '_' or '$')) at++;
            if (at == start)
            {
                at++;
                continue;
            }

            if (waitingBySpan.TryGetValue(code[start..at], out var waiting)) (found ??= []).AddRange(waiting);

            // def append, where a finding turns on no line making a function of the name.
            const string makesAFunction = "def ";
            if (start >= makesAFunction.Length && code[(start - makesAFunction.Length)..start].SequenceEqual(makesAFunction) &&
                waitingBySpan.TryGetValue(code[(start - makesAFunction.Length)..at], out var waitingOnAFunction))
                (found ??= []).AddRange(waitingOnAFunction);
        }

        return found ?? (IReadOnlyList<int>)[];
    }

    /// <summary>A line up to its comment - // in Java, # in Python - on a line with no text on it and no other comment ending on it, where the mark can start nothing else.</summary>
    private static ReadOnlySpan<char> WithoutItsComment(ReadOnlySpan<char> text, string commentMark)
    {
        var comment = text.IndexOf(commentMark, StringComparison.Ordinal);
        return comment < 0 || text.ContainsAny('"', '\'') || text.Contains("*/", StringComparison.Ordinal) ? text : text[..comment];
    }
}
