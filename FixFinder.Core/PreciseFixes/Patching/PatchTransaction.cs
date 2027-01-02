using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FixFinder.Core.Engine;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Transformations;

namespace FixFinder.Core.PreciseFixes.Patching;

/// <summary>One file a fix wrote: where the file as it was is kept, and the SHA-256 of its bytes before and after.</summary>
public sealed record JournalFile(string File, string KeptAt, string HashBefore, string HashAfter);

/// <summary>
/// What one applied fix wrote, kept beside the copies of the files as they were, so the fix can be undone: every file it
/// changed, when, and whether it has been undone.
/// </summary>
public sealed record PatchJournal(string Id, DateTime When, string Title, IReadOnlyList<JournalFile> Files)
{
    public DateTime? UndoneAt { get; init; }
}

/// <summary>What applying or undoing came to: the journal when it was done, or why it was not.</summary>
/// <param name="ChangedSinceChecked">Files that had been changed since the check, whose changes were found again by the code round them.</param>
public sealed record PatchOutcome(PatchJournal? Done, string? WhyNot, IReadOnlyList<string> ChangedSinceChecked);

/// <summary>
/// Writes a fix into the person's own files - only when they press for it - as one change: every file it changes, or none.
/// Before writing, each file is read as it is now and each change found in it - where it was when the program was checked,
/// or, when the file has changed since, by the code that was round it, found once - and a copy of each file is kept. Each
/// file is written next to itself first and then moved over itself, and if any of them cannot be, every one already
/// written is put back as it was.
/// </summary>
/// <remarks>
/// A file is written with its own line ending, byte order mark and last line ending, as Axiom read it. A file whose lines end
/// in more than one way is written with the way most of them end, as the one-click fix always wrote it.
/// </remarks>
public static class PatchTransaction
{
    /// <summary>Where the journals of the applied fixes are kept: beside the copies of the files, in a folder of their own.</summary>
    public static string JournalIn(string keepIn) => Path.Combine(keepIn, "journal");

    /// <summary>Writes a patch into its files, all or none, after keeping each as it was in <paramref name="keepIn"/>.</summary>
    /// <param name="title">The fix, as the person was shown it: kept in the journal so an undo can say what it undoes.</param>
    public static PatchOutcome Apply(SourcePatch patch, string title, string keepIn)
    {
        // Every change is worked out against every file as it is now before anything is written, so a change that no longer
        // fits stops the whole fix with nothing touched.
        var planned = new List<(string File, byte[] Before, byte[] After)>();
        var changedSince = new List<string>();
        foreach (var file in patch.Files)
        {
            if (SourceFile.Read(file) is not { } source) return Refused($"{Path.GetFileName(file)} could not be read.");
            if (patch.FileHashes.TryGetValue(file, out var hashWhenChecked) && SourceEdits.HashOf(source) != hashWhenChecked)
                changedSince.Add(file);

            var edits = patch.Edits.Where(edit => string.Equals(edit.FilePath, file, StringComparison.OrdinalIgnoreCase)).ToList();
            var (changed, whyNot, _) = SourceEdits.Apply(SourceEdits.TextOf(source), edits);
            if (changed is null) return Refused($"In {Path.GetFileName(file)}, {whyNot}. Check it again first.");

            byte[] before;
            try
            {
                before = File.ReadAllBytes(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Refused($"{Path.GetFileName(file)} could not be read: {ex.Message}");
            }

            var encoding = new UTF8Encoding(source.HasByteOrderMark);
            planned.Add((file, before, [.. encoding.GetPreamble(), .. encoding.GetBytes(changed)]));
        }

        if (planned.Count == 0) return Refused("It changes nothing.");

        var journalFiles = new List<JournalFile>();
        var written = new List<(string File, string KeptAt)>();
        try
        {
            Directory.CreateDirectory(keepIn);
            foreach (var (file, before, after) in planned)
            {
                var keptAt = KeepCopy(file, before, keepIn);
                journalFiles.Add(new JournalFile(file, keptAt, Hash(before), Hash(after)));
            }

            foreach (var (file, _, after) in planned)
            {
                WriteOver(file, after);
                written.Add((file, journalFiles.First(entry => entry.File == file).KeptAt));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Every file written is put back from its copy; the copies stay where they are, and the note says where.
            var notPutBack = PutBack(written);
            var one = planned.Count == 1;
            var couldNot = $"The {(one ? "file" : "files")} could not be written: {ex.Message}";
            var keptAt = string.Join("; ", journalFiles.Select(entry => entry.KeptAt));
            return Refused(notPutBack.Count > 0
                ? $"{couldNot} These could not be put back as they were, and are kept as they were at: {string.Join("; ", notPutBack)}"
                : journalFiles.Count == 0 ? couldNot
                : $"{couldNot} Nothing was changed. The {(one ? "file as it was is" : "files as they were are")} kept at {keptAt}.");
        }

        var journal = new PatchJournal(JournalId(journalFiles), DateTime.Now, title, journalFiles);
        SaveJournal(journal, keepIn);
        return new PatchOutcome(journal, null, changedSince);
    }

    /// <summary>
    /// Puts every file an applied fix wrote back as it was - only when each is still as the fix left it, so nothing written
    /// since is lost - and marks the fix as undone. Null journal, with why, when it is not undone.
    /// </summary>
    public static PatchOutcome Undo(PatchJournal journal, string keepIn)
    {
        if (journal.UndoneAt is not null) return Refused("It has already been undone.");

        foreach (var entry in journal.Files)
        {
            if (SourceEdits.HashOfFile(entry.File) != entry.HashAfter)
                return Refused($"{Path.GetFileName(entry.File)} has been changed since the fix was applied, so putting it back would lose that. " +
                               $"The file as it was before the fix is kept at {entry.KeptAt}.");
            if (!File.Exists(entry.KeptAt)) return Refused($"The copy of {Path.GetFileName(entry.File)} as it was is no longer at {entry.KeptAt}.");
        }

        var notPutBack = PutBack([.. journal.Files.Select(entry => (entry.File, entry.KeptAt))]);
        if (notPutBack.Count > 0)
            return Refused("These could not be put back as they were, and are kept as they were at: " + string.Join("; ", notPutBack));

        var undone = journal with { UndoneAt = DateTime.Now };
        SaveJournal(undone, keepIn);
        return new PatchOutcome(undone, null, []);
    }

    /// <summary>The newest fix applied from <paramref name="keepIn"/> that has not been undone; null when there is none.</summary>
    public static PatchJournal? LastApplied(string keepIn) =>
        Journals(keepIn).Where(journal => journal.UndoneAt is null).OrderByDescending(journal => journal.When).FirstOrDefault();

    /// <summary>Every journal kept in <paramref name="keepIn"/>; one that cannot be read is left out.</summary>
    public static IReadOnlyList<PatchJournal> Journals(string keepIn)
    {
        var folder = JournalIn(keepIn);
        if (!Directory.Exists(folder)) return [];

        var journals = new List<PatchJournal>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                if (JsonSerializer.Deserialize<PatchJournal>(File.ReadAllText(file), JsonOptions.Default) is { } journal) journals.Add(journal);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // A journal that cannot be read is one fix that cannot be undone from here; the others still can.
            }
        }

        return journals;
    }

