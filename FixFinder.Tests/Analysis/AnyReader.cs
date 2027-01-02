using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>A program as its language's own reader has it, for tests that ask the same of several languages.</summary>
internal static class AnyReader
{
    /// <summary>The program, or null where the language's own tools, which the reader asks, are not installed.</summary>
    public static async Task<IrProgram?> ReadAsync(string path) => Path.GetExtension(path) switch
    {
        ".py" => PythonFrontend.FindInterpreter() is { } python ? await PythonFrontend.ReadAsync([path], python) : null,
        ".java" => JavaFrontend.FindTools() is { } tools ? await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java) : null,
        ".go" => GoFrontend.FindGo(path) is { } go ? await GoFrontend.ReadAsync([path], go) : null,
        ".ps1" => PowerShellFrontend.FindPowerShell() is { } powerShell ? await PowerShellFrontend.ReadAsync([path], powerShell) : null,
        ".js" => await JavaScriptFrontend.ReadAsync([path]),
        ".php" => await PhpFrontend.ReadAsync([path]),
        ".cs" => await CSharpFrontend.ReadAsync([path]),
        ".c" or ".cpp" => await CFrontend.ReadAsync([path]),
        ".rs" => await RustFrontend.ReadAsync([path]),
        ".sh" => await BashFrontend.ReadAsync([path]),
        ".kt" => await KotlinFrontend.ReadAsync([path]),
        ".swift" => await SwiftFrontend.ReadAsync([path]),
        var other => throw new InvalidOperationException($"no reader for {other}"),
    };
}
