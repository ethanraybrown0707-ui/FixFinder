using System.Diagnostics;

namespace FixFinder.Core.Execution;

/// <summary>What differs between Windows, Linux and macOS in what a program is called and where it is found.</summary>
public static class SystemPrograms
{
    /// <summary>A program's file name on this system: marks.exe on Windows, marks elsewhere.</summary>
    public static string Named(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>The folders a terminal on Linux or macOS usually has on PATH, and a program opened from the desktop may not.</summary>
    private static IEnumerable<string> FoldersOfATerminal(string home)
    {
        if (OperatingSystem.IsMacOS())
        {
            foreach (var listed in LinesOf("/etc/paths")) yield return listed;
            foreach (var file in FilesIn("/etc/paths.d"))
                foreach (var listed in LinesOf(file)) yield return listed;
            yield return "/opt/homebrew/bin";
        }

        yield return "/usr/local/bin";
        yield return "/usr/bin";
        yield return "/usr/local/go/bin";
        yield return "/snap/bin";
        foreach (var own in new[] { ".local/bin", "bin", ".cargo/bin", "go/bin", ".dotnet", ".pyenv/shims", ".rbenv/shims", ".swiftly/bin" }) yield return Path.Combine(home, own);
    }

    /// <summary>
    /// Adds to this program's PATH the folders a terminal would have and it was not given, after the ones it was. A window opened from
    /// the Finder or a desktop's menu is given the system's own folders alone, where no Python or compiler a person installed is.
    /// </summary>
    public static void CompleteThePath()
    {
        if (OperatingSystem.IsWindows()) return;

        var given = Environment.GetEnvironmentVariable("PATH") ?? "";
        var folders = given.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var folder in FoldersOfATerminal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))
            if (!folders.Contains(folder, StringComparer.Ordinal) && Directory.Exists(folder)) folders.Add(folder);

        Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator, folders));
    }

    /// <summary>
    /// Whether a file found on PATH is a program that can be started. On Linux and macOS that is a file marked as one - and on macOS
    /// not one of the stand-ins in /usr/bin for Apple's developer tools where those are not installed, which open a window asking to
    /// install them when they are started.
    /// </summary>
    internal static bool CanBeStarted(string file)
    {
        if (!File.Exists(file)) return false;
        if (OperatingSystem.IsWindows()) return true;

        const UnixFileMode startable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        return (File.GetUnixFileMode(file) & startable) != 0 && !(OperatingSystem.IsMacOS() && IsAStandIn(file));
    }

    private static readonly HashSet<string> OfApplesDeveloperTools = new(StringComparer.Ordinal)
    {
        "git", "python3", "gcc", "g++", "cc", "c++", "clang", "clang++", "make", "swift", "swiftc", "gcov", "ld", "ar",
    };

    private static readonly Lazy<bool> HasApplesDeveloperTools = new(() =>
        File.Exists("/var/db/xcode_select_link") || Directory.Exists("/Library/Developer/CommandLineTools/usr/bin") || Directory.Exists("/Applications/Xcode.app"));

    private static readonly Lazy<bool> HasAnyJava = new(() =>
        Directory.Exists("/Library/Java/JavaVirtualMachines") && Directory.EnumerateFileSystemEntries("/Library/Java/JavaVirtualMachines").Any());

    private static bool IsAStandIn(string file) => Path.GetDirectoryName(file) == "/usr/bin" && Path.GetFileName(file) switch
    {
        "java" or "javac" or "jar" or "javap" => !HasAnyJava.Value,
        var name => OfApplesDeveloperTools.Contains(name) && !HasApplesDeveloperTools.Value,
    };

    /// <summary>The file a link leads to in the end, or the file itself: /usr/bin/javac leads to the folder its JDK is in.</summary>
    internal static string Followed(string file)
    {
        if (OperatingSystem.IsWindows()) return file;

        try
        {
            return File.ResolveLinkTarget(file, returnFinalTarget: true)?.FullName ?? file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return file;
        }
    }

    /// <summary>What a tool prints when it is asked its version, or null when it could not be asked or took longer than ten seconds.</summary>
    internal static string? Asked(string program, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (process is null) return null;

            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (process.WaitForExit(TimeSpan.FromSeconds(10)) && output.Wait(ToolOutput.AfterExit)) return process.ExitCode == 0 ? output.Result.Trim() : null;

            process.Kill(entireProcessTree: true);
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> LinesOf(string file)
    {
        try
        {
            return File.Exists(file) ? [.. File.ReadLines(file).Select(line => line.Trim()).Where(line => line.Length > 0)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> FilesIn(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder).Order(StringComparer.Ordinal)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
