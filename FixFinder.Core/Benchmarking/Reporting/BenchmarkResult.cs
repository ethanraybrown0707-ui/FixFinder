using System.Text.Json;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Benchmarking.GroundTruth;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Benchmarking.Reporting;

/// <summary>One finding of a benchmark run, as the results keep it: where, which check, and the fix it came with.</summary>
/// <param name="Id">Its place in the run - the entry and its number there - so results can name it.</param>
/// <param name="FixStatus">How its best fix was checked - VerifiedAgainstAvailableRequirements to Rejected - or null when none was worked out.</param>
public sealed record BenchmarkFinding(string Id, string File, int? Line, string Rule, string Title, string Severity, string Confidence, string? FixStatus, bool FixOffered);

/// <summary>One recommended action of a run, with the findings it groups.</summary>
public sealed record BenchmarkAction(string File, string Title, IReadOnlyList<string> FindingIds);

/// <summary>One program of the dataset as it was checked: its size, how long it took, how far the analyses reached, and what they could not do.</summary>
/// <param name="CouldNotCheck">Why it could not be checked at all, when it could not.</param>
public sealed record EntryResult(string File, int Lines, long Bytes, double Seconds, int Findings, AnalysisReach? Reach,
    IReadOnlyList<string> Coverage, IReadOnlyList<string> NotCovered, IReadOnlyList<string> Notes, string? CouldNotCheck);

/// <summary>The computer and the Axiom a run was made on, so two runs can be told apart.</summary>
public sealed record BenchmarkEnvironment(string Axiom, string Runtime, string OperatingSystem, int Processors, string? Processor, long MemoryBytes,
    IReadOnlyList<string> Toolchains, DateTime StartedUtc, CheckDepth Depth, LargeFileBudget Budget);

/// <summary>How a finding was paired with a known mistake.</summary>
public enum MatchStage
{
    /// <summary>On the mistake's own line, by a check that counts as finding its kind.</summary>
    Exact,

    /// <summary>Within the line tolerance, by a check that counts as finding its kind.</summary>
    Nearby,

    /// <summary>At the place, within the tolerance, by a check that does not count as finding its kind: the place found, the kind not.</summary>
    PlaceOnly,
}

/// <summary>A known mistake and the finding paired with it.</summary>
public sealed record DefectMatch(string DefectId, string Defect, string File, int Line, string FindingId, string Rule, int FindingLine, MatchStage Stage,
    string Severity, TruthClass Class, string Category);

/// <summary>What a finding no known mistake explains is taken as.</summary>
public enum UnmatchedVerdict
{
    /// <summary>Nobody has decided: it may be a false positive, or a real mistake the dataset does not list.</summary>
    NeedsReview,

    /// <summary>Nothing is wrong there: a person reviewed it, or the program is known to be correct.</summary>
    FalsePositive,

    /// <summary>A person reviewed it, and something is wrong there that the dataset does not list.</summary>
    RealButNotInTheKey,

    /// <summary>Another finding of the same kind about a known mistake already paired.</summary>
    Duplicate,
}

public sealed record UnmatchedFinding(BenchmarkFinding Finding, UnmatchedVerdict Verdict, string Why);

/// <summary>How one group of the known mistakes - a severity, a kind, a class - was found.</summary>
public sealed record GroupScore(string Group, int Expected, int Found, int PlaceOnly, int Missed)
{
    public double? Recall => Expected == 0 ? null : (double)Found / Expected;
}

/// <summary>
/// The detection numbers of a run. Precision is given twice: over the findings a person or the dataset has decided on, and
/// as low as it could be - every finding still needing review counted as wrong - since an undecided finding is not known
/// to be a false positive.
/// </summary>
public sealed record BenchmarkScore(
    int Expected, int Found, int PlaceOnly, int Missed, int Duplicates, int ValidatedFalsePositives, int RealButNotInTheKey, int NeedsReview,
    double? StrictRecall, double? PlaceRecall, double? ValidatedPrecision, double? LeastPrecision, double? F1, double? LeastF1,
    double? ExactLineShare, double? MeanLineDistance, double? CategoryAccuracy,
    IReadOnlyList<GroupScore> BySeverity, IReadOnlyList<GroupScore> ByDefect, IReadOnlyList<GroupScore> ByClass, IReadOnlyList<GroupScore> ByCategory);

