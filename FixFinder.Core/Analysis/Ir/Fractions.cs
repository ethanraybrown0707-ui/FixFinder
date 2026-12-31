using System.Numerics;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// How exactly a function's fractions are kept. 0.1 is no number a float or a double has: each keeps the one nearest to it, and
/// not the same one, so in C <c>float x = 0.1;</c> leaves <c>x == 0.1</c> false. C#'s decimal counts in tenths and keeps 0.1
/// itself, and Go works out what is written out in the code exactly, before any of it is kept anywhere.
/// </summary>
/// <param name="declared">The type each variable is declared with.</param>
public sealed class Fractions(SourceLanguage language, IReadOnlyDictionary<string, IrType> declared)
{
    private enum Kept { Whole, Single, Double, Exactly, NotKnown }

    /// <summary>The largest whole number up to which a float, and a double, has every one.</summary>
    private const double EveryWholeInASingle = 1 << 24, EveryWholeInADouble = 1L << 53;

    private readonly bool _hasOnlyDoubles = language is SourceLanguage.Python or SourceLanguage.JavaScript or SourceLanguage.Php;

    /// <summary>
    /// What a sum of fractions comes to in the type it is worked out in, from what it comes to in doubles. Where the type is not
    /// known, or keeps tenths where a double does not, it is only known to be close to that.
    /// </summary>
    public Interval WorkedOut(Binary sum, Interval left, Interval right, Interval answer)
    {
        if (_hasOnlyDoubles || answer.IsEmpty) return answer;

        var kept = KindOf(sum);
        if (kept == Kept.Single) return InASingle(answer);
        if (kept is Kept.Double or Kept.Whole) return answer;

        var ends = new[] { left.Low, left.High, right.Low, right.High, answer.Low, answer.High }.Where(double.IsFinite).ToList();
        var everyWhole = kept == Kept.Exactly ? EveryWholeInADouble : EveryWholeInASingle;
        if (ends.Count == 0 || ends.All(end => end == Math.Truncate(end) && Math.Abs(end) <= everyWhole)) return answer;

        var close = ends.Max(Math.Abs) * (kept == Kept.Exactly ? 1e-14 : 1e-6);
        return new Interval(answer.Low - close, answer.High + close);
    }

    /// <summary>The same for one number, known exactly.</summary>
    public Rational WorkedOut(Binary sum, Rational answer) => _hasOnlyDoubles ? InADouble(answer) : KindOf(sum) switch
    {
        Kept.Single => InASingle(answer),
        Kept.Exactly or Kept.Whole => answer,
        _ => InADouble(answer),
    };

    /// <summary>
    /// A number as it is beside another, in a sum or a comparison: the narrower is made what the wider is first. A whole number beside
    /// a float is a float too, and so is Go's 0.1, which is why <c>small == 0.1</c> holds there for a float32 of 0.1 and not in C.
    /// </summary>
    public Interval Beside(Expr side, Expr other, Interval number) => TypeBeside(side, other) == Kept.Single ? InASingle(number) : number;

    /// <summary>The same for one number, known exactly.</summary>
    public Rational Beside(Expr side, Expr other, Rational number) => TypeBeside(side, other) switch
    {
        Kept.Single => InASingle(number),
        Kept.Double => InADouble(number),
        _ => number,
    };

    private Kept TypeBeside(Expr side, Expr other) =>
        !_hasOnlyDoubles && KindOf(side) is Kept.Whole or Kept.Exactly && KindOf(other) is Kept.Single or Kept.Double ? Together(KindOf(side), KindOf(other)) : Kept.NotKnown;

    /// <summary>A number as a variable of a type keeps it: 16,777,217 in a float is 16,777,216.</summary>
    public Interval KeptIn(IrType type, Interval number) => !_hasOnlyDoubles && IsSingle(type) ? InASingle(number) : number;

    /// <summary>The same for one number, known exactly.</summary>
    public Rational KeptIn(IrType? type, Rational number) =>
        _hasOnlyDoubles ? InADouble(number) : type is not null && IsSingle(type) ? InASingle(number) : type?.Name is "decimal" or "Decimal" ? number : InADouble(number);

    /// <summary>The number a fraction written in the code is: 1/10 for C#'s 0.1m and for Go's 0.1, and what a float or a double has nearest to it for any other.</summary>
    public Rational? Written(Literal fraction) => fraction.Value switch
    {
        decimal exact => Rational.FromDecimal(exact),
        double real when language == SourceLanguage.Go && Math.Abs(real) is < 1e15 and > 1e-10 && (double)(decimal)real == real => Rational.FromDecimal((decimal)real),
        { } other when Convert.ToDouble(other) is var real && double.IsFinite(real) => Rational.FromDouble(real),
        _ => null,
    };

    private static bool IsSingle(IrType type) => type.Name is "float" or "Float" or "Single" or "float32";

    private static double Single(double number) => double.IsFinite(number) && !float.IsFinite((float)number) ? number : (float)number;

    private static Interval InASingle(Interval number) => number.IsEmpty ? number : new Interval(Single(number.Low), Single(number.High));

    private static Rational InASingle(Rational number) => number.ToDouble() is var real && double.IsFinite(real) ? Rational.FromDouble(Single(real)) : number;

    private static Rational InADouble(Rational number) => number.ToDouble() is var real && double.IsFinite(real) ? Rational.FromDouble(real) : number;

    private Kept KindOf(Expr worked) => worked switch
    {
        Literal { Kind: LiteralKind.Integer or LiteralKind.Character } => Kept.Whole,
        Literal { Kind: LiteralKind.Real, Value: var value } => language == SourceLanguage.Go || value is decimal ? Kept.Exactly : value is float ? Kept.Single : Kept.Double,
        Name { Identifier: var name } => declared.TryGetValue(name, out var type) ? KindOf(type) : Kept.NotKnown,
        Cast cast => KindOf(cast.Type),
        Unary { Operator: UnaryOperator.Negate or UnaryOperator.Plus } unary => KindOf(unary.Operand),
        Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply or BinaryOperator.Divide or BinaryOperator.Modulo } sum => Together(KindOf(sum.Left), KindOf(sum.Right)),
        _ => Kept.NotKnown,
    };

    private Kept KindOf(IrType type) => type.Name switch
    {
        _ when IsSingle(type) => Kept.Single,
        "double" or "Double" or "float64" => Kept.Double,
        "decimal" or "Decimal" => Kept.Exactly,
        "int" or "long" or "short" or "byte" or "sbyte" or "uint" or "ulong" or "ushort" or "char" or "Integer" or "Long" => Kept.Whole,
        _ => Kept.NotKnown,
    };

    /// <summary>A sum is worked out in the wider of its two types; one of Go's written out in the code takes the type of the other.</summary>
    private Kept Together(Kept left, Kept right) =>
        left == right || right == Kept.Whole ? left
        : left == Kept.Whole ? right
        : left == Kept.NotKnown || right == Kept.NotKnown ? Kept.NotKnown
        : language == SourceLanguage.Go ? left == Kept.Exactly ? right : left
        : left == Kept.Exactly || right == Kept.Exactly ? Kept.NotKnown
        : Kept.Double;
}
