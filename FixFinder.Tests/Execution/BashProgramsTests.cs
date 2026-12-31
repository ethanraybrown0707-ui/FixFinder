using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>Which Bash a script is run with, and which scripts Bash is the shell for.</summary>
public class BashProgramsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Made(params string[] parts)
    {
        var path = Path.Combine([_temp.Path, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void ABashOnPathIsTheOneRun()
    {
        var bash = Made("tools", "bash.exe");

        Assert.Equal(bash, BashPrograms.Find([bash], null, []));
    }

    /// <summary>The bash.exe in Windows' own folder and the Store's start Linux.</summary>
    [Fact]
    public void TheOnesThatStartLinuxAreNeverRun()
    {
        if (!OperatingSystem.IsWindows()) return;

        var windows = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "bash.exe");
        var store = Made("Microsoft", "WindowsApps", "bash.exe");

        Assert.Null(BashPrograms.Find([windows, store], null, []));
    }

    [Fact]
    public void WithNoneOnPathTheOneBesideGitIsRun()
    {
        var bash = Made("Git", "bin", "bash.exe");

        Assert.Equal(bash, BashPrograms.Find([], Made("Git", "cmd", "git.exe"), []));
        Assert.Equal(bash, BashPrograms.Find([], Made("Git", "mingw64", "bin", "git.exe"), []));
        Assert.Equal(bash, BashPrograms.Find([], null, [Path.Combine(_temp.Path, "elsewhere"), Path.Combine(_temp.Path, "Git")]));
        Assert.Null(BashPrograms.Find([], null, [Path.Combine(_temp.Path, "elsewhere")]));
    }

    /// <summary>Git's usr\bin\bash.exe finds none of Git's own commands; the one in bin starts it with them.</summary>
    [Fact]
    public void GitsOwnIsStartedWithItsCommands()
    {
        if (!OperatingSystem.IsWindows()) return;

        var starts = Made("Git", "bin", "bash.exe");

        Assert.Equal(starts, BashPrograms.Find([Made("Git", "usr", "bin", "bash.exe")], null, []));
    }

    [Theory]
    [InlineData("/c/marks/run.sh", @"C:\marks\run.sh")]
    [InlineData("/d", @"D:\")]
    [InlineData("run.sh", "run.sh")]
    [InlineData("/usr/bin/run.sh", "/usr/bin/run.sh")]
    public void APathAsBashNamesItIsNamedAsWindowsDoes(string path, string windows)
    {
        if (OperatingSystem.IsWindows()) Assert.Equal(windows, BashPrograms.WindowsPath(path));
    }

    [Theory]
    [InlineData("#!/bin/bash\necho hi\n", null, null)]
    [InlineData("#!/usr/bin/env bash\necho hi\n", null, null)]
    [InlineData("echo hi\n", null, null)]
    [InlineData("#!/bin/sh\necho hi\n", "sh", null)]
    [InlineData("#!/usr/bin/env zsh\necho hi\n", "zsh", "zsh")]
    [InlineData("#!/usr/bin/env -S fish --no-config\necho hi\n", "fish", "fish")]
    [InlineData("#!/bin/ksh\necho hi\n", "ksh", "ksh")]
    public void AScriptsFirstLineSaysWhichShellItIsFor(string code, string? askedFor, string? notBashs)
    {
        var script = Made("script.sh");
        File.WriteAllText(script, code);

        Assert.Equal(askedFor, BashPrograms.AskedForAnotherShell(code));
        Assert.Equal(notBashs, BashPrograms.WrittenForAnotherShell(script));
    }

    /// <summary>bash -n refuses +([0-9]) where extended patterns are off, and does not run the line that turns them on.</summary>
    [Theory]
    [InlineData("shopt -s extglob\n[[ $1 == +([0-9]) ]]\n", "-O extglob -n")]
    [InlineData("# shopt -s extglob\necho hi\n", "-n")]
    public void ExtendedPatternsAreTurnedOnForTheCheckWhereTheScriptTurnsThemOn(string code, string arguments)
    {
        var script = Made("script.sh");
        File.WriteAllText(script, code);

        Assert.Equal(arguments, BashPrograms.CheckArguments(script));
    }
}
