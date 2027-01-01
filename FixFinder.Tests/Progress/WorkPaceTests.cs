using FixFinder.Core.Progress;
using Xunit;

namespace FixFinder.Tests.Progress;

/// <summary>The speed and time left of a step, held against work finished at times the test sets.</summary>
public class WorkPaceTests
{
    private readonly ClockByHand _clock = new();
    private readonly WorkPace _pace;

    public WorkPaceTests() => _pace = new WorkPace(_clock);

    /// <summary>Finishes <paramref name="pieces"/> pieces of one size, each taking the same time, reading the pace each second as the window does.</summary>
    private long Work(long done, int pieces, int size, double eachTakes, long total)
    {
        for (var piece = 0; piece < pieces; piece++)
        {
            for (var left = eachTakes; left > 0; left -= 1)
            {
                _clock.Pass(Math.Min(left, 1));
                if (left > 1) _pace.Measure();
            }

            _pace.Finished(done += size, total);
            _pace.Measure();
        }

        return done;
    }

    [Fact]
    public void NothingCountedHasNoSpeed() => Assert.Equal(PaceNow.NotCounted, _pace.Measure());

    [Fact]
    public void AStepJustBegunIsStillBeingWorkedOut()
    {
        _pace.Finished(0, 100);
        _clock.Pass(1);
        _pace.Finished(10, 100);

        var pace = _pace.Measure();
        Assert.Equal(PaceState.Calculating, pace.State);
        Assert.Null(pace.ASecond);
        Assert.Null(pace.Left);
    }

    [Fact]
    public void AHundredPiecesInAMomentAreNotYetASpeed()
    {
        _pace.Finished(0, 1000);
        Work(0, 100, 1, 0.01, 1000);
        Assert.Equal(PaceState.Calculating, _pace.Measure().State);
    }

    [Theory]
    [InlineData(1, 0.5, 2)]        // short pieces
    [InlineData(250, 1, 250)]      // lines, a part each second
    [InlineData(5000, 12, 416.67)] // large parts, each longer than a third of the time measured over
    [InlineData(5000, 60, 83.33)]  // a piece longer than all the time measured over
    public void WorkAtOneSpeedIsShownAtThatSpeed(int size, double eachTakes, double aSecond)
    {
        var total = size * 20L;
        _pace.Finished(0, total);
        var done = Work(0, 10, size, eachTakes, total);

        var pace = _pace.Measure();
        Assert.Equal(PaceState.Measured, pace.State);
        Assert.Equal(aSecond, pace.ASecond!.Value, aSecond * 0.01);
        Assert.Equal((total - done) / aSecond, pace.Left!.Value.TotalSeconds, (total - done) / aSecond * 0.01);
    }

    [Fact]
    public void AChangeOfSpeedIsFollowedAndNotJumpedTo()
    {
        _pace.Finished(0, 10_000);
        var done = Work(0, 60, 10, 1, 10_000);
        Assert.Equal(10, _pace.Measure().ASecond!.Value, 0.1);

        done = Work(done, 5, 2, 1, 10_000);
        var soon = _pace.Measure().ASecond!.Value;
        Assert.InRange(soon, 6, 9.9);

        Work(done, 60, 2, 1, 10_000);
        Assert.Equal(2, _pace.Measure().ASecond!.Value, 0.1);
    }

    [Fact]
    public void ChunksOfChangingSizesAreMeasuredByTheWorkInThem()
    {
        _pace.Finished(0, 100_000);
        long done = 0;
        foreach (var size in new[] { 100, 800, 400, 1600, 200, 800 }) done = Work(done, 1, size, size / 100.0, 100_000);

        var pace = _pace.Measure();
        Assert.Equal(100, pace.ASecond!.Value, 5.0);
        Assert.Equal((100_000 - done) / 100.0, pace.Left!.Value.TotalSeconds, 50.0);
    }

    [Fact]
    public void TheTimeLeftRunsDownBetweenPieces()
    {
        _pace.Finished(0, 100);
        Work(0, 5, 10, 10, 100);
        var before = _pace.Measure().Left!.Value;
        _clock.Pass(5);
        Assert.Equal(before.TotalSeconds - 5, _pace.Measure().Left!.Value.TotalSeconds, 0.1);
    }

    [Fact]
    public void AStallIsSaidRatherThanGivenATime()
    {
        _pace.Finished(0, 1000);
        var done = Work(0, 20, 10, 1, 1000);

        _clock.Pass(10);
        var slowed = _pace.Measure();
        Assert.Equal(PaceState.Measured, slowed.State);
        Assert.True(slowed.ASecond < 10);

        _clock.Pass(15);
        var stalled = _pace.Measure();
        Assert.Equal(PaceState.Stalled, stalled.State);
        Assert.Null(stalled.Left);
        Assert.Null(stalled.ASecond);
        Assert.Equal(25, stalled.SinceTheLast.TotalSeconds, 0.01);

        _pace.Finished(done + 10, 1000);
        Assert.Equal(PaceState.Measured, _pace.Measure().State);
    }

    [Fact]
    public void APieceAsLongAsTheOnesBeforeItIsNoStall()
    {
        _pace.Finished(0, 1000);
        Work(0, 5, 10, 60, 1000);
        _clock.Pass(59);
        Assert.Equal(PaceState.Measured, _pace.Measure().State);
    }

    [Theory]
    [InlineData(5, 100)]  // fewer done than before: begun again
    [InlineData(90, 300)] // another total: other work
    public void AnotherCountIsMeasuredAfresh(long done, long total)
    {
        _pace.Finished(0, 100);
        Work(0, 8, 10, 1, 100);
        Assert.Equal(PaceState.Measured, _pace.Measure().State);

        _pace.Finished(done, total);
        Assert.Equal(PaceState.Calculating, _pace.Measure().State);
    }

    [Fact]
    public void AMillionPiecesAreMeasuredAsExactlyAsAFew()
    {
        _pace.Finished(0, 1_000_000);
        for (var done = 1; done <= 500_000; done++)
        {
            _clock.Pass(0.0001);
            _pace.Finished(done, 1_000_000);
        }

        var pace = _pace.Measure();
        Assert.Equal(10_000, pace.ASecond!.Value, 100.0);
        Assert.Equal(50, pace.Left!.Value.TotalSeconds, 1.0);
    }
}
