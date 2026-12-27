using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Security;

namespace FixFinder.Tests;

/// <summary>
/// Everything Axiom keeps on this computer is in one folder - the one AXIOM_DATA_FOLDER names, when it is set - so Axiom
/// can be tried without its checks going into the person's own history; and the person's own, from the folder FixFinder
/// kept it in, is copied into Axiom's once.
/// </summary>
public class DataFolderTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void EveryFileFixFinderKeepsIsInItsDataFolder()
    {
        var kept = new[]
        {
            CheckHistory.FilePath, Preferences.FilePath, CompiledLanguages.BuildRoot, TokenStore.FilePath, Core.LocalFixes.KeptCompileChecks.UsualFolder,
        };

        Assert.All(kept, path => Assert.StartsWith(DataFolder.Root + Path.DirectorySeparatorChar, path, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WithoutTheSettingTheFolderIsAxiomsOwnInLocalApplicationData()
    {
        if (new[] { DataFolder.Setting, DataFolder.SettingBefore }.Any(setting => Environment.GetEnvironmentVariable(setting) is { Length: > 0 })) return;

        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Axiom"), DataFolder.Root);
    }

    /// <summary>
    /// The history, the preferences, the saved sign-in and the files kept before a fix - in folders inside folders - are
    /// copied as they are; the builds, the cache and anything else are not, and the old folder is left as it was.
    /// </summary>
    [Fact]
    public void ThePersonsOwnIsCopiedFromFixFindersFolderAndNothingElse()
    {
        var fixFinders = Path.Combine(_temp.Path, "FixFinder");
        var axioms = Path.Combine(_temp.Path, "Axiom");
        var oldFiles = new Dictionary<string, string>
        {
            ["history.json"] = "{\"checks\":[]}",
            ["preferences.json"] = "{\"mode\":\"Fix\"}",
            ["credentials.dat"] = "sealed",
            [Path.Combine("backups", "fixes", "2026-11-27", "marks.py")] = "print(1)\n",
            [Path.Combine("build", "abc", "main.exe")] = "built",
            [Path.Combine("cache", "search.json")] = "{}",
            [Path.Combine("learn", "progress.json")] = "{}",
        };
        foreach (var (name, text) in oldFiles)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(fixFinders, name))!);
            File.WriteAllText(Path.Combine(fixFinders, name), text);
        }

        var copied = DataFolder.CopyPersonsOwn(fixFinders, axioms);

        Assert.Equal(["history.json", "preferences.json", "credentials.dat", "backups"], copied);
        Assert.Equal("{\"checks\":[]}", File.ReadAllText(Path.Combine(axioms, "history.json")));
        Assert.Equal("print(1)\n", File.ReadAllText(Path.Combine(axioms, "backups", "fixes", "2026-11-27", "marks.py")));
        Assert.False(Directory.Exists(Path.Combine(axioms, "build")));
        Assert.False(Directory.Exists(Path.Combine(axioms, "cache")));
        Assert.False(Directory.Exists(Path.Combine(axioms, "learn")));
        Assert.All(oldFiles, old => Assert.Equal(old.Value, File.ReadAllText(Path.Combine(fixFinders, old.Key))));
    }

    /// <summary>Once Axiom's folder holds any of the person's own, nothing is copied over it - not even what it lacks.</summary>
    [Fact]
    public void NothingIsCopiedOnceAxiomsFolderHasAHistory()
    {
        var fixFinders = Path.Combine(_temp.Path, "FixFinder");
        var axioms = Path.Combine(_temp.Path, "Axiom");
        Directory.CreateDirectory(fixFinders);
        Directory.CreateDirectory(axioms);
        File.WriteAllText(Path.Combine(fixFinders, "history.json"), "old");
        File.WriteAllText(Path.Combine(fixFinders, "preferences.json"), "old");
        File.WriteAllText(Path.Combine(axioms, "history.json"), "new");

        Assert.Empty(DataFolder.CopyPersonsOwn(fixFinders, axioms));
        Assert.Equal("new", File.ReadAllText(Path.Combine(axioms, "history.json")));
        Assert.False(File.Exists(Path.Combine(axioms, "preferences.json")));
    }

    [Fact]
    public void NothingIsCopiedWhenThereIsNoFixFinderFolder()
    {
        var axioms = Path.Combine(_temp.Path, "Axiom");

        Assert.Empty(DataFolder.CopyPersonsOwn(Path.Combine(_temp.Path, "FixFinder"), axioms));
        Assert.False(Directory.Exists(axioms));
    }

    /// <summary>A file that cannot be read is left out, and the rest are still copied.</summary>
    [Fact]
    public void AFileThatCannotBeReadIsLeftOutAndTheRestAreCopied()
    {
        var fixFinders = Path.Combine(_temp.Path, "FixFinder");
        var axioms = Path.Combine(_temp.Path, "Axiom");
        Directory.CreateDirectory(fixFinders);
        File.WriteAllText(Path.Combine(fixFinders, "history.json"), "kept");
        File.WriteAllText(Path.Combine(fixFinders, "preferences.json"), "kept");

        using (new FileStream(Path.Combine(fixFinders, "history.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(["preferences.json"], DataFolder.CopyPersonsOwn(fixFinders, axioms));
        }

        Assert.False(File.Exists(Path.Combine(axioms, "history.json")));
        Assert.Equal("kept", File.ReadAllText(Path.Combine(axioms, "preferences.json")));
    }
}
