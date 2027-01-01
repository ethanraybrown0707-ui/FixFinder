using System.Globalization;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// One text asked about two different ones at once: <c>day == "Saturday" &amp;&amp; day == "Sunday"</c> is never true, as no text is
/// both, and <c>day != "Saturday" || day != "Sunday"</c> always is, as every text is different from one of them. An or was most often
/// meant in the first and an and in the second. The same of numbers is worked out from the values they can have.
/// </summary>
/// <remarks>
/// Nothing is said where == does not ask whether two texts are the same: of two pointers in C; of a list in PowerShell, whose -eq
/// gives the items that are; and where JavaScript or PHP would turn a value into another kind first - true == "Sunday" in PHP is true.
/// </remarks>
internal static class TwoTextsAtOnce
{
    /// <summary>What one part of a test asks: whether something is this text, or whether it is not.</summary>
    private sealed record Question(string Subject, Expr Asked, Literal Text, bool IsTheSame, bool WhateverTheCase);

    /// <summary>Functions that give the same text each time they are asked of the same one.</summary>
    private static readonly HashSet<string> AlwaysTheSame = new(StringComparer.Ordinal)
    {
        "as_str", "trim", "strip", "Trim", "lower", "upper", "toLowerCase", "toUpperCase", "ToLower", "ToUpper", "ToLowerInvariant", "ToUpperInvariant", "lowercase", "uppercase",
    };

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, SourceText source, string foundBy)
    {
        if (program.Language == SourceLanguage.PowerShell) yield break;

        foreach (var function in program.AllFunctions)
        {
            var declared = AbstractChecks.DeclaredTypes(function);
            foreach (var statement in IrWalk.Statements(function.Body))
            foreach (var test in IrWalk.Expressions(statement).SelectMany(expression => Joined(expression, within: null)))
            {
                if (Contradiction(test, program.Language, declared) is not var (first, second)) continue;

                string Written(Expr expression) => source.Whole(expression.Span) ?? IrText.AsWritten(expression);
                var (whole, subject, one, other) = (Written(test), Written(first.Asked), Written(first.Text), Written(second.Text));
                var (and, or) = program.Language == SourceLanguage.Python ? ("and", "or") : ("&&", "||");

                yield return test.Operator == BinaryOperator.And
                    ? new AnalysisFinding("analysis-never-true", test.Span, $"`{whole}` can never be true, as `{subject}` cannot be {one} and {other} at the same time. " +
                        $"To ask whether it is one of the two, join them with {or}", Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy) { Function = function.FullName }
                    : new AnalysisFinding("analysis-always-true", test.Span, $"`{whole}` is always true: whatever `{subject}` is, it is different from {one} or from {other}. " +
                        $"To ask that it is neither of the two, join them with {and}", Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy) { Function = function.FullName };
            }
        }
    }

    /// <summary>Every test made of parts joined with and, or with or, each once: the whole of it, and not the shorter ones at its front.</summary>
    private static IEnumerable<Binary> Joined(Expr expression, BinaryOperator? within)
    {
        var joins = expression is Binary { Operator: BinaryOperator.And or BinaryOperator.Or } joined ? joined : null;
        var deeper = IrWalk.Children(expression).SelectMany(child => Joined(child, joins?.Operator));
        return joins is not null && joins.Operator != within ? deeper.Prepend(joins) : deeper;
    }

    private static IEnumerable<Expr> Parts(Expr expression, BinaryOperator joinedBy) =>
        expression is Binary { Left: var left, Right: var right, Operator: var sign } && sign == joinedBy ? Parts(left, joinedBy).Concat(Parts(right, joinedBy)) : [expression];

    /// <summary>The first two parts that cannot both hold, joined with and - or cannot both fail, joined with or - with nothing between them that could change what is asked about.</summary>
    private static (Question First, Question Second)? Contradiction(Binary test, SourceLanguage language, IReadOnlyDictionary<string, IrType> declared)
    {
        var asked = new List<Question>();
        foreach (var part in Parts(test, test.Operator))
        {
            if (AskedBy(part, language, declared) is not { } question)
            {
                if (MayChangeSomething(part)) asked.Clear();
                continue;
            }

            if (question.IsTheSame != (test.Operator == BinaryOperator.And)) continue;
            if (asked.FirstOrDefault(earlier => earlier.Subject == question.Subject && AreDifferent(earlier, question)) is { } before) return (before, question);

            asked.Add(question);
        }

        return null;
    }

    private static bool AreDifferent(Question one, Question other) =>
        !string.Equals(TextOf(one.Text), TextOf(other.Text), one.WhateverTheCase || other.WhateverTheCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string TextOf(Literal literal) => Convert.ToString(literal.Value, CultureInfo.InvariantCulture) ?? "";

    private static bool MayChangeSomething(Expr part) => IrWalk.Within(part).Any(each => each is Call or NewObject or AssignValue or Opaque);

    private static Question? AskedBy(Expr part, SourceLanguage language, IReadOnlyDictionary<string, IrType> declared)
    {
        switch (part)
        {
            case Unary { Operator: UnaryOperator.Not, Operand: Call { Callee: Name { Identifier: "strcmp" or "strcasecmp" } } compared }:
                return Compared(compared, isTheSame: true);

            case Unary { Operator: UnaryOperator.Not, Operand: var refused }:
                return AskedBy(refused, language, declared) is { } question ? question with { IsTheSame = !question.IsTheSame } : null;

            case Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual, Left: Call { Callee: Name { Identifier: "strcmp" or "strcasecmp" } } compared, Right: Literal { Kind: LiteralKind.Integer, Value: 0L or 0 } } sign:
                return Compared(compared, sign.Operator == BinaryOperator.Equal);

            case Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual } comparison when language != SourceLanguage.C:
                var made = Made(comparison.Left, comparison.Right, comparison.Operator == BinaryOperator.Equal) ?? Made(comparison.Right, comparison.Left, comparison.Operator == BinaryOperator.Equal);
                return made is null || comparison.Strict || IsAskedOfTextsOnly(made, language, declared) ? made : null;

            case Call { Callee: Member { Target: var target, MemberName: ("equals" or "Equals" or "equalsIgnoreCase") and var method }, Arguments: [{ Value: var other }] }:
                return (Made(target, other, isTheSame: true) ?? Made(other, target, isTheSame: true)) is { } equal ? equal with { WhateverTheCase = method == "equalsIgnoreCase" } : null;

            default:
                return null;
        }
    }

    /// <summary>C's strcmp, which gives 0 for two texts that are the same.</summary>
    private static Question? Compared(Call compared, bool isTheSame) => compared.Arguments is [{ Value: var one }, { Value: var other }] && (Made(one, other, isTheSame) ?? Made(other, one, isTheSame)) is { } question
        ? question with { WhateverTheCase = compared.Callee is Name { Identifier: "strcasecmp" } }
        : null;

    private static Question? Made(Expr asked, Expr text, bool isTheSame) =>
        text is Literal { Kind: LiteralKind.Text } literal && SameEachTime(asked) is { } subject ? new Question(subject, asked, literal, isTheSame, WhateverTheCase: false) : null;

    /// <summary>Whether == compares as texts: always, but where JavaScript or PHP may turn what is asked about into another kind.</summary>
    private static bool IsAskedOfTextsOnly(Question question, SourceLanguage language, IReadOnlyDictionary<string, IrType> declared) => language switch
    {
        SourceLanguage.JavaScript => !CouldBeANumber(TextOf(question.Text)),
        SourceLanguage.Php => question.Asked is Name { Identifier: var name } && declared.TryGetValue(name, out var type) && type.Name == IrType.Text.Name && !CouldBeANumber(TextOf(question.Text)),
        _ => true,
    };

    private static bool CouldBeANumber(string text) => string.IsNullOrWhiteSpace(text) || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    /// <summary>What is asked about, when it is the same however often it is read: a variable, a part of one, or its text in capitals. Null for a call of anything else.</summary>
    private static string? SameEachTime(Expr asked) => asked switch
    {
        Name { Identifier: var name } => name,
        Member { Target: var target, MemberName: var part } => SameEachTime(target) is { } holder ? $"{holder}.{part}" : null,
        ElementAccess { Target: var target, Key: Literal { Value: var place } } => SameEachTime(target) is { } holder ? $"{holder}[{place}]" : null,
        Call { Callee: Member { Target: var target, MemberName: var method }, Arguments.Count: 0 } when AlwaysTheSame.Contains(method) => SameEachTime(target) is { } text ? $"{text}.{method}()" : null,
        _ => null,
    };
}
