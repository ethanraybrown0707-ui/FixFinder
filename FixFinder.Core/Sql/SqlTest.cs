using System.Globalization;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Sql;

/// <summary>
/// A condition that compares one thing with values written in the script: credit >= 20, city = 'Leeds', credit BETWEEN 1 AND 5. Whether
/// several such conditions can hold at once, or one of them always does, is settled by trying each value written, and one on each side of it.
/// </summary>
internal sealed class SqlTest
{
    private readonly Func<object, bool> _holds;

    private SqlTest(SqlExpr written, SqlExpr about, IReadOnlyList<object> values, Func<object, bool> holds)
    {
        (Written, About, Values, _holds) = (written, about, values, holds);
    }

    public SqlExpr Written { get; }

    /// <summary>What is compared: a column, or what a function makes of one.</summary>
    public SqlExpr About { get; }

    /// <summary>The numbers, or the texts, it is compared with.</summary>
    public IReadOnlyList<object> Values { get; }

    public bool Holds(object value) => _holds(value);

    /// <summary>A condition of this kind, or null for one of another: compared with something not written, or with texts whose order the database decides.</summary>
    public static SqlTest? Of(SqlExpr condition)
    {
        switch (condition)
        {
            case SqlBinary { IsComparison: true } test:
                var isTurned = ValueOf(test.Left) is not null;
                var (about, with) = isTurned ? (test.Right, test.Left) : (test.Left, test.Right);
                if (ValueOf(with) is not { } value || ValueOf(about) is not null) return null;
                var sign = isTurned ? test.Sign switch { "<" => ">", ">" => "<", "<=" => ">=", ">=" => "<=", var same => same } : test.Sign;
                if (sign is "<" or ">" or "<=" or ">=" && !HasAnOrder(value)) return null;
                return new SqlTest(condition, about, [value], other => sign switch
                {
                    "=" or "==" => Compare(other, value) == 0,
                    "<>" or "!=" => Compare(other, value) != 0,
                    "<" => Compare(other, value) < 0,
                    ">" => Compare(other, value) > 0,
                    "<=" => Compare(other, value) <= 0,
                    _ => Compare(other, value) >= 0,
                });
            case SqlBetween { EitherWayRound: false } between when ValueOf(between.Low) is { } low && ValueOf(between.High) is { } high && low.GetType() == high.GetType() && HasAnOrder(low) && HasAnOrder(high):
                return new SqlTest(condition, between.Value, [low, high], other => (Compare(other, low) >= 0 && Compare(other, high) <= 0) != between.Negated);
            case SqlIn { Items: { Count: > 0 } items } among:
                var values = items.Select(ValueOf).ToList();
                if (values.Any(each => each is null) || values.Select(each => each!.GetType()).Distinct().Count() > 1) return null;
                return new SqlTest(condition, among.Value, [.. values.Select(each => each!)], other => values.Any(each => Compare(other, each!) == 0) != among.Negated);
            default:
                return null;
        }
    }

    /// <summary>A number or a text written in the script, a number as a double.</summary>
    public static object? ValueOf(SqlExpr expression) => expression switch
    {
        SqlConstant { Kind: SqlConstantKind.Number, Value: double number } => number,
        SqlConstant { Kind: SqlConstantKind.Text, Value: string text } => text,
        SqlUnary { Sign: "-", Operand: SqlConstant { Kind: SqlConstantKind.Number, Value: double number } } => -number,
        _ => null,
    };

    /// <summary>Whether what comes before a value is the same in every database: numbers, and dates written year first. Other texts are ordered by the database's own rules.</summary>
    private static bool HasAnOrder(object value) => value is double || value is string text && Regex.IsMatch(text, @"^\d{4}-\d\d-\d\d( \d\d:\d\d(:\d\d)?)?$");

    /// <summary>Texts are the same where only the size of their letters or spaces at their ends differ, as some databases take them to be: what is different here is different in all.</summary>
    private static int Compare(object one, object other) => (one, other) is (double first, double second)
        ? first.CompareTo(second)
        : string.Equals($"{one}".TrimEnd(), $"{other}".TrimEnd(), StringComparison.OrdinalIgnoreCase) ? 0 : string.CompareOrdinal($"{one}", $"{other}");

    /// <summary>Values that between them stand for every value there is, as far as some conditions can tell them apart; null where they are of two sorts.</summary>
    public static IReadOnlyList<object>? Trials(IReadOnlyList<SqlTest> tests, bool isWhole)
    {
        var values = tests.SelectMany(test => test.Values).Distinct().ToList();
        if (values.Count == 0 || values.Select(value => value.GetType()).Distinct().Count() > 1) return null;
        if (values[0] is string) return [.. values.SelectMany(value => new object[] { value, $"{value}\u0001" }), "\u0001"];

        var numbers = values.Cast<double>().Order().ToList();
        return isWhole && numbers.All(number => number == Math.Floor(number))
            ? [.. numbers.SelectMany(number => new object[] { number - 1, number, number + 1 }).Distinct()]
            : [numbers[0] - 1, .. numbers.Select(number => (object)number), .. numbers.Zip(numbers.Skip(1), (one, next) => (object)((one + next) / 2)), numbers[^1] + 1];
    }

    public static string Shown(object value) => value is double number ? number.ToString(CultureInfo.InvariantCulture) : $"'{value}'";
}
