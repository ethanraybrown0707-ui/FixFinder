using FixFinder.Core.PreciseFixes.Generation;
using FixFinder.Core.PreciseFixes.Verification;

namespace FixFinder.Core.PreciseFixes.Ranking;

/// <summary>What the evidence for a fix comes to, the strongest first.</summary>
public enum FixStatus
{
    /// <summary>It passed every check that applied, and at least one of them checked what the program should do.</summary>
    VerifiedAgainstAvailableRequirements,

    /// <summary>It builds and the problem is no longer found, but what the program should do was not checked.</summary>
    Validated,

    /// <summary>The checks that would have settled it could not say either way.</summary>
    Inconclusive,

    /// <summary>A plausible change, resting on something Axiom could not check.</summary>
    Suggested,

    /// <summary>A check showed it is not the fix: it does not build, the problem is still there, or something that worked stops working.</summary>
    Rejected,
}

/// <summary>
/// The evidence for one candidate, each kind kept apart rather than added into one number: what proposed it, whether the
/// code still reads and builds, what the program's tests, the breaking inputs and the contracts showed, what it brings,
/// how big it is, and how this rule's fixes did in earlier checks.
/// </summary>
/// <param name="RuleHistory">How this rule's fixes did in earlier checks on this computer; null when it has fewer than three.</param>
public sealed record FixEvidence(
    RepairCandidate Candidate, FixVerificationRecord Verification, FixStatus Status, string StatusBecause, RuleRecord? RuleHistory)
{
    /// <summary>How many of the stages that check what the program does passed: its tests, Axiom's tests, contracts, expected output.</summary>
    public int BehaviourChecksPassed => BehaviourStages.Count(stage => Verification.StatusOf(stage) == VerificationStatus.Passed);

    /// <summary>How many problems the change brings that were not there before, as the code-reading checks found.</summary>
    public int NewProblems { get; init; }

    /// <summary>Whether this is the finding's own fix - the one its report shows - rather than one the fix engine worked out besides.</summary>
    public bool IsTheFindingsOwn { get; init; }

    /// <summary>
    /// The stages that check what the program should do. The breaking inputs run again are not among them: that they no longer
    /// break shows only what the problem being gone shows, not that what the program gives instead is right.
    /// </summary>
    public static readonly FixStage[] BehaviourStages =
        [FixStage.ExistingTests, FixStage.GeneratedTests, FixStage.ContractsHold, FixStage.ExpectedOutput];

    /// <summary>The stages whose failure shows a change is not the fix - all but what it brings and what it prints.</summary>
    public static readonly FixStage[] Rejecting =
    [
        FixStage.PatchApplies, FixStage.Parses, FixStage.Compiles, FixStage.FindingGone, FixStage.ExistingTests, FixStage.GeneratedTests,
        FixStage.CounterexampleReplayed, FixStage.ContractsHold,
    ];

    /// <summary>The status as a report says it.</summary>
    public string StatusSaid => Said(Status);

    public static string Said(FixStatus status) => status switch
    {
        FixStatus.VerifiedAgainstAvailableRequirements => "Verified against the available requirements",
        FixStatus.Validated => "Validated against the available checks",
        FixStatus.Inconclusive => "Inconclusive",
        FixStatus.Suggested => "Suggested",
        _ => "Rejected",
    };
}

