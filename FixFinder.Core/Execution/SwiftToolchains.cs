using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>
/// Swift on this computer: the compiler, swiftc - the one on PATH, as a terminal finds it, or else the newest one swift.org's installer
/// for Windows put in the Programs folder of this user or of the whole computer.
/// </summary>
/// <remarks>
/// On Windows that installer keeps three things apart: the compiler in Toolchains, what programs it builds run with in Runtimes, and what
/// they are built against in Platforms. A terminal learns of them from PATH and SDKROOT; a program that was open when Swift was installed
/// has not, so where either does not say, the folders beside the compiler's are used.
/// </remarks>
public static partial class SwiftToolchains
{
    /// <summary>Where Swift is looked for: this computer's places, or a test's own.</summary>
    /// <param name="Programs">The folders programs are installed in, whose Swift folder the installer makes.</param>
    /// <param name="Variable">Reads an environment variable: SDKROOT and PATH.</param>
    /// <param name="FindOnPath">Finds a program the way a terminal finds it, on PATH.</param>
    /// <param name="Ask">Asks a swiftc for its version, when it has to be asked.</param>
    public sealed record Places(IReadOnlyList<string> Programs, Func<string, string?> Variable, Func<string, string?> FindOnPath, Func<string, string?> Ask)
    {
        public static Places OfThisComputer { get; } = new(
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            ],
            Environment.GetEnvironmentVariable, TargetFactory.FindOnPath, AskForVersion);
    }

    /// <summary>A Swift compiler: where it is, its version, where it was found, and what has to be told to it and to the programs it builds.</summary>
    public sealed record Swiftc(string Program, string VersionText, string FoundIn, IReadOnlyDictionary<string, string> Environment)
    {
        /// <summary>"Swift 6.4.4 (on PATH)".</summary>
        public string Description => $"Swift {VersionText} ({FoundIn})";
    }

    private static readonly AsyncLocal<Places?> PlacesLookedIn = new();

    /// <summary>Looks for Swift in other places than this computer's until disposed - for a test.</summary>
    public static IDisposable LookingIn(Places places)
    {
        var before = PlacesLookedIn.Value;
        PlacesLookedIn.Value = places;
        return new Restored(() => PlacesLookedIn.Value = before);
    }

    private sealed class Restored(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>"Swift version 6.4.4 (swift-6.4.4-RELEASE)", and Apple's "Apple Swift version 6.4 (swiftlang-...)".</summary>
    [GeneratedRegex(@"Swift version (?<version>\d+(?:\.\d+)+)")]
    private static partial Regex VersionLine();

    private static readonly ConcurrentDictionary<string, (DateTime Written, string? Version)> Asked = new(StringComparer.OrdinalIgnoreCase);

    private static string Executable(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>The swiftc a program is built with: the one on PATH, else the newest installed - or null.</summary>
    public static Swiftc? Usual
    {
        get
        {
            var places = PlacesLookedIn.Value ?? Places.OfThisComputer;
            if (places.FindOnPath("swiftc") is { } onPath && At(onPath, "on PATH", places) is { } fromPath) return fromPath;

            return places.Programs
                .SelectMany(programs => FoldersIn(Path.Combine(programs, "Swift", "Toolchains")))
                .OrderByDescending(toolchain => VersionOfFolder(toolchain) ?? new Version(0, 0))
                .Select(toolchain => At(Path.Combine(toolchain, "usr", "bin", Executable("swiftc")), "installed by swift.org's installer", places))
                .FirstOrDefault(found => found is not null);
        }
    }

    private static Swiftc? At(string swiftc, string foundIn, Places places)
    {
        if (!File.Exists(swiftc) || VersionOf(swiftc, places) is not { } said || VersionLine().Match(said) is not { Success: true } version) return null;

        return new Swiftc(swiftc, version.Groups["version"].Value, foundIn, MissingFromHere(swiftc, places));
    }

    /// <summary>The SDK and the runtime's folder, where this program was not told of them: read from beside the compiler's own folder.</summary>
    private static IReadOnlyDictionary<string, string> MissingFromHere(string swiftc, Places places)
    {
        var told = new Dictionary<string, string>(StringComparer.Ordinal);
        if (InstallationOf(swiftc) is not { } swift) return told;

        var sdk = Newest(Path.Combine(swift, "Platforms"), "Windows.platform", "Developer", "SDKs", "Windows.sdk");
        if (places.Variable("SDKROOT") is not { Length: > 0 } && sdk is not null) told["SDKROOT"] = sdk;

        var path = places.Variable("PATH") ?? "";
        var runtime = Newest(Path.Combine(swift, "Runtimes"), "usr", "bin");
        var isOnPath = runtime is not null && path.Split(Path.PathSeparator).Any(folder => folder.Trim('"', ' ').TrimEnd('\\', '/').Equals(runtime, StringComparison.OrdinalIgnoreCase));
        if (runtime is not null && !isOnPath) told["PATH"] = string.Join(Path.PathSeparator, runtime, Path.GetDirectoryName(swiftc), path);

        return told;
    }

    /// <summary>The Swift folder whose Toolchains a compiler is in: Swift\Toolchains\6.4.4+Asserts\usr\bin\swiftc.exe is in Swift.</summary>
    private static string? InstallationOf(string swiftc)
    {
        var bin = Path.GetDirectoryName(Path.GetFullPath(swiftc));
        var toolchains = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(bin)));
        return Path.GetFileName(toolchains)?.Equals("Toolchains", StringComparison.OrdinalIgnoreCase) == true ? Path.GetDirectoryName(toolchains) : null;
    }

    /// <summary>The folder of the newest version kept in one that holds such a folder.</summary>
    private static string? Newest(string versions, params string[] within) =>
        FoldersIn(versions)
            .OrderByDescending(folder => VersionOfFolder(folder) ?? new Version(0, 0))
            .Select(folder => Path.Combine([folder, .. within]))
            .FirstOrDefault(Directory.Exists);

    /// <summary>6.4.4 of a folder called 6.4.4, or 6.4.4+Asserts.</summary>
    private static Version? VersionOfFolder(string folder) => Version.TryParse(Path.GetFileName(folder).Split('+')[0], out var version) ? version : null;

    private static IReadOnlyList<string> FoldersIn(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? [.. Directory.EnumerateDirectories(folder)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>What a swiftc says its version is, asked once while the file is as it was.</summary>
    private static string? VersionOf(string swiftc, Places places)
    {
        DateTime written;
        try
        {
            written = File.GetLastWriteTimeUtc(swiftc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (Asked.TryGetValue(swiftc, out var known) && known.Written == written) return known.Version;

        var version = places.Ask(swiftc);
        Asked[swiftc] = (written, version);
        return version;
    }

    private static string? AskForVersion(string swiftc)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(swiftc, "--version")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });

            if (process is null) return null;

            // Its remarks on itself go to the other stream, which is read too so that it never fills and holds the compiler up.
            var remarks = process.StandardError.ReadToEndAsync();
            var said = process.StandardOutput.ReadToEnd().Trim();
            if (!process.WaitForExit(30_000) || process.ExitCode != 0) return null;

            return VersionLine().IsMatch(said) ? said : remarks.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
