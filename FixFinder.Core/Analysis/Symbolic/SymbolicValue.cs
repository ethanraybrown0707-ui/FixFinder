using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>Where a symbol's value comes from, which decides how a witness describes it.</summary>
public enum SymbolOrigin
{
    /// <summary>A parameter's value.</summary>
    Parameter,

    /// <summary>The number of items in a parameter or other outside collection.</summary>
    Length,

    /// <summary>The number of characters in outside text: a parameter, what someone typed.</summary>
    TextLength,

    /// <summary>What someone types - input(), Scanner.nextInt(), Console.ReadLine().</summary>
    Input,

    /// <summary>What a call FixFinder cannot see into returned, or a field's value.</summary>
    Outside,

    /// <summary>Whether something not known is true - a flag, or a value tested for truth - fixed until it is assigned again.</summary>
    Flag,

    /// <summary>A value derived exactly from others, like the quotient of a division by a constant.</summary>
    Derived,

    /// <summary>A stand-in for something not followed exactly; a witness that depends on it is not trusted.</summary>
    Approximation,
}

/// <summary>A value not known; <paramref name="Variable"/> names the variable it is, <paramref name="TypedAt"/> the line an input was read on.</summary>
/// <param name="Occurrence">For what is typed, which read of that line on the path it is: the first, the second round a loop...</param>
/// <param name="Applies">For an approximation of an operation the solver cannot follow, the operation and what it was applied to.</param>
public sealed record Symbol(int Id, string Describes, SymbolOrigin Origin, bool IsWhole, string? Variable = null, int? TypedAt = null, int Occurrence = 0,
    Application? Applies = null)
{
    /// <summary>
    /// For a flag, whether what is tested is a C or C++ pointer - if (node), assert(parent) - which is false when it
    /// is NULL or nullptr, and is said so: "`parent` is nullptr", not "`parent` is false".
    /// </summary>
    public bool TestsAPointer { get; init; }

    /// <summary>For what a call picks at random - random.nextInt(6) - each of whose values comes up on some run, as each thing typed can be.</summary>
    public bool AtRandom { get; init; }

    /// <summary>For the answer to a question, how each way it can go is said.</summary>
    public AnswerWords? Answers { get; init; }
}

/// <summary>How the answer to a question is said: `mode` is `"fast"`, or `mode` is not `"fast"`.</summary>
/// <param name="Constant">What it is about is compared with, where that is a constant, so that of several only the one it is is said.</param>
public sealed record AnswerWords(string About, string WhenSo, string WhenNot, string? Constant)
{
    /// <summary>What the question is known by in any version of the function, where it is about one of its parameters and nothing else.</summary>
    public string? Key { get; init; }

    /// <summary>The parameter it is about, where it is about that alone.</summary>
    public string? Parameter { get; init; }

    /// <summary>The text it is asked whether its parameter, or what was typed, is the same as.</summary>
    public string? Text { get; init; }

    /// <summary>The line what it asks about was typed at.</summary>
    public int? TypedAt { get; init; }
}

/// <summary>An operation on values - a product of two unknowns, a division by one - that always gives the same result for the same values.</summary>
public sealed record Application(string Operation, IReadOnlyList<LinearTerm> Operands);

public sealed class SymbolTable
{
    private readonly List<Symbol> _symbols = [];

    /// <summary>The symbols the instruction being run has been given so far, made new or given again, in the order asked for.</summary>
    private readonly List<int> _givenThisRun = [];

    /// <summary>The symbols an earlier run of the instruction being run made, which this run is given back in the same order.</summary>
    private IReadOnlyList<int> _toGiveAgain = [];

    /// <summary>How far through <see cref="_toGiveAgain"/> this run has got: the earlier symbols before it are given, or passed by.</summary>
    private int _givenAgainUpTo;

    public Symbol this[int id] => _symbols[id];

