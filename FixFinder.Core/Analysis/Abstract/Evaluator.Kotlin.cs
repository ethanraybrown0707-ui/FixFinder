using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// What Kotlin works out by rules of its own, each as Kotlin 2.5.0's programs were seen to do: <c>!!</c> gives what is there or stops
/// the program, and a list's and a text's functions are those of Kotlin's own library.
/// </summary>
public sealed partial class Evaluator
{
    private bool IsKotlin => language == SourceLanguage.Kotlin;

    /// <summary>What an expression is worth by Kotlin's own rules, or null where the rules every language shares say it.</summary>
    private AbstractValue? KotlinValue(Expr expression, AbstractState state)
    {
        switch (expression)
        {
            case Opaque { What: KotlinForms.SaidToBeThere, Parts: [var said, ..] }:
                return Evaluate(said, state) is { IsNull: false } there ? there.WithoutNull() with { NullnessKnown = true } : AbstractValue.Unknown;

            case Opaque { What: KotlinForms.Text }:
                return AbstractValue.Text(Interval.NonNegative);

            case Opaque { What: KotlinForms.Numbers, Parts: [var first, var past, ..] }:
                return NumbersFrom(first, past, state);

            case Call { Callee: Member { Target: var asked, MemberName: var method } } call when CallReturns?.Invoke(call) is null:
                var holder = Evaluate(asked, state);
                return holder.IsOnly(ValueKind.Text) ? OfAKotlinText(method, call.Arguments.Count, holder)
                    : holder.IsOnly(ValueKind.List | ValueKind.Set) ? OfAKotlinCollection(method, call.Arguments.Count, holder)
                    : null;

            default:
                return null;
        }
    }

    /// <summary>The kinds of collection only Kotlin has a name for, or null for any other type.</summary>
    private static AbstractValue? KotlinCollection(string type) => type switch
    {
        "MutableList" or "ArrayDeque" or "Array" or "IntArray" or "LongArray" or "ShortArray" or "ByteArray" or "DoubleArray" or "FloatArray" or "BooleanArray" or "CharArray" =>
            AbstractValue.Of(ValueKind.List),
        "MutableSet" or "LinkedHashSet" => AbstractValue.Of(ValueKind.Set),
        "MutableMap" or "LinkedHashMap" => AbstractValue.Of(ValueKind.Dictionary),
        _ => null,
    };

    private static AbstractValue OfAKotlinText(string method, int arguments, AbstractValue text) => method switch
    {
        "uppercase" or "lowercase" or "reversed" when arguments == 0 => AbstractValue.Text(method == "reversed" ? text.Length : Interval.NonNegative),
        "trim" or "trimStart" or "trimEnd" or "substring" or "replace" or "take" or "drop" or "takeLast" or "dropLast" or "removePrefix" or "removeSuffix" or "padStart" or "padEnd" or
            "repeat" or "substringBefore" or "substringAfter" or "substringBeforeLast" or "substringAfterLast" or "toString" => AbstractValue.Text(Interval.NonNegative),
        "indexOf" or "lastIndexOf" or "indexOfFirst" or "indexOfLast" => AbstractValue.Integer(new Interval(-1, double.PositiveInfinity)),
        "startsWith" or "endsWith" or "contains" or "isBlank" or "isNotBlank" or "any" or "all" or "none" or "equals" or "matches" => AbstractValue.Boolean,

        // "".split(",") holds the one text "", and so does "".lines().
        "split" or "lines" => AbstractValue.Sized(ValueKind.List, new Interval(1, double.PositiveInfinity)),
        "toList" or "toMutableList" or "toCharArray" when arguments == 0 => AbstractValue.Sized(ValueKind.List, text.Length.Meet(Interval.NonNegative)),
        "toInt" or "toLong" when arguments == 0 => AbstractValue.Integer(Interval.Top),
        "toDouble" or "toFloat" when arguments == 0 => AbstractValue.Real(Interval.Top),
        _ => AbstractValue.Unknown,
    };

    private static AbstractValue OfAKotlinCollection(string method, int arguments, AbstractValue items)
    {
        var length = items.Length.Meet(Interval.NonNegative);
        return method switch
        {
            "indexOf" or "lastIndexOf" or "indexOfFirst" or "indexOfLast" => AbstractValue.Integer(new Interval(-1, double.PositiveInfinity)),
            "contains" or "containsAll" or "any" or "all" or "none" or "add" or "addAll" or "remove" or "removeAll" or "removeIf" or "retainAll" or "equals" => AbstractValue.Boolean,
            "count" => AbstractValue.Integer(new Interval(0, length.High)),
            "joinToString" => AbstractValue.Text(Interval.NonNegative),
            "toList" or "toMutableList" or "sorted" or "sortedDescending" or "sortedBy" or "sortedByDescending" or "sortedWith" or "reversed" or "shuffled" or "map" or "mapIndexed" or "copyOf" when arguments <= 1 && (method != "copyOf" || arguments == 0) =>
                AbstractValue.Sized(ValueKind.List, length),
            "filter" or "filterNot" or "filterIndexed" or "filterNotNull" or "mapNotNull" or "take" or "takeLast" or "takeWhile" or "takeLastWhile" or "drop" or "dropLast" or "dropWhile" or "dropLastWhile" =>
                AbstractValue.Sized(ValueKind.List, new Interval(0, length.High)),
            "distinct" or "distinctBy" => AbstractValue.Sized(ValueKind.List, new Interval(Math.Min(1, length.Low), length.High)),
            "toSet" or "toMutableSet" or "toHashSet" => AbstractValue.Sized(ValueKind.Set, new Interval(Math.Min(1, length.Low), length.High)),
            _ => AbstractValue.Unknown,
        };
    }
}
