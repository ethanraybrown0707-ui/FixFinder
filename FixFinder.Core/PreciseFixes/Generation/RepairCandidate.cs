using System.Security.Cryptography;
using System.Text;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Transformations;

namespace FixFinder.Core.PreciseFixes.Generation;

/// <summary>Which way of working out fixes proposed a candidate.</summary>
public enum CandidateGenerator
{
    /// <summary>One of Axiom's rules for a mistake it knows, worked out from the error or the code.</summary>
    PredefinedRule,

    /// <summary>The language or its compiler suggested it: Python's "Did you mean", gcc's fix-it.</summary>
    CompilerSuggestion,

    /// <summary>A rule of the fix engine's own, worked out from what the analyses know of the code's types and values.</summary>
    SemanticRule,

    /// <summary>Found by trying small changes in a copy of the program until it printed what it should, or its tests passed.</summary>
    CandidateSearch,

    /// <summary>A small change kept because the inputs the analyses worked out to break the code no longer break it.</summary>
    ConstraintGuided,

    /// <summary>The same change carried to every file of the program that needs it.</summary>
    MultiFile,
}

/// <summary>
/// One possible fix for a finding: the changes it makes - one line-based change to each file it touches - what proposed it,
/// what it says, and what has to be true for it to be the right fix. Nothing here writes to the program's files.
/// </summary>
/// <param name="Assumptions">What has to be true for the fix to be right that Axiom cannot check - each said for the reader.</param>
public sealed record RepairCandidate(
    string RuleId, CandidateGenerator Generator, IReadOnlyList<LocalFix> Changes, string Title, string Explanation, IReadOnlyList<string> Assumptions)
{
    /// <summary>A short id for the candidate, the same for the same changes: a SHA-256 of each file, line and the lines it writes.</summary>
    public string CandidateId => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n\n", Changes.Select(change =>
        $"{Path.GetFullPath(change.File).ToUpperInvariant()}|{change.StartLine}|{change.RemoveCount}|{string.Join("\n", change.NewLines)}")))))[..12];

    /// <summary>Whether the fix only stops the failure - skips the value that made it - rather than putting right what made it.</summary>
    public bool OnlyStopsTheFailure { get; init; }

    /// <summary>Where the fix came from, as the report says it.</summary>
    public FixOrigin? CameFrom { get; init; }

    /// <summary>The fix as exact changes, made by its language's adapter; null until it is made, or when it could not be.</summary>
    public SourcePatch? Patch { get; init; }

    /// <summary>Why the adapter could not make it exact, when it could not.</summary>
    public string? NotMadeExact { get; init; }

    /// <summary>The change to the finding's own file - the first - which is the one the report shows.</summary>
    public LocalFix Main => Changes[0];

    /// <summary>How many lines the fix takes out and puts in, over every file.</summary>
    public int LinesChanged => Changes.Sum(change => Math.Max(change.RemoveCount, change.NewLines.Count));

    /// <summary>How many files it changes.</summary>
    public int FilesChanged => Changes.Select(change => change.File).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <summary>What proposed it, said for a report: "Axiom's own rule", "the language's own suggestion".</summary>
    public string GeneratorSaid => Generator switch
    {
        CandidateGenerator.PredefinedRule => "one of Axiom's rules",
        CandidateGenerator.CompilerSuggestion => "the language's own suggestion",
        CandidateGenerator.SemanticRule => "a fix-engine rule reading the code's types and values",
        CandidateGenerator.CandidateSearch => "trying changes in a copy until one worked",
        CandidateGenerator.ConstraintGuided => "trying changes against the inputs worked out to break it",
        _ => "the same change carried to the program's other files",
    };

    /// <summary>A candidate for a finding's own fix, with what proposed it read from where it came from.</summary>
    public static RepairCandidate Of(LocalFix fix, FixOrigin? cameFrom, IReadOnlyList<string> assumptions) => new(
        fix.RuleId, GeneratorOf(fix, cameFrom), [fix], fix.Title, fix.Explanation, assumptions)
    {
        OnlyStopsTheFailure = fix.OnlyStopsTheFailure,
        CameFrom = cameFrom,
    };

    /// <summary>
    /// What proposed a fix Axiom already had: the language's own suggestion when it came from one or from a compiler's fix-it;
    /// a search when it was found by trying changes - the search's own rule ids; otherwise one of Axiom's rules.
    /// </summary>
    public static CandidateGenerator GeneratorOf(LocalFix fix, FixOrigin? cameFrom) =>
        cameFrom is { IsTheLanguagesOwn: true } || fix.RuleId == "c-compiler-fix-it" ? CandidateGenerator.CompilerSuggestion
        : fix.RuleId == SearchRuleId ? CandidateGenerator.CandidateSearch
        : CandidateGenerator.PredefinedRule;

    /// <summary>
    /// The rule id every change a search finds is given - by the search against what the program should print, by the one
    /// that runs its tests, and by the one that lets its own assert hold: one small edit, or the branches put in another order.
    /// </summary>
    public const string SearchRuleId = "logic-edit";
}
