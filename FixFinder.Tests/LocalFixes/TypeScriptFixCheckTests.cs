using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// A changed copy of a TypeScript file is checked by the Node.js the program runs with, and only by one that strips TypeScript's
/// types: given any other, Axiom's check says it cannot strip them and exits 0, and a copy nothing read would be called one
/// that compiles. Each Node.js is a stand-in - a node.cmd that answers what Node.js is asked - found as the Node.js the
/// program runs with in the places Node.js installs are looked for in, as a test cannot install one.
/// </summary>
public class TypeScriptFixCheckTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// A Node.js that does not strip types - 22.12, say, which strips them only when told to: its process.features.typescript is
    /// false, and given Axiom's check it does what such a Node.js does with it - says it cannot strip the types, and exits 0.
    /// </summary>
    private const string NodeThatCannotStripTypes = """
        @echo off
        if "%~1"=="-p" (
          echo false
          exit /b 0
        )
        echo Axiom: this Node.js cannot strip TypeScript's types, so the file was not checked. 1>&2
        exit /b 0
        """;

    /// <summary>A Node.js that strips types: its process.features.typescript is strip, and given anything else it says what it was given, and exits 0.</summary>
    private const string NodeThatStripsTypes = """
        @echo off
        if "%~1"=="-p" (
          echo strip
          exit /b 0
        )
        echo Checked by the Node.js the program runs with: %*
        exit /b 0
        """;

    private const string CheckedBy = "Checked by the Node.js the program runs with: ";

    /// <summary>A node.cmd in a folder of its own, with Windows' line endings, as cmd.exe reads a batch file.</summary>
    private string NodeCalled(string folder, string script)
    {
        var node = Path.Combine(_temp.Path, folder, "node.cmd");
        Directory.CreateDirectory(Path.GetDirectoryName(node)!);
        File.WriteAllText(node, script.ReplaceLineEndings("\r\n"));
        return node;
    }

    /// <summary>The program runs with the Node.js given, of the version given - the Node.js a terminal runs, and no other here - until disposed.</summary>
    private static IDisposable ProgramRunsWith(string node, string version) =>
        Nodes.LookingIn(new Nodes.Places([], null, name => name == "node" ? node : null, _ => version));

    /// <summary>A TypeScript program that compiles, as the one whose changed copy is checked.</summary>
    private SourceFile Program()
    {
        var path = Path.Combine(_temp.Path, "program", "grades.ts");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "const marks: number[] = [70, 80, 90];\nconsole.log(marks[0]);\n");
        return SourceFile.Read(path)!;
    }

    [Fact]
    public async Task ACopyIsNotCheckedWhenTheNodeTheProgramRunsWithCannotStripTypes()
    {
        using var programsNode = ProgramRunsWith(NodeCalled("node-22.12", NodeThatCannotStripTypes), "22.12.0");
        var source = Program();

        var checkedCopy = await CompileCheck.RunAsync(source, source.Lines, null, CancellationToken.None);

        Assert.False(checkedCopy.Ran, $"Said to be checked, with: {string.Join(" | ", checkedCopy.Lines.Select(line => line.Text))}");
    }

    [Fact]
    public async Task ACopyIsCheckedByTheNodeTheProgramRunsWith()
    {
        using var programsNode = ProgramRunsWith(NodeCalled("node-24.19", NodeThatStripsTypes), "24.19.0");
        var source = Program();

        var checkedCopy = await CompileCheck.RunAsync(source, source.Lines, null, CancellationToken.None);

        Assert.True(checkedCopy.Ran);
        Assert.Contains($"{CheckedBy}{TypeScriptCheck.Arguments} \"grades.ts\"", checkedCopy.Lines.Select(line => line.Text));
    }
}
