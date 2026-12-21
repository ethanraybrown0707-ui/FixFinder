using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;

namespace FixFinder.Core.PreciseFixes.Rules.Concurrency;

/// <summary>
/// For a wait that can wake before what it waits for is true - `if (!ready) wait();` - the `if` around it made `while`, so the
/// condition is tested again each time the wait wakes, as Java's documentation for Object.wait says a wait should always be.
/// </summary>
/// <remarks>
/// Only a wait that is the whole of an `if` with no `else`, so the condition that `if` tests is the one the wait is for; a
/// wait with no `if` around it is left alone, as the condition it should wait in is not written anywhere to use.
/// </remarks>
public sealed class WaitInLoopRule : IPreciseFixRule
{
    public string Id => "precise-wait-in-loop";

    public FixRuleMetadata Metadata { get; } = new(
        "precise-wait-in-loop", FixRuleCategory.Concurrency, FixRuleTrigger.Analysis,
        new HashSet<string>(StringComparer.Ordinal) { "Java", "C#", "Python" },
        new HashSet<string>(StringComparer.Ordinal) { "analysis-wait-not-in-loop" },
        new HashSet<string>(StringComparer.Ordinal) { "if" },
        RequiresSemanticModel: true, SupportsBatchApplication: true,
        "a copy with the change must read and build, and the problem must no longer be found");

    public bool IsApplicable(FixContext context) => Change(context) is not null;

    public IEnumerable<RepairCandidate> Generate(FixContext context)
    {
        if (Change(context) is not { } found || context.Request.Line is not { } line) yield break;

        var (ifLine, newText, condition) = found;
        var title = $"Wait in a `while` on line {ifLine}, instead of an `if`";
        var explanation = $"A wait can wake before `{condition}` changes. With `while`, `{condition}` is tested again each time the wait on line {line} wakes, and it waits again while it still holds.";
        var assumptions = new[] { $"`{condition}` is what the wait is for: the `if` on line {ifLine} tests it, and nothing else after the wait expects it to have been tested only once." };

        var change = LocalFix.ReplaceLine(Id, title, explanation, context.Source.Path, ifLine, newText);
        yield return new RepairCandidate(Id, CandidateGenerator.SemanticRule, [change], title, explanation, assumptions) { CameFrom = FixOrigin.OwnRule(Id) };
    }

    /// <summary>The `if` line with `if` made `while`, its line, and its condition as written; null when the wait is not the whole of such an `if`.</summary>
    private static (int Line, string NewText, string Condition)? Change(FixContext context)
    {
        if (context.Function is not { } function || context.Statement is not { } waiting) return null;

        var around = IrWalk.Statements(function.Body).OfType<If>()
            .Where(branch => branch.Else.Count == 0 && branch.Then.Count == 1 && ReferenceEquals(branch.Then[0], waiting))
            .LastOrDefault();
        if (around is null || context.Source.Line(around.Span.Line) is not { } text) return null;

        var keywordAt = around.Span.Column;
        if (keywordAt + 2 > text.Length || text.Substring(keywordAt, 2) != "if" ||
            keywordAt + 2 < text.Length && (char.IsLetterOrDigit(text[keywordAt + 2]) || text[keywordAt + 2] == '_')) return null;
        if (RuleText.Slice(text, around.Condition.Span, around.Span.Line) is not { } condition) return null;

        return (around.Span.Line, RuleText.Replaced(text, keywordAt, keywordAt + 2, "while"), condition);
    }
}
