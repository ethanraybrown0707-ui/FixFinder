using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;

namespace FixFinder.Core.PreciseFixes.Rules.Variables;

/// <summary>
/// For a total a loop gives a new value each time round without using the one it had - `total = price` where
/// `total += price` was meant - the `=` made `+=`, as the finding itself says: "if each time round was meant to add to it,
/// `total += price` keeps every one".
/// </summary>
/// <remarks>
/// Only the assignment on the finding's line whose target is the total the finding names, with the `=` found once between
/// the target and the value, exactly where the program's reading says they are. Every language here writes `+=`.
/// </remarks>
public sealed partial class TotalAddedRule : IPreciseFixRule
{
    public string Id => "precise-total-added";

    public FixRuleMetadata Metadata { get; } = new(
        "precise-total-added", FixRuleCategory.Variables, FixRuleTrigger.Analysis,
        new HashSet<string>(StringComparer.Ordinal) { "Python", "Java", "C#", "C", "C++", "JavaScript", "TypeScript", "Go", "Dart", "Rust", "Ruby" },
        new HashSet<string>(StringComparer.Ordinal) { "analysis-total-replaced-each-time" },
        new HashSet<string>(StringComparer.Ordinal) { "assignment" },
        RequiresSemanticModel: true, SupportsBatchApplication: true,
        "a copy with the change must read and build, and the problem must no longer be found");

    /// <summary>The finding's own advice: "`total += price` keeps every one".</summary>
    [GeneratedRegex(@"`(?<total>[^`]+) \+= (?<value>[^`]+)` keeps every one")]
    private static partial Regex FindingsAdvice();

    public bool IsApplicable(FixContext context) => Change(context) is not null;

    public IEnumerable<RepairCandidate> Generate(FixContext context)
    {
        if (Change(context) is not { } found || context.Request.Line is not { } line) yield break;

        var (newText, total, value) = found;
        var title = $"Add `{value}` to `{total}` on line {line}, instead of replacing it";
        var explanation = $"Each time round the loop, line {line} gives `{total}` the value `{value}` and loses what it held. With `+=` each time round adds to it.";
        var assumptions = new[] { $"`{total}` is meant to hold every time round's `{value}` added together, and not only the last one." };

        var change = LocalFix.ReplaceLine(Id, title, explanation, context.Source.Path, line, newText);
        yield return new RepairCandidate(Id, CandidateGenerator.SemanticRule, [change], title, explanation, assumptions) { CameFrom = FixOrigin.OwnRule(Id) };
    }

    /// <summary>The line with the assignment's `=` made `+=`, the total and the value; null when the line is not the one the finding names.</summary>
    private static (string NewText, string Total, string Value)? Change(FixContext context)
    {
        if (context.Statement is not Assign { Compound: null } assign || context.Request.Line is not { } line || context.Source.Line(line) is not { } text) return null;
        if (FindingsAdvice().Match(context.Finding.Found ?? context.Finding.Explanation) is not { Success: true } advice) return null;

        var total = advice.Groups["total"].Value;
        if (RuleText.Slice(text, assign.Target.Span, line) is not { } target || target != total) return null;
        if (RuleText.Slice(text, assign.Value.Span, line) is not { } value) return null;
        if (RuleText.OnlyPlaceOf(text, "=", assign.Target.Span.EndColumn, assign.Value.Span.Column) is not { } equals) return null;

        return (RuleText.Replaced(text, equals, equals + 1, "+="), total, value);
    }
}
