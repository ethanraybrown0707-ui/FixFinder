using System.Numerics;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Whether a test gives one answer for every value its names can have - n > 0 || n < 10 is true for every whole number n -
/// worked out from the test alone, never from what the code before it left the names holding. Only a test made of whole
/// numbers compared with numbers written out, whole numbers compared with themselves and names tested alone for true or
/// false, joined by and, or and not, is worked out. Each such part changes its answer only at the numbers it is compared
/// with, so trying each name just below, at and just above each of its numbers tries every way the test can come out.
/// </summary>
public static class AnswerForEveryValue
{
    /// <summary>The most ways of filling in a test's names tried; a test with more is not worked out.</summary>
    private const int MostWaysTried = 4096;

    /// <summary>The largest number written out that is worked with, so that one either side of it is still a whole number.</summary>
    private const long LargestNumberWorkedWith = 1L << 53;

    /// <summary>One comparison of a name: with a number written out, or with itself when Number is null.</summary>
    private sealed record Comparison(string Name, BinaryOperator Operator, long? Number);

    /// <summary>
    /// The names a test of that shape reads - those compared as numbers and those tested alone for true or false, each in
    /// the order first read - or null when the test is of any other shape, or reads one name both ways.
    /// </summary>
    public static (IReadOnlyList<string> Numbers, IReadOnlyList<string> TruthValues)? NamesRead(Expr test)
    {
        var numbers = new List<string>();
        var truthValues = new List<string>();
        if (!Collect(test, numbers, truthValues) || numbers.Intersect(truthValues).Any()) return null;
        return (numbers, truthValues);
    }

    /// <summary>True or false when the test gives that answer for every value its names can have; null when it can give either, or is not of that shape.</summary>
    public static bool? Answer(Expr test)
    {
        if (NamesRead(test) is not { } names) return null;
        var (numbers, truthValues) = names;

        var tried = numbers.Select(name => Comparisons(test).Where(comparison => comparison.Name == name && comparison.Number is not null)
                .SelectMany(comparison => new[] { comparison.Number!.Value - 1, comparison.Number.Value, comparison.Number.Value + 1 })
                .Distinct().ToArray() is { Length: > 0 } near ? near : [0L])
            .ToList();

        long ways = 1;
        foreach (var values in tried) ways *= values.Length;
        for (var i = 0; i < truthValues.Count && ways <= MostWaysTried; i++) ways *= 2;
        if (ways > MostWaysTried) return null;

        var numberValues = new Dictionary<string, long>(StringComparer.Ordinal);
        var truthValueValues = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool? answer = null;

        for (long way = 0; way < ways; way++)
        {
            var rest = way;
            for (var i = 0; i < numbers.Count; i++)
            {
                numberValues[numbers[i]] = tried[i][rest % tried[i].Length];
                rest /= tried[i].Length;
            }

            for (var i = 0; i < truthValues.Count; i++)
            {
                truthValueValues[truthValues[i]] = rest % 2 == 1;
                rest /= 2;
            }

            var thisWay = Evaluate(test, numberValues, truthValueValues);
            if (answer is { } before && before != thisWay) return null;
            answer = thisWay;
        }

        return answer;
    }

