using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;

namespace FixFinder.Core.PreciseFixes.Rules.Loops;

/// <summary>
/// For a loop the analyses found reads one position too far - "on the last time round the loop, `i` is `len(values)`, so
/// `values[i]` asks for position `len(values)` - past the end of `values`" - the loop's own end moved by one, where the
/// finding says it goes too far: the limit when it is the last time round, the start when it is the first. `i <= n` becomes
/// `i < n`, `range(len(values) + 1)` becomes `range(len(values))`, `range(n)` reading `values[i - 1]` becomes `range(1, n)`.
/// </summary>
/// <remarks>
/// Only loops whose counter moves by one each time round - `range` with no step, and for and while loops that add or take one -
/// and only an end written on the loop's own line, exactly where the program's reading says it is. That the loop, and not
/// the index, is what is wrong is said as the change's assumption; the checks that run the change settle the rest.
/// </remarks>
public sealed partial class LoopBoundRule : IPreciseFixRule
{
    public string Id => "precise-loop-bound";

    public FixRuleMetadata Metadata { get; } = new(
        "precise-loop-bound", FixRuleCategory.Loops, FixRuleTrigger.Analysis,
        new HashSet<string>(StringComparer.Ordinal) { "Python", "Java", "C#", "C", "C++", "JavaScript", "TypeScript", "Go" },
        new HashSet<string>(StringComparer.Ordinal) { "analysis-index-out-of-range" },
        new HashSet<string>(StringComparer.Ordinal) { "loop" },
        RequiresSemanticModel: true, SupportsBatchApplication: false,
        "a copy with the change must read and build, and the problem must no longer be found");

    /// <summary>The loop finding's words: which time round, the counter, and which side of the collection it reads.</summary>
    [GeneratedRegex(@"On the (?<when>first|last) time round the loop, `(?<counter>[^`]+)` is `[^`]+`, so `[^`]+` asks for position `[^`]+` - (?<side>past the end|before the start) of `(?<collection>[^`]+)`")]
    private static partial Regex LoopFinding();

    public bool IsApplicable(FixContext context) => Change(context) is not null;

    public IEnumerable<RepairCandidate> Generate(FixContext context)
    {
        if (Change(context) is not { } found) yield break;

        var (headerLine, newHeader, collection, sooner) = found;
        var title = sooner
            ? $"Stop the loop on line {headerLine} one sooner, so it never reads past the end of `{collection}`"
            : $"Start the loop on line {headerLine} one later, so it never reads before the start of `{collection}`";
        var explanation = sooner
            ? $"On its last time round the loop reads one position past the end of `{collection}`. With the change it stops one time round sooner."
            : $"On its first time round the loop reads one position before the start of `{collection}`. With the change it starts one time round later.";
        var assumptions = new[]
        {
            $"The loop, and not the position it reads, is what is one out: the loop is meant to go through `{collection}` once, from its first position to its last.",
        };

        var change = LocalFix.ReplaceLine(Id, title, explanation, context.Source.Path, headerLine, newHeader);
        yield return new RepairCandidate(Id, CandidateGenerator.SemanticRule, [change], title, explanation, assumptions) { CameFrom = FixOrigin.OwnRule(Id) };
    }

    /// <summary>
    /// The loop's line with its end moved by one, the collection it reads, and whether it is made to stop sooner (or start
    /// later); null when the finding is not the loop's, or the loop's end is not written where it can be changed exactly.
    /// </summary>
    private static (int Line, string NewText, string Collection, bool Sooner)? Change(FixContext context)
    {
        if (context.Function is not { } function || context.Request.Line is not { } line) return null;
        var said = context.Finding.Found ?? context.Finding.Explanation;
        if (LoopFinding().Match(said) is not { Success: true } words) return null;

        var counter = words.Groups["counter"].Value;
        var lastTimeRound = words.Groups["when"].Value == "last";
        var pastTheEnd = words.Groups["side"].Value == "past the end";
        var collection = words.Groups["collection"].Value;

        foreach (var loop in RuleText.LoopsAround(function, line).Reverse())
        {
            if (context.Source.Line(loop.Span.Line) is not { } header) continue;
            var changed = loop switch
            {
                ForEach { Target: Name target, Items: Call { Callee: Name { Identifier: "range" } } range } when target.Identifier == counter && context.Request.Language == "Python" =>
                    RangeChanged(header, loop.Span.Line, range, lastTimeRound, pastTheEnd),
                For { Condition: Binary { Left: Name left } condition } counted when left.Identifier == counter =>
                    lastTimeRound ? LimitChanged(header, loop.Span.Line, condition, pastTheEnd) : StartChanged(header, loop.Span.Line, counted, counter, pastTheEnd),
                While { Condition: Binary { Left: Name left } condition } when left.Identifier == counter && lastTimeRound =>
                    LimitChanged(header, loop.Span.Line, condition, pastTheEnd),
                _ => null,
            };
            if (changed is { } newHeader) return (loop.Span.Line, newHeader, collection, lastTimeRound);

            // The counter's own loop that cannot be changed exactly ends the search: an outer loop is another counter's.
            var countsWithIt = loop switch
            {
                ForEach { Target: Name named } => named.Identifier == counter,
                For { Condition: Binary { Left: Name named } } => named.Identifier == counter,
                While { Condition: Binary { Left: Name named } } => named.Identifier == counter,
                _ => false,
            };
            if (countsWithIt) return null;
        }

        return null;
    }

