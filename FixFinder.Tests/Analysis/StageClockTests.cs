using System.Text.Json;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Profiling;

namespace FixFinder.Tests.Analysis;

/// <summary>
/// The clock a check's stages are timed by, and the reading of a tool's output one line at a time: what a profile says is
/// what was timed, a trace opens as JSON, and a line of any length is read whole.
/// </summary>
public class StageClockTests
{
    [Fact]
    public void EachStageIsTotalledOverEveryTimeItRanAndKeepsTheStageItRanIn()
    {
        var clock = StageClock.Start();
        for (var run = 0; run < 3; run++)
            using (clock.Time("Reading the code"))
                Thread.Sleep(15);
        using (clock.Time("Logic checks, parts", "Reading in parts")) Thread.Sleep(5);
        using (clock.Time("Reading in parts", "Reading the code")) Thread.Sleep(5);

        var profile = clock.Finish();

        Assert.Equal(["Reading the code", "Logic checks, parts", "Reading in parts"], profile.Stages.Select(stage => stage.Stage));
        var reading = profile.Stages[0];
        Assert.Equal(3, reading.Times);
        Assert.Null(reading.Within);
        Assert.True(reading.Summed >= TimeSpan.FromMilliseconds(45), $"three runs of 15 ms took {reading.Summed.TotalMilliseconds} ms in all");
        Assert.True(reading.Longest <= reading.Summed);
        Assert.Equal("Reading in parts", profile.Stages[1].Within);
        Assert.Equal(2, profile.DepthOf(profile.Stages[1]));
        Assert.Equal(1, profile.DepthOf(profile.Stages[2]));
        Assert.True(profile.Took >= reading.Summed);
    }

    [Fact]
    public void WhatAProfileSaysIndentsEachStageUnderTheOneItRanIn()
    {
        var clock = StageClock.Start();
        using (clock.Time("Reading in parts", "Reading the code")) { }
        using (clock.Time("Reading the code")) { }

        var said = clock.Finish().Said().ToList();

        Assert.Contains(said, line => line.StartsWith("  Reading the code: ", StringComparison.Ordinal));
        Assert.Contains(said, line => line.StartsWith("      Reading in parts: ", StringComparison.Ordinal));
        Assert.Contains(said, line => line.Contains("not counted", StringComparison.OrdinalIgnoreCase) && line.Contains("graphics card", StringComparison.Ordinal));
    }

