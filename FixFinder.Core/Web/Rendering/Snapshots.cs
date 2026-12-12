using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FixFinder.Core.Engine;

namespace FixFinder.Core.Web.Rendering;

/// <summary>When a page's pictures were taken, by which browser, and from which file.</summary>
public sealed record SnapshotTaken(string Page, string Browser, DateTimeOffset Taken);

/// <summary>
/// The pictures of each page's first screen at each size, kept in Axiom's data folder - one folder a page, named from its
/// full path - so that the next check of the page can compare with them. Each check's pictures replace the last's. Each
/// method is given the folder they are kept in, so that a test can keep its own apart from the person's.
/// </summary>
public static class Snapshots
{
    private const string AboutFile = "taken.json";

    /// <summary>The folder every page's pictures are kept in, in Axiom's data folder.</summary>
    public static string Folder => Path.Combine(DataFolder.Root, "snapshots");

    /// <summary>The folder one page's pictures are kept in: named from the first 16 hexadecimal digits of the SHA-256 of its full path, in small letters.</summary>
    public static string FolderOf(string page, string keptIn)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(page).ToLowerInvariant()));
        return Path.Combine(keptIn, Convert.ToHexStringLower(hash)[..16]);
    }

    /// <summary>The last check's picture of each size's first screen, and when and by what they were taken - none when the page has not been drawn before.</summary>
    public static (IReadOnlyDictionary<ScreenSize, byte[]> Screens, SnapshotTaken? Taken) Last(string page, string keptIn)
    {
        var folder = FolderOf(page, keptIn);
        var screens = new Dictionary<ScreenSize, byte[]>();
        SnapshotTaken? taken = null;
        try
        {
            if (File.Exists(Path.Combine(folder, AboutFile)))
                taken = JsonSerializer.Deserialize<SnapshotTaken>(File.ReadAllText(Path.Combine(folder, AboutFile)));
            foreach (var size in ScreenSize.FourSizes)
            {
                var picture = Path.Combine(folder, size.FileName + ".png");
                if (File.Exists(picture)) screens[size] = File.ReadAllBytes(picture);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (new Dictionary<ScreenSize, byte[]>(), null);
        }

        return (screens, taken);
    }

    /// <summary>Keeps this check's pictures in place of the last's, and gives back the folder they are in - or null when they could not be written.</summary>
    public static string? Keep(DrawnPage drawn, DateTimeOffset taken, string keptIn)
    {
        var folder = FolderOf(drawn.Page, keptIn);
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var size in drawn.Sizes.Where(size => size.FirstScreen is not null))
                File.WriteAllBytes(Path.Combine(folder, size.Size.FileName + ".png"), size.FirstScreen!);
            File.WriteAllText(Path.Combine(folder, AboutFile), JsonSerializer.Serialize(new SnapshotTaken(Path.GetFullPath(drawn.Page), drawn.Browser, taken)));
            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