    /// <summary>
    /// A Python range moved by one: its stop one sooner - `+ 1` taken off, or `- 1` put on - when the last time round reads past
    /// the end; its start one later when the first time round reads before the start. Only a range that counts up by one.
    /// </summary>
    private static string? RangeChanged(string header, int line, Call range, bool lastTimeRound, bool pastTheEnd)
    {
        if (range.Arguments.Count is < 1 or > 3 || range.Arguments.Any(argument => argument.Name is not null)) return null;
        if (range.Arguments.Count == 3 && range.Arguments[2].Value is not Literal { Kind: LiteralKind.Integer, Value: 1L }) return null;

        if (lastTimeRound && pastTheEnd)
        {
            var stop = range.Arguments.Count == 1 ? range.Arguments[0].Value : range.Arguments[1].Value;
            return OneLess(header, line, stop);
        }

        if (!lastTimeRound && !pastTheEnd)
        {
            if (range.Arguments.Count == 1)
            {
                var only = range.Arguments[0].Value;
                return RuleText.Slice(header, only.Span, line) is null ? null : RuleText.Replaced(header, only.Span.Column, only.Span.Column, "1, ");
            }

            return OneMore(header, line, range.Arguments[0].Value);
        }

        return null;
    }

    /// <summary>
    /// A loop's test moved by one at its limit: `<=` and `>=` made `<` and `>`; otherwise the limit itself one nearer - a
    /// `+ 1` or `- 1` that goes too far taken off, or one put on. Counting up, the limit is too far when it reads past the
    /// end; counting down, when it reads before the start.
    /// </summary>
    private static string? LimitChanged(string header, int line, Binary condition, bool pastTheEnd)
    {
        var upward = condition.Operator is BinaryOperator.Less or BinaryOperator.LessOrEqual;
        var downward = condition.Operator is BinaryOperator.Greater or BinaryOperator.GreaterOrEqual;
        if (upward != pastTheEnd || !upward && !downward) return null;
        if (RuleText.Slice(header, condition.Left.Span, line) is null || RuleText.Slice(header, condition.Right.Span, line) is null) return null;

        if (condition.Operator is BinaryOperator.LessOrEqual or BinaryOperator.GreaterOrEqual)
        {
            var written = upward ? "<=" : ">=";
            return RuleText.OnlyPlaceOf(header, written, condition.Left.Span.EndColumn, condition.Right.Span.Column) is { } at
                ? RuleText.Replaced(header, at, at + 2, written[..1])
                : null;
        }

        return upward ? OneLess(header, line, condition.Right) : OneMore(header, line, condition.Right);
    }

    /// <summary>
    /// A for loop's start moved by one: counting up, one later when its first time round reads before the start; counting
    /// down, one lower when its first time round reads past the end.
    /// </summary>
    private static string? StartChanged(string header, int line, For loop, string counter, bool pastTheEnd)
    {
        if (loop.Condition is not Binary condition) return null;
        var upward = condition.Operator is BinaryOperator.Less or BinaryOperator.LessOrEqual;
        if (upward == pastTheEnd) return null;

        var start = loop.Setup.Select(step => step switch
        {
            Declare { Variable: var declared, Initial: { } initial } when declared == counter => initial,
            Assign { Target: Name { Identifier: var assigned }, Value: var value, Compound: null } when assigned == counter => value,
            _ => null,
        }).LastOrDefault(found => found is not null);

        return start is null ? null : upward ? OneMore(header, line, start) : OneLess(header, line, start);
    }

    /// <summary>The expression one less, as written: a whole number one smaller, `n + 1` made `n`, otherwise `- 1` put after it.</summary>
    private static string? OneLess(string header, int line, Expr value)
    {
        if (RuleText.Slice(header, value.Span, line) is not { } written || !RuleText.Balanced(written)) return null;
        return value switch
        {
            Literal { Kind: LiteralKind.Integer, Value: long number } => RuleText.Replaced(header, value.Span.Column, value.Span.EndColumn, (number - 1).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Binary { Operator: BinaryOperator.Add, Left: var kept, Right: Literal { Kind: LiteralKind.Integer, Value: 1L } } when RuleText.Slice(header, kept.Span, line) is { } left =>
                RuleText.Replaced(header, value.Span.Column, value.Span.EndColumn, left),
            Binary => RuleText.Replaced(header, value.Span.Column, value.Span.EndColumn, $"{written} - 1"),
            _ => RuleText.Replaced(header, value.Span.EndColumn, value.Span.EndColumn, " - 1"),
        };
    }

    /// <summary>The expression one more, as written: a whole number one larger, `n - 1` made `n`, otherwise `+ 1` put after it.</summary>
    private static string? OneMore(string header, int line, Expr value)
    {
        if (RuleText.Slice(header, value.Span, line) is not { } written || !RuleText.Balanced(written)) return null;
        return value switch
        {
            Literal { Kind: LiteralKind.Integer, Value: long number } => RuleText.Replaced(header, value.Span.Column, value.Span.EndColumn, (number + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            Binary { Operator: BinaryOperator.Subtract, Left: var kept, Right: Literal { Kind: LiteralKind.Integer, Value: 1L } } when RuleText.Slice(header, kept.Span, line) is { } left =>
                RuleText.Replaced(header, value.Span.Column, value.Span.EndColumn, left),
            Binary => RuleText.Replaced(header, value.Span.Column, value.Span.EndColumn, $"({written}) + 1"),
            _ => RuleText.Replaced(header, value.Span.EndColumn, value.Span.EndColumn, " + 1"),
        };
    }
}