    /// <summary>The SHA-256 of bytes, in hex.</summary>
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static PatchOutcome Refused(string why) => new(null, why, []);

    /// <summary>Keeps a copy of a file's bytes in the folder, named by when and its name; a second in the same second is kept beside the first.</summary>
    private static string KeepCopy(string file, byte[] bytes, string keepIn)
    {
        var stamp = $"{DateTime.Now:yyyy-MM-dd-HHmmss}-{Path.GetFileName(file)}";
        var keepAt = Path.Combine(keepIn, stamp);
        for (var again = 2; File.Exists(keepAt); again++) keepAt = Path.Combine(keepIn, $"{again}-{stamp}");
        File.WriteAllBytes(keepAt, bytes);
        return keepAt;
    }

    /// <summary>Writes bytes next to the file first and then moves them over it, so the file is never left half written.</summary>
    private static void WriteOver(string file, byte[] bytes)
    {
        var next = file + ".axiom-writing";
        try
        {
            File.WriteAllBytes(next, bytes);
            if (!OperatingSystem.IsWindows() && File.Exists(file))
            {
                // Linux and macOS would put a new file over one nobody may write to, and would forget that a script can be run.
                if (File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)) throw new UnauthorizedAccessException($"Access to the path '{file}' is denied: it is read-only.");
                File.SetUnixFileMode(next, File.GetUnixFileMode(file));
            }

            File.Move(next, file, overwrite: true);
        }
        finally
        {
            // What was written beside the file is never left there, even when moving it over the file failed.
            try
            {
                if (File.Exists(next)) File.Delete(next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left beside the file, named for Axiom, only when Windows will not let it be deleted.
            }
        }
    }

    /// <summary>Puts each file back from its kept copy, and gives back those it could not - each with where its copy is.</summary>
    private static IReadOnlyList<string> PutBack(IReadOnlyList<(string File, string KeptAt)> files)
    {
        var notPutBack = new List<string>();
        foreach (var (file, keptAt) in files)
        {
            try
            {
                WriteOver(file, File.ReadAllBytes(keptAt));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                notPutBack.Add($"{Path.GetFileName(file)} at {keptAt}");
            }
        }

        return notPutBack;
    }

    private static string JournalId(IReadOnlyList<JournalFile> files) =>
        $"{DateTime.Now:yyyy-MM-dd-HHmmss}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", files.Select(file => file.File + file.HashAfter)))))[..8]}";

    /// <summary>Writes the journal down; a journal that cannot be written leaves the fix applied, and only its undo from the window lost.</summary>
    private static void SaveJournal(PatchJournal journal, string keepIn)
    {
        try
        {
            Directory.CreateDirectory(JournalIn(keepIn));
            File.WriteAllText(Path.Combine(JournalIn(keepIn), journal.Id + ".json"), JsonSerializer.Serialize(journal, JsonOptions.Default));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The files as they were are still kept, each named by when and its name, so the fix can still be undone by hand.
        }
    }
}
