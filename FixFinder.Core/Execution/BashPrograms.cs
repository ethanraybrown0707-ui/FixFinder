using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FixFinder.Core.Execution;

/// <summary>
/// The Bash this computer runs a script with. On Windows it comes with Git, which as a rule puts only git itself on PATH, so it
/// is looked for beside git too. The bash.exe in Windows' own folder, and the one the Store puts in WindowsApps, are never it:
/// they start Linux, which may not be installed, and which sees the computer's files under other names.
/// </summary>
public static partial class BashPrograms
{
    /// <summary>The files a Bash script is kept in.</summary>
    public static bool IsBash(string file) => Path.GetExtension(file).ToLowerInvariant() is ".sh" or ".bash";

    /// <summary>The Bash to run a script with, or null when there is none here.</summary>
    /// <param name="onPath">Every bash on PATH, in its order.</param>
    /// <param name="git">The git on PATH, or null.</param>
    /// <param name="elsewhere">The folders Git may be in when neither is on PATH.</param>
    internal static string? Find(IEnumerable<string> onPath, string? git, IEnumerable<string> elsewhere)
    {
        if (onPath.FirstOrDefault(bash => !StartsLinux(bash)) is { } found) return WithItsCommands(found);

        var gitFolders = git is null ? elsewhere : FoldersAbove(git).Concat(elsewhere);
        return gitFolders.Select(folder => Path.Combine(folder, "bin", "bash.exe")).FirstOrDefault(File.Exists);
    }

    /// <summary>Where Git says it is installed, and where its installer puts it.</summary>
    internal static IEnumerable<string> WhereGitIsInstalled()
    {
        if (!OperatingSystem.IsWindows()) yield break;

        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            string? installed = null;
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\GitForWindows");
                installed = key?.GetValue("InstallPath") as string;
            }
            catch (Exception refused) when (refused is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Its usual folders are looked in all the same.
            }

            if (installed is { Length: > 0 }) yield return installed;
        }

        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git");
    }

    private static bool StartsLinux(string bash)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(bash)) ?? "";
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return windows.Length > 0 && folder.StartsWith(windows, StringComparison.OrdinalIgnoreCase) ||
               folder.EndsWith("WindowsApps", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Git keeps Bash in usr\bin, and beside it, in bin, a small program that starts it with Git's own commands - ls, sort, grep -
    /// on its PATH. Started from usr\bin alone, a script finds none of them.
    /// </summary>
    private static string WithItsCommands(string bash)
    {
        var folder = Path.GetDirectoryName(bash);
        if (folder is null || !folder.EndsWith(@"usr\bin", StringComparison.OrdinalIgnoreCase)) return bash;

        var started = Path.GetFullPath(Path.Combine(folder, "..", "..", "bin", "bash.exe"));
        return File.Exists(started) ? started : bash;
    }

    /// <summary>git.exe is in Git\cmd, Git\bin or Git\mingw64\bin: the folders above it, the nearest first.</summary>
    private static IEnumerable<string> FoldersAbove(string git)
    {
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(git)));
        for (var up = 0; up < 2 && folder is not null; up++, folder = Path.GetDirectoryName(folder)) yield return folder;
    }

    [GeneratedRegex(@"^[ \t]*shopt[ \t]+-s\b[^\n#]*\bextglob\b", RegexOptions.Multiline)]
    private static partial Regex TurnsOnExtendedPatterns();

    /// <summary>
    /// What bash is given to check a script without running it: -n. A script that turns extended patterns on - shopt -s extglob, for
    /// +([0-9]) - is refused by -n alone, as the line that turns them on is not run either, so they are turned on for the check.
    /// </summary>
    internal static string CheckArguments(string file)
    {
        try
        {
            return TurnsOnExtendedPatterns().IsMatch(File.ReadAllText(file)) ? "-O extglob -n" : "-n";
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return "-n";
        }
    }

    [GeneratedRegex(@"\bversion (?<major>\d+)\.")]
    private static partial Regex Version();

    /// <summary>
    /// Whether the Bash here is older than 4, as macOS's own is - 3.2, from 2007. It has no ${name^^}, and works out both sides of a ?
    /// and of a &&, so a division by 0 stops it even where the division was not to be done.
    /// </summary>
    public static bool IsBefore4 => SaysBefore4(ScriptLanguages.VersionOf(ScriptLanguages.Bash));

    internal static bool SaysBefore4(string? version) => Version().Match(version ?? "") is { Success: true } said && int.Parse(said.Groups["major"].Value) < 4;

    [GeneratedRegex(@"^/[A-Za-z](?:/|$)")]
    private static partial Regex DriveNamedAsAFolder();

    /// <summary>A path as Windows writes it: Git's Bash names C:\marks\run.sh /c/marks/run.sh.</summary>
    public static string? WindowsPath(string? path) => path is null || !OperatingSystem.IsWindows() || !DriveNamedAsAFolder().IsMatch(path)
        ? path
        : $"{char.ToUpperInvariant(path[1])}:\\{path[2..].TrimStart('/').Replace('/', '\\')}";

    [GeneratedRegex(@"\A#!\s*(?:\S*/)?(?:env\s+(?:-\S+\s+)*)?(?<shell>[A-Za-z]+)")]
    private static partial Regex FirstLine();

    /// <summary>
    /// The shell a script's first line asks for when it is not Bash - sh, dash, zsh, ksh, fish, csh, tcsh; null when it asks for Bash or
    /// says nothing. A script for sh or dash is checked and run here as Bash, which runs sh's scripts too.
    /// </summary>
    public static string? AskedForAnotherShell(string text) =>
        FirstLine().Match(text) is { Success: true } asked && asked.Groups["shell"].Value is var shell && shell is "sh" or "zsh" or "dash" or "ksh" or "fish" or "csh" or "tcsh"
            ? asked.Groups["shell"].Value
            : null;

    /// <summary>The shell a file's first line asks for when Bash does not run its scripts as it does - zsh, ksh, fish, csh, tcsh - or null.</summary>
    public static string? WrittenForAnotherShell(string file)
    {
        try { return File.ReadLines(file).FirstOrDefault() is { } first && AskedForAnotherShell(first) is { } shell and not ("sh" or "dash") ? shell : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
