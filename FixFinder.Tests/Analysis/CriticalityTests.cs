using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// How critical each function is, from a JavaScript program whose calls, complexity, history and problems are known, each
/// score worked out by hand from its parts: 3 points a calling place up to 15, 3 a connected function up to 15, 4 a
/// reaching caller up to 20, complexity less 1 up to 10, 2 a kind of sensitive data its names say it handles up to 10, 2 a
/// kind of security its names say it handles and 5 a place where text runs as code, a command or SQL - read in Python,
/// Java and C# - up to 15 together, its file's historical risk in fifths of a point up to 5 when it can be measured - out
/// of the points measured, as a score out of 100, in the V8 plan's bands.
/// </summary>
public class CriticalityTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Marks = """
        function average(marks) {
            let total = 0;
            for (const mark of marks) {
                if (mark > 0) total += mark;
            }
            return total / marks.length;
        }

        function report(marks) {
            console.log(average(marks));
        }

        function main() {
            report([]);
            report([70, 80]);
            console.log(average([1]));
        }

        main();
        """;

    private async Task<(IrProgram Program, CallGraph Graph, string Path)> ReadAsync()
    {
        var path = Path.Combine(_temp.Path, "marks.js");
        await File.WriteAllTextAsync(path, Marks.ReplaceLineEndings("\n"));
        var program = await JavaScriptFrontend.ReadAsync([path]);
        return (program, CallGraph.Of(program), path);
    }

    /// <summary>
    /// average: 2 calling places, 6; 2 connected, 6; reached by report, main and the top of the file, 12; complexity 3, 2; no
    /// sensitive names and none of security, 0 - 26 of 85, 31. report: 2 places, 6; main and average, 6; main and the top, 8;
    /// complexity 1, 0 - 20 of 85, 24. main: 1 place, 3; the top, report and average, 9; the top, 4 - 16 of 85, 19.
    /// </summary>
    [Fact]
    public async Task EachFunctionsScoreIsItsPartsOutOfWhatWasMeasured()
    {
        var (program, graph, path) = await ReadAsync();

        Assert.Equal([
            "`average` on line 1: 31 of 100, low - called from 2 places (6 of 15), connected by calls to 2 functions (6 of 15), " +
            "reached by 3 callers out to 4 calls away (12 of 20), complexity 3 (2 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 15)",
            "`report` on line 9: 24 of 100, low - called from 2 places (6 of 15), connected by calls to 2 functions (6 of 15), " +
            "reached by 2 callers out to 4 calls away (8 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 15)",
            "`main` on line 13: 19 of 100, low - called from 1 place (3 of 15), connected by calls to 3 functions (9 of 15), " +
            "reached by 1 caller out to 4 calls away (4 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 15)",
        ], Criticality.Of(program, graph, path, historicalRiskOf: _ => null).Select(function => function.Said));
    }

    /// <summary>Its file's historical risk counts in fifths of a point, out of 90: 48 of 100 is 2 of 5, and average's 26 and 2 make 28 of 90, 31.</summary>
    [Fact]
    public async Task ItsFilesHistoricalRiskCountsInFifthsOfAPoint()
    {
        var (program, graph, path) = await ReadAsync();

        var average = Criticality.Of(program, graph, path, _ => 48).Single(function => function.Function.Name == "average");

        Assert.Equal(31, average.Score);
        Assert.Contains(new CriticalityPart("its file's historical risk 48 of 100", 2, 5), average.Parts);
    }

    [Theory]
    [InlineData(100, "critical")]
    [InlineData(90, "critical")]
    [InlineData(89, "high")]
    [InlineData(70, "high")]
    [InlineData(69, "standard")]
    [InlineData(40, "standard")]
    [InlineData(39, "low")]
    [InlineData(0, "low")]
    public void TheBandsAreThePlans(int score, string band) => Assert.Equal(band, Criticality.BandOf(score));

    [Fact]
    public void WhatTheScoresAreOutOfSaysWhatWasNotMeasured()
    {
        const string never = "how much it runs is not measured, as only a deep check of a Python program runs a copy of it to count each function's calls.";
        Assert.Equal($"Each score is the points its parts scored out of the 90 that could be measured, as a score out of 100; {never}",
                     Criticality.OutOfSaid(historicalRiskMeasured: true, textRunsRead: true));
        Assert.Equal($"Each score is the points its parts scored out of the 90 that could be measured, as a score out of 100 - the places where text " +
                     $"runs as code, a command or SQL are read only in Python, Java and C#, so each function's security was read from its names alone; {never}",
                     Criticality.OutOfSaid(historicalRiskMeasured: true, textRunsRead: false));
        Assert.Equal($"Each score is the points its parts scored out of the 85 that could be measured, as a score out of 100 - its historical risk " +
                     $"was not measured, as the program has neither git history nor an earlier check, and the places where text runs as code, a command or SQL are read " +
                     $"only in Python, Java and C#, so each function's security was read from its names alone; {never}",
                     Criticality.OutOfSaid(historicalRiskMeasured: false, textRunsRead: false));
    }

    /// <summary>With every part measured - a run counted how much each function runs - a score is out of the plan's whole 100.</summary>
    [Fact]
    public void WithTheCallsCountedEveryPartIsMeasured()
    {
        Assert.Equal("Each score is the points its parts scored out of the 100 that could be measured, as a score out of 100; how much it runs is " +
                     "the times it started in a run of a copy of the program with each function's calls counted.",
                     Criticality.OutOfSaid(historicalRiskMeasured: true, textRunsRead: true, runtimeNotMeasuredBecause: null));
        Assert.Equal("Each score is the points its parts scored out of the 90 that could be measured, as a score out of 100; how much it runs is " +
                     "not measured, as the program was not run.",
                     Criticality.OutOfSaid(historicalRiskMeasured: true, textRunsRead: true, Criticality.ProgramNotRun));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 2)]
    [InlineData(9, 2)]
    [InlineData(10, 4)]
    [InlineData(99, 4)]
    [InlineData(100, 6)]
    [InlineData(999, 6)]
    [InlineData(1_000, 8)]
    [InlineData(9_999, 8)]
    [InlineData(10_000, 10)]
    [InlineData(5_000_000, 10)]
    public void HowMuchItRunsIsTwoPointsAndTwoMoreForEachTenfold(int timesStarted, int points) =>
        Assert.Equal(points, Criticality.RuntimePoints(timesStarted));

    /// <summary>
    /// A C# method that starts a process has one place where text runs, 5 of 15: Run's 3, 3, 4, 0, 0 and 5 make 15 of the 85 a
    /// C# program in no repository could score, 18; Main, which only calls it, 3 of 85, 4.
    /// </summary>
    [Fact]
    public async Task APlaceWhereTextRunsCountsInCSharp()
    {
        var path = Path.Combine(_temp.Path, "Tool.cs");
        await File.WriteAllTextAsync(path, "using System.Diagnostics;\n\nclass Tool\n{\n    static void Run(string command) => Process.Start(\"cmd.exe\", \"/c \" + command);\n\n" +
                                           "    static void Main(string[] args) => Run(args[0]);\n}\n");
        var program = await CSharpFrontend.ReadAsync([path]);

        Assert.Equal([
            "`Tool.Run` on line 5: 18 of 100, low - called from 1 place (3 of 15), connected by calls to 1 function (3 of 15), reached by 1 caller " +
            "out to 4 calls away (4 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), 1 place where text runs as code, a command or SQL, and no names that say it handles logins, authorisation, sessions, encryption or tokens (5 of 15)",
            "`Tool.Main` on line 7: 4 of 100, low - called from 0 places (0 of 15), connected by calls to 1 function (3 of 15), reached by 0 callers " +
            "out to 4 calls away (0 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), 0 places where text runs as code, a command or SQL, and no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 15)",
        ], Criticality.Of(program, CallGraph.Of(program), path, historicalRiskOf: _ => null).Select(function => function.Said));
    }

    /// <summary>
    /// A Python function called only inside a comprehension is scored with that call: mark, called from report's
    /// comprehension, 3; connected to report, 3; reached by report and the top of the file, 8; complexity 1 - 14 of 85,
    /// 16. report, called from the top, 3; connected to it and mark, 6; reached by the top, 4 - 13 of 85, 15. Before, mark
    /// was called from nowhere, scored 0 and was left out.
    /// </summary>
    [Fact]
    public async Task AFunctionCalledInsideAComprehensionIsScoredWithThatCall()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var path = Path.Combine(_temp.Path, "report.py");
        await File.WriteAllTextAsync(path, "def mark(value):\n    return value * 2\n\ndef report(values):\n    return [mark(value) for value in values]\n\n" +
                                           "print(report(list(range(12))))\n");
        var program = await PythonFrontend.ReadAsync([path], python);
        var graph = CallGraph.Of(program);

        Assert.Equal([
            "`mark` on line 1: 16 of 100, low - called from 1 place (3 of 15), connected by calls to 1 function (3 of 15), reached by 2 callers " +
            "out to 4 calls away (8 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), 0 places where text runs as code, a command or SQL, and no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 15)",
            "`report` on line 4: 15 of 100, low - called from 1 place (3 of 15), connected by calls to 2 functions (6 of 15), reached by 1 caller " +
            "out to 4 calls away (4 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), 0 places where text runs as code, a command or SQL, and no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 15)",
        ], Criticality.Of(program, graph, path, historicalRiskOf: _ => null).Select(function => function.Said));
    }

    /// <summary>
    /// The importance map counts a call another file makes inside a comprehension: stats.py's mark, imported and called in
    /// report.py's comprehension, scores the 16 above and puts its file first; unused, called by nothing, 0.
    /// </summary>
    [Fact]
    public async Task TheMapCountsACallAnotherFileMakesInsideAComprehension()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var stats = Path.Combine(_temp.Path, "stats.py");
        var report = Path.Combine(_temp.Path, "report.py");
        await File.WriteAllTextAsync(stats, "def mark(value):\n    return value * 2\n\ndef unused(value):\n    return value\n");
        await File.WriteAllTextAsync(report, "from stats import mark\n\ndef report(values):\n    return [mark(value) for value in values]\n\nprint(report([1, 2]))\n");
        var program = await PythonFrontend.ReadAsync([stats, report], python);

        Assert.Equal(["`stats.py`: `mark` 16 low, `unused` 0 low", "`report.py`: `report` 15 low"],
                     Criticality.Map(program, CallGraph.Of(program), historicalRiskOf: _ => null).Select(file => file.Said));
    }

    /// <summary>
    /// Two C# files by their most critical function: Report.Show, called from 2 places by Main, 6, connected to Main and
    /// Stats.Mean, 6, reached by Main, 4, complexity 1 - 16 of 85, 19; Stats.Mean, called from Show, 3, connected to it, 3,
    /// reached by Show and Main, 8, a foreach, 1 - 15 of 85, 18. Each file's other function, Main and Count, is low.
    /// </summary>
    [Fact]
    public async Task EachFileIsMappedByItsMostCriticalFunction()
    {
        var stats = Path.Combine(_temp.Path, "Stats.cs");
        var report = Path.Combine(_temp.Path, "Report.cs");
        await File.WriteAllTextAsync(stats, "static class Stats\n{\n    public static double Mean(int[] marks)\n    {\n        var total = 0;\n" +
                                            "        foreach (var mark in marks) total += mark;\n        return (double)total / marks.Length;\n    }\n\n" +
                                            "    public static int Count(int[] marks) => marks.Length;\n}\n");
        await File.WriteAllTextAsync(report, "class Report\n{\n    static void Show(int[] marks) => System.Console.WriteLine(Stats.Mean(marks));\n\n" +
                                             "    static void Main()\n    {\n        Show([70, 80]);\n        Show([]);\n    }\n}\n");
        var program = await CSharpFrontend.ReadAsync([stats, report]);

        Assert.Equal([
            "`Report.cs`: most critical `Report.Show` on line 3, 19 of 100, low; of its 2 functions 2 low",
            "`Stats.cs`: most critical `Stats.Mean` on line 3, 18 of 100, low; of its 2 functions 2 low",
        ], Criticality.ByFile(program, CallGraph.Of(program), historicalRiskOf: _ => null));

        // The importance map has every function of each, in the file's order: Main only calls Show, 3 of 85, 4; Count, called by nothing, 0.
        var map = Criticality.Map(program, CallGraph.Of(program), historicalRiskOf: _ => null);
        Assert.Equal(["`Report.cs`: `Report.Show` 19 low, `Report.Main` 4 low", "`Stats.cs`: `Stats.Mean` 18 low, `Stats.Count` 0 low"], map.Select(file => file.Said));
        Assert.Equal(new HeatOfFunction("`Stats.Count`", 10, 0, "low"), map[1].Functions[1]);
    }

    /// <summary>
    /// A file of one function more than the map shows maps its first 40 and says how many more it has; one of no more than
    /// the 5 the list shows, and no other file, has no map, as the list shows it whole.
    /// </summary>
    [Fact]
    public async Task TheMapShowsAFilesFirstFortyFunctionsAndHowManyMore()
    {
        var path = Path.Combine(_temp.Path, "many.js");
        await File.WriteAllTextAsync(path, string.Concat(Enumerable.Range(1, 42).Select(number => $"function step{number}() {{\n    return {number};\n}}\n\n")));
        var program = await JavaScriptFrontend.ReadAsync([path]);

        var file = Assert.Single(Criticality.Map(program, CallGraph.Of(program), historicalRiskOf: _ => null));
        Assert.Equal("many.js", file.File);
        Assert.Equal(40, file.Functions.Count);
        Assert.Equal(2, file.LeftOut);
        Assert.Equal("and 2 more", file.LeftOutSaid);
        Assert.Equal("`step1` 0 low", file.Functions[0].Said);

        var (marks, graph, _) = await ReadAsync();
        Assert.Empty(Criticality.Map(marks, graph, historicalRiskOf: _ => null));
    }

    [Fact]
    public void TheSavedPageShowsTheMapAsAChipForEachFunction()
    {
        var page = new ReportPage
        {
            Program = "Report.cs", Language = "C#", CheckedAt = DateTimeOffset.Now, SyntaxSummary = "No syntax errors", LogicSummary = "No logic mistakes found in the code",
            Findings = [], Criticality = ["`Report.Show` on line 3: 19 of 100, low"], CriticalityOutOf = Criticality.OutOfSaid(false, true),
            CriticalityMap = [new HeatOfFile("Report.cs", [new HeatOfFunction("`Report.Show`", 3, 19, "low"), new HeatOfFunction("`Report.Main`", 5, 72, "high")], 0)],
        }.ToHtml();

        Assert.Contains("<h3>Map</h3>", page, StringComparison.Ordinal);
        Assert.Contains("<p class=\"heatrow\"><span class=\"heatfile\">Report.cs</span> <span class=\"heat low\" title=\"line 3: 19 of 100, low\"><code>Report.Show</code> 19</span> " +
                        "<span class=\"heat high\" title=\"line 5: 72 of 100, high\"><code>Report.Main</code> 72</span></p>", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgramOfOneFileHasNoMap()
    {
        var (program, graph, _) = await ReadAsync();

        Assert.Empty(Criticality.ByFile(program, graph, historicalRiskOf: _ => null));
    }

    /// <summary>A check of the code gives the list and what it is out of: a file in no git repository, so out of 85, and a program not run.</summary>
    [Fact]
    public async Task ACheckOfTheCodeGivesTheListAndWhatItIsOutOf()
    {
        var path = Path.Combine(_temp.Path, "marks.js");
        await File.WriteAllTextAsync(path, Marks.ReplaceLineEndings("\n"));
        using var http = new FixFinder.Core.Http.FixFinderHttpClient();
        var launch = FixFinder.Core.Execution.TargetFactory.FromFile(path);
        if (!launch.Ok) return;

        var report = await new FixFinder.Core.Checking.ProgramChecker(http, new FixFinder.Core.Sources.FixSourceRegistry())
        {
            Language = FixFinder.Core.CodeLanguage.Of(path)!,
        }.CheckCodeAsync(launch);

        Assert.StartsWith("`average` on line 1: ", report.Criticality[0], StringComparison.Ordinal);
        Assert.Equal(3, report.Criticality.Count);
        Assert.Equal(Criticality.OutOfSaid(historicalRiskMeasured: false, textRunsRead: false, Criticality.ProgramNotRun), report.CriticalityOutOf);
    }

    [Fact]
    public void TheSavedPageListsThemWithWhatTheyAreOutOf()
    {
        var page = new ReportPage
        {
            Program = "marks.js", Language = "JavaScript", CheckedAt = DateTimeOffset.Now, SyntaxSummary = "No syntax errors", LogicSummary = "No logic mistakes found in the code",
            Findings = [], Criticality = ["`average` on line 1: 40 of 100, standard - called from 2 places (6 of 15)"], CriticalityOutOf = Criticality.OutOfSaid(false, false),
        }.ToHtml();

        Assert.Contains("<h2>How critical each function is</h2>", page, StringComparison.Ordinal);
        Assert.Contains("<li><code>average</code> on line 1: 40 of 100, standard - called from 2 places (6 of 15)</li>", page, StringComparison.Ordinal);
        Assert.Contains("out of the 85 that could be measured", page, StringComparison.Ordinal);
    }
}
