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

    /// <summary>
    /// Two sorts whose paths branch past what one function's search may follow, then a search over a list of its own that
    /// reads past the end - which only following its paths shows, at line 26.
    /// </summary>
    private const string TwoSortsThenASearch = "class App\n{\n" +
        "    static void Bubble(int[] values)\n    {\n        for (var i = 0; i < values.Length; i++)\n" +
        "            for (var j = 0; j < values.Length - 1; j++)\n" +
        "                if (values[j] > values[j + 1]) { var held = values[j]; values[j] = values[j + 1]; values[j + 1] = held; }\n    }\n\n" +
        "    static int Spread(int[] values, int n)\n    {\n        var total = 0;\n        for (var i = 0; i < n; i++)\n" +
        "            for (var j = 0; j < n; j++)\n                if (values[i] > values[j]) total += 100 / (values[i] - values[j]);\n        return total;\n    }\n\n" +
        "    static int Find()\n    {\n        int[] marks = { 2, 9, 14, 20, 31, 47 };\n        int first = 0, last = marks.Length;\n" +
        "        while (first <= last)\n        {\n            int centre = (first + last) / 2;\n            if (marks[centre] == 50) return centre;\n" +
        "            if (marks[centre] < 50) first = centre + 1; else last = centre - 1;\n        }\n        return -1;\n    }\n}\n";

    /// <summary>
    /// A function of seven tests whose division fails only when every one passes, which needs more work than a third of
    /// what the three functions together need, then two that need little.
    /// </summary>
    private const string SevenTestsThenTwoReads = "class App\n{\n" +
        "    static int Steps(int a, int b, int c, int d, int e, int f, int g)\n    {\n        var score = 0;\n" +
        "        if (a > 1) score += 1;\n        if (b > 1) score += 2;\n        if (c > 1) score += 4;\n        if (d > 1) score += 8;\n" +
        "        if (e > 1) score += 16;\n        if (f > 1) score += 32;\n        if (g > 1) score += 64;\n" +
        "        return 1000 / (score - 127);\n    }\n\n" +
        "    static int Find()\n    {\n        int[] marks = { 2, 9, 14, 20, 31, 47 };\n        int first = 0, last = marks.Length;\n" +
        "        while (first <= last)\n        {\n            int centre = (first + last) / 2;\n            if (marks[centre] == 50) return centre;\n" +
        "            if (marks[centre] < 50) first = centre + 1; else last = centre - 1;\n        }\n        return -1;\n    }\n\n" +
        "    static int Last(int[] values) => values[values.Length - 1];\n}\n";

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
        var afterLittleWork = AbstractChecks.Run(program, new SourceText(), following: withLittleWork);

        string? WitnessOn(IReadOnlyList<AnalysisFinding> findings, int line) =>
            Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero" && finding.Span.Line == line).Witness;

        Assert.NotNull(WitnessOn(everyFunction, 5));
        Assert.NotNull(WitnessOn(everyFunction, 11));
        Assert.False(followed.AnythingLeft);
        // The first function's share of the one unit of work stops its search before it settles anything, and leaves none
        // for the second: both keep what the values found, the first followed part of the way and the second not at all.
        Assert.Null(WitnessOn(afterLittleWork, 5));
        Assert.Null(WitnessOn(afterLittleWork, 11));
        Assert.Equal((2, 1, 0, 0), (withLittleWork.Functions, withLittleWork.NotFollowedForWork, withLittleWork.NotFollowedForTime, withLittleWork.SearchesStoppedForTime));
        Assert.Equal((1, 0), (withLittleWork.StoppedAtShareForWork, withLittleWork.StoppedAtShareForTime));
    }

    [Fact]
    public async Task FunctionsWhosePathsBranchWithoutEndCannotTakeTheWorkOfTheFunctionsAfterThem()
    {
        var program = await ReadAsync(TwoSortsThenASearch);
        // Each sort alone would do all one function's search may: before the work was shared out, the two took the work
        // of two whole searches and the search after them was never followed.
        foreach (var sort in program.AllFunctions.Where(function => function.Name is "Bubble" or "Spread"))
            Assert.True(Follow(sort).Work >= SymbolicExecutor.MostWorkOfOneFunction, sort.Name);

        var following = new PathFollowing { MostWork = 2 * SymbolicExecutor.MostWorkOfOneFunction };
        var findings = AbstractChecks.Run(program, new SourceText(), following: following);

        var past = Assert.Single(findings, finding => finding.CheckId == "analysis-index-out-of-range");
        Assert.Equal((26, SymbolicChecks.FoundBy), (past.Span.Line, past.FoundBy));
        Assert.Equal((3, 0, 2, 0), (following.FollowedOfThoseThatCouldSettle, following.NotFollowedForWork, following.StoppedAtShareForWork,
            following.StoppedAtShareForTime));
        Assert.True(following.Work <= following.MostWork + 100, $"{following.Work:N0}");
    }

    [Fact]
    public async Task AFunctionItsShareStoppedIsFollowedAgainWithTheWorkTheOthersLeft()
    {
        var program = await ReadAsync(SevenTestsThenTwoReads);
        var everything = new PathFollowing();
        var inFull = AbstractChecks.Run(program, new SourceText(), following: everything);

        // Twice what the three need: the first function's share, a third, is less than it needs, and the two after it leave
        // the rest - more than it needs - for its second turn.
        var twiceTheNeed = new PathFollowing { MostWork = 2 * everything.Work };
        var shared = AbstractChecks.Run(program, new SourceText(), following: twiceTheNeed);

        static IEnumerable<string> Said(IEnumerable<AnalysisFinding> findings) =>
            findings.Select(finding => $"{finding.Span.Line} {finding.CheckId} {finding.FoundBy} {finding.Witness}").Order();

        Assert.Contains(inFull, finding => finding is { CheckId: "analysis-division-by-zero", Witness: not null } && finding.Span.Line == 13);
        Assert.Equal(Said(inFull), Said(shared));
        Assert.False(twiceTheNeed.AnythingLeft);
        Assert.True(twiceTheNeed.Work > everything.Work, $"{twiceTheNeed.Work:N0} against {everything.Work:N0}: no second turn");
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
        Assert.Equal("Following the code one path at a time: 3 functions were followed only part of the way, as their equal share of the solver's work " +
                     "one check may do - 1,000,000 constraints handed to it - ran out, and too little was left to follow them further. A function " +
                     "followed only part of the way keeps every possible mistake in it, as only following every path can show one never happens.",
                     Coverage.PathsNotFollowedSaid(152, 0, 0, 0, 1_000_000, stoppedAtShareForWork: 3));
        Assert.Equal("Following the code one path at a time: 2 of its 40 functions and blocks of top-level code were not followed, as the time the " +
                     "check may take ran out before them - a faster or less busy computer would follow them; 1 more was followed only part of the way, " +
                     "as its equal share of the work ran out and the time the check may take ran out before a second turn - a faster or less busy " +
                     "computer would follow it further. What was found in a function not followed has no inputs that make it fail, and a possible " +
                     "mistake no path reaches is not dropped. A function followed only part of the way keeps every possible mistake in it, as only " +
                     "following every path can show one never happens.",
                     Coverage.PathsNotFollowedSaid(40, 0, 2, 0, 1_000_000, stoppedAtShareForTime: 1));
    }
}
