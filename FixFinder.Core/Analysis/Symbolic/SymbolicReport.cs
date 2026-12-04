using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>Concrete values that make a line fail, in the program's own terms: "`values` is empty", "`b` is 3".</summary>
/// <param name="IsComplete">
/// Whether <paramref name="Values"/> hold every value the failing way turns on - each a parameter's or what is typed, or
/// worked out exactly from those - so that a run given them goes the way that fails. False when the way turns on anything
/// else too: what a call gave back, a field, a list of the function's own, an item of a list, or a test of something other
/// than a parameter.
/// </param>
public sealed record Witness(IReadOnlyList<string> Facts, IReadOnlyList<WitnessValue> Values, bool IsComplete = false)
{
    public override string ToString() => Facts.Count == 0 ? "whatever the input" : string.Join(" and ", Facts);
}

public enum WitnessKind { Number, WholeNumber, Items, Characters, Truth, Nothing }

/// <summary>
/// One value of a witness, precise enough to run: a parameter's value, or - with <paramref name="TypedAt"/> - what is
/// typed at the input read on that line.
/// </summary>
public sealed record WitnessValue(string? Parameter, int? TypedAt, WitnessKind Kind, Solver.Rational Value);

/// <summary>
/// A way a path went at a test of an item whose value is not followed: the item - done[i] - and whether it was true. Before
/// a way is taken it says instead whether the item is true when the test holds: false for not done[i].
/// </summary>
public sealed record UnfollowedItem(Expr Item, bool True)
{
    /// <summary>The item as the way the test went - holding or not - leaves it.</summary>
    internal UnfollowedItem Taken(bool testHolds) => this with { True = testHolds == True };
}

/// <summary>What exploring every path found at one place where the program can fail.</summary>
public sealed class Outcome
{
    /// <summary>Some path reaches this place with values that make it fail.</summary>
    public bool CanFail { get; internal set; }

    /// <summary>Some path fails here whatever its inputs are, and nothing about that path was approximated.</summary>
    public bool Forced { get; internal set; }

    /// <summary>Inputs that make it fail, when they can be trusted.</summary>
    public Witness? Witness { get; internal set; }

    /// <summary>What someone types alone can make it fail - dividing by a number read with input(), say.</summary>
    public bool FromInput { get; internal set; }

    /// <summary>The solver ran out of budget on a question about this place, so no conclusion is safe.</summary>
    public bool Unsure { get; internal set; }

    /// <summary>
    /// A path fails here whatever its inputs are once the items of the function's own lists it tested are as it took them -
    /// done[i] true every time, say - which FixFinder does not follow, so the failure may never happen. Null when no such
    /// path fails here.
    /// </summary>
    public IReadOnlyList<UnfollowedItem>? Unfollowed { get; internal set; }

    /// <summary>The value that goes wrong: the divisor, the index, the null value, the empty collection.</summary>
    public Expr? Culprit { get; internal set; }

    /// <summary>Which nothing the null value is on the ways that fail here: JavaScript's undefined, when it is that on all of them.</summary>
    public NothingKind? Nothing { get; internal set; }

    /// <summary>The collection an index or a pop is taken from, when it is a variable.</summary>
    public string? Collection { get; internal set; }

    /// <summary>Other variables holding that same collection on a failing path - b after b = a - whose changes are its changes.</summary>
    public IReadOnlyList<string> SharedWith { get; internal set; } = [];
}

/// <summary>How one path through a function ended: what it returned or the error it stopped with, and what it printed.</summary>
public sealed record PathEnd(IReadOnlyList<Constraint> Constraints, EndKind Kind, SymbolicValue? Value, string? Detail, IReadOnlyList<SymbolicValue> Printed,
    bool Approximated)
{
    /// <summary>The branch conditions the path took and, for a failure, the failing case: what an explanation should name.</summary>
    public IReadOnlyList<Constraint> Decisions { get; init; } = [];

    /// <summary>What the path took that is not a constraint, such as "`x` is None".</summary>
    public IReadOnlyList<string> Facts { get; init; } = [];

    /// <summary>The parameters the path took to be null.</summary>
    public IReadOnlyList<string> NullParameters { get; init; } = [];

    /// <summary>The parameters the path tested and took not to be null.</summary>
    public IReadOnlyList<string> NotNullParameters { get; init; } = [];

    /// <summary>Whether the path went a way that depends on what code FixFinder cannot see returned.</summary>
    public bool OutsideDecided { get; init; }
}

public enum EndKind { Returns, Fails, Raises }

public sealed class SymbolicReport
{
    /// <summary>How every path ended, when the executor was asked to keep them.</summary>
    public List<PathEnd> Ends { get; } = [];

    /// <summary>The symbols the constraints of the ends are written in.</summary>
    public SymbolTable? Symbols { get; internal set; }

    /// <summary>Every path was followed to its end: no loop was cut short and no budget ran out.</summary>
    public bool Complete { get; internal set; } = true;

    public int Paths { get; internal set; }

    /// <summary>The work the search did: the constraints handed to the solver, as <see cref="SymbolicExecutor.MostWork"/> counts them.</summary>
    public long Work { get; internal set; }

    /// <summary>
    /// The search was stopped by its time guard, not by its paths, steps or work - so a faster or less busy computer could
    /// have followed it further.
    /// </summary>
    public bool StoppedForTime { get; internal set; }

    public Dictionary<(string Check, SourceSpan Span), Outcome> Outcomes { get; } = [];

    /// <summary>Every expression some path evaluated; one that is missing is on no feasible path.</summary>
    public HashSet<SourceSpan> Evaluated { get; } = [];
}