    /// <summary>
    /// What the check waited on is each stage's time with no other stage beside it, leaving out the stages it runs inside:
    /// the logic checks ran wholly beside following values, so they were never waited on alone; following values went on
    /// alone for 80 ms after them, and reporting alone for 60 ms - "Reading in parts" and "Reading the code", which hold
    /// them, are not counted as beside them.
    /// </summary>
    [Fact]
    public void WhatTheCheckWaitedOnIsEachStagesTimeWithNoOtherBesideIt()
    {
        var clock = StageClock.Start();
        using (clock.Time("Reading the code"))
        {
            using (clock.Time("Reading in parts", "Reading the code"))
            {
                using var followingStarted = new ManualResetEventSlim();
                using var logicEnded = new ManualResetEventSlim();

                // A thread of its own, as one of the pool's may be a minute in coming while other tests have them all.
                var following = Task.Factory.StartNew(() =>
                {
                    using (clock.Time("Following values, parts", "Reading in parts"))
                    {
                        followingStarted.Set();
                        logicEnded.Wait();
                        Thread.Sleep(80);
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

                followingStarted.Wait();
                using (clock.Time("Logic checks, parts", "Reading in parts")) Thread.Sleep(40);
                logicEnded.Set();
                following.Wait();
            }

            using (clock.Time("Reporting findings, parts", "Reading in parts")) Thread.Sleep(60);
        }

        var profile = clock.Finish();
        var alone = profile.RanAlone.ToDictionary(stage => stage.Stage, stage => stage.Alone);

        Assert.DoesNotContain("Logic checks, parts", alone.Keys);
        Assert.True(alone["Following values, parts"] >= TimeSpan.FromMilliseconds(60), $"following values alone for {alone["Following values, parts"].TotalMilliseconds} ms");
        Assert.True(alone["Reporting findings, parts"] >= TimeSpan.FromMilliseconds(45), $"reporting alone for {alone["Reporting findings, parts"].TotalMilliseconds} ms");
        Assert.True(profile.RanAlone.Sum(stage => stage.Alone.Ticks) <= profile.Took.Ticks);
        Assert.Equal(profile.RanAlone.OrderByDescending(stage => stage.Alone).Select(stage => stage.Stage), profile.RanAlone.Select(stage => stage.Stage));
        Assert.Contains(profile.Said(), line => line.StartsWith("  What the check waited on", StringComparison.Ordinal) && line.Contains("Following values, parts", StringComparison.Ordinal));
    }

    /// <summary>A lock one thread holds while another asks for it is counted as a wait over the check.</summary>
    [Fact]
    public void ALockAnotherThreadHeldIsCountedAsAWait()
    {
        var clock = StageClock.Start();
        var shared = new object();
        using var holding = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            lock (shared)
            {
                holding.Set();
                Thread.Sleep(100);
            }
        });
        holder.Start();
        holding.Wait();
        lock (shared) { }
        holder.Join();

        var profile = clock.Finish();

        Assert.True(profile.LockWaits >= 1, $"{profile.LockWaits} waits counted");
        Assert.Contains(profile.Said(), line => line.StartsWith("Locks: one of Axiom's threads waited for a lock another held ", StringComparison.Ordinal));
    }

    [Fact]
    public void ATimingEndedAfterTheClockStoppedChangesNothing()
    {
        var clock = StageClock.Start();
        var late = clock.Time("Trying fixes");
        var profile = clock.Finish();
        late.Dispose();

        Assert.Empty(profile.Stages);
        Assert.Same(profile, clock.Finish());
    }

    [Fact]
    public void TheClockThatTimesNothingSaysNothingWasTimed()
    {
        using (StageClock.None.Time("Reading the code")) Thread.Sleep(1);

        var profile = StageClock.None.Finish();

        Assert.Empty(profile.Stages);
        Assert.Equal(TimeSpan.Zero, profile.Took);
    }

    [Fact]
    public void ATraceIsTraceEventJsonWithEveryRunAndEveryMoment()
    {
        var folder = Directory.CreateTempSubdirectory("axiom-trace-").FullName;
        try
        {
            var traceFile = Path.Combine(folder, "check.trace.json");
            var clock = StageClock.Start(traceFile);
            using (clock.Time("Java's parser", "Reading in parts", "1-4")) { }
            using (clock.Time("Java's parser", "Reading in parts", "5-8")) { }
            clock.Mark("Stop pressed");
            var profile = clock.Finish();

            Assert.Equal(traceFile, profile.TraceFile);
            using var trace = JsonDocument.Parse(File.ReadAllText(traceFile));
            var events = trace.RootElement.GetProperty("traceEvents").EnumerateArray().ToList();
            var runs = events.Where(written => written.GetProperty("ph").GetString() == "X").ToList();
            Assert.Equal(2, runs.Count);
            Assert.All(runs, run => Assert.Equal("Java's parser", run.GetProperty("name").GetString()));
            Assert.Equal(["1-4", "5-8"], runs.Select(run => run.GetProperty("args").GetProperty("part").GetString()));
            Assert.Contains(events, written => written.GetProperty("ph").GetString() == "i" && written.GetProperty("name").GetString() == "Stop pressed");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void WhatAxiomsOwnProcessUsedIsMeasuredOverTheCheck()
    {
        var clock = StageClock.Start();
        var held = new byte[8 * 1024 * 1024];
        Random.Shared.NextBytes(held);
        Thread.Sleep(600);
        var profile = clock.Finish();
        GC.KeepAlive(held);

        Assert.True(profile.AllocatedBytes >= held.Length, $"allocated {profile.AllocatedBytes} bytes");
        Assert.True(profile.MostMemoryBytes > 0);
        Assert.True(profile.MostHeapBytes > 0);
        Assert.Equal(Environment.ProcessorCount, profile.LogicalProcessors);
        Assert.InRange(profile.ProcessorShare, 0, 1.5);
        if (OperatingSystem.IsWindows()) Assert.NotNull(profile.BytesRead);
    }

    [Fact]
    public async Task EachLineIsReadAsAValueOfItsOwnHoweverLongAndHoweverItEnds()
    {
        var folder = Directory.CreateTempSubdirectory("axiom-lines-").FullName;
        try
        {
            // Longer than the 1 MB the reading starts with, so it has to grow to hold a line whole.
            var longName = new string('x', 3 * 1024 * 1024);
            var written = Path.Combine(folder, "trees.jsonl");
            await File.WriteAllTextAsync(written,
                "{\"path\":\"a.java\",\"n\":1}\n" +
                $"{{\"path\":\"b.java\",\"name\":\"{longName}\"}}\r\n" +
                "\n" +
                "{\"path\":\"c.java\",\"n\":3}");

            var read = new List<(string Path, int NameLength)>();
            await ReaderRuns.ReadEachLineAsync(written, line =>
                read.Add((line.GetProperty("path").GetString()!, line.TryGetProperty("name", out var name) ? name.GetString()!.Length : 0)), CancellationToken.None);

            Assert.Equal([("a.java", 0), ("b.java", longName.Length), ("c.java", 0)], read);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

}

/// <summary>
/// The threads Java's trees are read on. Run alone: a Java test running beside them would read on the first thread while
/// one of these expects it free.
/// </summary>
[Collection(Name)]
[CollectionDefinition(Name, DisableParallelization = true)]
public class TreeReadingThreadsTests
{
    public const string Name = "Tree reading threads, alone";

    [Fact]
    public async Task ReadsOneAtATimeAreAllReadOnTheFirstReadingThread()
    {
        var threadsUsed = new HashSet<string?>();
        for (var read = 0; read < 6; read++)
            await ReaderRuns.TreeReadingThreads.RunAsync(() => threadsUsed.Add(Thread.CurrentThread.Name));

        Assert.Equal(["Axiom tree reading 1"], threadsUsed);
    }

    [Fact]
    public async Task ReadsAtOnceUseNoMoreThreadsThanThereAreAndEachEnds()
    {
        var threadsUsed = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        var reading = Enumerable.Range(0, 12).Select(_ => ReaderRuns.TreeReadingThreads.RunAsync(() =>
        {
            threadsUsed[Thread.CurrentThread.Name ?? "?"] = true;
            Thread.Sleep(20);
        })).ToList();

        await Task.WhenAll(reading);

        Assert.InRange(threadsUsed.Count, 1, ReaderRuns.TreeReadingThreads.Count);
        Assert.All(threadsUsed.Keys, name => Assert.StartsWith("Axiom tree reading ", name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AReadThatFailsFailsItsOwnTaskAndTheThreadGoesOn()
    {
        var failing = ReaderRuns.TreeReadingThreads.RunAsync(() => throw new InvalidDataException("not JSON"));
        await Assert.ThrowsAsync<InvalidDataException>(() => failing);

        var ranAfter = false;
        await ReaderRuns.TreeReadingThreads.RunAsync(() => ranAfter = true);
        Assert.True(ranAfter);
    }
}
