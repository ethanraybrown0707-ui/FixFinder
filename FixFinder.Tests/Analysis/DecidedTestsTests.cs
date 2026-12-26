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
    public async Task ATestKeptInAVariableThatAnyNumberPassesIsSaidOnceWhereItIsWritten()
    {
        var findings = await CSharp("class Gate\n{\n    static int Let(int n)\n    {\n        var total = 0;\n" +
                                    "        bool allowed = n > 0 || n < 10;\n        if (allowed) total++;\n        return total;\n    }\n}\n");

        var always = Decided(findings);
        Assert.Equal(("analysis-always-true", 6), (always.CheckId, always.Span.Line));
        Assert.Equal("`n > 0 || n < 10` is true for every value `n` can have, so it never gives false", always.Message);
    }

    [Fact]
    public async Task AKeptTestOnlyTheCodeBeforeDecidesIsSaidWhereItIsCheckedWithWhatItHolds()
    {
        var findings = await CSharp("class Gate\n{\n    static int Let(int n)\n    {\n        if (n < 5) return 0;\n" +
                                    "        bool big = n > 0;\n        if (big) return 1;\n        return 2;\n    }\n}\n");

        var always = Decided(findings);
        Assert.Equal(("analysis-always-true", 7), (always.CheckId, always.Span.Line));
        Assert.Equal("`big` is always true here, so checking it changes nothing: `big` holds `n > 0`, from line 6", always.Message);
    }

    [Theory]
    [InlineData("n > 0 || n < 10", "analysis-always-true")]
    [InlineData("0 < n || n < 10", "analysis-always-true")]
    [InlineData("n >= -5 || n <= -5", "analysis-always-true")]
    [InlineData("n != 3 || n != 4", "analysis-always-true")]
    [InlineData("flag || !flag", "analysis-always-true")]
    [InlineData("n < 0 && n > 10", "analysis-never-true")]
    [InlineData("!(n <= 7 || n > 7)", "analysis-never-true")]
    public async Task ATestGivenBackThatGivesOneAnswerForEveryValueIsSaidOnItsLine(string test, string found)
    {
        var findings = await CSharp($"class Gate\n{{\n    static bool Test(int n, int m, bool flag)\n    {{\n        return {test};\n    }}\n}}\n");

        var decided = Decided(findings);
        Assert.Equal((found, 5), (decided.CheckId, decided.Span.Line));
    }

    [Fact]
    public async Task ATestGivenBackIsSaidWithEveryNameItReads()
    {
        var findings = await CSharp("class Gate\n{\n    static bool InRange(int low, int high)\n    {\n        return low > 0 || low < 10 || high == 2;\n    }\n}\n");

        Assert.Equal("`low > 0 || low < 10 || high == 2` is true for every value `low` and `high` can have, so it never gives false", Decided(findings).Message);
    }

    [Fact]
    public async Task ATestPassedOnThatGivesOneAnswerForEveryValueIsSaid()
    {
        var findings = await CSharp("class Gate\n{\n    static void Show(bool shown) { }\n\n    static void Run(int n)\n    {\n" +
                                    "        Show(n < 1 && n > 1);\n    }\n}\n");

        var never = Decided(findings);
        Assert.Equal(("analysis-never-true", 7), (never.CheckId, never.Span.Line));
    }

    [Theory]
    [InlineData("int n, int m", "n > 0 || n < 0")]
    [InlineData("int n, int m", "n > 0 && m > 0")]
    [InlineData("int n, int m", "n == 3 || m != 3")]
    [InlineData("double n, int m", "n > 0 || n < 10")]
    [InlineData("long n, int m", "n > Size() || n < 10")]
    public async Task ATestGivenBackThatSomeValuesPassAndSomeFailIsLeftAlone(string parameters, string test) =>
        // A real number can be NaN, which is neither above 0 nor below 10; a call's answer is not one of the numbers worked with.
        NoneDecided(await CSharp($"class Gate\n{{\n    static int Size() => 4;\n\n    static bool Test({parameters})\n    {{\n        return {test};\n    }}\n}}\n"));

    [Fact]
    public async Task ATestGivenBackOnlyTheCodeBeforeItDecidesIsLeftAlone() =>
        NoneDecided(await CSharp("class Gate\n{\n    static bool Test(int n)\n    {\n        if (n < 5) return false;\n        return n > 0;\n    }\n}\n"));

    [Fact]
    public async Task ATestOfANameWrittenInCapitalsIsLeftAlone() =>
        NoneDecided(await CSharp("class Gate\n{\n    static bool Test(bool DEBUG)\n    {\n        return DEBUG || !DEBUG;\n    }\n}\n"));

    [Fact]
    public async Task JavasTestGivenBackIsFoundOnItsLine()
    {
        if (await Java("public class App {\n    static boolean inRange(int n) {\n        return n > 0 || n < 10;\n    }\n}\n") is not { } findings) return;

        var always = Decided(findings);
        Assert.Equal(("analysis-always-true", 3), (always.CheckId, always.Span.Line));
    }

    [Fact]
    public async Task PythonsTestGivenBackOfAWholeNumberIsFoundOnItsLine()
    {
        if (await Python("def in_range():\n    n = int(input())\n    return n > 0 or n < 10\n") is not { } findings) return;

        var always = Decided(findings);
        Assert.Equal(("analysis-always-true", 3), (always.CheckId, always.Span.Line));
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
