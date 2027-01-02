namespace FixFinder.Core.Engine;

/// <summary>
/// Where Axiom keeps what it remembers on this computer - the history of checks, the preferences, its builds, its cache,
/// its saved sign-in and each file as it was before a fix was applied: the folder <see cref="Setting"/> names when it is
/// set, and otherwise Axiom's folder in the account's local application data.
/// </summary>
/// <remarks>
/// The setting is for trying Axiom's window without what it does going into the person's own record: a check adds to the
/// history, so a check made only to see the window would otherwise be counted among the person's own programs and mistakes.
/// Axiom was called FixFinder, and kept the same things in a folder of that name; <see cref="CopyFromFixFinder"/> copies
/// the person's own from it the first time Axiom starts.
/// </remarks>
public static class DataFolder
{
    /// <summary>The environment variable that names another folder for Axiom's data.</summary>
    public const string Setting = "AXIOM_DATA_FOLDER";

    /// <summary>The variable that named it while Axiom was called FixFinder, still read when <see cref="Setting"/> is not set.</summary>
    public const string SettingBefore = "FIXFINDER_DATA_FOLDER";

    /// <summary>The person's own, of what is kept: the history, the preferences, the saved sign-in and the files kept before a fix. The builds and the cache are made again when they are needed.</summary>
    public static readonly IReadOnlyList<string> PersonsOwn = ["history.json", "preferences.json", "credentials.dat", "backups"];

    private static string LocalApplicationData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The folder another one is chosen for Axiom's data by, or null when neither setting names one.</summary>
    private static string? Chosen =>
        new[] { Setting, SettingBefore }.Select(Environment.GetEnvironmentVariable).FirstOrDefault(chosen => chosen is { Length: > 0 }) is { } chosen
            ? Path.GetFullPath(chosen)
            : null;

    /// <summary>The folder Axiom's data is kept in.</summary>
    public static string Root { get; } = Chosen ?? Usual;

    /// <summary>The folder it is kept in when no other is chosen.</summary>
    internal static string Usual => Path.Combine(LocalApplicationData, "Axiom");

    /// <summary>The folder the same things were kept in while Axiom was called FixFinder.</summary>
    public static string FixFindersFolder => Path.Combine(LocalApplicationData, "FixFinder");

    /// <summary>
    /// Copies the person's own from FixFinder's folder into Axiom's, the first time Axiom starts: when no folder is chosen
    /// for its data and its own folder holds none of the person's own yet. Gives back the names copied, none when nothing
    /// was.
    /// </summary>
    public static IReadOnlyList<string> CopyFromFixFinder() => Chosen is null ? CopyPersonsOwn(FixFindersFolder, Root) : [];

    /// <summary>
    /// Copies the person's own from one folder into another that holds none of it yet - each file, and each file of each
    /// folder, as it is - and takes nothing out of the first. A file that cannot be read or written is left out, and the
    /// others are still copied. Gives back the names copied.
    /// </summary>
    public static IReadOnlyList<string> CopyPersonsOwn(string from, string to)
    {
        if (!Directory.Exists(from)) return [];
        if (PersonsOwn.Any(name => File.Exists(Path.Combine(to, name)) || Directory.Exists(Path.Combine(to, name)))) return [];

        var copied = new List<string>();
        foreach (var name in PersonsOwn)
        {
            var source = Path.Combine(from, name);
            var target = Path.Combine(to, name);

            if (File.Exists(source))
            {
                if (CopiedFile(source, target)) copied.Add(name);
            }
            else if (Directory.Exists(source))
            {
                var files = Directory.EnumerateFiles(source, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).ToList();
                var filesCopied = files.Count(file => CopiedFile(file, Path.Combine(target, Path.GetRelativePath(source, file))));
                if (filesCopied > 0) copied.Add(name);
            }
        }

        return copied;
    }

    /// <summary>Copies one file, making the folder it goes in; false when it could not be read or written.</summary>
    private static bool CopiedFile(string source, string target)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