/// <summary>Working out a candidate's status from its stages, and putting candidates in order by their evidence.</summary>
public static class CandidateRanking
{
    /// <summary>
    /// A candidate's status, and why, from what its stages came to: rejected by a stage that shows it is not the fix; verified
    /// when the problem is no longer found and a check of what the program should do passed, with nothing failed or left
    /// unsettled; validated when the problem is no longer found and it builds or reads; inconclusive when the run that would
    /// settle that could not; otherwise suggested. A change that only stops the failure, or one for a failure a run given every
    /// value it was worked out for did not show, is never more than suggested; nor is one after which the program printed
    /// something other than what it should.
    /// </summary>
    public static (FixStatus Status, string Because) StatusOf(RepairCandidate candidate, FixVerificationRecord record, bool contested)
    {
        if (record.Stages.FirstOrDefault(stage => FixEvidence.Rejecting.Contains(stage.Stage) && stage.Status == VerificationStatus.Failed) is { } failed)
            return (FixStatus.Rejected, $"{FixVerificationRecord.Named(failed.Stage)}: {failed.Detail}");

        var gone = record.StatusOf(FixStage.FindingGone);
        var behaviour = FixEvidence.BehaviourStages.Where(stage => record.StatusOf(stage) == VerificationStatus.Passed).ToList();

        if (candidate.OnlyStopsTheFailure)
            return (FixStatus.Suggested, "the change only stops the failure: what should happen instead is yours to decide");
        if (contested)
            return (FixStatus.Suggested, "the code as it is went to its end too, given the values it was worked out to fail with");
        if (record.StatusOf(FixStage.ExpectedOutput) == VerificationStatus.Failed)
            return (FixStatus.Suggested, $"a copy with it did not print what you said it should: {record.OutcomeOf(FixStage.ExpectedOutput)!.Detail}");

        if (gone == VerificationStatus.Passed && behaviour.Count > 0 && !record.AnyFailed && !record.AnyInconclusive)
            return (FixStatus.VerifiedAgainstAvailableRequirements,
                "the problem is no longer found, and every check that applied passed - " +
                string.Join(", ", behaviour.Select(stage => FixVerificationRecord.Named(stage).ToLowerInvariant())) + " among them");

        if (gone == VerificationStatus.Passed && record.OutcomeOf(FixStage.Compiles) is { Status: VerificationStatus.Inconclusive })
            return (FixStatus.Inconclusive, "the error is gone from a copy with it, but the copy has other errors to put right before it can be built and run");

        if (gone == VerificationStatus.Passed && (record.StatusOf(FixStage.Compiles) == VerificationStatus.Passed ||
                                                  record.StatusOf(FixStage.Parses) == VerificationStatus.Passed))
        {
            var unsettled = record.Stages.Where(stage => stage.Status is VerificationStatus.Failed or VerificationStatus.Inconclusive).ToList();
            return (FixStatus.Validated, behaviour.Count == 0
                ? "it builds or reads and the problem is no longer found, but nothing checked what the program should do"
                : "it builds or reads and the problem is no longer found, but not every check passed: " +
                  string.Join("; ", unsettled.Select(stage => $"{FixVerificationRecord.Named(stage.Stage).ToLowerInvariant()} - {stage.Detail}")));
        }

        if (gone == VerificationStatus.Inconclusive)
            return (FixStatus.Inconclusive, $"whether the problem is gone could not be settled: {record.OutcomeOf(FixStage.FindingGone)!.Detail}");

        return (FixStatus.Suggested, record.Ran.Any(stage => stage.Stage != FixStage.PatchApplies)
            ? "what was checked does not show the problem gone"
            : "the change was not tried");
    }

    /// <summary>
    /// The candidates in order, the best first: by status; then by how many checks of what the program should do passed; then
    /// by how few problems they bring; then by how this rule's fixes did before, where it has a record; and only then by how
    /// small they are, in lines and in files - stronger evidence comes before a shorter change.
    /// </summary>
    public static IReadOnlyList<FixEvidence> Ordered(IEnumerable<FixEvidence> candidates) =>
    [
        .. candidates
            .OrderBy(evidence => evidence.Status)
            .ThenByDescending(evidence => evidence.BehaviourChecksPassed)
            .ThenBy(evidence => evidence.NewProblems)
            .ThenByDescending(evidence => evidence.RuleHistory?.ShareThatWorked ?? -1)
            .ThenBy(evidence => evidence.Candidate.LinesChanged)
            .ThenBy(evidence => evidence.Candidate.FilesChanged)
            .ThenBy(evidence => evidence.Candidate.Generator)
            .ThenBy(evidence => evidence.Candidate.CandidateId, StringComparer.Ordinal),
    ];
}
