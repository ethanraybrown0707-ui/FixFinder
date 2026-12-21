using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;

namespace FixFinder.Core.PreciseFixes.Rules.Objects;

/// <summary>
/// For a value the analyses found can be None, null or undefined where it is used - `user.name`, where `user` can still be
/// None - the use made only when the value is there, in the language's own way: `user?.name` in C#, JavaScript and TypeScript;
/// `(user.name if user is not None else None)` in Python and `(user != null ? user.getName() : null)` in Java; and a use that
/// is the whole statement - `user.close()` - made only when the value is there, `if user is not None: user.close()`.
/// </summary>
/// <remarks>
/// The change only stops the failure: what the code should do when the value is not there is the program writer's to decide,
/// and that is said as its assumption. A value that is always None there is another mistake - the wrong value is used - and is
/// not given this change; nor is a use that is given a value, `user.name = "x"`, which a guard cannot be put round.
/// </remarks>
public sealed partial class NullGuardRule : IPreciseFixRule
{
    public string Id => "precise-null-guard";

    public FixRuleMetadata Metadata { get; } = new(
        "precise-null-guard", FixRuleCategory.Objects, FixRuleTrigger.Analysis,
        new HashSet<string>(StringComparer.Ordinal) { "Python", "Java", "C#", "JavaScript", "TypeScript" },
        new HashSet<string>(StringComparer.Ordinal) { "analysis-null-used" },
        new HashSet<string>(StringComparer.Ordinal) { "member", "call", "index" },
        RequiresSemanticModel: true, SupportsBatchApplication: true,
        "a copy with the change must read and build; the change only stops the failure, so it is never more than suggested");

    /// <summary>The finding naming a value that can be missing: "`user` can be None here", or "`user` is null when ...".</summary>
    [GeneratedRegex(@"`(?<value>[^`]+)` (?:can be (?<none>None|null|undefined|null or undefined|nil) here|is (?<none2>None|null|undefined|nil) when )")]
    private static partial Regex MayBeMissing();

    public bool IsApplicable(FixContext context) => Change(context) is not null;

    public IEnumerable<RepairCandidate> Generate(FixContext context)
    {
        if (Change(context) is not { } found || context.Request.Line is not { } line) yield break;

        var (newText, value, none, use) = found;
        var title = $"Use `{use}` on line {line} only when `{value}` is not {none}";
        var explanation = $"`{value}` can be {none} on line {line}, and `{use}` then fails. With the change it is used only when `{value}` is there.";
        var assumptions = new[]
        {
            $"Leaving the step out, or giving {none}, is what should happen when `{value}` is {none}. Axiom cannot know what you want then: " +
            $"making sure `{value}` is never {none} by this line may be what is meant.",
        };

        var change = LocalFix.ReplaceLine(Id, title, explanation, context.Source.Path, line, newText) with { OnlyStopsTheFailure = true };
        yield return new RepairCandidate(Id, CandidateGenerator.SemanticRule, [change], title, explanation, assumptions)
        {
            OnlyStopsTheFailure = true,
            CameFrom = FixOrigin.OwnRule(Id),
        };
    }

    /// <summary>The line with the use guarded, the value, how the language says it is missing, and the use; null when the use is not there to guard.</summary>
    private static (string NewText, string Value, string None, string Use)? Change(FixContext context)
    {
        if (context.Statement is not { } statement || context.Request.Line is not { } line || context.Source.Line(line) is not { } text) return null;
        var said = context.Finding.Found ?? context.Finding.Explanation;
        if (said.Contains("always", StringComparison.Ordinal) || MayBeMissing().Match(said) is not { Success: true } words) return null;

        var value = words.Groups["value"].Value;
        var none = words.Groups["none"].Success ? words.Groups["none"].Value : words.Groups["none2"].Value;
        var language = context.Request.Language;
        var assignedTo = statement is Assign assign ? IrWalk.Within(assign.Target).ToHashSet() : [];

        foreach (var use in IrWalk.Expressions(statement).SelectMany(IrWalk.Within))
        {
            // The use whose target is the value: a member, an item, or a method called on it.
            var target = use switch
            {
                Call { Callee: Member member } => member.Target,
                Member member => member.Target,
                ElementAccess item => item.Target,
                _ => null,
            };
            if (target is null || assignedTo.Contains(use) || RuleText.Slice(text, target.Span, line) != value) continue;
            if (use is Member && IrWalk.Expressions(statement).SelectMany(IrWalk.Within).Any(other => other is Call { Callee: var called } && ReferenceEquals(called, use))) continue;
            if (RuleText.Slice(text, use.Span, line) is not { } written || !RuleText.Balanced(written)) continue;

            var wholeStatement = statement is Evaluate evaluate && ReferenceEquals(evaluate.Value, use);
            var guarded = Guarded(text, line, statement, use, target, written, value, language, wholeStatement);
            if (guarded is not null) return (guarded, value, none, written);
        }

        return null;
    }

    /// <summary>The line with the use made only when the value is there, as the language writes it; null for a language or use it has no way for.</summary>
    private static string? Guarded(string text, int line, Stmt statement, Expr use, Expr target, string written, string value, string language, bool wholeStatement)
    {
        switch (language)
        {
            case "C#" or "JavaScript" or "TypeScript":
            {
                // `user?.name`, `user?.close()`; an item is `user?[0]` in C# and `user?.[0]` in JavaScript.
                var after = target.Span.EndColumn;
                if (after >= text.Length || text[after] is not ('.' or '[')) return null;
                var inserted = text[after] == '[' && language != "C#" ? "?." : "?";
                return RuleText.Replaced(text, after, after, inserted);
            }

            case "Python" when wholeStatement:
            {
                if (RuleText.Slice(text, statement.Span, line) is not { } whole) return null;
                return RuleText.Replaced(text, statement.Span.Column, statement.Span.EndColumn, $"if {value} is not None: {whole}");
            }

            case "Python":
                return RuleText.Replaced(text, use.Span.Column, use.Span.EndColumn, $"({written} if {value} is not None else None)");

            case "Java" when wholeStatement:
            {
                // The statement with its semicolon, made `if (user != null) user.close();`.
                var end = statement.Span.EndColumn;
                if (end <= statement.Span.Column || end > text.Length) return null;
                var withSemicolon = end < text.Length && text[end] == ';' ? end + 1 : end;
                var whole = text[statement.Span.Column..withSemicolon];
                return RuleText.Replaced(text, statement.Span.Column, withSemicolon, $"if ({value} != null) {whole}");
            }

            case "Java":
                return RuleText.Replaced(text, use.Span.Column, use.Span.EndColumn, $"({value} != null ? {written} : null)");

            default:
                return null;
        }
    }
}
