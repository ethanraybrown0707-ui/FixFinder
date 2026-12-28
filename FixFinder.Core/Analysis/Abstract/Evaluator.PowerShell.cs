using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// What PowerShell does differently from the other languages, each rule as Windows PowerShell 5.1 was seen to do it: dividing
/// two whole numbers can give a fraction, a sum past what an int holds becomes a Double, <c>$null + 1</c> is 1, <c>.Count</c>
/// of $null is 0 and of a single value 1, comparing an array with <c>-eq</c> picks its equal items out rather than answering
/// yes or no, and a text of other kinds is turned into what the left side is. Where a value may be either side of one of these
/// rules, nothing is said of what comes of it.
/// </summary>
public sealed partial class Evaluator
{
    private bool IsPowerShell => language == SourceLanguage.PowerShell;

    /// <summary>What PowerShell goes through item by item, and what comparing with <c>-eq</c> picks items out of.</summary>
    private const ValueKind PowerShellItems = ValueKind.List | ValueKind.Tuple | ValueKind.Range;

    /// <summary>The kinds that are one value each, whatever is done with them.</summary>
    private const ValueKind PowerShellSingle = ValueKind.Numeric | ValueKind.Text;

    /// <summary>What an expression is worth by PowerShell's own rules, or null where the rules every language shares say it.</summary>
    private AbstractValue? PowerShellValue(Expr expression, AbstractState state) => expression switch
    {
        Cast cast => PowerShellCast(cast.Type.Name, Evaluate(cast.Value, state)),
        Member { MemberName: "Count" or "Length" } measured => PowerShellSize(Evaluate(measured.Target, state), measured.MemberName),
        Member field when FieldName(field) is { } named && state.Knows(named) => state[named],
        Member => AbstractValue.Unknown,
        ElementAccess => AbstractValue.Unknown,
        NextItem next => Evaluate(next.Items, state) switch
        {
            var items when items.IsOnly(ValueKind.Range) => AbstractValue.Integer(items.Number.IsEmpty ? Interval.Top : items.Number),
            var one when one.IsOnly(PowerShellSingle | ValueKind.Dictionary) => one,
            _ => AbstractValue.Unknown,
        },
        Binary { Operator: BinaryOperator.And or BinaryOperator.Or or BinaryOperator.In or BinaryOperator.NotIn or BinaryOperator.Is or BinaryOperator.IsNot } => null,
        Binary { Operator: BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.LessOrEqual or BinaryOperator.Greater
            or BinaryOperator.GreaterOrEqual } comparison => Evaluate(comparison.Left, state).IsOnly(PowerShellSingle | ValueKind.Null) ? null : AbstractValue.Unknown,
        Binary arithmetic => PowerShellArithmetic(arithmetic.Operator, Evaluate(arithmetic.Left, state), Evaluate(arithmetic.Right, state)),
        NewObject created => PowerShellNew(created, state),
        Call { Callee: Member { Target: var receiver, MemberName: var method } } call when !IsATypeName(receiver, state) && CallReturns?.Invoke(call) is null =>
            PowerShellMethod(method, Evaluate(receiver, state)),
        Opaque { What: PowerShellForms.Range, Parts: [var first, var last] } => PowerShellRange(Evaluate(first, state), Evaluate(last, state)),
        Opaque { What: PowerShellForms.ItemsOf } => AbstractValue.Sized(ValueKind.Tuple, Interval.NonNegative),
        _ => null,
    };

    /// <summary>
    /// What a caller gets of a value a function gives back. PowerShell takes an array apart as it leaves: one with nothing in it
    /// comes back as $null, and one of a single item as that item.
    /// </summary>
    public AbstractValue GivenBack(AbstractValue value) => !IsPowerShell || value.IsOnly(PowerShellSingle | ValueKind.Dictionary | ValueKind.Object | ValueKind.Null) ? value : AbstractValue.Unknown;

    /// <summary>Whether a method is called on a type - [math]::Max - which the reader writes as the type's name.</summary>
    public bool IsATypeName(Expr receiver, AbstractState state) => receiver is Name { Identifier: var name } && !name.StartsWith('$') && !state.Knows(name) && name != "this";

