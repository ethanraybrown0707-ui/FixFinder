using System.Globalization;
using System.Numerics;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>How a path goes on in Bash, by the same rules, seen in Bash 5.3.15, that <see cref="Abstract.Evaluator"/> follows.</summary>
/// <remarks>
/// What a test Axiom does not follow says of a variable is not known either: past <c>is_valid "$n" || exit</c> nothing is said of what
/// n can be, so 0 is not said to be typed where the script may have turned it away.
/// </remarks>
public sealed partial class SymbolicExecutor
{
    private bool IsBash => _language == SourceLanguage.Bash;

    /// <summary>What an expression is worth on the path by Bash's own rules, or null where the rules every language shares say it.</summary>
    private SymbolicValue? BashValue(Expr expression, Path path)
    {
        switch (expression)
        {
            case Name { Identifier: BashForms.HowManyGiven } many when Read(many.Identifier, path) is SymUnknown:
                var given = new SymNumber(Length(Named(many.Identifier), SymbolOrigin.Outside, path), true);
                if (!_volatile.Contains(many.Identifier)) Changed(path, many.Identifier, given);
                return given;

            // What was given is one text, whichever variables it is put in.
            case Name { Identifier: ['$', >= '1' and <= '9', ..] } place when !_volatile.Contains(place.Identifier) && !path.Reassigned.Contains(place.Identifier) && Read(place.Identifier, path) is SymUnknown:
                var text = new SymText(_symbols.New(Named(place.Identifier), SymbolOrigin.TextLength, variable: place.Identifier)) { GivenAs = place.Identifier };
                path.Constraints = path.Constraints.Add(Constraint.AtLeast(text.Length, 0));
                Changed(path, place.Identifier, text);
                return text;

            case Member { MemberName: BashForms.Items } counted:
                return new SymNumber(ArrayIn(counted.Target, path) is { } array ? array.Length : ApproximateLength(path), true);

            case Member { MemberName: BashForms.Characters } measured:
                return new SymNumber(Evaluate(measured.Target, path) switch
                {
                    SymText measuredText => measuredText.Length,
                    SymNumber { Term: { IsConstant: true, Constant: { IsInteger: true, Numerator: var number } } } => LinearTerm.Of(number.ToString(CultureInfo.InvariantCulture).Length),
                    _ => ApproximateLength(path),
                }, true);

            case ElementAccess element:
                return BashItemAt(element, path);

            case Unary { Operator: not UnaryOperator.Not } signed:
                var operand = AsBashNumber(signed.Operand, Evaluate(signed.Operand, path), path);
                return signed.Operator switch
                {
                    UnaryOperator.Negate => operand with { Term = -operand.Term },
                    UnaryOperator.BitNot => operand with { Term = -operand.Term - LinearTerm.Of(1) },
                    _ => operand,
                };

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or }:
                return null;

            case Binary arithmetic when !IsComparison(arithmetic.Operator):
                var left = AsBashNumber(arithmetic.Left, Evaluate(arithmetic.Left, path), path);
                var right = AsBashNumber(arithmetic.Right, Evaluate(arithmetic.Right, path), path);
                return WorkedOut(arithmetic.Operator, left, right) ?? Arithmetic(arithmetic, left, right, path);

            case Call call:
                return BashCall(call, path);

            case Opaque form:
                return BashForm(form, path);

            default:
                return null;
        }
    }

    /// <summary>A power, a shift or a mask of two numbers that are both known; null for the operations every language's rules follow.</summary>
    private static SymNumber? WorkedOut(BinaryOperator operation, SymNumber left, SymNumber right)
    {
        if (left.Term is not { IsConstant: true, Constant: { IsInteger: true, Numerator: var a } } || right.Term is not { IsConstant: true, Constant: { IsInteger: true, Numerator: var b } }) return null;
        BigInteger? result = operation switch
        {
            BinaryOperator.Power when b >= 0 && b < 64 => BigInteger.Pow(a, (int)b),
            BinaryOperator.ShiftLeft when b >= 0 && b < 63 && a >= 0 => a << (int)b,
            BinaryOperator.ShiftRight when b >= 0 && b < 63 && a >= 0 => a >> (int)b,
            BinaryOperator.BitAnd => a & b,
            BinaryOperator.BitOr => a | b,
            BinaryOperator.BitXor => a ^ b,
            _ => null,
        };
        return result is { } known && known >= long.MinValue && known <= long.MaxValue ? new SymNumber(LinearTerm.Of(new Rational(known, 1)), true) : null;
    }

    private SymbolicValue? BashForm(Opaque form, Path path)
    {
        switch (form)
        {
            case { What: BashForms.Range, Parts: [var first, var last] }:
                return FromOneToAnother(form, first, last, path);

            case { What: BashForms.Upward, Parts: [var first, var last] }:
                var (from, to) = (AsBashNumber(first, Evaluate(first, path), path), AsBashNumber(last, Evaluate(last, path), path));
                return new SymRange(from.Term, to.Term + LinearTerm.Of(1), Rational.One);

            case { What: BashForms.Words, Parts: [Literal { Value: long fewest }, Literal { Value: long most }, ..] }:
                foreach (var part in form.Parts.Skip(2)) Evaluate(part, path);
                if (fewest == most) return new SymSequence(CollectionKind.List, LinearTerm.Of(fewest));
                var many = ApproximateLength(path);
                path.Constraints = path.Constraints.Add(Constraint.AtLeast(many, fewest));
                if (most >= 0) path.Constraints = path.Constraints.Add(Constraint.AtMost(many, most));
                return new SymSequence(CollectionKind.List, many);

            case { What: BashForms.WithAnItem, Parts: [var array, var key, var item] }:
                return WithAnItem(ArrayIn(array, path), Evaluate(key, path), Evaluate(item, path), path);

            case { What: BashForms.WithoutAnItem, Parts: [var array] }:
                return ArrayIn(array, path) is { } whole ? new SymSequence(CollectionKind.List, OneMoreOrFewer(whole.Length - LinearTerm.Of(1), whole.Length, path)) : SymUnknown.Value;

            case { What: BashForms.WithMore, Parts: [var array, var added] }:
                var (had, more) = (ArrayIn(array, path), Evaluate(added, path) as SymSequence);
                if (had is null || more is null) return new SymSequence(CollectionKind.List, ApproximateLength(path));
                return new SymSequence(CollectionKind.List, had.Length + more.Length, had.Items is { } before && more.Items is { } after ? [.. before, .. after] : null);

            case { What: BashForms.TypedText }:
                return Typed(form.Span.Line, path);

            case { What: BashForms.NoNumber }:
                foreach (var part in form.Parts) Evaluate(part, path);
                return new SymText(AtLeastOne(path));

            case { What: BashForms.WholeNumber or BashForms.NeverBelowZero or BashForms.Random or BashForms.Count }:
                foreach (var part in form.Parts) Evaluate(part, path);
                var made = _symbols.New(Subject(form), SymbolOrigin.Outside);
                if (form.What != BashForms.WholeNumber) path.Constraints = path.Constraints.Add(Constraint.AtLeast(made, 0));
                if (form.What == BashForms.Random) path.Constraints = path.Constraints.Add(Constraint.AtMost(made, 32767));
                return new SymNumber(made, true);

            // How a command ended may say what one of the values it was given is: expr "$n" + 1, and then if [ $? -ne 0 ].
            case { What: BashForms.Status }:
                NotKnownFromHere(form, path);
                var status = _symbols.New(Subject(form), SymbolOrigin.Outside);
                path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(status, 0), Constraint.AtMost(status, 255)]);
                return new SymNumber(status, true);

            case { What: BashForms.Worked or BashForms.WhatItHoldsRun }:
                foreach (var part in form.Parts) Evaluate(part, path);
                NotKnownFromHere(form, path);
                return new SymTruth(Condition.Either);

            case { What: BashForms.OfAPattern, Parts: [var subject, ..] }:
                return new SymTruth(OfAPattern(form, subject, path));

            default:
                foreach (var part in form.Parts) Evaluate(part, path);
                return SymUnknown.Value;
        }
    }

    /// <summary>
    /// Forgets the values a test Axiom does not follow was asked about, but for those written out in the script: which of them get past it
    /// is not known. Every other variable that holds the same value, or one worked out from it, is forgotten with them.
    /// </summary>
    private void NotKnownFromHere(Expr asked, Path path)
    {
        var parts = IrWalk.Within(asked).ToList();
        var given = parts.OfType<AssignValue>().Select(assigned => VariableOf(assigned.Target)).ToHashSet();
        var named = parts.OfType<Name>().Select(name => name.Identifier).Where(name => !given.Contains(name) && !IsWrittenOut(Read(name, path))).ToHashSet(StringComparer.Ordinal);
        if (named.Count == 0) return;

        var askedOf = named.SelectMany(name => SymbolsOf(Read(name, path), path)).ToHashSet();
        if (askedOf.Count > 0) named.UnionWith(path.Store.Where(held => SymbolsOf(held.Value, path).Any(askedOf.Contains)).Select(held => held.Key));
        Forget(path, [.. named]);
        path.Reassigned = path.Reassigned.Union(named);
    }

    /// <summary>The symbols a value is made of, with the number a text is where that was asked for.</summary>
    private static IEnumerable<int> SymbolsOf(SymbolicValue value, Path path) => value switch
    {
        SymNumber number => number.Term.Symbols,
        SymText text => text.Length.Symbols.Concat(text.Length.Symbols.SelectMany(measured => path.Parsed.TryGetValue((measured, true), out var number) ? number.Symbols : [])),
        _ => [],
    };

    private static bool IsWrittenOut(SymbolicValue value) => value is SymText { Known: not null } or SymNumber { Term.IsConstant: true } or SymSequence or SymRange;

    // ---- arrays ----

    /// <summary>The array a variable holds; one that is not set holds nothing.</summary>
    private SymSequence? ArrayIn(Expr array, Path path) => Evaluate(array, path) switch
    {
        SymSequence held => held,
        SymRange range => new SymSequence(CollectionKind.List, HowMany(range)),
        SymText { Known: "" } => new SymSequence(CollectionKind.List, 0, []),
        SymUnknown when VariableOf(array) is { } name && !_volatile.Contains(name) => AsSequence(array, path),
        _ => null,
    };

    private SymbolicValue BashItemAt(ElementAccess element, Path path)
    {
        var target = Evaluate(element.Target, path);
        if (Evaluate(element.Key, path) is not SymNumber { Term: { IsConstant: true, Constant: var place } } || target is not SymSequence { Items: { } items }) return SymUnknown.Value;
        return Position(LinearTerm.Of(place), items.Count, fromEnd: true) is { } at ? items[at] : place.Sign >= 0 ? new SymText(0, "") : SymUnknown.Value;
    }

    private SymbolicValue WithAnItem(SymSequence? array, SymbolicValue key, SymbolicValue item, Path path)
    {
        if (array is null) return new SymSequence(CollectionKind.List, AtLeastOne(path));
        if (array.Items is { } items && key is SymNumber { Term: { IsConstant: true, Constant: { IsInteger: true } place } } && place.Sign >= 0 && place <= new Rational(items.Count, 1)) return Replaced(array, items, (int)place.Numerator, item);
        return new SymSequence(CollectionKind.List, AtLeastOneOf(OneMoreOrFewer(array.Length, array.Length + LinearTerm.Of(1), path), path));
    }

    private LinearTerm OneMoreOrFewer(LinearTerm fewest, LinearTerm most, Path path)
    {
        var length = ApproximateLength(path);
        path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(length, fewest), Constraint.AtMost(length, most)]);
        return length;
    }

    /// <summary><c>(( counts[i]++ ))</c>. False where what is given a value is no array's item.</summary>
    private bool BashAssign(Expr target, SymbolicValue value, Path path)
    {
        if (target is not ElementAccess { Target: Name { Identifier: var name } array, Key: var key }) return false;
        var given = WithAnItem(ArrayIn(array, path), Evaluate(key, path), value, path);
        Unalias(path, name);
        Set(path, name, given);
        path.Reassigned = path.Reassigned.Add(name);
        return true;
    }

    // ---- calls ----

    /// <summary>
    /// A call of one of the script's own functions, which gives back a status, or of $( ) and eval. A function can leave the script where it
    /// does not like what it is given - check "$n" - so of what it was given nothing more is said.
    /// </summary>
    private SymbolicValue BashCall(Call call, Path path)
    {
        foreach (var argument in call.Arguments) Evaluate(argument.Value, path);
        if (call.Callee is Name { Identifier: BashForms.OutputOf }) return SymUnknown.Value;

        NotKnownFromHere(call, path);
        ForgetOutside(path);
        var status = _symbols.New(Subject(call), SymbolOrigin.Outside);
        path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(status, 0), Constraint.AtMost(status, 255)]);
        return new SymNumber(status, true);
    }

    // ---- numbers ----

    /// <summary>A value as arithmetic takes it: an empty one is 0, a text is the number it holds, and something not known is a number from now on.</summary>
    private SymNumber AsBashNumber(Expr source, SymbolicValue value, Path path)
    {
        switch (value)
        {
            case SymNumber number:
                return number;
            case SymTruth truth:
                return new SymNumber(Choose(source, truth.Condition, path) ? 1 : 0, true);
            case SymText { Known: "" }:
                return new SymNumber(0, true);
            case SymText { Known: null } text when NumberIn(text, path) is { } read:
                KeptFrom(KeptAs(source, value), read, path);
                return read;
            case SymUnknown:
                var made = AsNumber(source, value, path, whole: true);
                KeptFrom(KeptAs(source, value), made, path);
                return made;
            default:
                return Approximate(whole: true);
        }
    }

    /// <summary>The number a text is that was typed or given: the same one each time, whichever variable holds it.</summary>
    private SymNumber? NumberIn(SymText text, Path path)
    {
        if (text.TypedAt is { } line) return Parsed(text, line, whole: true, path);
        if (text.GivenAs is not { } given || text.Length.Symbols.ToList() is not [var measured]) return null;
        if (!path.Parsed.TryGetValue((measured, true), out var number))
        {
            number = _symbols.New(Named(given), SymbolOrigin.Parameter, isWhole: true, given);
            path.Parsed = path.Parsed.SetItem((measured, true), number);
        }

        return new SymNumber(number, true);
    }

    /// <summary>What answers about a value are kept under: the text itself, where it was typed or given, and else the variable. Null where it is neither.</summary>
    private string? KeptAs(Expr side, SymbolicValue value) =>
        value is SymText { Known: null, Length: var length } and ({ TypedAt: not null } or { GivenAs: not null }) && length.Symbols.ToList() is [var measured] ? $"text {measured}"
        : VariableOf(side) is { } name && !_volatile.Contains(name) ? name : null;

    /// <summary>Whether a value is of a kind, or a text, answered the same way each time until the variable holds another.</summary>
    private Condition AnsweredAlike(Expr test, string? keptAs, string asked, Path path)
    {
        if (keptAs is null) return Condition.Either;
        if (!path.OfTypes.TryGetValue((keptAs, asked), out var answer))
        {
            answer = _symbols.New($"`{Quote(test)}`", SymbolOrigin.Flag);
            path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(answer, 0), Constraint.AtMost(answer, 1)]);
            path.OfTypes = path.OfTypes.SetItem((keptAs, asked), answer);
        }

        return Condition.Of(Constraint.AtLeast(answer, 1));
    }

    /// <summary>What was asked of a value as a text is as true of it as a number: past <c>[ "$n" = 0 ] &amp;&amp; exit</c> it is not 0.</summary>
    private static void KeptFrom(string? name, SymNumber made, Path path)
    {
        foreach (var ((variable, asked), bit) in path.OfTypes)
        {
            if (variable == name && long.TryParse(asked, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && path.Constraints.Contains(Constraint.AtLeast(bit, 1).Negated()))
                path.Constraints = path.Constraints.Add(Constraint.Different(made.Term, number));
        }
    }

    // ---- tests ----

    private Condition BashCompare(Binary comparison, Path path)
    {
        var left = Evaluate(comparison.Left, path);
        var right = Evaluate(comparison.Right, path);

        if (comparison.Strict)
        {
            var same = SameText(comparison, left, right, path);
            return comparison.Operator == BinaryOperator.Equal ? same : same.Not();
        }

        // [ "" -gt 5 ] is an error, and so fails, whichever way it asks.
        if (comparison.FailsForText && (IsNoNumber(left) || IsNoNumber(right))) return Condition.False;

        var (a, b) = (AsBashNumber(comparison.Left, left, path), AsBashNumber(comparison.Right, right, path));
        return Condition.Of(comparison.Operator switch
        {
            BinaryOperator.Less => Constraint.Below(a.Term, b.Term),
            BinaryOperator.LessOrEqual => Constraint.AtMost(a.Term, b.Term),
            BinaryOperator.Greater => Constraint.Above(a.Term, b.Term),
            BinaryOperator.GreaterOrEqual => Constraint.AtLeast(a.Term, b.Term),
            BinaryOperator.Equal => Constraint.Same(a.Term, b.Term),
            _ => Constraint.Different(a.Term, b.Term),
        });
    }

    private static bool IsNoNumber(SymbolicValue value) => value is SymText { Known: { } text } && !BigInteger.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);

    private Condition SameText(Binary comparison, SymbolicValue left, SymbolicValue right, Path path)
    {
        if (left is SymTruth) left = AsBashNumber(comparison.Left, left, path);
        if (right is SymTruth) right = AsBashNumber(comparison.Right, right, path);
        if (comparison.Left is Name { Identifier: var once } && comparison.Right is Name { Identifier: var again } && once == again && !_volatile.Contains(once)) return Condition.True;

        return (left, right) switch
        {
            (SymNumber a, SymNumber b) => Condition.Of(Constraint.Same(a.Term, b.Term)),
            (SymText { Known: { } first }, SymText { Known: { } second }) => first == second ? Condition.True : Condition.False,
            (_, SymText { Known: not null } or SymNumber { Term.IsConstant: true }) => IsTheText(comparison, comparison.Left, left, right, path),
            (SymText { Known: not null } or SymNumber { Term.IsConstant: true }, _) => IsTheText(comparison, comparison.Right, right, left, path),
            _ => NotFollowed(),
        };

        Condition NotFollowed()
        {
            NotKnownFromHere(comparison, path);
            return Condition.Either;
        }
    }

    /// <summary>
    /// Whether a value is a text the script writes out. Where it is, it is that text from now on; where it is not, the answer is kept, so
    /// the same test comes out the same way until the variable is given another value.
    /// </summary>
    private Condition IsTheText(Binary comparison, Expr side, SymbolicValue value, SymbolicValue known, Path path)
    {
        var written = known is SymText { Known: { } text } ? text : ((SymNumber)known).Term.Constant.ToString();
        switch (value)
        {
            // 05 is a text, and [ "$n" -eq 5 ] was true of it.
            case SymNumber:
                return IsNoNumber(known) ? Condition.False : Condition.Either;

            case SymText { Known: null } read when known is SymNumber number && NumberIn(read, path) is { } readAs:
                return Condition.Of(Constraint.Same(readAs.Term, number.Term));

            case SymText or SymUnknown:
                var answer = value is SymText measured ? Condition.Of(Constraint.Same(measured.Length, written.Length)) : Condition.True;
                if (answer is Known { Value: false }) return Condition.False;
                if (written.Length > 0 || value is SymUnknown) answer = AnsweredAlike(comparison, KeptAs(side, value), written, path);
                if (VariableOf(side) is not { } name || _volatile.Contains(name)) return answer;
                if (!Choose(comparison, answer, path)) return Condition.False;
                Changed(path, name, known);
                return Condition.True;

            default:
                return Condition.Either;
        }
    }

    /// <summary>
    /// Whether a value is of a pattern, which says which numbers it can be: past <c>[[ $n =~ ^[0-9]+$ ]]</c> what was typed is 0 or more. Where
    /// a pattern takes some of them and not others, or none of them, nothing more is said of what was typed.
    /// </summary>
    private Condition OfAPattern(Opaque form, Expr subject, Path path)
    {
        var value = Evaluate(subject, path);
        if (value is not SymText { Known: null } text || NumberIn(text, path) is not { } number || VariableOf(subject) is not { } name)
        {
            if (value is not SymUnknown) NotKnownFromHere(subject, path);
            return AnsweredAlike(form, KeptAs(subject, value), $"of the pattern {IrText.AsWritten(form)}", path);
        }

        if (form.Parts is not [_, Literal { Value: bool above }, Literal { Value: bool zero }, Literal { Value: bool below }])
        {
            NotKnownFromHere(subject, path);
            return Condition.Either;
        }

        var isOfIt = Choose(form, Condition.Either, path);
        if (NumbersLeft(number.Term, above == isOfIt, zero == isOfIt, below == isOfIt) is not { } left) Forget(path, [name]);
        else if (!Constrain(path, left)) throw new PathEnded();
        return isOfIt ? Condition.True : Condition.False;
    }

    /// <summary>What a number is where only those above 0, 0 itself, or those below it are left; null where none is.</summary>
    private static IReadOnlyList<Constraint>? NumbersLeft(LinearTerm number, bool above, bool zero, bool below) => (above, zero, below) switch
    {
        (true, true, true) => [],
        (true, true, false) => [Constraint.AtLeast(number, 0)],
        (true, false, true) => [Constraint.Different(number, 0)],
        (true, false, false) => [Constraint.AtLeast(number, 1)],
        (false, true, true) => [Constraint.AtMost(number, 0)],
        (false, true, false) => [Constraint.Same(number, 0)],
        (false, false, true) => [Constraint.AtMost(number, -1)],
        _ => null,
    };
}
