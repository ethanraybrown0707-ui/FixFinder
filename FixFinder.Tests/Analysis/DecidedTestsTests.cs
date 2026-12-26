using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// A test decided before it is reached is said wherever it is written, not only as an if's or a loop's condition: the test
/// of a choice written with ?:, a number compared with itself, and a test kept in a variable and checked later - each found
/// as never or always true on its line, with the choice it leaves unmade or the test the variable holds.
/// </summary>
public class DecidedTestsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IReadOnlyList<AnalysisFinding>> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "App.cs");
        await File.WriteAllTextAsync(path, code);
        return AbstractChecks.Run(await CSharpFrontend.ReadAsync([path]), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Java(string code)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Path.Combine(_temp.Path, "App.java");
        await File.WriteAllTextAsync(path, code);
        return AbstractChecks.Run(await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;
        var path = Path.Combine(_temp.Path, "app.py");
        await File.WriteAllTextAsync(path, code);
        return AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText());
    }

    private static AnalysisFinding Decided(IReadOnlyList<AnalysisFinding> findings) =>
        Assert.Single(findings, finding => finding.CheckId is "analysis-never-true" or "analysis-always-true");

    private static void NoneDecided(IReadOnlyList<AnalysisFinding> findings) =>
        Assert.DoesNotContain(findings, finding => finding.CheckId is "analysis-never-true" or "analysis-always-true");

    [Fact]
    public async Task AChoiceWhoseTestComparesANumberWithItselfIsNeverMade()
    {
        var findings = await CSharp("class Tally\n{\n    static int Pick(int n)\n    {\n        int result = (n > n) ? 1 : 0;\n        return result;\n    }\n}\n");

        var never = Decided(findings);
        Assert.Equal(("analysis-never-true", 5), (never.CheckId, never.Span.Line));
        Assert.Equal("`n > n` can never be true here, so `1` is never chosen", never.Message);
    }

    [Fact]
    public async Task AChoiceTheValuesDecideIsSaidWithTheChoiceItLeavesUnmade()
    {
        var findings = await CSharp("class Tally\n{\n    static string Size(int n)\n    {\n        if (n < 0) return \"none\";\n" +
                                    "        return n >= 0 ? \"some\" : \"none\";\n    }\n}\n");

        var always = Decided(findings);
        Assert.Equal(("analysis-always-true", 6), (always.CheckId, always.Span.Line));
        Assert.Equal("`n >= 0` is always true here, so `\"none\"` is never chosen", always.Message);
    }

    [Fact]
    public async Task AChoiceEitherWayIsLeftAlone() =>
        NoneDecided(await CSharp("class Tally\n{\n    static int Pick(int n, int m)\n    {\n        return n > m ? n : m;\n    }\n}\n"));

    [Fact]
    public async Task WhatTheCodeShortensWithQuestionMarksIsNotTakenForAChoiceItWrote() =>
        NoneDecided(await CSharp("class Tally\n{\n    static int Length()\n    {\n        string name = \"ada\";\n" +
                                 "        string label = name ?? \"none\";\n        return name?.Length ?? 0;\n    }\n}\n"));

    [Theory]
    [InlineData("int", "count < count", "analysis-never-true")]
    [InlineData("int", "count != count", "analysis-never-true")]
    [InlineData("int", "count == count", "analysis-always-true")]
    [InlineData("int", "count >= count", "analysis-always-true")]
    [InlineData("double", "count > count", "analysis-never-true")]
    public async Task ANumberComparedWithItselfIsDecidedAsItAlwaysComesOut(string type, string test, string found)
    {
        var findings = await CSharp($"class Tally\n{{\n    static int Pick({type} count)\n    {{\n        if ({test}) return 1;\n        return 0;\n    }}\n}}\n");

        var decided = Decided(findings);
        Assert.Equal((found, 5), (decided.CheckId, decided.Span.Line));
    }

    [Theory]
    [InlineData("count == count")]
    [InlineData("count <= count")]
    [InlineData("count != count")]
    public async Task ARealNumberComparedWithItselfOtherThanByLessOrMoreIsLeftAlone(string test) =>
        // NaN is not equal to itself, nor at most itself: only < and > come out the same for every real number.
        NoneDecided(await CSharp($"class Tally\n{{\n    static int Pick(double count)\n    {{\n        if ({test}) return 1;\n        return 0;\n    }}\n}}\n"));

    [Fact]
    public async Task ATestKeptInAVariableThatAnyNumberPassesIsSaidWhereItIsChecked()
    {
        var findings = await CSharp("class Gate\n{\n    static int Let(int n)\n    {\n        var total = 0;\n" +
                                    "        bool allowed = n > 0 || n < 10;\n        if (allowed) total++;\n        return total;\n    }\n}\n");

        var always = Decided(findings);
        Assert.Equal(("analysis-always-true", 7), (always.CheckId, always.Span.Line));
        Assert.Equal("`allowed` is always true here, so checking it changes nothing: `allowed` holds `n > 0 || n < 10`, from line 6", always.Message);
    }

    [Fact]
    public async Task ATestKeptInAVariableThatSomeNumbersFailIsLeftAlone() =>
        NoneDecided(await CSharp("class Gate\n{\n    static int Let(int n)\n    {\n        var total = 0;\n" +
                                 "        bool allowed = n > 0 && n < 10;\n        if (allowed) total++;\n        return total;\n    }\n}\n"));

    [Fact]
    public async Task JavaScriptsOrGivesBackOneOfItsSidesSoItIsNotWorkedOutAsATest()
    {
        var path = Path.Combine(_temp.Path, "app.js");
        await File.WriteAllTextAsync(path, "function label(name) {\n  const shown = name || \"anon\";\n  if (shown) return shown;\n  return \"\";\n}\n");

        NoneDecided(AbstractChecks.Run(await JavaScriptFrontend.ReadAsync([path]), new SourceText()));
    }

    [Fact]
    public async Task JavasChoiceAndKeptTestAreFoundOnTheLinesTheyAreWrittenOn()
    {
        if (await Java("public class App {\n    static long sink;\n    static void run(int n) {\n" +
                       "        int result = (n > n) ? 1 : 0; sink += result;\n" +
                       "        boolean allowed = (n > 0 || n < 10); if (allowed) sink++;\n    }\n}\n") is not { } findings) return;

        Assert.Contains(findings, finding => finding is { CheckId: "analysis-never-true", Span.Line: 4 });
        Assert.Contains(findings, finding => finding is { CheckId: "analysis-always-true", Span.Line: 5 });
    }

    [Fact]
    public async Task PythonsChoiceWithANumberComparedWithItselfIsNeverMade()
    {
        if (await Python("def pick():\n    n = int(input())\n    return 1 if n > n else 0\n") is not { } findings) return;

        var never = Decided(findings);
        Assert.Equal(("analysis-never-true", 3), (never.CheckId, never.Span.Line));
    }
}
