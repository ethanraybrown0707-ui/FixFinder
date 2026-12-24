using FixFinder.Core.Engine;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Reporting;

namespace FixFinder.Core.Checking;

/// <summary>
/// The one change FixFinder makes to a person's own code, and only when they press for it: a fix FixFinder is certain
/// solves the mistake - a copy of the program with it printed what the person said the program should print - and small,
/// at most <see cref="MostLines"/> lines taken out and as many put in. Before writing, it makes sure the file is as it was
/// when it was checked, and keeps a copy of it as it was.
/// </summary>
/// <remarks>
/// The file is written by the same SourceFile.Render that wrote the copy the fix was shown to work in, so what is written
/// is what was run, with the file's own line endings and byte order mark.
/// </remarks>
public static class OneClickFix
{
    /// <summary>The most lines a fix applied with one click may take out, and the most it may put in.</summary>
    public const int MostLines = 3;

    /// <summary>A fix written into its file: where, and where the file as it was is kept.</summary>
    public sealed record Applied(string File, int Line, string KeptAt)
    {
        /// <summary>What was written, kept so the fix can be undone; null when it could not be written down.</summary>
        public PreciseFixes.Patching.PatchJournal? Journal { get; init; }

        /// <summary>Whether the file had changed since the check, and the change was found again by the code round it.</summary>
        public bool FoundAgain { get; init; }
    }

    /// <summary>
    /// Why the finding's fix cannot be applied with one click, in words for the person; null when it can. FixFinder is
    /// certain of a fix - as the finding's Fix confidence says it - only when a copy of the program with it printed what the
    /// person said the program should print: running without the error is likely, as the program may still go wrong after.
    /// </summary>
    public static string? WhyNot(Finding finding)
    {
        if (finding.Fix is not { } fix) return "It has no change to make.";
        if (finding.InNotebook is not null) return "It is in a notebook, whose cells Axiom does not write.";
        if (fix.OnlyStopsTheFailure) return "Its change only stops the failure, and leaves what made it as it is.";
        if (FindingLayout.FixConfidence(finding) is not { Level: Confidence.Certain })
            return "Axiom is not certain its fix solves it: it is, only when a copy of the program with the fix prints what you said the program should print.";
        if (fix.RemoveCount > MostLines || fix.NewLines.Count > MostLines) return $"Its change is more than {MostLines} lines.";
        if (PreciseFixes.PreciseFixShown.Shown(finding) is { IsTheFindingsOwn: true, Status: PreciseFixes.Ranking.FixStatus.Rejected } rejected)
            return $"Axiom's checks of the fix rejected it: {rejected.StatusBecause}.";
        if (!File.Exists(fix.File)) return "Its file is not there to change.";
        return null;
    }

    /// <summary>Where the window keeps each file as it was before a fix was written into it: FixFinder's data folder, under backups.</summary>
    public static string KeptIn => Path.Combine(DataFolder.Root, "backups", "fixes");

    /// <summary>
    /// Writes the finding's fix into its file, when it can be applied with one click and the file has not been written to
    /// since <paramref name="checkedAt"/>, when its check began; the file as it was is kept first, in
    /// <paramref name="keepIn"/>. Null, with why, when it is not written.
    /// </summary>
    public static (Applied? Done, string? WhyNot) Apply(Finding finding, DateTime checkedAt, string keepIn)
    {
        if (WhyNot(finding) is { } refused) return (null, refused);
        var fix = finding.Fix!;

        // The exact change worked out when the program was checked, when the fix engine made one: it is found again in the
        // file by the code round it, even when lines above it have moved since. Without one, the file must be as it was.
        var patch = PreciseFixes.PreciseFixShown.Shown(finding) is { IsTheFindingsOwn: true, Candidate.Patch: { } made } ? made : null;
        if (patch is null)
        {
            if (File.GetLastWriteTimeUtc(fix.File) > checkedAt.ToUniversalTime())
                return (null, "The file has been changed since it was checked, so the lines this fix was worked out from may have moved. Check it again first.");

            if (SourceFile.Read(fix.File) is not { } source || fix.ApplyTo(source) is null ||
                PreciseFixes.Transformations.SourceEdits.PatchOf([(fix, source)], "reading the file's lines") is not { } fromNow)
                return (null, "The file could not be read as it was when it was checked.");
            patch = fromNow;
        }

        // Written as one change: the file as it was is kept first, and the file is written beside itself and moved over itself.
        var outcome = PreciseFixes.Patching.PatchTransaction.Apply(patch, fix.Title, keepIn);
        if (outcome.Done is not { } journal) return (null, outcome.WhyNot);

        var keptAt = journal.Files.FirstOrDefault(file => string.Equals(file.File, Path.GetFullPath(fix.File), StringComparison.OrdinalIgnoreCase))?.KeptAt ?? journal.Files[0].KeptAt;
        return (new Applied(fix.File, fix.StartLine, keptAt) { Journal = journal, FoundAgain = outcome.ChangedSinceChecked.Count > 0 }, null);
    }

