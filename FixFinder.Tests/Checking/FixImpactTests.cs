using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// What a fix was measured to do besides the findings it removes, from its file read again with the fix made, in a copy,
/// beside a copy as it is: the problems found then that were not found before, where a line the fix writes is matched by
/// the checks that found something on the lines it replaces; each function whose McCabe complexity it changes, matched by
/// name and by which of that name it is; nothing compared when the file reads less well; how the report, the JSON and an
/// action say it; and what two real Python fixes were measured to do.
/// </summary>
public class FixImpactTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static SourceFile Lines(int count) => new()
    {
        Path = @"C:\work\marks.py",
        Lines = [.. Enumerable.Range(1, count).Select(number => $"line {number}")],
    };

    private static LocalFix Fix(int startLine, int removeCount, params string[] newLines) => new()
    {
        RuleId = "logic-edit", Title = "Change it", Explanation = "", File = @"C:\work\marks.py",
        StartLine = startLine, RemoveCount = removeCount, NewLines = newLines,
    };

    /// <summary>A reading that found each of <paramref name="found"/>, each saying "<c>rule</c> on line <c>n</c>".</summary>
    private static CodeReading Reading(bool analysesRead, params (string RuleId, int Line)[] found) =>
        new(found.Select(place => new CodeFindingPlace(place.RuleId, place.Line)).ToHashSet(), analysesRead)
        {
            Said = found.ToDictionary(place => new CodeFindingPlace(place.RuleId, place.Line), place => $"{place.RuleId} on line {place.Line}."),
        };

    [Fact]
    public void AProblemFoundOnlyWithTheFixMadeIsOneItBringsAndOneThatOnlyMovedIsNot()
    {
        var asItIs = Reading(true, ("logic-python-result-discarded", 7));
        var withTheFix = Reading(true, ("logic-python-result-discarded", 8), ("analysis-none-attribute", 9));

        var impact = FixEffects.ImpactOf(Fix(4, 0, "added"), Lines(10), asItIs, withTheFix);

        Assert.Equal([new ProblemBrought("analysis-none-attribute", 9, "analysis-none-attribute on line 9.")], impact.Brought);
        Assert.False(impact.ReadsLessWell);
    }

    /// <summary>A line the fix writes has no line as it is to be matched with, so what was found on the lines it replaces stands for it.</summary>
    [Fact]
    public void AProblemOnALineTheFixWritesIsBroughtOnlyWhenItsCheckFoundNothingOnTheLinesReplaced()
    {
        var asItIs = Reading(true, ("logic-python-loop-one-short", 4));
        var withTheFix = Reading(true, ("logic-python-loop-one-short", 5), ("logic-python-none-comparison", 4));

        var impact = FixEffects.ImpactOf(Fix(4, 1, "changed", "changed too"), Lines(10), asItIs, withTheFix);

        Assert.Equal(["logic-python-none-comparison"], impact.Brought.Select(problem => problem.RuleId));
    }

    [Fact]
    public void AnAnalysisProblemIsNotComparedWhenEitherReadingCouldNotFollowTheValues()
    {
        var impact = FixEffects.ImpactOf(Fix(4, 1, "changed"), Lines(10), Reading(false),
                                          Reading(false, ("analysis-division-by-zero", 9), ("logic-python-bare-except", 2)));

        Assert.Equal(["logic-python-bare-except"], impact.Brought.Select(problem => problem.RuleId));
        Assert.False(impact.ComplexityMeasured);
    }

    /// <summary>A fix that leaves its file reading less well hides what is in it, so nothing is compared, and the report says why.</summary>
    [Fact]
    public void AFixAfterWhichTheFileReadsLessWellIsMeasuredAsDoingNothingAndSaysSo()
    {
        var asItIs = Reading(true, ("logic-python-loop-one-short", 2));

        var unreadable = FixEffects.ImpactOf(Fix(4, 1, "changed"), Lines(10), asItIs, Reading(false, ("logic-python-bare-except", 6)));
        var lessRead = FixEffects.ImpactOf(Fix(4, 1, "changed"), Lines(10), asItIs, Reading(true, ("logic-python-bare-except", 6)) with { PartsNotRead = 1 });

        Assert.All([unreadable, lessRead], impact =>
        {
            Assert.True(impact.ReadsLessWell);
            Assert.Empty(impact.Brought);
            Assert.Empty(impact.ComplexityChanged);
        });
        Assert.Equal(["With the fix made, in a copy, the file read less well - its parser could read less of it - so what the fix brings could not be compared."],
                     FindingText.WhatTheFixBrings(Found(4, "logic-python-loop-one-short") with { FixImpact = unreadable }));
    }

    /// <summary>
    /// Two functions named grade, the second written after report: each is matched with the grade it was, by which of the
    /// two it is, wherever the fix moves it; one only in the copy with the fix is not compared.
    /// </summary>
    [Fact]
    public void EachFunctionIsComparedWithItselfByNameAndTurnAndOnlyAChangedOneIsSaid()
    {
        var asItIs = Reading(true) with
        {
            Complexity = [new("`grade`", 1, 3), new("`report`", 9, 1), new("`grade`", 20, 2)],
        };
        var withTheFix = Reading(true) with
        {
            Complexity = [new("`grade`", 1, 2), new("`report`", 10, 1), new("`grade`", 21, 4), new("`helper`", 30, 5)],
        };

        var impact = FixEffects.ImpactOf(Fix(4, 1, "changed", "added"), Lines(40), asItIs, withTheFix);

        Assert.Equal([new ComplexityChange("`grade`", 3, 2), new ComplexityChange("`grade`", 2, 4)], impact.ComplexityChanged);
        Assert.True(impact.ComplexityMeasured);
    }

    private static Finding Found(int line, string rule) => new()
    {
        Kind = FindingKind.Logic,
        Severity = Severity.Warning,
        Confidence = Confidence.Likely,
        File = @"C:\work\marks.py",
        Line = line,
        Title = rule,
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = rule,
    };

    [Fact]
    public void TheReportSaysEachProblemBroughtAndEachComplexityChangedOrThatThereWereNone()
    {
        var brought = new FixImpact([new ProblemBrought("logic-python-bare-except", 6, "A bare except catches every error.")],
                                    [new ComplexityChange("`grade`", 3, 4)], ComplexityMeasured: true, ReadsLessWell: false);
        var none = new FixImpact([], [], ComplexityMeasured: true, ReadsLessWell: false);
        var noAnalyses = new FixImpact([], [], ComplexityMeasured: false, ReadsLessWell: false);

        Assert.Equal(["Found with the fix made, in a copy, and not before: A bare except catches every error - line 6 with the fix made.",
                      "The complexity of `grade` goes from 3 to 4, by McCabe's count."],
                     FindingText.WhatTheFixBrings(Found(4, "logic-edit") with { FixImpact = brought }));
        Assert.Equal(["No new problem was found with the fix made, in a copy, and the file read again by the same checks.",
                      "No function's complexity changes, by McCabe's count."],
                     FindingText.WhatTheFixBrings(Found(4, "logic-edit") with { FixImpact = none }));
        Assert.Equal(["No new problem was found with the fix made, in a copy, and the file read again by the same checks."],
                     FindingText.WhatTheFixBrings(Found(4, "logic-edit") with { FixImpact = noAnalyses }));
        Assert.Empty(FindingText.WhatTheFixBrings(Found(4, "logic-edit")));
    }

    /// <summary>
    /// An action of two findings of one rule, the fixes of both read again: a problem both fixes bring is said once, each
    /// fix's change in complexity is kept by the line the fix starts on, and what calls either finding is listed once.
    /// </summary>
    [Fact]
    public void AnActionGathersWhatItsFixesBringEachOnceAndWhatCallsThem()
    {
        var bareExcept = new ProblemBrought("logic-python-bare-except", 12, "A bare except catches every error.");
        var first = Found(4, "logic-python-mutable-default") with
        {
            Fix = Fix(4, 1, "changed"),
            FixImpact = new FixImpact([bareExcept], [new ComplexityChange("`add_mark`", 1, 2)], ComplexityMeasured: true, ReadsLessWell: false),
            CalledBy = ["`report`, on line 20"],
        };
        var second = Found(8, "logic-python-mutable-default") with
        {
            Fix = Fix(8, 1, "changed"),
            FixImpact = new FixImpact([bareExcept], [new ComplexityChange("`add_name`", 1, 2)], ComplexityMeasured: true, ReadsLessWell: false),
            CalledBy = ["`report`, on line 20", "the code at the top of marks.py, on line 25, through `report`"],
        };
        var notReadAgain = Found(14, "logic-python-mutable-default") with { Fix = Fix(14, 1, "changed") };

        var action = Assert.Single(RecommendedActions.Of([first, second, notReadAgain]));

        Assert.Equal(3, action.FixesWritten);
        Assert.Equal(2, action.FixesReadAgain);
        Assert.Equal([new ProblemBroughtBy(@"C:\work\marks.py", bareExcept)], action.ProblemsBrought);
        Assert.Equal([new ComplexityChangedBy(4, new ComplexityChange("`add_mark`", 1, 2)), new ComplexityChangedBy(8, new ComplexityChange("`add_name`", 1, 2))],
                     action.ComplexityChanged);
        Assert.Equal(["`report`, on line 20", "the code at the top of marks.py, on line 25, through `report`"], action.CalledBy);
    }

    private async Task<CheckReport?> CheckedAsync(string fileName, string code)
    {
        if (PythonFrontend.FindInterpreter() is null) return null;

        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code);
        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);
        return await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path)! }.CheckCodeAsync(launch);
    }

    /// <summary>
    /// A list given as a default is made once and shared by every call; its fix writes `if marks is None:` into the function,
    /// one decision more, so with it made add_mark's complexity goes from 1 to 2, and no new problem is found.
    /// </summary>
    [Fact]
    public async Task AMutableDefaultsFixWritesAnIfSoItsFunctionGrowsMoreComplexByOne()
    {
        if (await CheckedAsync("marks.py", "def add_mark(mark, marks=[]):\n    marks.append(mark)\n    return marks\n\n\nprint(add_mark(5))\nprint(add_mark(7))\n")
            is not { } report) return;

        var shared = Assert.Single(report.Findings, finding => finding.RuleId == "logic-python-mutable-default");
        var impact = Assert.IsType<FixImpact>(shared.FixImpact);
        Assert.Empty(impact.Brought);
        Assert.Equal([new ComplexityChange("`add_mark`", 1, 2)], impact.ComplexityChanged);

        var action = Assert.Single(RecommendedActions.Of(report.Findings), action => action.Key == "logic-python-mutable-default");
        Assert.Equal([new ComplexityChangedBy(shared.Fix!.StartLine, new ComplexityChange("`add_mark`", 1, 2))], action.ComplexityChanged);

        var reportPage = new ReportPage
        {
            Program = "marks.py", Language = "Python", CheckedAt = DateTimeOffset.Now, SyntaxSummary = report.SyntaxSummary, LogicSummary = report.LogicSummary,
            Findings = [shared],
        };
        Assert.Contains("<h4>What the fix brings</h4>\n<ul>\n<li>No new problem was found with the fix made, in a copy, and the file read again by the same checks.</li>\n" +
                        "<li>The complexity of <code>add_mark</code> goes from 1 to 2, by McCabe&#39;s count.</li>\n</ul>\n", reportPage.ToHtml(), StringComparison.Ordinal);

        using var json = System.Text.Json.JsonDocument.Parse(reportPage.ToJson());
        var fixBrings = json.RootElement.GetProperty("findings")[0].GetProperty("fixBrings");
        Assert.Equal(0, fixBrings.GetProperty("problems").GetArrayLength());
        var changed = Assert.Single(fixBrings.GetProperty("complexityChanged").EnumerateArray());
        Assert.Equal(("add_mark", 1, 2), (changed.GetProperty("function").GetString(), changed.GetProperty("asItIs").GetInt32(), changed.GetProperty("withTheFix").GetInt32()));
    }

    /// <summary>
    /// A binary search whose `low = middle` can leave it where it was: its fix, middle + 1, changes no decision, so no
    /// function's complexity changes, and no new problem is found with it made.
    /// </summary>
    [Fact]
    public async Task ABinarySearchsFixChangesNoDecisionSoNoComplexityChanges()
    {
        if (await CheckedAsync("find.py",
                "def find(values, target):\n    low, high = 0, len(values)\n    while low < high:\n        middle = (low + high) // 2\n" +
                "        if values[middle] == target:\n            return middle\n        elif values[middle] < target:\n            low = middle\n" +
                "        else:\n            high = middle\n    return -1\n\n\nprint(find([1, 3, 5, 7, 9], 7))\n") is not { } report) return;

        var stuck = Assert.Single(report.Findings, finding => finding.Line == 8 && finding.FixImpact is not null);
        Assert.Equal(["No new problem was found with the fix made, in a copy, and the file read again by the same checks.",
                      "No function's complexity changes, by McCabe's count."],
                     FindingText.WhatTheFixBrings(stuck));
    }
}
