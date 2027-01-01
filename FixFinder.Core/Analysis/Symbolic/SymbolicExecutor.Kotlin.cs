using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>How a path goes on in Kotlin, by the same rules, seen in Kotlin 2.5.0's programs, that <see cref="Abstract.Evaluator"/> follows.</summary>
public sealed partial class SymbolicExecutor
{
    private bool IsKotlin => _language == SourceLanguage.Kotlin;

    /// <summary>What an expression is worth on the path by Kotlin's own rules, or null where the rules every language shares say it.</summary>
    private SymbolicValue? KotlinValue(Expr expression, Path path)
    {
        switch (expression)
        {
            case Call { Callee: Name { Identifier: "readln" }, Arguments.Count: 0 } read when !IsOwn("readln"):
                return Typed(read.Span.Line, path);

            // null only where nothing more is typed, which !! says does not happen.
            case Opaque { What: KotlinForms.SaidToBeThere, Parts: [Call { Callee: Name { Identifier: ("readLine" or "readlnOrNull") and var reads }, Arguments.Count: 0 } asked] } when !IsOwn(reads):
                return Typed(asked.Span.Line, path);

            case Opaque { What: KotlinForms.SaidToBeThere, Parts: [var said, ..] } sure:
                var there = Evaluate(said, path);
                GoneThrough(sure.Span, path, said, there);
                return there;

            case Opaque { What: KotlinForms.Text } text:
                foreach (var part in text.Parts) Evaluate(part, path);
                return new SymText(ApproximateLength(path));

            case Opaque { What: KotlinForms.Numbers, Parts: [var first, var past, ..] } numbers:
                return NumbersFrom(numbers, first, past, path);

            default:
                return null;
        }
    }

    /// <summary>
    /// What a function of a list, a set, a map or a text gives, where Kotlin's library says; not known for every other, whose name the
    /// analyses of another language may take for one of theirs.
    /// </summary>
    private SymbolicValue? KotlinMethod(Member member, SymbolicValue holder, IReadOnlyList<SymbolicValue> given, Call call, Path path)
    {
        var method = member.MemberName;
        if (holder is SymText text)
            return method switch
            {
                "trim" when given.Count == 0 && text.TypedAt is not null => Trimmed(text, path),
                "toInt" or "toLong" or "toShort" or "toByte" when given.Count == 0 && text.TypedAt is { } whole => Parsed(text, whole, true, path),
                "toDouble" or "toFloat" when given.Count == 0 && text.TypedAt is { } fraction => Parsed(text, fraction, false, path),
                "reversed" when given.Count == 0 => new SymText(text.Length),
                "uppercase" or "lowercase" or "trim" or "trimStart" or "trimEnd" or "substring" or "replace" or "take" or "drop" or "takeLast" or "dropLast" or "removePrefix" or "removeSuffix" or
                    "padStart" or "padEnd" or "repeat" or "substringBefore" or "substringAfter" or "substringBeforeLast" or "substringAfterLast" or "toString" => new SymText(ApproximateLength(path)),
                "startsWith" or "endsWith" or "isBlank" or "isNotBlank" or "any" or "all" or "none" or "matches" => new SymTruth(Condition.Either),
                "toList" or "toMutableList" or "toCharArray" when given.Count == 0 => new SymSequence(CollectionKind.List, text.Length),
                "indexOf" or "lastIndexOf" or "indexOfFirst" or "indexOfLast" or "toInt" or "toLong" => Approximate(true),
                _ => SymUnknown.Value,
            };

        if (holder is not SymSequence items) return null;
        if (method is "add" or "addFirst" or "addLast" or "addAll" or "removeFirst" or "removeLast" or "clear" ||
            method == "get" && items.Kind == CollectionKind.Dictionary) return MethodValue(member, holder, given, call, path);

        if (method is "first" or "last" or "single" or "random" or "max" or "min" && given.Count == 0)
        {
            Check("analysis-empty-collection", call.Span, path, member.Target, [[Constraint.Same(items.Length, 0)]], [Constraint.AtLeast(items.Length, 1)], member.Target);
            if (!Constrain(path, [Constraint.AtLeast(items.Length, 1)])) throw new PathEnded();
            return SymUnknown.Value;
        }

        if (method is "any" or "none" && given.Count == 0) return new SymTruth(new Atom(method == "any" ? Constraint.AtLeast(items.Length, 1) : Constraint.Same(items.Length, 0)));

        // These only read what they are asked of, which keeps its size.
        if (method is "sum" or "sumOf" or "average" or "joinToString" or "fold" or "reduce" or "contains" or "containsAll" or "containsKey" or "containsValue" or "indexOf" or "lastIndexOf" or "indexOfFirst" or "indexOfLast" or
            "any" or "all" or "none" or "maxOf" or "minOf" or "maxOrNull" or "minOrNull" or "maxByOrNull" or "minByOrNull" or "firstOrNull" or "lastOrNull" or "find" or "groupBy" or "associateWith" or "associateBy" or "toSet" or "toMutableSet")
        {
            if (given.Count > 0) AfterUnknownCall(call, given, path);
            return method switch
            {
                "contains" or "containsAll" or "containsKey" or "containsValue" or "any" or "all" or "none" => new SymTruth(Condition.Either),
                "indexOf" or "lastIndexOf" or "indexOfFirst" or "indexOfLast" => Approximate(true),
                _ => SymUnknown.Value,
            };
        }

        if (method is "toList" or "toMutableList" or "sorted" or "sortedDescending" or "sortedBy" or "sortedByDescending" or "reversed" or "shuffled" or "map" or "mapIndexed" && given.Count <= 1)
        {
            if (given.Count > 0) AfterUnknownCall(call, given, path);
            return new SymSequence(CollectionKind.List, items.Length);
        }

        if (method is "filter" or "filterNot" or "filterNotNull" or "take" or "takeWhile" or "drop" or "dropWhile" or "distinct")
        {
            if (given.Count > 0) AfterUnknownCall(call, given, path);
            var length = ApproximateLength(path);
            return Within(new SymSequence(CollectionKind.List, length), length, items.Length, path);
        }

        return null;
    }
}
