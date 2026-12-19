using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Tests;

/// <summary>
/// The programs the pages list, each by its last check, and what the overview counts over them: a check keeps its health
/// score, its count of actions, its size and its depth - counts only - and one from before they were kept is counted as
/// not measured rather than as nothing. Two checks of a program are compared by the fingerprints they kept.
/// </summary>
public class ProjectListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 18, 0, 0, TimeSpan.Zero);

    private static Finding Found(string file, int line, Severity severity, string rule, FindingKind kind = FindingKind.Logic) => new()
    {
        Kind = kind,
        Severity = severity,
        Confidence = Confidence.Certain,
        File = file,
        Line = line,
        Title = rule,
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = rule,
    };

    /// <summary>A certain error takes 20 and a certain warning 8, so a check finding one of each keeps 72, and two actions.</summary>
    [Fact]
    public void ACheckKeepsItsHealthItsActionsItsSizeAndItsDepth()
    {
        var size = new ProgramSize(Files: 2, Lines: 140, Classes: 1, Functions: 9);
        var record = CheckRecord.Of("C:/work/marks.py",
            [Found("C:/work/marks.py", 3, Severity.Error, "name-not-defined"), Found("C:/work/marks.py", 7, Severity.Warning, "analysis-off-by-one")],
            Now, ran: true, size, CheckDepth.Deep);

        Assert.Equal(72, record.Health);
        Assert.Equal(2, record.Actions);
        Assert.Equal(size, record.Size);
        Assert.Equal(CheckDepth.Deep, record.Depth);
    }

    /// <summary>What a check keeps is written to the history and read back; a record written before them reads them as null.</summary>
    [Fact]
    public void TheHistoryKeepsThemAndOlderRecordsHaveNone()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "history.json");

        var history = new CheckHistory();
        Assert.True(history.Record(CheckRecord.Of("C:/work/marks.py", [], Now, size: new ProgramSize(1, 12, null, null), depth: CheckDepth.Quick), path));

        var kept = Assert.Single(CheckHistory.Load(path).Checks);
        Assert.Equal(100, kept.Health);
        Assert.Equal(0, kept.Actions);
        Assert.Equal(new ProgramSize(1, 12, null, null), kept.Size);
        Assert.Equal(CheckDepth.Quick, kept.Depth);

        File.WriteAllText(path, """{ "Checks": [ { "When": "2026-11-01T10:00:00+00:00", "File": "C:/work/old.py", "Errors": 1, "Warnings": 0, "Suggestions": 0 } ] }""");
        var older = Assert.Single(CheckHistory.Load(path).Checks);
        Assert.Null(older.Health);
        Assert.Null(older.Actions);
        Assert.Null(older.Size);
        Assert.Null(older.Depth);
    }

    /// <summary>
    /// Each program by its newest check, the most recently checked first; the overview averages only the health scores kept,
    /// counts every finding of the last checks, and the programs last checked in the past 7 days.
    /// </summary>
    [Fact]
    public void EachProgramIsListedByItsNewestCheckAndTheOverviewCountsWhatWasKept()
    {
        var marks = "C:/work/marks.py";
        var grades = "C:/work/Grades.java";
        var checks = new[]
        {
            CheckRecord.Of(marks, [Found(marks, 1, Severity.Error, "a"), Found(marks, 2, Severity.Error, "a")], Now.AddDays(-9)),
            CheckRecord.Of(marks, [Found(marks, 2, Severity.Warning, "b"), Found(marks, 5, Severity.Suggestion, "c")], Now.AddDays(-2)),
            CheckRecord.Of(grades.ToUpperInvariant(), [], Now.AddDays(-20)),
            CheckRecord.Of(grades, [Found(grades, 4, Severity.Error, "d")], Now.AddDays(-8)),
            new CheckRecord(Now.AddDays(-1), "C:/work/old.py", 1, 1, 0),
        };

        var projects = ProjectList.Of(checks);

        Assert.Equal(["old.py", "marks.py", "Grades.java"], projects.Select(project => project.Name));
        Assert.Equal([1, 2, 2], projects.Select(project => project.Checks));
        Assert.Equal(Now.AddDays(-2), projects[1].Last.When);

        var totals = ProjectList.TotalsOf(projects, Now);

        // marks.py keeps 100 - 8 - 2 = 90 and Grades.java 80; old.py kept none, so the average is of two: 85.
        Assert.Equal(3, totals.Projects);
        Assert.Equal(2, totals.CheckedInTheLastWeek);
        Assert.Equal(85, totals.AverageHealth);
        Assert.Equal(2, totals.HealthMeasured);
        Assert.Equal(5, totals.Issues);
        Assert.Equal(2, totals.Errors);
        Assert.Equal(2, totals.Warnings);
        Assert.Equal(3, totals.Actions);
        Assert.Equal(2, totals.ActionsMeasured);
    }

    [Fact]
    public void WithNothingKeptThereIsNoAverage()
    {
        var totals = ProjectList.TotalsOf(ProjectList.Of([new CheckRecord(Now, "C:/work/old.py", 0, 2, 0)]), Now);

        Assert.Null(totals.AverageHealth);
        Assert.Null(totals.Actions);
        Assert.Equal(2, totals.Issues);
    }

    /// <summary>
    /// Two checks of one program compared by their fingerprints: one fixed, one new, one still there - and a crash only a run
    /// finds, gone from a check where the program did not run, is not taken for fixed.
    /// </summary>
    [Fact]
    public void TwoChecksAreComparedByTheFingerprintsTheyKept()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "marks.py");
        File.WriteAllLines(file, ["total = 0", "average = total / count", "print(average)", "print(mark)"]);

        var crash = Found(file, 4, Severity.Error, "", FindingKind.Runtime) with { Title = "NameError: name 'mark' is not defined" };
        var earlier = CheckRecord.Of(file, [Found(file, 1, Severity.Warning, "unused"), Found(file, 2, Severity.Error, "division"), crash], Now.AddHours(-1), ran: true);
        var later = CheckRecord.Of(file, [Found(file, 2, Severity.Error, "division"), Found(file, 3, Severity.Warning, "print")], Now, ran: false);

        Assert.Equal(new RecordComparison(Fixed: 1, New: 1, StillThere: 1, NotLookedFor: 1), RecordComparison.Of(earlier, later));

        // Checks from before fingerprints were kept, with findings, cannot be compared.
        Assert.Null(RecordComparison.Of(new CheckRecord(Now, file, 1, 0, 0), later));
        Assert.Equal(new RecordComparison(0, 2, 0, 0), RecordComparison.Of(new CheckRecord(Now, file, 0, 0, 0), later));
    }

    /// <summary>Standard and kept history are what a new person gets; a depth chosen is kept, and one this version has no name for is standard.</summary>
    [Fact]
    public void TheDepthAndKeepingHistoryAreChoicesKeptBetweenSessions()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "preferences.json");

        Assert.Equal(CheckDepth.Standard, new Preferences().Depth);
        Assert.True(new Preferences().KeepHistory);

        Assert.True(new Preferences { Depth = CheckDepth.Deep, KeepHistory = false }.Save(file));
        var loaded = Preferences.Load(file);
        Assert.Equal(CheckDepth.Deep, loaded.Depth);
        Assert.False(loaded.KeepHistory);

        File.WriteAllText(file, """{ "Depth": 7 }""");
        Assert.Equal(CheckDepth.Standard, Preferences.Load(file).Depth);
    }

    [Fact]
    public void ResettingPutsEveryChoiceBackAsNobodyHadChosen()
    {
        var chosen = new Preferences
        {
            Appearance = AppearanceChoice.Dark,
            Mode = WorkingMode.Fix,
            RunSeconds = 120,
            WindowsRunUntilClosed = true,
            RestoreLibraries = FixFinder.Core.Execution.Libraries.RestoreChoice.Ask,
            Depth = CheckDepth.Deep,
            KeepHistory = false,
        };

        chosen.ResetToDefaults();

        var defaults = new Preferences();
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(defaults), System.Text.Json.JsonSerializer.Serialize(chosen));
    }
}