    /// <summary>
    /// An instruction starts to run - for the first time, or again once a test in it is decided - and these are the
    /// symbols its earlier run made. A symbol asked for again just as it was made then is given back, not made anew: the
    /// length of a list measured for the first time by the test is the length the rest of the instruction goes on to use,
    /// so what the test was decided about is what the run is about.
    /// </summary>
    public void StartRun(IReadOnlyList<int> madeByEarlierRun)
    {
        _givenThisRun.Clear();
        _toGiveAgain = madeByEarlierRun;
        _givenAgainUpTo = 0;
    }

    /// <summary>The symbols the instruction being run has been given so far, in the order asked for.</summary>
    public IReadOnlyList<int> GivenThisRun => _givenThisRun.ToList();

    public LinearTerm New(string describes, SymbolOrigin origin, bool isWhole = true, string? variable = null, int? typedAt = null, int occurrence = 0,
        Application? applies = null) =>
        Given(new Symbol(_symbols.Count, describes, origin, isWhole, variable, typedAt, occurrence, applies));

    /// <summary>A flag for whether a C or C++ pointer is anything at all, said as NULL or nullptr rather than false.</summary>
    public LinearTerm NewPointerTest(string describes, string? variable) =>
        Given(new Symbol(_symbols.Count, describes, SymbolOrigin.Flag, true, variable) { TestsAPointer = true });

    /// <summary>What a call picks at random.</summary>
    public LinearTerm NewAtRandom(string describes) => Given(new Symbol(_symbols.Count, describes, SymbolOrigin.Outside, true) { AtRandom = true });

    /// <summary>Whether a question that is not followed is answered yes.</summary>
    public LinearTerm NewAnswer(AnswerWords words, SymbolOrigin origin) => Given(new Symbol(_symbols.Count, words.About, origin, true) { Answers = words });

    /// <summary>
    /// The symbol asked for: the next one the earlier run made that is the same in all but its number, or else a new one.
    /// One the earlier run made that this run does not ask for again - a typed value it finds already made - is passed by.
    /// </summary>
    private LinearTerm Given(Symbol wanted)
    {
        for (var next = _givenAgainUpTo; next < _toGiveAgain.Count; next++)
        {
            var madeBefore = _symbols[_toGiveAgain[next]];
            if (madeBefore with { Id = wanted.Id } != wanted) continue;

            _givenAgainUpTo = next + 1;
            _givenThisRun.Add(madeBefore.Id);
            return LinearTerm.Symbol(madeBefore.Id);
        }

        _symbols.Add(wanted);
        _givenThisRun.Add(wanted.Id);
        return LinearTerm.Symbol(wanted.Id);
    }

    public bool IsWhole(int id) => _symbols[id].IsWhole;

    public int Count => _symbols.Count;
}

/// <summary>A value on one path through a function, in terms of symbols for what is not known.</summary>
public abstract record SymbolicValue;

public sealed record SymNumber(LinearTerm Term, bool Whole) : SymbolicValue
{
    /// <summary>
    /// For a number not known to be whole, whether it may be: in PowerShell nothing says which kind of number a value given to
    /// a function is, and dividing by 0 is an error for one kind and Infinity for the other.
    /// </summary>
    public bool CouldBeWhole { get; init; }
}

public sealed record SymTruth(Condition Condition) : SymbolicValue;

/// <summary>
/// Nothing - and in JavaScript which nothing, when the program says: null, or undefined, which void 0 and a variable
/// declared without a value give. Nothing found by testing for it, or given back by a lookup, could be either.
/// </summary>
public sealed record SymNull(NothingKind Is = NothingKind.NullOrUndefined) : SymbolicValue
{
    public static SymNull Value { get; } = new();

    private static SymNull NullValue { get; } = new(NothingKind.Null);

    private static SymNull UndefinedValue { get; } = new(NothingKind.Undefined);

    public static SymNull Of(NothingKind kind) => kind switch
    {
        NothingKind.Null => NullValue,
        NothingKind.Undefined => UndefinedValue,
        _ => Value,
    };
}

