using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Rules;

namespace FixFinder.Core.PreciseFixes.Generation;

/// <summary>
/// The candidates for one finding, from each way of working them out that applies: the finding's own fix - one of Axiom's
/// rules, the language's own suggestion, or one a search found - the fix engine's rules for what the analyses found, the
/// own fix carried to the program's other files, and, for code a run broke with values the analyses worked out, the small
/// changes to its line that a run with those values is then asked to settle.
/// </summary>
public static class CandidateGeneration
{
    /// <summary>The most candidates kept for one finding, the finding's own first.</summary>
    public const int MostCandidates = 4;

    /// <summary>The most small changes to the finding's line tried against the values that broke it.</summary>
    public const int MostChangesTriedAgainstInputs = 6;

    /// <summary>The rule id the changes tried against the values that broke the code are given.</summary>
    public const string CounterexampleSearchRuleId = "precise-counterexample-search";

    /// <summary>
    /// The candidates for the finding of <paramref name="context"/> that need nothing run to be worked out, its own fix first,
    /// then the fix engine's rules', then its own carried to the other files; the same change only once.
    /// </summary>
    public static IReadOnlyList<RepairCandidate> For(FixContext context)
    {
        var candidates = new List<RepairCandidate>();
        if (context.Finding.Fix is { } fix && context.Finding.InNotebook is null)
        {
            var own = RepairCandidate.Of(fix, context.Finding.CameFrom, AssumptionsOf(context, fix));
            candidates.Add(own);
            if (MultiFileRename.From(own, context) is { } everywhere) candidates.Add(everywhere);
        }

        foreach (var rule in FixRuleRegistry.RulesFor(context.Request))
        {
            if (!rule.IsApplicable(context)) continue;
            candidates.AddRange(rule.Generate(context));
        }

        return [.. candidates.DistinctBy(candidate => candidate.CandidateId).Take(MostCandidates)];
    }

    /// <summary>
    /// The small changes to the finding's line - a comparison turned round, one added or taken away, the other operator -
    /// each a candidate for a run with the values that broke the line to settle; none for a line Axiom has no change for.
    /// </summary>
    /// <remarks>
    /// For a division by zero, a change that stops dividing there - `/` made `*` - is not one of them: it cannot divide by
    /// zero whatever the values, so the run it passes shows nothing, and it works out something else for every value,
    /// those that never failed too. One that still divides - `/` made `//` - is tried as any other.
    /// </remarks>
    public static IReadOnlyList<RepairCandidate> ChangesToTryAgainstInputs(FixContext context)
    {
        if (context.Request.Line is not { } line) return [];
        var dividingByZero = DividesByZero(context.Finding);
        return
        [
            .. Mutations.For(context.Source, line)
                .Where(mutation => !(dividingByZero && IsDivision(mutation.From) && !IsDivision(mutation.To)))
                .Take(MostChangesTriedAgainstInputs)
                .Select(mutation =>
                {
                    var title = mutation.To.Trim().Length == 0
                        ? $"Take out `{mutation.From.Trim()}` on line {line}"
                        : $"Change `{mutation.From.Trim()}` to `{mutation.To.Trim()}` on line {line}";
                    var explanation = $"With this change, the calls that broke line {line} in this check were made again and ended without the error.";
                    return new RepairCandidate(CounterexampleSearchRuleId, CandidateGenerator.ConstraintGuided,
                        [LocalFix.ReplaceLine(CounterexampleSearchRuleId, title, explanation, context.Source.Path, line, mutation.NewText)], title, explanation,
                        ["The calls that broke the line are the ones that matter: other values were not tried with the change."]);
                }),
        ];
    }

    /// <summary>Whether the finding is a division by zero: found by the analyses, or the error a run of the program stopped with.</summary>
    private static bool DividesByZero(Finding finding) =>
        finding.RuleId == "analysis-division-by-zero" ||
        finding.Error?.ExceptionType is { } raised && (raised.EndsWith("ZeroDivisionError", StringComparison.Ordinal) ||
                                                       raised.EndsWith("DivideByZeroException", StringComparison.Ordinal) ||
                                                       raised.EndsWith("ArithmeticException", StringComparison.Ordinal));

    /// <summary>Whether an operator divides: /, //, % and the same as assignments.</summary>
    private static bool IsDivision(string operation) => operation.Trim() is "/" or "//" or "%" or "/=" or "//=" or "%=";

    /// <summary>What has to be true for the finding's own fix to be right that Axiom cannot check, said for the reader.</summary>
    private static IReadOnlyList<string> AssumptionsOf(FixContext context, LocalFix fix)
    {
        var assumptions = new List<string>();
        if (fix.OnlyStopsTheFailure) assumptions.Add("It stops the failure, and leaves what made it as it is: what should happen instead is yours to decide.");
        if (context.Finding.Contested is { } contested) assumptions.Add($"A run disagreed with the finding: {contested.TrimEnd('.')}.");
        return assumptions;
    }
}
