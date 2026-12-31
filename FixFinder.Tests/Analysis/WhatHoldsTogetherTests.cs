using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Programs in nine languages that fail only where a line says so, <c>fails: null-used</c>. Every other line is safe for a reason
/// that has to be put together: a question asked twice has one answer, a list asked whether it has a first node has a last one, and
/// a line past the one that would have failed is only reached where that one did not.
/// </summary>
public partial class WhatHoldsTogetherTests(ITestOutputHelper output)
{
    private static string Folder => Path.Combine(AppContext.BaseDirectory, "Fixtures", "HoldsTogether");

    [GeneratedRegex(@"(?:#|//) fails: (?<check>[\w-]+)\s*$")]
    private static partial Regex Fails();

    public static TheoryData<string> Programs => [.. Directory.EnumerateFiles(Folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Programs))]
    public async Task OnlyTheLinesThatFailAreFound(string name)
    {
        var path = Path.Combine(Folder, name);
        if (await ReadAsync(path) is not { } program) return;
        Assert.Empty(program.Problems);

        var lines = await File.ReadAllLinesAsync(path);
        var expected = lines.Select((line, at) => (Match: Fails().Match(line), Line: at + 1)).Where(each => each.Match.Success)
            .Select(each => $"line {each.Line}: {each.Match.Groups["check"].Value}");

        var findings = AbstractChecks.Run(program, new SourceText()).Where(finding => finding.Severity != Severity.Suggestion).OrderBy(finding => finding.Span.Line).ToList();
        foreach (var finding in findings) output.WriteLine($"line {finding.Span.Line}: {finding.CheckId}: {finding.Message}");

        Assert.Equal(expected, findings.Select(finding => $"line {finding.Span.Line}: {finding.CheckId["analysis-".Length..]}"));
    }

    /// <summary>The program as its language's reader has it; null where the language's own tools, which the reader asks, are not installed.</summary>
    private static async Task<IrProgram?> ReadAsync(string path) => Path.GetExtension(path) switch
    {
        ".py" => PythonFrontend.FindInterpreter() is { } python ? await PythonFrontend.ReadAsync([path], python) : null,
        ".java" => JavaFrontend.FindTools() is { } tools ? await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java) : null,
        ".go" => GoFrontend.FindGo(path) is { } go ? await GoFrontend.ReadAsync([path], go) : null,
        ".ps1" => PowerShellFrontend.FindPowerShell() is { } powerShell ? await PowerShellFrontend.ReadAsync([path], powerShell) : null,
        ".js" => await JavaScriptFrontend.ReadAsync([path]),
        ".php" => await PhpFrontend.ReadAsync([path]),
        ".cs" => await CSharpFrontend.ReadAsync([path]),
        ".c" or ".cpp" => await CFrontend.ReadAsync([path]),
        var other => throw new InvalidOperationException($"no reader for {other}"),
    };
}
