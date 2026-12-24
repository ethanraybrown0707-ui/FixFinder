namespace FixFinder.Core.PreciseFixes.Verification;

/// <summary>The stages a fix can be taken through, in the order they come.</summary>
public enum FixStage
{
    /// <summary>Its exact changes still fit the file: each finds the code it expects, where it expects it or found again by the code round it.</summary>
    PatchApplies,

    /// <summary>The file still reads as its language with the change made - as well as it read before.</summary>
    Parses,

    /// <summary>A copy of the program with the change made builds.</summary>
    Compiles,

    /// <summary>What found the problem was asked again, of a copy with the change made, and no longer finds it.</summary>
    FindingGone,

    /// <summary>The program's own tests were run on a copy with the change, beside a copy without it.</summary>
    ExistingTests,

    /// <summary>A test Axiom made of its own - a sort or search it recognised, called on lists of its own - was run on a copy with the change.</summary>
    GeneratedTests,

    /// <summary>The inputs the analyses worked out to make it fail were run against a copy with the change.</summary>
    CounterexampleReplayed,

    /// <summary>The contracts and asserts of the code it changes were proven again with the change made.</summary>
    ContractsHold,

    /// <summary>The code-reading checks found nothing new in the file with the change made.</summary>
    NoNewFindings,

    /// <summary>A copy with the change printed what the person said the program should print.</summary>
    ExpectedOutput,
}

/// <summary>What one stage came to. Not run is the absence of a stage, not a result of one.</summary>
public enum VerificationStatus
{
    Passed,
    Failed,

    /// <summary>Run, and its answer cannot be trusted either way: a run stopped for time, a proof that reached a limit.</summary>
    Inconclusive,

    /// <summary>Not run, and nothing follows from that: there was nothing to run it with, or nothing for it to check.</summary>
    NotRun,
}

/// <summary>One stage, what it came to, and what was done, in words the claim can be checked against.</summary>
public sealed record StageOutcome(FixStage Stage, VerificationStatus Status, string Detail);

/// <summary>
/// Every stage a fix was taken through and what each came to - which stages ran is said as well as how they went, so a fix
/// that only built is never mistaken for one whose behaviour was checked.
/// </summary>
public sealed record FixVerificationRecord(IReadOnlyList<StageOutcome> Stages)
{
    public static readonly FixVerificationRecord Empty = new([]);

    public VerificationStatus StatusOf(FixStage stage) => Stages.FirstOrDefault(outcome => outcome.Stage == stage)?.Status ?? VerificationStatus.NotRun;

    public StageOutcome? OutcomeOf(FixStage stage) => Stages.FirstOrDefault(outcome => outcome.Stage == stage);

    public IEnumerable<StageOutcome> Ran => Stages.Where(outcome => outcome.Status != VerificationStatus.NotRun);

    public IEnumerable<StageOutcome> FailedStages => Stages.Where(outcome => outcome.Status == VerificationStatus.Failed);

    public bool AnyFailed => Stages.Any(outcome => outcome.Status == VerificationStatus.Failed);

    public bool AnyInconclusive => Stages.Any(outcome => outcome.Status == VerificationStatus.Inconclusive);

    /// <summary>The record with one stage's outcome, in place of any it had for that stage, the stages kept in their order.</summary>
    public FixVerificationRecord With(FixStage stage, VerificationStatus status, string detail) =>
        new([.. Stages.Where(outcome => outcome.Stage != stage).Append(new StageOutcome(stage, status, detail)).OrderBy(outcome => outcome.Stage)]);

    /// <summary>The stage as a report heads it: "Patch applies", "Existing tests".</summary>
    public static string Named(FixStage stage) => stage switch
    {
        FixStage.PatchApplies => "Patch applies",
        FixStage.Parses => "Reads as its language",
        FixStage.Compiles => "Builds",
        FixStage.FindingGone => "Problem no longer found",
        FixStage.ExistingTests => "Program's own tests",
        FixStage.GeneratedTests => "Axiom's own tests",
        FixStage.CounterexampleReplayed => "Breaking inputs run again",
        FixStage.ContractsHold => "Contracts and asserts",
        FixStage.NoNewFindings => "Nothing new found",
        _ => "Prints what it should",
    };

    /// <summary>The mark a status is shown with: ✓ passed, ✗ failed, ? inconclusive, – not run.</summary>
    public static string Mark(VerificationStatus status) => status switch
    {
        VerificationStatus.Passed => "✓",
        VerificationStatus.Failed => "✗",
        VerificationStatus.Inconclusive => "?",
        _ => "–",
    };

    /// <summary>The status as a word: passed, failed, inconclusive, not run.</summary>
    public static string Said(VerificationStatus status) => status switch
    {
        VerificationStatus.Passed => "passed",
        VerificationStatus.Failed => "failed",
        VerificationStatus.Inconclusive => "inconclusive",
        _ => "not run",
    };
}
