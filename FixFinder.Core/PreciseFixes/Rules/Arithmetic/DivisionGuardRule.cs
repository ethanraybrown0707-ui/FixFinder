using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;

namespace FixFinder.Core.PreciseFixes.Rules.Arithmetic;

/// <summary>
/// For a division the analyses found can be by zero - `total / count`, where `count` can still be 0 - the division worked
/// out only when the divisor is not 0, and 0 given otherwise: in an expression of the language's own where it has one,
/// `(total / count if count != 0 else 0)`, and in Go, which has none, a check before the line that gives the value back.
/// </summary>
/// <remarks>
/// The change is exact - only the division is rewritten, from where the program's reading says it starts to where it ends,
/// and the rest of the line is left as it was - but what the code should give when the divisor is 0 is the program
/// writer's to decide, so the change only stops the failure, and that is said as its assumption. A divisor that is always 0
/// is another mistake - the wrong thing is divided by - and is not given this change.
/// </remarks>
public sealed class DivisionGuardRule : IPreciseFixRule
{
    public string Id => "precise-division-guard";

    public FixRuleMetadata Metadata { get; } = new(
        "precise-division-guard", FixRuleCategory.Arithmetic, FixRuleTrigger.Analysis,
        new HashSet<string>(StringComparer.Ordinal) { "Python", "Java", "C#", "C", "C++", "Go" },
        new HashSet<string>(StringComparer.Ordinal) { "analysis-division-by-zero" },
        new HashSet<string>(StringComparer.Ordinal) { "division" },
        RequiresSemanticModel: true, SupportsBatchApplication: true,
        "a copy with the change must read and build; the inputs worked out to divide by zero are run against it where they can be");

    public bool IsApplicable(FixContext context) => Division(context) is not null;

    public IEnumerable<RepairCandidate> Generate(FixContext context)
    {
        if (Division(context) is not { } found || context.Request.Line is not { } line) yield break;

        var (columns, whole, divisor) = found;
        var text = context.Source.Line(line)!;
        var language = context.Request.Language;
        var title = $"Give 0 when `{divisor}` is 0 on line {line}, instead of dividing by it";
        var explanation = $"`{whole}` fails when `{divisor}` is 0. The change works it out only when `{divisor}` is not 0, and gives 0 otherwise.";
        var assumptions = new[]
        {
            $"0 is what this should give when `{divisor}` is 0. Axiom cannot know what you want then: stopping with a message of your own, " +
            "or leaving the step out, may be what is meant.",
        };

        LocalFix change;
        if (language == "Go")
        {
            // Go has no expression that chooses a value, so the check goes before the line - only a return, whose value it gives.
            if (context.Statement is not Return || context.Function is not { ReturnType: { IsUnknown: false } returned } || returned.Name.Contains(',') ||
                returned.Name.Contains('(')) yield break;

            var indent = CodeText.Indentation(text);
            var inner = indent + context.Preservation.OneLevel;
            change = LocalFix.Insert(Id, title, explanation, context.Source.Path, line,
                [$"{indent}if {divisor} == 0 {{", $"{inner}return 0", $"{indent}}}"]);
        }
        else
        {
            var (start, end) = columns;
            var guarded = language == "Python" ? $"({whole} if {divisor} != 0 else 0)" : $"({divisor} != 0 ? {whole} : 0)";
            change = LocalFix.ReplaceLine(Id, title, explanation, context.Source.Path, line, text[..start] + guarded + text[end..]);
        }

        yield return new RepairCandidate(Id, CandidateGenerator.SemanticRule, [change with { OnlyStopsTheFailure = true }], title, explanation, assumptions)
        {
            OnlyStopsTheFailure = true,
            CameFrom = FixOrigin.OwnRule(Id),
        };
    }

    /// <summary>
    /// The division the finding is about, as written - and its divisor - with where it starts and ends on the line: the one on
    /// the finding's line whose divisor the finding quotes, as one that can still be 0, or that is 0 for the inputs it worked
    /// out - never one it says is always 0. Null when the program's reading does not say exactly where it is, it runs over
    /// more than one line, or its brackets do not balance within it.
    /// </summary>
    private static ((int Start, int End) Columns, string Whole, string Divisor)? Division(FixContext context)
    {
        if (context.Statement is null || context.Request.Line is not { } line || context.Source.Line(line) is not { } text) return null;
        var said = context.Finding.Found ?? context.Finding.Explanation;
        if (said.Contains("always 0", StringComparison.Ordinal)) return null;

        foreach (var division in IrWalk.Expressions(context.Statement).SelectMany(IrWalk.Within).OfType<Binary>())
        {
            if (division.Operator is not (BinaryOperator.Divide or BinaryOperator.FloorDivide or BinaryOperator.Modulo) || division.Right is Literal) continue;
            if (Slice(text, division.Span, line) is not { } whole || Slice(text, division.Right.Span, line) is not { } divisor) continue;
            if (!said.Contains($"`{divisor}` can still be 0", StringComparison.Ordinal) && !said.Contains($"`{divisor}` is 0 when", StringComparison.Ordinal)) continue;
            if (!Balanced(whole) || !Balanced(divisor)) continue;

            return ((division.Span.Column, division.Span.EndColumn), whole, divisor);
        }

        return null;
    }

    /// <summary>The code a span covers on the line, when the span says exactly where it starts and ends and both are on this line.</summary>
    private static string? Slice(string text, SourceSpan span, int line) =>
        span.Line == line && (span.EndLine == 0 || span.EndLine == line) && span.EndColumn > span.Column && span.EndColumn <= text.Length
            ? text[span.Column..span.EndColumn]
            : null;

    /// <summary>Whether every bracket the code opens it closes, in order.</summary>
    private static bool Balanced(string code)
    {
        var open = new Stack<char>();
        foreach (var character in code)
        {
            if (character is '(' or '[' or '{') open.Push(character);
            else if (character is ')' or ']' or '}')
            {
                if (open.Count == 0) return false;
                var opened = open.Pop();
                if (opened == '(' && character != ')' || opened == '[' && character != ']' || opened == '{' && character != '}') return false;
            }
        }

        return open.Count == 0;
    }
}