/// <summary>A found mistake's fix applied in a copy and the copy checked again: whether the finding went, and what new ones came.</summary>
public sealed record FixRecheck(string DefectId, string Rule, int Line, bool Applied, bool FindingGone, int NewFindings, string Said);

/// <summary>
/// The fix numbers of a run, counted over the mistakes found, each apart: a fix offered, how each was checked, and - for
/// those applied and checked again - whether the finding went without bringing a new one.
/// </summary>
public sealed record FixScore(int Found, int FoundWithFix, int Verified, int Validated, int Inconclusive, int Suggested, int Rejected,
    IReadOnlyList<FixRecheck> Rechecks)
{
    public int RecheckedGoneCleanly => Rechecks.Count(recheck => recheck.Applied && recheck.FindingGone && recheck.NewFindings == 0);

    /// <summary>
    /// Fixes offered that the fix engine did not check: a check's own fix for a finding past the ones the engine works
    /// through - <see cref="Checking.CheckLimits.FixesFollowed"/> of a report - so none of the statuses counts it.
    /// </summary>
    public int NotChecked => FoundWithFix - Verified - Validated - Inconclusive - Suggested - Rejected;
}

/// <summary>
/// How the findings were grouped into recommended actions, measured apart from the findings: one action may rightly stand
/// for ten findings, so the actions are never counted as mistakes found.
/// </summary>
/// <param name="DefectsCovered">Known mistakes found whose finding is in some action.</param>
/// <param name="ActionsMixingKinds">Actions grouping findings paired with known mistakes of more than one kind.</param>
/// <param name="DefectsSplitAcrossActions">Kinds of known mistake whose found findings are spread over more than one action.</param>
public sealed record ActionScore(int Findings, int Actions, int DefectsCovered, int ActionsMixingKinds, int DefectsSplitAcrossActions);

/// <summary>What changed since the run compared with: the headline numbers both times, and the mistakes found or missed since.</summary>
public sealed record BenchmarkComparison(DateTime PreviousStartedUtc, string PreviousAxiom, double? RecallBefore, double? RecallNow,
    double? PrecisionBefore, double? PrecisionNow, int FalsePositivesBefore, int FalsePositivesNow, double SecondsBefore, double SecondsNow,
    long PeakBefore, long PeakNow, IReadOnlyList<string> NewlyFound, IReadOnlyList<string> NewlyMissed, int NeedsReviewBefore, int NeedsReviewNow);

/// <summary>Whether a run met its gate, with each limit checked and what came of it.</summary>
public sealed record GateResult(bool Passed, IReadOnlyList<string> Failed, IReadOnlyList<string> Met);

/// <summary>
/// Everything one benchmark run measured, as written to its JSON file: what was run, on what, with what setup, and every
/// pairing, miss and unexplained finding behind its numbers - so each number can be checked by hand.
/// </summary>
public sealed record BenchmarkResult
{
    /// <summary>The version of this file's layout, so a later Axiom can tell an older result apart.</summary>
    public int Schema { get; init; } = 1;

    public required string DatasetId { get; init; }

    public required string Title { get; init; }

    public DatasetKind Kind { get; init; }

    /// <summary>The SHA-256 of the answer key as read, so a changed key is not compared as if it were the same.</summary>
    public string AnswerKeyHash { get; init; } = "";

    /// <summary>The SHA-256 of each program checked, as copied.</summary>
    public IReadOnlyDictionary<string, string> SourceHashes { get; init; } = new Dictionary<string, string>();

    /// <summary>What was done before checking: files renamed, mutants let go - setup, never counted as mistakes.</summary>
    public IReadOnlyList<string> Setup { get; init; } = [];

    public IReadOnlyList<string> KeyProblems { get; init; } = [];

    public KeyCheck KeyCheck { get; init; } = KeyCheck.NothingToCheck;

    public required BenchmarkEnvironment Environment { get; init; }

    public IReadOnlyList<EntryResult> Entries { get; init; } = [];

    public double Seconds { get; init; }

    /// <summary>The most memory Axiom's own process held while checking, sampled four times a second; the tools it ran are not in it.</summary>
    public long PeakWorkingSetBytes { get; init; }