/// <summary>Text of a length; <paramref name="TypedAt"/> is the line it was typed at, when it is input.</summary>
public sealed record SymText(LinearTerm Length, string? Known = null, int? TypedAt = null) : SymbolicValue
{
    /// <summary>What a Bash function or script was given this text as: $1.</summary>
    public string? GivenAs { get; init; }

    /// <summary>The length of the typed text this is without the spaces around it: read as a number, both are the same one.</summary>
    public LinearTerm? TrimmedFrom { get; init; }
}

public sealed record SymSequence(CollectionKind Kind, LinearTerm Length, IReadOnlyList<SymbolicValue>? Items = null) : SymbolicValue;

public sealed record SymRange(LinearTerm Start, LinearTerm Stop, Rational Step) : SymbolicValue;

/// <summary>Something that is certainly not null, whose value is not followed: an object, a function, a module.</summary>
public sealed record SymOther(string What) : SymbolicValue;

/// <summary>Anything at all - assumed not null, as in the abstract domain, so null only comes from somewhere visible.</summary>
public sealed record SymUnknown : SymbolicValue
{
    public static SymUnknown Value { get; } = new();
}

/// <summary>A truth value in terms of linear constraints, kept as a tree until a branch needs it as a list of cases.</summary>
public abstract record Condition
{
    public static Condition True { get; } = new Known(true);
    public static Condition False { get; } = new Known(false);
    public static Condition Either { get; } = new Undecided();

    public static Condition Of(Constraint constraint) =>
        constraint.Constant is { } constant ? new Known(constant) : new Atom(constraint);

    public Condition Not() => this switch
    {
        Known known => new Known(!known.Value),
        Atom atom => Of(atom.Constraint.Negated()),
        Negation negation => negation.Inner,
        Undecided => this,
        _ => new Negation(this),
    };

    public static Condition And(Condition left, Condition right) => (left, right) switch
    {
        (Known { Value: false }, _) or (_, Known { Value: false }) => False,
        (Known { Value: true }, _) => right,
        (_, Known { Value: true }) => left,
        _ => new AllOf(left, right),
    };

    public static Condition Or(Condition left, Condition right) => (left, right) switch
    {
        (Known { Value: true }, _) or (_, Known { Value: true }) => True,
        (Known { Value: false }, _) => right,
        (_, Known { Value: false }) => left,
        _ => new AnyOf(left, right),
    };

    /// <summary>
    /// The ways the condition can hold, each a list of constraints that must all hold; null when there are more than
    /// <paramref name="most"/>. Undecided parts add no constraint, so both a condition and its opposite can hold.
    /// </summary>
    public List<List<Constraint>>? Cases(int most) => this switch
    {
        Known { Value: true } or Undecided => [[]],
        Known => [],
        Atom atom => [[atom.Constraint]],
        AnyOf either => Concat(either.Left.Cases(most), either.Right.Cases(most), most),
        AllOf both => Product(both.Left.Cases(most), both.Right.Cases(most), most),
        Negation { Inner: AllOf both } => Or(both.Left.Not(), both.Right.Not()).Cases(most),
        Negation { Inner: AnyOf either } => And(either.Left.Not(), either.Right.Not()).Cases(most),
        _ => [[]],
    };

    private static List<List<Constraint>>? Concat(List<List<Constraint>>? left, List<List<Constraint>>? right, int most) =>
        left is null || right is null || left.Count + right.Count > most ? null : [.. left, .. right];

    private static List<List<Constraint>>? Product(List<List<Constraint>>? left, List<List<Constraint>>? right, int most)
    {
        if (left is null || right is null || left.Count * right.Count > most) return null;
        return [.. left.SelectMany(l => right.Select(r => (List<Constraint>)[.. l, .. r]))];
    }
}

public sealed record Known(bool Value) : Condition;

public sealed record Atom(Constraint Constraint) : Condition;

public sealed record AllOf(Condition Left, Condition Right) : Condition;

public sealed record AnyOf(Condition Left, Condition Right) : Condition;

public sealed record Negation(Condition Inner) : Condition;

public sealed record Undecided : Condition;
