using System.Text;
using FixFinder.Core;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.PreciseFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Evidence;
using FixFinder.Core.PreciseFixes.Generation;
using FixFinder.Core.PreciseFixes.Intake;
using FixFinder.Core.PreciseFixes.Patching;
using FixFinder.Core.PreciseFixes.Ranking;
using FixFinder.Core.PreciseFixes.Rules;
using FixFinder.Core.PreciseFixes.Rules.Arithmetic;
using FixFinder.Core.PreciseFixes.Transformations;
using FixFinder.Core.PreciseFixes.Verification;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// The fix engine, part by part: exact changes and finding them again when lines move, ids that survive lines put in above,
/// writing a fix to several files at once or not at all and undoing it, the rule registry, the statuses and their order, the
/// record of each rule's fixes, the division guard in each language it is written for, and the report's sections.
/// </summary>
public class PreciseFixEngineTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A finding of a rule on a line, with what a report needs and nothing more.</summary>
    private static Finding FindingAt(string file, int line, string ruleId, string title, string? found = null) => new()
    {
        Kind = FindingKind.Runtime, Severity = Severity.Error, Confidence = Confidence.Possible, File = file, Line = line, RuleId = ruleId, Title = title,
        Explanation = found ?? title, Found = found, WhyItMatters = "", SuggestedFix = "", CorrectedExample = "",
    };

    private string Write(string name, string text, Encoding? encoding = null)
    {
        var path = Path.Combine(_temp.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    // ---- Exact changes ----

    [Fact]
    public void AChangeToPartOfALineIsOnlyThePartThatChanges()
    {
        var edit = SourceEdits.Between("average.py", "total = a / b\nprint(total)\n", "total = (a / b if b != 0 else 0)\nprint(total)\n")!;

        Assert.Equal(8, edit.StartOffset);
        Assert.Equal("a / b", edit.ExpectedOriginalText);
        Assert.Equal("(a / b if b != 0 else 0)", edit.ReplacementText);
        Assert.Equal(1, edit.Line);
        Assert.Equal("total = ", edit.TextBefore);
    }

    [Fact]
    public void AChangeIsFoundAgainByTheCodeRoundItWhenLinesArePutInAbove()
    {
        const string before = "def share(total, people):\n    return total / people\n";
        var edit = SourceEdits.Between("share.py", before, before.Replace("total / people", "(total / people if people != 0 else 0)"))!;

        var (changed, whyNot, moved) = SourceEdits.Apply("import math\n\n" + before, [edit]);

        Assert.Null(whyNot);
        Assert.Equal(1, moved);
        Assert.Equal("import math\n\ndef share(total, people):\n    return (total / people if people != 0 else 0)\n", changed);
    }

    [Fact]
    public void AChangeWhoseCodeIsGoneIsRefusedAndNothingIsChanged()
    {
        const string before = "def share(total, people):\n    return total / people\n";
        var edit = SourceEdits.Between("share.py", before, before.Replace("total / people", "(total / people if people != 0 else 0)"))!;

        var (changed, whyNot, _) = SourceEdits.Apply("def share(total, people):\n    return total // people\n", [edit]);

        Assert.Null(changed);
        Assert.Contains("line 2", whyNot);
    }

    [Fact]
    public void AChangeFoundAgainInTwoPlacesIsRefusedRatherThanGuessed()
    {
        const string line = "x = a / b\n";
        var edit = SourceEdits.Between("f.py", "# start\n" + line, "# start\n" + line.Replace("a / b", "a // b"))!;

        Assert.Null(SourceEdits.Place(line + line, edit));
    }

    [Fact]
    public void TwoChangesThatOverlapAreRefused()
    {
        const string text = "value = first / second\n";
        var whole = SourceEdits.Between("f.py", text, "value = (first / second)\n")!;
        var part = SourceEdits.Between("f.py", text, "value = first // second\n")!;

        var (changed, whyNot, _) = SourceEdits.Apply(text, [whole, part]);

        Assert.Null(changed);
        Assert.Equal("two of its changes overlap", whyNot);
    }

    // ---- Stable ids ----

    [Fact]
    public void AFindingKeepsItsIdWhenLinesArePutInAboveIt()
    {
        var first = Write("stats.py", "def mean(values):\n    return sum(values) / len(values)\n");
        var findingBefore = FindingAt(first, 2, "analysis-division-by-zero", "Division by zero");
        var idBefore = FixIntake.From(findingBefore, SourceFile.Read(first)).StableId;

        File.WriteAllText(first, "import math\n\n\ndef mean(values):\n    return sum(values) / len(values)\n");
        var findingAfter = findingBefore with { Line = 5 };
        var request = FixIntake.From(findingAfter, SourceFile.Read(first));

        Assert.Equal(idBefore, request.StableId);
        Assert.Equal(5, request.Anchor!.FindIn(SourceFile.Read(first)!));
    }

    [Fact]
    public void TheExactPlaceOfAFindingLeavesOutTheLinesSpacing()
    {
        var path = Write("stats.py", "x = 1\n    return total\n");
        var (start, end) = FixIntake.OffsetsOf(SourceFile.Read(path)!, 2);

        Assert.Equal(10, start);
        Assert.Equal(22, end);
    }

    // ---- Writing a fix, and undoing it ----

    private static SourcePatch PatchOf(params (string File, int Line, string NewText)[] changes) =>
        SourceEdits.PatchOf([.. changes.Select(change => (LocalFix.ReplaceLine("test-rule", "Test", "Test", change.File, change.Line, change.NewText), SourceFile.Read(change.File)!))],
            "a test")!;

    [Fact]
    public void AFixToTwoFilesWritesBothAndCanBeUndone()
    {
        var keepIn = Path.Combine(_temp.Path, "kept");
        var stats = Write("stats.py", "def mean(values):\n    return sum(values) / len(values)\n");
        var report = Write("report.py", "import stats\nprint(stats.mean([1, 2]))\n");
        var patch = PatchOf((stats, 2, "    return sum(values) / max(len(values), 1)"), (report, 2, "print(stats.mean([1, 2, 3]))"));

        var outcome = PatchTransaction.Apply(patch, "Two files", keepIn);

        Assert.Null(outcome.WhyNot);
        Assert.Equal("def mean(values):\n    return sum(values) / max(len(values), 1)\n", File.ReadAllText(stats));
        Assert.Equal("import stats\nprint(stats.mean([1, 2, 3]))\n", File.ReadAllText(report));
        Assert.Equal(2, outcome.Done!.Files.Count);
        Assert.Equal(outcome.Done.Id, PatchTransaction.LastApplied(keepIn)!.Id);

        var undone = PatchTransaction.Undo(PatchTransaction.LastApplied(keepIn)!, keepIn);

        Assert.Null(undone.WhyNot);
        Assert.Equal("def mean(values):\n    return sum(values) / len(values)\n", File.ReadAllText(stats));
        Assert.Equal("import stats\nprint(stats.mean([1, 2]))\n", File.ReadAllText(report));
        Assert.Null(PatchTransaction.LastApplied(keepIn));
        Assert.NotNull(PatchTransaction.Undo(undone.Done!, keepIn).WhyNot);
    }

    [Fact]
    public void AFixThatNoLongerFitsOneOfItsFilesChangesNeither()
    {
        var keepIn = Path.Combine(_temp.Path, "kept");
        var stats = Write("stats.py", "def mean(values):\n    return sum(values) / len(values)\n");
        var report = Write("report.py", "import stats\nprint(stats.mean([1, 2]))\n");
        var patch = PatchOf((stats, 2, "    return sum(values) / max(len(values), 1)"), (report, 2, "print(stats.mean([1, 2, 3]))"));
        File.WriteAllText(report, "import stats\nprint(stats.mean([4]))\n");

        var outcome = PatchTransaction.Apply(patch, "Two files", keepIn);

        Assert.Null(outcome.Done);
        Assert.Contains("report.py", outcome.WhyNot);
        Assert.Equal("def mean(values):\n    return sum(values) / len(values)\n", File.ReadAllText(stats));
        Assert.Null(PatchTransaction.LastApplied(keepIn));
    }

    [Fact]
    public void AFixIsNotUndoneOverAChangeMadeAfterIt()
    {
        var keepIn = Path.Combine(_temp.Path, "kept");
        var stats = Write("stats.py", "def mean(values):\n    return sum(values) / len(values)\n");
        var outcome = PatchTransaction.Apply(PatchOf((stats, 2, "    return sum(values) / max(len(values), 1)")), "One file", keepIn);
        File.AppendAllText(stats, "# a change of the writer's own\n");

        var undone = PatchTransaction.Undo(outcome.Done!, keepIn);

        Assert.Null(undone.Done);
        Assert.Contains("changed since the fix was applied", undone.WhyNot);
        Assert.EndsWith("# a change of the writer's own\n", File.ReadAllText(stats));
    }

    [Fact]
    public void AFixKeepsTheFilesByteOrderMarkAndLineEndings()
    {
        var keepIn = Path.Combine(_temp.Path, "kept");
        var path = Write("Stats.cs", "class Stats\r\n{\r\n    int Mean(int total, int count) => total / count;\r\n}\r\n", new UTF8Encoding(true));
        var patch = PatchOf((path, 3, "    int Mean(int total, int count) => count != 0 ? total / count : 0;"));

        PatchTransaction.Apply(patch, "Keeps the file", keepIn);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal("class Stats\r\n{\r\n    int Mean(int total, int count) => count != 0 ? total / count : 0;\r\n}\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    [Fact]
    public void AFileMovedSinceTheCheckIsStillFixedWhereTheChangesCodeIsFoundAgain()
    {
        var keepIn = Path.Combine(_temp.Path, "kept");
        var path = Write("share.py", "def share(total, people):\n    return total / people\n");
        var patch = PatchOf((path, 2, "    return (total / people if people != 0 else 0)"));
        File.WriteAllText(path, "import math\n\n\ndef share(total, people):\n    return total / people\n");

        var outcome = PatchTransaction.Apply(patch, "Moved", keepIn);

        Assert.Null(outcome.WhyNot);
        Assert.Equal([path], outcome.ChangedSinceChecked);
        Assert.Equal("import math\n\n\ndef share(total, people):\n    return (total / people if people != 0 else 0)\n", File.ReadAllText(path));
    }

    // ---- The rule registry ----

    private static FixRequest RequestFor(string ruleId, string language) =>
        new("F1", ruleId, language, "file", 0, 0, "", null, null) { Source = FindingSource.StaticAnalysis };

    [Theory]
    [InlineData("Python", true)]
    [InlineData("Java", true)]
    [InlineData("C#", true)]
    [InlineData("C", true)]
    [InlineData("C++", true)]
    [InlineData("Go", true)]
    [InlineData("JavaScript", false)]
    [InlineData("Ruby", false)]
    public void TheDivisionGuardIsLookedUpOnlyForTheLanguagesItIsWrittenFor(string language, bool found)
    {
        var rules = FixRuleRegistry.RulesFor(RequestFor("analysis-division-by-zero", language));

        Assert.Equal(found, rules.Any(rule => rule.Id == "precise-division-guard"));
        Assert.Empty(FixRuleRegistry.RulesFor(RequestFor("analysis-value-never-read", language)));
    }

    [Fact]
    public void TheCatalogueHoldsEveryErrorRuleLogicCheckAndFixEngineRule()
    {
        var catalogue = FixRuleRegistry.Catalogue;

        Assert.Equal(LocalFixEngine.Rules.Count(rule => rule is not LogicPatternRule), catalogue.Count(entry => entry.Kind == "error rule"));
        Assert.Equal(LogicPatterns.All.Count, catalogue.Count(entry => entry.Kind == "logic check"));
        Assert.Equal(FixRuleRegistry.PreciseRules.Count, catalogue.Count(entry => entry.Kind == "fix-engine rule"));
        Assert.Equal(catalogue.Count, FixRuleRegistry.CountByCategory().Sum(category => category.Rules));
    }

    [Theory]
    [InlineData("precise-division-guard", FixRuleCategory.Arithmetic)]
    [InlineData("python-missing-import", FixRuleCategory.Imports)]
    [InlineData("java-null-pointer", FixRuleCategory.Objects)]
    [InlineData("nothing-matches-here", FixRuleCategory.Other)]
    public void ARulesCategoryIsReadFromTheWordsInItsName(string ruleId, FixRuleCategory category) =>
        Assert.Equal(category, FixRuleRegistry.CategoryOf(ruleId));

    /// <summary>
    /// A check of a page, a stylesheet or an app's components is Frontend, whatever other words its name holds: Tailwind's checks
    /// of classes, a class no page uses, a page no page links to, components importing each other.
    /// </summary>
    [Theory]
    [InlineData("css-unknown-property")]
    [InlineData("tailwind-classes-clash")]
    [InlineData("tailwind-space-in-value")]
    [InlineData("tailwind-class-built-from-parts")]
    [InlineData("web-class-unused")]
    [InlineData("web-page-orphaned")]
    [InlineData("frontend-imports-in-a-circle")]
    public void ACheckOfAPageAStylesheetOrAnAppsComponentsIsFrontend(string ruleId) =>
        Assert.Equal(FixRuleCategory.Frontend, FixRuleRegistry.CategoryOf(ruleId));

    /// <summary>A Tailwind finding's fix evidence says it was found by a check of the page, as the report's JSON says in foundBy.</summary>
    [Fact]
    public void ATailwindFindingIsSaidToBeFoundByACheckOfThePage()
    {
        var page = Write("index.html", "<script src=\"https://cdn.tailwindcss.com\"></script>\n<div class=\"p-4 p-8\">Welcome</div>\n");
        var source = SourceFile.Read(page)!;
        var clash = Assert.Single(LogicPatterns.Scan(source), finding => finding.PatternId == "tailwind-classes-clash");
        var request = FixIntake.From(FindingFactory.FromPattern(clash, source, fixCheckedBy: null, fixCompiles: false), source);
        var evidence = new FixEvidenceRecord(request.FindingId, request.StableId, request.Source, "line 2", [], 0);

        Assert.Equal(FindingSource.Frontend, request.Source);
        Assert.Equal("Found by a check of a page, a stylesheet or an app's components.", evidence.Lines([])[0]);
    }

    [Fact]
    public void TheCommandLineListsTheCatalogue()
    {
        var lines = CommandLine.FixRulesSaid();

        Assert.StartsWith($"{FixRuleRegistry.Catalogue.Count} rules:", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, line => line.StartsWith("  precise-division-guard: answers analysis-division-by-zero in ", StringComparison.Ordinal));
    }

    // ---- Statuses and their order ----

    private static RepairCandidate Candidate(string ruleId = "test-rule", bool onlyStopsTheFailure = false, int lines = 1) =>
        new(ruleId, CandidateGenerator.PredefinedRule,
            [LocalFix.Insert(ruleId, "Test", "Test", "f.py", 1, [.. Enumerable.Repeat("pass", lines)]) with { OnlyStopsTheFailure = onlyStopsTheFailure }],
            "Test", "Test", [])
        {
            OnlyStopsTheFailure = onlyStopsTheFailure,
        };

    private static FixVerificationRecord Stages(params (FixStage Stage, VerificationStatus Status)[] stages) =>
        stages.Aggregate(FixVerificationRecord.Empty, (record, stage) => record.With(stage.Stage, stage.Status, "test"));

    [Fact]
    public void AFixThatFailsAStageThatShowsItIsNotTheFixIsRejected()
    {
        var (status, because) = CandidateRanking.StatusOf(Candidate(),
            Stages((FixStage.PatchApplies, VerificationStatus.Passed), (FixStage.Compiles, VerificationStatus.Failed), (FixStage.FindingGone, VerificationStatus.Passed)), false);

        Assert.Equal(FixStatus.Rejected, status);
        Assert.StartsWith("Builds: ", because, StringComparison.Ordinal);
    }

    [Fact]
    public void AFixWithTheProblemGoneAndABehaviourCheckPassedIsVerified()
    {
        var (status, _) = CandidateRanking.StatusOf(Candidate(),
            Stages((FixStage.PatchApplies, VerificationStatus.Passed), (FixStage.Compiles, VerificationStatus.Passed), (FixStage.FindingGone, VerificationStatus.Passed),
                (FixStage.ExistingTests, VerificationStatus.Passed), (FixStage.GeneratedTests, VerificationStatus.NotRun)), false);

        Assert.Equal(FixStatus.VerifiedAgainstAvailableRequirements, status);
    }

    [Fact]
    public void BreakingInputsThatNoLongerBreakDoNotMakeAFixVerified()
    {
        var (status, because) = CandidateRanking.StatusOf(Candidate(),
            Stages((FixStage.PatchApplies, VerificationStatus.Passed), (FixStage.Compiles, VerificationStatus.Passed), (FixStage.FindingGone, VerificationStatus.Passed),
                (FixStage.CounterexampleReplayed, VerificationStatus.Passed)), false);

        Assert.Equal(FixStatus.Validated, status);
        Assert.Contains("nothing checked what the program should do", because);
    }

    [Fact]
    public void AFixWithTheProblemGoneButNothingCheckingBehaviourIsOnlyValidated()
    {
        var (status, because) = CandidateRanking.StatusOf(Candidate(),
            Stages((FixStage.PatchApplies, VerificationStatus.Passed), (FixStage.Compiles, VerificationStatus.Passed), (FixStage.FindingGone, VerificationStatus.Passed)), false);

        Assert.Equal(FixStatus.Validated, status);
        Assert.Contains("nothing checked what the program should do", because);
    }

    [Fact]
    public void AFixThatOnlyStopsTheFailureIsSuggestedHoweverItsChecksWent()
    {
        var (status, _) = CandidateRanking.StatusOf(Candidate(onlyStopsTheFailure: true),
            Stages((FixStage.PatchApplies, VerificationStatus.Passed), (FixStage.Compiles, VerificationStatus.Passed), (FixStage.FindingGone, VerificationStatus.Passed),
                (FixStage.ExistingTests, VerificationStatus.Passed)), false);

        Assert.Equal(FixStatus.Suggested, status);
    }

    [Fact]
    public void AFixWhoseProblemCouldNotBeSettledIsInconclusive()
    {
        var (status, _) = CandidateRanking.StatusOf(Candidate(),
            Stages((FixStage.PatchApplies, VerificationStatus.Passed), (FixStage.FindingGone, VerificationStatus.Inconclusive)), false);

        Assert.Equal(FixStatus.Inconclusive, status);
    }

    [Fact]
    public void StrongerEvidenceComesBeforeAShorterChange()
    {
        FixEvidence Evidence(RepairCandidate candidate, FixVerificationRecord record)
        {
            var (status, because) = CandidateRanking.StatusOf(candidate, record, false);
            return new FixEvidence(candidate, record, status, because, null);
        }

        var gone = Stages((FixStage.Compiles, VerificationStatus.Passed), (FixStage.FindingGone, VerificationStatus.Passed));
        var rejected = Evidence(Candidate("rejected"), Stages((FixStage.Compiles, VerificationStatus.Failed)));
        var shortValidated = Evidence(Candidate("short"), gone);
        var longVerified = Evidence(Candidate("long", lines: 3), gone.With(FixStage.ExistingTests, VerificationStatus.Passed, "test"));
        var suggested = Evidence(Candidate("suggested", onlyStopsTheFailure: true), gone);

        var ordered = CandidateRanking.Ordered([rejected, suggested, shortValidated, longVerified]);

        Assert.Equal(["long", "short", "suggested", "rejected"], ordered.Select(evidence => evidence.Candidate.RuleId));
    }

    // ---- How each rule's fixes did ----

    [Fact]
    public void ARulesRecordIsSaidOnlyOnceItHasBeenTriedThreeTimes()
    {
        var path = Path.Combine(_temp.Path, "fix-rules.json");
        var history = RuleHistory.Load(path);
        var record = Stages((FixStage.Compiles, VerificationStatus.Passed), (FixStage.FindingGone, VerificationStatus.Passed));
        var validated = new FixEvidence(Candidate(), record, FixStatus.Validated, "test", null);
        var untried = new FixEvidence(Candidate(), Stages((FixStage.PatchApplies, VerificationStatus.Passed)), FixStatus.Suggested, "test", null);

        history.Count([validated, validated, untried], path);
        Assert.Null(RuleHistory.Load(path).RecordOf("test-rule"));

        history.Count([new FixEvidence(Candidate(), Stages((FixStage.Compiles, VerificationStatus.Failed)), FixStatus.Rejected, "test", null)], path);
        var kept = RuleHistory.Load(path).RecordOf("test-rule")!;

        Assert.Equal((3, 2, 1), (kept.Tried, kept.Passed, kept.Rejected));
    }

    [Fact]
    public void ARulesRecordIsNotWrittenWhenHistoryIsNotSaved()
    {
        var path = Path.Combine(_temp.Path, "fix-rules.json");
        var validated = new FixEvidence(Candidate(), Stages((FixStage.FindingGone, VerificationStatus.Passed)), FixStatus.Validated, "test", null);

        RuleHistory.Load(path).Count([validated], path, save: false);

        Assert.False(File.Exists(path));
    }

    // ---- The changes tried against the values that broke the line ----

    [Fact]
    public void ForADivisionByZeroNoChangeTriedStopsDividing()
    {
        var path = Write("spread.py", "def spread(prices):\n    return total(prices) / len(prices) - 1\n");
        var source = SourceFile.Read(path)!;
        var finding = FindingAt(path, 2, "analysis-division-by-zero", "Dividing by something that can be zero");
        var context = FixContext.Of(FixIntake.From(finding, source), finding, source, null);

        var tried = CandidateGeneration.ChangesToTryAgainstInputs(context).Select(candidate => candidate.Title).ToList();

        Assert.DoesNotContain("Change `/` to `*` on line 2", tried);
        Assert.Contains("Change `/` to `//` on line 2", tried);
        Assert.Contains("Change `-` to `+` on line 2", tried);
    }

    [Fact]
    public void ForAnotherFindingADivisionCanStillBeTriedAsAMultiplication()
    {
        var path = Write("spread.py", "def spread(prices):\n    return total(prices) / len(prices) - 1\n");
        var source = SourceFile.Read(path)!;
        var finding = FindingAt(path, 2, "test-rule", "Test");
        var context = FixContext.Of(FixIntake.From(finding, source), finding, source, null);

        var tried = CandidateGeneration.ChangesToTryAgainstInputs(context).Select(candidate => candidate.Title).ToList();

        Assert.Contains("Change `/` to `*` on line 2", tried);
    }

    // ---- The language adapters ----

    [Fact]
    public void PythonRefusesAChangeThatIndentsWithTabsInAFileIndentedWithSpaces()
    {
        var path = Write("share.py", "def share(total, people):\n    return total / people\n");
        var source = SourceFile.Read(path)!;
        var finding = FindingAt(path, 2, "test-rule", "Test");
        var context = FixContext.Of(FixIntake.From(finding, source), finding, source, null);
        var tabbed = new RepairCandidate("test-rule", CandidateGenerator.PredefinedRule,
            [LocalFix.ReplaceLine("test-rule", "Test", "Test", path, 2, "\treturn total // people")], "Test", "Test", []);

        var made = LanguageFixAdapters.MadeExact(tabbed, context);

        Assert.Null(made.Patch);
        Assert.Contains("indents with tabs where the file indents with spaces", made.NotMadeExact);
    }

    [Fact]
    public void RoslynSeesAChangeThatLeavesCSharpWithMoreSyntaxErrors()
    {
        var adapter = new CSharpFixAdapter();

        var broken = adapter.Parse("class A { int F() { return 1; } }", "class A { int F() { return 1 } }")!;
        var fine = adapter.Parse("class A { int F() { return 1; } }", "class A { int F() { return 2; } }")!;

        Assert.False(broken.ReadsAsWellAsBefore);
        Assert.StartsWith("CS1002 on line 1", broken.FirstNewError, StringComparison.Ordinal);
        Assert.True(fine.ReadsAsWellAsBefore);
    }

    // ---- A rename carried to the other files ----

    [Theory]
    [InlineData("x = helpers.avreage(v)", "x = helpers.average(v)", "helpers", "avreage", "average")]
    [InlineData("x = helpers.avreage(v)", "y = helpers.average(v)", null, null, null)]
    [InlineData("x = avreage(v)", "x = average(v)", null, null, null)]
    public void ARenameIsOneQualifiedNameChangedAndNothingElse(string before, string after, string? qualifier, string? missing, string? replacement)
    {
        var renamed = MultiFileRename.Renamed(before, after);

        Assert.Equal(qualifier, renamed?.Qualifier);
        Assert.Equal(missing, renamed?.Missing);
        Assert.Equal(replacement, renamed?.Replacement);
    }

    [Fact]
    public void ARenameIsCarriedToTheOtherFilesCodeButNotTheirCommentsOrStrings()
    {
        var main = Write("main.py", "import helpers\nprint(helpers.avreage([1, 2]))\n");
        var other = Write("report.py", "import helpers\n# helpers.avreage is used here\nmessage = \"helpers.avreage\"\nvalue = helpers.avreage([3])\n");
        var source = SourceFile.Read(main)!;
        var finding = FindingAt(main, 2, "python-attribute-typo", "Typo", "AttributeError: module 'helpers' has no attribute 'avreage'");
        var own = new RepairCandidate("python-attribute-typo", CandidateGenerator.PredefinedRule,
            [LocalFix.ReplaceLine("python-attribute-typo", "Typo", "Typo", main, 2, "print(helpers.average([1, 2]))")], "Typo", "Typo", []);

        var carried = MultiFileRename.From(own, FixContext.Of(FixIntake.From(finding, source), finding, source, null, [main, other]))!;

        Assert.Equal(CandidateGenerator.MultiFile, carried.Generator);
        Assert.Equal(2, carried.Changes.Count);
        var inOther = Assert.Single(carried.Changes, change => change.File == other);
        Assert.Equal(4, inOther.StartLine);
        Assert.Equal("value = helpers.average([3])", inOther.NewLines[0]);
    }

    // ---- The program's own tests ----

    [Fact]
    public void AFileOfTestsIsOneThatUsesTheChangedFile()
    {
        var stats = Write("stats.py", "def mean(values):\n    return sum(values) / len(values)\n");
        var tests = Write("test_stats.py", "import unittest\nimport stats\n\n\nclass MeanTests(unittest.TestCase):\n    def test_mean(self):\n        self.assertEqual(stats.mean([2, 4]), 3)\n");
        var unrelated = Write("test_other.py", "import unittest\n\n\nclass OtherTests(unittest.TestCase):\n    def test_nothing(self):\n        self.assertTrue(True)\n");

        Assert.True(ProgramTests.IsTestFile(tests));
        Assert.False(ProgramTests.IsTestFile(stats));
        Assert.True(ProgramTests.Uses(tests, [stats]));
        Assert.False(ProgramTests.Uses(unrelated, [stats]));
        Assert.Equal([tests], ProgramTests.Of(_temp.Path, [stats]));
    }

    [Fact]
    public void TestsInAFolderBesideTheProgramsAreFoundFromTheProjectsFolder()
    {
        Write("pyproject.toml", "[project]\nname = \"shop\"\n");
        var basket = Write(Path.Combine("src", "basket.py"), "def total(prices):\n    return sum(prices)\n");
        var tests = Write(Path.Combine("tests", "test_basket.py"), "import unittest\nfrom src.basket import total\n\n\nclass TotalTests(unittest.TestCase):\n    def test_total(self):\n        self.assertEqual(total([1, 2]), 3)\n");
        var programFolder = Path.GetDirectoryName(basket)!;

        Assert.Empty(ProgramTests.Of(programFolder, [basket]));
        Assert.Equal(_temp.Path, ProgramTests.SearchRootOf(programFolder));
        Assert.Equal([tests], ProgramTests.Of(ProgramTests.SearchRootOf(programFolder), [basket]));
        Assert.Equal(_temp.Path, ProgramTests.RunRootOf(tests, programFolder));
    }

    [Fact]
    public void ALoneProgramsTestsAreLookedForOnlyInItsOwnFolder()
    {
        var marks = Write(Path.Combine("week3", "marks.py"), "def best(marks):\n    return max(marks)\n");

        Assert.Equal(Path.GetDirectoryName(marks), ProgramTests.SearchRootOf(Path.GetDirectoryName(marks)!));
    }

    [Fact]
    public void AFolderTooLargeToCopySaysWhy()
    {
        var small = Path.Combine(_temp.Path, "small");
        var large = Path.Combine(_temp.Path, "large");
        Write(Path.Combine("small", "a.py"), "print(1)\n");
        for (var fileNumber = 0; fileNumber <= ProgramCopy.MostFiles; fileNumber++) Write(Path.Combine("large", $"part{fileNumber}.txt"), "x");

        Assert.Null(ProgramCopy.TooLargeToCopy(small));
        Assert.Equal($"large holds more than {ProgramCopy.MostFiles} files, more than Axiom copies to run in", ProgramCopy.TooLargeToCopy(large));
    }

    private const string CalculatorTests =
        "import unittest\nimport calc\n\n\nclass CalcTests(unittest.TestCase):\n    def test_add(self):\n        self.assertEqual(calc.add(2, 3), 5)\n\n" +
        "    def test_mul(self):\n        self.assertEqual(calc.mul(2, 3), 6)\n";

    /// <summary>Compares the calculator's tests as it is and with calc.py written as given, once, with its own record of the run as it is.</summary>
    private async Task<TestComparison> CompareCalculator(string calculatorAsItIs, string calculatorWithFix, int secondsPerRun = 20)
    {
        var calc = Write("calc.py", calculatorAsItIs);
        var tests = Write("test_calc.py", CalculatorTests);
        return await ProgramTests.CompareAsync(_temp.Path, tests, [(calc, Encoding.UTF8.GetBytes(calculatorWithFix))], TimeSpan.FromSeconds(secondsPerRun),
            new System.Collections.Concurrent.ConcurrentDictionary<string, Task<ProgramTests.TestRunSeen?>>(), CancellationToken.None);
    }

    [Fact]
    public async Task TestsThatStillFailWithTheFixDoNotSettleIt()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var comparison = await CompareCalculator(
            "def add(a, b):\n    return a - b\n\n\ndef mul(a, b):\n    return a + b\n",
            "def add(a, b):\n    return a + b\n\n\ndef mul(a, b):\n    return a + b\n");

        Assert.Equal(VerificationStatus.Inconclusive, comparison.Status);
        Assert.Equal((0, 2, 1, 1), (comparison.PassedBefore, comparison.FailedBefore, comparison.PassedAfter, comparison.FailedAfter));
        Assert.Contains("1 test that failed now passes, but 1 test still fails", comparison.Said);
    }

    [Fact]
    public async Task TestsThatAllPassWithTheFixSettleIt()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var comparison = await CompareCalculator(
            "def add(a, b):\n    return a - b\n\n\ndef mul(a, b):\n    return a * b\n",
            "def add(a, b):\n    return a + b\n\n\ndef mul(a, b):\n    return a * b\n");

        Assert.Equal(VerificationStatus.Passed, comparison.Status);
        Assert.Equal((1, 1, 2, 0), (comparison.PassedBefore, comparison.FailedBefore, comparison.PassedAfter, comparison.FailedAfter));
    }

    [Fact]
    public async Task TestsThatNeverEndAsItIsAreSettledWhenEveryTestPassesWithTheFix()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var comparison = await CompareCalculator(
            "def add(a, b):\n    while True:\n        pass\n\n\ndef mul(a, b):\n    return a * b\n",
            "def add(a, b):\n    return a + b\n\n\ndef mul(a, b):\n    return a * b\n",
            secondsPerRun: 8);

        Assert.Equal(VerificationStatus.Passed, comparison.Status);
        Assert.Contains("were still running after 8 seconds in a copy as it is; with the change all 2 tests passed", comparison.Said);
    }

    [Fact]
    public async Task TestsThatNeverEndAsItIsAndStillFailWithTheFixAreNotSettled()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var comparison = await CompareCalculator(
            "def add(a, b):\n    while True:\n        pass\n\n\ndef mul(a, b):\n    return a + b\n",
            "def add(a, b):\n    return a + b\n\n\ndef mul(a, b):\n    return a + b\n",
            secondsPerRun: 8);

        Assert.Equal(VerificationStatus.Inconclusive, comparison.Status);
    }

    // ---- The division guard, in each language ----

    /// <summary>The guard's change to the line the analysis reported, as the line reads with it, and the candidate.</summary>
    private static (RepairCandidate? Candidate, IReadOnlyList<string>? Lines) Guard(string path, IrProgram program)
    {
        var division = AbstractChecks.Run(program, new SourceText()).FirstOrDefault(finding => finding.CheckId == "analysis-division-by-zero");
        Assert.True(division is not null, $"no division by zero was found in {Path.GetFileName(path)}");
        var source = SourceFile.Read(path)!;
        var finding = FindingFactory.FromAnalysis(division);
        var context = FixContext.Of(FixIntake.From(finding, source, program), finding, source, program);

        var candidate = new DivisionGuardRule().Generate(context).SingleOrDefault();
        return (candidate, candidate?.Main.ApplyTo(source));
    }

    private const string PythonAverage = "def average(values):\n    total = 0\n    count = 0\n    for v in values:\n        total += v\n        count += 1\n    return total / count  # the mean\n";

    [Fact]
    public async Task PythonGetsAGuardWrittenAsItsOwnConditionalExpression()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var path = Write("average.py", PythonAverage);

        var (candidate, lines) = Guard(path, await PythonFrontend.ReadAsync([path], python));

        Assert.Equal("    return (total / count if count != 0 else 0)  # the mean", lines![6]);
        Assert.True(candidate!.OnlyStopsTheFailure);
        Assert.Contains("0 is what this should give when `count` is 0", Assert.Single(candidate.Assumptions));
    }

    [Fact]
    public async Task ADivisionThatIsAlwaysByZeroIsNotGuarded()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var path = Write("zero.py", "def f():\n    zero = 0\n    return 10 / zero\n");

        var (candidate, _) = Guard(path, await PythonFrontend.ReadAsync([path], python));

        Assert.Null(candidate);
    }

    [Fact]
    public async Task CSharpGetsAGuardWrittenWithTheConditionalOperator()
    {
        var path = Write("Stats.cs", "class Stats\n{\n    static int Average(int[] values)\n    {\n        int total = 0;\n        int count = 0;\n" +
                                     "        foreach (int v in values)\n        {\n            total += v;\n            count += 1;\n        }\n        return total / count;\n    }\n}\n");

        var (_, lines) = Guard(path, await CSharpFrontend.ReadAsync([path]));

        Assert.Equal("        return (count != 0 ? total / count : 0);", lines![11]);
    }

    [Fact]
    public async Task JavaGetsAGuardWrittenWithTheConditionalOperator()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var path = Write("Stats.java", "class Stats {\n    static int average(int[] values) {\n        int total = 0;\n        int count = 0;\n" +
                                       "        for (int v : values) {\n            total += v;\n            count += 1;\n        }\n        return total / count;\n    }\n}\n");

        var (_, lines) = Guard(path, await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java));

        Assert.Equal("        return (count != 0 ? total / count : 0);", lines![8]);
    }

    [Fact]
    public async Task CGetsAGuardWrittenWithTheConditionalOperator()
    {
        var path = Write("stats.c", "int average(int *values, int n) {\n    int total = 0;\n    int count = 0;\n    for (int i = 0; i < n; i++) {\n" +
                                    "        total += values[i];\n        count += 1;\n    }\n    return total / count;\n}\n");

        var (_, lines) = Guard(path, await CFrontend.ReadAsync([path]));

        Assert.Equal("    return (count != 0 ? total / count : 0);", lines![7]);
    }

    [Fact]
    public async Task GoGetsACheckBeforeTheReturnIndentedAsTheFileIs()
    {
        var folder = Path.Combine(_temp.Path, "gomodule");
        var path = Write(Path.Combine("gomodule", "main.go"), "package main\n\nfunc average(values []int) int {\n\ttotal := 0\n\tcount := 0\n" +
                                                             "\tfor _, v := range values {\n\t\ttotal += v\n\t\tcount += 1\n\t}\n\treturn total / count\n}\n\nfunc main() {}\n");
        if (GoFrontend.FindGo(path) is not { } go) return;
        Assert.True(Directory.Exists(folder));

        var (_, lines) = Guard(path, await GoFrontend.ReadAsync([path], go));

        Assert.Equal(["\tif count == 0 {", "\t\treturn 0", "\t}", "\treturn total / count"], lines!.Skip(9).Take(4));
    }

    // ---- The report ----

    private static Finding WithPrecise(string path, FixStatus status, FixVerificationRecord record)
    {
        var source = SourceFile.Read(path)!;
        var finding = FindingAt(path, 2, "analysis-division-by-zero", "Division by zero");
        var request = FixIntake.From(finding, source);
        var change = LocalFix.ReplaceLine("precise-division-guard", "Give 0 when `count` is 0", "Guard", path, 2, "    return (total / count if count != 0 else 0)");
        var candidate = LanguageFixAdapters.MadeExact(
            new RepairCandidate("precise-division-guard", CandidateGenerator.SemanticRule, [change], "Give 0 when `count` is 0", "Guard", ["0 is what it should give."]),
            FixContext.Of(request, finding, source, null));
        var evidence = new FixEvidence(candidate, record, status, "the reason", null);

        return finding with
        {
            Precise = new PreciseFix(request, [evidence], new FixEvidenceRecord(finding.Id, request.StableId, request.Source, "line 2 of mean.py", [("precise-division-guard", true)], 0)),
        };
    }

    [Fact]
    public void TheReportSaysHowTheFixWasCheckedWhatItAssumesAndItsStatus()
    {
        var path = Write("mean.py", "def mean(total, count):\n    return total / count\n");
        var record = Stages((FixStage.PatchApplies, VerificationStatus.Passed), (FixStage.Compiles, VerificationStatus.Passed), (FixStage.ExistingTests, VerificationStatus.NotRun));
        var finding = WithPrecise(path, FixStatus.Validated, record);

        var page = new ReportPage
        {
            Program = "mean.py", Language = "Python", CheckedAt = DateTimeOffset.Now, SyntaxSummary = "No syntax errors", LogicSummary = "1 logic mistake",
            Findings = [finding],
        };
        var html = page.ToHtml();
        var json = page.ToJson();

        Assert.Equal("Validated against the available checks: the reason.", FindingLayout.FixStatus(finding));
        Assert.Contains("How this fix was checked", html, StringComparison.Ordinal);
        Assert.Contains("What this fix assumes", html, StringComparison.Ordinal);
        Assert.Contains("0 is what it should give.", html, StringComparison.Ordinal);
        Assert.Contains("\"fixEngine\"", json, StringComparison.Ordinal);
        Assert.Contains("\"precise-division-guard\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void ARejectedFixIsNeverOfferedWithOneClick()
    {
        var path = Write("mean.py", "def mean(total, count):\n    return total / count\n");
        var finding = WithPrecise(path, FixStatus.Rejected, Stages((FixStage.Compiles, VerificationStatus.Failed)));
        var own = finding.Precise!.Candidates[0] with { IsTheFindingsOwn = true };
        finding = finding with
        {
            Precise = finding.Precise with { Candidates = [own] },
            Fix = own.Candidate.Main,
            Verified = new Verification { Steps = [new VerificationStep(VerificationStage.MatchedExpectedOutput, StageResult.Passed, "printed it")] },
        };

        var certainty = FindingLayout.FixConfidence(finding)!;
        Assert.Equal(Confidence.Possible, certainty.Level);
        Assert.EndsWith("but the reason", certainty.Because, StringComparison.Ordinal);
        Assert.NotNull(OneClickFix.WhyNot(finding));
    }

    /// <summary>The finding with the fix engine's one candidate made its own fix, checked by the stages given, and its own check's steps.</summary>
    private Finding OwnFixChecked(FixVerificationRecord record, params VerificationStep[] ownSteps)
    {
        var path = Write("mean.py", "def mean(total, count):\n    return total / count\n");
        var finding = WithPrecise(path, FixStatus.VerifiedAgainstAvailableRequirements, record);
        var own = finding.Precise!.Candidates[0] with { IsTheFindingsOwn = true };
        return finding with { Precise = finding.Precise with { Candidates = [own] }, Fix = own.Candidate.Main, Verified = new Verification { Steps = ownSteps } };
    }

    [Fact]
    public void TheProgramsOwnTestsAllPassingWithTheFixMakeItLikely()
    {
        var finding = OwnFixChecked(
            Stages((FixStage.Compiles, VerificationStatus.Passed), (FixStage.ExistingTests, VerificationStatus.Passed)),
            new VerificationStep(VerificationStage.Compiled, StageResult.Passed, "builds"));

        var certainty = FindingLayout.FixConfidence(finding)!;
        Assert.Equal(Confidence.Likely, certainty.Level);
        Assert.Equal("a copy with the change ran the program's own tests, and none failed", certainty.Because);
    }

    [Theory]
    [InlineData(VerificationStatus.Inconclusive)]
    [InlineData(VerificationStatus.NotRun)]
    public void TheProgramsOwnTestsNotAllPassingLeaveTheFixAsItsOwnCheckSaid(VerificationStatus testsStatus)
    {
        var finding = OwnFixChecked(
            Stages((FixStage.Compiles, VerificationStatus.Passed), (FixStage.ExistingTests, testsStatus)),
            new VerificationStep(VerificationStage.Compiled, StageResult.Passed, "builds"));

        Assert.Equal(new FixCertainty(Confidence.Possible, "a copy with the change builds, but was not run"), FindingLayout.FixConfidence(finding));
    }

    [Fact]
    public void TheBreakingCallMadeAgainIsSaidButDoesNotMakeTheFixSurer()
    {
        var finding = OwnFixChecked(
            Stages((FixStage.Compiles, VerificationStatus.Passed), (FixStage.CounterexampleReplayed, VerificationStatus.Passed)),
            new VerificationStep(VerificationStage.Compiled, StageResult.Passed, "builds"));

        var certainty = FindingLayout.FixConfidence(finding)!;
        Assert.Equal(Confidence.Possible, certainty.Level);
        Assert.Equal("a copy with the change builds, and the call that broke the line ended without the error when it was made again on it, " +
                     "but the program itself was not run", certainty.Because);
    }

    [Fact]
    public void AFixThatDidNotBuildIsNotMadeLikelyByTheTests()
    {
        var finding = OwnFixChecked(
            Stages((FixStage.ExistingTests, VerificationStatus.Passed)),
            new VerificationStep(VerificationStage.Compiled, StageResult.Failed, "did not build"));

        Assert.Equal(Confidence.Possible, FindingLayout.FixConfidence(finding)!.Level);
    }

    // ---- The whole way through ----

    [Fact]
    public async Task ACheckOfACodeAloneGivesADivisionByWhatCanBeZeroTheGuardAndItsChecks()
    {
        if (PythonFrontend.FindInterpreter() is null) return;
        var path = Write("average.py", PythonAverage + "\n\nprint(average([]))\n");
        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path)! }.CheckCodeAsync(launch);

        var division = Assert.Single(report.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        var precise = Assert.IsType<PreciseFix>(division.Precise);
        var guard = Assert.Single(precise.Candidates, candidate => candidate.Candidate.RuleId == "precise-division-guard");
        Assert.Equal(FixStatus.Suggested, guard.Status);
        Assert.Equal(VerificationStatus.Passed, guard.Verification.StatusOf(FixStage.PatchApplies));
        Assert.Equal(VerificationStatus.Passed, guard.Verification.StatusOf(FixStage.FindingGone));
        Assert.Contains(precise.Evidence.RulesConsulted, rule => rule.RuleId == "precise-division-guard" && rule.Applied);
    }
}
