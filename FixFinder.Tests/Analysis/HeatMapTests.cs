using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Checking;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// The V8 plan's heat map: the importance map made in a check shows, beside each function's criticality, its suspicion,
/// its priority, how many of the check's findings are in it and how sure the surest of them is - each from the same
/// weighing the list of functions to look at first is made from.
/// </summary>
public class HeatMapTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<(IrProgram Program, CallGraph Graph, string Stats)> ReadAsync()
    {
        var stats = Path.Combine(_temp.Path, "Stats.cs");
        var report = Path.Combine(_temp.Path, "Report.cs");
        await File.WriteAllTextAsync(stats, "static class Stats\n{\n    public static double Mean(int[] marks)\n    {\n        var total = 0;\n" +
                                            "        foreach (var mark in marks) total += mark;\n        return (double)total / marks.Length;\n    }\n\n" +
                                            "    public static int Count(int[] marks) => marks.Length;\n\n" +
                                            "    public static decimal Salary(decimal pay, int months) => pay / months;\n}\n");
        await File.WriteAllTextAsync(report, "class Report\n{\n    static void Show(int[] marks) => System.Console.WriteLine(Stats.Mean(marks));\n\n" +
                                             "    static void Main()\n    {\n        Show([70, 80]);\n        Show([]);\n" +
                                             "        System.Console.WriteLine(Stats.Salary(100m, 0));\n    }\n}\n");
        var program = await CSharpFrontend.ReadAsync([stats, report]);
        return (program, CallGraph.Of(program), stats);
    }

    private static Finding Found(string path, int line, string rule, Confidence confidence) => new()
    {
        Kind = FindingKind.Runtime, Severity = Severity.Error, Confidence = confidence, File = path, Line = line,
        Title = "Title", Explanation = "", WhyItMatters = "", SuggestedFix = "", CorrectedExample = "",
        RuleId = rule, Witness = "`marks` is empty",
    };

    private static int? HistoricalRiskOf(string file) => Path.GetFileName(file) == "Stats.cs" ? 60 : 20;

    private static FunctionPriority Weighed(int suspicion, int priority) =>
        new(Function: null!, Score: priority, Criticality: 0, Suspicion: suspicion, HistoricalRisk: null, Verification: null);

    [Fact]
    public void BesideItsCriticalityAFunctionShowsItsSuspicionPriorityFindingsAndTheSurestOfThem()
    {
        Assert.Equal("suspicion 95, priority 57, 2 findings, the surest certain", new HeatBeside(95, 57, 2, Confidence.Certain).Said);
        Assert.Equal("suspicion 30, priority 41, 1 finding, the surest likely", new HeatBeside(30, 41, 1, Confidence.Likely).Said);
        Assert.Equal("suspicion 0, priority 12, no finding", new HeatBeside(0, 12, 0, null).Said);

        Assert.Equal("`mean` 52 standard", new HeatOfFunction("`mean`", 3, 52, "standard").Said);
        Assert.Equal("`mean` 52 standard, suspicion 95, priority 57, 2 findings, the surest certain",
                     new HeatOfFunction("`mean`", 3, 52, "standard") { Beside = new HeatBeside(95, 57, 2, Confidence.Certain) }.Said);
    }

    [Fact]
    public void TheSurestOfAFunctionsFindingsIsTheOneAxiomIsSurestOf()
    {
        var findings = new[] { Found("a.cs", 1, "r", Confidence.Possible), Found("a.cs", 2, "r", Confidence.Certain), Found("a.cs", 3, "r", Confidence.Likely) };

        Assert.Equal(new HeatBeside(40, 33, 3, Confidence.Certain), HeatBeside.Of(Weighed(suspicion: 40, priority: 33), findings));
        Assert.Equal(new HeatBeside(40, 33, 1, Confidence.Possible), HeatBeside.Of(Weighed(suspicion: 40, priority: 33), [findings[0]]));
        Assert.Equal(new HeatBeside(0, 9, 0, null), HeatBeside.Of(Weighed(suspicion: 0, priority: 9), []));
    }

    [Fact]
    public async Task EachFindingIsCountedInTheFunctionItIsIn()
    {
        var (program, _, stats) = await ReadAsync();
        var inMean = Found(stats, 7, "analysis-division-by-zero", Confidence.Likely);
        var alsoInMean = Found(stats, 6, "analysis-null-used", Confidence.Possible);
        var inSalary = Found(stats, 12, "analysis-division-by-zero", Confidence.Certain);
        var withNoLine = Found(stats, 7, "analysis-division-by-zero", Confidence.Certain) with { Line = null };

        var findingsIn = Priority.FindingsByFunction(program, [inMean, inSalary, alsoInMean, withNoLine]);

        Assert.Equal([inMean, alsoInMean], findingsIn[program.AllFunctions.Single(function => function.Name == "Mean")]);
        Assert.Equal([inSalary], findingsIn[program.AllFunctions.Single(function => function.Name == "Salary")]);
        Assert.Empty(findingsIn[program.AllFunctions.Single(function => function.Name == "Count")]);
    }

    [Fact]
    public async Task TheListToLookAtFirstFromEveryFunctionWeighedIsTheListWorkedOutForItself()
    {
        var (program, graph, stats) = await ReadAsync();
        List<Finding> findings = [Found(stats, 7, "analysis-division-by-zero", Confidence.Likely), Found(stats, 12, "analysis-division-by-zero", Confidence.Certain)];
        var scored = Criticality.Measured(program, graph, HistoricalRiskOf);

        var everyWeighed = Priority.Every(scored, Suspicion.Measured(program, findings, []), Priority.FindingsByFunction(program, findings),
                                          HistoricalRiskOf, verificationMeasured: false);

        Assert.Equal(scored.Count, everyWeighed.Count);
        foreach (var chosenFile in new string?[] { stats, null })
        {
            var itself = Priority.Of(program, graph, chosenFile, findings, [], HistoricalRiskOf, programRan: false);
            Assert.NotEmpty(itself);
            Assert.Equal(itself.Select(function => function.Said), Priority.Of(everyWeighed, chosenFile).Select(function => function.Said));
        }
    }

    [Fact]
    public async Task TheMapMadeInACheckShowsBesideEachFunctionWhatItsWeighingGave()
    {
        var (program, graph, stats) = await ReadAsync();
        List<Finding> findings = [Found(stats, 7, "analysis-division-by-zero", Confidence.Likely), Found(stats, 12, "analysis-division-by-zero", Confidence.Certain)];
        var scored = Criticality.Measured(program, graph, HistoricalRiskOf);
        var findingsIn = Priority.FindingsByFunction(program, findings);
        var everyWeighed = Priority.Every(scored, Suspicion.Measured(program, findings, []), findingsIn, HistoricalRiskOf, verificationMeasured: false);

        var map = Criticality.Map(scored, function => HeatBeside.Of(everyWeighed.Single(weighed => weighed.Function == function), [.. findingsIn[function]]));

        var mapped = map.SelectMany(file => file.Functions).ToList();
        Assert.Equal(scored.Count, mapped.Count);
        Assert.All(mapped, function => Assert.NotNull(function.Beside));

        // Without what is beside them, the map is the map of the code alone.
        Assert.Equal(Criticality.Map(scored).Select(file => file.Functions.Select(function => (function.Name, function.Line, function.Score, function.Band))),
                     map.Select(file => file.Functions.Select(function => (function.Name, function.Line, function.Score, function.Band))));

        var mean = mapped.Single(function => function.Name == "`Stats.Mean`");
        var meanSuspicion = Suspicion.Measured(program, findings, []).Single(measured => measured.Function.Name == "Mean").Score;
        Assert.Equal(new HeatBeside(meanSuspicion, mean.Beside!.Priority, 1, Confidence.Likely), mean.Beside);
        Assert.True(meanSuspicion > 0);
        Assert.Equal(1, mapped.Single(function => function.Name == "`Stats.Salary`").Beside!.Findings);
        Assert.EndsWith(", no finding", mapped.Single(function => function.Name == "`Stats.Count`").Said, StringComparison.Ordinal);

        // The priority beside each function is the one the list to look at first gives it.
        foreach (var listed in Priority.Of(everyWeighed, stats))
            Assert.Equal(listed.Score, mapped.Single(function => function.Name == CallGraph.NameOf(listed.Function)).Beside!.Priority);
    }

    [Fact]
    public void TheSavedPageShowsWhatIsBesideEachFunctionOnItsChip()
    {
        var page = new ReportPage
        {
            Program = "Report.cs", Language = "C#", CheckedAt = DateTimeOffset.Now, SyntaxSummary = "No syntax errors", LogicSummary = "No logic mistakes found in the code",
            Findings = [], Criticality = ["`Report.Show` on line 3: 19 of 100, low"], CriticalityOutOf = Criticality.OutOfSaid(false, true),
            CriticalityMap = [new HeatOfFile("Report.cs", [
                new HeatOfFunction("`Report.Show`", 3, 19, "low") { Beside = new HeatBeside(45, 30, 1, Confidence.Likely) },
                new HeatOfFunction("`Report.Main`", 5, 72, "high") { Beside = new HeatBeside(0, 32, 0, null) }], 0)],
        }.ToHtml();

        Assert.Contains("and beside it its suspicion, its priority, how many findings are in it and how sure the surest of them is.</p>", page, StringComparison.Ordinal);
        Assert.Contains("<span class=\"heat low\" title=\"line 3: 19 of 100, low, suspicion 45, priority 30, 1 finding, the surest likely\">" +
                        "<code>Report.Show</code> 19 <span class=\"beside\">suspicion 45, priority 30, 1 finding, the surest likely</span></span> " +
                        "<span class=\"heat high\" title=\"line 5: 72 of 100, high, suspicion 0, priority 32, no finding\">" +
                        "<code>Report.Main</code> 72 <span class=\"beside\">suspicion 0, priority 32, no finding</span></span></p>", page, StringComparison.Ordinal);
    }

    private const string Marks = """
        def average(marks):
            total = 0
            count = 0
            for mark in marks:
                total += mark
                count += 1
            return total / count


        def highest(marks):
            return max(marks)


        def lowest(marks):
            return min(marks)


        def passed(marks):
            return [mark for mark in marks if mark >= 40]


        def report(marks):
            print(average(marks), highest(marks), lowest(marks), passed(marks))


        def main():
            report([70, 80])
            report([])


        main()
        """;

    /// <summary>
    /// A check of a Python file of six functions - more than the lists show whole, so it is mapped - gives each function on
    /// the map what is beside it, and the priority beside each listed function is the one the list says.
    /// </summary>
    [Fact]
    public async Task ACheckOfTheCodeMapsEveryFunctionWithWhatIsBesideIt()
    {
        var path = Path.Combine(_temp.Path, "marks.py");
        await File.WriteAllTextAsync(path, Marks.ReplaceLineEndings("\n"));
        using var http = new FixFinder.Core.Http.FixFinderHttpClient();
        var launch = FixFinder.Core.Execution.TargetFactory.FromFile(path);
        if (!launch.Ok) return;

        var report = await new ProgramChecker(http, new FixFinder.Core.Sources.FixSourceRegistry())
        {
            Language = FixFinder.Core.CodeLanguage.Of(path)!,
        }.CheckCodeAsync(launch);

        var mapped = Assert.Single(report.CriticalityMap).Functions;
        Assert.Equal(["`average`", "`highest`", "`lowest`", "`passed`", "`report`", "`main`"], mapped.Select(function => function.Name));
        Assert.All(mapped, function => Assert.NotNull(function.Beside));

        // Every finding of the check on a line of one of these functions is counted beside it: the functions' first and
        // last lines in Marks.
        (int First, int Last)[] linesOfEach = [(1, 7), (10, 11), (14, 15), (18, 19), (22, 23), (26, 28)];
        Assert.Equal(linesOfEach.Select(lines => lines.First), mapped.Select(function => function.Line));
        foreach (var (function, lines) in mapped.Zip(linesOfEach))
            Assert.Equal(report.Findings.Count(finding => string.Equals(Path.GetFullPath(finding.File), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) &&
                                                          finding.Line >= lines.First && finding.Line <= lines.Last),
                         function.Beside!.Findings);
        Assert.True(mapped[0].Beside!.Findings > 0, "the division by a count that is 0 for an empty list is found in `average`");

        foreach (var listed in report.Priority)
        {
            var name = Regex.Match(listed, "^(`[^`]+`) on line").Groups[1].Value;
            var priority = int.Parse(Regex.Match(listed, @": priority (\d+) of 100").Groups[1].Value);
            Assert.Equal(priority, mapped.Single(function => function.Name == name).Beside!.Priority);
        }
    }
}
