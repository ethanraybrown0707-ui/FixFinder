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
/// Java and C# - up to 10 together, 1 a commit up to 5 when there is git history, 1 a problem up to 5 - out of the points
/// measured, as a score out of 100, in the plan's bands.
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
            "reached by 3 callers out to 4 calls away (12 of 20), complexity 3 (2 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 10), 0 problems found in it (0 of 5)",
            "`report` on line 9: 24 of 100, low - called from 2 places (6 of 15), connected by calls to 2 functions (6 of 15), " +
            "reached by 2 callers out to 4 calls away (8 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 10), 0 problems found in it (0 of 5)",
            "`main` on line 13: 19 of 100, low - called from 1 place (3 of 15), connected by calls to 3 functions (9 of 15), " +
            "reached by 1 caller out to 4 calls away (4 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 10), 0 problems found in it (0 of 5)",
        ], Criticality.Of(program, graph, path, commitsByFile: null, problemLines: []).Select(function => function.Said));
    }

    /// <summary>With git history its file's commits count, out of 90; a problem on one of its lines counts too - average's 26, 3 and 1 make 30 of 90, 33.</summary>
    [Fact]
    public async Task ItsFilesCommitsAndItsProblemsCount()
    {
        var (program, graph, path) = await ReadAsync();

        var average = Criticality.Of(program, graph, path, new Dictionary<string, int> { [path] = 3 }, [(path, 6)])
            .Single(function => function.Function.Name == "average");

        Assert.Equal(33, average.Score);
        Assert.Contains(new CriticalityPart("its file changed in 3 commits read", 3, 5), average.Parts);
        Assert.Contains(new CriticalityPart("1 problem found in it", 1, 5), average.Parts);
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
        const string never = "how much it runs is not measured.";
        Assert.Equal($"Each score is the points its parts scored out of the 90 that could be measured, as a score out of 100; {never}",
                     Criticality.OutOfSaid(hasGitHistory: true, textRunsRead: true));
        Assert.Equal($"Each score is the points its parts scored out of the 90 that could be measured, as a score out of 100 - the places where text " +
                     $"runs as code, a command or SQL are read only in Python, Java and C#, so each function's security was read from its names alone; {never}",
                     Criticality.OutOfSaid(hasGitHistory: true, textRunsRead: false));
        Assert.Equal($"Each score is the points its parts scored out of the 85 that could be measured, as a score out of 100 - the program has no " +
                     $"git history, so how often its files changed was not measured, and the places where text runs as code, a command or SQL are read " +
                     $"only in Python, Java and C#, so each function's security was read from its names alone; {never}", Criticality.OutOfSaid(hasGitHistory: false, textRunsRead: false));
    }

    /// <summary>
    /// A C# method that starts a process has one place where text runs, 5 of 10: Run's 3, 3, 4, 0, 0 and 5 make 15 of the 85 a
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
            "out to 4 calls away (4 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), 1 place where text runs as code, a command or SQL, and no names that say it handles logins, authorisation, sessions, encryption or tokens (5 of 10), 0 problems found in it (0 of 5)",
            "`Tool.Main` on line 7: 4 of 100, low - called from 0 places (0 of 15), connected by calls to 1 function (3 of 15), reached by 0 callers " +
            "out to 4 calls away (0 of 20), complexity 1 (0 of 10), no names that say it handles money, credentials, medical records, permissions or personal details (0 of 10), 0 places where text runs as code, a command or SQL, and no names that say it handles logins, authorisation, sessions, encryption or tokens (0 of 10), 0 problems found in it (0 of 5)",
        ], Criticality.Of(program, CallGraph.Of(program), path, commitsByFile: null, problemLines: []).Select(function => function.Said));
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
        ], Criticality.ByFile(program, CallGraph.Of(program), commitsByFile: null, problemLines: []));

        // The importance map has every function of each, in the file's order: Main only calls Show, 3 of 85, 4; Count, called by nothing, 0.
        var map = Criticality.Map(program, CallGraph.Of(program), commitsByFile: null, problemLines: []);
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

        var file = Assert.Single(Criticality.Map(program, CallGraph.Of(program), commitsByFile: null, problemLines: []));
        Assert.Equal("many.js", file.File);
        Assert.Equal(40, file.Functions.Count);
        Assert.Equal(2, file.LeftOut);
        Assert.Equal("and 2 more", file.LeftOutSaid);
        Assert.Equal("`step1` 0 low", file.Functions[0].Said);

        var (marks, graph, _) = await ReadAsync();
        Assert.Empty(Criticality.Map(marks, graph, commitsByFile: null, problemLines: []));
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

        Assert.Empty(Criticality.ByFile(program, graph, commitsByFile: null, problemLines: []));
    }

    /// <summary>A check of the code gives the list and what it is out of: a file in no git repository, so out of 85.</summary>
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
        Assert.Equal(Criticality.OutOfSaid(hasGitHistory: false, textRunsRead: false), report.CriticalityOutOf);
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
