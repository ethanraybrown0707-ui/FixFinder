using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>
/// The folders Axiom keeps in the computer's temp folder: how much they hold, and the clearing away of what is left in them.
/// </summary>
/// <remarks>
/// Every step that needs a folder makes one of its own there and deletes it when it is done. Two things are left behind all
/// the same: a folder kept to be used again for as long as Axiom is open - a large file compiled once, for its fixes to be
/// compiled against - which is deleted as Axiom ends; and the folders of an Axiom that was ended in the middle of a step,
/// which the next one clears.
/// <para>
/// Only what is named as Axiom names a folder used once is ever cleared, once a day old and no Axiom still open holds it: a
/// parser built once and used by every check, a compiler's own files, a notebook's script and pasted code are kept.
/// </para>
/// </remarks>
internal static partial class AxiomsTempFolders
{
    /// <summary>How old something left behind is before it is cleared: no step of a check runs this long.</summary>
    private static readonly TimeSpan LeftBehindAfter = TimeSpan.FromDays(1);

    /// <summary>What marks a folder as held by an Axiom that is open: a file Windows deletes when that Axiom lets go of it, or ends.</summary>
    private const string HeldMark = ".held";

    /// <summary>More files than this in Axiom's folders are not counted one by one while a check waits.</summary>
    internal const int MostFilesCounted = 50_000;

    private static readonly ConcurrentDictionary<string, FileStream> HeldOpen = new(StringComparer.OrdinalIgnoreCase);

    private static int _clearingStarted;

    static AxiomsTempFolders() => AppDomain.CurrentDomain.ProcessExit += (_, _) =>
    {
        foreach (var folder in HeldOpen.Keys) LetGo(folder);
    };

    /// <summary>Keeps a folder until <see cref="LetGo"/> is called for it, or Axiom ends, when it is deleted.</summary>
    public static void Hold(string folder)
    {
        try
        {
            HeldOpen.TryAdd(folder, new FileStream(Path.Combine(folder, HeldMark), FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose));
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Lets go of a folder and deletes it.</summary>
    public static void LetGo(string folder)
    {
        if (HeldOpen.TryRemove(folder, out var mark)) mark.Dispose();
        Delete(folder);
    }

    /// <summary>Clears what earlier runs left behind, once for as long as Axiom is open, beside whatever else it is doing.</summary>
    public static void ClearLeftBehindOnce()
    {
        if (Interlocked.Exchange(ref _clearingStarted, 1) == 0) _ = Task.Run(() => ClearLeftBehind(Path.GetTempPath(), DateTime.UtcNow));
    }

    /// <summary>Deletes what a run that was ended left in Axiom's folders of a temp folder, and gives back what it deleted.</summary>
    internal static IReadOnlyList<string> ClearLeftBehind(string tempFolder, DateTime now)
    {
        var cleared = new List<string>();
        foreach (var root in Roots(tempFolder))
        {
            // A browser's folder is one used once itself; the others hold many.
            foreach (var entry in UsedOnceInTemp().IsMatch(root.Name) ? [root] : Entries(root))
            {
                if (!UsedOnce().IsMatch(entry.Name) || now - NewestOf(entry) < LeftBehindAfter || entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || IsHeld(entry)) continue;
                if (Delete(entry.FullName)) cleared.Add(entry.FullName);
            }
        }

        return cleared;
    }

    /// <summary>What Axiom's folders hold now, in bytes - or null when there is too much in them to count, or they cannot be read.</summary>
    public static long? BytesNow() => BytesIn(Path.GetTempPath());

    internal static long? BytesIn(string tempFolder)
    {
        long bytes = 0;
        var files = 0;
        foreach (var root in Roots(tempFolder))
        {
            try
            {
                foreach (var file in root.EnumerateFiles("*", EveryFileInside))
                {
                    if (++files > MostFilesCounted) return null;
                    bytes += file.Length;
                }
            }
            catch (Exception gone) when (gone is IOException or UnauthorizedAccessException)
            {
                // A step deleted its folder while it was being counted: what was counted of it stands.
            }
        }

        return bytes;
    }

    private static readonly EnumerationOptions EveryFileInside = new()
    {
        RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint,
    };

    private static IEnumerable<DirectoryInfo> Roots(string tempFolder)
    {
        try
        {
            var temp = new DirectoryInfo(tempFolder);
            return [.. temp.EnumerateDirectories("FixFinder-*"), .. temp.EnumerateDirectories("axiom-*")];
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IReadOnlyList<FileSystemInfo> Entries(DirectoryInfo root)
    {
        if (!HoldFoldersUsedOnce.Contains(root.Name)) return [];

        try
        {
            return root.GetFileSystemInfos();
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Axiom's folders whose own folders and files are each used by one step of one check.</summary>
    private static readonly IReadOnlySet<string> HoldFoldersUsedOnce = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "FixFinder-analysis", "FixFinder-calls", "FixFinder-check", "FixFinder-confirm", "FixFinder-coverage", "FixFinder-diff", "FixFinder-effects", "FixFinder-logic",
        "FixFinder-modules", "FixFinder-probe", "FixFinder-run", "FixFinder-trial",
    };

    private static DateTime NewestOf(FileSystemInfo entry) => entry.CreationTimeUtc > entry.LastWriteTimeUtc ? entry.CreationTimeUtc : entry.LastWriteTimeUtc;

    private static bool IsHeld(FileSystemInfo entry)
    {
        var mark = Path.Combine(entry.FullName, HeldMark);
        if (entry is not DirectoryInfo || !File.Exists(mark)) return false;

        try
        {
            using var opened = new FileStream(mark, FileMode.Open, FileAccess.Write, FileShare.None);
            return false;
        }
        catch (Exception held) when (held is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool Delete(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else File.Delete(path);
            return true;
        }
        catch (Exception inUse) when (inUse is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The names Axiom gives what is used once: a random name of 12 or 32 figures, with what it is for in front of it. A name
    /// made from what is in it - java-ast-1f3c, kept for every check - has another length, or no extension.
    /// </summary>
    [GeneratedRegex(@"^(?:(?:(?:one-type|csharp|go|parts)-)?[0-9a-f]{12}|(?:parts|axiom-browser)-[0-9a-f]{32}|(?:syntax|go|go-ast|java-ast)-[0-9a-f]{32}\.\w+)$")]
    private static partial Regex UsedOnce();

    [GeneratedRegex(@"^axiom-browser-[0-9a-f]{32}$")]
    private static partial Regex UsedOnceInTemp();
}
