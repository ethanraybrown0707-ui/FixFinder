using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FixFinder.Core.Engine;

namespace FixFinder.Core.Web.Rendering;

/// <summary>
/// When a page's pictures were taken, by which browser - its name and version - on which version of Windows, and from which
/// file; and each of the page's own files it loaded then, with a SHA-256 of what each held, so that the next check can tell
/// which changed. The system and the files are null in pictures an earlier Axiom kept.
/// </summary>
public sealed record SnapshotTaken(string Page, string Browser, DateTimeOffset Taken)
{
    public string? System { get; init; }

    public IReadOnlyDictionary<string, string>? Files { get; init; }
}

/// <summary>
/// The last check's drawing of a page, as kept: the picture of each size's first screen, the elements drawn at each size,
/// when and how it was taken, and the folder it is kept in - where copies of the page's own pages and stylesheets are too.
/// </summary>
public sealed record KeptDrawing(
    IReadOnlyDictionary<ScreenSize, byte[]> Screens, IReadOnlyDictionary<ScreenSize, IReadOnlyList<SnappedElement>> Elements, SnapshotTaken? Taken, string Folder)
{
    public static KeptDrawing None(string folder) => new(new Dictionary<ScreenSize, byte[]>(), new Dictionary<ScreenSize, IReadOnlyList<SnappedElement>>(), null, folder);

    /// <summary>What a page or stylesheet of the page held at the last check, when a copy of it was kept - null otherwise.</summary>
    public string? CopyOf(string file)
    {
        try
        {
            var copy = Path.Combine(Folder, Snapshots.CopiesFolder, Snapshots.CopyName(file));
            return File.Exists(copy) ? File.ReadAllText(copy) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// The pictures of each page's first screen at each size, and the elements drawn there, kept in Axiom's data folder - one
/// folder a page, named from its full path - so that the next check of the page can compare with them; with copies of the
/// page's own pages and stylesheets it loaded, so that a style that changed can be said with what it was. Each check's
/// drawing replaces the last's. Each method is given the folder they are kept in, so that a test can keep its own apart from
/// the person's.
/// </summary>
public static class Snapshots
{
    private const string AboutFile = "taken.json";

    /// <summary>The folder in a page's own where copies of its pages and stylesheets are kept.</summary>
    public const string CopiesFolder = "files";

    /// <summary>The largest page or stylesheet a copy is kept of, and the most copies kept for one page.</summary>
    private const int LargestCopied = 1 << 20, MostCopied = 50;

    /// <summary>The folder every page's pictures are kept in, in Axiom's data folder.</summary>
    public static string Folder => Path.Combine(DataFolder.Root, "snapshots");

    /// <summary>The Windows version pages are drawn on now, as the record of a drawing keeps it.</summary>
    public static string ThisSystem => Environment.OSVersion.VersionString;

    /// <summary>The folder one page's pictures are kept in: named from the first 16 hexadecimal digits of the SHA-256 of its full path, in small letters.</summary>
    public static string FolderOf(string page, string keptIn) => Path.Combine(keptIn, HashOfPath(page));

    /// <summary>The name a copy of a file is kept under: the hash of its full path, and .txt.</summary>
    public static string CopyName(string file) => HashOfPath(file) + ".txt";

    private static string HashOfPath(string file) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToLowerInvariant())))[..16];

    /// <summary>The SHA-256 of what a file holds, in small hexadecimal letters - or null when it cannot be read.</summary>
    public static string? HashOf(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The last check's picture of each size's first screen, and when and by what they were taken - none when the page has not been drawn before.</summary>
    public static (IReadOnlyDictionary<ScreenSize, byte[]> Screens, SnapshotTaken? Taken) Last(string page, string keptIn)
    {
        var kept = LastDrawing(page, keptIn);
        return (kept.Screens, kept.Taken);
    }

    /// <summary>All the last check kept of a page's drawing - nothing when the page has not been drawn before, or what was kept cannot be read.</summary>
    public static KeptDrawing LastDrawing(string page, string keptIn)
    {
        var folder = FolderOf(page, keptIn);
        var screens = new Dictionary<ScreenSize, byte[]>();
        var elements = new Dictionary<ScreenSize, IReadOnlyList<SnappedElement>>();
        SnapshotTaken? taken = null;
        try
        {
            if (File.Exists(Path.Combine(folder, AboutFile)))
                taken = JsonSerializer.Deserialize<SnapshotTaken>(File.ReadAllText(Path.Combine(folder, AboutFile)));
            foreach (var size in ScreenSize.FourSizes)
            {
                var picture = Path.Combine(folder, size.FileName + ".png");
                if (File.Exists(picture)) screens[size] = File.ReadAllBytes(picture);
                var drawnThere = ElementSnapshot.Read(Path.Combine(folder, size.FileName + ".elements.json.gz"));
                if (drawnThere.Count > 0) elements[size] = drawnThere;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return KeptDrawing.None(folder);
        }

        return new KeptDrawing(screens, elements, taken, folder);
    }

    /// <summary>
    /// Keeps this check's drawing in place of the last's - each size's first screen and elements, the record of how it was
    /// drawn and of the files it loaded, and copies of its pages and stylesheets - and gives back the folder they are in, or
    /// null when they could not be written.
    /// </summary>
    public static string? Keep(DrawnPage drawn, DateTimeOffset taken, string keptIn)
    {
        var folder = FolderOf(drawn.Page, keptIn);
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var size in drawn.Sizes.Where(size => size.FirstScreen is not null))
            {
                File.WriteAllBytes(Path.Combine(folder, size.Size.FileName + ".png"), size.FirstScreen!);
                ElementSnapshot.Write(Path.Combine(folder, size.Size.FileName + ".elements.json.gz"), size.Elements);
            }

            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in drawn.LoadedFiles.Prepend(drawn.Page).Distinct(StringComparer.OrdinalIgnoreCase))
                if (HashOf(file) is { } hash) files[Path.GetFullPath(file)] = hash;

            var copies = Path.Combine(folder, CopiesFolder);
            if (Directory.Exists(copies)) Directory.Delete(copies, recursive: true);
            Directory.CreateDirectory(copies);
            foreach (var file in files.Keys.Where(WebSources.IsWeb).Take(MostCopied))
            {
                if (new FileInfo(file).Length > LargestCopied) continue;
                File.Copy(file, Path.Combine(copies, CopyName(file)), overwrite: true);
            }

            var record = new SnapshotTaken(Path.GetFullPath(drawn.Page), drawn.Browser, taken) { System = drawn.System, Files = files };
            File.WriteAllText(Path.Combine(folder, AboutFile), JsonSerializer.Serialize(record));
            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
