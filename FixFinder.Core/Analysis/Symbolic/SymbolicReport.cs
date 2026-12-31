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
    /// <summary>What a witness says when the way fails for every input, so there are no values to name.</summary>
    public const string AnyInput = "whatever the input";

    public override string ToString() => Facts.Count == 0 ? AnyInput : string.Join(" and ", Facts.Distinct());

    /// <summary>A witness said after what fails: "when `b` is 3", or "whatever the input" - never "when whatever the input".</summary>
    public static string When(string witness) => witness == AnyInput ? witness : $"when {witness}";

    /// <summary>The same at the start of a sentence: "When `b` is 3" or "Whatever the input".</summary>
    public static string WhenStartingASentence(string witness) => When(witness) is var said ? char.ToUpperInvariant(said[0]) + said[1..] : "";
}

public enum WitnessKind { Number, WholeNumber, Items, Characters, Text, Truth, Nothing }

/// <summary>
/// One value of a witness, precise enough to run: a parameter's value, or - with <paramref name="TypedAt"/> - what is
/// typed at the input read on that line.
/// </summary>
/// <param name="Text">For <see cref="WitnessKind.Text"/>, the text itself, which is one every language writes between quotes as it is.</param>
public sealed record WitnessValue(string? Parameter, int? TypedAt, WitnessKind Kind, Solver.Rational Value, string? Text = null)
{
    /// <summary>Whether a text can be written between quotes as it is, in every language: letters, digits and marks no language reads as anything else.</summary>
    internal static bool IsPlain(string text) => text.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is ' ' or '-' or '_' or '.' or ',' or ':');

    /// <summary>The text of a run given a text of this many characters, all of them <paramref name="filler"/>, or given this one.</summary>
    internal string TextOf(char filler, int most) => Text ?? new string(filler, (int)Math.Min(Value.ToDouble(), most));
}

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

    /// <summary>What someone types, or a number picked at random, alone can make it fail - dividing by a number read with input(), say.</summary>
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

    /// <summary>
    /// When proofs are kept, what the search found at each assertion - by the assertion's place: the ways to its failure
    /// the solver ruled out, and the first way that fails, with the inputs that take it.
    /// </summary>
    public Dictionary<SourceSpan, AssertionSearch> Assertions { get; } = [];

    /// <summary>
    /// When proofs are kept, the parameters with no type that were taken to be numbers because the function works them out
    /// as numbers - an assumption a proof about them rests on, and must say.
    /// </summary>
    public HashSet<string> TakenAsNumbers { get; } = new(StringComparer.Ordinal);

    /// <summary>When proofs are kept, how many sums with limits were worked out and checked against those limits.</summary>
    public int SumsWatched { get; internal set; }
}

/// <summary>A whole-number sum, difference or product a path worked out, and the limits its language's numbers have.</summary>
/// <param name="Said">The sum as written, for saying which one can pass its limits: "`total + amount` on line 6".</param>
/// <param name="Limited">What the limits are, as the language names its type: "int", or "where JavaScript's numbers stop being exact".</param>
public sealed record LimitedSum(LinearTerm Term, Rational Lowest, Rational Highest, string Said, string Limited);

/// <summary>One way to an assertion's failure the solver ruled out: the question it was asked, which has no answer.</summary>
/// <param name="Asked">The way's constraints with the failing case added - unsatisfiable. Empty when the code alone decided it.</param>
/// <param name="ByTheCodeAlone">Whether the way was ruled out without the solver: the test was known to hold on it from the code.</param>
/// <param name="PastLimits">
/// A sum on the way that can pass its type's limits before the assertion, said as "`a + b` on line 4 can pass int's
/// limits": the question was asked of exact numbers, so it does not cover a run where the sum wraps round. Null when none can.
/// </param>
/// <param name="Inexact">What the way worked with that exact numbers do not model, as <c>Path.Inexact</c> says it; null when nothing.</param>
public sealed record RuledOutWay(IReadOnlyList<Constraint> Asked, bool ByTheCodeAlone, string? PastLimits, string? Inexact);

/// <summary>What following a function found at one assertion.</summary>
public sealed class AssertionSearch
{
    /// <summary>Every way to the assertion's failure that no input can take.</summary>
    public List<RuledOutWay> RuledOut { get; } = [];

    /// <summary>Whether some way reached the assertion's failure.</summary>
    public bool CanFail { get; internal set; }

    /// <summary>
    /// The inputs that take a failing way, when the way is trusted - decided by nothing approximated - and no sum on it passes
    /// its limits for them. Null when no such way was found.
    /// </summary>
    public Witness? Witness { get; internal set; }

    /// <summary>The tests the failing way went through, in the order it met them, for showing the way.</summary>
    public IReadOnlyList<Constraint> FailingWay { get; internal set; } = [];

    /// <summary>The failing way's constraints, all of them: what a solver can be asked again for the same inputs.</summary>
    public IReadOnlyList<Constraint> FailingConstraints { get; internal set; } = [];

    /// <summary>
    /// Why a failing way gives no inputs that can be trusted, when it does not: the solver could not decide it, it went a
    /// way Axiom approximated, or the inputs found make a sum pass its type's limits.
    /// </summary>
    public string? Untrusted { get; internal set; }

    /// <summary>What a failing way worked with that exact numbers do not model; null when nothing.</summary>
    public string? Inexact { get; internal set; }
}
