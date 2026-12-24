using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;

namespace FixFinder.Core.PreciseFixes.Generation;

/// <summary>
/// A fix that changes one misspelt name reached through a module or class - `helpers.avreage` to `helpers.average`, where the
/// error said `helpers` has no `avreage` - carried to every other file of the program that writes the same `helpers.avreage`,
/// as one fix over all of them, so the program does not stop on the same missing name in the next file.
/// </summary>
/// <remarks>
/// Only a name reached through the same qualifier is carried, and only when the error names both the qualifier and the
/// missing name: a bare name could be a different thing in another file. Whether the other files' `helpers` is the same
/// module is not known from the text, so the fix is run in a copy of the whole program before it is shown as more than suggested.
/// </remarks>
public static partial class MultiFileRename
{
    /// <summary>The most other files the change is carried to.</summary>
    public const int MostFiles = 10;

    [GeneratedRegex(@"[A-Za-z_$][\w$]*")]
    private static partial Regex Identifier();

    /// <summary>The fix carried to the program's other files, when it is a change of one qualified name they write too; null otherwise.</summary>
    public static RepairCandidate? From(RepairCandidate own, FixContext context)
    {
        if (own.Changes.Count != 1 || own.Main is not { RemoveCount: 1, NewLines.Count: 1 } fix || context.Source.Line(fix.StartLine) is not { } before) return null;
        if (Renamed(before, fix.NewLines[0]) is not { } renamed) return null;

        var (qualifier, missing, replacement) = renamed;
        var error = context.Finding.Error?.Message ?? context.Finding.Found ?? context.Finding.Explanation;
        if (!Mentions(error, qualifier) || !Mentions(error, missing)) return null;

        var written = new Regex($@"(?<![\w$.]){Regex.Escape(qualifier)}\s*\.\s*{Regex.Escape(missing)}(?![\w$])");
        var changes = new List<LocalFix> { fix };
        var otherFilesChanged = 0;
        var extension = Path.GetExtension(context.Source.Path);
        foreach (var other in context.OtherFiles.Where(file => Path.GetExtension(file).Equals(extension, StringComparison.OrdinalIgnoreCase)))
        {
            if (otherFilesChanged >= MostFiles) break;
            if (SourceFile.Read(other) is not { } source) continue;
            var changesBefore = changes.Count;
            var masked = CodeText.MaskAll(source.Lines, extension.Equals(".py", StringComparison.OrdinalIgnoreCase) ? Syntax.Python : Syntax.CLike);
            for (var index = 0; index < source.Count; index++)
            {
                // Found in the line with its comments and strings blanked, so only what is code is changed: the same words in
                // a comment or a string are left as they are. Blanking keeps every character where it was.
                var line = source.Lines[index];
                if (masked[index].Length != line.Length) continue;
                var changedLine = line;
                foreach (var match in written.Matches(masked[index]).Reverse())
                {
                    var nameAt = match.Index + match.Length - missing.Length;
                    changedLine = changedLine[..nameAt] + replacement + changedLine[(match.Index + match.Length)..];
                }

                if (changedLine == line) continue;
                changes.Add(LocalFix.ReplaceLine(fix.RuleId, fix.Title, fix.Explanation, source.Path, index + 1, changedLine));
            }

            if (changes.Count > changesBefore) otherFilesChanged++;
        }

        if (changes.Count == 1) return null;

        var files = changes.Select(change => change.File).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var title = $"Change `{qualifier}.{missing}` to `{qualifier}.{replacement}` in all {files} files that write it";
        return new RepairCandidate(own.RuleId, CandidateGenerator.MultiFile, changes, title,
            $"{own.Explanation} The same `{qualifier}.{missing}` is written in {files - 1} other {(files == 2 ? "file" : "files")} of the program, which would stop on it next.",
            [$"`{qualifier}` is the same module or class in each of these files."])
        {
            OnlyStopsTheFailure = own.OnlyStopsTheFailure,
            CameFrom = own.CameFrom,
        };
    }

    /// <summary>
    /// The one name a changed line renames - the qualifier it is reached through, the name and what it becomes - when the two
    /// lines differ in that name alone; null otherwise.
    /// </summary>
    internal static (string Qualifier, string Missing, string Replacement)? Renamed(string before, string after)
    {
        var wordsBefore = Identifier().Matches(before).ToList();
        var wordsAfter = Identifier().Matches(after).ToList();
        if (wordsBefore.Count != wordsAfter.Count) return null;

        var differing = Enumerable.Range(0, wordsBefore.Count).Where(index => wordsBefore[index].Value != wordsAfter[index].Value).ToList();
        if (differing.Count != 1) return null;

        var at = differing[0];
        var (was, now) = (wordsBefore[at], wordsAfter[at]);

        // The rest of the line - every character but the name - is as it was.
        if (before[..was.Index] != after[..now.Index] || before[(was.Index + was.Length)..] != after[(now.Index + now.Length)..]) return null;

        var leading = before[..was.Index].TrimEnd();
        if (!leading.EndsWith('.') || at == 0) return null;
        var qualifier = wordsBefore[at - 1];
        if (before[(qualifier.Index + qualifier.Length)..was.Index].Trim() != ".") return null;
        return (qualifier.Value, was.Value, now.Value);
    }

    private static bool Mentions(string text, string name) => Regex.IsMatch(text, $@"(?<![\w$]){Regex.Escape(name)}(?![\w$])");
}
