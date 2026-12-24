using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// The check made of a program before it runs never calls code checked that nothing checked. TypeScript is checked by the
/// Node.js the program runs with, not the one on PATH, and only by one that strips TypeScript's types: given any other, Axiom's
/// check says it cannot strip them and exits 0, and code nothing read was called checked, with no error. And a program its
/// language's own check could not read before it ran is never said to build. Each Node.js and each Lua is a stand-in - a .cmd
/// that answers what it is asked - on a PATH of the test's own, and found as the Node.js the program runs with in the places
/// Node.js installs are looked for in, as a test cannot install or uninstall one.
/// </summary>
public class CheckBeforeItRunsTests(ITestOutputHelper output) : IDisposable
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

    /// <summary>A lua that says its version when asked, and given a program prints what area.lua prints, and exits 0.</summary>
    private const string LuaThatRunsArea = """
        @echo off
        if "%~1"=="-v" (
          echo Lua 5.4.6
          exit /b 0
        )
        echo 49
        exit /b 0
        """;

    /// <summary>A program of the test's own, in a folder of its own, with Windows' line endings, as cmd.exe reads a batch file.</summary>
    private string ProgramCalled(string folder, string name, string script)
    {
        var program = Path.Combine(_temp.Path, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, script.ReplaceLineEndings("\r\n"));
        return program;
    }

    /// <summary>Programs are looked for on a PATH of the one folder holding this program, and no other, until disposed.</summary>
    private static IDisposable OnPathAlone(string program) => TargetFactory.LookingOnPath(Path.GetDirectoryName(program)!);

    /// <summary>The program runs with the Node.js given, of the version given - the Node.js a terminal runs, and no other here - until disposed.</summary>
    private static IDisposable ProgramRunsWith(string node, string version) =>
        Nodes.LookingIn(new Nodes.Places([], null, name => name == "node" ? node : null, _ => version));

    private string Written(string relative, string code)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code);
        return path;
    }

    /// <summary>A TypeScript program that compiles, as the one checked before it runs.</summary>
    private string TypeScriptProgram() => Written(Path.Combine("program", "grades.ts"), "const marks: number[] = [70, 80, 90];\nconsole.log(marks[0]);\n");

    private static IEnumerable<string> Said(CompilerReport report) => report.Output.Select(line => line.Text);

    /// <summary>
    /// A program whose Node.js - the one on PATH, and no other here - does not strip types is not checked before it runs, and the
    /// report says why, with nothing its check said. Axiom never runs such a program, so the plan is made by hand as Axiom would
    /// make it, to run the program with that Node.js.
    /// </summary>
    [Fact]
    public async Task TypeScriptIsNotCheckedWhenTheNodeTheProgramRunsWithCannotStripTypes()
    {
        var file = TypeScriptProgram();
        var node = ProgramCalled("node-22.12", "node.cmd", NodeThatCannotStripTypes);
        using var onPath = OnPathAlone(node);
        using var programsNode = ProgramRunsWith(node, "22.12.0");
        var plan = new LaunchPlan(new TargetSpec { ExecutablePath = node, Arguments = "\"grades.ts\"", WorkingDirectory = Path.GetDirectoryName(file)! }, null,
            "Running grades.ts with Node.js 22.12.0 (on PATH).") { ChosenFile = file };

        var report = await CompilerDiagnostics.CollectAsync(plan, [file], CodeLanguage.TypeScript);

        Assert.False(report.Checked, $"Said to be checked, with: {string.Join(" | ", Said(report))}");
        Assert.Equal("The Node.js the program runs with - Node.js 22.12.0 (on PATH) - does not strip TypeScript's types, as its " +
                     "process.features.typescript says, so the code could not be checked before it ran.", report.Problem);
        Assert.Empty(report.Output);
    }

    /// <summary>
    /// The Node.js on PATH does not strip types, and the program runs with another that does - one a project's .nvmrc chose, say:
    /// the program is checked by the one it runs with, and so are its types, when TypeScript's compiler is here.
    /// </summary>
    [Fact]
    public async Task TypeScriptIsCheckedByTheNodeTheProgramRunsWith()
    {
        var file = TypeScriptProgram();
        using var onPath = OnPathAlone(ProgramCalled("node-on-path", "node.cmd", NodeThatCannotStripTypes));
        using var programsNode = ProgramRunsWith(ProgramCalled("node-24.19", "node.cmd", NodeThatStripsTypes), "24.19.0");
        var plan = TargetFactory.FromFile(file);
        Assert.True(plan.Ok, plan.Problem);

        var report = await CompilerDiagnostics.CollectAsync(plan, [file], CodeLanguage.TypeScript);
        foreach (var line in Said(report)) output.WriteLine($"  | {line}");

        Assert.True(report.Checked, report.Problem);
        Assert.Contains($"{CheckedBy}{TypeScriptCheck.Arguments} \"grades.ts\"", Said(report));
        Assert.DoesNotContain(Said(report), line => line.Contains("cannot strip", StringComparison.Ordinal));

        if (TypeScriptCompiler.For(file) is not { ChecksAsNodeRuns: true } compiler)
        {
            output.WriteLine("The types were not checked here: no TypeScript compiler of 5.0 or later is installed.");
            return;
        }

        Assert.Contains(Said(report), line => line.StartsWith($"{CheckedBy}\"{compiler.Launcher}\" --noEmit", StringComparison.Ordinal));
    }

    /// <summary>
    /// A Lua program whose lua is here and whose luac - Lua's compiler, which checks it - is not: it runs, and the report says why
    /// its code was not checked before it ran, and never that it builds.
    /// </summary>
    [Fact]
    public async Task AProgramItsLanguagesCheckCouldNotReadIsNeverSaidToBuild()
    {
        var file = Written(Path.Combine("lua-program", "area.lua"), "local side = 7\nprint(side * side)\n");
        using var onPath = OnPathAlone(ProgramCalled("lua-without-luac", "lua.cmd", LuaThatRunsArea));
        var plan = TargetFactory.FromFile(file);
        Assert.True(plan.Ok, plan.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Lua }.CheckAsync(plan);
        foreach (var note in report.Notes) output.WriteLine($"note: {note}");
        foreach (var looked in report.Coverage.LookedFor) output.WriteLine($"looked for: {looked}");

        Assert.Contains("luac was not found on PATH, so the code could not be checked before it ran.", report.Notes);
        Assert.Equal("Not checked before it ran, and it runs to the end", report.SyntaxSummary);
        Assert.Contains("Running it: Not checked before it ran, and it runs to the end.", report.Coverage.LookedFor);
    }
}
