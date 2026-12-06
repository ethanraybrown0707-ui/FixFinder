using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>
/// A check's runs of the program's own code go at most so many at once - one for each processor - the rest waiting
/// their turn, and what each run gave comes back in the order the runs were asked for, whichever finished first.
/// </summary>
public class RunsAtOnceTests
{
    [Fact]
    public void AtMostOneRunGoesForEachProcessorThisComputerHas()
    {
        Assert.Equal(Math.Max(1, Environment.ProcessorCount), RunsAtOnce.Most);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task NoMoreRunsGoAtOnceThanAllowed(int mostAtOnce)
    {
        var goingNow = 0;
        var mostSeenGoing = 0;
        var items = Enumerable.Range(1, 12).ToList();
        // The first runs wait until as many as are allowed are going, so the most seen going does not depend on how
        // quickly the computer starts them.
        var allowedAreGoing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var results = await RunsAtOnce.EachAsync(items, async item =>
        {
            var going = Interlocked.Increment(ref goingNow);
            InterlockedMax(ref mostSeenGoing, going);
            if (going >= mostAtOnce) allowedAreGoing.TrySetResult();
            await allowedAreGoing.Task;
            await Task.Yield();
            Interlocked.Decrement(ref goingNow);
            return item * 10;
        }, CancellationToken.None, mostAtOnce);

        Assert.Equal(mostAtOnce, mostSeenGoing);
        Assert.Equal(items.Select(item => item * 10), results);
    }

    [Fact]
    public async Task WhatEachRunGaveComesBackInTheOrderAskedEvenWhenLaterRunsFinishFirst()
    {
        var items = new[] { 60, 10, 40, 0, 20 };

        var results = await RunsAtOnce.EachAsync(items, async milliseconds =>
        {
            await Task.Delay(milliseconds);
            return $"waited {milliseconds}";
        }, CancellationToken.None, mostAtOnce: 3);

        Assert.Equal(items.Select(milliseconds => $"waited {milliseconds}"), results);
    }

    [Fact]
    public async Task AStoppedCheckStopsTheRunsStillWaitingTheirTurn()
    {
        using var stopping = new CancellationTokenSource();
        var started = new List<int>();
        var firstRunGoing = new TaskCompletionSource();

        var running = RunsAtOnce.EachAsync(new[] { 1, 2, 3 }, async item =>
        {
            lock (started) started.Add(item);
            firstRunGoing.TrySetResult();
            await Task.Delay(Timeout.Infinite, stopping.Token);
            return item;
        }, stopping.Token, mostAtOnce: 1);

        await firstRunGoing.Task;
        stopping.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(new[] { 1 }, started);
    }

    /// <summary>
    /// When a check is stopped, the run holding the only turn ends and gives it up, and a run still waiting can be given it
    /// before its own wait sees the stop. The run given it is not started: stopped a thousand times, no run that was
    /// waiting starts. Taking the turn without looking again, a console program here started one after the stop in 4,949
    /// of 20,000 such stops.
    /// </summary>
    [Fact]
    public async Task NoRunStillWaitingStartsOnceTheCheckIsStopped()
    {
        for (var stop = 1; stop <= 1000; stop++)
        {
            using var stopping = new CancellationTokenSource();
            var started = new List<int>();
            var firstRunGoing = new TaskCompletionSource();

            var running = RunsAtOnce.EachAsync(new[] { 1, 2, 3 }, async item =>
            {
                lock (started) started.Add(item);
                firstRunGoing.TrySetResult();
                await Task.Delay(Timeout.Infinite, stopping.Token);
                return item;
            }, stopping.Token, mostAtOnce: 1);

            await firstRunGoing.Task;
            stopping.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
            Assert.True(started is [1], $"stop {stop} started {string.Join(", ", started)}");
        }
    }

    [Fact]
    public async Task NoRunsAskedForGivesNothingBack()
    {
        var results = await RunsAtOnce.EachAsync(Array.Empty<int>(), item => Task.FromResult(item), CancellationToken.None);

        Assert.Empty(results);
    }

    private static void InterlockedMax(ref int most, int seen)
    {
        var known = Volatile.Read(ref most);
        while (seen > known)
        {
            var before = Interlocked.CompareExchange(ref most, seen, known);
            if (before == known) return;
            known = before;
        }
    }
}
