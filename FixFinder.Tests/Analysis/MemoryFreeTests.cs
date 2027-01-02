using FixFinder.Core.Analysis.ResourceBudgets;

namespace FixFinder.Tests.Analysis;

public class MemoryFreeTests
{
    [Fact]
    public void SomeOfTheMemoryIsFreeAndNeverAllOfIt()
    {
        var now = MemoryNow.Read();
        Assert.NotNull(MemoryFree.Now());
        Assert.InRange(now.FreeBytes, 1, now.TotalBytes - 1);
    }

    [Theory]
    [InlineData("MemTotal:       16384000 kB|MemFree:          900000 kB|MemAvailable:   12288000 kB", 12_582_912_000L)]
    [InlineData("MemTotal:       16384000 kB|MemFree:          900000 kB", null)]
    [InlineData("MemAvailable:   many", null)]
    [InlineData("", null)]
    public void LinuxSaysWhatIsAvailable(string lines, long? expected) => Assert.Equal(expected, MemoryFree.InMemInfo(lines.Split('|')));
}
