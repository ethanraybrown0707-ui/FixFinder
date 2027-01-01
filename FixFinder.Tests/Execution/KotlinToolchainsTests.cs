using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// Where a Kotlin compiler is found and which of several a program is built with - in folders laid out as its zip, IntelliJ IDEA,
/// Scoop and SDKMAN lay them out, as a test cannot install any of them.
/// </summary>
public class KotlinToolchainsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Home => Path.Combine(_temp.Path, "home");

    private string Ides => Path.Combine(_temp.Path, "JetBrains");

    /// <summary>A compiler in a folder: its jar, its library's, and the file that says which Kotlin it is.</summary>
    private string Install(string folder, string version, bool withLibrary = true)
    {
        var home = Path.Combine(_temp.Path, folder);
        foreach (var jar in withLibrary ? new[] { "kotlin-compiler.jar", "kotlin-stdlib.jar" } : ["kotlin-compiler.jar"]) Write(Path.Combine(home, "lib", jar), "");
        Write(Path.Combine(home, "build.txt"), version);
        return home;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private KotlinToolchains.Kotlinc? Found(string? named = null, string? onPath = null)
    {
        using var looking = KotlinToolchains.LookingIn(new KotlinToolchains.Places(Home, [Ides], name => name == "KOTLIN_HOME" ? named : null, name => name == "kotlinc" ? onPath : null));
        return KotlinToolchains.Usual;
    }

    [Fact]
    public void WithoutACompilerThereIsNone() => Assert.Null(Found());

    [Fact]
    public void TheOneKotlinHomeNamesComesBeforePathAndPathBeforeAnIdes()
    {
        var idea = Install(Path.Combine("JetBrains", "IntelliJ IDEA 2026.2", "plugins", "Kotlin", "kotlinc"), "2.5.0-release-123");
        var onPath = Install("kotlinc", "2.3.0-release-9");
        var named = Install("chosen", "2.1.20-release-4");
        var script = Path.Combine(onPath, "bin", "kotlinc.bat");
        Write(script, "");

        Assert.Equal((idea, "2.5.0", "IntelliJ IDEA 2026.2's own"), Found() is { } ide ? (ide.Home, ide.Version, ide.FoundIn) : default);
        Assert.Equal((onPath, "2.3.0", "on PATH"), Found(onPath: script) is { } path ? (path.Home, path.Version, path.FoundIn) : default);
        Assert.Equal((named, "2.1.20", "in KOTLIN_HOME"), Found(named, script) is { } asked ? (asked.Home, asked.Version, asked.FoundIn) : default);
    }

    [Fact]
    public void OfSeveralFoundTheNewestIsUsed()
    {
        Install(Path.Combine("home", "scoop", "apps", "kotlin", "current"), "2.0.21-release-1");
        var newest = Install(Path.Combine("home", ".sdkman", "candidates", "kotlin", "current"), "2.10.0-release-1");
        Install(Path.Combine("JetBrains", "IntelliJ IDEA 2025.1", "plugins", "Kotlin", "kotlinc"), "2.9.1-release-1");

        Assert.Equal((newest, "Kotlin 2.10.0 (installed by SDKMAN)"), Found() is { } found ? (found.Home, found.Description) : default);
    }

    /// <summary>A folder named but empty, or one whose Kotlin is not said, is passed over for the next place.</summary>
    [Fact]
    public void AFolderWithNoCompilerThatSaysItsVersionIsPassedOver()
    {
        var silent = Path.Combine(_temp.Path, "silent");
        Write(Path.Combine(silent, "lib", "kotlin-compiler.jar"), "");
        var scoop = Install(Path.Combine("home", "scoop", "apps", "kotlin", "current"), "2.2.0-release-1");

        Assert.Equal(scoop, Found(Path.Combine(_temp.Path, "nothing"))?.Home);
        Assert.Equal(scoop, Found(silent)?.Home);
    }

    /// <summary>-Wextra came with 2.1, and the library is given only when it is there.</summary>
    [Theory]
    [InlineData("2.0.21", false)]
    [InlineData("2.1.0", true)]
    [InlineData("2.5.0", true)]
    public void ACompilerIsAskedForMoreWarningsOnlyWhereItTakesTheOption(string version, bool saysMore)
    {
        var found = Found(Install("chosen", version, withLibrary: false));

        Assert.Equal(saysMore, found?.SaysMore);
        Assert.Empty(found!.Library);
    }
}
