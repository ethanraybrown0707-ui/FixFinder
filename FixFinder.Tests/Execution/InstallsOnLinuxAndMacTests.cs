using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>The Pythons and Node.js versions kept where Linux and macOS keep them: in pyenv's folder, uv's, a conda's, and nvm's.</summary>
public class InstallsOnLinuxAndMacTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Installed(params string[] at)
    {
        var program = Path.Combine([_temp.Path, .. at]);
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, "");
        return program;
    }

    [Fact]
    public void EveryPythonIsFoundNewestFirst()
    {
        if (OperatingSystem.IsWindows()) return;

        var versions = new Dictionary<string, string>
        {
            [Installed("usr", "bin", "python3")] = "3.12.3",
            [Installed("home", ".pyenv", "versions", "3.11.9", "bin", "python3")] = "3.11.9",
            [Installed("home", ".local", "share", "uv", "python", "cpython-3.14.2-linux-x86_64-gnu", "bin", "python3")] = "3.14.2",
            [Installed("home", "miniconda3", "bin", "python3")] = "3.13.5",
        };
        using var computer = Pythons.LookingIn(new Pythons.Places(
            Path.Combine(_temp.Path, "home"), Path.Combine(_temp.Path, "config"), Path.Combine(_temp.Path, "share"), [],
            name => name == "python3" ? versions.Keys.First() : null, ReadRegistry: false, versions.GetValueOrDefault));

        Assert.Equal(["3.14.2 uv's", "3.13.5 miniconda3's", "3.12.3 on PATH", "3.11.9 pyenv's"], Pythons.Installed.Select(python => $"{python.VersionText} {python.FoundIn}"));
    }

    [Fact]
    public void EveryNodeIsFoundNewestFirst()
    {
        var versions = new Dictionary<string, string>
        {
            [Installed("usr", "bin", "node")] = "v20.11.0",
            [Installed("nvm", "versions", "node", "v18.20.4", "bin", "node")] = "v18.20.4",
            [Installed("nvm", "versions", "node", "v24.19.0", "bin", "node")] = "v24.19.0",
        };
        using var computer = Nodes.LookingIn(new Nodes.Places([], null, name => name == "node" ? versions.Keys.First() : null, versions.GetValueOrDefault)
        {
            NvmVersions = Path.Combine(_temp.Path, "nvm", "versions", "node"),
        });

        Assert.Equal(["24.19.0 nvm's", "20.11.0 on PATH", "18.20.4 nvm's"], Nodes.Installed.Select(node => $"{node.VersionText} {node.FoundIn}"));
    }
}