    private static AbstractValue PowerShellRange(AbstractValue first, AbstractValue last)
    {
        if (!first.IsOnly(ValueKind.Integer) || !last.IsOnly(ValueKind.Integer)) return AbstractValue.Sized(ValueKind.Range, new Interval(1, double.PositiveInfinity)) with { Number = Interval.Top };

        // 3..1 counts down, so the numbers lie between the two whichever is larger, and there is always at least one.
        var numbers = first.Number.Join(last.Number);
        var steps = last.Number.Subtract(first.Number);
        var count = steps.IsExact ? Interval.Exactly(Math.Abs(steps.Low) + 1)
            : steps.Low >= 0 ? new Interval(steps.Low + 1, steps.High + 1)
            : new Interval(1, double.PositiveInfinity);
        return new AbstractValue(ValueKind.Range, numbers, count);
    }

    private static AbstractValue PowerShellSize(AbstractValue measured, string asked)
    {
        if (measured.IsNull) return AbstractValue.Integer(Interval.Exactly(0));

        var there = measured.WithoutNull();
        var size = asked == "Count"
            ? there.IsOnly(PowerShellItems | ValueKind.Set | ValueKind.Dictionary) ? there.Length.Meet(Interval.NonNegative)
                : there.IsOnly(PowerShellSingle) ? Interval.Exactly(1)
                : (Interval?)null
            : there.IsOnly(ValueKind.Text | ValueKind.Tuple | ValueKind.Range) ? there.Length.Meet(Interval.NonNegative)
                : there.IsOnly(ValueKind.Numeric) ? Interval.Exactly(1)
                : null;

        if (size is not { } known) return AbstractValue.Unknown;
        return AbstractValue.Integer(measured.MayBeNull || !measured.NullnessKnown ? known.Join(Interval.Exactly(0)) : known);
    }

    private static AbstractValue PowerShellArithmetic(BinaryOperator op, AbstractValue left, AbstractValue right)
    {
        if (left.IsNumber && right.IsNumber && left.NullnessKnown && right.NullnessKnown) return PowerShellNumbers(op, left, right);
        if (op != BinaryOperator.Add) return AbstractValue.Unknown;

        if (left.IsNull) return right;
        if (left.MayBeNull || !left.NullnessKnown) return AbstractValue.Unknown;
        if (left.IsOnly(ValueKind.Text)) return AbstractValue.Text(right.IsOnly(ValueKind.Text) && right.NullnessKnown ? left.Length.Add(right.Length) : new Interval(left.Length.Low, double.PositiveInfinity));
        if (!left.IsOnly(PowerShellItems)) return AbstractValue.Unknown;

        // An array takes on every item of another, and anything else - $null too - as one item more. What comes of it is a new array.
        var added = right.IsOnly(PowerShellItems) && right.NullnessKnown ? right.Length
            : right.IsOnly(PowerShellSingle | ValueKind.Null | ValueKind.Dictionary) ? Interval.Exactly(1)
            : Interval.NonNegative;
        return AbstractValue.Sized(ValueKind.Tuple, left.Length.Add(added));
    }

    private static AbstractValue PowerShellNumbers(BinaryOperator op, AbstractValue left, AbstractValue right)
    {
        var real = ((left.Kinds | right.Kinds) & ValueKind.Real) != 0;
        var mayDivideByZero = right.Number.Contains(0);

        switch (op)
        {
            case BinaryOperator.Add:
                return PowerShellNumber(real, left.Number.Add(right.Number), left.Number, right.Number);
            case BinaryOperator.Subtract:
                return PowerShellNumber(real, left.Number.Subtract(right.Number), left.Number, right.Number.Negate());
            case BinaryOperator.Multiply:
                return PowerShellNumber(real, left.Number.Multiply(right.Number), left.Number, right.Number);

            // Dividing by a whole 0 is an error that leaves the statement undone, and what it would have changed as it was.
            case BinaryOperator.Divide or BinaryOperator.Modulo when mayDivideByZero:
                return AbstractValue.Unknown;
            case BinaryOperator.Divide:
                var divided = left.Number.Divide(right.Number);
                if (real || divided.IsExact && divided.Low != Math.Floor(divided.Low)) return AbstractValue.Real(divided);
                return divided.IsExact ? AbstractValue.Integer(divided) : new AbstractValue(ValueKind.Integer | ValueKind.Real, divided, Interval.Empty);
            case BinaryOperator.Modulo:
                return real ? AbstractValue.Real(left.Number.Modulo(right.Number, signFollowsDivisor: false)) : AbstractValue.Integer(left.Number.Modulo(right.Number, signFollowsDivisor: false));
            default:
                return AbstractValue.Unknown;
        }
    }

