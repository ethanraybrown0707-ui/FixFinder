using System.Diagnostics;
using FixFinder.Core.Execution;

namespace FixFinder.Tests.Execution;

/// <summary>A build of several steps, written for the command prompt or for sh, and run by whichever this system has.</summary>
public sealed class BuildStepsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("-g -o \"program.byte\" \"my marks.ml\"", "-g|-o|program.byte|my marks.ml")]
    [InlineData("  a   b  ", "a|b")]
    [InlineData("\"\" x", "|x")]
    [InlineData("-I\"C:\\My Headers\" \"ends\\\\\"", "-IC:\\My Headers|ends\\")]
    [InlineData("say \\\"hello\\\" \"a \"\"quoted\"\" word\"", "say|\"hello\"|a \"quoted\" word")]
    [InlineData("C:\\work\\marks.c", "C:\\work\\marks.c")]
    public void ACommandLineIsTakenApartAsItIsToStartAProgram(string commandLine, string expected) =>
        Assert.Equal(expected.Split('|'), BuildSteps.ArgumentsIn(commandLine));

    [Fact]
    public void EveryWordOfAShellScriptIsTakenAsItIsWritten()
    {
        var script = new BuildSteps("What it is for.").StartingFrom("/home/sam/it's $HOME").Copying("/work/a b.ml", "a b.ml").Running("/usr/bin/ocamlc", "-o \"a`b`.byte\" \"a b.ml\"").AsAShellScript();

        Assert.Equal("#!/bin/sh\n# What it is for.\ncd '/home/sam/it'\\''s $HOME' || exit 1\n" +
                     "cp '/work/a b.ml' 'a b.ml' || { echo 'Axiom: could not copy a file of the program to build it'; exit 1; }\n" +
                     "'/usr/bin/ocamlc' '-o' 'a`b`.byte' 'a b.ml' || exit $?\nexit 0\n", script);
    }

    [Fact]
    public void ABatchFileKeepsAPercentSign() =>
        Assert.Contains("\"C:\\100%% sure\\javac.exe\" -d \"50%%\"\r\n", new BuildSteps("What it is for.").Running(@"C:\100% sure\javac.exe", "-d \"50%\"").AsABatchFile());

    [Fact]
    public async Task TheStepsAreRunInOrderAndStopAtTheFirstThatFailsWithItsCode()
    {
        var folder = Path.Combine(_temp.Path, "a build, of 2");
        Directory.CreateDirectory(folder);
        var marks = Path.Combine(_temp.Path, "my marks.txt");
        await File.WriteAllTextAsync(marks, "72");

        var (shell, exits) = OperatingSystem.IsWindows() ? ("cmd.exe", (Func<int, string>)(code => $"/c exit {code}")) : ("/bin/sh", code => $"-c \"exit {code}\"");
        var steps = new BuildSteps("A test's.").StartingFrom(folder).Copying(marks, "copied marks.txt").Running(shell, exits(0)).Running(shell, exits(7)).Copying(marks, "never.txt");
        var (program, arguments) = steps.WrittenTo(folder, "build");

        using var run = Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _temp.Path })!;
        await run.WaitForExitAsync();

        Assert.Equal(7, run.ExitCode);
        Assert.Equal("72", await File.ReadAllTextAsync(Path.Combine(folder, "copied marks.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "never.txt")));
    }
}
