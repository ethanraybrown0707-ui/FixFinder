using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Engine;
using Xunit;

namespace FixFinder.Tests.Analysis;

/// <summary>
/// How a file read in parts is paced on a computer: each pace's parts at once worked out from the memory free and the
/// processors, the lines in a part kept unless not even one part fits, and why said every time.
/// </summary>
public sealed class PartsPlanTests : IDisposable
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-parts-plan-tests", Guid.NewGuid().ToString("N"));

    public PartsPlanTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static LargeFileBudget Paced(ResourceProfile pace) => new() { Profile = pace, LinesPerPart = 20_000, PartsAtOnce = 3 };

    [Fact]
    public void TheCustomPaceReadsThePartsAndLinesChosenWhateverTheMemory()
    {
        var plan = Paced(ResourceProfile.Custom).PlanFor(new MemoryNow(4 * Gigabyte, 0), processors: 2);

        Assert.Equal(3, plan.PartsAtOnce);
        Assert.Equal(20_000, plan.LinesPerPart);
        Assert.Contains("as chosen in Settings", plan.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEcoPaceReadsOnePartAtATimeHoweverMuchIsFree()
    {
        var plan = Paced(ResourceProfile.Eco).PlanFor(new MemoryNow(128 * Gigabyte, 120 * Gigabyte), processors: 32);

        Assert.Equal(1, plan.PartsAtOnce);
        Assert.Equal(20_000, plan.LinesPerPart);
        Assert.StartsWith("1 part at once (Eco", plan.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void WithMemoryToSpareAutomaticReadsOneFewerPartThanThereAreProcessors()
    {
        var plan = Paced(ResourceProfile.Automatic).PlanFor(new MemoryNow(128 * Gigabyte, 120 * Gigabyte), processors: 16);

        Assert.Equal(15, plan.PartsAtOnce);
        Assert.Contains("16 logical processors", plan.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void WithLittleFreeAutomaticReadsAsManyPartsAsTheFreeMemoryHolds()
    {
        var memory = new MemoryNow(8 * Gigabyte, 3 * Gigabyte);
        var plan = Paced(ResourceProfile.Automatic).PlanFor(memory, processors: 64);

        // Half of what is free past the headroom: the first part, then one more for each further part's measured memory.
        var forParts = (memory.FreeBytes - LargeFileBudget.HeadroomBytes(memory.TotalBytes)) / 2;
        var expected = forParts < PartsCost.OfJava.FirstPartBytes ? 1 : (int)(1 + (forParts - PartsCost.OfJava.FirstPartBytes) / PartsCost.OfJava.BytesPerPart);
        Assert.Equal(expected, plan.PartsAtOnce);
        Assert.True(plan.PartsAtOnce < 63);
        Assert.Contains("of free memory holds", plan.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void BalancedReadsHalfThePartsAutomaticWouldWithMemoryToSpare()
    {
        var memory = new MemoryNow(128 * Gigabyte, 120 * Gigabyte);

        Assert.Equal(7, Paced(ResourceProfile.Balanced).PlanFor(memory, processors: 16).PartsAtOnce);
        Assert.Equal(15, Paced(ResourceProfile.Automatic).PlanFor(memory, processors: 16).PartsAtOnce);
    }

    [Fact]
    public void PerformanceReadsAtLeastAsManyPartsAsAutomaticInTheSameMemory()
    {
        foreach (var freeGigabytes in new[] { 2, 3, 4, 6, 10 })
        {
            var memory = new MemoryNow(16 * Gigabyte, freeGigabytes * Gigabyte);
            var automatic = Paced(ResourceProfile.Automatic).PlanFor(memory, processors: 64).PartsAtOnce;
            var performance = Paced(ResourceProfile.Performance).PlanFor(memory, processors: 64).PartsAtOnce;
            Assert.True(performance >= automatic, $"{freeGigabytes} GB free: Performance {performance}, Automatic {automatic}");
        }
    }

    [Fact]
    public void WhenNotOnePartFitsThePartsAreCutSmallerAndTheReasonSaysWhatThatCosts()
    {
        var plan = Paced(ResourceProfile.Automatic).PlanFor(new MemoryNow(4 * Gigabyte, 0), processors: 8);

        Assert.Equal(1, plan.PartsAtOnce);
        Assert.Equal(5_000, plan.LinesPerPart);
        Assert.Contains("cut into parts of about 5,000 lines rather than 20,000", plan.Why, StringComparison.Ordinal);
        Assert.Contains("follows fewer of the calls between its methods", plan.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheMemoryCannotBeReadOnePartIsReadAtATimeOfTheLinesChosen()
    {
        var plan = Paced(ResourceProfile.Performance).PlanFor(new MemoryNow(0, 0), processors: 8);

        Assert.Equal(1, plan.PartsAtOnce);
        Assert.Equal(20_000, plan.LinesPerPart);
    }

    [Fact]
    public void AComputerWithOneProcessorReadsOnePartAtATimeAtEveryPace()
    {
        var memory = new MemoryNow(64 * Gigabyte, 60 * Gigabyte);
        foreach (var pace in new[] { ResourceProfile.Automatic, ResourceProfile.Eco, ResourceProfile.Balanced, ResourceProfile.Performance })
            Assert.Equal(1, Paced(pace).PlanFor(memory, processors: 1).PartsAtOnce);
    }

    [Fact]
    public void ThePaceChosenIsKeptWithThePreferences()
    {
        var file = Path.Combine(_folder, "preferences.json");
        Assert.True(new Preferences { LargeFiles = new LargeFileBudget { Profile = ResourceProfile.Eco } }.Save(file));

        Assert.Equal(ResourceProfile.Eco, Preferences.Load(file).LargeFiles.Profile);
    }

    [Fact]
    public void ASavedPaceThisVersionHasNoNameForLeavesTheOtherPreferencesAsTheyWere()
    {
        var file = Path.Combine(_folder, "preferences.json");
        File.WriteAllText(file, "{ \"RunSeconds\": 45, \"LargeFiles\": { \"Profile\": 99, \"MaxConcurrentUnits\": 3 } }");

        var loaded = Preferences.Load(file);

        Assert.Equal(45, loaded.RunSeconds);
        Assert.Equal(3, loaded.LargeFiles.MaxConcurrentUnits);
        Assert.Equal(ResourceProfile.Automatic, loaded.LargeFiles.Profile);
    }

    [Fact]
    public void APaceThisVersionHasNoNameForIsTakenAsAutomatic()
    {
        var mended = new LargeFileBudget { Profile = (ResourceProfile)99 }.WithinRanges();

        Assert.Equal(ResourceProfile.Automatic, mended.Profile);
    }
}
