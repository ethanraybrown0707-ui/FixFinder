namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// The names languages give the smallest and the largest number of a type: INT_MAX, Integer.MAX_VALUE, int.MaxValue, math.MaxInt64. Their
/// values are part of the language, so what a line does with one is worked out with its value, as with a number written out.
/// </summary>
/// <remarks>
/// A limit that depends on the computer (LONG_MAX has 32 bits on Windows and 64 elsewhere), one no signed number of 64 bits holds, and one of a
/// type without a sign is known to be a limit and not which, so that nothing is said of it that is not so.
/// </remarks>
public static class NamedLimits
{
    private static readonly Dictionary<string, long> OfC = new(StringComparer.Ordinal)
    {
        ["INT_MAX"] = int.MaxValue, ["INT_MIN"] = int.MinValue, ["SHRT_MAX"] = short.MaxValue, ["SHRT_MIN"] = short.MinValue,
        ["SCHAR_MAX"] = sbyte.MaxValue, ["SCHAR_MIN"] = sbyte.MinValue, ["CHAR_BIT"] = 8, ["LLONG_MAX"] = long.MaxValue, ["LLONG_MIN"] = long.MinValue,
        ["INT8_MAX"] = sbyte.MaxValue, ["INT8_MIN"] = sbyte.MinValue, ["INT16_MAX"] = short.MaxValue, ["INT16_MIN"] = short.MinValue,
        ["INT32_MAX"] = int.MaxValue, ["INT32_MIN"] = int.MinValue, ["INT64_MAX"] = long.MaxValue, ["INT64_MIN"] = long.MinValue,
    };

    private static readonly HashSet<string> OfCNotSaid = new(StringComparer.Ordinal)
    {
        "LONG_MAX", "LONG_MIN", "UINT_MAX", "ULONG_MAX", "ULLONG_MAX", "UCHAR_MAX", "USHRT_MAX", "CHAR_MAX", "CHAR_MIN", "SIZE_MAX", "SSIZE_MAX", "UINT8_MAX", "UINT16_MAX",
        "UINT32_MAX", "UINT64_MAX", "INTPTR_MAX", "INTMAX_MAX", "RAND_MAX", "DBL_MAX", "DBL_MIN", "FLT_MAX", "FLT_MIN", "INFINITY", "HUGE_VAL", "NAN",
    };

    /// <summary>C++'s std::numeric_limits, whose max() is the largest number of the type it is written with: numeric_limits&lt;int&gt;.</summary>
    public const string OfAType = "numeric_limits";

    /// <summary>The type C++ asks the limits of - int, for std::numeric_limits&lt;int&gt;::max() - and which of them; null where it asks no such thing.</summary>
    public static (string Type, string Which)? OfATypeAsked(Expr expression) =>
        expression is Call { Arguments.Count: 0, Callee: Member { Target: Member { MemberName: var limits }, MemberName: ("max" or "min" or "lowest" or "infinity") and var which } } &&
        limits.StartsWith(OfAType + "<", StringComparison.Ordinal) ? (limits[(OfAType.Length + 1)..^1].Replace("std :: ", ""), which) : null;

    /// <summary>The number a name stands for, written out where the name is; null when it is no limit, or not one with a value that can be said.</summary>
    public static Literal? ValueOf(Expr expression, SourceLanguage language) =>
        NumberOf(expression, language) is { } number ? new Literal(expression.Span, LiteralKind.Integer, number) : null;

    /// <summary>Whether a name is a limit whose value is not said here: LONG_MAX, Double.MAX_VALUE, math.MaxFloat64.</summary>
    public static bool IsNotSaid(Expr expression, SourceLanguage language) => (language, expression) switch
    {
        (SourceLanguage.C or SourceLanguage.Cpp, Name { Identifier: var name }) => OfCNotSaid.Contains(name),
        (SourceLanguage.Cpp, Call) => OfATypeAsked(expression) is not null,
        (SourceLanguage.Java or SourceLanguage.Kotlin, Member { Target: Name { Identifier: "Double" or "Float" }, MemberName: "MAX_VALUE" or "MIN_VALUE" or "POSITIVE_INFINITY" or "NEGATIVE_INFINITY" or "NaN" }) => true,
        (SourceLanguage.CSharp, Member
        {
            Target: Name { Identifier: "double" or "float" or "decimal" or "Double" or "Single" or "Decimal" or "uint" or "ulong" or "nint" or "nuint" or "UInt32" or "UInt64" },
            MemberName: "MaxValue" or "MinValue" or "PositiveInfinity" or "NegativeInfinity" or "NaN" or "Epsilon",
        }) => true,
        (SourceLanguage.Go, Member { Target: Name { Identifier: "math" }, MemberName: "MaxFloat64" or "MaxFloat32" or "SmallestNonzeroFloat64" or "MaxUint" or "MaxUint32" or "MaxUint64" }) => true,
        (SourceLanguage.JavaScript, Member { Target: Name { Identifier: "Number" }, MemberName: "MAX_VALUE" or "MIN_VALUE" or "POSITIVE_INFINITY" or "NEGATIVE_INFINITY" or "NaN" or "EPSILON" }) => true,
        (SourceLanguage.JavaScript, Name { Identifier: "Infinity" or "NaN" }) => true,
        (SourceLanguage.Python, Member { Target: Name { Identifier: "math" }, MemberName: "inf" or "nan" } or Member { Target: Name { Identifier: "sys" }, MemberName: "maxsize" }) => true,
        _ => false,
    };

