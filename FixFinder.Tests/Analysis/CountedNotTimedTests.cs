using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// Following a function's paths, and a whole program's, is bounded by the solver's work counted, not by time: the same
/// search stops at the same place on any computer, and only the long time guard - which says so when it stops one - is
/// left to how fast or busy the computer is.
/// </summary>
public class CountedNotTimedTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A function of four tests, sixteen ways through, and a division each one reaches.</summary>
    private const string Grades = "class App\n{\n    static int Grade(int a, int b, int c)\n    {\n        var score = 0;\n" +
                                  "        if (a > 10) score += 1;\n        if (b > 10) score += 2;\n        if (c > 10) score += 4;\n" +
                                  "        if (a + b > c) score += 8;\n        return 100 / (score - 15);\n    }\n}\n";

    /// <summary>Two functions, each with a division that one input makes fail: 4 for the first, 6 for the second.</summary>
    private const string TwoDivisions = "class App\n{\n    static int First(int n)\n    {\n        if (n > 3) return 10 / (n - 4);\n        return 0;\n    }\n\n" +
                                        "    static int Second(int m)\n    {\n        if (m > 5) return 10 / (m - 6);\n        return 0;\n    }\n}\n";

    private async Task<IrProgram> ReadAsync(string code)
    {
        var path = Path.Combine(_temp.Path, "App.cs");
        await File.WriteAllTextAsync(path, code);
        return await CSharpFrontend.ReadAsync([path]);
    }

    private static SymbolicReport Follow(IrFunction function, long mostWork = 50_000, TimeSpan? mostTime = null) =>
        new SymbolicExecutor(CfgBuilder.Build(function), SourceLanguage.CSharp, IrWalk.LocalNames(function, false), new HashSet<string>(),
            new Dictionary<string, IrType>())
        {
            MostWork = mostWork,
            MostTime = mostTime ?? TimeSpan.FromSeconds(10),
        }.Explore();

    [Fact]
    public async Task ASearchStopsAtTheWorkItMayDoAndSaysItIsIncomplete()
    {
        var grade = (await ReadAsync(Grades)).AllFunctions.Single();

        var whole = Follow(grade);
        var cut = Follow(grade, mostWork: whole.Work / 2);

        Assert.True(whole.Complete);
        Assert.True(whole.Work > 1);
        Assert.False(cut.Complete);
        Assert.True(cut.Paths < whole.Paths);
        Assert.False(cut.StoppedForTime);
    }

    [Fact]
    public async Task TheSameSearchDoesTheSameWorkAndStopsAtTheSamePlaceEveryTime()
    {
        var grade = (await ReadAsync(Grades)).AllFunctions.Single();
        var half = Follow(grade).Work / 2;

        var searches = Enumerable.Range(0, 3).Select(_ => Follow(grade, mostWork: half)).ToList();

        Assert.Single(searches.Select(search => (search.Work, search.Paths, search.Complete, search.Outcomes.Count)).Distinct());
    }

    [Fact]
    public async Task OnlyTheTimeGuardSaysASearchWasStoppedForTime()
    {
        var grade = (await ReadAsync(Grades)).AllFunctions.Single();

        var guarded = Follow(grade, mostTime: TimeSpan.Zero);

        Assert.True(guarded.StoppedForTime);
        Assert.False(guarded.Complete);
        Assert.False(Follow(grade).StoppedForTime);
    }

    [Fact]
    public async Task AProgramPastItsWorkLeavesTheFunctionsAfterItAtWhatTheValuesFound()
    {
        var program = await ReadAsync(TwoDivisions);

        var followed = new PathFollowing();
        var everyFunction = AbstractChecks.Run(program, new SourceText(), following: followed);
        var withLittleWork = new PathFollowing { MostWork = 1 };
        var firstOnly = AbstractChecks.Run(program, new SourceText(), following: withLittleWork);

        string? WitnessOn(IReadOnlyList<AnalysisFinding> findings, int line) =>
            Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero" && finding.Span.Line == line).Witness;

        Assert.NotNull(WitnessOn(everyFunction, 5));
        Assert.NotNull(WitnessOn(everyFunction, 11));
        Assert.False(followed.AnythingLeft);
        Assert.NotNull(WitnessOn(firstOnly, 5));
        Assert.Null(WitnessOn(firstOnly, 11));
        Assert.Equal((2, 1, 0, 0), (withLittleWork.Functions, withLittleWork.NotFollowedForWork, withLittleWork.NotFollowedForTime, withLittleWork.SearchesStoppedForTime));
    }

    [Fact]
    public async Task AProgramPastItsTimeGuardPutsWhatItDidNotFollowDownToTheTime()
    {
        var program = await ReadAsync(TwoDivisions);

        var outOfTime = new PathFollowing { MostTime = TimeSpan.Zero };
        AbstractChecks.Run(program, new SourceText(), following: outOfTime);

        Assert.Equal((0, 2), (outOfTime.NotFollowedForWork, outOfTime.NotFollowedForTime));
        Assert.Equal(0, outOfTime.Work);
    }

    [Fact]
    public void WhatALimitLeftOutIsSaidWithWhatCausedIt()
    {
        Assert.Equal("Following the code one path at a time: 506 of its 612 functions and blocks of top-level code were not followed, as the solver's work " +
                     "one check may do - 1,000,000 constraints handed to it - ran out before them. What was found in a function not followed has no inputs " +
                     "that make it fail, and a possible mistake no path reaches is not dropped.",
                     Coverage.PathsNotFollowedSaid(612, 506, 0, 0, 1_000_000));
        Assert.Equal("Following the code one path at a time: 1 function was followed only part of the way, stopped by the time one function's search " +
                     "may take rather than by its work - a faster or less busy computer would follow it further.",
                     Coverage.PathsNotFollowedSaid(12, 0, 0, 1, 1_000_000));
        Assert.Equal("Following the code one path at a time: 3 of its 40 functions and blocks of top-level code were not followed, as the solver's work " +
                     "one check may do - 1,000,000 constraints handed to it - ran out before them; 2 more were not followed, as the time the check may " +
                     "take ran out before them - a faster or less busy computer would follow them. What was found in a function not followed has no " +
                     "inputs that make it fail, and a possible mistake no path reaches is not dropped.",
                     Coverage.PathsNotFollowedSaid(40, 3, 2, 0, 1_000_000));
    }
}
