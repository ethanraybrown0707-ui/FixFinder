using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;

namespace FixFinder.Tests;

/// <summary>Every example the SQL guides show runs in SQLite as it is, and no check has anything against it.</summary>
public class SqlGuideTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly IReadOnlyList<MistakeGuide> Guides = [.. SqlGuides.All.Concat(SqlPatternGuides.All).Select(entry => entry.Guide)];

    public static TheoryData<int> Every => [.. Enumerable.Range(0, Guides.Count)];

    [Theory]
    [MemberData(nameof(Every))]
    public void TheExampleRunsAndHasNoMistake(int which)
    {
        var script = Path.Combine(_temp.Path, $"example{which}.sql");
        File.WriteAllText(script, Guides[which].Example);

        Assert.Equal("", SqlSamples.ToldOf(script));
    }

    [Fact]
    public void EveryCheckHasAGuideOfItsOwn() =>
        Assert.Equal(SqlSamples.Checks.Count, SqlSamples.Checks.Select(check => Guidebook.For("queries.sql", FindingKind.Logic, check.Id).Explanation).Distinct(StringComparer.Ordinal).Count());
}
