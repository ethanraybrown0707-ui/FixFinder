using FixFinder.Core.Progress;
using Xunit;

namespace FixFinder.Tests.Progress;

/// <summary>The one state every page takes the analysis from: reset by each analysis, and closed to those that are over.</summary>
public class AnalysisActivityTests
{
    private readonly ClockByHand _clock = new();
    private readonly AnalysisActivity _activity;

    public AnalysisActivityTests() => _activity = new AnalysisActivity(_clock);

    private static CountedWork Functions(long done, long total = 100) => new("Following every way", "function", "functions", done, total);

    private void CountFor(int analysis, int seconds)
    {
        for (var done = 0; done <= seconds; done++)
        {
            _activity.Count(analysis, Functions(done));
            _clock.Pass(1);
        }
    }

    [Fact]
    public void NothingIsSaidBeforeAnAnalysis() => Assert.Equal(ActivityNow.Nothing, _activity.Now);

    [Fact]
    public void ANewAnalysisKeepsNothingOfTheOneBefore()
    {
        var first = _activity.Begin(@"C:\a.py", "a.py", "Reading the code…");
        _activity.Found(first, 12);
        CountFor(first, 10);
        Assert.Equal(PaceState.Measured, _activity.Now.Pace.State);
        _activity.End(first, ActivityState.Finished, "Finished.");

        _activity.Begin(@"C:\b.py", "b.py", "Compiling…");
        var now = _activity.Now;
        Assert.Equal((2, ActivityState.Running, @"C:\b.py", "b.py", "Compiling…"), (now.Number, now.State, now.File, now.Name, now.Stage));
        Assert.Equal((TimeSpan.Zero, 0, null, PaceNow.NotCounted), (now.Took, now.Found, now.Work, now.Pace));

        _activity.Count(2, Functions(0));
        Assert.Equal(PaceState.Calculating, _activity.Now.Pace.State);
    }

    [Fact]
    public void WhatAnAnalysisThatIsOverSaysIsLeftOut()
    {
        var first = _activity.Begin("a.py", "a.py", "Reading");
        _activity.Begin("b.py", "b.py", "Reading b");
        _activity.Say(first, "Late");
        _activity.Found(first, 40);
        _activity.Count(first, Functions(5));
        _activity.End(first, ActivityState.Failed, "Late");

        var now = _activity.Now;
        Assert.Equal(("b.py", ActivityState.Running, "Reading b", 0, null), (now.Name, now.State, now.Stage, now.Found, now.Work));
    }

    [Theory]
    [InlineData(ActivityState.Finished)]
    [InlineData(ActivityState.Stopped)]
    [InlineData(ActivityState.Failed)]
    public void AnAnalysisThatEndedHasNoSpeedAndItsTimeStandsStill(ActivityState ended)
    {
        var analysis = _activity.Begin("a.py", "a.py", "Reading");
        CountFor(analysis, 9);
        _activity.End(analysis, ended, "Said");
        _clock.Pass(500);
        _activity.Count(analysis, Functions(50));

        var now = _activity.Now;
        Assert.Equal((ended, "Said", TimeSpan.FromSeconds(10), null, PaceNow.NotCounted), (now.State, now.Stage, now.Took, now.Work, now.Pace));
    }

    [Fact]
    public void AStepThatIsDoneGivesWayToWhatIsSaidNext()
    {
        var analysis = _activity.Begin("a.py", "a.py", "Reading");
        _activity.Count(analysis, Functions(3));
        _activity.Say(analysis, "Running it");
        Assert.Equal("Following every way", _activity.Now.Stage);

        _activity.Count(analysis, Functions(100));
        Assert.Equal(("Running it", null, PaceState.NotCounted), (_activity.Now.Stage, _activity.Now.Work, _activity.Now.Pace.State));
    }

    [Fact]
    public void AStepAnErrorEndedIsNotShownAsGoingOn()
    {
        var analysis = _activity.Begin("a.py", "a.py", "Reading");
        _activity.Count(analysis, Functions(3) with { EndedEarly = true });
        Assert.Null(_activity.Now.Work);
    }

    [Fact]
    public void EachStepHasASpeedOfItsOwn()
    {
        var analysis = _activity.Begin("a.py", "a.py", "Reading");
        CountFor(analysis, 20);
        _activity.Count(analysis, Functions(100));
        _activity.Count(analysis, new CountedWork("Compiling changes", "change", "changes", 0, 50));
        Assert.Equal(("Compiling changes", PaceState.Calculating), (_activity.Now.Work!.Step, _activity.Now.Pace.State));
    }

    [Fact]
    public async Task ManyThreadsReportWhileAPageReads()
    {
        var activity = new AnalysisActivity();
        var analysis = activity.Begin("a.py", "a.py", "Reading");
        var reporting = Enumerable.Range(0, 8).Select(thread => Task.Run(() =>
        {
            for (var done = 0; done <= 20_000; done++)
            {
                activity.Count(analysis, new CountedWork($"Step {thread}", "line", "lines", done, 20_000));
                activity.Found(analysis, done);
            }
        })).ToArray();
        while (!Task.WhenAll(reporting).IsCompleted)
        {
            var now = activity.Now;
            Assert.InRange(now.Work?.Done ?? 0, 0, 19_999);
            Assert.Equal("a.py", now.Name);
        }

        await Task.WhenAll(reporting);
        Assert.Null(activity.Now.Work);
        Assert.Equal(20_000, activity.Now.Found);
    }
}
