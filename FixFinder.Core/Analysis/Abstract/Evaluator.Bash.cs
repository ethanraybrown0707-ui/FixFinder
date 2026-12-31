using System.Globalization;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// What Bash does differently from the other languages, each rule as Bash 5.3.15 was seen to do it.
/// </summary>
/// <remarks>
/// <para>
/// Every value is a text, of one of three kinds here: a whole number as Bash itself writes it, 5 and -3, held as an
/// <see cref="ValueKind.Integer"/>; one written another way, 05, +5 or " 5", held as a <see cref="ValueKind.Real"/>; and one that is no
/// number, held as a <see cref="ValueKind.Text"/>. The number of the first two is the one <c>[ "$n" -gt 5 ]</c> reads, which takes 010 for 10.
/// </para>
/// <para>
/// That test fails with an error for a text that is no number, whichever way it asks, so its failing says only that the value is no number
/// or not above 5. Arithmetic takes any text: 010 is 8 there, an empty one is 0, and a name is what the variable of that name holds. What
/// <c>(( n > 5 ))</c> says is kept as what arithmetic makes of the value (<see cref="AbstractValue.OnlyAsArithmeticReadsIt"/>) and is
/// taken into account by arithmetic alone.
/// </para>
/// </remarks>
public sealed partial class Evaluator
{
    private bool IsBash => language == SourceLanguage.Bash;

    private const ValueKind BashArray = ValueKind.List | ValueKind.Range;

    /// <summary>A whole number as Bash itself writes it.</summary>
    private const ValueKind BashNumber = ValueKind.Integer | ValueKind.Boolean;

    /// <summary>Everything <c>[ "$n" -gt 5 ]</c> reads as a number.</summary>
    private const ValueKind ReadAsANumber = BashNumber | ValueKind.Real;

    private const ValueKind AnyBashText = ReadAsANumber | ValueKind.Text;

    private static bool IsAWholeNumber(AbstractValue value) => value.IsOnly(BashNumber) && !value.OnlyAsArithmeticReadsIt;

    /// <summary>The largest number Bash's arithmetic holds; past it a sum goes round to a negative one.</summary>
    private const double LargestBashNumber = long.MaxValue;

