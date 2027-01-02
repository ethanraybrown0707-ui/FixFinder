using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Checking;
using SolverRelation = FixFinder.Core.Analysis.Solver.Relation;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Loops reasoned about with relations between variables rather than each variable on its own, and settled with the
/// constraint solver.
/// <list type="bullet">
/// <item>A counted loop's counter is tied to its limit: inside for i in range(len(a)), i ≤ len(a) - 1 - a relation
/// between two quantities, not a range for one. On the last time round a[i + 1] is therefore a[len(a)], past the end
/// whatever the list holds; a Java loop counting down from a.length reads a[a.length] on its first.</item>
/// <item>A while loop's candidate invariants - its condition's relation, such as lo ≤ hi, and the bounds its starting
/// values give - are kept only when the solver shows them inductive: true as the loop is entered, and kept by every way
/// through its body. Within them, a state where one time round changes nothing is a loop that never ends.</item>
/// </list>
/// </summary>
/// <remarks>
/// Only what the code plainly shows is used: linear arithmetic over whole numbers, lengths nothing in the loop changes,
/// and loop bodies that call nothing able to change things out of sight. Anything else, and the loop is left alone.
/// </remarks>
internal sealed class LoopReasoning(IrFunction written, SourceLanguage language, Action<AnalysisFinding> report)
{
    private readonly IrFunction function = Plainly(written);

    public const string StuckRule = "analysis-loop-can-get-stuck";

    /// <summary>How many ways through a loop body are followed; a body with more is left alone.</summary>
    private const int MostWays = 64;

    /// <summary>Calls that neither change the loop's variables nor the collections they measure.</summary>
    private static readonly HashSet<string> HarmlessCalls = new(StringComparer.Ordinal)
    {
        "print", "len", "str", "repr", "int", "float", "abs", "min", "max", "sum", "sorted", "list", "tuple", "format", "round",
        "println", "WriteLine", "Write", "printf", "puts", "size", "length", "get", "charAt", "floor", "Floor", "trunc", "Truncate",
    };

    /// <summary>Whether a call leaves the loop's variables, and the collections they measure, as they are: one listed, or one of PHP's own functions that runs nothing of the program's.</summary>
    private bool IsHarmless(Call call) =>
        call.CalleeName is { } name && HarmlessCalls.Contains(name) || language == SourceLanguage.Php && Abstract.Evaluator.KeepsToItself(call);

    private readonly ConstraintSolver _solver = new();

    private bool IsPython => language == SourceLanguage.Python;

    private bool IsPowerShell => language == SourceLanguage.PowerShell;

    /// <summary>Whether everything a PowerShell function gives a variable is an array, or it is a parameter that turns what it is given into one.</summary>
    private bool IsAnArray(string collection)
    {
        var given = IrWalk.Statements(function.Body).OfType<Assign>().Where(assign => assign.Target is Name { Identifier: var set } && set == collection).ToList();
        var taken = function.Parameters.Any(parameter => parameter.Name == collection);
        return (taken || given.Count > 0) && (!taken || function.Parameters.All(parameter => parameter.Name != collection || parameter.Type.Name == "tuple")) &&
               given.All(assign => assign.Value is CollectionLiteral { Kind: CollectionKind.Tuple } or Cast { Type.Name: "tuple" } or NewObject { Type.Name: "array" }
                   or Opaque { What: PowerShellForms.ItemsOf or PowerShellForms.Range });
    }

