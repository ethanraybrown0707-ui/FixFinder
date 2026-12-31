using System.Numerics;

namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// Which of a function's sums are worked out without a sign, and so never go below 0: in C, C++, C# and Go 3 - 5 is 4,294,967,294
/// for two unsigned numbers of 32 bits. It is the type of what is worked with that decides, not the numbers.
/// </summary>
/// <param name="declared">The type each variable is declared with.</param>
public sealed class UnsignedNumbers(SourceLanguage language, IReadOnlyDictionary<string, IrType> declared)
{
    private const string Int = "int", Long = "long", UInt = "uint", ULong = "ulong", Constant = "a constant";

    private readonly bool _known = language is SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.CSharp or SourceLanguage.Go;

    private bool IsC => language is SourceLanguage.C or SourceLanguage.Cpp;

    /// <summary>How many bits an unsigned sum is kept in; null for one with a sign, or whose type is not known.</summary>
    public int? BitsOf(Expr worked) => _known ? Bits(TypeOf(worked)) : null;

    /// <summary>
    /// How many bits two numbers are compared in without a sign, where one that has a sign loses it first: in C -1 &lt; size is
    /// false for an unsigned size. Null where nothing is lost.
    /// </summary>
    public int? BitsComparedIn(Binary comparison) =>
        IsC && Bits(Together(TypeOf(comparison.Left), TypeOf(comparison.Right))) is { } bits && (HasASign(comparison.Left) || HasASign(comparison.Right)) ? bits : null;

    /// <summary>Whether a value has a sign it loses when it is worked with beside one that has none, as only C has it do.</summary>
    public bool HasASign(Expr value) => IsC && TypeOf(value) is { } type && Bits(type) is null;

    /// <summary>The number one past the largest of so many bits, which is what one below 0 has added to it.</summary>
    public static BigInteger PastTheLargest(int bits) => BigInteger.One << bits;

    /// <summary>How many bits a type with no numbers below 0 has; null for any other type.</summary>
    public static int? Bits(string? type) => type switch
    {
        "byte" => 8,
        "ushort" => 16,
        UInt => 32,
        ULong => 64,
        _ => null,
    };

    /// <summary>The type a whole-number expression is worked out in; null where the code does not show it.</summary>
    private string? TypeOf(Expr worked) => worked switch
    {
        Name { Identifier: var name } => declared.TryGetValue(name, out var type) ? Working(type.Name) : null,
        Cast cast => Working(cast.Type.Name),
        Literal { TypeWithoutASign: { } written } => written,
        Literal { Kind: LiteralKind.Integer, Value: long whole } => language == SourceLanguage.Go ? Constant : whole is >= int.MinValue and <= int.MaxValue ? IsC ? Int : Constant : null,
        Unary { Operator: UnaryOperator.Negate or UnaryOperator.Plus or UnaryOperator.BitNot } unary => TypeOf(unary.Operand),
        Binary { Operator: BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight } shift => TypeOf(shift.Left),
        Binary
        {
            Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply or BinaryOperator.Divide or BinaryOperator.Modulo
                or BinaryOperator.BitAnd or BinaryOperator.BitOr or BinaryOperator.BitXor
        } sum => Together(TypeOf(sum.Left), TypeOf(sum.Right)),
        AssignValue { ValueBeforeAssigning: false, Target: Name target } => TypeOf(target),
        Call measured when IsStrlen(measured) || MeasuresACollection(measured) => ULong,
        _ => null,
    };

    /// <summary>Whether a call is C's strlen, by itself or as C++'s std::strlen.</summary>
    public bool IsStrlen(Call call) =>
        IsC && call.Callee is Name { Identifier: "strlen" } or Member { Target: Name { Identifier: "std" }, MemberName: "strlen" };

    /// <summary>
    /// Whether a call asks a string, a vector, a map or a set of C++'s own how many it holds. A class the program writes may have a
    /// size that is an int, and may be below 0.
    /// </summary>
    private bool MeasuresACollection(Call call) =>
        language == SourceLanguage.Cpp && call is { Callee: Member { Target: Name { Identifier: var held }, MemberName: "size" or "length" }, Arguments.Count: 0 } &&
        declared.TryGetValue(held, out var type) && type.Name is "string" or "list" or "dict" or "set";

    /// <summary>The type numbers of a declared type are worked with in. All but Go make a shorter one an int first.</summary>
    private string? Working(string type) => type switch
    {
        "byte" or "sbyte" or "short" or "ushort" or "char" when language != SourceLanguage.Go => Int,
        "int" or "Int32" => Int,
        "long" or "Int64" => Long,
        UInt or "UInt32" => UInt,
        ULong or "UInt64" => ULong,
        "byte" or "ushort" => type,
        _ => null,
    };

    /// <summary>The type two numbers are worked with in together.</summary>
    private string? Together(string? left, string? right)
    {
        if (left == right) return left;
        if (left == Constant) return right;
        if (right == Constant) return left;

        // Go works with two numbers only when they are of one type, so one that is not known is of the other's.
        if (language == SourceLanguage.Go) return left ?? right;
        if (!IsC || left is null || right is null) return null;

        // An unsigned int with a long is a long where that has 64 bits and unsigned where it has 32, so it is left unknown.
        if (left == ULong || right == ULong) return ULong;
        return (left, right) is (UInt, Int) or (Int, UInt) ? UInt : null;
    }
}