    /// <summary>
    /// A sum or product as PowerShell keeps it: whole while an int or a long holds it, and a Double past that. A counter with no
    /// limit going up by one is not evidence that it gets that far.
    /// </summary>
    private static AbstractValue PowerShellNumber(bool real, Interval result, Interval left, Interval right)
    {
        if (real) return AbstractValue.Real(result);

        var passesALimit = !double.IsInfinity(result.Low) && result.Low < int.MinValue || !double.IsInfinity(result.High) && result.High > int.MaxValue;
        var bothUnlimited = double.IsInfinity(left.Low) && double.IsInfinity(right.Low) || double.IsInfinity(left.High) && double.IsInfinity(right.High);
        return passesALimit || bothUnlimited ? new AbstractValue(ValueKind.Integer | ValueKind.Real, result, Interval.Empty) : AbstractValue.Integer(result);
    }

    /// <summary>
    /// A value turned into a type by writing it: [int]$text. $null becomes 0 or an empty text, a fraction the nearest whole number
    /// - 2.5 is 2 and 3.5 is 4 - and a single value an array of one. Text that is no number is an error, which leaves what the
    /// statement would have set as it was, so what is made of anything but a number is not said to be more than nothing.
    /// </summary>
    private static AbstractValue PowerShellCast(string type, AbstractValue value)
    {
        var couldFail = !(value.IsOnly(ValueKind.Numeric | ValueKind.Null) && value.NullnessKnown);
        var number = value.IsNull ? Interval.Exactly(0)
            : value.IsNumber && value.NullnessKnown ? value.Number
            : value.IsOnly(ValueKind.Numeric | ValueKind.Null) && value.NullnessKnown ? value.Number.Join(Interval.Exactly(0))
            : Interval.Top;

        switch (type)
        {
            case "int" or "long" or "short" or "byte":
                var whole = value.IsOnly(ValueKind.Integer | ValueKind.Boolean | ValueKind.Null) || double.IsInfinity(number.Low) && double.IsInfinity(number.High) ? number
                    : number.IsExact ? Interval.Exactly(Math.Round(number.Low, MidpointRounding.ToEven))
                    : new Interval(Math.Floor(number.Low), Math.Ceiling(number.High));
                return AbstractValue.Integer(whole) with { NullnessKnown = !couldFail };

            case "float" or "double" or "decimal":
                return AbstractValue.Real(number) with { NullnessKnown = !couldFail };

            case "bool":
                return Truthy(value, SourceLanguage.PowerShell) is { } truth ? new AbstractValue(ValueKind.Boolean, Interval.Exactly(truth ? 1 : 0), Interval.Empty) : AbstractValue.Boolean;

            case "string":
                return value.IsNull ? AbstractValue.Text(Interval.Exactly(0))
                    : AbstractValue.Text(value.IsOnly(ValueKind.Text) && value.NullnessKnown ? value.Length : Interval.NonNegative);

            case "tuple":
                if (value.IsNull) return value;
                var items = value.WithoutNull();
                var length = items.IsOnly(PowerShellItems) ? items.Length : items.IsOnly(PowerShellSingle | ValueKind.Dictionary) ? Interval.Exactly(1) : Interval.NonNegative;
                return AbstractValue.Sized(ValueKind.Tuple, length) with { Kinds = ValueKind.Tuple | (value.Kinds & ValueKind.Null), NullnessKnown = value.NullnessKnown && !value.IsUnknown };

            case "List" or "ArrayList":
                if (value.IsNull) return value;
                return AbstractValue.Sized(ValueKind.List, value.WithoutNull().IsOnly(PowerShellItems) ? value.Length : Interval.NonNegative) with { NullnessKnown = false };

            case "Dictionary":
                return value.IsOnly(ValueKind.Dictionary | ValueKind.Null) ? value : AbstractValue.Of(ValueKind.Dictionary) with { NullnessKnown = false };

            default:
                return AbstractValue.Unknown;
        }
    }

