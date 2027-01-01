using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// Every logic check Kotlin has, on a program with the mistake it looks for and on the same program put right: it is found once, its
/// change makes the one the other, and nothing at all is said of the right one. Each pair was built and run with Kotlin 2.5.0.
/// </summary>
public class KotlinLogicTests
{
    private const string Prefix = "logic-kotlin-";

    /// <summary>Two whose mistake can be put right in more than one way, so that no change is offered: a question for whoever wrote it.</summary>
    private static readonly HashSet<string> WithNoChange = new(StringComparer.Ordinal) { "built-never-read", "not-found-as-position" };

    public static TheoryData<string> Checks => KotlinSamples.Names("Logic");

    [Theory]
    [MemberData(nameof(Checks))]
    public void TheMistakeIsFoundAndItsChangeMakesTheRightProgram(string check)
    {
        var wrong = SourceFile.Read(KotlinSamples.FileOf("Logic", check, "wrong"))!;
        var right = SourceFile.Read(KotlinSamples.FileOf("Logic", check, "right"))!;

        var found = Assert.Single(LogicPatterns.Scan(wrong));
        Assert.Equal(Prefix + check, found.PatternId);

        if (WithNoChange.Contains(check)) Assert.Null(found.Fix);
        else Assert.Equal(right.Lines, found.Fix!.ApplyTo(wrong));
    }

    [Theory]
    [MemberData(nameof(Checks))]
    public void NothingIsSaidOfTheRightProgram(string check) =>
        Assert.Empty(LogicPatterns.Scan(SourceFile.Read(KotlinSamples.FileOf("Logic", check, "right"))!));

    /// <summary>A check added for Kotlin comes with a pair here, so that none is said to work that was never seen to.</summary>
    [Fact]
    public void EveryCheckHasAPair()
    {
        var checks = LogicPatterns.All.Select(pattern => pattern.Id).Where(id => id.StartsWith(Prefix, StringComparison.Ordinal)).Select(id => id[Prefix.Length..]).Order(StringComparer.Ordinal);
        Assert.Equal(checks, KotlinSamples.NamesIn("Logic"));
    }
}
