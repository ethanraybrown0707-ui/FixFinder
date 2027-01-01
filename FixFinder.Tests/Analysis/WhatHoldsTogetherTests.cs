using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Checking;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Programs in eleven languages that fail only where a line says so, <c>fails: null-used</c>. Every other line is safe for a reason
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
        if (await AnyReader.ReadAsync(path) is not { } program) return;
        Assert.Empty(program.Problems);

        var lines = await File.ReadAllLinesAsync(path);
        var expected = lines.Select((line, at) => (Match: Fails().Match(line), Line: at + 1)).Where(each => each.Match.Success)
            .Select(each => $"line {each.Line}: {each.Match.Groups["check"].Value}");

        var findings = AbstractChecks.Run(program, new SourceText()).Where(finding => finding.Severity != Severity.Suggestion).OrderBy(finding => finding.Span.Line).ToList();
        foreach (var finding in findings) output.WriteLine($"line {finding.Span.Line}: {finding.CheckId}: {finding.Message}");

        Assert.Equal(expected, findings.Select(finding => $"line {finding.Span.Line}: {finding.CheckId["analysis-".Length..]}"));
    }
}