    /// <summary>
    /// A new object. Only what PowerShell counts as a list - an ArrayList or a List - is one; a Queue, a Stack or a HashSet is
    /// true however empty it is, so each is followed as a set is. An array made to a size has that many items.
    /// </summary>
    private AbstractValue PowerShellNew(NewObject created, AbstractState state)
    {
        var name = created.Type.Name;
        if (name == "object" || OwnTypes.Contains(name)) return AbstractValue.Of(ValueKind.Object);

        var arguments = created.Arguments.Select(a => Evaluate(a.Value, state)).ToList();
        if (name == "array")
            return AbstractValue.Sized(ValueKind.Tuple, arguments is [{ IsNumber: true } size] ? size.Number.Meet(Interval.NonNegative) : Interval.NonNegative);

        var kind = name switch
        {
            "ArrayList" or "List" or "Collection" or "ObservableCollection" => ValueKind.List,
            "Hashtable" or "Dictionary" or "SortedDictionary" or "OrderedDictionary" or "SortedList" => ValueKind.Dictionary,
            "HashSet" or "SortedSet" or "Queue" or "Stack" or "LinkedList" => ValueKind.Set,
            _ => ValueKind.Nothing,
        };

        // Some other type may be a list of its own kind, false when it is empty; all that is known is that something was made.
        if (kind == ValueKind.Nothing) return AbstractValue.Unknown with { NullnessKnown = true };

        // A number given is how much room to leave; anything else may be what to fill it with.
        return AbstractValue.Sized(kind, arguments.All(argument => argument.IsOnly(ValueKind.Integer)) ? Interval.Exactly(0) : Interval.NonNegative);
    }

    /// <summary>What a method gives back, for the few whose answer is the same kind whatever they are called on.</summary>
    private static AbstractValue PowerShellMethod(string method, AbstractValue receiver)
    {
        if (receiver.IsOnly(ValueKind.Text))
        {
            return method switch
            {
                "IndexOf" or "LastIndexOf" => AbstractValue.Integer(new Interval(-1, double.PositiveInfinity)),
                "CompareTo" => AbstractValue.Integer(Interval.Top),
                "Equals" or "Contains" or "StartsWith" or "EndsWith" => AbstractValue.Boolean,
                "Split" or "ToCharArray" => AbstractValue.Sized(ValueKind.Tuple, Interval.NonNegative),
                "Trim" or "TrimStart" or "TrimEnd" or "ToUpper" or "ToLower" or "ToUpperInvariant" or "ToLowerInvariant" or "Replace" or "Substring" or "PadLeft"
                    or "PadRight" or "Insert" or "Remove" or "ToString" => AbstractValue.Text(Interval.NonNegative),
                _ => AbstractValue.Unknown,
            };
        }

        return receiver.IsOnly(PowerShellItems | ValueKind.Set | ValueKind.Dictionary)
            ? method switch
            {
                "Contains" or "ContainsKey" or "ContainsValue" => AbstractValue.Boolean,
                "IndexOf" => AbstractValue.Integer(new Interval(-1, double.PositiveInfinity)),
                _ => AbstractValue.Unknown,
            }
            : AbstractValue.Unknown;
    }

    /// <summary>
    /// Whether PowerShell takes a value as true: a text or a list with nothing in it is false, a list of one item is as true as
    /// the item, and a list of two or more is true - @(0) is false and @(0, 0) true. A hashtable is true however empty it is.
    /// </summary>
    private static bool? PowerShellTruthOfWhatIsSeen(AbstractValue value)
    {
        if (value.IsNumber) return value.Number.IsExact ? value.Number.Low != 0 : value.Number.Contains(0) ? null : true;
        if (value.IsOnly(ValueKind.Dictionary | ValueKind.Set | ValueKind.Object | ValueKind.Function | ValueKind.Module | ValueKind.File)) return true;
        if (value.IsOnly(ValueKind.Text)) return value.Length.Low > 0 ? true : value.Length is { IsExact: true, Low: 0 } ? false : null;
        if (value.IsOnly(PowerShellItems)) return value.Length.Low >= 2 ? true : value.Length is { IsExact: true, Low: 0 } ? false : null;
        return null;
    }

