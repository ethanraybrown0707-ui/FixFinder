using System.Text;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>What Axiom keeps to save doing it again is cleared once it has not been used for weeks, or once there is too much of it - and nothing else is.</summary>
public sealed class KeptOnDiskTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan NoHurry = TimeSpan.FromMinutes(1);
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private string Build(string name, int daysAgo, int bytes = 100)
    {
        var folder = Path.Combine(_temp.Path, "build", name);
        Directory.CreateDirectory(Path.Combine(folder, "asan"));
        File.WriteAllBytes(Path.Combine(folder, "asan", "app.exe"), new byte[bytes]);
        Directory.SetLastWriteTimeUtc(folder, Now.AddDays(-daysAgo));
        return folder;
    }

    private KeptKind Builds(long mostBytes = long.MaxValue) => KeptOnDisk.KindsIn(_temp.Path)[0] with { MostBytes = mostBytes };

    [Fact]
    public void WhatWasNotUsedForWeeksIsClearedAndTheRestStays()
    {
        var (old, recent) = (Build("old-00000001", daysAgo: 15), Build("recent-00000002", daysAgo: 13));

        Assert.Equal(1, KeptOnDisk.ClearOutOfDate([Builds()], Now, NoHurry));

        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(recent));
    }

    [Fact]
    public void PastItsMostWhatWasUsedLongestAgoGoesFirst()
    {
        var (first, second, third) = (Build("a-00000001", daysAgo: 9), Build("b-00000002", daysAgo: 6), Build("c-00000003", daysAgo: 3));

        Assert.Equal(1, KeptOnDisk.ClearOutOfDate([Builds(mostBytes: 200)], Now, NoHurry));

        Assert.Equal([false, true, true], new[] { first, second, third }.Select(Directory.Exists));
    }

    [Fact]
    public void WhatMayBeInUseStaysHoweverMuchThereIs()
    {
        var usedToday = Build("today-00000001", daysAgo: 0, bytes: 5_000);

        Assert.Equal(0, KeptOnDisk.ClearOutOfDate([Builds(mostBytes: 10)], Now, NoHurry));

        Assert.True(Directory.Exists(usedToday));
    }

    [Fact]
    public void APersonsOwnIsNeverAmongWhatIsCleared()
    {
        string[] own = [.. DataFolder.PersonsOwn, "snapshots", "ignored.json", "benchmarks", "fix-rules.json", "failing-inputs.json"];
        foreach (var name in own)
        {
            var path = Path.Combine(_temp.Path, name);
            if (name.Contains('.')) File.WriteAllText(path, "{}");
            else File.WriteAllText(Path.Combine(Directory.CreateDirectory(path).FullName, "kept.txt"), "kept");
        }

        Build("old-00000001", daysAgo: 400);
        KeptOnDisk.ClearOutOfDate(KeptOnDisk.KindsIn(_temp.Path), Now.AddYears(5), NoHurry);
        Assert.Equal(0, KeptOnDisk.ClearAll(KeptOnDisk.KindsIn(_temp.Path)));

        Assert.All(own, name => Assert.True(File.Exists(Path.Combine(_temp.Path, name)) || File.Exists(Path.Combine(_temp.Path, name, "kept.txt")), name));
        Assert.Empty(KeptOnDisk.Measure(KeptOnDisk.KindsIn(_temp.Path)));
    }

    [Fact]
    public void WhatIsKeptIsCountedAndAddedUp()
    {
        Build("a-00000001", daysAgo: 1, bytes: 300);
        Build("b-00000002", daysAgo: 1, bytes: 700);
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(_temp.Path, "cache")).FullName, "answer.json"), "{}");

        Assert.Equal([("programs built", 2, 1000L), ("search answers", 1, 2L)],
            KeptOnDisk.Measure(KeptOnDisk.KindsIn(_temp.Path)).Select(kept => (kept.Kind.Many, kept.Count, kept.Bytes)));
    }

    /// <summary>Building a program again says its folder is used now.</summary>
    [Fact]
    public void AProgramBuiltAgainIsNotClearedAsOldOne()
    {
        var source = Path.Combine(_temp.Path, "app.c");
        var folder = CompiledLanguages.OutputDirectory(source);
        Directory.SetLastWriteTimeUtc(folder, DateTime.UtcNow.AddDays(-20));

        Assert.Equal(folder, CompiledLanguages.OutputDirectory(source));

        Assert.True(DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) < TimeSpan.FromMinutes(5));
    }

    /// <summary>The words Windows, Linux and macOS, and Microsoft's linker have for it, where a build that failed ends with them.</summary>
    [Theory]
    [InlineData("error: error while writing Main: C:\\build\\Main.class (There is not enough space on the disk)", true)]
    [InlineData("fatal error: error writing to /tmp/ccA1b2.s: No space left on device", true)]
    [InlineData("LINK : fatal error LNK1180: insufficient disk space to link", true)]
    [InlineData("app.cpp:4:5: error: 'No space left on device' was not declared in this scope", false)]
    public void ACompilerStoppedByTheDiskIsNotStoppedByTheCode(string line, bool byTheDisk)
    {
        var lines = Fixtures.FromText(line);

        Assert.Equal(byTheDisk, DiskFull.Stopped(1, lines));
        Assert.False(DiskFull.Stopped(0, lines));
    }
}
