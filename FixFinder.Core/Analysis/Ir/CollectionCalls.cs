using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;

namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// What a call of a language's own library says of the size of the collection it is made on: a method that only reads one leaves
/// it the size it was, and one that stops the program where there is nothing in it, having come back, shows that there is something.
/// </summary>
internal static class CollectionCalls
{
    private static readonly HashSet<string> JavaReads = new(StringComparer.Ordinal)
    {
        "stream", "parallelStream", "forEach", "toString", "hashCode", "equals", "containsAll", "containsValue", "lastIndexOf", "toArray", "getFirst", "getLast", "peek", "peekFirst", "peekLast", "element",
        "first", "last", "firstKey", "lastKey", "getOrDefault", "replace", "replaceAll", "set", "floorKey", "ceilingKey", "lowerKey", "higherKey", "floor", "ceiling", "higher", "lower", "clone", "ensureCapacity",
        "trimToSize", "getClass",
    };

    private static readonly HashSet<string> CSharpReads = new(StringComparer.Ordinal)
    {
        "Any", "All", "Sum", "Max", "Min", "Average", "First", "FirstOrDefault", "Last", "LastOrDefault", "Single", "SingleOrDefault", "Select", "SelectMany", "Where", "OrderBy", "OrderByDescending", "Order",
        "OrderDescending", "ToList", "ToArray", "ToDictionary", "ToHashSet", "ToLookup", "GroupBy", "Zip", "Aggregate", "Distinct", "DistinctBy", "MaxBy", "MinBy", "Skip", "SkipLast", "SkipWhile", "Take", "TakeLast",
        "TakeWhile", "Concat", "Union", "Intersect", "Except", "Append", "Prepend", "Cast", "OfType", "AsEnumerable", "SequenceEqual", "Chunk", "ElementAt", "ElementAtOrDefault", "Count", "LongCount", "Find", "FindAll",
        "FindIndex", "FindLast", "FindLastIndex", "Exists", "TrueForAll", "ForEach", "ConvertAll", "GetRange", "BinarySearch", "CopyTo", "LastIndexOf", "AsReadOnly", "Peek", "TryPeek", "ContainsValue", "TryGetValue",
        "GetValueOrDefault", "IsSubsetOf", "IsSupersetOf", "Overlaps", "SetEquals", "EnsureCapacity", "TrimExcess", "ToString", "Equals", "GetHashCode", "GetType", "Clone", "GetLength",
    };

    private static readonly HashSet<string> CppReads = new(StringComparer.Ordinal)
    {
        "begin", "end", "cbegin", "cend", "rbegin", "rend", "crbegin", "crend", "at", "front", "back", "top", "data", "empty", "capacity", "max_size", "reserve", "shrink_to_fit", "find", "lower_bound", "upper_bound",
        "equal_range", "fill",
    };

    /// <summary>What Swift's arrays, sets and dictionaries are asked for that changes none of them, by the names the reader gives it.</summary>
    private static readonly HashSet<string> SwiftReads = new(StringComparer.Ordinal)
    {
        "map", "sorted", "shuffled", "reversed", "filter", "compactMap", "dropFirst", "dropLast", "prefix", "suffix",
    };

    /// <summary>What a stream or a query passes its items through without making one where there was none.</summary>
    private static readonly HashSet<string> MakesNoItem = new(StringComparer.Ordinal)
    {
        "filter", "map", "mapToInt", "mapToLong", "mapToDouble", "mapToObj", "boxed", "asLongStream", "asDoubleStream", "sorted", "distinct", "limit", "skip", "peek", "parallel", "sequential", "takeWhile", "dropWhile",
        "Where", "Select", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Distinct", "Skip", "SkipWhile", "Take", "TakeWhile", "Reverse", "Cast", "OfType", "ToList", "ToArray", "AsEnumerable",
    };

    private static readonly HashSet<string> Takes = new(StringComparer.Ordinal)
    {
        "pop", "popleft", "popitem", "remove", "discard", "clear", "shift", "splice", "delete", "removeFirst", "removeLast", "removeIf", "removeAll", "removeAt", "retainAll", "poll", "pollFirst",
        "pollLast", "drainTo", "Pop", "Dequeue", "Remove", "RemoveAt", "RemoveRange", "RemoveAll", "RemoveWhere", "RemoveFirst", "RemoveLast", "Clear", "__delitem__", "erase", "pop_back", "pop_front",
    };

    /// <summary>
    /// How many items are left once del takes part of a list out: del prices[3:] leaves at most three, and as many as there were where there
    /// were fewer. Null where the program does not write out how many.
    /// </summary>
    public static Interval? LeftAfterDeletingPart(Call deleting, Interval length)
    {
        long? start = null, stop = null;
        foreach (var bound in deleting.Arguments)
        {
            if (bound.Name == "step" || WrittenNumber(bound.Value) is not { } place) return null;
            if (bound.Name == "start") start = place; else stop = place;
        }

        return (start, stop) switch
        {
            (null or 0, >= 0 and var first) => TakingOut(length, first),
            (null or 0, < 0 and var last) => AtMost(length, -last),
            ( >= 0 and var first, null) => AtMost(length, first),
            ( < 0 and var last, null) => TakingOut(length, -last),
            ( >= 0 and var from, >= 0 and var to) => new Interval(Math.Max(0, length.Low - Math.Max(0, to - from)), length.High),
            _ => null,
        };

        static Interval TakingOut(Interval length, long many) => new(Math.Max(0, length.Low - many), Math.Max(0, length.High - many));
        static Interval AtMost(Interval length, long many) => new(Math.Min(length.Low, many), Math.Min(length.High, many));
    }