    public void Check()
    {
        foreach (var statement in IrWalk.Statements(function.Body))
        {
            if (Counted(statement) is { } counted) OutsideTheCollection(counted);
            if (statement is While { TestsFirst: true } loop) Stuck(loop);
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Linear terms over the loop's quantities.

    /// <summary>Numbers every quantity reasoned about - a variable, a collection's length, an unknown - once, with how the code writes it.</summary>
    private sealed class Quantities
    {
        private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);
        private readonly List<string> _shown = [];

        /// <summary>What is known of the quantities whatever the code does: a length is never negative, a quotient is what division means.</summary>
        public List<Constraint> Facts { get; } = [];

        public LinearTerm Of(string key, string? shown = null)
        {
            if (!_numbers.TryGetValue(key, out var number))
            {
                _numbers[key] = number = _shown.Count;
                _shown.Add(shown ?? IrText.AsWritten(key));
                if (key.StartsWith(LengthOf, StringComparison.Ordinal)) Facts.Add(Constraint.AtLeast(LinearTerm.Symbol(number), LinearTerm.Of(0)));
            }

            return LinearTerm.Symbol(number);
        }

        /// <summary>The collections whose lengths the loop rests on, each with its length.</summary>
        public IEnumerable<(string Collection, LinearTerm Length)> Measured => _numbers.Where(pair => pair.Key.StartsWith(LengthOf, StringComparison.Ordinal))
            .Select(pair => (pair.Key[LengthOf.Length..], LinearTerm.Symbol(pair.Value)));

        private const string LengthOf = "length of ";

        public LinearTerm Fresh(string what) => Of($"{what} #{_shown.Count}", what);

        /// <summary>
        /// A value the code works out in a way that is not followed. The loop does not choose it - a % b is never b - so no
        /// state that rests on its being one number or another is known to come about.
        /// </summary>
        public LinearTerm NotFollowed(string what)
        {
            var value = Fresh(what);
            _notFollowed.Add(value.Symbols.Single());
            return value;
        }

        public int CountNotFollowed => _notFollowed.Count;

        public void IsNotFollowed(string name) => _notFollowed.Add(Of(name).Symbols.Single());

        public LinearTerm? IfKnown(string name) => NumberOf(name) is { } number ? LinearTerm.Symbol(number) : null;

        public string? NameOf(int symbol) => _numbers.FirstOrDefault(pair => pair.Value == symbol && pair.Key == _shown[symbol]).Key;

        public bool RestsOnWhatIsNotFollowed(LinearTerm term) => term.Symbols.Any(_notFollowed.Contains);

        /// <summary>
        /// Whether what is not followed settles a test: <c>step &gt; 0</c>, where step is what a call gave. What a list holds can
        /// be anything, so a test of that can come out either way whatever it is compared with.
        /// </summary>
        public bool IsSettledByWhatIsNotFollowed(Constraint test) => test.Term.Symbols.Any(_notFollowed.Contains) && !test.Term.Symbols.Any(_held.Contains);

        /// <summary>What a list holds at a place, which is one value for as long as the place is the same.</summary>
        public LinearTerm Held(string list, LinearTerm place, string shown)
        {
            var held = Of($"what {list} holds at {string.Join(" ", place.Coefficients.OrderBy(part => part.Key).Select(part => $"{part.Value}*{part.Key}"))} {place.Constant}", shown);
            _held.Add(held.Symbols.Single());
            if (place.Symbols.Any()) IsWorkedOutFrom(held, place);
            return held;
        }

        private readonly HashSet<int> _held = [];
        private readonly HashSet<int> _notFollowed = [];
        private readonly Dictionary<int, IReadOnlyList<int>> _workedOutFrom = [];

        /// <summary>Keeps what a quantity of its own was worked out from: the middle, from where the search starts and ends.</summary>
        public void IsWorkedOutFrom(LinearTerm made, LinearTerm source) => _workedOutFrom[made.Symbols.Single()] = [.. source.Symbols];

        /// <summary>Every quantity a term rests on, through each it was worked out from.</summary>
        public IEnumerable<int> RestsOn(LinearTerm term)
        {
            var reached = new HashSet<int>();
            var waiting = new Stack<int>(term.Symbols);
            while (waiting.TryPop(out var symbol))
            {
                if (!reached.Add(symbol) || !_workedOutFrom.TryGetValue(symbol, out var sources)) continue;
                foreach (var source in sources) waiting.Push(source);
            }

            return reached;
        }

        /// <summary>
        /// What is true of only some of the states a loop can be in, though of enough to look for one it stays in: that a half
        /// PowerShell rounds came out even, which is the way it rounds one exactly between two.
        /// </summary>
        public List<Constraint> OfTheStatesLookedAt { get; } = [];

        public string ShownAs(int number) => _shown[number];

        public int? NumberOf(string key) => _numbers.TryGetValue(key, out var number) ? number : null;
    }

    /// <summary>
    /// An expression as a linear term, variables looked up with <paramref name="values"/>; null when it is not linear
    /// arithmetic over whole numbers. Floor division by a constant c brings in a fresh whole number q with
    /// c·q ≤ x ≤ c·q + c - 1, which is exactly what it means.
    /// </summary>
    private LinearTerm? Linear(Expr expression, Func<string, LinearTerm?> values, Quantities quantities)
    {
        switch (expression)
        {
            case Literal { Kind: LiteralKind.Integer, Value: var number }:
                return LinearTerm.Of(Convert.ToInt64(number));

            case Name { Identifier: var name }:
                return values(name);

            case Unary { Operator: UnaryOperator.Negate, Operand: var negated }:
                return Linear(negated, values, quantities) is { } inner ? -inner : null;

            case Binary { Operator: BinaryOperator.Add } sum:
                return Linear(sum.Left, values, quantities) is { } left && Linear(sum.Right, values, quantities) is { } right ? left + right : null;

            case Binary { Operator: BinaryOperator.Subtract } difference:
                return Linear(difference.Left, values, quantities) is { } from && Linear(difference.Right, values, quantities) is { } taken ? from - taken : null;

            case Binary { Operator: BinaryOperator.Multiply } product:
                var (a, b) = (Linear(product.Left, values, quantities), Linear(product.Right, values, quantities));
                if (a is null || b is null) return null;
                if (a.IsConstant) return b * a.Constant;
                return b.IsConstant ? a * b.Constant : null;

            case Binary { Operator: BinaryOperator.FloorDivide or BinaryOperator.Divide } halved
                when halved.Operator == BinaryOperator.FloorDivide || DividesWholeNumbers && !IsDecimal(halved.Left, _decimals):
                return Shared(halved, Rounding.Down);

            // int((low + high) / 2) and Math.floor(...) cut the fraction off; PowerShell's [int] goes to the nearest whole number.
            case var rounded when Rounded(rounded) is var (whole, _) && DividedBy(whole) is null:
                return IsDecimal(whole, _decimals) ? null : Linear(whole, values, quantities);

            case var rounded when Rounded(rounded) is var (shared, how):
                return Shared((Binary)shared, how);

            case Cast { Value: var asDecimal } made when IsDecimal(made, _decimals):
                return Linear(asDecimal, values, quantities);

            case Binary { Operator: BinaryOperator.ShiftLeft, Right: Literal { Kind: LiteralKind.Integer, Value: var doublings } } doubled
                when Convert.ToInt64(doublings) is >= 0 and <= 30:
                return Linear(doubled.Left, values, quantities) is { } once ? once * new Rational(1L << (int)Convert.ToInt64(doublings), 1) : null;

            // A shift right by k halves k times, rounding down: (low + high) >>> 1, the midpoint that cannot overflow. The
            // readers write >> and >>> alike; >>> reads a negative as a large positive, so it floors only what is not negative.
            case Binary { Operator: BinaryOperator.ShiftRight, Right: Literal { Kind: LiteralKind.Integer, Value: var places } } shifted
                when Convert.ToInt64(places) is >= 0 and <= 30:
                if (Linear(shifted.Left, values, quantities) is not { } shiftedValue) return null;
                var halvedBy = new Rational(1L << (int)Convert.ToInt64(places), 1);
                var shiftedQuotient = quantities.Fresh($"({IrText.AsWritten(shifted)})");
                quantities.IsWorkedOutFrom(shiftedQuotient, shiftedValue);
                quantities.Facts.Add(Constraint.AtMost(shiftedQuotient * halvedBy, shiftedValue));
                quantities.Facts.Add(Constraint.AtMost(shiftedValue, shiftedQuotient * halvedBy + LinearTerm.Of(halvedBy - Rational.One)));
                if (!IsPython) quantities.Facts.Add(Constraint.AtLeast(shiftedValue, LinearTerm.Of(0)));
                return shiftedQuotient;

            default:
                return LengthOf(expression) is { } measured ? quantities.Of($"length of {measured}", IrText.AsWritten(expression)) : null;
        }

        LinearTerm? Shared(Binary halved, Rounding how)
        {
            if (DividedBy(halved) is not { } divisor || Linear(halved.Left, values, quantities) is not { } dividend) return null;
            var by = new Rational(divisor, 1);
            var quotient = quantities.Fresh($"({IrText.AsWritten(halved)})");
            quantities.IsWorkedOutFrom(quotient, dividend);

            if (how == Rounding.ToNearest)
            {
                // Within a half either way; one exactly between two goes to the even one, so 0.5 is 0 and 1.5 is 2.
                var twice = new Rational(2, 1);
                quantities.Facts.Add(Constraint.AtMost(quotient * by * twice, dividend * twice + LinearTerm.Of(by)));
                quantities.Facts.Add(Constraint.AtMost(dividend * twice, quotient * by * twice + LinearTerm.Of(by)));
                quantities.OfTheStatesLookedAt.Add(Constraint.Same(quotient, quantities.Fresh("half of the rounded number") * twice));
                return quotient;
            }

            quantities.Facts.Add(Constraint.AtMost(quotient * by, dividend));
            quantities.Facts.Add(Constraint.AtMost(dividend, quotient * by + LinearTerm.Of(by - Rational.One)));
            // Java, C and C# round towards zero, which is flooring only for what is not negative.
            if (!IsPython || halved.Operator != BinaryOperator.FloorDivide) quantities.Facts.Add(Constraint.AtLeast(dividend, LinearTerm.Of(0)));
            return quotient;
        }
    }

    /// <summary>
    /// The function with each loop and each store in one form, whichever its language's reader gives: <c>low = middle;</c> as a
    /// statement that stores, where C, C++ and JavaScript write a value that stores too, and <c>for low &lt; high { }</c> as the
    /// while loop it is.
    /// </summary>
    private static IrFunction Plainly(IrFunction written) =>
        IrWalk.Statements(written.Body).Any(statement => !ReferenceEquals(InOneForm(statement), statement)) ? new IrRewrite(expression => expression, InOneForm).Function(written) : written;

    private static Stmt InOneForm(Stmt statement) => statement switch
    {
        Evaluate { Value: AssignValue { Target: Name } stored } => new Assign(stored.Span, stored.Target, stored.Value),
        For { Setup: [], Step: [], Condition: { } holds } loop => new While(loop.Span, holds, loop.Body, []),
        _ => statement,
    };

    private static bool StoresWithin(Expr expression) => expression is AssignValue || IrWalk.Children(expression).Any(StoresWithin);

    private enum Rounding { Down, ToNearest }

    /// <summary>Whether <c>/</c> gives a whole number for two whole numbers: 7 / 2 is 3.5 in Python, JavaScript, PowerShell and PHP.</summary>
    private bool DividesWholeNumbers => language is not (SourceLanguage.Python or SourceLanguage.JavaScript or SourceLanguage.PowerShell or SourceLanguage.Php);

    /// <summary>The whole number above 0 a division is by, written out - 2, or 2.0 - or null.</summary>
    private static long? DividedBy(Expr expression) => expression switch
    {
        Binary { Operator: BinaryOperator.Divide or BinaryOperator.FloorDivide, Right: Literal { Kind: LiteralKind.Integer, Value: var whole } } when Convert.ToInt64(whole) > 0 => Convert.ToInt64(whole),
        Binary { Operator: BinaryOperator.Divide, Right: Literal { Kind: LiteralKind.Real, Value: var written } } when Convert.ToDouble(written) is >= 1 and <= 1e6 and var real && real == Math.Floor(real) => (long)real,
        _ => null,
    };

    /// <summary>What is made a whole number, and how: the inside of int(...), Math.floor(...) and (int) (...), or null.</summary>
    private (Expr Inner, Rounding How)? Rounded(Expr expression) => expression switch
    {
        Call { Callee: Member { Target: Name { Identifier: "Math" or "math" }, MemberName: "floor" or "Floor" or "trunc" or "Truncate" }, Arguments: [{ Value: var inner }] } => (inner, Rounding.Down),
        Call { Callee: Name { Identifier: "int" }, Arguments: [{ Value: var inner }] } when IsPython => (inner, Rounding.Down),
        Call { Callee: Name { Identifier: "\\floor" }, Arguments: [{ Value: var inner }] } => (inner, Rounding.Down),
        Binary { Operator: BinaryOperator.BitOr, Left: var inner, Right: Literal { Kind: LiteralKind.Integer, Value: 0L } } when language == SourceLanguage.JavaScript => (inner, Rounding.Down),
        Cast { Type.Name: "int" or "long" or "uint" or "ulong", Value: var inner } => (inner, IsPowerShell ? Rounding.ToNearest : Rounding.Down),
        _ => null,
    };

    /// <summary>The function's variables declared to hold decimals, or first given one.</summary>
    private readonly HashSet<string> _decimals = DecimalsOf(written);

    private static HashSet<string> DecimalsOf(IrFunction function)
    {
        var decimals = function.Parameters.Where(parameter => IsDecimal(parameter.Type)).Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var declared in IrWalk.Statements(function.Body).OfType<Declare>())
            if (IsDecimal(declared.Type) || declared.Type.IsUnknown && declared.Initial is { } initial && IsDecimal(initial, decimals)) decimals.Add(declared.Variable);
        return decimals;
    }

    /// <summary>The function's variables declared of a type with no numbers below 0: C#'s uint, Go's uint, C's size_t, Rust's usize.</summary>
    private readonly HashSet<string> _neverBelowZero =
    [
        .. written.Parameters.Where(parameter => HasNoNumbersBelowZero(parameter.Type, language)).Select(parameter => parameter.Name),
        .. IrWalk.Statements(written.Body).OfType<Declare>().Where(declared => HasNoNumbersBelowZero(declared.Type, language)).Select(declared => declared.Variable),
    ];

