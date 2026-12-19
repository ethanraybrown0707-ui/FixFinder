using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;

namespace FixFinder.Tests;

/// <summary>
/// A Python list sorted again on every pass of a loop that does not change it: reported where sorted() is given a list
/// the loop leaves alone, and not where the loop changes the list, walks over it as its own variable, runs a written
/// number of times, or the program has a sorted of its own.
/// </summary>
public class SortInALoopTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the check finds in one Python file, or nothing at all when Python is not installed.</summary>
    private async Task<IReadOnlyList<AnalysisFinding>?> PythonAsync(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "marks.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return [.. PerformanceChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText()).Where(finding => finding.CheckId == SortInALoop.Rule)];
    }

    [Fact]
    public async Task AListSortedAgainOnEveryPassOfALoopThatLeavesItAloneIsReported()
    {
        if (await PythonAsync("""
            def best_of_each(names, scores):
                for name in names:
                    ranked = sorted(scores, reverse=True)
                    print(name, ranked[0])
            """) is not { } findings) return;

        var found = Assert.Single(findings);
        Assert.Equal(3, found.Span.Line);
        Assert.Equal(FindingKind.Performance, found.Kind);
        Assert.Equal(Severity.Suggestion, found.Severity);
        Assert.Equal("`sorted(scores, reverse=True)` sorts `scores` again on every pass of the loop that begins on line 2, though nothing in the loop " +
                     "changes `scores` - the same sorted list, made again each time, so the work grows with the number of passes times sorting `scores`",
                     found.Message);
    }

    /// <summary>A list the loop adds to, gives a new value, changes an item of, or walks over is a different list each pass.</summary>
    [Theory]
    [InlineData("def f(names, scores):\n    for name in names:\n        scores.append(len(name))\n        print(sorted(scores))\n")]
    [InlineData("def f(names, scores):\n    for name in names:\n        scores = scores + [len(name)]\n        print(sorted(scores))\n")]
    [InlineData("def f(names, scores):\n    for name in names:\n        scores[0] = len(name)\n        print(sorted(scores))\n")]
    [InlineData("def f(groups):\n    for group in groups:\n        print(sorted(group))\n")]
    public async Task AListTheLoopChangesOrWalksIsLeftAlone(string code)
    {
        if (await PythonAsync(code) is not { } findings) return;

        Assert.Empty(findings);
    }

    [Fact]
    public async Task ALoopOfAWrittenNumberOfPassesOrASortedOfTheProgramsOwnIsLeftAlone()
    {
        if (await PythonAsync("def f(scores):\n    for turn in range(3):\n        print(sorted(scores))\n") is not { } fixedPasses) return;
        Assert.Empty(fixedPasses);

        var ownSorted = await PythonAsync("def sorted(items):\n    return items\n\n\ndef f(names, scores):\n    for name in names:\n        print(sorted(scores))\n");
        Assert.Empty(ownSorted!);
    }

    [Fact]
    public void TheGuideShowsTheListSortedOnceBeforeTheLoop()
    {
        var guide = Guidebook.For("marks.py", FindingKind.Performance, SortInALoop.Rule);

        Assert.Equal("Sorting the same list again on every pass of a loop", guide.Title);
        Assert.Contains("ranked = sorted(scores)", guide.Example, StringComparison.Ordinal);
    }
}
