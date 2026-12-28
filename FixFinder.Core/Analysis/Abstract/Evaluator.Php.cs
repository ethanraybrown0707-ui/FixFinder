using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// What PHP does differently from the other languages, each rule as PHP 8.4.29 was seen to do it: an array is a value, so a change
/// to one makes another; dividing two whole numbers can give a fraction; null counts as 0 in a sum; "0" is false and "00" true;
/// and <c>==</c> takes null, 0, "" and an empty array for much the same, where <c>===</c> does not. Where a value may be either
/// side of one of these rules, nothing is said of what comes of it.
/// </summary>
public sealed partial class Evaluator
{
    private bool IsPhp => language == SourceLanguage.Php;

    private const ValueKind PhpArray = ValueKind.Tuple | ValueKind.Range;

    private static readonly AbstractValue AnyPhpNumber = new(ValueKind.Integer | ValueKind.Real, Interval.Top, Interval.Empty);

    /// <summary>The largest whole number PHP holds; past it a sum becomes a fraction's kind of number, which holds only so many digits.</summary>
    private const double LargestPhpWhole = long.MaxValue;

    /// <summary>What an expression is worth by PHP's own rules, or null where the rules every language shares say it.</summary>
    private AbstractValue? PhpValue(Expr expression, AbstractState state)
    {
        switch (expression)
        {
            case Cast cast:
                return PhpCast(cast.Type.Name, Evaluate(cast.Value, state));

            case Member { MemberName: PhpForms.Size } counted:
                return AbstractValue.Integer(Evaluate(counted.Target, state) is var array && array.IsOnly(PhpArray) && array.NullnessKnown ? array.Length.Meet(Interval.NonNegative) : Interval.NonNegative);

            case Member { MemberName: PhpForms.TextSize } measured:
                return AbstractValue.Integer(Evaluate(measured.Target, state) is var text && text.IsOnly(ValueKind.Text) && text.NullnessKnown ? text.Length.Meet(Interval.NonNegative) : Interval.NonNegative);

            case Member field when FieldName(field) is { } named && state.Knows(named):
                return state[named];

            case Member or ElementAccess:
                return AbstractValue.Unknown;

            case NextItem next:
                return Evaluate(next.Items, state) is var walked && walked.IsOnly(ValueKind.Range) && walked.NullnessKnown ? AbstractValue.Integer(walked.Number.IsEmpty ? Interval.Top : walked.Number) : AbstractValue.Unknown;

            case Unary { Operator: UnaryOperator.Negate or UnaryOperator.Plus, Operand: var signed } sign:
                var number = AsPhpNumber(Evaluate(signed, state));
                return number is not { } known ? AnyPhpNumber : sign.Operator == UnaryOperator.Plus ? known : Numeric(known.Kinds, known.Number.Negate());

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or }:
                return null;

            case Binary comparison when Comparison(comparison.Operator):
                return ComparesNumbers(comparison, Evaluate(comparison.Left, state), Evaluate(comparison.Right, state)) || IsNullLiteral(comparison.Left) || IsNullLiteral(comparison.Right)
                    ? null : AbstractValue.Boolean;

            case Binary arithmetic:
                return PhpArithmetic(arithmetic.Operator, Evaluate(arithmetic.Left, state), Evaluate(arithmetic.Right, state));

            case NewObject:
                return AbstractValue.Of(ValueKind.Object);

            case Call { Callee: Name { Identifier: ['\\', ..] and var called } } call:
                return PhpFunctionGives(called[1..], call, state);

            case Opaque opaque:
                return PhpFormGives(opaque, state);

            default:
                return null;
        }
    }

    private AbstractValue? PhpFormGives(Opaque form, AbstractState state)
    {
        switch (form)
        {
            case { What: PhpForms.OneMore, Parts: [var array, ..] }:
                var added = Interval.Exactly(form.Parts.Count - 1);
                var before = Evaluate(array, state);
                if (before.IsNull) return AbstractValue.Sized(ValueKind.Tuple, added);
                if (!before.IsOnly(PhpArray | ValueKind.Null) || !before.NullnessKnown) return AbstractValue.Unknown;
                var grown = before.Length.Add(added);
                return AbstractValue.Sized(ValueKind.Tuple, before.MayBeNull ? grown.Join(added) : grown);

            case { What: PhpForms.OneFewer, Parts: [var array] }:
                return PhpArrayIn(array, state) is { } whole
                    ? whole with { Length = whole.Length.Subtract(Interval.Exactly(1)).Meet(Interval.NonNegative) is { IsEmpty: false } fewer ? fewer : Interval.Exactly(0) }
                    : AbstractValue.Unknown;

            case { What: PhpForms.WithoutAKey, Parts: [var array, _] }:
                return PhpArrayIn(array, state) is { } keyed ? keyed with { Length = new Interval(Math.Max(0, keyed.Length.Low - 1), keyed.Length.High) } : AbstractValue.Unknown;

            case { What: PhpForms.Reordered, Parts: [var array, ..] }:
                return PhpArrayIn(array, state) ?? AbstractValue.Unknown;

            case { What: PhpForms.KeyedArray, Parts: [Literal { Value: long fewest }, Literal { Value: long most }, ..] }:
                return AbstractValue.Sized(ValueKind.Tuple, new Interval(fewest, most));

            case { What: "a list" }:
                return AbstractValue.Sized(ValueKind.Tuple, Interval.NonNegative);

            case { What: PhpForms.Range, Parts: [var first, var last] }:
                var (from, to) = (Evaluate(first, state), Evaluate(last, state));
                return from.IsOnly(ValueKind.Integer) && to.IsOnly(ValueKind.Integer) && from.NullnessKnown && to.NullnessKnown
                    ? PowerShellRange(from, to)
                    : AbstractValue.Sized(ValueKind.Tuple, new Interval(1, double.PositiveInfinity));

            case { What: PhpForms.IsOfKind }:
                return AbstractValue.Boolean;

            case { What: PhpForms.Clone }:
                return AbstractValue.Of(ValueKind.Object);

            // readline() gives false where there is nothing more to read.
            case { What: PhpForms.TypedText }:
                return new AbstractValue(ValueKind.Text | ValueKind.Boolean, Interval.Exactly(0), Interval.NonNegative);

            case { What: "which of two is the greater" }:
                return AbstractValue.Integer(new Interval(-1, 1));

            case { What: "one of two and not both" }:
                return AbstractValue.Boolean;

            default:
                return null;
        }
    }

    /// <summary>What a variable holds where it is certainly an array: a range's numbers are not kept once it is changed.</summary>
    private AbstractValue? PhpArrayIn(Expr array, AbstractState state) =>
        Evaluate(array, state) is var held && held.IsOnly(PhpArray) && held.NullnessKnown ? AbstractValue.Sized(ValueKind.Tuple, held.Length) : null;

    /// <summary>A value as a sum takes it: null is 0, and true 1. Null for anything PHP would have to read as a number first.</summary>
    private static AbstractValue? AsPhpNumber(AbstractValue value)
    {
        if (value.IsNull) return AbstractValue.Integer(Interval.Exactly(0));
        if (!value.NullnessKnown || !value.IsOnly(ValueKind.Numeric | ValueKind.Null) || value.IsImpossible) return null;

        var kinds = value.Kinds & (ValueKind.Integer | ValueKind.Real);
        if (value.MayBeNull || value.MayBe(ValueKind.Boolean)) kinds |= ValueKind.Integer;
        return new AbstractValue(kinds, value.MayBeNull ? value.Number.Join(Interval.Exactly(0)) : value.Number, Interval.Empty);
    }

    private AbstractValue PhpArithmetic(BinaryOperator op, AbstractValue left, AbstractValue right)
    {
        // Two arrays can be added too, so a sum is only a number where one side is.
        var (a, b) = (AsPhpNumber(left), AsPhpNumber(right));
        if (a is not { } first || b is not { } second)
        {
            return op switch
            {
                BinaryOperator.Add => a is null && b is null ? AbstractValue.Unknown : AnyPhpNumber,
                BinaryOperator.Subtract or BinaryOperator.Multiply or BinaryOperator.Divide or BinaryOperator.Power => AnyPhpNumber,
                BinaryOperator.Modulo or BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight => AbstractValue.Integer(Interval.Top),
                _ => AbstractValue.Unknown,
            };
        }

        var real = ((first.Kinds | second.Kinds) & ValueKind.Real) != 0;
        switch (op)
        {
            case BinaryOperator.Add:
                return PhpNumber(real, first.Number.Add(second.Number), first.Number, second.Number);
            case BinaryOperator.Subtract:
                return PhpNumber(real, first.Number.Subtract(second.Number), first.Number, second.Number.Negate());
            case BinaryOperator.Multiply:
                return PhpNumber(real, first.Number.Multiply(second.Number), first.Number, second.Number);

            // Dividing by 0 stops the program, whichever kind of 0 it is, so nothing is said of what it would give.
            case BinaryOperator.Divide when second.Number.Contains(0):
                return AnyPhpNumber;
            case BinaryOperator.Divide:
                var divided = first.Number.Divide(second.Number);
                if (real || divided.IsExact && divided.Low != Math.Floor(divided.Low)) return AbstractValue.Real(divided);
                return divided.IsExact ? AbstractValue.Integer(divided) : new AbstractValue(ValueKind.Integer | ValueKind.Real, divided, Interval.Empty);
            case BinaryOperator.Modulo when real || second.Number.Contains(0):
                return AbstractValue.Integer(Interval.Top);
            case BinaryOperator.Modulo:
                return AbstractValue.Integer(first.Number.Modulo(second.Number, signFollowsDivisor: false));
            case BinaryOperator.BitAnd or BinaryOperator.BitOr or BinaryOperator.BitXor or BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight:
                return AbstractValue.Integer(op == BinaryOperator.BitAnd && (first.Number.Low >= 0 || second.Number.Low >= 0) ? Interval.NonNegative : Interval.Top);
            default:
                return AnyPhpNumber;
        }
    }

    /// <summary>A sum as PHP keeps it: whole while 64 bits hold it, and a fraction's kind of number past that. A counter with no limit going up by one is not evidence that it gets that far.</summary>
    private static AbstractValue PhpNumber(bool real, Interval result, Interval left, Interval right)
    {
        if (real) return AbstractValue.Real(result);

        var passesALimit = !double.IsInfinity(result.Low) && result.Low < -LargestPhpWhole || !double.IsInfinity(result.High) && result.High > LargestPhpWhole;
        var bothUnlimited = double.IsInfinity(left.Low) && double.IsInfinity(right.Low) || double.IsInfinity(left.High) && double.IsInfinity(right.High);
        return passesALimit || bothUnlimited ? new AbstractValue(ValueKind.Integer | ValueKind.Real, result, Interval.Empty) : AbstractValue.Integer(result);
    }

    private static AbstractValue PhpCast(string type, AbstractValue value)
    {
        var number = AsPhpNumber(value);
        return type switch
        {
            // A text that is no number is 0, and one that starts with one is that: (int) "12abc" is 12.
            "long" => AbstractValue.Integer(number is { } known ? known.Number.Truncate() : Interval.Top),
            "double" => AbstractValue.Real(number is { } known ? known.Number : Interval.Top),
            "bool" => Truthy(value, SourceLanguage.Php) is { } truth ? new AbstractValue(ValueKind.Boolean, Interval.Exactly(truth ? 1 : 0), Interval.Empty) : AbstractValue.Boolean,
            _ => value.IsOnly(ValueKind.Text) && value.NullnessKnown ? value : AbstractValue.Text(value.IsNull ? Interval.Exactly(0) : Interval.NonNegative),
        };
    }

    // ---- PHP's own functions ----

    private AbstractValue PhpFunctionGives(string name, Call call, AbstractState state)
    {
        var given = call.Arguments.Select(argument => Evaluate(argument.Value is AssignValue { Target: var handed } ? handed : argument.Value, state)).ToList();
        var numbers = given.Select(AsPhpNumber).ToList();

        Interval? ItemsIn(int place) => place < given.Count && given[place].IsOnly(PhpArray) && given[place].NullnessKnown ? given[place].Length : null;
        AbstractValue Items(Interval? count) => AbstractValue.Sized(ValueKind.Tuple, count ?? Interval.NonNegative);
        Interval AtMost(Interval? count) => new(0, count?.High ?? double.PositiveInfinity);

        switch (name)
        {
            case "abs" when numbers is [{ } only]:
                var size = only.Number;
                return Numeric(only.Kinds, size.Low >= 0 ? size : size.High <= 0 ? size.Negate() : new Interval(0, Math.Max(-size.Low, size.High)));

            case "max" or "min" when numbers.Count >= 2 && numbers.All(number => number is not null):
                var (lows, highs) = (numbers.Select(number => number!.Number.Low), numbers.Select(number => number!.Number.High));
                return Numeric(numbers.Aggregate(ValueKind.Nothing, (kinds, number) => kinds | number!.Kinds), name == "max" ? new Interval(lows.Max(), highs.Max()) : new Interval(lows.Min(), highs.Min()));

            case "floor" or "ceil" when numbers is [{ } rounded]:
                return AbstractValue.Real(name == "floor" ? new Interval(Math.Floor(rounded.Number.Low), Math.Floor(rounded.Number.High)) : new Interval(Math.Ceiling(rounded.Number.Low), Math.Ceiling(rounded.Number.High)));

            // null only where the pattern itself cannot be used, which says nothing of what the program is given.
            case "preg_replace" or "preg_replace_callback" or "preg_replace_callback_array" or "preg_filter" or "mb_ereg_replace" or "mb_eregi_replace" or "mb_ereg_replace_callback":
                return AbstractValue.Unknown;

            case "rand" or "mt_rand" or "random_int" when numbers is [{ } least, { } most]:
                return AbstractValue.Integer(least.Number.Low <= most.Number.High ? new Interval(least.Number.Low, most.Number.High) : Interval.Top);

            case "rand" or "mt_rand" or "time" or "mb_strlen" or "array_push" or "array_unshift" or "str_word_count" or "substr_count" or "memory_get_usage" or "ord" or "levenshtein" or "similar_text":
                return AbstractValue.Integer(Interval.NonNegative);

            case "strpos" or "stripos" or "strrpos" or "strripos" or "mb_strpos" or "mb_stripos" or "mb_strrpos":
                return new AbstractValue(ValueKind.Integer | ValueKind.Boolean, Interval.NonNegative, Interval.Empty);

            case "array_keys" or "array_values" when given.Count == 1:
                return Items(ItemsIn(0));
            case "array_reverse" or "array_pad":
                return Items(name == "array_reverse" ? ItemsIn(0) : null);
            case "array_map" when given.Count == 2:
                return Items(ItemsIn(1));
            case "array_filter" or "array_slice" or "array_diff" or "array_diff_key" or "array_diff_assoc" or "array_intersect" or "array_intersect_key" or "array_flip" or "array_column":
                return Items(AtMost(ItemsIn(0)));
            case "array_unique" when ItemsIn(0) is { } several:
                return Items(new Interval(Math.Min(several.Low, 1), several.High));
            case "array_merge" when Enumerable.Range(0, given.Count).Select(ItemsIn).ToList() is var merged && merged.All(count => count is not null):
                return Items(new Interval(merged.Select(count => count!.Value.Low).DefaultIfEmpty(0).Max(), merged.Sum(count => count!.Value.High)));
            case "array_fill" when numbers is [_, { } many, _]:
                return Items(many.Number.Meet(Interval.NonNegative) is { IsEmpty: false } filled ? filled : null);

            // explode of any text, an empty one too, gives at least one part.
            case "explode" when given.Count == 2:
                return Items(new Interval(1, double.PositiveInfinity));
            case "str_split" or "mb_str_split":
                return Items(new Interval(name == "str_split" ? 1 : 0, double.PositiveInfinity));

            case "strtoupper" or "strtolower" or "strrev" or "ucfirst" or "lcfirst" or "ucwords" when given is [{ NullnessKnown: true } text, ..] && text.IsOnly(ValueKind.Text):
                return AbstractValue.Text(text.Length);
            case "trim" or "ltrim" or "rtrim" or "chop" when given is [{ NullnessKnown: true } text, ..] && text.IsOnly(ValueKind.Text):
                return AbstractValue.Text(new Interval(0, text.Length.High));
        }

        return PhpFunctions.Named(name) is { } own ? own.Returns.Select(PhpKindGiven).Aggregate((all, one) => all.IsUnknown || one.IsUnknown ? AbstractValue.Unknown : all.Join(one)) : AbstractValue.Unknown;
    }

    /// <summary>A value of a kind, by what PHP calls it. Any other it names is a class, whose object it may be, or may be anything.</summary>
    private static AbstractValue PhpKindGiven(string kind) => kind switch
    {
        "int" => AbstractValue.Integer(Interval.Top),
        "float" => AbstractValue.Real(Interval.Top),
        "string" => AbstractValue.Text(Interval.NonNegative),
        "bool" => AbstractValue.Boolean,
        "true" => new AbstractValue(ValueKind.Boolean, Interval.Exactly(1), Interval.Empty),
        "false" => new AbstractValue(ValueKind.Boolean, Interval.Exactly(0), Interval.Empty),
        "array" => AbstractValue.Sized(ValueKind.Tuple, Interval.NonNegative),
        "null" or "void" => AbstractValue.Null,
        _ => AbstractValue.Unknown,
    };

    /// <summary>
    /// Whether a call runs nothing of the program's, which could change what this function knows of others' variables: one of
    /// PHP's own functions that is given none to run.
    /// </summary>
    internal static bool KeepsToItself(Call call) => call.Callee is Name { Identifier: ['\\', .. var called] } && !RunsWhatItIsGiven.Contains(called);

    /// <summary>The functions of PHP's own that run a function of the program's, or a file, or go through what one gives.</summary>
    private static readonly HashSet<string> RunsWhatItIsGiven = new(StringComparer.Ordinal)
    {
        "array_all", "array_any", "array_diff_uassoc", "array_diff_ukey", "array_filter", "array_find", "array_find_key", "array_intersect_uassoc", "array_intersect_ukey",
        "array_map", "array_reduce", "array_udiff", "array_udiff_assoc", "array_udiff_uassoc", "array_uintersect", "array_uintersect_assoc", "array_uintersect_uassoc",
        "array_walk", "array_walk_recursive", "call_user_func", "call_user_func_array", "class_exists", "forward_static_call", "forward_static_call_array", "include",
        "iterator_apply", "iterator_count", "iterator_to_array", "json_encode", "mb_ereg_replace_callback", "ob_start", "preg_replace_callback", "preg_replace_callback_array",
        "register_shutdown_function", "serialize", "session_start", "set_error_handler", "set_exception_handler", "spl_autoload_call", "spl_autoload_register", "trigger_error",
        "uasort", "uksort", "unserialize", "user_error", "usort", "var_export",
    };

    // ---- What is written ----

    /// <summary>
    /// <c>$items[$key] = 5</c>, and <c>$items['a']['b'] = 5</c>: $items has as many items as it had, or one more. A variable that
    /// held null holds an array from then on.
    /// </summary>
    private AbstractState PhpItemGiven(AbstractState state, ElementAccess place)
    {
        Expr root = place;
        while (root is ElementAccess inner) root = inner.Target;
        if ((root is Name { Identifier: var variable } ? variable : FieldName(root)) is not { } changed) return state;

        var held = state[changed];
        if (held.IsNull) return Rebind(state, changed, AbstractValue.Sized(ValueKind.Tuple, Interval.Exactly(1)));
        if (!held.NullnessKnown || !held.IsOnly(PhpArray | ValueKind.Null)) return held.MayBe(ValueKind.Sized) || held.MayBeNull ? Rebind(state, changed, AbstractValue.Unknown) : state;
        return Rebind(state, changed, AbstractValue.Sized(ValueKind.Tuple, new Interval(held.MayBeNull ? 1 : Math.Max(1, held.Length.Low), held.Length.High + 1)));
    }

    // ---- Truth and comparison ----

    /// <summary>Whether PHP takes a value as true: 0, 0.0, "", "0", null and an empty array are false, and all else is true.</summary>
    private static bool? PhpTruthOfWhatIsSeen(AbstractValue value)
    {
        if (value.IsOnly(ValueKind.Numeric)) return value.Number.IsExact ? value.Number.Low != 0 : value.Number.Contains(0) ? null : true;
        if (value.IsOnly(PhpArray)) return value.Length.Low > 0 ? true : value.Length is { IsExact: true, Low: 0 } ? false : null;
        if (value.IsOnly(ValueKind.Text)) return value.Length.Low >= 2 ? true : value.Length is { IsExact: true, Low: 0 } ? false : null;
        if (value.IsOnly(ValueKind.Object | ValueKind.Function)) return true;
        return null;
    }

    private static AbstractValue PhpTruthOf(AbstractValue value, bool holds)
    {
        var kinds = holds ? value.Kinds & ~ValueKind.Null : value.Kinds & (ValueKind.Numeric | ValueKind.Text | PhpArray | ValueKind.Null);
        var (number, length) = (value.Number, value.Length);

        if ((kinds & ValueKind.Numeric) != 0)
        {
            number = holds ? WithoutZero(number, (kinds & ValueKind.Real) == 0) : number.Meet(Interval.Exactly(0));
            if (number.IsEmpty) kinds &= ~ValueKind.Numeric;
        }

        if ((kinds & ValueKind.Sized) != 0)
        {
            length = length.Meet(holds ? new Interval(1, double.PositiveInfinity) : new Interval(0, (kinds & ValueKind.Text) != 0 ? 1 : 0));
            if (length.IsEmpty) kinds &= ~ValueKind.Sized;
        }

        if (!holds && kinds == ValueKind.Nothing && !value.NullnessKnown) return AbstractValue.Null;
        return new AbstractValue(kinds, number, length) { NullnessKnown = value.NullnessKnown || holds };
    }

    /// <summary>Whether two sides are compared as numbers, as every language compares them: === also asks that both be whole, or neither.</summary>
    private static bool ComparesNumbers(Binary comparison, AbstractValue left, AbstractValue right)
    {
        const ValueKind number = ValueKind.Integer | ValueKind.Real;
        if (!left.NullnessKnown || !right.NullnessKnown || !left.IsOnly(number) || !right.IsOnly(number)) return false;
        return !comparison.Strict || left.IsOnly(ValueKind.Integer) && right.IsOnly(ValueKind.Integer) || left.IsOnly(ValueKind.Real) && right.IsOnly(ValueKind.Real);
    }

    /// <summary>
    /// What a declared type says of a value. PHP holds a program to its types: a parameter that says <c>array</c> is never given
    /// null, and one that says <c>float</c> makes a whole number it is given one with a point.
    /// </summary>
    private AbstractValue PhpFromType(IrType type)
    {
        var value = type.Name switch
        {
            "?" => AbstractValue.Unknown,
            "long" => AbstractValue.Integer(Interval.Top),
            "double" => AbstractValue.Real(Interval.Top),
            "bool" => AbstractValue.Boolean,
            "str" => AbstractValue.Text(Interval.NonNegative),
            PhpReader.ArrayType => AbstractValue.Of(ValueKind.Tuple),
            _ => AbstractValue.Of(ValueKind.Object),
        };

        if (type.Nullable) return value.Join(AbstractValue.Null) with { NullnessKnown = !type.IsUnknown };
        return type.SaidToBeThere ? value.WithoutNull() with { NullnessKnown = true } : value;
    }

    /// <summary>What a comparison says in PHP, or null where both sides are numbers, which every language compares alike.</summary>
    private AbstractState? PhpComparison(AbstractState state, Binary comparison, bool holds)
    {
        var equality = comparison.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual;
        var saysEqual = comparison.Operator == BinaryOperator.Equal == holds;

        if (IsNullLiteral(comparison.Left) || IsNullLiteral(comparison.Right))
        {
            var tested = IsNullLiteral(comparison.Left) ? comparison.Right : comparison.Left;
            if (!equality) return state;
            if (Followed(tested) is not { } name) return !saysEqual && IsAChain(tested) ? AssumeSomething(state, tested) : state;

            var value = state[name];
            if (saysEqual && comparison.AskedInPassing && !value.NullnessKnown) return state;
            if (!saysEqual) return Store(state, name, value.WithoutNull() with { NullnessKnown = true });
            if (comparison.Strict) return Store(state, name, value.OnlyNull());

            // $x == null holds for 0, "", false and an empty array too.
            return value.IsUnknown || !value.NullnessKnown ? state : Store(state, name, PhpTruthOf(value, holds: false));
        }

        if (equality && (AsTruth(comparison.Right) ?? AsTruth(comparison.Left)) is { } asked)
        {
            var tested = AsTruth(comparison.Right) is not null ? comparison.Left : comparison.Right;
            if (Followed(tested) is not { } name) return state;
            if (!comparison.Strict) return Store(state, name, PhpTruthOf(state[name], asked == saysEqual));

            var value = state[name];
            if (value.IsUnknown || !value.MayBe(ValueKind.Boolean)) return state;
            if (saysEqual) return Store(state, name, value.Number.Contains(asked ? 1 : 0) ? new AbstractValue(ValueKind.Boolean, Interval.Exactly(asked ? 1 : 0), Interval.Empty) : value);

            // strpos gives a place or false, so where it is not false it is a place.
            var others = value.Kinds & ~ValueKind.Boolean;
            return !asked && others != ValueKind.Nothing ? Store(state, name, value with { Kinds = others }) : state;
        }

        if (equality && (IsNothingInIt(comparison.Right) || IsNothingInIt(comparison.Left)))
            return Followed(IsNothingInIt(comparison.Right) ? comparison.Left : comparison.Right) is { } name ? AgainstAnEmptyArray(state, name, comparison.Strict, saysEqual) : state;

        var left = Evaluate(comparison.Left, state);
        var right = Evaluate(comparison.Right, state);
        if (ComparesNumbers(comparison, left, right)) return null;
        if (!equality || !saysEqual) return state;

        // The same as something that is there, a value is there too; and with == where that something is true, as null is not.
        if (IsThere(right) && Followed(comparison.Left) is { } leftName && state[leftName].MayBeNull) state = Store(state, leftName, state[leftName].WithoutNull());
        if (IsThere(left) && Followed(comparison.Right) is { } rightName && state[rightName].MayBeNull) state = Store(state, rightName, state[rightName].WithoutNull());
        return state;

        bool IsThere(AbstractValue other) => other is { MayBeNull: false, NullnessKnown: true, IsImpossible: false } && (comparison.Strict || Truthy(other, SourceLanguage.Php) == true);

        static bool IsNothingInIt(Expr side) => side is CollectionLiteral { Items.Count: 0 };

        static bool? AsTruth(Expr side) => side is Literal { Kind: LiteralKind.Boolean, Value: bool truth } ? truth : null;
    }

    /// <summary>
    /// What <c>$x === []</c> says of a variable: where it is the same, it is an array with nothing in it, and where it is not, an array
    /// has something in it. With <c>==</c> null and false are the same as an empty array too, so a value that may be either stays as it was.
    /// </summary>
    private AbstractState AgainstAnEmptyArray(AbstractState state, string name, bool strict, bool isTheSame)
    {
        var value = state[name];
        if (isTheSame)
        {
            if (!strict && !(value.NullnessKnown && value.IsOnly(PhpArray))) return state;
            return value.IsUnknown || value.MayBe(PhpArray) ? Store(state, name, AbstractValue.Sized(ValueKind.Tuple, value.IsUnknown ? Interval.Exactly(0) : value.Length.Meet(Interval.Exactly(0)))) : state;
        }

        if (!strict) value = value.WithoutNull();
        return Store(state, name, value.IsOnly(PhpArray | ValueKind.Null) && !value.IsNull ? OfThoseLeft(value) : value);

        static AbstractValue OfThoseLeft(AbstractValue value)
        {
            var length = value.Length.Meet(new Interval(1, double.PositiveInfinity));
            return length.IsEmpty ? value.Kept(~PhpArray) with { Length = length } : value with { Length = length };
        }
    }

    /// <summary>What <c>is_array($x)</c> and its kin say of a variable, by the answer.</summary>
    private AbstractState PhpKindTested(AbstractState state, Expr tested, string kind, bool holds)
    {
        if (Followed(tested) is not { } name) return state;

        var current = state[name];
        ValueKind? kinds = kind switch
        {
            "int" or "integer" or "long" => ValueKind.Integer,
            "float" or "double" => ValueKind.Real,
            "string" => ValueKind.Text,
            "bool" => ValueKind.Boolean,
            "array" => PhpArray,
            _ => null,
        };
        if (kinds is not { } asked) return holds ? Store(state, name, current.WithoutNull() with { NullnessKnown = true }) : state;

        var remaining = current.Kept(holds ? asked : ~asked);
        if (remaining.IsImpossible) return !holds && !current.NullnessKnown ? Store(state, name, AbstractValue.Null) : holds && !current.NullnessKnown ? state : Store(state, name, remaining);
        return Store(state, name, holds ? remaining.WithoutNull() with { NullnessKnown = true } : remaining);
    }
}