    private static bool HasNoNumbersBelowZero(IrType type, SourceLanguage language) =>
        type.Name is "uint" or "ulong" or "ushort" or "UInt16" or "UInt32" or "UInt64" or "u8" or "u16" or "u32" or "u64" or "u128" or "usize" || type.Name == "byte" && language != SourceLanguage.Java;

    private static bool IsDecimal(IrType type) => type.Name is "double" or "float" or "decimal" or "float64" or "float32" or "long double" or "Double" or "Float";

    /// <summary>Whether a value is said to be a decimal, by a type it is given or by one it is worked out from.</summary>
    private static bool IsDecimal(Expr expression, IReadOnlySet<string> decimals) => expression switch
    {
        Literal { Kind: LiteralKind.Real } => true,
        Name { Identifier: var name } => decimals.Contains(name),
        Cast { Type: var type } => IsDecimal(type),
        Unary { Operand: var operand } => IsDecimal(operand, decimals),
        Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply or BinaryOperator.Divide } worked => IsDecimal(worked.Left, decimals) || IsDecimal(worked.Right, decimals),
        _ => false,
    };

    /// <summary>
    /// That what the function is not handed holds something. Nothing says that it does not - a field's array is as long as the code
    /// that made it has it - so a state the loop can only be in where it is empty is not known to come about.
    /// </summary>
    private IEnumerable<Constraint> NotEmpty(Quantities quantities) => quantities.Measured
        .Where(measured => function.Parameters.All(parameter => parameter.Name != measured.Collection) || Given(measured.Collection))
        .Select(measured => Constraint.AtLeast(measured.Length, LinearTerm.Of(1)));

    private bool Given(string name) => IrWalk.Statements(function.Body).SelectMany(Given).Any(given => given.Name == name);

    /// <summary>The collection an expression measures: len(a), a.length, a.Length, a.size(), a.Count, a.length().</summary>
    private static string? LengthOf(Expr expression) => expression switch
    {
        Call { Callee: Name { Identifier: "len" }, Arguments: [{ Value: Name { Identifier: var measured } }] } => measured,
        Member { Target: Name { Identifier: var measured }, MemberName: "length" or "Length" or "Count" } => measured,
        Call { Callee: Member { Target: Name { Identifier: var measured }, MemberName: "size" or "length" }, Arguments.Count: 0 } => measured,
        _ => null,
    };

    /// <summary>
    /// Settles constraints over whole numbers. A strict a &lt; b is first tightened to a ≤ b - 1, which over whole numbers
    /// says the same, and lets the reals already see a contradiction that branching on fractions would chase for ever.
    /// </summary>
    private SolverResult Solve(IEnumerable<Constraint> constraints) => _solver.Check(constraints.Select(Tightened).ToList(), _ => true);

    private static Constraint Tightened(Constraint constraint) =>
        constraint.Relation == SolverRelation.Less && constraint.Term.Constant.IsInteger && constraint.Term.Coefficients.Values.All(c => c.IsInteger)
            ? new Constraint(constraint.Term + LinearTerm.Of(1), SolverRelation.LessOrEqual)
            : constraint;

    /// <summary>A term in the code's own words: len(a) - 1, n + 2.</summary>
    private static string Shown(LinearTerm term, Quantities quantities)
    {
        var parts = new List<string>();

        foreach (var (symbol, coefficient) in term.Coefficients)
        {
            var name = quantities.ShownAs(symbol);
            var magnitude = coefficient.Sign < 0 ? -coefficient : coefficient;
            var written = magnitude == Rational.One ? name : $"{magnitude} * {name}";
            parts.Add(parts.Count == 0 ? (coefficient.Sign < 0 ? "-" + written : written) : (coefficient.Sign < 0 ? "- " + written : "+ " + written));
        }

        if (!term.Constant.IsZero || parts.Count == 0)
        {
            var constant = term.Constant;
            parts.Add(parts.Count == 0 ? constant.ToString() : constant.Sign < 0 ? $"- {-constant}" : $"+ {constant}");
        }

        return string.Join(" ", parts);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Counted loops: the counter tied to its limit.

    /// <summary>A loop whose counter moves by one through every value from its first to its last, and the statements that see each value.</summary>
    private sealed record CountedLoop(Stmt Loop, string Counter, Expr? First, Expr Limit, bool Inclusive, int Step, IReadOnlyList<Stmt> Body);

    private CountedLoop? Counted(Stmt statement)
    {
        switch (statement)
        {
            // for i in range(stop), range(start, stop), range(start, stop, 1): the counter never reaches stop.
            case ForEach { Target: Name { Identifier: var counter }, Items: Call { Callee: Name { Identifier: "range" }, Arguments: var arguments } } loop when IsPython:
                var (first, stop) = arguments.Count switch
                {
                    1 => ((Expr?)new Literal(loop.Span, LiteralKind.Integer, 0L), arguments[0].Value),
                    2 => (arguments[0].Value, arguments[1].Value),
                    3 when arguments[2].Value is Literal { Kind: LiteralKind.Integer, Value: 1L } => (arguments[0].Value, arguments[1].Value),
                    _ => ((Expr?)null, (Expr?)null),
                };
                return stop is null || Assigned(loop.Body, counter) ? null : new CountedLoop(loop, counter, first, stop, Inclusive: false, Step: 1, loop.Body);

            // for (int i = first; i < limit; i++), and the loops that count down with > and >=.
            case For { Condition: Binary { Left: Name { Identifier: var counter } } condition } loop when Stepping(loop.Step, counter) is { } step:
                var upward = condition.Operator is BinaryOperator.Less or BinaryOperator.LessOrEqual;
                var downward = condition.Operator is BinaryOperator.Greater or BinaryOperator.GreaterOrEqual;
                if (!(upward && step > 0 || downward && step < 0) || Assigned(loop.Body, counter)) return null;

                var start = loop.Setup.Select(s => s switch
                {
                    Declare { Variable: var declared, Initial: { } initial } when declared == counter => initial,
                    Assign { Target: Name { Identifier: var assigned }, Value: var value, Compound: null } when assigned == counter => value,
                    _ => null,
                }).LastOrDefault(e => e is not null);

                var inclusive = condition.Operator is BinaryOperator.LessOrEqual or BinaryOperator.GreaterOrEqual;
                return new CountedLoop(loop, counter, start, KeptFor(loop, condition.Right), inclusive, step, loop.Body);

            // while i < limit: ... i += 1 - the step last in the body, so everything before it sees that time round's value.
            case While { TestsFirst: true, Condition: Binary { Left: Name { Identifier: var counter } } condition } loop
                when loop.Body.Count > 1 && Stepping([loop.Body[^1]], counter) is { } whileStep:
                var whileUpward = condition.Operator is BinaryOperator.Less or BinaryOperator.LessOrEqual;
                var whileDownward = condition.Operator is BinaryOperator.Greater or BinaryOperator.GreaterOrEqual;
                var before = loop.Body.Take(loop.Body.Count - 1).ToList();
                if (!(whileUpward && whileStep > 0 || whileDownward && whileStep < 0) || Assigned(before, counter)) return null;

                var entered = BlockBefore(function.Body, loop)?.LastOrDefault(s => Gives(s, counter)) switch
                {
                    Assign { Compound: null, Value: var value } => value,
                    Declare { Initial: { } initial } => initial,
                    _ => null,
                };

                var whileInclusive = condition.Operator is BinaryOperator.LessOrEqual or BinaryOperator.GreaterOrEqual;
                return new CountedLoop(loop, counter, entered, condition.Right, whileInclusive, whileStep, before);

            default:
                return null;
        }
    }

    /// <summary>
    /// What a loop's limit was worked out from, where it was worked out once before the loop: marks.count, for Swift's
    /// <c>0...marks.count</c> and Kotlin's <c>0..marks.size</c>. Something the loop itself changes is not the same any more.
    /// </summary>
    private Expr KeptFor(For loop, Expr limit) =>
        limit is Name { Identifier: var name } && MadeNames.IsMade(name) &&
        IrWalk.Statements(function.Body).OfType<Declare>().Where(declared => declared.Variable == name).ToList() is [{ Initial: { } value }] &&
        IrWalk.Names(value).All(used => !Assigned(loop.Body, used) && !Changed(loop.Body, used))
            ? value
            : limit;

    /// <summary>The loop's step, when it is the counter moving by exactly one: i++, i--, i += 1, i -= 1, i = i + 1.</summary>
    private static int? Stepping(IReadOnlyList<Stmt> steps, string counter) => steps is [var only] ? only switch
    {
        Assign { Target: Name { Identifier: var name }, Compound: { } op, Value: Literal { Kind: LiteralKind.Integer, Value: 1L } } when name == counter =>
            op == BinaryOperator.Add ? 1 : op == BinaryOperator.Subtract ? -1 : null,
        Assign { Target: Name { Identifier: var name }, Compound: null, Value: Binary { Left: Name { Identifier: var read }, Right: Literal { Kind: LiteralKind.Integer, Value: 1L } } sum }
            when name == counter && read == counter => sum.Operator == BinaryOperator.Add ? 1 : sum.Operator == BinaryOperator.Subtract ? -1 : null,
        _ => null,
    } : null;

    private static bool Assigned(IReadOnlyList<Stmt> body, string name) =>
        IrWalk.Statements(body).Any(s => s switch
        {
            Assign { Target: Name { Identifier: var target } } => target == name,
            Declare { Variable: var declared } => declared == name,
            ForEach { Target: Name { Identifier: var target } } => target == name,
            _ => false,
        }) || IrWalk.Statements(body).SelectMany(IrWalk.Expressions).Any(e => AssignsInside(e, name));

    private static bool AssignsInside(Expr expression, string name) =>
        expression is AssignValue { Target: Name { Identifier: var target } } && target == name || IrWalk.Children(expression).Any(child => AssignsInside(child, name));

    /// <summary>
    /// Indexes in a counted loop that are outside the collection on its first or last time round. Only a loop that always
    /// runs to its end counts - no break, continue or return can cut it short - and only an index the body reads every time
    /// round, into a collection nothing in the loop changes.
    /// </summary>
    private void OutsideTheCollection(CountedLoop loop)
    {
        if (IrWalk.Statements(loop.Body).Any(s => s is Break or Continue or Return or Throw)) return;

        // An array of PHP's or Bash's has whatever keys it was given, and one that is not there gives null, or nothing.
        if (language is SourceLanguage.Php or SourceLanguage.Bash) return;

        foreach (var statement in loop.Body)
        {
            if (statement is If or While or For or ForEach or Switch or Try) continue;

            foreach (var access in IrWalk.Expressions(statement).SelectMany(Accesses))
            {
                // PowerShell gives $null for an item past the end: only setting one is an error, and only an array's certainly is this one.
                if (IsPowerShell && !(statement is Assign { Target: var written } && ReferenceEquals(written, access.Whole) && IsAnArray(access.Collection))) continue;
                if (Changed(loop.Body, access.Collection) || IsKeyed(access.Collection)) continue;
                Settle(loop, access);
            }
        }
    }

    /// <summary>
    /// An index read: the collection, the index expression, whether it is read by a method - list.get(i) - rather than a[i],
    /// and the tests it waits on: the read happens only when each of them comes out as its guard says.
    /// </summary>
    private sealed record Access(Expr Whole, string Collection, Expr Index, bool ByMethod, IReadOnlyList<Guard> Guards);

    /// <summary>A test an index read waits on: <c>c</c> in <c>c ? a[i] : b</c> must be true, and false for a read in the other branch.</summary>
    private sealed record Guard(Expr Test, bool Holds);

    private IEnumerable<Access> Accesses(Expr expression) => Accesses(expression, []);

    private IEnumerable<Access> Accesses(Expr expression, IReadOnlyList<Guard> guards)
    {
        switch (expression)
        {
            case Opaque { What: "lambda expression" or "lambda" }:
                yield break;

            // Only the branch the test chooses is evaluated - i > 0 ? a[i - 1] : 0, a[i - 1] if i > 0 else 0 - and the right of
            // && or || only when the left has not already settled the answer.
            case Conditional choice:
                foreach (var inner in Accesses(choice.Test, guards)) yield return inner;
                foreach (var inner in Accesses(choice.WhenTrue, [.. guards, new Guard(choice.Test, Holds: true)])) yield return inner;
                foreach (var inner in Accesses(choice.WhenFalse, [.. guards, new Guard(choice.Test, Holds: false)])) yield return inner;
                yield break;

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or } logical:
                foreach (var inner in Accesses(logical.Left, guards)) yield return inner;
                foreach (var inner in Accesses(logical.Right, [.. guards, new Guard(logical.Left, Holds: logical.Operator == BinaryOperator.And)])) yield return inner;
                yield break;

            case ElementAccess { Target: Name { Identifier: var collection }, Key: var index } element:
                yield return new Access(element, collection, index, ByMethod: false, guards);
                break;

            case Call { Callee: Member { Target: Name { Identifier: var collection }, MemberName: "get" or "charAt" }, Arguments: [{ Value: var index }] } read
                when language == SourceLanguage.Java:
                yield return new Access(read, collection, index, ByMethod: true, guards);
                break;
        }

        foreach (var child in IrWalk.Children(expression))
            foreach (var inner in Accesses(child, guards)) yield return inner;
    }

    /// <summary>
    /// What a guard is known to need, as constraints: each comparison of an and that must hold, or of an or that must not;
    /// a single comparison that must not hold, turned round. A part that is not linear arithmetic says nothing - the read is
    /// then followed as if that part were not there.
    /// </summary>
    private List<Constraint> Needs(Guard guard, Func<string, LinearTerm?> values, Quantities quantities)
    {
        var needed = new List<Constraint>();

        void Add(Expr test, bool holds)
        {
            switch (test)
            {
                case Binary { Operator: BinaryOperator.And } both when holds:
                    Add(both.Left, true);
                    Add(both.Right, true);
                    return;

                case Binary { Operator: BinaryOperator.Or } either when !holds:
                    Add(either.Left, false);
                    Add(either.Right, false);
                    return;

                case Unary { Operator: UnaryOperator.Not, Operand: var negated }:
                    Add(negated, !holds);
                    return;
            }

            if (Condition(test, values, quantities) is [var single]) needed.Add(holds ? single : single.Negated());
        }

        Add(guard.Test, guard.Holds);
        return needed;
    }

    /// <summary>Whether anything in the loop could change how long the collection is: a new value, a method that adds or removes, or handing it to code that might.</summary>
    private bool Changed(IReadOnlyList<Stmt> body, string collection) =>
        Assigned(body, collection) ||
        IrWalk.Statements(body).SelectMany(IrWalk.Expressions).SelectMany(Effects.CallsIn).Any(call =>
        {
            var changesIt = call.Callee is Member { Target: Name { Identifier: var receiver }, MemberName: var method } && receiver == collection &&
                            (Effects.Adding.Contains(method) || Effects.Removing.Contains(method));
            var handsItOn = call.Arguments.Any(a => a.Value is Name { Identifier: var passed } && passed == collection) && !IsHarmless(call);
            return changesIt || handsItOn;
        });

    /// <summary>A dictionary or map, indexed by key rather than by position - where a missing key is a different failure.</summary>
    private bool IsKeyed(string collection)
    {
        static bool Keyed(string type) => type.Contains("Map", StringComparison.Ordinal) || type.Contains("Dictionary", StringComparison.Ordinal) || type == "dict";

        return function.Parameters.Any(p => p.Name == collection && Keyed(p.Type.Name)) || IrWalk.Statements(function.Body).Any(s => s switch
        {
            Assign { Target: Name { Identifier: var name }, Value: CollectionLiteral { Kind: CollectionKind.Dictionary } or Call { Callee: Name { Identifier: "dict" } } } =>
                name == collection,
            Declare { Variable: var name, Type.Name: var type } => name == collection && Keyed(type),
            _ => false,
        });
    }

    /// <summary>
    /// Asks the solver whether the index is outside the collection whenever the counter is at its highest - on the last
    /// time round counting up, the first counting down - for every length the collection could have, provided the loop
    /// runs at all; and, in Java and C#, whether it is below zero whenever the counter is at its lowest.
    /// </summary>
    /// <remarks>
    /// A read that waits on tests - i > 0 ? a[i - 1] : 0 - counts there only if the tests hold there whatever the lengths
    /// are. Where they rule that time round out, the counter is put where they first let the read through instead - i is
    /// 1 for i > 0 - and the index asked about there: i > 0 ? a[i - 2] : 0 still fails, one time round later.
    /// </remarks>
    private void Settle(CountedLoop loop, Access access)
    {
        var quantities = new Quantities();
        LinearTerm? Values(string name) => quantities.Of(name);

        if (Linear(access.Index, Values, quantities) is not { } index) return;
        if (quantities.NumberOf(loop.Counter) is not { } counterSymbol || !index.Symbols.Contains(counterSymbol)) return;
        if (Linear(loop.Limit, Values, quantities) is not { } limit) return;

        var counter = LinearTerm.Symbol(counterSymbol);
        var length = quantities.Of($"length of {access.Collection}", LengthShown(access));
        var needs = access.Guards.SelectMany(guard => Needs(guard, Values, quantities)).ToList();

        // The counter's value on the loop's last time round: one short of the limit for < and >, the limit itself for <= and >=.
        var last = loop.Inclusive ? limit : limit - LinearTerm.Of(loop.Step);
        var first = loop.First is { } start ? Linear(start, Values, quantities) : null;

        var (highest, lowest) = loop.Step > 0 ? (last, first) : (first, last);
        var (highWhen, lowWhen) = loop.Step > 0 ? ("last", "first") : ("first", "last");
        var runs = first is null ? [] : loop.Step > 0 ? new[] { Constraint.AtMost(first, last) } : [Constraint.AtLeast(first, last)];

        List<Constraint> At(LinearTerm value) => [.. quantities.Facts, .. runs, Constraint.Same(counter, value)];

        // Outside there: the counter can be there, every test the read waits on holds there whatever else is, and no
        // length the collection could have takes the index inside.
        bool OutsideAt(List<Constraint> at, Constraint inside) =>
            Solve(at).IsSatisfiable && needs.All(need => Solve([.. at, need.Negated()]).IsUnsatisfiable) && Solve([.. at, inside]).IsUnsatisfiable;

        // Where the tests first let the read through, looking from the highest end or the lowest: a value the loop goes
        // through, the counter being there only when the collection is long enough for the loop to get there.
        LinearTerm? GuardedEdge(bool fromHighest, Constraint inside)
        {
            if (needs.Count == 0 || highest is null || lowest is null) return null;

            foreach (var edge in Edges(needs, counterSymbol, fromHighest).Distinct())
            {
                List<Constraint> at = [.. At(edge), Constraint.AtLeast(counter, lowest), Constraint.AtMost(counter, highest)];
                if (OutsideAt(at, inside)) return edge;
            }

            return null;
        }

        if (highest is not null)
        {
            var inside = Constraint.AtMost(index, length - LinearTerm.Of(1));
            if (OutsideAt(At(highest), inside))
            {
                ReportIndex(loop, access, highest, index, quantities, highWhen, pastTheEnd: true);
                return;
            }

            if (GuardedEdge(fromHighest: true, inside) is { } edge)
            {
                ReportIndex(loop, access, edge, index, quantities, null, pastTheEnd: true);
                return;
            }
        }

        // A negative index counts back from the end in Python and PowerShell, so only Java, C and C# fail below zero.
        if (!IsPython && !IsPowerShell && lowest is not null)
        {
            var inside = Constraint.AtLeast(index, LinearTerm.Of(0));
            if (OutsideAt(At(lowest), inside))
                ReportIndex(loop, access, lowest, index, quantities, lowWhen, pastTheEnd: false);
            else if (GuardedEdge(fromHighest: false, inside) is { } edge)
                ReportIndex(loop, access, edge, index, quantities, null, pastTheEnd: false);
        }
    }

    /// <summary>
    /// The counter's values at which the given constraints stop ruling a value out, looking from the highest end or the
    /// lowest: i ≤ n - 2 from the highest gives n - 2, i > 0 from the lowest gives 1, and i ≠ 0 gives 1 from the lowest
    /// and -1 from the highest. Only constraints in which the counter appears once, plainly, give one.
    /// </summary>
    private static IEnumerable<LinearTerm> Edges(IEnumerable<Constraint> constraints, int counterSymbol, bool fromHighest)
    {
        foreach (var constraint in constraints.Select(Tightened))
        {
            if (!constraint.Term.Coefficients.TryGetValue(counterSymbol, out var coefficient) || !(coefficient == Rational.One || coefficient == -Rational.One)) continue;

            // coefficient · counter + rest compared with 0, so the counter's own edge is -rest / coefficient, which is -rest · coefficient for ±1.
            var rest = constraint.Term - LinearTerm.Symbol(counterSymbol) * coefficient;
            var edge = -rest * coefficient;

            switch (constraint.Relation)
            {
                // counter ≤ edge for a positive coefficient, counter ≥ edge for a negative one.
                case SolverRelation.LessOrEqual when coefficient.Sign > 0 == fromHighest:
                case SolverRelation.Equal:
                    yield return edge;
                    break;

                case SolverRelation.NotEqual:
                    yield return fromHighest ? edge - LinearTerm.Of(1) : edge + LinearTerm.Of(1);
                    break;
            }
        }
    }

    /// <summary>How the language writes the collection's length: len(a), a.length, a.size(), a.Length.</summary>
    private string LengthShown(Access access) => language switch
    {
        SourceLanguage.Python => $"len({IrText.AsWritten(access.Collection)})",
        SourceLanguage.Java => access.ByMethod ? $"{IrText.AsWritten(access.Collection)}.size()" : $"{IrText.AsWritten(access.Collection)}.length",
        SourceLanguage.Kotlin => $"{IrText.AsWritten(access.Collection)}.{(IsText(access.Collection) ? "length" : "size")}",
        SourceLanguage.PowerShell => $"{IrText.AsWritten(access.Collection)}.Count",
        SourceLanguage.Swift => $"{IrText.AsWritten(access.Collection)}.count",
        SourceLanguage.Php => $"count({IrText.AsWritten(access.Collection)})",
        SourceLanguage.Rust => $"{IrText.AsWritten(access.Collection)}.len()",
        _ => $"{IrText.AsWritten(access.Collection)}.Length",
    };

    /// <summary>Whether a name of the function is a text: given one written out, or declared as a String.</summary>
    private bool IsText(string name) =>
        function.Parameters.Any(parameter => parameter.Name == name && parameter.Type.Name == "String") ||
        IrWalk.Statements(function.Body).OfType<Declare>().Any(made => made.Variable == name && (made.Type.Name == "String" || made.Initial is Literal { Kind: LiteralKind.Text }));

    /// <param name="when">Which time round the loop it is - first or last - or null for where the read's tests first let it through.</param>
    private void ReportIndex(CountedLoop loop, Access access, LinearTerm counterValue, LinearTerm index, Quantities quantities, string? when, bool pastTheEnd)
    {
        var counterSymbol = quantities.NumberOf(loop.Counter)!.Value;
        var position = index - LinearTerm.Symbol(counterSymbol) * index.Coefficients[counterSymbol] + counterValue * index.Coefficients[counterSymbol];

        var failure = (language, access.ByMethod) switch
        {
            (SourceLanguage.Python, _) => "IndexError",
            (SourceLanguage.Java, true) => "an IndexOutOfBoundsException",
            (SourceLanguage.Java, false) => "an ArrayIndexOutOfBoundsException",
            (SourceLanguage.CSharp, _) => "an IndexOutOfRangeException",
            (SourceLanguage.Kotlin, _) => IsText(access.Collection) ? "a StringIndexOutOfBoundsException"
                : Failures.OutsideOf(language, AbstractChecks.DeclaredTypes(function).GetValueOrDefault(access.Collection)).Failure,
            (SourceLanguage.PowerShell or SourceLanguage.Go or SourceLanguage.Rust or SourceLanguage.Swift, _) => Failures.OutsideTheList(language),
            _ => "undefined behaviour - reading memory outside the array",
        };

        var side = pastTheEnd ? $"past the end of `{IrText.AsWritten(access.Collection)}`" : $"before the start of `{IrText.AsWritten(access.Collection)}`";

        if (when is null)
        {
            var tests = string.Join(" and ", access.Guards.Select(guard => $"`{IrText.AsWritten(guard.Test)}` being {(guard.Holds ? "true" : "false")}"));
            var check = pastTheEnd ? "against the length" : "is not negative";
            report(new AnalysisFinding("analysis-index-out-of-range", access.Whole.Span,
                $"Even with {tests}, `{IrText.AsWritten(access.Whole)}` is read when `{IrText.AsWritten(loop.Counter)}` is `{Shown(counterValue, quantities)}`, where it asks for position " +
                $"`{Shown(position, quantities)}` - {side} - and fails with {failure}. Check the index itself {check} before reading",
                Severity.Error, Confidence.Likely, FindingKind.Runtime, AbstractChecks.FoundBy));
            return;
        }

        var advice = pastTheEnd
            ? "Stop the loop one sooner, or check the index against the length before reading"
            : "Start the loop one later, or check the index is not negative before reading";

        report(new AnalysisFinding("analysis-index-out-of-range", access.Whole.Span,
            $"On the {when} time round the loop, `{IrText.AsWritten(loop.Counter)}` is `{Shown(counterValue, quantities)}`, so `{IrText.AsWritten(access.Whole)}` asks for position " +
            $"`{Shown(position, quantities)}` - {side} - and fails with {failure}. {advice}",
            Severity.Error, Confidence.Likely, FindingKind.Runtime, AbstractChecks.FoundBy));
    }

    // ---------------------------------------------------------------------------------------------------------------
    // While loops: inductive invariants, and a state one time round leaves unchanged.

    /// <summary>One way through a loop body: the conditions it takes, what each variable ends as, what it does, and whether it leaves the loop.</summary>
    private sealed record Way(List<Constraint> Conditions, Dictionary<string, LinearTerm> Values, List<string> Taken, bool Leaves)
    {
        /// <summary>The variables the way's tests read, which have to be the same again for the same way to be taken again.</summary>
        public IReadOnlySet<string> Tested { get; init; } = new HashSet<string>();

        /// <summary>Whether a test of the way could not be written as one the solver settles, so whether anything takes the way is not known.</summary>
        public bool HasATestNotRead { get; init; }
    }

    /// <summary>
    /// A while loop that can come back round with nothing changed. Its body is followed one time round with every variable
    /// a symbol; candidate invariants are kept only if the solver shows them inductive; then the solver looks for a state
    /// the invariants allow, where the condition holds and some way through the body leaves every variable it changes as
    /// it was. Only a loop whose condition reads the function's own variables counts: nothing else can move them on.
    /// </summary>
    private void Stuck(While loop)
    {
        // What the body gives a value - int mid = ... declares a new one every time round, which is giving it a value too.
        var changed = IrWalk.Statements(loop.Body).SelectMany(s => s switch
        {
            Assign { Target: Name { Identifier: var assigned } } => [assigned],
            Declare { Variable: var declared } => new[] { declared },
            _ => [],
        }).Distinct(StringComparer.Ordinal).ToList();
        var own = IrWalk.LocalNames(function, assigningDeclares: language.AssigningDeclares());
        var conditionNames = IrWalk.Names(loop.Condition).Distinct(StringComparer.Ordinal).Where(name => name != "len" || own.Contains(name)).ToList();

        if (changed.Count == 0 || !conditionNames.Any(changed.Contains) || !conditionNames.All(n => own.Contains(n) || LengthsIn(loop.Condition).Contains(n))) return;
        if (IrWalk.Statements(loop.Body).Any(s => s is While or For or ForEach or Try or Switch)) return;
        if (IrWalk.Statements(loop.Body).SelectMany(IrWalk.Expressions).SelectMany(Effects.CallsIn).Any(call => !IsHarmless(call))) return;
        if (IrWalk.Statements(loop.Body).SelectMany(IrWalk.Expressions).Append(loop.Condition).Any(StoresWithin)) return;

        var quantities = new Quantities();
        var start = changed.Concat(conditionNames).Distinct(StringComparer.Ordinal).ToDictionary(n => n, n => quantities.Of(n), StringComparer.Ordinal);
        LinearTerm? AtStart(string name) => start.TryGetValue(name, out var term) ? term : quantities.Of(name);

        if (Condition(loop.Condition, AtStart, quantities) is not { } holds) return;
        if (Ways(loop.Body, quantities, start) is not { Count: > 0 } ways) return;

        quantities.Facts.AddRange(start.Where(pair => _neverBelowZero.Contains(pair.Key)).Select(pair => Constraint.AtLeast(pair.Value, LinearTerm.Of(0))));
        var entry = EntryValues(loop, quantities, changed);
        LearnWhatIsNotFollowed(loop, changed, own, entry, quantities);
        var invariants = Invariants(holds, ways, quantities, start, entry);

        foreach (var way in ways.Where(w => w is { Leaves: false, HasATestNotRead: false }))
        {
            if (Deciding(way).Any(name => !way.Values[name].Equals(start[name]) && quantities.RestsOnWhatIsNotFollowed(way.Values[name])) || way.Conditions.Any(quantities.IsSettledByWhatIsNotFollowed)) continue;

            var unchanged = changed.Select(name => Constraint.Same(way.Values[name], start[name])).ToList();
            var stuck = new List<Constraint>([.. quantities.Facts, .. quantities.OfTheStatesLookedAt, .. NotEmpty(quantities), .. holds, .. invariants, .. way.Conditions, .. unchanged]);

            if (Solve(stuck) is not { IsSatisfiable: true, Model: { } model }) continue;

            var moved = conditionNames.Where(changed.Contains).ToList();
            var movedBy = moved.SelectMany(name => way.Values[name].Symbols).Select(quantities.NameOf).OfType<string>().Except(changed).Distinct(StringComparer.Ordinal).ToList();
            ReportStuck(loop, way, model, quantities, moved, movedBy, invariants, quantities);
            return;
        }

        // The variables that decide whether the loop goes round again the same way: those its condition and the way's tests read,
        // and those they are worked out from.
        HashSet<string> Deciding(Way way)
        {
            var bySymbol = start.ToDictionary(pair => pair.Value.Symbols.Single(), pair => pair.Key);
            var deciding = conditionNames.Concat(way.Tested).Where(start.ContainsKey).ToHashSet(StringComparer.Ordinal);
            for (var before = 0; before != deciding.Count;)
            {
                before = deciding.Count;
                deciding.UnionWith(deciding.SelectMany(name => quantities.RestsOn(way.Values[name])).Select(symbol => bySymbol.GetValueOrDefault(symbol)).OfType<string>().ToList());
            }

            return deciding;
        }
    }

    /// <summary>
    /// Which of the values a loop rests on are not known here, though they are not any number at all either. What a loop uses
    /// and never changes is what it was given - a step that is always 5 is 5 in every state the loop can be in - and what it
    /// does change starts as the code before it leaves it. A parameter nothing else changes, or what is typed in, can be
    /// anything; so can how long a list is. Whatever a call gives, or several lines give between them, is one number not known.
    /// </summary>
    private void LearnWhatIsNotFollowed(While loop, IReadOnlyList<string> changed, IReadOnlySet<string> own, IReadOnlyDictionary<string, LinearTerm> entry, Quantities quantities)
    {
        var within = IrWalk.Statements(loop.Body).ToHashSet<Stmt>(ReferenceEqualityComparer.Instance);
        var givenBefore = IrWalk.Statements(function.Body).Where(statement => !within.Contains(statement)).SelectMany(Given).ToLookup(each => each.Name, each => each.Value, StringComparer.Ordinal);
        var names = own.Concat(IrWalk.Statements(loop.Body).SelectMany(IrWalk.Expressions).Append(loop.Condition).SelectMany(IrWalk.Names)).Distinct(StringComparer.Ordinal).ToList();
        LinearTerm? NotChanged(string name) => changed.Contains(name) ? null : quantities.Of(name);

        var learned = changed.ToHashSet(StringComparer.Ordinal);
        for (var before = -1; before != learned.Count;)
        {
            before = learned.Count;
            foreach (var name in names.Where(name => quantities.NumberOf(name) is not null && learned.Add(name)).ToList())
            {
                if (own.Contains(name) && CanBeAnything(name)) continue;
                if (own.Contains(name) && !IsHandedOut(name) && givenBefore[name].ToList() is [{ } only] && Linear(only, NotChanged, quantities) is { } known)
                    quantities.Facts.Add(Constraint.Same(quantities.Of(name), known));
                else quantities.IsNotFollowed(name);
            }
        }

        // A fact about what is not known tells nothing more of the one than of the other.
        for (var before = -1; before != quantities.CountNotFollowed;)
        {
            before = quantities.CountNotFollowed;
            foreach (var name in learned.Where(name => !changed.Contains(name) && own.Contains(name) && !CanBeAnything(name) && givenBefore[name].ToList() is [{ } only] &&
                                                       Linear(only, NotChanged, quantities) is { } known && quantities.RestsOnWhatIsNotFollowed(known)).ToList()) quantities.IsNotFollowed(name);
        }

        foreach (var name in changed)
            if (entry.TryGetValue(name, out var starts) ? quantities.RestsOnWhatIsNotFollowed(starts) : own.Contains(name) && !CanBeAnything(name)) quantities.IsNotFollowed(name);

        bool IsHandedOut(string name) => function.AddressTaken.Contains(name) || function.Parameters.Any(parameter => parameter.Name == name && parameter.ByReference);

        bool CanBeAnything(string name) => IsReadIn(name) || givenBefore[name].ToList() is var given && given.All(value => value is not null && IsTypedIn(value)) &&
                                           (given.Count > 0 || function.Parameters.Any(parameter => parameter.Name == name) && !function.AddressTaken.Contains(name));
    }

    /// <summary>Whether C's scanf is what the variable's address is given to, and nothing else is: <c>scanf("%d", &amp;count)</c>.</summary>
    private bool IsReadIn(string name)
    {
        if (!function.AddressTaken.Contains(name)) return false;
        var everything = IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).ToList();
        var given = everything.OfType<Call>().Where(call => call.CalleeName is "scanf" or "scanf_s").SelectMany(call => call.Arguments).Select(argument => argument.Value).Count(IsItsAddress);
        return given > 0 && given == everything.Count(IsItsAddress);

        bool IsItsAddress(Expr value) => value is Opaque { What: "address of", Parts: [Name { Identifier: var taken }] } && taken == name;
    }

    /// <summary>What a statement gives which variables, and the value where it is one written out: null for one changed some other way.</summary>
    private static IEnumerable<(string Name, Expr? Value)> Given(Stmt statement)
    {
        var plainly = statement switch
        {
            Assign { Target: Name { Identifier: var target }, Compound: null, Value: var value } => [(target, value)],
            Assign { Target: var target } => IrWalk.Names(target).Select(name => (name, (Expr?)null)),
            Declare { Variable: var declared, Initial: { } initial } => [(declared, initial)],
            ForEach { Target: var each } => IrWalk.Names(each).Select(name => (name, (Expr?)null)),
            OpaqueStmt { MayAssign: var names } => names.Select(name => (name, (Expr?)null)),
            Using { Variable: { } used } => IrWalk.Names(used).Select(name => (name, (Expr?)null)),
            _ => (IEnumerable<(string, Expr?)>)[],
        };

        return plainly.Concat(IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<AssignValue>().SelectMany(stored => IrWalk.Names(stored.Target)).Select(name => (name, (Expr?)null)));
    }

    /// <summary>Whether a value is what someone types as the program runs, or a number made of it: <c>int(input())</c>.</summary>
    private bool IsTypedIn(Expr value) => value switch
    {
        _ when Dynamic.InputsToTry.Asks(value, language) => true,
        Opaque { What: var what } => what.StartsWith("typed ", StringComparison.Ordinal),
        Cast { Value: var inner } => IsTypedIn(inner),
        Call { CalleeName: "int" or "float" or "Parse" or "ToInt32" or "ToInt64" or "parseInt" or "parseDouble" or "parseLong", Arguments: [{ Value: var inner }] } => IsTypedIn(inner),
        _ => false,
    };

    /// <summary>The collections a condition measures - len(a) - whose lengths the loop body cannot change, having no calls that could.</summary>
    private static HashSet<string> LengthsIn(Expr condition)
    {
        var measured = new HashSet<string>(StringComparer.Ordinal);

        void Visit(Expr expression)
        {
            if (LengthOf(expression) is { } collection) measured.Add(collection);
            foreach (var child in IrWalk.Children(expression)) Visit(child);
        }

        Visit(condition);
        return measured;
    }

    /// <summary>A condition as constraints: a comparison of linear terms, or several joined with and. Null for anything else.</summary>
    private List<Constraint>? Condition(Expr condition, Func<string, LinearTerm?> values, Quantities quantities)
    {
        if (condition is Binary { Operator: BinaryOperator.And } both)
            return Condition(both.Left, values, quantities) is { } left && Condition(both.Right, values, quantities) is { } right ? [.. left, .. right] : null;

        if (condition is not Binary comparison || Linear(comparison.Left, values, quantities) is not { } a || Linear(comparison.Right, values, quantities) is not { } b) return null;

        return comparison.Operator switch
        {
            BinaryOperator.Less => [Constraint.Below(a, b)],
            BinaryOperator.LessOrEqual => [Constraint.AtMost(a, b)],
            BinaryOperator.Greater => [Constraint.Above(a, b)],
            BinaryOperator.GreaterOrEqual => [Constraint.AtLeast(a, b)],
            BinaryOperator.NotEqual => [Constraint.Different(a, b)],
            BinaryOperator.Equal => [Constraint.Same(a, b)],
            _ => null,
        };
    }

    /// <summary>
    /// The states in which a test comes out one way, each as constraints that all hold: <c>a and b</c> fails where a fails, and
    /// where a holds and b fails. Null for a test the solver has no words for.
    /// </summary>
    private List<List<Constraint>>? Cases(Expr test, bool holds, Func<string, LinearTerm?> values, Quantities quantities)
    {
        switch (test)
        {
            case Unary { Operator: UnaryOperator.Not, Operand: var denied }:
                return Cases(denied, !holds, values, quantities);

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or } both:
                var bothAreSettled = holds == (both.Operator == BinaryOperator.And);
                var first = Cases(both.Left, holds, values, quantities);
                var second = Cases(both.Right, holds, values, quantities);
                if (first is null || second is null) return null;
                if (bothAreSettled) return Together(first, second);
                return Cases(both.Left, !holds, values, quantities) is { } otherwise ? [.. first, .. Together(otherwise, second)] : null;

            case Name { Identifier: var name } when values(name) is { } truth:
                return [[holds ? Constraint.Different(truth, LinearTerm.Of(0)) : Constraint.Same(truth, LinearTerm.Of(0))]];

            case Binary comparison when Number(comparison.Left) is { } left && Number(comparison.Right) is { } right:
                Constraint? compared = comparison.Operator switch
                {
                    BinaryOperator.Less => Constraint.Below(left, right),
                    BinaryOperator.LessOrEqual => Constraint.AtMost(left, right),
                    BinaryOperator.Greater => Constraint.Above(left, right),
                    BinaryOperator.GreaterOrEqual => Constraint.AtLeast(left, right),
                    BinaryOperator.NotEqual => Constraint.Different(left, right),
                    BinaryOperator.Equal => Constraint.Same(left, right),
                    _ => null,
                };
                return compared is null ? null : [[holds ? compared : compared.Negated()]];

            default:
                return null;
        }

        static List<List<Constraint>> Together(List<List<Constraint>> one, List<List<Constraint>> other) => [.. one.SelectMany(first => other.Select(second => (List<Constraint>)[.. first, .. second]))];

        // What a list holds at a place is one value for as long as the place is the same, as nothing in such a loop writes to one.
        LinearTerm? Number(Expr side)
        {
            if (Linear(side, values, quantities) is { } worked) return worked;
            if (side is not ElementAccess { Target: Name { Identifier: var holder }, Key: var key } || Linear(key, values, quantities) is not { } place) return null;
            return quantities.Held(holder, place, IrText.AsWritten(side));
        }
    }

    /// <summary>
    /// Every way through a body, each variable's end value a linear term of the start values. A condition that is not
    /// linear leaves both ways open; a value that is not linear is a fresh unknown. Null when the body does something that
    /// cannot be followed like this.
    /// </summary>
    private List<Way>? Ways(IReadOnlyList<Stmt> body, Quantities quantities, IReadOnlyDictionary<string, LinearTerm> start)
    {
        var ways = new List<Way> { new([], new Dictionary<string, LinearTerm>(start, StringComparer.Ordinal), [], false) };

        foreach (var statement in body)
        {
            var next = new List<Way>();

            foreach (var way in ways)
            {
                if (way.Leaves)
                {
                    next.Add(way);
                    continue;
                }

                if (Follow(statement, way, quantities) is not { } followed) return null;
                next.AddRange(followed);
            }

            if (next.Count > MostWays) return null;
            ways = next;
        }

        return ways;
    }

    private List<Way>? Follow(Stmt statement, Way way, Quantities quantities)
    {
        LinearTerm? Current(string name) => way.Values.TryGetValue(name, out var term) ? term : quantities.Of(name);

        switch (statement)
        {
            case Assign { Target: Name { Identifier: var name }, Value: var value, Compound: var compound }:
                var assigned = compound is { } op ? new Binary(statement.Span, op, new Name(statement.Span, name), value) : value;
                var values = new Dictionary<string, LinearTerm>(way.Values, StringComparer.Ordinal)
                {
                    [name] = Linear(assigned, Current, quantities) ?? quantities.NotFollowed($"`{IrText.AsWritten(value)}`"),
                };
                return [way with { Values = values, Taken = [.. way.Taken, $"`{IrText.AsWritten(name)} = {IrText.AsWritten(assigned)}`"] }];

            case If branch:
                if (Ways(branch.Then, quantities, way.Values) is not { } yes || Ways(branch.Else, quantities, way.Values) is not { } no) return null;
                return [.. Taking(yes, holds: true), .. Taking(no, holds: false)];

                IEnumerable<Way> Taking(List<Way> ways, bool holds)
                {
                    var cases = Cases(branch.Condition, holds, Current, quantities);
                    return ways.SelectMany(after => (cases ?? [[]]).Select(each => after with
                    {
                        Conditions = [.. way.Conditions, .. each, .. after.Conditions],
                        Taken = [.. way.Taken, $"`{IrText.AsWritten(branch.Condition)}` being {(holds ? "true" : "false")}", .. after.Taken],
                        Tested = way.Tested.Concat(after.Tested).Concat(IrWalk.Names(branch.Condition)).ToHashSet(StringComparer.Ordinal),
                        HasATestNotRead = way.HasATestNotRead || after.HasATestNotRead || cases is null,
                    }));
                }

            case Declare { Variable: var declared, Initial: { } initial }:
                return Follow(new Assign(statement.Span, new Name(statement.Span, declared), initial), way, quantities);

            case Declare { Variable: var declared }:
                var unset = new Dictionary<string, LinearTerm>(way.Values, StringComparer.Ordinal) { [declared] = quantities.Fresh($"`{IrText.AsWritten(declared)}`") };
                return [way with { Values = unset }];

            case Break or Return or Throw:
                return [way with { Leaves = true }];

            case Evaluate:
                return [way];

            default:
                return null;
        }
    }

    /// <summary>
    /// Candidate invariants, each kept only if it is inductive: true when the loop is entered, given what the code sets
    /// just before it, and kept by every way through the body that goes round again, from any state where it and the
    /// condition hold. The candidates: the condition's relation relaxed by one step (lo ≤ hi from lo &lt; hi), and each
    /// variable's entry value as a bound below and above - of which only those its updates respect survive.
    /// </summary>
    private List<Constraint> Invariants(List<Constraint> holds, List<Way> ways, Quantities quantities,
        IReadOnlyDictionary<string, LinearTerm> start, IReadOnlyDictionary<string, LinearTerm> entry)
    {
        var entering = entry.Select(pair => Constraint.Same(start[pair.Key], pair.Value)).ToList();

        var candidates = holds.Select(condition => condition.Relation switch
            {
                SolverRelation.Less => new Constraint(condition.Term, SolverRelation.LessOrEqual),
                SolverRelation.LessOrEqual => new Constraint(condition.Term - LinearTerm.Of(1), SolverRelation.LessOrEqual),
                _ => null,
            })
            .OfType<Constraint>()
            .Concat(entry.SelectMany(pair => new[] { Constraint.AtLeast(start[pair.Key], pair.Value), Constraint.AtMost(start[pair.Key], pair.Value) }))
            .ToList();

        // Every symbol a candidate speaks of must be pinned down on entry, or its holding there cannot be shown.
        var standing = candidates.Where(candidate => Solve([.. quantities.Facts, .. entering, candidate.Negated()]).IsUnsatisfiable).ToList();

        // The candidates are proven together, as Houdini proves them: each must be kept by the body given every candidate
        // still standing, so one can lean on another - fibonacciNum >= 1 keeps fibonacciNumPrevious >= 1 the next time round,
        // and the other way about, where neither is kept on its own. One that is not kept is dropped and the rest are tried
        // again, until none is dropped; what stands then is kept by the loop as a whole.
        for (var droppedAny = true; droppedAny && standing.Count > 0;)
        {
            droppedAny = false;

            foreach (var candidate in standing.ToList())
            {
                var kept = ways.Where(w => !w.Leaves).All(way =>
                    Renamed(candidate, way.Values, start) is { } after &&
                    Solve([.. quantities.Facts, .. holds, .. standing, .. way.Conditions, after.Negated()]).IsUnsatisfiable);

                if (kept) continue;
                standing.Remove(candidate);
                droppedAny = true;
            }
        }

        return standing;
    }

    /// <summary>
    /// What the code gives the loop's variables just before it: the last plain assignment in the same block, of a value
    /// that is linear in things the loop does not change - 0, len(a), n - 1 - or in the entry values of the loop's own
    /// variables given theirs before it: fibonacciNum = fibonacciNumPrevious, just after fibonacciNumPrevious = 1, is 1.
    /// </summary>
    private Dictionary<string, LinearTerm> EntryValues(While loop, Quantities quantities, IReadOnlyList<string> changed)
    {
        var entry = new Dictionary<string, LinearTerm>(StringComparer.Ordinal);
        if (BlockBefore(function.Body, loop) is not { } before) return entry;

        var lastGiven = changed
            .Select(name => (Name: name, At: before.ToList().FindLastIndex(s => Gives(s, name))))
            .Where(given => given.At >= 0)
            .OrderBy(given => given.At);

        // In the order they are given: a loop variable's entry value is known by the time a later one is given it.
        foreach (var (name, at) in lastGiven)
        {
            var value = before[at] switch
            {
                Assign { Compound: null, Value: var assigned } => assigned,
                Declare { Initial: { } initial } => initial,
                _ => null,
            };

            LinearTerm? Known(string other) => !changed.Contains(other) ? quantities.Of(other) : entry.TryGetValue(other, out var earlier) ? earlier : null;

            if (value is not null && Linear(value, Known, quantities) is { } linear) entry[name] = linear;
        }

        return entry;
    }

    private static bool Gives(Stmt statement, string name) =>
        statement is Assign { Target: Name { Identifier: var target } } && target == name || statement is Declare { Variable: var declared } && declared == name;

    /// <summary>The statements before a loop in the block that holds it - which run, in order, every time the loop is reached.</summary>
    private static IReadOnlyList<Stmt>? BlockBefore(IReadOnlyList<Stmt> block, Stmt loop)
    {
        for (var index = 0; index < block.Count; index++)
        {
            if (ReferenceEquals(block[index], loop)) return block.Take(index).ToList();

            var inner = block[index] switch
            {
                If branch => new[] { branch.Then, branch.Else },
                While whileLoop => [whileLoop.Body, whileLoop.Else],
                For forLoop => [forLoop.Body],
                ForEach eachLoop => [eachLoop.Body, eachLoop.Else],
                Try attempt => [attempt.Body, .. attempt.Handlers.Select(h => h.Body), attempt.Else, attempt.Finally],
                Using used => [used.Body],
                Labeled labeled => [labeled.Body],
                _ => [],
            };

            foreach (var nested in inner)
                if (BlockBefore(nested, loop) is { } found) return found;
        }

        return null;
    }

    /// <summary>A constraint on the start values, restated on what one way through the body ends with.</summary>
    private static Constraint? Renamed(Constraint constraint, IReadOnlyDictionary<string, LinearTerm> ends, IReadOnlyDictionary<string, LinearTerm> start)
    {
        var term = constraint.Term;

        foreach (var (name, begin) in start)
        {
            var symbol = begin.Symbols.Single();
            if (!term.Coefficients.TryGetValue(symbol, out var coefficient)) continue;
            if (!ends.TryGetValue(name, out var end)) return null;
            term = term - begin * coefficient + end * coefficient;
        }

        return new Constraint(term, constraint.Relation);
    }

    private void ReportStuck(While loop, Way way, IReadOnlyDictionary<int, Rational> model, Quantities quantities, IReadOnlyList<string> moved,
        IReadOnlyList<string> movedBy, IReadOnlyList<Constraint> invariants, Quantities shown)
    {
        var state = moved.Concat(movedBy)
            .Select(name => quantities.NumberOf(name) is { } symbol && model.TryGetValue(symbol, out var value) ? $"`{IrText.AsWritten(name)}` is {value}" : null)
            .OfType<string>()
            .ToList();

        var when = state.Count > 0 ? $"When {Joined(state)}" : "In some state the loop can reach";
        var path = way.Taken.Count > 0 ? $", going round with {Joined(way.Taken)}" : "";
        var names = Joined(moved.Select(n => $"`{IrText.AsWritten(n)}`").ToList());
        var kept = invariants.Count > 0
            ? $" That state is one the loop can be in: it keeps {Joined(invariants.Select(i => $"`{InCodeWords(i, shown)}`").ToList())}, which the loop's own code keeps every time round."
            : "";

        report(new AnalysisFinding(StuckRule, loop.Condition.Span,
            $"{when}{path}, one time round the loop leaves {names} exactly as {(moved.Count == 1 ? "it was" : "they were")}, so the loop comes back to the same " +
            $"state and never ends.{kept} Make sure every way through the loop moves {(moved.Count == 1 ? "it" : "them")} closer to ending it",
            Severity.Error, Confidence.Likely, FindingKind.Logic, AbstractChecks.FoundBy));
    }

    /// <summary>An invariant in the code's own words: lo <= hi, lo >= 0.</summary>
    private static string InCodeWords(Constraint constraint, Quantities quantities) =>
        Readable(constraint, quantities) ?? $"{Shown(constraint.Term, quantities)} {(constraint.Relation == SolverRelation.Less ? "<" : "<=")} 0";

    /// <summary>x - y ≤ 0 read as x ≤ y, and x - c ≤ 0 as x ≤ c, where the term is that simple.</summary>
    private static string? Readable(Constraint constraint, Quantities quantities)
    {
        var positive = constraint.Term.Coefficients.Where(c => c.Value == Rational.One).Select(c => quantities.ShownAs(c.Key)).ToList();
        var negative = constraint.Term.Coefficients.Where(c => c.Value == -Rational.One).Select(c => quantities.ShownAs(c.Key)).ToList();
        if (positive.Count + negative.Count != constraint.Term.Coefficients.Count || positive.Count > 1 || negative.Count > 1) return null;

        var sign = constraint.Relation == SolverRelation.Less ? "<" : "<=";
        var left = positive.Count == 1 ? positive[0] : $"{-constraint.Term.Constant}";
        var constant = constraint.Term.Constant;

        if (positive.Count == 1 && negative.Count == 1)
            return constant.IsZero ? $"{positive[0]} {sign} {negative[0]}" : $"{positive[0]} {sign} {negative[0]} {(constant.Sign < 0 ? "+" : "-")} {(constant.Sign < 0 ? -constant : constant)}";
        if (positive.Count == 1) return $"{positive[0]} {sign} {-constant}";
        if (negative.Count == 1) return $"{negative[0]} {(sign == "<" ? ">" : ">=")} {constant}";
        return left;
    }

    private static string Joined(IReadOnlyList<string> parts) => parts.Count switch
    {
        0 => "",
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1],
    };
}
