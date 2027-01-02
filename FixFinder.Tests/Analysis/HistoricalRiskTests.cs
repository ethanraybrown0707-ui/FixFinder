using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// A program's historical risk - the V8 plan's historical risk engine: how often its file changed of the commits read, how
/// many of its commits say they fix something, how many of the people who made them changed it, how often its checks found
/// problems and how many of its findings came back after going away, weighed 25, 20, 10, 25 and 20, out of the weights of
/// those that could be measured. Each score here is worked out by hand from its parts.
/// </summary>
public class HistoricalRiskTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly string Grades = Path.Here(@"C:\work\grades.py");

    private static readonly DateTimeOffset Monday = new(2026, 11, 23, 9, 0, 0, TimeSpan.Zero);

    private static CheckRecord Check(int day, int errors, params string[] fingerprints) =>
        new(Monday.AddDays(day), Grades, errors, 0, 0) { Fingerprints = fingerprints, Ran = true };

    [Fact]
    public void GitsLogLinesGiveEachFilesFixesAndThePeopleWhoChangedIt()
    {
        var history = FileChanges.Read(
        [
            "@@commit 2026-11-20\tAda\tFix the average of an empty list", "grades.py", "",
            "@@commit 2026-11-19\tGrace\tAdd a report", "grades.py", "report.py", "",
            "@@commit 2026-11-18\tAda\tFixed bugs in report", "report.py", "",
            "@@commit 2026-11-17\tLin\tPrefix the names", "grades.py", "",
        ], new Dictionary<string, string> { ["grades.py"] = Grades, ["report.py"] = Path.Here(@"C:\work\report.py") });

        Assert.Equal(4, history.CommitsRead);
        Assert.Equal(3, history.AuthorsRead);
        var grades = history.Files.Single(file => file.File == Grades);
        Assert.Equal((3, 1, 3), (grades.Times, grades.Fixes, grades.Authors));
        var report = history.Files.Single(file => file.File == Path.Here(@"C:\work\report.py"));
        Assert.Equal((2, 1, 2), (report.Times, report.Fixes, report.Authors));
    }

    [Fact]
    public void EachFactorIsWeighedAsThePlanGivesIt()
    {
        var git = new ChangeHistory(20, [new FileChanged(Grades, 5, "2026-11-20") { Fixes = 2, Authors = 2 }]) { AuthorsRead = 3 };

        // B was there, gone, and back; A was there twice, then gone. Problems in 3 of the 4 checks.
        var risk = HistoricalRisk.Of(Grades, git, [Check(0, 2, "code:A", "code:B"), Check(1, 1, "code:A"), Check(2, 0)], Check(3, 1, "code:B"))!;

        Assert.Equal(48, risk.Score);
        Assert.Equal("Historical risk of `grades.py`: 48 of 100 - changed in 5 of the 20 commits read (25 of 100, weighed 25), 2 of its 5 commits say " +
                     "they fix something (40 of 100, weighed 20), changed by 2 of the 3 people who made the commits read (50 of 100, weighed 10), " +
                     "problems found in 3 of its 4 checks (75 of 100, weighed 25), 1 of the 2 findings it has had came back after going away (50 of 100, weighed 20)",
            risk.Said);
    }

    [Fact]
    public void AFindingOnlyARunFindsIsNotGoneFromACheckThatDidNotRun()
    {
        var notRun = Check(1, 0) with { Ran = false };
        var risk = HistoricalRisk.Of(Grades, null, [Check(0, 1, "run:A"), notRun], Check(2, 1, "run:A"))!;

        Assert.Contains(new HistoricalFactor("0 of the 1 finding it has had came back after going away", 0, 20), risk.Factors);
    }

    [Fact]
    public void WithNoGitHistoryAndNoEarlierCheckThereIsNothingToMeasure()
    {
        Assert.Null(HistoricalRisk.Of(Grades, null, [], Check(0, 1, "code:A")));

        var oneEarlier = HistoricalRisk.Of(Grades, null, [Check(0, 0)], Check(1, 1, "code:A"))!;
        Assert.Equal("Historical risk of `grades.py`: 50 of 100 - problems found in 1 of its 2 checks (50 of 100, weighed 25); not measured: how often it " +
                     "changed, its fixes and how many people changed it, as it is in no git history, findings that came back, which takes 3 checks", oneEarlier.Said);
    }

    [Fact]
    public void OnePersonsHistoryHasNoChurn()
    {
        var git = new ChangeHistory(4, [new FileChanged(Grades, 4, "2026-11-20") { Fixes = 0, Authors = 1 }]) { AuthorsRead = 1 };
        var risk = HistoricalRisk.Of(Grades, git, [], Check(0, 0))!;

        // Changed in all 4 commits read, 100 weighed 25; none a fix, 0 weighed 20; one person, 0 weighed 10 - 2,500 of 55, 45.
        Assert.Contains(new HistoricalFactor("made by the one person who made the commits read", 0, 10), risk.Factors);
        Assert.Equal(45, risk.Score);
    }

    /// <summary>
    /// A whole check given the program's earlier check: its problems both times, and no git history where it is - and the
    /// file's risk, 100 of 100, is 5 of 5 in its function's criticality, out of the 90 that could be measured.
    /// </summary>
    [Fact]
    public async Task AWholeCheckSaysTheProgramsHistoricalRisk()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "share.py");
        await File.WriteAllTextAsync(file, "def share(prize, winners):\n    return prize / winners\n\n\nprint(share(120, 0))\n");
        using var http = new FixFinderHttpClient();
        var earlier = new CheckRecord(DateTimeOffset.Now.AddDays(-1), file, 1, 0, 0) { Fingerprints = ["code:earlier"] };

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(file)!, PastChecks = [earlier] }
            .CheckAsync(TargetFactory.FromFile(file));

        Assert.StartsWith("Historical risk of `share.py`: 100 of 100 - problems found in 2 of its 2 checks (100 of 100, weighed 25); not measured: ",
            report.HistoricalRisk, StringComparison.Ordinal);
        Assert.EndsWith("its file's historical risk 100 of 100 (5 of 5)", Assert.Single(report.Criticality), StringComparison.Ordinal);
        Assert.Equal(Criticality.OutOfSaid(historicalRiskMeasured: true, textRunsRead: true), report.CriticalityOutOf);
    }
}
