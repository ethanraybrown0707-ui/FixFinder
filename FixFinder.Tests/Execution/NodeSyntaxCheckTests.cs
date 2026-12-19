using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests.Execution;

/// <summary>
/// Which kind of code node is told a JavaScript file is when its syntax is checked - as Node.js takes the file when it runs it.
/// node --check itself passes a .js file it takes for a module by reading it, whatever is in it: Node.js 24.19 exits 0 for
/// import x from "y"; const total = (; - so the kind is told outright.
/// </summary>
public class NodeSyntaxCheckTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Save(string name, string content)
    {
        var path = Path.Combine(_temp.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Theory]
    [InlineData("grades.mjs", "const total = 1;\n", "module")]
    [InlineData("grades.cjs", "import fs from \"fs\";\n", "commonjs")]
    [InlineData("grades.js", "import fs from \"fs\";\n", "module")]
    [InlineData("grades.js", "export const total = 1;\n", "module")]
    [InlineData("grades.js", "import { readFileSync } from \"fs\";\n", "module")]
    [InlineData("grades.js", "const here = import.meta.url;\n", "module")]
    [InlineData("grades.js", "const fs = require(\"fs\");\nexports.total = 1;\n", "commonjs")]
    [InlineData("grades.js", "const loaded = import(\"./marks.js\");\n", "commonjs")]
    [InlineData("grades.js", "// import fs from \"fs\" is written further down\nconst total = 1;\n", "commonjs")]
    public void AFileIsTheKindNodeTakesItFor(string name, string code, string kind) =>
        Assert.Equal(kind, NodeSyntaxCheck.KindOf(Save(name, code), code));

    [Theory]
    [InlineData("{ \"type\": \"module\" }", "const fs = require(\"fs\");\n", "module")]
    [InlineData("{ \"type\": \"commonjs\" }", "import fs from \"fs\";\n", "commonjs")]
    [InlineData("{ \"name\": \"marks\" }", "import fs from \"fs\";\n", "module")]
    [InlineData("{ \"name\": \"marks\" }", "const fs = require(\"fs\");\n", "commonjs")]
    public void ThePackageAboveAJsFileSaysWhichItIs(string package, string code, string kind)
    {
        Save("package.json", package);
        Assert.Equal(kind, NodeSyntaxCheck.KindOf(Save(Path.Combine("src", "grades.js"), code), code));
    }

    [Fact]
    public void AnErrorInCodeReadOnItsInputIsSaidOfTheFile()
    {
        CapturedLine Printed(string text) => new(0, StreamKind.StdErr, text, TimeSpan.Zero);

        var said = NodeSyntaxCheck.AsSaidOf([Printed("[stdin]:2"), Printed("const total = (;"), Printed("SyntaxError: Unexpected token ';'")], @"C:\work\grades.js");

        Assert.Equal([@"C:\work\grades.js:2", "const total = (;", "SyntaxError: Unexpected token ';'"], said.Select(line => line.Text));
    }

    [Fact]
    public void JavaScriptWithJsxIsNotCompiledToCheckAFix()
    {
        Assert.False(CompileCheck.CanCheck(Save("App.js", "export default function App() {\n  return <h1>Hi</h1>;\n}\n")));
        Assert.True(CompileCheck.CanCheck(Save("grades.js", "export const total = 1;\n")));
    }
}

/// <summary>
/// A copy with a fix in it, and a program's code checked without running it, are checked as the kind of code Node.js takes
/// the file for - a module's mistake is found though node --check would pass it.
/// </summary>
public class NodeSyntaxCheckLiveTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Save(string name, string content)
    {
        var path = Path.Combine(_temp.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static bool HasNode() => TargetFactory.FindOnPath("node") is not null;

    [Theory]
    [InlineData("grades.js", "import fs from \"fs\";\nconst total = (;\n", false)]
    [InlineData("grades.js", "import fs from \"fs\";\nconst total = 1;\n", true)]
    [InlineData("grades.js", "const fs = require(\"fs\");\nconst total = (;\n", false)]
    [InlineData("grades.js", "#!/usr/bin/env node\nconst fs = require(\"fs\");\nreturn;\n", true)]
    [InlineData("grades.mjs", "import fs from \"fs\";\nconst total = (;\n", false)]
    public async Task ACopyIsCheckedAsTheKindOfCodeItIs(string name, string code, bool compiles)
    {
        if (!HasNode()) return;
        var source = SourceFile.Read(Save(name, code))!;

        var checkedCopy = await CompileCheck.RunAsync(source, source.Lines, null, CancellationToken.None);

        Assert.True(checkedCopy.Ran);
        Assert.Equal(compiles, checkedCopy.Clean);
        if (!compiles) Assert.Contains(checkedCopy.Errors[0].Frames, frame => frame.Line == 2);
    }

    [Fact]
    public async Task AnImportInAPackageOfCommonJsDoesNotCompile()
    {
        if (!HasNode()) return;
        Save("package.json", "{ \"type\": \"commonjs\" }");
        var source = SourceFile.Read(Save(Path.Combine("src", "grades.js"), "import fs from \"fs\";\nconst total = 1;\n"))!;

        var checkedCopy = await CompileCheck.RunAsync(source, source.Lines, null, CancellationToken.None);

        Assert.False(checkedCopy.Clean);
        Assert.Contains(checkedCopy.Lines, line => line.Text.Contains("Cannot use import statement outside a module", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AModulesMistakeIsFoundInItsOwnFileWithoutRunningIt()
    {
        if (!HasNode()) return;
        var main = Save("grades.js", "import { readFileSync } from \"fs\";\n\nconst total = (;\n");

        var report = await CompilerDiagnostics.CollectAsync(TargetFactory.FromFile(main), [main], CodeLanguage.JavaScript);

        var error = Assert.Single(report.Errors);
        Assert.Contains(error.Frames, frame => frame.Line == 3 && frame.File is { } file && Path.GetFileName(file) == "grades.js");
    }
}
