using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Engine;

/// <summary>
/// One kind of thing Axiom keeps in its data folder only to save doing it again: where, what it is called, whether each is a folder of
/// its own, how long one not used is kept, and how much all of them may hold.
/// </summary>
public sealed record KeptKind(string Folder, string One, string Many, bool EachIsAFolder, TimeSpan KeptUnusedFor, long MostBytes);

/// <summary>What one kind holds now.</summary>
public sealed record KeptNow(KeptKind Kind, int Count, long Bytes);

/// <summary>
/// What Axiom keeps on the disk to save doing it again, and the clearing away of it: what has not been used for weeks, and then what was
/// used longest ago, once a kind holds more than its most.
/// </summary>
/// <remarks>
/// Each program Axiom builds has a folder of its own, and nothing ever cleared one: on 2027-01-02 the computer Axiom is made and tested
/// on held 31,404 of them, 30.9 GB. All that is cleared is made again the next time it is needed. What is a person's own - the history, the settings,
/// the files as they were before a fix, the pictures a page is compared with - is none of it, and is never cleared.
/// </remarks>
public static class KeptOnDisk
{
    private const long Megabyte = 1024 * 1024;

    /// <summary>What was used within this long may be in use now, by this Axiom or another that is open, and stays whatever its kind holds.</summary>
    public static readonly TimeSpan MayBeInUseFor = TimeSpan.FromDays(1);

    /// <summary>The clearing stops after this long, and goes on the next time Axiom is opened.</summary>
    private static readonly TimeSpan MostTimeClearing = TimeSpan.FromMinutes(1);

    private static int _clearingStarted;

    /// <summary>Everything kept under a data folder that is made again when it is needed.</summary>
    public static IReadOnlyList<KeptKind> KindsIn(string dataFolder) =>
    [
        new(Path.Combine(dataFolder, "build"), "program built", "programs built", EachIsAFolder: true, TimeSpan.FromDays(14), 1024 * Megabyte),
        new(Path.Combine(dataFolder, "fix-checks"), "compile of a fix's copy", "compiles of fixes' copies", EachIsAFolder: false, TimeSpan.FromDays(30), 256 * Megabyte),
        new(Path.Combine(dataFolder, "cache"), "search answer", "search answers", EachIsAFolder: false, TimeSpan.FromDays(30), 64 * Megabyte),
        new(Path.Combine(dataFolder, "parts"), "large file stopped part-way", "large files stopped part-way", EachIsAFolder: false, TimeSpan.FromDays(30), 512 * Megabyte),
        new(Path.Combine(dataFolder, "Logs"), "log", "logs", EachIsAFolder: false, TimeSpan.FromDays(30), 64 * Megabyte),
    ];

    public static IReadOnlyList<KeptKind> Kinds => KindsIn(DataFolder.Root);

    /// <summary>Clears what is out of date, once for as long as Axiom is open, beside whatever else it is doing and after everything else that wants the computer.</summary>
    public static void ClearOutOfDateOnce()
    {
        if (Interlocked.Exchange(ref _clearingStarted, 1) != 0) return;
        new Thread(() => ClearOutOfDate(Kinds, DateTime.UtcNow, MostTimeClearing)) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Clearing what is kept" }.Start();
    }

    /// <summary>Clears what was not used for as long as its kind is kept, and then, of a kind that still holds more than its most, what was used longest ago. Gives back how many were cleared.</summary>
    internal static int ClearOutOfDate(IReadOnlyList<KeptKind> kinds, DateTime now, TimeSpan mostTime)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var cleared = 0;
        foreach (var kind in kinds)
        {
            var kept = new List<FileSystemInfo>();
            foreach (var entry in Entries(kind).OrderBy(entry => entry.LastWriteTimeUtc))
            {
                if (clock.Elapsed > mostTime) return cleared;
                if (now - entry.LastWriteTimeUtc <= kind.KeptUnusedFor) kept.Add(entry);
                else if (Delete(entry)) cleared++;
            }

            long bytes = 0;
            foreach (var entry in Enumerable.Reverse(kept))
            {
                if (clock.Elapsed > mostTime) return cleared;
                bytes += BytesOf(entry);
                if (bytes > kind.MostBytes && now - entry.LastWriteTimeUtc > MayBeInUseFor && Delete(entry)) cleared++;
            }
        }

        return cleared;
    }

    /// <summary>What each kind holds now, those that hold nothing left out. Every file is looked at, so not for a thread a window is drawn on.</summary>
    public static IReadOnlyList<KeptNow> Measure(IReadOnlyList<KeptKind> kinds, CancellationToken stop = default)
    {
        var measured = new List<KeptNow>();
        foreach (var kind in kinds)
        {
            var count = 0;
            long bytes = 0;
            foreach (var entry in Entries(kind))
            {
                stop.ThrowIfCancellationRequested();
                count++;
                bytes += BytesOf(entry);
            }

            if (count > 0) measured.Add(new KeptNow(kind, count, bytes));
        }

        return measured;
    }

    /// <summary>Deletes everything kept that is made again, but for what another program holds open. Gives back how many stayed.</summary>
    public static int ClearAll(IReadOnlyList<KeptKind> kinds) => kinds.SelectMany(Entries).Count(entry => !Delete(entry));

    /// <summary>Says that a folder kept for a program is used now, so it is cleared last.</summary>
    public static void UsedNow(string folder)
    {
        try { Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow); }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException) { }
    }

    private static List<FileSystemInfo> Entries(KeptKind kind)
    {
        try
        {
            var folder = new DirectoryInfo(kind.Folder);
            if (!folder.Exists) return [];
            return [.. kind.EachIsAFolder ? folder.EnumerateDirectories() : folder.EnumerateFiles().Cast<FileSystemInfo>()];
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static readonly EnumerationOptions EveryFileInside = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static long BytesOf(FileSystemInfo entry)
    {
        try
        {
            return entry is FileInfo file ? file.Length : ((DirectoryInfo)entry).EnumerateFiles("*", EveryFileInside).Sum(inside => inside.Length);
        }
        catch (Exception gone) when (gone is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static bool Delete(FileSystemInfo entry)
    {
        try
        {
            if (entry is DirectoryInfo folder) folder.Delete(recursive: true);
            else entry.Delete();
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception inUse) when (inUse is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
