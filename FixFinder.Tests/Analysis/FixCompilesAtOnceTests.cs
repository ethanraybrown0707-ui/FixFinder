using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Checking;
using Xunit;

namespace FixFinder.Tests.Analysis;

/// <summary>
/// A file read in parts has each finding's fix compiled in a copy of the whole file: as many at once as the memory free and
/// Java's compile server allow, shared by every part of the reading, and the findings kept in the order they were found.
/// </summary>
public sealed class FixCompilesAtOnceTests : IDisposable
{
    private const long AllTheMemory = 32L * 1024 * 1024 * 1024;
    private const long FileBytes = 31_775_370;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-fix-compiles-tests", Guid.NewGuid().ToString("N"));

    public FixCompilesAtOnceTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    private static LargeFileBudget WithFree(long usable) =>
        new() { ReadMemory = () => new MemoryNow(AllTheMemory, LargeFileBudget.HeadroomBytes(AllTheMemory) + usable) };

    /// <summary>The memory one fix's compiles were measured to hold: two of javac's, and the file's bytes and the copy's.</summary>
    private static long OneFixNeeds => FileBytes * (2L * LargeFileBudget.MeasuredJavacMemoryPerSourceByte + 2);

    [Fact]
    public void WithMemoryToSpareAsManyAsTheServerCompilesAtOnce() =>
        Assert.Equal(4, WithFree(100 * OneFixNeeds).FixCompilesAtOnce(FileBytes, compilesAtOnceByTheServer: 4));

    [Fact]
    public void NoMoreThanTheMemoryFreeHolds()
    {
        Assert.Equal(2, WithFree(2 * OneFixNeeds + OneFixNeeds / 2).FixCompilesAtOnce(FileBytes, compilesAtOnceByTheServer: 4));
        Assert.Equal(1, WithFree(0).FixCompilesAtOnce(FileBytes, compilesAtOnceByTheServer: 4));
    }

    /// <summary>
    /// The server's JVM takes a quarter of the memory as its heap: on a computer of 4 GB with all of it free, 1 GB, which holds
    /// one compile of a 22 MB file and not two - though the memory free past the room for everything else holds two.
    /// </summary>
    [Fact]
    public void NoMoreThanTheServersHeapHolds()
    {
        const long FourGigabytes = 4L * 1024 * 1024 * 1024;
        const long TwentyTwoMegabytes = 22L * 1024 * 1024;
        var budget = new LargeFileBudget { ReadMemory = () => new MemoryNow(FourGigabytes, FourGigabytes) };
        var usable = FourGigabytes - LargeFileBudget.HeadroomBytes(FourGigabytes);
        Assert.Equal(2, usable / (TwentyTwoMegabytes * (2L * LargeFileBudget.MeasuredJavacMemoryPerSourceByte + 2)));

        Assert.Equal(1, budget.FixCompilesAtOnce(TwentyTwoMegabytes, compilesAtOnceByTheServer: 4));
        Assert.Equal(4, budget.FixCompilesAtOnce(TwentyTwoMegabytes / 100, compilesAtOnceByTheServer: 4));
    }

    [Fact]
    public void MemoryThatCannotBeReadMeansOneAtATime() =>
        Assert.Equal(1, new LargeFileBudget { ReadMemory = () => new MemoryNow(0, 0) }.FixCompilesAtOnce(FileBytes, compilesAtOnceByTheServer: 4));

    /// <summary>
    /// The reports of findings with a change, compiled in a copy of the whole file, share the reading's turns - never more at
    /// once than it allows - and every finding comes out in the order it was found, the same as when reported one at a time.
    /// </summary>
    [Fact]
    public async Task FindingsAreReportedInTurnsAndKeptInTheOrderFound()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Orders.java");
        await File.WriteAllTextAsync(file, string.Join('\n', new[] { "public class Orders {" }
            .Concat(Enumerable.Range(1, 3_000).Select(method => method % 10 == 0
                ? $"    static boolean same{method}(String typed) {{ return typed == \"yes\"; }}"
                : method % 10 == 5
                    ? $"    static int share{method}(int total) {{ int none = 0; return total / none; }}"
                    : $"    static int share{method}(int total) {{ return total / {method}; }}"))
            .Append("}")) + "\n");

        var reportsGoing = 0;
        var mostGoing = 0;
        async Task<Finding> SlowReport(PartFinding found, CancellationToken stop)
        {
            if (!found.ComesWithAChange) return await PartitionedAnalysis.ReportedUncompiled(found, stop);
            var going = Interlocked.Increment(ref reportsGoing);
            lock (_folder) mostGoing = Math.Max(mostGoing, going);
            try
            {
                await Task.Delay(15, stop);
                return await PartitionedAnalysis.ReportedUncompiled(found, stop);
            }
            finally
            {
                Interlocked.Decrement(ref reportsGoing);
            }
        }

        var oneAtATime = await PartitionedAnalysis.ReadAsync(file, Paced(WithFree(0)), new JavaPartsReader(tools.Javac, tools.Java), null, SlowReport, null, null, CancellationToken.None);
        Assert.Equal(1, oneAtATime.FixCompilesAtOnce);
        Assert.Equal(1, mostGoing);

        mostGoing = 0;
        var sideBySide = await PartitionedAnalysis.ReadAsync(file, Paced(WithFree(100 * OneFixNeeds)), new JavaPartsReader(tools.Javac, tools.Java), null, SlowReport, null, null, CancellationToken.None);
        Assert.True(mostGoing <= sideBySide.FixCompilesAtOnce, $"{mostGoing} at once, {sideBySide.FixCompilesAtOnce} allowed");
        if (sideBySide.FixCompilesAtOnce > 1) Assert.True(mostGoing > 1, $"{mostGoing} at once, {sideBySide.FixCompilesAtOnce} allowed");

        Assert.Equal(300, oneAtATime.Findings.Count(finding => finding.RuleId == "logic-java-string-equals" && finding.Fix is not null));
        Assert.Equal(300, oneAtATime.Findings.Count(finding => finding.RuleId == "analysis-division-by-zero"));
        Assert.Equal(oneAtATime.Findings.Select(finding => $"{finding.RuleId} at {finding.Line}"), sideBySide.Findings.Select(finding => $"{finding.RuleId} at {finding.Line}"));
    }

    /// <summary>The budget read one part at a time, in parts of 1,000 lines, so the parts' reports are the only thing side by side.</summary>
    private static LargeFileBudget Paced(LargeFileBudget budget)
    {
        budget.Profile = ResourceProfile.Custom;
        budget.PartsAtOnce = 1;
        budget.LinesPerPart = 1_000;
        return budget;
    }
}