    private static long? WrittenNumber(Expr expression) => expression switch
    {
        Literal { Kind: LiteralKind.Integer, Value: long number } => number,
        Unary { Operator: UnaryOperator.Negate, Operand: Literal { Kind: LiteralKind.Integer, Value: long number } } => -number,
        _ => null,
    };

    /// <summary>Whether a method may leave a collection with fewer items than it had, in any of the languages.</summary>
    public static bool TakesSomethingOut(string method) => Takes.Contains(method);

    /// <summary>Whether a method of a collection leaves it with as many items as it had.</summary>
    public static bool OnlyReads(SourceLanguage language, string method) => language switch
    {
        SourceLanguage.Java => JavaReads.Contains(method),
        SourceLanguage.CSharp => CSharpReads.Contains(method),
        SourceLanguage.Cpp => CppReads.Contains(method),
        SourceLanguage.Swift => SwiftReads.Contains(method),
        _ => false,
    };

    /// <summary>The collection that had something in it, once a call has come back: where it has nothing, the call stops the program.</summary>
    public static Name? HasOneOnceBack(SourceLanguage language, Call call) => (language, call) switch
    {
        (SourceLanguage.Java, { Callee: Member { Target: Name { Identifier: "Collections" } or Member { MemberName: "Collections" }, MemberName: "max" or "min" }, Arguments: [{ Value: Name given }, ..] }) => given,
        (SourceLanguage.Java, { Callee: Member { Target: Name asked, MemberName: "getFirst" or "getLast" or "element" or "first" or "last" or "firstKey" or "lastKey" }, Arguments.Count: 0 }) => asked,
        (SourceLanguage.Java, { Callee: Member { Target: Call { Callee: Member { Target: Name gone, MemberName: "iterator" } }, MemberName: "next" } }) => gone,
        (SourceLanguage.Java, { Callee: Member { MemberName: "get" or "getAsInt" or "getAsLong" or "getAsDouble" or "orElseThrow", Target: Call { Callee: Member { MemberName: "max" or "min" or "findFirst" or "findAny" or "average" or "reduce", Target: var stream } } found } })
            when found.CalleeName != "reduce" || found.Arguments.Count == 1 => Source(stream),
        (SourceLanguage.CSharp, { Callee: Member { MemberName: "Max" or "Min" or "Average", Target: var numbers }, Arguments.Count: 0 }) => Source(numbers),
        (SourceLanguage.CSharp, { Callee: Member { MemberName: "First" or "Last" or "Single", Target: var items } }) => Source(items),
        (SourceLanguage.Cpp, { Callee: Member { MemberName: "at", Target: Name indexed }, Arguments.Count: 1 }) => indexed,
        _ => null,
    };

    /// <summary>The collection a test asks whether it holds nothing: <c>marks.isEmpty()</c> in Java and Kotlin, <c>marks.empty()</c> in C++.</summary>
    public static Name? AskedIfEmpty(SourceLanguage language, Call test) => (language, test) switch
    {
        (SourceLanguage.Java, { Callee: Member { Target: Name asked, MemberName: "isEmpty" }, Arguments.Count: 0 }) => asked,
        (SourceLanguage.Cpp, { Callee: Member { Target: Name asked, MemberName: "empty" }, Arguments.Count: 0 }) => asked,
        _ => null,
    };

    /// <summary>The collection a test that holds shows to have something in it: <c>marks.Any()</c>, <c>marks.iterator().hasNext()</c>, <c>marks.contains(3)</c>.</summary>
    public static Name? HasOneWhere(SourceLanguage language, Call test) => (language, test) switch
    {
        (SourceLanguage.Java, { Callee: Member { Target: Call { Callee: Member { Target: Name gone, MemberName: "iterator" } }, MemberName: "hasNext" } }) => gone,
        (SourceLanguage.Java, { Callee: Member { Target: var stream, MemberName: "anyMatch" } }) => Source(stream),
        (SourceLanguage.Java, { Callee: Member { MemberName: "isPresent", Target: Call { Callee: Member { MemberName: "max" or "min" or "findFirst" or "findAny" or "average", Target: var stream } } } }) => Source(stream),
        (SourceLanguage.Java, { Callee: Member { Target: Name held, MemberName: "contains" or "containsKey" or "containsValue" } }) => held,
        (SourceLanguage.CSharp, { Callee: Member { Target: var items, MemberName: "Any" } }) => Source(items),
        (SourceLanguage.CSharp, { Callee: Member { Target: Name held, MemberName: "Contains" or "ContainsKey" or "ContainsValue" or "Exists" } }) => held,
        _ => null,
    };

    private static Name? Source(Expr items) => items switch
    {
        Name name => name,
        Call { Callee: Member { Target: Name { Identifier: "Arrays" } or Member { MemberName: "Arrays" }, MemberName: "stream" }, Arguments: [{ Value: Name array }] } => array,
        Call { Callee: Member { Target: Name streamed, MemberName: "stream" or "parallelStream" }, Arguments.Count: 0 } => streamed,
        Call { Callee: Member { Target: var before, MemberName: var step } } when MakesNoItem.Contains(step) => Source(before),
        _ => null,
    };
}
