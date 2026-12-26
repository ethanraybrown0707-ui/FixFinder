using FixFinder.Core.Benchmarking.Reporting;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Benchmarking.RepairValidation;

/// <summary>
/// Checks a found mistake's fix independently of how the fix engine checked it: the fix applied to a fresh copy of the
/// dataset, the copy read again at quick depth, and the findings compared with a quick reading of the copy unchanged - did
/// the finding go, and did any rule find more than before.
/// </summary>
public sealed class FixRechecker(Func<ProgramChecker> newChecker)
{
    /// <summary>What a quick reading of each entry unchanged found, by rule, so each recheck is compared with the same depth.</summary>
    private readonly Dictionary<string, IReadOnlyList<Finding>> _unchanged = new(StringComparer.OrdinalIgnoreCase);

    public async Task<FixRecheck> RecheckAsync(string copyFolder, string entryPath, Finding finding, string defectId, int tolerance, CancellationToken cancellationToken)
    {
        var changes = (finding.Precise?.OwnFix ?? finding.Precise?.Best)?.Candidate.Changes ?? (finding.Fix is { } own ? [own] : []);
        var line = finding.Line ?? 0;
        if (changes.Count == 0) return new FixRecheck(defectId, finding.RuleId, line, false, false, 0, "it has no fix to apply");

        // Only a file inside the run's own copy is changed - never one outside it, such as a dataset's file checked where it is.
        if (changes.Select(change => change.File).Append(entryPath).Any(file => !IsInside(copyFolder, file)))
            return new FixRecheck(defectId, finding.RuleId, line, false, false, 0, "its file was checked where it is, not in a copy, so the fix was not applied");

        if (!_unchanged.TryGetValue(entryPath, out var before))
            _unchanged[entryPath] = before = (await newChecker().CheckCodeAsync(Execution.TargetFactory.FromFile(entryPath), cancellationToken)).Findings;

        var fixedFolder = Path.Combine(Path.GetTempPath(), "axiom-benchmark-recheck", Guid.NewGuid().ToString("N"));
        try
        {
            CopyFolder(copyFolder, fixedFolder);
            var linesAdded = 0;
            foreach (var change in changes.GroupBy(change => change.File))
            {
                var inFixedCopy = Path.Combine(fixedFolder, Path.GetRelativePath(copyFolder, change.Key));
                var source = SourceFile.Read(inFixedCopy);
                if (source is null) return new FixRecheck(defectId, finding.RuleId, line, false, false, 0, $"{Path.GetFileName(change.Key)} could not be read in the copy");

                IReadOnlyList<string> lines = source.Lines;
                foreach (var fix in change.OrderByDescending(fix => fix.StartLine))
                {
                    var applied = fix.ApplyTo(new SourceFile
                    {
                        Path = source.Path, Lines = lines, LineEnding = source.LineEnding, EndsWithNewline = source.EndsWithNewline,
                        HasByteOrderMark = source.HasByteOrderMark,
                    });
                    if (applied is null) return new FixRecheck(defectId, finding.RuleId, line, false, false, 0, "the fix no longer fits the file");
                    linesAdded += applied.Count - lines.Count;
                    lines = applied;
                }

                await File.WriteAllBytesAsync(inFixedCopy, source.Render(lines), cancellationToken);
            }

            var fixedEntry = Path.Combine(fixedFolder, Path.GetRelativePath(copyFolder, entryPath));
            var after = (await newChecker().CheckCodeAsync(Execution.TargetFactory.FromFile(fixedEntry), cancellationToken)).Findings;
            var stillThere = after.Any(other => other.RuleId == finding.RuleId && other.Line is { } otherLine &&
                                                otherLine >= line - tolerance && otherLine <= line + tolerance + Math.Max(0, linesAdded));
            var countedBefore = before.GroupBy(each => each.RuleId).ToDictionary(group => group.Key, group => group.Count());
            var newFindings = after.GroupBy(each => each.RuleId).Sum(group => Math.Max(0, group.Count() - countedBefore.GetValueOrDefault(group.Key)));
            var said = (stillThere ? "the finding is still there" : "the finding went") +
                       (newFindings == 0 ? ", and no rule found more than before" : $", and {newFindings} more {(newFindings == 1 ? "finding" : "findings")} than before");
            return new FixRecheck(defectId, finding.RuleId, line, true, !stillThere, newFindings, said);
        }
        finally
        {
            try { Directory.Delete(fixedFolder, recursive: true); }
            catch (Exception cleanupFailure) when (cleanupFailure is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Whether a path is inside a folder, so a path relative to the folder names no place outside it.</summary>
    private static bool IsInside(string folder, string path)
    {
        var relative = Path.GetRelativePath(folder, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static void CopyFolder(string from, string to)
    {
        foreach (var folder in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
    }
}