    private static long? NumberOf(Expr expression, SourceLanguage language) => (language, expression) switch
    {
        (SourceLanguage.Cpp, Call) => OfATypeAsked(expression) switch
        {
            ("int" or "signed int" or "signed" or "int32_t", "max") => int.MaxValue,
            ("int" or "signed int" or "signed" or "int32_t", "min" or "lowest") => int.MinValue,
            ("short" or "short int" or "int16_t", "max") => short.MaxValue,
            ("short" or "short int" or "int16_t", "min" or "lowest") => short.MinValue,
            ("signed char" or "int8_t", "max") => sbyte.MaxValue,
            ("signed char" or "int8_t", "min" or "lowest") => sbyte.MinValue,
            ("long long" or "long long int" or "int64_t", "max") => long.MaxValue,
            ("long long" or "long long int" or "int64_t", "min" or "lowest") => long.MinValue,
            ("unsigned char" or "uint8_t", "max") => byte.MaxValue,
            ("unsigned short" or "uint16_t", "max") => ushort.MaxValue,
            _ => null,
        },
        (SourceLanguage.C or SourceLanguage.Cpp, Name { Identifier: var name }) => OfC.TryGetValue(name, out var number) ? number : null,
        (SourceLanguage.Java, Member { Target: Name { Identifier: var type }, MemberName: var limit }) => (type, limit) switch
        {
            ("Integer", "MAX_VALUE") => int.MaxValue,
            ("Integer", "MIN_VALUE") => int.MinValue,
            ("Long", "MAX_VALUE") => long.MaxValue,
            ("Long", "MIN_VALUE") => long.MinValue,
            ("Short", "MAX_VALUE") => short.MaxValue,
            ("Short", "MIN_VALUE") => short.MinValue,
            ("Byte", "MAX_VALUE") => sbyte.MaxValue,
            ("Byte", "MIN_VALUE") => sbyte.MinValue,
            _ => null,
        },
        (SourceLanguage.Kotlin, Member { Target: Name { Identifier: var type }, MemberName: var limit }) => (type, limit) switch
        {
            ("Int", "MAX_VALUE") => int.MaxValue,
            ("Int", "MIN_VALUE") => int.MinValue,
            ("Long", "MAX_VALUE") => long.MaxValue,
            ("Long", "MIN_VALUE") => long.MinValue,
            ("Short", "MAX_VALUE") => short.MaxValue,
            ("Short", "MIN_VALUE") => short.MinValue,
            ("Byte", "MAX_VALUE") => sbyte.MaxValue,
            ("Byte", "MIN_VALUE") => sbyte.MinValue,
            _ => null,
        },
        (SourceLanguage.CSharp, Member { Target: Name { Identifier: var type }, MemberName: var limit }) => (type, limit) switch
        {
            ("int" or "Int32", "MaxValue") => int.MaxValue,
            ("int" or "Int32", "MinValue") => int.MinValue,
            ("long" or "Int64", "MaxValue") => long.MaxValue,
            ("long" or "Int64", "MinValue") => long.MinValue,
            ("short" or "Int16", "MaxValue") => short.MaxValue,
            ("short" or "Int16", "MinValue") => short.MinValue,
            ("sbyte" or "SByte", "MaxValue") => sbyte.MaxValue,
            ("sbyte" or "SByte", "MinValue") => sbyte.MinValue,
            ("byte" or "Byte", "MaxValue") => byte.MaxValue,
            ("byte" or "Byte", "MinValue") => 0,
            ("ushort" or "UInt16", "MaxValue") => ushort.MaxValue,
            _ => null,
        },
        (SourceLanguage.Go, Member { Target: Name { Identifier: "math" }, MemberName: var limit }) => limit switch
        {
            "MaxInt" or "MaxInt64" => long.MaxValue,
            "MinInt" or "MinInt64" => long.MinValue,
            "MaxInt32" => int.MaxValue,
            "MinInt32" => int.MinValue,
            "MaxInt16" => short.MaxValue,
            "MinInt16" => short.MinValue,
            "MaxInt8" => sbyte.MaxValue,
            "MinInt8" => sbyte.MinValue,
            "MaxUint8" => byte.MaxValue,
            "MaxUint16" => ushort.MaxValue,
            _ => null,
        },
        (SourceLanguage.JavaScript, Member { Target: Name { Identifier: "Number" }, MemberName: var limit }) => limit switch
        {
            "MAX_SAFE_INTEGER" => 9007199254740991,
            "MIN_SAFE_INTEGER" => -9007199254740991,
            _ => null,
        },
        _ => null,
    };
}