    private static AbstractValue PowerShellTruthOf(AbstractValue value, bool holds)
    {
        var kinds = holds
            ? value.Kinds & ~ValueKind.Null
            : value.Kinds & (ValueKind.Numeric | ValueKind.Text | PowerShellItems | ValueKind.Null);
        var (number, length) = (value.Number, value.Length);

        if ((kinds & ValueKind.Numeric) != 0)
        {
            number = holds ? WithoutZero(number, (kinds & ValueKind.Real) == 0) : number.Meet(Interval.Exactly(0));
            if (number.IsEmpty) kinds &= ~ValueKind.Numeric;
        }

        // A hashtable's length says nothing of whether it is true, so a value that may be one keeps the length it had.
        if ((kinds & ValueKind.Sized) != 0 && (kinds & (ValueKind.Dictionary | ValueKind.Set)) == 0)
        {
            length = length.Meet(holds ? new Interval(1, double.PositiveInfinity) : new Interval(0, (kinds & PowerShellItems) != 0 ? 1 : 0));
            if (length.IsEmpty) kinds &= ~ValueKind.Sized;
        }

        if (!holds && kinds == ValueKind.Nothing && !value.NullnessKnown) return AbstractValue.Null;

        // A list that is true is something, with an item in it, so its Count is not the 0 that $null's would be.
        return new AbstractValue(kinds, number, length) { NullnessKnown = value.NullnessKnown || holds && value.IsOnly(PowerShellItems | ValueKind.Null) };
    }

    /// <summary>
    /// What a comparison says in PowerShell, or null where both sides are numbers, which every language compares alike.
    /// </summary>
    /// <remarks>
    /// <c>$null -eq $x</c> asks whether $x is nothing. <c>$x -eq $null</c>, where $x is an array, picks out its missing items
    /// instead: <c>$x -ne $null</c> is false for an empty array, as it has no item to pick, so there it does not say $x is $null.
    /// </remarks>
    private AbstractState? PowerShellComparison(AbstractState state, Binary comparison, bool holds)
    {
        if (comparison.Operator is BinaryOperator.Is or BinaryOperator.IsNot) return state;

        var equality = comparison.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual;
        var saysEqual = comparison.Operator == BinaryOperator.Equal == holds;

        if (IsNullLiteral(comparison.Left) || IsNullLiteral(comparison.Right))
        {
            var tested = IsNullLiteral(comparison.Left) ? comparison.Right : comparison.Left;
            if (!equality || Followed(tested) is not { } name) return state;

            var value = state[name];
            if (IsNullLiteral(comparison.Left) || !value.MayBe(PowerShellItems))
                return Store(state, name, saysEqual ? value.OnlyNull() : value.WithoutNull() with { NullnessKnown = true });

            var onlyItems = value.IsOnly(PowerShellItems | ValueKind.Null) && value.NullnessKnown;
            return (comparison.Operator, holds) switch
            {
                (BinaryOperator.Equal, true) => onlyItems && !value.MayBeNull ? state : Store(state, name, value.OnlyNull()),
                (BinaryOperator.Equal, false) => Store(state, name, value.WithoutNull() with { NullnessKnown = true }),
                (_, true) when onlyItems && value.WithoutNull().WithLength(new Interval(1, double.PositiveInfinity)) is var some =>
                    some.IsImpossible || some.Length.IsEmpty ? AbstractState.Unreachable : Store(state, name, some),
                (_, true) => Store(state, name, value.WithoutNull() with { NullnessKnown = true }),
                (_, false) when onlyItems && value.Length.Low >= 2 && !value.MayBeNull => state,
                _ => state,
            };
        }

        var left = Evaluate(comparison.Left, state);
        var right = Evaluate(comparison.Right, state);

        // $true -eq 5 is true, as the right side is made true or false first; 5 -eq $true is false.
        var bothNumbers = left.IsNumber && right.IsNumber && left.NullnessKnown && right.NullnessKnown;
        if (bothNumbers && (!left.MayBe(ValueKind.Boolean) || right.IsOnly(ValueKind.Boolean))) return null;
        if (!equality || !saysEqual) return state;

        // Equal to something that is there, a value is there too.
        if (right is { MayBeNull: false, NullnessKnown: true, IsImpossible: false } && Followed(comparison.Left) is { } leftName && state[leftName].MayBeNull)
            state = Store(state, leftName, state[leftName].WithoutNull());
        if (left is { MayBeNull: false, NullnessKnown: true, IsImpossible: false } && Followed(comparison.Right) is { } rightName && state[rightName].MayBeNull)
            state = Store(state, rightName, state[rightName].WithoutNull());
        return state;
    }

    /// <summary>
    /// Whether a member read from a variable is how many items or letters it has, by what the variable is known to hold: .Count of
    /// a text is 1 however long it is, and .Length of an ArrayList is its items' lengths.
    /// </summary>
    private static bool MeasuresItself(string member, AbstractValue held) =>
        held.WithoutNull().IsOnly(member == "Count" ? PowerShellItems | ValueKind.Set | ValueKind.Dictionary : ValueKind.Text | ValueKind.Tuple | ValueKind.Range);
}
