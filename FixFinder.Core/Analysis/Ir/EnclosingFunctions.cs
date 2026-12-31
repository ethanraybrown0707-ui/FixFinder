namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// The functions each function is written inside. A function says only the name of the one around it, and two can share a
/// name - two objects with a setup method each, two decorators with a wrapper each, two overloads - so it is the one whose
/// lines hold this one's.
/// </summary>
public sealed class EnclosingFunctions(IEnumerable<IrFunction> functions)
{
    private readonly ILookup<string, IrFunction> _byName = functions.ToLookup(function => function.FullName, StringComparer.Ordinal);

    /// <summary>
    /// The function straight around this one, or every one of its name where none is seen to hold this one's lines. Empty
    /// for a function written inside none, or only in its module's own code.
    /// </summary>
    public IReadOnlyList<IrFunction> StraightAround(IrFunction inner)
    {
        if (inner.EnclosedBy is null or IrFunction.ModuleBody) return [];

        var named = _byName[inner.EnclosedBy].Where(function => !ReferenceEquals(function, inner)).ToList();
        if (named.Count < 2) return named;

        var holding = named.Where(function => Holds(function.Span, inner.Span)).ToList();
        return holding.Count < 2 ? holding.Count == 1 ? holding : named : [holding.Aggregate((one, other) => Holds(one.Span, other.Span) ? other : one)];
    }

    /// <summary>Every function this one is written inside, from the one straight around it outwards.</summary>
    public IReadOnlyList<IrFunction> Around(IrFunction inner)
    {
        var around = new List<IrFunction>();

        // Two functions written on one line can each name the other as the one around it, and following that has no end.
        var seen = new HashSet<IrFunction>(ReferenceEqualityComparer.Instance) { inner };
        var next = new Queue<IrFunction>(StraightAround(inner));
        while (next.TryDequeue(out var outer))
        {
            if (!seen.Add(outer)) continue;
            around.Add(outer);
            foreach (var further in StraightAround(outer)) next.Enqueue(further);
        }

        return around;
    }

    /// <summary>Whether one piece of code is inside another, or is it.</summary>
    internal static bool Holds(SourceSpan outer, SourceSpan inner) =>
        outer.File == inner.File && (outer.Line, outer.Column).CompareTo((inner.Line, inner.Column)) <= 0 &&
        (outer.EndLine, outer.EndColumn).CompareTo((inner.EndLine, inner.EndColumn)) >= 0;
}
