using FixFinder.Core.PreciseFixes.Intake;
using FixFinder.Core.PreciseFixes.Ranking;
using FixFinder.Core.PreciseFixes.Verification;

namespace FixFinder.Core.PreciseFixes.Evidence;

/// <summary>
/// Why each fix was proposed and what was done to check it, for one finding: what found the problem, the code that was looked
/// at, the rules of the catalogue it was given and which applied, how many candidates there were, and for each the stages it
/// went through - so every claim the report makes about a fix can be checked against what was actually run.
/// </summary>
/// <param name="RulesConsulted">The fix engine's rules looked up for the finding, each with whether it applied.</param>
/// <param name="ChangesTriedAgainstInputs">How many small changes were tried against the values that broke the code, and kept or not.</param>
public sealed record FixEvidenceRecord(
    string FindingId, string StableId, FindingSource Source, string Examined, IReadOnlyList<(string RuleId, bool Applied)> RulesConsulted,
    int ChangesTriedAgainstInputs)
{
    /// <summary>What found the problem, as the report says it.</summary>
    public string SourceSaid => Source switch
    {
        FindingSource.CompilerError => "the compiler, or the language's own reading of the code",
        FindingSource.RuntimeError => "a run of the program",
        FindingSource.LogicCheck => "a logic check of the code",
        FindingSource.StaticAnalysis => "an analysis following the values through the code",
        FindingSource.Counterexample => "an analysis that worked out values that break the code",
        FindingSource.Contract => "a contract or type hint the code states",
        FindingSource.FailedTest => "the program's own tests",
        FindingSource.Algorithm => "calling a recognised algorithm on Axiom's own lists",
        FindingSource.Frontend => "a check of a page, a stylesheet or an app's components",
        FindingSource.Performance => "a check of how much work the code does",
        _ => "another of Axiom's checks",
    };

    /// <summary>The lines in plain words, one per fact, in the order a reader checks them.</summary>
    public IReadOnlyList<string> Lines(IReadOnlyList<FixEvidence> candidates)
    {
        var lines = new List<string>
        {
            $"Found by {SourceSaid}.",
            $"Looked at {Examined}.",
        };

        if (RulesConsulted.Count > 0)
            lines.Add("Fix-engine rules for it: " + string.Join(", ", RulesConsulted.Select(rule => $"{rule.RuleId} ({(rule.Applied ? "applied" : "did not apply")})")) + ".");
        if (ChangesTriedAgainstInputs > 0)
            lines.Add($"{ChangesTriedAgainstInputs} small {(ChangesTriedAgainstInputs == 1 ? "change was" : "changes were")} tried against the values that broke the line.");

        lines.Add(candidates.Count == 1 ? "1 fix was considered." : $"{candidates.Count} fixes were considered.");
        foreach (var candidate in candidates)
        {
            var ran = candidate.Verification.Ran.ToList();
            lines.Add($"{candidate.Candidate.Title}: {candidate.StatusSaid.ToLowerInvariant()}, proposed by {candidate.Candidate.GeneratorSaid}" +
                      (ran.Count == 0 ? ", and not checked." : $"; {string.Join(", ", ran.Select(stage => $"{FixVerificationRecord.Named(stage.Stage).ToLowerInvariant()} {FixVerificationRecord.Said(stage.Status)}"))}."));
        }

        return lines;
    }
}
