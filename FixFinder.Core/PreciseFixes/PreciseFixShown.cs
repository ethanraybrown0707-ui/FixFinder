using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Generation;
using FixFinder.Core.PreciseFixes.Ranking;
using FixFinder.Core.PreciseFixes.Verification;

namespace FixFinder.Core.PreciseFixes;

/// <summary>How what the fix engine found is shown on a finding, and what it says to the report, the window and the command line.</summary>
public static class PreciseFixShown
{
    /// <summary>
    /// The finding given the fix engine's best fix as its own, when it had none: a fix of one file that no check rejected, that
    /// reads - and builds, where it is built - as the report then says. A finding with a fix of its own keeps it.
    /// </summary>
    public static Finding WithFixFound(Finding finding, SourceFile? source)
    {
        if (finding.Fix is not null || finding.Precise?.Best is not { } best || source is null) return finding;
        if (best.Candidate.FilesChanged != 1 || !ReadsAndBuilds(best.Verification)) return finding;

        var fix = best.Candidate.Main;
        return finding with
        {
            Fix = fix,
            SuggestedFix = TitleThen(fix.Title, fix.Explanation),
            CorrectedExample = CorrectedCode.From(fix, source),
            ExampleIsFromYourCode = true,
            Change = CodeChange.From(fix, source),
            CameFrom = FixOrigin.OwnRule(fix.RuleId),
            FixCheckedBy = CheckedBySaid(best),
            Verified = VerifiedAs(best.Verification),
        };
    }

    /// <summary>
    /// What the fix engine's checks established, said as the stages a finding's own fix is checked by - only the two that
    /// mean the same: a copy built, and a copy printed what you said it should - so the fix's confidence reads off them.
    /// </summary>
    private static Checking.Verification VerifiedAs(FixVerificationRecord record)
    {
        static StageResult? ResultOf(VerificationStatus status) => status switch
        {
            VerificationStatus.Passed => StageResult.Passed,
            VerificationStatus.Failed => StageResult.Failed,
            VerificationStatus.Inconclusive => StageResult.Inconclusive,
            _ => null,
        };

        var steps = new List<VerificationStep>();
        foreach (var (stage, checkedAs) in new[] { (FixStage.Compiles, VerificationStage.Compiled), (FixStage.ExpectedOutput, VerificationStage.MatchedExpectedOutput) })
        {
            if (record.OutcomeOf(stage) is { } outcome && ResultOf(outcome.Status) is { } result) steps.Add(new VerificationStep(checkedAs, result, outcome.Detail));
        }

        return new Checking.Verification { Steps = steps };
    }

    /// <summary>Whether the fix read as its language, or built, and nothing showed it does not build.</summary>
    public static bool ReadsAndBuilds(FixVerificationRecord record) =>
        record.StatusOf(FixStage.Compiles) != VerificationStatus.Failed && record.StatusOf(FixStage.Parses) != VerificationStatus.Failed &&
        (record.StatusOf(FixStage.Compiles) == VerificationStatus.Passed || record.StatusOf(FixStage.Parses) == VerificationStatus.Passed);

    /// <summary>The status and what it rests on, in one sentence: "Suggested: the change only stops the failure...".</summary>
    public static string StatusLine(FixEvidence evidence) => $"{evidence.StatusSaid}: {evidence.StatusBecause}.";

    /// <summary>Each stage that ran, or that says why it did not, one per line: "✓ Builds - a copy of stats.py with this change compiles".</summary>
    public static IReadOnlyList<(VerificationStatus Status, string Text)> StagesSaid(FixEvidence evidence) =>
    [
        .. evidence.Verification.Stages.Select(stage => (stage.Status, $"{FixVerificationRecord.Named(stage.Stage)} - {stage.Detail}")),
    ];

    /// <summary>Another fix considered, in one line: its title, its status and why.</summary>
    public static string OtherSaid(FixEvidence evidence) =>
        $"{evidence.Candidate.Title} - {evidence.StatusSaid.ToLowerInvariant()}: {evidence.StatusBecause}" +
        (evidence.Candidate.FilesChanged > 1 ? $" ({evidence.Candidate.FilesChanged} files)" : "") + ".";

    /// <summary>What the report shows of the fix engine's work on a finding: the fix it shows - its own, else the best - and the rest.</summary>
    public static FixEvidence? Shown(Finding finding) => finding.Precise is { } precise ? precise.OwnFix ?? precise.Best : null;

    /// <summary>What checked the fix, said once, for the line under a fix the fix engine gave a finding.</summary>
    private static string CheckedBySaid(FixEvidence evidence)
    {
        var passed = evidence.Verification.Stages.Where(stage => stage.Status == VerificationStatus.Passed).Select(stage => stage.Detail).ToList();
        return passed.Count == 0 ? $"{evidence.StatusSaid}." : $"{evidence.StatusSaid}: {string.Join("; ", passed.Take(2))}.";
    }

    private static string TitleThen(string title, string explanation)
    {
        var trimmed = title.TrimEnd();
        return (trimmed.Length > 0 && trimmed[^1] is '.' or ':' or ';' ? trimmed : trimmed + ".") + " " + explanation;
    }
}
