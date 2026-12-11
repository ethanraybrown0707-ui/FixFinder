using FixFinder.Core;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// The counterexample library: a call a check ran and saw fail as worked out is kept, and run again by later checks of
/// the same program, each run's outcome said beside what it stopped with when it was kept.
/// </summary>
public class FailureLibraryTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>average divides by a count that is 0 for an empty list: average(values=[]) stops on line 8.</summary>
    private const string Average = """
        def average(values):
            total = 0
            count = 0
            print('adding up')
            for v in values:
                total += v
                count += 1
            return total / count


        print(average([2, 4, 6]))
        """;

    private static readonly DateTimeOffset FirstDecember = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private string Saved(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.py");
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        return path;
    }

    private static KeptFailure AverageOfNothing(string path) =>
        new(path, path, "average", [new KeptArgument("values", "[]")], "", "ZeroDivisionError", 8, FirstDecember);

    private static async Task<RanAgain> RunAgainAsync(KeptFailure kept, string path, string python) =>
        await Confirmation.RunAgainAsync(kept, await PythonFrontend.ReadAsync([path], python), python, CancellationToken.None);

    [Fact]
    public async Task ACallThatFailsAsWorkedOutIsKept()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Saved(Average);
        var kept = new List<KeptFailure>();
        var findings = AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText());
        await Confirmation.ConfirmAsync(findings, python, CancellationToken.None, keep: kept.Add);

        var failure = Assert.Single(kept);
        Assert.Equal(("average", "ZeroDivisionError", 8, ""), (failure.Function, failure.Error, failure.Line, failure.Typed));
        Assert.Equal(new[] { new KeptArgument("values", "[]") }, failure.Arguments);
    }

    [Fact]
    public async Task AKeptFailureThatStillFailsIsSaidToStillFail()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Saved(Average);
        var again = await RunAgainAsync(AverageOfNothing(path), path, python);

        Assert.Equal(RunAgainOutcome.StillFails, again.Outcome);
        Assert.Equal("`average(values=[])`, kept since the check of 1 December 2026, still stops with ZeroDivisionError: division by zero on line 8",
            again.Said);
    }

    [Fact]
    public async Task AKeptFailureThatNowRunsToItsEndIsSaidToAndIsNoLongerKept()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Saved(Average.Replace("    return total / count", "    return total / count if count else 0"));
        var again = await RunAgainAsync(AverageOfNothing(path), path, python);

        Assert.Equal(RunAgainOutcome.RunsToItsEnd, again.Outcome);
        Assert.Equal("`average(values=[])`, kept since the check of 1 December 2026, now runs to its end without an error, where it stopped with " +
                     "ZeroDivisionError on line 8 - so it is no longer kept", again.Said);
    }

    [Fact]
    public async Task AKeptFailureThatNowFailsOtherwiseSaysBoth()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Saved(Average.Replace("    return total / count", "    return total / count if count else values[0]"));
        var again = await RunAgainAsync(AverageOfNothing(path), path, python);

        Assert.Equal(RunAgainOutcome.FailsOtherwise, again.Outcome);
        Assert.Equal("`average(values=[])`, kept since the check of 1 December 2026, now stops with IndexError: list index out of range on line 8, " +
                     "where it stopped with ZeroDivisionError on line 8", again.Said);
    }

    [Theory]
    [InlineData("def average(values):", "def mean(values):", "there is no function `average` in sample.py now")]
    [InlineData("def average(values):", "def average(marks):", "`average` no longer takes `values`")]
    public async Task AKeptFailureWhoseFunctionChangedIsNotRunAgain(string written, string changed, string why)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Saved(Average.Replace(written, changed));
        var again = await RunAgainAsync(AverageOfNothing(path), path, python);

        Assert.Equal(RunAgainOutcome.NotRun, again.Outcome);
        Assert.Equal($"`average(values=[])`, kept since the check of 1 December 2026, was not run again: {why}", again.Said);
    }

    [Fact]
    public void TheLibraryKeepsEachCallOnceForgetsThoseThatRanToTheirEndAndIsReadBack()
    {
        var file = Path.Combine(_temp.Path, "failing-inputs.json");
        var library = FailureLibrary.Load(file);
        var program = Path.Combine(_temp.Path, "sample.py");
        var averageOfNothing = AverageOfNothing(program);
        var halfOfNothing = averageOfNothing with { Function = "half", Found = FirstDecember.AddDays(1) };

        Assert.True(library.Update([averageOfNothing, halfOfNothing, averageOfNothing with { Found = FirstDecember.AddDays(2) }], []));
        Assert.Equal(2, library.Of(program).Count);
        Assert.Equal(FirstDecember, library.Of(program)[0].Found);

        library.Update([], [averageOfNothing]);
        var readBack = FailureLibrary.Load(file);

        var kept = Assert.Single(readBack.Of(program));
        Assert.True(kept.SameCallAs(halfOfNothing));
        Assert.Equal(file, readBack.KeptIn);
    }

    [Fact]
    public void AProgramKeepsItsNewestTwenty()
    {
        var library = FailureLibrary.Load(Path.Combine(_temp.Path, "failing-inputs.json"));
        var program = Path.Combine(_temp.Path, "sample.py");
        var found = Enumerable.Range(0, 25).Select(day => AverageOfNothing(program) with
        {
            Arguments = [new KeptArgument("values", $"[{day}]")],
            Found = FirstDecember.AddDays(day),
        }).ToList();

        library.Update(found, []);

        Assert.Equal(FailureLibrary.MostForAProgram, library.Of(program).Count);
        Assert.Equal(FirstDecember.AddDays(5), library.Of(program)[0].Found);
    }

    /// <summary>
    /// Three checks of the same program with the same library: the first keeps average(values=[]); the second, after the
    /// division is guarded, runs it again, says it now runs to its end and keeps it no longer; the third has none to run.
    /// </summary>
    [Fact]
    public async Task LaterChecksRunWhatEarlierChecksKept()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var path = Saved(Average);
        var library = FailureLibrary.Load(Path.Combine(_temp.Path, "failing-inputs.json"));
        using var http = new FixFinderHttpClient();
        async Task<CheckReport> CheckAsync() =>
            await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Python, Failures = library }.CheckAsync(TargetFactory.FromFile(path));

        var first = await CheckAsync();
        Assert.Empty(first.RanAgain);
        var kept = Assert.Single(library.Of(path));
        Assert.Equal(("average", "ZeroDivisionError", 8), (kept.Function, kept.Error, kept.Line));

        Saved(Average.Replace("    return total / count", "    return total / count if count else 0"));
        var second = await CheckAsync();
        var ranAgain = Assert.Single(second.RanAgain);
        Assert.StartsWith("`average(values=[])`, kept since the check of ", ranAgain);
        Assert.EndsWith(", now runs to its end without an error, where it stopped with ZeroDivisionError on line 8 - so it is no longer kept", ranAgain);
        Assert.Empty(library.Of(path));

        var third = await CheckAsync();
        Assert.Empty(third.RanAgain);
    }
}