    private static bool Collect(Expr test, List<string> numbers, List<string> truthValues)
    {
        switch (test)
        {
            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or } joined:
                return Collect(joined.Left, numbers, truthValues) && Collect(joined.Right, numbers, truthValues);

            case Unary { Operator: UnaryOperator.Not, Operand: var inner }:
                return Collect(inner, numbers, truthValues);

            case Binary binary when IsComparison(binary.Operator):
                if (Compared(binary) is not { } comparison) return false;
                if (!numbers.Contains(comparison.Name)) numbers.Add(comparison.Name);
                return true;

            case Name { Identifier: var name }:
                if (!truthValues.Contains(name)) truthValues.Add(name);
                return true;

            default:
                return false;
        }
    }

    private static IEnumerable<Comparison> Comparisons(Expr test) => test switch
    {
        Binary { Operator: BinaryOperator.And or BinaryOperator.Or } joined => Comparisons(joined.Left).Concat(Comparisons(joined.Right)),
        Unary { Operator: UnaryOperator.Not, Operand: var inner } => Comparisons(inner),
        Binary binary when IsComparison(binary.Operator) && Compared(binary) is { } comparison => [comparison],
        _ => [],
    };

    private static bool Evaluate(Expr test, IReadOnlyDictionary<string, long> numbers, IReadOnlyDictionary<string, bool> truthValues) => test switch
    {
        Binary { Operator: BinaryOperator.And } both => Evaluate(both.Left, numbers, truthValues) && Evaluate(both.Right, numbers, truthValues),
        Binary { Operator: BinaryOperator.Or } either => Evaluate(either.Left, numbers, truthValues) || Evaluate(either.Right, numbers, truthValues),
        Unary { Operator: UnaryOperator.Not, Operand: var inner } => !Evaluate(inner, numbers, truthValues),
        Binary binary when Compared(binary) is { } comparison => Holds(comparison, numbers[comparison.Name]),
        Name { Identifier: var name } => truthValues[name],
        _ => throw new InvalidOperationException("Only a test NamesRead accepts is worked out."),
    };

    private static bool Holds(Comparison comparison, long value)
    {
        var other = comparison.Number ?? value;
        return comparison.Operator switch
        {
            BinaryOperator.Equal => value == other,
            BinaryOperator.NotEqual => value != other,
            BinaryOperator.Less => value < other,
            BinaryOperator.LessOrEqual => value <= other,
            BinaryOperator.Greater => value > other,
            BinaryOperator.GreaterOrEqual => value >= other,
            _ => throw new InvalidOperationException("Only a comparison is held to a number."),
        };
    }

    private static bool IsComparison(BinaryOperator op) =>
        op is BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual;

    /// <summary>A comparison of a name with a number written out, the name put first, or of a name with itself; null for any other.</summary>
    private static Comparison? Compared(Binary comparison)
    {
        if (comparison.Left is Name { Identifier: var left } && comparison.Right is Name { Identifier: var right })
            return left == right ? new Comparison(left, comparison.Operator, null) : null;
        if (comparison.Left is Name { Identifier: var name } && Written(comparison.Right) is { } number)
            return new Comparison(name, comparison.Operator, number);
        if (Written(comparison.Left) is { } before && comparison.Right is Name { Identifier: var after })
            return new Comparison(after, Mirrored(comparison.Operator), before);
        return null;
    }

    private static BinaryOperator Mirrored(BinaryOperator op) => op switch
    {
        BinaryOperator.Less => BinaryOperator.Greater,
        BinaryOperator.LessOrEqual => BinaryOperator.GreaterOrEqual,
        BinaryOperator.Greater => BinaryOperator.Less,
        BinaryOperator.GreaterOrEqual => BinaryOperator.LessOrEqual,
        _ => op,
    };

    /// <summary>A whole number written out - 10, or -10 - within the range worked with.</summary>
    private static long? Written(Expr expression) => expression switch
    {
        Literal { Kind: LiteralKind.Integer, Value: var value } => Whole(value),
        Unary { Operator: UnaryOperator.Negate, Operand: Literal { Kind: LiteralKind.Integer, Value: var value } } => Whole(value) is { } number ? -number : null,
        _ => null,
    };

    private static long? Whole(object? value)
    {
        long? number = value switch
        {
            long whole => whole,
            int whole => whole,
            BigInteger whole when BigInteger.Abs(whole) <= LargestNumberWorkedWith => (long)whole,
            _ => null,
        };
        return number is >= -LargestNumberWorkedWith and <= LargestNumberWorkedWith ? number : null;
    }
}
