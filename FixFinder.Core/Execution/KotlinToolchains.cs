using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>
/// The Kotlin compiler on this computer. It is a Java program, kept with Kotlin's library in a folder called kotlinc, so it is started
/// with the java of a JDK that is already here rather than through its own script, and nothing is installed or downloaded for it.
/// </summary>
/// <remarks>
/// It is looked for where KOTLIN_HOME says, on PATH, and where Scoop, SDKMAN and Chocolatey put one; and then in IntelliJ IDEA and
/// Android Studio, which bring one of their own. Which Kotlin it is stands in the build.txt beside it, so nothing is started to ask.
/// </remarks>
public static partial class KotlinToolchains
{
    /// <summary>A Kotlin compiler: the folder it and its library are in, its version, and where it was found, as a reader is told.</summary>
    public sealed record Kotlinc(string Home, string Version, string FoundIn)
    {
        public string Compiler => Path.Combine(Home, "lib", CompilerJar);

        /// <summary>Kotlin's own library, which a program built with it runs with - and its reflection, for a program that asks for that.</summary>
        public IReadOnlyList<string> Library => [.. new[] { "kotlin-stdlib.jar", "kotlin-reflect.jar" }.Select(jar => Path.Combine(Home, "lib", jar)).Where(File.Exists)];

        public string Description => $"Kotlin {Version} ({FoundIn})";

        /// <summary>Whether it takes -Wextra, which Kotlin has had since 2.1: with it, code that is never reached and values never read are warned of.</summary>
        public bool SaysMore => System.Version.Parse(Version) >= new Version(2, 1);
    }

    /// <summary>Where Kotlin is looked for: this computer's places, or a test's own.</summary>
    /// <param name="Home">The user's home folder, which holds Scoop's and SDKMAN's.</param>
    /// <param name="IdeFolders">The folders IDEs are installed in, each of which may hold several.</param>
    /// <param name="Variable">Reads an environment variable: KOTLIN_HOME.</param>
    /// <param name="FindOnPath">Finds a program the way a terminal finds it, on PATH.</param>
    public sealed record Places(string Home, IReadOnlyList<string> IdeFolders, Func<string, string?> Variable, Func<string, string?> FindOnPath)
    {
        public static Places OfThisComputer { get; } = new(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "JetBrains"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Android"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            ],
            Environment.GetEnvironmentVariable,
            TargetFactory.FindOnPath);
    }

    private const string CompilerJar = "kotlin-compiler.jar";

    private static readonly AsyncLocal<Places?> PlacesLookedIn = new();

    /// <summary>Looks for Kotlin in other places than this computer's until disposed - for a test.</summary>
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

    [GeneratedRegex(@"^\s*(?<version>\d+\.\d+\.\d+)")]
    private static partial Regex VersionNumber();

    /// <summary>The compiler a program is built with: the one KOTLIN_HOME names, the one on PATH, else the newest found elsewhere. Null when there is none.</summary>
    public static Kotlinc? Usual
    {
        get
        {
            var places = PlacesLookedIn.Value ?? Places.OfThisComputer;
            if (places.Variable("KOTLIN_HOME") is { Length: > 0 } named && In(named, "in KOTLIN_HOME") is { } asked) return asked;
            if (places.FindOnPath("kotlinc") is { } onPath && Around(onPath) is { } started) return started;

            return Elsewhere(places).OfType<Kotlinc>().OrderByDescending(each => System.Version.Parse(each.Version)).FirstOrDefault();
        }
    }

    /// <summary>The compiler whose kotlinc this is: beside its lib, where a link to it leads, or where a package manager's own starter keeps it.</summary>
    private static Kotlinc? Around(string script)
    {
        var target = script;
        try
        {
            target = File.ResolveLinkTarget(script, returnFinalTarget: true)?.FullName ?? script;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        if (Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(target))) is not { } above) return null;

        // Chocolatey's and Scoop's PATH folders hold small programs that start the real ones, each kept beside that folder.
        return In(above, "on PATH") ?? In(Path.Combine(above, "lib", "kotlinc", "tools", "kotlinc"), "on PATH") ?? In(Path.Combine(above, "apps", "kotlin", "current"), "on PATH");
    }

    private static IEnumerable<Kotlinc?> Elsewhere(Places places)
    {
        yield return In(Path.Combine(places.Home, "scoop", "apps", "kotlin", "current"), "installed by Scoop");
        yield return In(Path.Combine(places.Home, ".sdkman", "candidates", "kotlin", "current"), "installed by SDKMAN");

        foreach (var ide in places.IdeFolders.SelectMany(FoldersIn))
            yield return In(Path.Combine(ide, "plugins", "Kotlin", "kotlinc"), $"{Path.GetFileName(ide)}'s own");
    }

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

    /// <summary>The compiler in a folder, or null when the folder does not hold one that says which Kotlin it is.</summary>
    private static Kotlinc? In(string home, string foundIn)
    {
        try
        {
            if (!File.Exists(Path.Combine(home, "lib", CompilerJar))) return null;

            var said = Path.Combine(home, "build.txt");
            return File.Exists(said) && VersionNumber().Match(File.ReadAllText(said)) is { Success: true } version
                ? new Kotlinc(Path.GetFullPath(home), version.Groups["version"].Value, foundIn)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
