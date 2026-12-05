using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// A check scores the program's functions for criticality once, and says them as a list, by file, as a map and in the
/// priority from that one scoring: each says what it said when it scored them itself.
/// </summary>
public class ScoredOnceTests : IDisposable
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

    /// <summary>A history that gives each file a different risk, so a scoring that asked it again would have to ask it alike.</summary>
    private static int? HistoricalRiskOf(string file) => Path.GetFileName(file) == "Stats.cs" ? 60 : 20;

    [Fact]
    public async Task TheListTheFilesAndTheMapFromOneScoringAreWhatEachSaidScoringItself()
    {
        var (program, graph, stats) = await ReadAsync();

        var scored = Criticality.Measured(program, graph, HistoricalRiskOf);

        Assert.Equal(Criticality.Of(program, graph, stats, HistoricalRiskOf).Select(function => function.Said),
                     Criticality.Of(scored, stats).Select(function => function.Said));
        Assert.Equal(Criticality.Of(program, graph, null, HistoricalRiskOf).Select(function => function.Said),
                     Criticality.Of(scored, null).Select(function => function.Said));
        Assert.Equal(Criticality.ByFile(program, graph, HistoricalRiskOf), Criticality.ByFile(scored));
        Assert.Equal(Criticality.Map(program, graph, HistoricalRiskOf).Select(file => file.Said), Criticality.Map(scored).Select(file => file.Said));
        Assert.NotEmpty(Criticality.ByFile(scored));
    }

    [Fact]
    public async Task ThePriorityFromTheScoringAlreadyDoneIsThePriorityItWorkedOutItself()
    {
        var (program, graph, stats) = await ReadAsync();
        var findings = new List<Finding>
        {
            new()
            {
                Kind = FindingKind.Runtime, Severity = Severity.Error, Confidence = Confidence.Likely, File = stats, Line = 7,
                Title = "Title", Explanation = "", WhyItMatters = "", SuggestedFix = "", CorrectedExample = "",
                RuleId = "analysis-division-by-zero", Witness = "`marks` is empty",
            },
        };

        var itself = Priority.Of(program, graph, stats, findings, [], HistoricalRiskOf, programRan: false);
        var fromScored = Priority.Of(program, graph, stats, findings, [], HistoricalRiskOf, programRan: false,
                                     Criticality.Measured(program, graph, HistoricalRiskOf));

        Assert.NotEmpty(itself);
        Assert.Equal(itself.Select(function => function.Said), fromScored.Select(function => function.Said));
    }
}
