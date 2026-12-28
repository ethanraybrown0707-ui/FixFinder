using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Analysis.ResourceBudgets;
using Xunit;

namespace FixFinder.Tests.Analysis;

/// <summary>
/// While a file is read in parts, fewer runs of parts are read at once when the memory free falls short of one more run, and
/// more again, one at a time, only once two more would fit - so the number does not go up and down with small changes.
/// </summary>
public sealed class RunsAtOnceGovernorTests : IDisposable
{
    private const long AllTheMemory = 10L * 1024 * 1024 * 1024;
    private const long OneRun = 1_000_000;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-governor-tests", Guid.NewGuid().ToString("N"));

    public RunsAtOnceGovernorTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    /// <summary>The memory with <paramref name="usable"/> bytes free past the room left for everything else.</summary>
    private static MemoryNow FreePast(long usable) => new(AllTheMemory, LargeFileBudget.HeadroomBytes(AllTheMemory) + usable);

    [Fact]
    public void WithMemoryToSpareThePlanIsKept()
    {
        var governor = new RunsAtOnceGovernor(3, OneRun, () => FreePast(10 * OneRun));

        Assert.Equal(3, governor.AllowedNow(busy: 2));
        Assert.Equal(3, governor.AllowedNow(busy: 3));
        Assert.Equal(0, governor.TimesLowered);
        Assert.Equal("", governor.Said());
    }

    [Fact]
    public void ShortOfMemoryNoMoreRunAtOnceThanAreGoingAndAlwaysOne()
    {
        var memory = FreePast(OneRun / 2);
        var governor = new RunsAtOnceGovernor(3, OneRun, () => memory);

        Assert.Equal(2, governor.AllowedNow(busy: 2));
        Assert.Equal(2, governor.AllowedNow(busy: 2));
        Assert.Equal(1, governor.AllowedNow(busy: 1));
        Assert.Equal(1, governor.AllowedNow(busy: 0));

        Assert.Equal(2, governor.TimesLowered);
        Assert.Equal(1, governor.Fewest);
        Assert.Equal(OneRun / 2, governor.LeastUsableSeen);
    }

    [Fact]
    public void MoreAgainOnlyOnceTwoMoreRunsWouldFitAndOneAtATime()
    {
        var memory = FreePast(0);
        var governor = new RunsAtOnceGovernor(3, OneRun, () => memory);
        Assert.Equal(1, governor.AllowedNow(busy: 1));

        // Room for one more run but not two: where it is, however many times it is asked.
        memory = FreePast(OneRun * 3 / 2);
        Assert.Equal(1, governor.AllowedNow(busy: 1));
        Assert.Equal(1, governor.AllowedNow(busy: 1));

        // Room for two more: one more each time it is asked, up to the plan and no further.
        memory = FreePast(2 * OneRun);
        Assert.Equal(2, governor.AllowedNow(busy: 1));
        Assert.Equal(3, governor.AllowedNow(busy: 2));
        Assert.Equal(3, governor.AllowedNow(busy: 3));
        Assert.Equal(1, governor.TimesLowered);
    }

    [Fact]
    public void WhatItDidIsSaidForTheReport()
    {
        var governor = new RunsAtOnceGovernor(3, OneRun, () => FreePast(0));
        governor.AllowedNow(busy: 2);
        governor.AllowedNow(busy: 1);

        Assert.StartsWith("fewer runs at once while memory was short - as few as 1 of 3, brought down 2 times, with as little as 0 MB free",
            governor.Said(), StringComparison.Ordinal);
    }

    /// <summary>The Custom pace is the user's own choice, and memory that could not be read is no reason to change the plan.</summary>
    [Fact]
    public void AChosenPaceOrUnreadableMemoryChangesNothing()
    {
        var chosen = new RunsAtOnceGovernor(3, OneRun, null);
        var unreadable = new RunsAtOnceGovernor(3, OneRun, () => new MemoryNow(0, 0));

        Assert.Equal(3, chosen.AllowedNow(busy: 3));
        Assert.Equal(3, unreadable.AllowedNow(busy: 3));
        Assert.Equal("", chosen.Said());
        Assert.Equal("", unreadable.Said());
    }

    [Fact]
    public void OneRunNeedsJavasReaderAndAxiomsShareOfEachOfItsParts() =>
        Assert.Equal((LargeFileBudget.MeasuredJavaRunMB + 4L * LargeFileBudget.MeasuredMemoryPerPartMB) * 1024 * 1024, PartsCost.OfJava.BytesOneRunNeeds(4));

    /// <summary>
    /// Memory that runs short after the plan is made leaves the reading slower, never shorter: every part is read and the same
    /// mistakes are found at the same lines as with memory to spare - and when the plan had more than one run at once, the
    /// report says how few there were.
    /// </summary>
    [Fact]
    public async Task MemoryShortPartWayStillReadsEveryPartAndFindsTheSame()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Orders.java");
        await File.WriteAllTextAsync(file, string.Join('\n', new[] { "public class Orders {" }
            .Concat(Enumerable.Range(1, 9_000).Select(method => $"    static int share{method}(int total) {{ int none = 0; return total / none; }}"))
            .Append("}")) + "\n");
        var plenty = new MemoryNow(32L * 1024 * 1024 * 1024, 30L * 1024 * 1024 * 1024);
        var shortOfMemory = new MemoryNow(plenty.TotalBytes, LargeFileBudget.HeadroomBytes(plenty.TotalBytes) + 100L * 1024 * 1024);

        var spare = await PartitionedAnalysis.ReadAsync(file, new LargeFileBudget { Profile = ResourceProfile.Performance, LinesPerPart = 1_000, ReadMemory = () => plenty },
            new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);
        var memoryReads = 0;
        var pressed = await PartitionedAnalysis.ReadAsync(file,
            new LargeFileBudget { Profile = ResourceProfile.Performance, LinesPerPart = 1_000, ReadMemory = () => Interlocked.Increment(ref memoryReads) == 1 ? plenty : shortOfMemory },
            new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.Equal(spare.Parts, pressed.Parts);
        Assert.Equal(spare.Lines, pressed.Lines);
        // Parts of about 1,000 lines, read four to a run: three runs or more, so the plan has more than one at once wherever it allows them.
        Assert.True(spare.Parts > 8, $"{spare.Parts} parts");
        Assert.Contains(spare.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(spare.Findings.Select(finding => $"{finding.RuleId} at {finding.Line}").Order(StringComparer.Ordinal),
            pressed.Findings.Select(finding => $"{finding.RuleId} at {finding.Line}").Order(StringComparer.Ordinal));
        Assert.Equal("", spare.GovernorSaid);
        if (pressed.RunsAtOnce > 1)
            Assert.StartsWith($"fewer runs at once while memory was short - as few as 1 of {pressed.RunsAtOnce}", pressed.GovernorSaid, StringComparison.Ordinal);
    }
}