    /// <summary>What an expression is worth by Bash's own rules, or null where the rules every language shares say it.</summary>
    private AbstractValue? BashValue(Expr expression, AbstractState state)
    {
        switch (expression)
        {
            // How long a text with an accent in it is depends on the language Bash is set to: it counts letters, or the bytes they take.
            case Literal { Kind: LiteralKind.Text, Value: string text } when text.Any(character => character > 127):
                return AbstractValue.Text(new Interval(1, double.PositiveInfinity));

            case Literal { Kind: LiteralKind.Text, Value: string otherwise } when long.TryParse(otherwise.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var spelled):
                return AbstractValue.Real(Interval.Exactly(spelled));

            case Name { Identifier: BashForms.HowManyGiven } many when !state.Knows(many.Identifier):
                return AbstractValue.Integer(Interval.NonNegative);

            case Member { MemberName: BashForms.Items } counted:
                return AbstractValue.Integer(Evaluate(counted.Target, state) is var array && array.IsOnly(BashArray) ? array.Length.Meet(Interval.NonNegative) : Interval.NonNegative);

            case Member { MemberName: BashForms.Characters } measured:
                var held = Evaluate(measured.Target, state);
                return AbstractValue.Integer(held.IsOnly(ValueKind.Text) ? held.Length.Meet(Interval.NonNegative) : IsAWholeNumber(held) ? new Interval(1, double.PositiveInfinity) : Interval.NonNegative);

            // An item that is not there is empty.
            case ElementAccess:
                return AbstractValue.Unknown;

            case NextItem next:
                return Evaluate(next.Items, state) is { Number.IsEmpty: false } walked && walked.IsOnly(ValueKind.Range) ? AbstractValue.Integer(walked.Number) : AbstractValue.Unknown;

            case CollectionLiteral { Items: { Count: > 0 } items } when items.Select(item => Evaluate(item, state)).ToList() is var values && values.All(IsAWholeNumber):
                return new AbstractValue(ValueKind.Range, values.Select(value => value.Number).Aggregate((all, one) => all.Join(one)), Interval.Exactly(items.Count));

            case Unary { Operator: UnaryOperator.Negate or UnaryOperator.Plus, Operand: var signed } sign:
                var number = AsBashNumber(Evaluate(signed, state));
                return sign.Operator == UnaryOperator.Plus ? number : AbstractValue.Integer(number.Number.Negate());

            case Unary { Operator: UnaryOperator.BitNot }:
                return AbstractValue.Integer(Interval.Top);

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or }:
                return null;

            case Binary arithmetic when !Comparison(arithmetic.Operator):
                return BashArithmetic(arithmetic.Operator, AsBashNumber(Evaluate(arithmetic.Left, state)).Number, AsBashNumber(Evaluate(arithmetic.Right, state)).Number);

            // What a function of the script's gives back is a status, and what $( ) gives of one is what it printed.
            case Call { Callee: Name { Identifier: var called } } call:
                if (BashForms.RunsTextOrPrints(called)) return called == BashForms.OutputOf ? AbstractValue.Unknown : AbstractValue.Integer(new Interval(0, 255));
                return CallReturns?.Invoke(call) is { } summarised && summarised.IsOnly(ValueKind.Integer) ? summarised : AbstractValue.Integer(new Interval(0, 255));

            case Opaque form:
                return BashForm(form, state);

            default:
                return null;
        }
    }

    private AbstractValue? BashForm(Opaque form, AbstractState state)
    {
        switch (form)
        {
            case { What: BashForms.Range, Parts: [var first, var last] }:
                return PowerShellRange(AsBashNumber(Evaluate(first, state)), AsBashNumber(Evaluate(last, state)));

            // seq prints nothing where the last is the smaller, or is no number.
            case { What: BashForms.Upward, Parts: [var first, var last] }:
                var (from, to) = (Evaluate(first, state), Evaluate(last, state));
                if (!IsAWholeNumber(from) || !IsAWholeNumber(to)) return AbstractValue.Sized(ValueKind.Range, Interval.NonNegative) with { Number = Interval.Top };
                var steps = to.Number.Subtract(from.Number).Add(Interval.Exactly(1));
                return new AbstractValue(ValueKind.Range, new Interval(from.Number.Low, Math.Max(from.Number.Low, to.Number.High)), new Interval(Math.Max(0, steps.Low), Math.Max(0, steps.High)));

            case { What: BashForms.Words, Parts: [Literal { Value: long fewest }, Literal { Value: long most }, ..] }:
                return AbstractValue.Sized(ValueKind.List, new Interval(fewest, most < 0 ? double.PositiveInfinity : most));

            case { What: BashForms.WithAnItem, Parts: [var array, ..] }:
                var before = Evaluate(array, state);
                return AbstractValue.Sized(ValueKind.List, before.IsOnly(BashArray) ? new Interval(Math.Max(1, before.Length.Low), before.Length.High + 1) : new Interval(1, double.PositiveInfinity));

            case { What: BashForms.WithoutAnItem, Parts: [var array] }:
                var whole = Evaluate(array, state);
                return AbstractValue.Sized(ValueKind.List, whole.IsOnly(BashArray) ? new Interval(Math.Max(0, whole.Length.Low - 1), whole.Length.High) : Interval.NonNegative);

            // local names makes a variable that is not set, so names+=(Ann) after it gives one item; after names='' it gives two.
            case { What: BashForms.WithMore, Parts: [var array, var added] }:
                var (had, more) = (Evaluate(array, state), Evaluate(added, state));
                if (!more.IsOnly(BashArray)) return AbstractValue.Sized(ValueKind.List, Interval.NonNegative);
                return AbstractValue.Sized(ValueKind.List, had.IsOnly(BashArray) ? had.Length.Add(more.Length)
                    : IsEmptyText(had) ? new Interval(more.Length.Low, more.Length.High + 1) : new Interval(more.Length.Low, double.PositiveInfinity));

            case { What: BashForms.WholeNumber }:
                return AbstractValue.Integer(Interval.Top);
            case { What: BashForms.NeverBelowZero }:
                return AbstractValue.Integer(Interval.NonNegative);
            case { What: BashForms.Random }:
                return AbstractValue.Integer(new Interval(0, 32767));
            case { What: BashForms.Status }:
                return AbstractValue.Integer(new Interval(0, 255));
            case { What: BashForms.Count }:
                return new AbstractValue(ValueKind.Integer | ValueKind.Text, Interval.NonNegative, Interval.Exactly(0));
            case { What: BashForms.NoNumber }:
                return AbstractValue.Text(new Interval(1, double.PositiveInfinity));
            case { What: BashForms.Worked or BashForms.OfAPattern or BashForms.WhatItHoldsRun }:
                return AbstractValue.Boolean;
            default:
                return AbstractValue.Unknown;
        }
    }

    private static bool IsEmptyText(AbstractValue value) => value.IsOnly(ValueKind.Text) && value.Length is { IsExact: true, Low: 0 };

    /// <summary>A value as arithmetic takes it: one that is empty is 0, and any other text that is no number is one not known.</summary>
    private static AbstractValue AsBashNumber(AbstractValue value)
    {
        if (value.IsOnly(BashNumber)) return AbstractValue.Integer(value.Number);
        if (IsEmptyText(value)) return AbstractValue.Integer(Interval.Exactly(0));
        if (value.OnlyAsArithmeticReadsIt || !value.IsOnly(AnyBashText) || value.MayBe(ValueKind.Text) && value.Length is not { IsExact: true, Low: 0 }) return AbstractValue.Integer(Interval.Top);

        var number = value.MayBe(ValueKind.Real) ? ReadWithLeadingNoughts(value.Number) : value.Number;
        return AbstractValue.Integer(value.MayBe(ValueKind.Text) ? number.Join(Interval.Exactly(0)) : number);
    }

    /// <summary>What a number that may start with a nought is in arithmetic, which reads 010 as 8: no further from 0, on the same side, and 0 only where it is 0.</summary>
    private static Interval ReadWithLeadingNoughts(Interval number) => number.IsEmpty ? number : new Interval(number.Low > 0 ? 1 : number.Low, number.High < 0 ? -1 : number.High);

    private static AbstractValue BashArithmetic(BinaryOperator operation, Interval left, Interval right)
    {
        var result = operation switch
        {
            BinaryOperator.Add => left.Add(right),
            BinaryOperator.Subtract => left.Subtract(right),
            BinaryOperator.Multiply => left.Multiply(right),

            // Dividing by 0 gives nothing to go on with, so nothing is said of what it would come to.
            BinaryOperator.Divide when !right.Contains(0) => left.Divide(right).Truncate(),
            BinaryOperator.Modulo when !right.Contains(0) => left.Modulo(right, signFollowsDivisor: false),
            BinaryOperator.Power when left.IsExact && right is { IsExact: true, Low: >= 0 and < 64 } => Interval.Exactly(Math.Pow(left.Low, right.Low)),
            BinaryOperator.BitAnd when left.Low >= 0 || right.Low >= 0 => Interval.NonNegative,
            _ => Interval.Top,
        };

        var goesRound = !double.IsInfinity(result.Low) && result.Low < -LargestBashNumber || !double.IsInfinity(result.High) && result.High > LargestBashNumber;
        return AbstractValue.Integer(result.IsEmpty || goesRound ? Interval.Top : result);
    }

    /// <summary>Whether an expression runs one of the script's own functions in the script's own shell, where it can change its variables.</summary>
    private static bool RunsAnOwnFunction(Expr expression) => expression switch
    {
        Call { Callee: Name { Identifier: BashForms.OutputOf } } => false,
        Call { Callee: Name { Identifier: var called } } when !BashForms.RunsTextOrPrints(called) => true,
        _ => IrWalk.Children(expression).Any(RunsAnOwnFunction),
    };

    // ---- What is written ----

    /// <summary><c>(( counts[$i]++ ))</c>: the array has as many items as it had, or one more.</summary>
    private AbstractState BashItemGiven(AbstractState state, ElementAccess place)
    {
        if (place.Target is not Name { Identifier: var name }) return state;
        var held = state[name];
        return Rebind(state, name, AbstractValue.Sized(ValueKind.List, held.IsOnly(BashArray) ? new Interval(Math.Max(1, held.Length.Low), held.Length.High + 1) : new Interval(1, double.PositiveInfinity)));
    }

    // ---- Comparison ----

    /// <summary>What a test says in Bash, or null where both sides are whole numbers, which every language compares alike.</summary>
    private AbstractState? BashComparison(AbstractState state, Binary comparison, bool holds)
    {
        var (left, right) = (Evaluate(comparison.Left, state), Evaluate(comparison.Right, state));
        if (left.IsImpossible || right.IsImpossible) return state;
        if (IsAWholeNumber(left) && IsAWholeNumber(right)) return null;
        return comparison.Strict ? AsTextsCompared(state, comparison, left, right, holds)
            : comparison.FailsForText ? AsNumbersRead(state, comparison, left, right, holds)
            : AsArithmeticCompares(state, comparison, left, right, holds);
    }

    /// <summary>What a value may be as a text: any at all, for one nothing is known of or whose number is only what arithmetic makes of it.</summary>
    private static AbstractValue AsAText(AbstractValue value) =>
        value.IsOnly(AnyBashText) && !value.OnlyAsArithmeticReadsIt ? value : new AbstractValue(AnyBashText, Interval.Top, Interval.NonNegative);

    /// <summary>The value left where only some kinds of it are, with these numbers and lengths; a kind with no number or no length left goes too.</summary>
    private static AbstractValue Left(ValueKind kinds, Interval number, Interval length)
    {
        if (number.IsEmpty) kinds &= ~ReadAsANumber;
        if (length.IsEmpty) kinds &= ~ValueKind.Text;
        return new AbstractValue(kinds, (kinds & ReadAsANumber) == 0 ? Interval.Empty : number, (kinds & ValueKind.Text) == 0 ? Interval.Empty : length);
    }

    private AbstractState Narrowed(AbstractState state, Expr side, AbstractValue left) =>
        left.IsImpossible ? AbstractState.Unreachable : side is Name { Identifier: var name } ? Store(state, name, left) : state;

    /// <summary><c>[ "$answer" = yes ]</c>, <c>-z</c> and <c>-n</c>.</summary>
    private AbstractState AsTextsCompared(AbstractState state, Binary comparison, AbstractValue left, AbstractValue right, bool holds)
    {
        var (first, second) = (AsAText(left), AsAText(right));
        if (comparison.Operator == BinaryOperator.Equal == holds)
        {
            var both = Left(first.Kinds & second.Kinds, first.Number.Meet(second.Number), first.Length.Meet(second.Length));
            if (both.IsImpossible || comparison is { Left: Literal { Value: var one }, Right: Literal { Value: var another } } && !Equals(one, another)) return AbstractState.Unreachable;

            // An array is left as it is: it is its first item that is that text.
            if (!left.IsOnly(BashArray)) state = Narrowed(state, comparison.Left, both);
            return state.IsReachable && !right.IsOnly(BashArray) ? Narrowed(state, comparison.Right, both) : state;
        }

        if (AreOneText(comparison.Left, first, comparison.Right, second)) return AbstractState.Unreachable;
        if (!left.IsOnly(BashArray)) state = NotThatText(state, comparison.Left, first, second);
        return state.IsReachable && !right.IsOnly(BashArray) ? NotThatText(state, comparison.Right, second, first) : state;
    }

    /// <summary>Whether two texts are certainly the same one.</summary>
    private static bool AreOneText(Expr first, AbstractValue left, Expr second, AbstractValue right) =>
        IsEmptyText(left) && IsEmptyText(right) || first is Literal { Value: var one } && second is Literal { Value: var another } && Equals(one, another) ||
        IsAWholeNumber(left) && IsAWholeNumber(right) && left.Number.IsExact && right.Number.IsExact && left.Number.Low == right.Number.Low;

    /// <summary>What is left of a value that is not another: not empty, or not the one number.</summary>
    private AbstractState NotThatText(AbstractState state, Expr side, AbstractValue value, AbstractValue other)
    {
        if (IsEmptyText(other)) return Narrowed(state, side, Left(value.Kinds, value.Number, value.Length.Meet(new Interval(1, double.PositiveInfinity))));
        if (!IsAWholeNumber(other) || !other.Number.IsExact || !IsAWholeNumber(value)) return state;

        var left = Excluding(value, other.Number.Low, true);
        return Narrowed(state, side, Left(left.Kinds, left.Number, left.Length));
    }

    /// <summary><c>[ "$n" -gt 5 ]</c>.</summary>
    private AbstractState AsNumbersRead(AbstractState state, Binary comparison, AbstractValue left, AbstractValue right, bool holds)
    {
        var (first, second) = (AsAText(left), AsAText(right));
        var asked = holds ? comparison.Operator : Opposite(comparison.Operator);
        var (firstLeft, secondLeft) = (Read(first, second, asked, holds), Read(second, first, Mirror(asked), holds));

        // Two texts that both may be no number say nothing of each other where the test fails.
        if (firstLeft is null && secondLeft is null) return state;
        if (firstLeft is { IsImpossible: true } || secondLeft is { IsImpossible: true }) return AbstractState.Unreachable;
        if (firstLeft is not null && !left.IsOnly(BashArray)) state = Narrowed(state, comparison.Left, firstLeft);
        return secondLeft is not null && state.IsReachable && !right.IsOnly(BashArray) ? Narrowed(state, comparison.Right, secondLeft) : state;
    }

    /// <summary>What is left of a value the test read as a number, or null where nothing can be said of it: the other side may be why it failed.</summary>
    private static AbstractValue? Read(AbstractValue value, AbstractValue other, BinaryOperator asked, bool holds)
    {
        if (!holds && other.MayBe(ValueKind.Text)) return null;
        if (!other.MayBe(ReadAsANumber)) return holds ? value with { Kinds = ValueKind.Nothing } : value;

        var kinds = holds ? value.Kinds & ReadAsANumber : value.Kinds;
        var number = value.Number.Meet(Allowed(asked, other.Number, true));
        if (asked == BinaryOperator.NotEqual && other.Number.IsExact && !number.IsEmpty)
            number = Excluding(AbstractValue.Integer(number), other.Number.Low, true) is { IsImpossible: false } without ? without.Number : Interval.Empty;
        return Left(kinds, number, value.Length);
    }

    /// <summary><c>(( n > 5 ))</c> and <c>[[ $n -gt 5 ]]</c>.</summary>
    private AbstractState AsArithmeticCompares(AbstractState state, Binary comparison, AbstractValue left, AbstractValue right, bool holds)
    {
        var (first, second) = (AsBashNumber(left).Number, AsBashNumber(right).Number);
        var asked = holds ? comparison.Operator : Opposite(comparison.Operator);
        if (Worked(first, second, asked) is not { } firstLeft || Worked(second, first, Mirror(asked)) is not { } secondLeft) return AbstractState.Unreachable;

        state = AsArithmeticSays(state, comparison.Left, left, firstLeft);
        return state.IsReachable ? AsArithmeticSays(state, comparison.Right, right, secondLeft) : state;
    }

    private static Interval? Worked(Interval number, Interval other, BinaryOperator asked)
    {
        var left = number.Meet(Allowed(asked, other, true));
        if (left.IsEmpty) return null;
        if (asked != BinaryOperator.NotEqual || !other.IsExact) return left;
        return Excluding(AbstractValue.Integer(left), other.Low, true) is { IsImpossible: false, Number.IsEmpty: false } without ? without.Number : null;
    }

    /// <summary>What a variable holds once arithmetic has compared it.</summary>
    private AbstractState AsArithmeticSays(AbstractState state, Expr side, AbstractValue value, Interval number)
    {
        if (side is not Name { Identifier: var name } || value.IsOnly(BashArray)) return state;
        if (IsAWholeNumber(value)) return Store(state, name, AbstractValue.Integer(number));

        // Of a number [ ] has read, however it is written, arithmetic says for certain only which side of 0 it is on and how far from it at least.
        if (value.IsOnly(ReadAsANumber) && !value.OnlyAsArithmeticReadsIt)
            return Narrowed(state, side, Left(value.Kinds, value.Number.Meet(new Interval(number.Low >= 0 ? number.Low : double.NegativeInfinity, number.High <= 0 ? number.High : double.PositiveInfinity)), value.Length));

        return Store(state, name, AbstractValue.Integer(number) with { OnlyAsArithmeticReadsIt = true });
    }
}