    /// <summary>
    /// The finding's fix carried to every other file of the program that writes the same mistake - a misspelt name reached
    /// through a module, written in more files than the one that stopped - when the fix engine made one; null otherwise.
    /// </summary>
    public static PreciseFixes.Ranking.FixEvidence? Everywhere(Finding finding) =>
        finding.Precise?.Candidates.FirstOrDefault(candidate => candidate.Candidate.Generator == PreciseFixes.Generation.CandidateGenerator.MultiFile);

    /// <summary>
    /// Why the finding's fix cannot be applied with one click in every file that needs it, in words for the person; null when
    /// it can. The same bar as for one file - the finding's own fix is one Axiom is certain of, of at most <see cref="MostLines"/>
    /// lines - and the change in every file must have been checked in a copy of the whole program: it read and built there, the
    /// problem was no longer found, and no check failed.
    /// </summary>
    public static string? WhyNotEverywhere(Finding finding)
    {
        if (WhyNot(finding) is { } refused) return refused;
        if (Everywhere(finding) is not { } carried) return "Its change is not needed in any other file.";
        if (carried.Status is not (PreciseFixes.Ranking.FixStatus.VerifiedAgainstAvailableRequirements or PreciseFixes.Ranking.FixStatus.Validated))
            return $"Axiom's checks of the change in every file did not settle it: {carried.StatusBecause}.";
        if (carried.Candidate.Changes.Any(change => change.RemoveCount > MostLines || change.NewLines.Count > MostLines))
            return $"Its change in one of the files is more than {MostLines} lines.";
        if (carried.Candidate.Patch is null) return "Its change in every file could not be made exact.";
        if (carried.Candidate.Changes.FirstOrDefault(change => !File.Exists(change.File)) is { } missing)
            return $"{Path.GetFileName(missing.File)} is not there to change.";
        return null;
    }

    /// <summary>The finding's fix written into every file that needs it: the files, and what was written, kept so it can be undone.</summary>
    public sealed record AppliedEverywhere(IReadOnlyList<string> Files, PreciseFixes.Patching.PatchJournal Journal)
    {
        /// <summary>Whether a file had changed since the check, and its change was found again by the code round it.</summary>
        public bool FoundAgain { get; init; }
    }

    /// <summary>
    /// Writes the finding's fix into every file that needs it, as one change - every file or none - keeping each file as it was
    /// first, in <paramref name="keepIn"/>, so Undo last fix puts all of them back. Null, with why, when nothing is written.
    /// </summary>
    public static (AppliedEverywhere? Done, string? WhyNot) ApplyEverywhere(Finding finding, string keepIn)
    {
        if (WhyNotEverywhere(finding) is { } refused) return (null, refused);
        var carried = Everywhere(finding)!.Candidate;

        var outcome = PreciseFixes.Patching.PatchTransaction.Apply(carried.Patch!, carried.Title, keepIn);
        if (outcome.Done is not { } journal) return (null, outcome.WhyNot);

        var files = carried.Changes.Select(change => change.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return (new AppliedEverywhere(files, journal) { FoundAgain = outcome.ChangedSinceChecked.Count > 0 }, null);
    }

    /// <summary>
    /// Undoes the last fix applied from the window: every file it wrote put back as it was, only when each is still as the
    /// fix left it. Null, with why, when it is not undone.
    /// </summary>
    public static (PreciseFixes.Patching.PatchJournal? Undone, string? WhyNot) UndoLast(string keepIn)
    {
        if (PreciseFixes.Patching.PatchTransaction.LastApplied(keepIn) is not { } last) return (null, "No fix applied from Axiom is left to undo.");
        var outcome = PreciseFixes.Patching.PatchTransaction.Undo(last, keepIn);
        return (outcome.Done, outcome.WhyNot);
    }
}