    public required BenchmarkScore Score { get; init; }

    public IReadOnlyList<DefectMatch> Matches { get; init; } = [];

    public IReadOnlyList<ExpectedDefect> Missed { get; init; } = [];

    public IReadOnlyList<UnmatchedFinding> Unmatched { get; init; } = [];

    public required FixScore Fixes { get; init; }

    public required ActionScore Actions { get; init; }

    public IReadOnlyList<BenchmarkFinding> Findings { get; init; } = [];

    public BenchmarkComparison? Comparison { get; init; }

    public GateResult? Gate { get; init; }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, BenchmarkManifest.Json));
    }

    /// <summary>A result written before, or null when the file is not one.</summary>
    public static BenchmarkResult? Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<BenchmarkResult>(File.ReadAllText(path), BenchmarkManifest.Json);
        }
        catch (Exception resultFailure) when (resultFailure is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The numbers that changed since <paramref name="previous"/>, a run of the same dataset; null for another dataset or another answer key.</summary>
    public BenchmarkComparison? ComparedWith(BenchmarkResult previous)
    {
        if (previous.DatasetId != DatasetId || previous.AnswerKeyHash != AnswerKeyHash) return null;

        var foundBefore = previous.Matches.Where(match => match.Stage != MatchStage.PlaceOnly).Select(match => match.DefectId).ToHashSet();
        var foundNow = Matches.Where(match => match.Stage != MatchStage.PlaceOnly).Select(match => match.DefectId).ToHashSet();
        return new BenchmarkComparison(previous.Environment.StartedUtc, previous.Environment.Axiom, previous.Score.StrictRecall, Score.StrictRecall,
            previous.Score.ValidatedPrecision, Score.ValidatedPrecision, previous.Score.ValidatedFalsePositives, Score.ValidatedFalsePositives,
            previous.Seconds, Seconds, previous.PeakWorkingSetBytes, PeakWorkingSetBytes,
            [.. foundNow.Except(foundBefore).Order(StringComparer.Ordinal)], [.. foundBefore.Except(foundNow).Order(StringComparer.Ordinal)],
            previous.Score.NeedsReview, Score.NeedsReview);
    }

    /// <summary>Each limit of the gate checked against this run, and against the run compared with for the drop in recall.</summary>
    public GateResult Checked(BenchmarkGate gate)
    {
        var failed = new List<string>();
        var met = new List<string>();
        void Limit(bool kept, string said) => (kept ? met : failed).Add(said);

        if (gate.LeastStrictRecall is { } leastRecall)
            Limit((Score.StrictRecall ?? 0) >= leastRecall, $"recall {Percent(Score.StrictRecall)}, at least {Percent(leastRecall)} needed");
        if (gate.LeastValidatedPrecision is { } leastPrecision)
            Limit(Score.ValidatedPrecision is null || Score.ValidatedPrecision >= leastPrecision,
                $"precision over reviewed findings {Percent(Score.ValidatedPrecision)}, at least {Percent(leastPrecision)} needed");
        if (gate.MostValidatedFalsePositives is { } mostFalse)
            Limit(Score.ValidatedFalsePositives <= mostFalse, $"{Score.ValidatedFalsePositives} false positives, at most {mostFalse} allowed");
        if (gate.MostSeconds is { } mostSeconds)
            Limit(Seconds <= mostSeconds, $"{Seconds:0.#} seconds, at most {mostSeconds:0.#} allowed");
        if (gate.MostRecallDrop is { } mostDrop && Comparison is { RecallBefore: { } before })
            Limit((Score.StrictRecall ?? 0) >= before - mostDrop - 1e-9,
                $"recall {Percent(Score.StrictRecall)} against {Percent(before)} before, a fall of at most {Percent(mostDrop)} allowed" +
                (Comparison.NewlyMissed.Count > 0 ? $"; missed now: {string.Join(", ", Comparison.NewlyMissed.Take(10))}" : ""));
        return new GateResult(failed.Count == 0, failed, met);
    }

    /// <summary>A share as a percentage, "62.5%", or "not measured" when there was nothing to divide.</summary>
    public static string Percent(double? share) => share is { } value ? $"{value * 100:0.#}%" : "not measured";
}
