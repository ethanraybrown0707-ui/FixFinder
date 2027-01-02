using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Analysis.ResourceBudgets;

namespace FixFinder.Tests;

/// <summary>A large file's reading slows down as the disk fills, waits when there is no room at all, goes on by itself - and finds the same.</summary>
public sealed class DiskRoomGovernorTests : IDisposable
{
    private const long Megabyte = 1024 * 1024, Disk = 100 * 1024 * Megabyte;
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(50_000, int.MaxValue)]
    [InlineData(1_124, int.MaxValue)]
    [InlineData(1_123, 1)]
    [InlineData(100, 1)]
    [InlineData(99, 0)]
    public void RunsAtOnceFollowTheRoomLeft(long freeMegabytes, int allowed) =>
        Assert.Equal(allowed, new DiskRoomGovernor(() => new DiskNow(Disk, freeMegabytes * Megabyte)).AllowedNow(100 * Megabyte));

    [Fact]
    public void ADiskThatCannotBeReadHoldsNothingUp()
    {
        var governor = new DiskRoomGovernor(() => new DiskNow(0, 0));

        Assert.Equal(int.MaxValue, governor.AllowedNow(100 * Megabyte));
        Assert.Equal("", governor.Said());
    }

    [Fact]
    public async Task ItWaitsSaysSoOnceAndGoesOnWhenThereIsRoom()
    {
        var free = 10 * Megabyte;
        var governor = new DiskRoomGovernor(() => new DiskNow(Disk, free));
        var said = new List<string>();
        var looks = 0;

        await governor.WaitForRoomAsync(100 * Megabyte, said.Add, CancellationToken.None, (_, _) =>
        {
            if (++looks == 3) free = 40_000 * Megabyte;
            return Task.CompletedTask;
        });

        Assert.Equal(3, looks);
        Assert.StartsWith("Paused: 10 MB is free on the disk Axiom works on, and the next parts need 100 MB.", Assert.Single(said), StringComparison.Ordinal);
        Assert.Equal("the disk was nearly full, with as little as 10 MB free, so parts were read one run at a time, and the analysis waited for room once", governor.Said());
    }

    [Fact]
    public async Task StoppingEndsTheWait()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DiskRoomGovernor(() => new DiskNow(Disk, 0)).WaitForRoomAsync(Megabyte, null, stop.Token));
    }

    [Fact]
    public async Task ADiskThatFillsPartWayChangesNothingThatIsFound()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_temp.Path, "Orders.java");
        await File.WriteAllTextAsync(file, string.Join('\n', new[] { "public class Orders {" }
            .Concat(Enumerable.Range(1, 9_000).Select(method => $"    static int share{method}(int total) {{ int none = 0; return total / none; }}"))
            .Append("}")) + "\n");

        Task<PartsRead> ReadAsync(Func<DiskNow> disk) => PartitionedAnalysis.ReadAsync(file,
            new LargeFileBudget { Profile = ResourceProfile.Performance, LinesPerPart = 1_000, ReadDisk = disk },
            new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        var spare = await ReadAsync(() => new DiskNow(Disk, Disk / 2));
        var looks = 0;
        var nearlyFull = await ReadAsync(() => new DiskNow(Disk, Interlocked.Increment(ref looks) == 2 ? 0 : 500 * Megabyte));

        Assert.Equal(spare.Lines, nearlyFull.Lines);
        Assert.Contains(spare.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(spare.Findings.Select(finding => $"{finding.RuleId} at {finding.Line}").Order(StringComparer.Ordinal),
            nearlyFull.Findings.Select(finding => $"{finding.RuleId} at {finding.Line}").Order(StringComparer.Ordinal));
        Assert.Equal("", spare.GovernorSaid);
        Assert.Contains("the disk was nearly full, with as little as 0 MB free, so parts were read one run at a time", nearlyFull.GovernorSaid, StringComparison.Ordinal);
    }
}
