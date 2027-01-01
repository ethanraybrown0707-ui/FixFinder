using System.Numerics;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>How a path goes on in PHP, by the same rules, seen in PHP 8.4.29, that <see cref="Abstract.Evaluator"/> follows.</summary>
public sealed partial class SymbolicExecutor
{
    private bool IsPhp => _language == SourceLanguage.Php;

    /// <summary>What an expression is worth on the path by PHP's own rules, or null where the rules every language shares say it.</summary>
    private SymbolicValue? PhpValue(Expr expression, Path path)
    {
        switch (expression)
        {
            case Cast cast:
                return PhpCast(cast, path);

            case Member { MemberName: PhpForms.Size } counted:
                return PhpCount(counted, path);

            case Member { MemberName: PhpForms.TextSize } measured:
                return PhpTextSize(measured, path);

            case Member field when FieldName(field) is not null:
                return null;

            case Member member:
                var holder = Evaluate(member.Target, path);
                if (IsNullWarnedOf(member.Span, path, member.Target, holder)) return SymNull.Value;

                // PHP goes on from a field of null with a warning; the way looked for here is the one where nothing was wrong until later.
                if (holder is SymUnknown) IsSomething(member.Target, path);
                return SymUnknown.Value;

            case ElementAccess element:
                return PhpItemAt(element, path);

            case NextItem next:
                var held = next.Items is Name { Identifier: var name } ? path.Taken.GetValueOrDefault(name) - 1 : 0;
                return Evaluate(next.Items, path) switch
                {
                    SymSequence { Items: { } known } when held >= 0 && held < known.Count => known[held],
                    SymRange range => new SymNumber(range.Start + LinearTerm.Of(range.Step * Math.Max(held, 0)), true),
                    _ => SymUnknown.Value,
                };

            case Unary { Operator: UnaryOperator.Negate or UnaryOperator.Plus } signed:
                return AsPhpNumber(signed.Operand, Evaluate(signed.Operand, path), path) is not { } number ? SymUnknown.Value
                    : signed.Operator == UnaryOperator.Plus ? number : number with { Term = -number.Term };

            case Binary { Operator: BinaryOperator.And or BinaryOperator.Or }:
                return null;

            case Binary arithmetic when !IsComparison(arithmetic.Operator):
                return PhpArithmetic(arithmetic, path);

            case NewObject created:
                foreach (var argument in created.Arguments) Evaluate(argument.Value, path);
                ForgetOutside(path);
                return new SymOther(created.Type.Name);

            case CollectionLiteral { Items: var items }:
                return new SymSequence(CollectionKind.Tuple, items.Count, items.Select(item => Evaluate(item, path)).ToList());

            case Opaque form:
                return PhpForm(form, path);

            default:
                return null;
        }
    }

    private SymbolicValue? PhpForm(Opaque form, Path path)
    {
        switch (form)
        {
            case { What: PhpForms.OneMore, Parts: [var array, ..] }:
                var before = PhpArrayIn(array, path);
                var added = form.Parts.Skip(1).Select(part => Evaluate(part, path)).ToList();
                return before is null ? SymUnknown.Value : before with { Length = before.Length + LinearTerm.Of(added.Count), Items = before.Items is { } listed ? [.. listed, .. added] : null };

            case { What: PhpForms.OneFewer, Parts: [var array] }:
                if (PhpArrayIn(array, path) is not { } whole) return SymUnknown.Value;
                return Choose(form, Condition.Of(Constraint.AtLeast(whole.Length, 1)), path) ? new SymSequence(CollectionKind.Tuple, whole.Length - LinearTerm.Of(1)) : new SymSequence(CollectionKind.Tuple, 0, []);

            case { What: PhpForms.WithoutAKey, Parts: [var array, var key] }:
                if (PhpArrayIn(array, path) is not { } keyed) return SymUnknown.Value;
                Evaluate(key, path);
                return new SymSequence(CollectionKind.Tuple, PhpLength(path, keyed.Length - LinearTerm.Of(1), keyed.Length));

            case { What: PhpForms.Reordered, Parts: [var array, ..] }:
                var ordered = PhpArrayIn(array, path);
                foreach (var how in form.Parts.Skip(1)) Evaluate(how, path);
                return ordered is null ? SymUnknown.Value : ordered with { Items = null };

            case { What: PhpForms.KeyedArray, Parts: [Literal { Value: long fewest }, Literal { Value: long most }, ..] }:
                foreach (var part in form.Parts.Skip(2)) Evaluate(part, path);
                return new SymSequence(CollectionKind.Tuple, fewest == most ? LinearTerm.Of(fewest) : PhpLength(path, LinearTerm.Of(fewest), LinearTerm.Of(most)));

            case { What: "a list" }:
                foreach (var part in form.Parts) Evaluate(part, path);
                return new SymSequence(CollectionKind.Tuple, ApproximateLength(path));

            case { What: PhpForms.Range, Parts: [var first, var last] }:
                return FromOneToAnother(form, first, last, path);

            case { What: PhpForms.IsOfKind, Parts: [var asked, Literal { Value: string kind }] }:
                var answer = PhpIsOfKind(Evaluate(asked, path), kind);
                return new SymTruth(answer is Known ? answer : AnsweredBefore(form, asked, kind, path) ?? answer);

            case { What: PhpForms.Clone }:
                foreach (var part in form.Parts) Evaluate(part, path);
                ForgetOutside(path);
                return new SymOther("object");

            // The program stops, or goes to whatever catches what is thrown: nothing after this runs on the path.
            case { What: PhpForms.Thrown or PhpForms.Ending or PhpForms.NoArm }:
                foreach (var part in form.Parts) Evaluate(part, path);
                throw new PathEnded();

            default:
                return null;
        }
    }

    /// <summary>Whether a property or an item is read of null, which gives null too: PHP warns of it, and the path goes on.</summary>
    private bool IsNullWarnedOf(SourceSpan span, Path path, Expr target, SymbolicValue value)
    {
        if (value is SymNull)
        {
            SeenToFail("analysis-null-used", span, path, target);
            return true;
        }

        OutcomeAt("analysis-null-used", span, target);
        return false;
    }

    /// <summary>A value of a type PHP holds a parameter to, with a fresh symbol for what is not known of it.</summary>
    private SymbolicValue PhpFromType(IrType type, string describes, SymbolOrigin origin, Path path, string? variable)
    {
        switch (type.Name)
        {
            case "long":
                var whole = _symbols.New(describes, origin, variable: variable);
                path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(whole, LinearTerm.Of(long.MinValue)), Constraint.AtMost(whole, LinearTerm.Of(long.MaxValue))]);
                return new SymNumber(whole, true);
            case "double":
                return new SymNumber(_symbols.New(describes, origin, isWhole: false, variable: variable), false);
            case "bool":
                var bit = _symbols.New(describes, SymbolOrigin.Flag, variable: variable);
                path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(bit, 0), Constraint.AtMost(bit, 1)]);
                return new SymTruth(Condition.Of(Constraint.AtLeast(bit, 1)));
            case "str":
                return new SymText(Length(describes, SymbolOrigin.TextLength, path, variable));
            case PhpReader.ArrayType:
                return new SymSequence(CollectionKind.Tuple, Length(describes, SymbolOrigin.Length, path, variable));
            case "?":
                return SymUnknown.Value;
            default:
                return new SymOther(type.Name);
        }
    }

    /// <summary>Whether foreach has another item to give, after as many as <paramref name="given"/>: over null it goes round no times, with a warning.</summary>
    private Condition PhpHasAnother(MoreItems more, SymbolicValue items, int given, Path path)
    {
        if (IsNullWarnedOf(more.Span, path, more.Items, items)) return Condition.False;
        return items switch
        {
            SymSequence sequence => Condition.Of(Constraint.AtLeast(sequence.Length, given + 1)),
            SymRange range => Condition.Of(Constraint.AtLeast(HowMany(range), given + 1)),
            SymText or SymNumber or SymTruth => Condition.False,
            _ => Condition.Either,
        };
    }

    /// <summary>The array a variable holds, as a change to it takes it: null becomes one of its own, and what is not known is taken to be one.</summary>
    private SymSequence? PhpArrayIn(Expr array, Path path) => Evaluate(array, path) switch
    {
        SymNull => new SymSequence(CollectionKind.Tuple, 0, []),
        SymSequence held => held with { Kind = CollectionKind.Tuple },
        SymRange range => new SymSequence(CollectionKind.Tuple, HowMany(range)),
        SymUnknown when VariableOf(array) is { } name && !_volatile.Contains(name) => AsSequence(array, path),
        _ => null,
    };

    private LinearTerm PhpLength(Path path, LinearTerm fewest, LinearTerm most)
    {
        var length = ApproximateLength(path);
        path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(length, fewest), Constraint.AtMost(length, most)]);
        return length;
    }

    /// <summary><c>count($items)</c>, which refuses null with a TypeError.</summary>
    private SymbolicValue PhpCount(Member counted, Path path)
    {
        var array = Evaluate(counted.Target, path);
        Dereferenced(counted.Span, path, counted.Target, array);
        if (array is SymUnknown && VariableOf(counted.Target) is { } name && !_volatile.Contains(name)) array = AsSequence(counted.Target, path);

        return array switch
        {
            SymSequence sequence => new SymNumber(sequence.Length, true),
            SymRange range => new SymNumber(HowMany(range), true),
            SymUnknown => new SymNumber(Length(Subject(counted.Target), SymbolOrigin.Length, path), true),
            _ => new SymNumber(ApproximateLength(path), true),
        };
    }

    private SymbolicValue PhpTextSize(Member measured, Path path)
    {
        var text = Evaluate(measured.Target, path);
        if (text is SymUnknown && VariableOf(measured.Target) is { } name && !_volatile.Contains(name) && InputName(name, path) is { } parameter)
        {
            text = new SymText(Length(Named(name), SymbolOrigin.TextLength, path, parameter));
            Changed(path, name, text);
        }

        return new SymNumber(text switch { SymText known => known.Length, SymNull => LinearTerm.Of(0), _ => ApproximateLength(path) }, true);
    }

    /// <summary>An item read by its key. A key that is not there gives null, with a warning.</summary>
    private SymbolicValue PhpItemAt(ElementAccess element, Path path)
    {
        var target = Evaluate(element.Target, path);
        var ofNull = IsNullWarnedOf(element.Span, path, element.Target, target);
        var key = Evaluate(element.Key, path);

        if (ofNull) return SymNull.Value;
        if (target is SymText) return new SymText(PhpLength(path, LinearTerm.Of(0), LinearTerm.Of(1)));
        if (target is not SymSequence { Items: { } items } || key is not SymNumber { Whole: true, Term: { IsConstant: true, Constant: var place } }) return SymUnknown.Value;
        return Position(LinearTerm.Of(place), items.Count) is { } at ? items[at] : SymNull.Value;
    }

    // ---- Numbers ----

    /// <summary>
    /// A value as arithmetic takes it: null is 0, a text is the number it holds, as one that holds none is refused, and something
    /// not known is a number from now on - whole or not, as nothing says which. Null for an array or an object.
    /// </summary>
    private SymNumber? AsPhpNumber(Expr source, SymbolicValue value, Path path)
    {
        switch (value)
        {
            case SymNumber number:
                return number;
            case SymNull:
                return new SymNumber(0, true);
            case SymUnknown:
                var made = AsNumber(source, value, path, whole: false) with { CouldBeWhole = true };
                if (VariableOf(source) is { } name) Changed(path, name, made, isLearned: true);
                return made;
            case SymText { TypedAt: { } typedAt } typed:
                return Parsed(typed, typedAt, whole: false, path) with { CouldBeWhole = true };
            case SymText { Known: { } text } when long.TryParse(text.Trim(), out var whole):
                return new SymNumber(whole, true);
            case SymText or SymTruth:
                return Approximate(whole: false) with { CouldBeWhole = true };
            default:
                return null;
        }
    }

    private SymbolicValue PhpArithmetic(Binary arithmetic, Path path)
    {
        var left = Evaluate(arithmetic.Left, path);
        var right = Evaluate(arithmetic.Right, path);

        // Two arrays can be added as well as two numbers, so where neither side is known neither is taken for a number.
        if (arithmetic.Operator == BinaryOperator.Add && left is SymUnknown or SymSequence or SymRange && right is SymUnknown or SymSequence or SymRange) return SymUnknown.Value;
        if (AsPhpNumber(arithmetic.Left, left, path) is not { } a || AsPhpNumber(arithmetic.Right, right, path) is not { } b) return SymUnknown.Value;

        var whole = a.Whole && b.Whole;
        var couldBeWhole = MayBeWhole(a) && MayBeWhole(b);
        switch (arithmetic.Operator)
        {
            case BinaryOperator.Add:
                return new SymNumber(a.Term + b.Term, whole) { CouldBeWhole = couldBeWhole };
            case BinaryOperator.Subtract:
                return new SymNumber(a.Term - b.Term, whole) { CouldBeWhole = couldBeWhole };
            case BinaryOperator.Multiply when a.Term.IsConstant:
                return new SymNumber(b.Term * a.Term.Constant, whole) { CouldBeWhole = couldBeWhole };
            case BinaryOperator.Multiply when b.Term.IsConstant:
                return new SymNumber(a.Term * b.Term.Constant, whole) { CouldBeWhole = couldBeWhole };
            case BinaryOperator.Multiply:
                return Applied("times", whole, a.Term, b.Term) with { CouldBeWhole = couldBeWhole };
            case not (BinaryOperator.Divide or BinaryOperator.Modulo):
                return Applied(arithmetic.Operator.ToString(), arithmetic.Operator != BinaryOperator.Power, a.Term, b.Term) with { CouldBeWhole = true };
        }

        // Dividing by 0 is an error whichever kind of 0 it is: 7.0 / 0.0 too.
        Check("analysis-division-by-zero", arithmetic.Span, path, arithmetic.Right, [[Constraint.Same(b.Term, 0)]], [Constraint.Different(b.Term, 0)]);
        if (!Constrain(path, [Constraint.Different(b.Term, 0)])) throw new PathEnded();
        if (arithmetic.Operator == BinaryOperator.Modulo) return whole ? Quotient(BinaryOperator.Modulo, a, b, path) : Applied("remainder", whole: true, a.Term, b.Term);
        return DividedAsItComes(arithmetic.Operator, a, b, whole, couldBeWhole);
    }

    private SymbolicValue PhpCast(Cast cast, Path path)
    {
        if (cast.Type.Name == "bool") return new SymTruth(Truth(cast.Value, path));

        var value = Evaluate(cast.Value, path);
        var whole = cast.Type.Name == "long";
        return (cast.Type.Name, value) switch
        {
            ("long", SymNumber { Whole: true }) => value,
            ("long", SymNumber { Term: { IsConstant: true, Constant: var fraction } }) => new SymNumber(LinearTerm.Of(fraction.Sign < 0 ? -(-fraction).Floor() : fraction.Floor()), true),
            ("long", SymNumber number) => CutDown(number, path),
            ("double", SymNumber number) => new SymNumber(number.Term, false),
            ("long" or "double", SymNull) => new SymNumber(0, whole),

            // (int) "abc" is 0, with nothing said, and (int) "12abc" 12.
            ("long" or "double", SymText { TypedAt: { } typedAt } typed) => Parsed(typed, typedAt, whole, path),
            ("long", SymText { Known: { } text }) => new SymNumber(LinearTerm.Of(new Rational(BigInteger.Parse(LeadingWhole().Match(text) is { Success: true, Value: var digits } ? digits.Trim() : "0"), 1)), true),
            ("long" or "double", SymUnknown) => new SymNumber(_symbols.New(Subject(cast), SymbolOrigin.Outside, whole), whole),
            ("long" or "double", _) => Approximate(whole),
            ("str", SymText) => value,
            ("str", SymNull) => new SymText(0, ""),
            _ => new SymText(ApproximateLength(path)),
        };
    }

    [GeneratedRegex(@"^\s*[+-]?[0-9]{1,18}")]
    private static partial Regex LeadingWhole();

    /// <summary>A number without what is after the point: less than one away, and on the side of 0 where the path says which side that is.</summary>
    private SymNumber CutDown(SymNumber number, Path path)
    {
        var cut = _symbols.New("a number without its fraction", SymbolOrigin.Derived);
        var neverBelow = Solve(path.Constraints.Add(Constraint.Below(number.Term, 0))).IsUnsatisfiable;
        var neverAbove = Solve(path.Constraints.Add(Constraint.Above(number.Term, 0))).IsUnsatisfiable;
        path.Constraints = path.Constraints.AddRange([
            neverAbove ? Constraint.AtLeast(cut, number.Term) : Constraint.Above(cut, number.Term - LinearTerm.Of(1)),
            neverBelow ? Constraint.AtMost(cut, number.Term) : Constraint.Below(cut, number.Term + LinearTerm.Of(1)),
        ]);
        return new SymNumber(cut, true);
    }

    // ---- Truth and comparison ----

    /// <summary>Whether PHP takes a value as true: 0, "", "0", null and an empty array are false, and all else is true.</summary>
    private Condition PhpTruth(SymbolicValue value, Path path) => value switch
    {
        SymText { Known: { } text } => text is "" or "0" ? Condition.False : Condition.True,

        // A text of one letter is false where the letter is 0, just as PowerShell's list of one item is as true as the item.
        SymText text => TrueByLength(text.Length, path),
        SymRange => Condition.True,
        _ => TruthOf(value),
    };

    private Condition PhpIsOfKind(SymbolicValue value, string kind) => (value, kind) switch
    {
        (SymUnknown, _) => Condition.Either,
        (SymNumber { Whole: true }, "int" or "integer" or "long" or "numeric" or "scalar") => Condition.True,
        (SymNumber { Whole: false, CouldBeWhole: false }, "float" or "double" or "numeric" or "scalar") => Condition.True,
        (SymNumber { Whole: false, CouldBeWhole: true }, "int" or "integer" or "long" or "float" or "double") => Condition.Either,
        (SymNumber { Whole: false }, "numeric" or "scalar") => Condition.True,
        (SymText, "string" or "scalar") => Condition.True,
        (SymText, "numeric" or "callable") => Condition.Either,
        (SymTruth, "bool" or "scalar") => Condition.True,

        // What a program goes through or counts may be an object of its own too: only one made here is certainly an array.
        (SymSequence { Kind: CollectionKind.List }, "array" or "iterable" or "countable" or "object" or "callable") => Condition.Either,
        (SymSequence or SymRange, "array" or "iterable" or "countable") => Condition.True,
        (SymSequence, "callable") => Condition.Either,
        (SymOther, "object") => Condition.True,
        (SymOther, "callable" or "iterable" or "countable" or "resource") => Condition.Either,
        _ => Condition.False,
    };

    private Condition PhpCompare(Binary comparison, Path path)
    {
        var equality = comparison.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual;
        var asksIfSame = comparison.Operator == BinaryOperator.Equal;

        if (equality && (IsNullLiteral(comparison.Left) || IsNullLiteral(comparison.Right))) return PhpAgainstNull(comparison, asksIfSame, path);

        var left = Evaluate(comparison.Left, path);
        var right = Evaluate(comparison.Right, path);

        // $x == true asks whether $x is true, and $x === true whether it is true itself.
        if (equality && (comparison.Left is Literal { Kind: LiteralKind.Boolean } || comparison.Right is Literal { Kind: LiteralKind.Boolean }))
        {
            var (tested, value, asked) = comparison.Right is Literal { Kind: LiteralKind.Boolean, Value: var second } ? (comparison.Left, left, second is true) : (comparison.Right, right, ((Literal)comparison.Left).Value is true);
            if (comparison.Strict && value is not SymTruth) return value is SymUnknown ? Condition.Either : asksIfSame ? Condition.False : Condition.True;
            var truth = Truth(tested, path);
            return asked == asksIfSame ? truth : truth.Not();
        }

        if (left is SymNull || right is SymNull)
        {
            var other = left is SymNull ? right : left;
            if (!equality || other is SymUnknown) return Condition.Either;
            var same = PhpSameAsNull(other, comparison.Strict, path);
            return asksIfSame ? same : same.Not();
        }

        if (left is SymUnknown && (right is SymNumber || _numeric.Contains(VariableOf(comparison.Left) ?? ""))) left = AsPhpNumber(comparison.Left, left, path)!;
        if (right is SymUnknown && (left is SymNumber || _numeric.Contains(VariableOf(comparison.Right) ?? ""))) right = AsPhpNumber(comparison.Right, right, path)!;

        switch (left, right)
        {
            // 1 === 1.0 is false: one is an int and the other a float.
            case (SymNumber a, SymNumber b) when comparison.Strict && (a.Whole && !MayBeWhole(b) || b.Whole && !MayBeWhole(a)):
                return asksIfSame ? Condition.False : Condition.True;

            case (SymNumber a, SymNumber b):
                return comparison.Operator switch
                {
                    BinaryOperator.Less => Condition.Of(Constraint.Below(a.Term, b.Term)),
                    BinaryOperator.LessOrEqual => Condition.Of(Constraint.AtMost(a.Term, b.Term)),
                    BinaryOperator.Greater => Condition.Of(Constraint.Above(a.Term, b.Term)),
                    BinaryOperator.GreaterOrEqual => Condition.Of(Constraint.AtLeast(a.Term, b.Term)),
                    BinaryOperator.Equal => Condition.Of(Constraint.Same(a.Term, b.Term)),
                    _ => Condition.Of(Constraint.Different(a.Term, b.Term)),
                };

            // "1" == "01" is true, as both are numbers, so of two texts written differently only === is sure they differ, or == where one is no number.
            case (SymText { Known: { } first }, SymText { Known: { } second }) when equality && (first == second || comparison.Strict || !StartsLikeANumber(first) || !StartsLikeANumber(second)):
                return (first == second) == asksIfSame ? Condition.True : Condition.False;

            // $items == [] and $items === []: an array with nothing in it is the only one that is the same.
            case (SymSequence a, SymSequence b) when equality && (a.Length is { IsConstant: true, Constant.IsZero: true } || b.Length is { IsConstant: true, Constant.IsZero: true }):
                var bothEmpty = Condition.Of(Constraint.Same(a.Length, b.Length));
                return asksIfSame ? bothEmpty : bothEmpty.Not();

            // $name === '' leaves the length to say it.
            case (SymText a, SymText b) when equality && (a.Known == "" || b.Known == ""):
                var bothBlank = Condition.Of(Constraint.Same(a.Length, b.Length));
                return asksIfSame ? bothBlank : bothBlank.Not();

            default:
                return Condition.Either;
        }
    }

    private static bool StartsLikeANumber(string text) => text.TrimStart() is [var first, ..] && (char.IsAsciiDigit(first) || first is '.' or '-' or '+');

    /// <summary>Whether a value that is known not to be null is still the same as it: with == so are 0, "", false and an empty array.</summary>
    private Condition PhpSameAsNull(SymbolicValue value, bool strictly, Path path) => value switch
    {
        SymNull => Condition.True,
        SymUnknown => Condition.Either,
        _ when strictly => Condition.False,
        SymText text => Condition.Of(Constraint.Same(text.Length, 0)),
        _ => PhpTruth(value, path).Not(),
    };

    private Condition PhpAgainstNull(Binary comparison, bool asksIfSame, Path path)
    {
        var tested = IsNullLiteral(comparison.Left) ? comparison.Right : comparison.Left;
        var value = Evaluate(tested, path);

        if (value is SymUnknown && VariableOf(tested) is var name && !(name is not null && _volatile.Contains(name)))
        {
            var parameter = InputName(name, path);

            // PHP itself keeps null out of a parameter whose type leaves no room for it.
            if (comparison.AskedInPassing || parameter is not null && IsSaidToBeThere(parameter)) return asksIfSame ? Condition.False : Condition.True;
            if (Choose(comparison, IsNothing(tested, (Literal)(IsNullLiteral(comparison.Left) ? comparison.Left : comparison.Right), strictly: false, path) ?? Condition.Either, path))
            {
                // Tested for truth before: where it was true it is not null.
                if (name is not null && path.Truths.TryGetValue(name, out var truth) && !Constrain(path, [Constraint.AtMost(truth, 0)])) throw new PathEnded();
                value = SymNull.Value;
                if (name is not null) Changed(path, name, value, isLearned: true);
                if (parameter is null) path.OutsideDecided = true;
                else path.NullParameters = path.NullParameters.Add(parameter);
                path.Facts = path.Facts.Add($"{Subject(tested)} is {NullWord}");
            }
            else
            {
                if (parameter is not null && !path.NotNullParameters.Contains(parameter)) path.NotNullParameters = path.NotNullParameters.Add(parameter);
                return asksIfSame ? Condition.False : Condition.True;
            }
        }

        var same = PhpSameAsNull(value, comparison.Strict, path);
        return asksIfSame ? same : same.Not();
    }

    // ---- Calls ----

    private SymbolicValue PhpCall(Call call, Path path)
    {
        if (call.Callee is Name { Identifier: ['\\', .. var own] })
        {
            // sort($items) is given $items to change: what it is given is what it held before that.
            var given = call.Arguments.Select(argument => argument.Value is AssignValue { Target: var handed } ? Evaluate(handed, path) : Evaluate(argument.Value, path)).ToList();
            foreach (var changed in call.Arguments.Select(argument => argument.Value).OfType<AssignValue>()) Evaluate(changed, path);
            if (!Abstract.Evaluator.KeepsToItself(call))
            {
                ForgetOutside(path);
                ForgetWhatItMayChange(call, path);
            }

            return PhpFunctionGives(own, call, given, path);
        }

        if (call.Callee is Member member) Receiver(member, path);
        else Evaluate(call.Callee, path);
        foreach (var argument in call.Arguments) Evaluate(argument.Value, path);
        ForgetOutside(path);
        ForgetWhatItMayChange(call, path);
        return SymUnknown.Value;
    }

    private SymbolicValue PhpFunctionGives(string name, Call call, IReadOnlyList<SymbolicValue> given, Path path)
    {
        SymSequence Items(LinearTerm length) => new(CollectionKind.Tuple, length);
        LinearTerm? HowManyIn(int place) => place < given.Count ? given[place] switch { SymSequence array => array.Length, SymRange range => HowMany(range), _ => (LinearTerm?)null } : null;

        switch (name)
        {
            case "max" or "min" or "array_rand" when given.Count == 1 || name == "array_rand":
                var array = given[0] is SymUnknown && VariableOf(call.Arguments[0].Value) is { } unknown && !_volatile.Contains(unknown) ? AsSequence(call.Arguments[0].Value, path) : given[0];
                if (array is not SymSequence { Length: var items }) return SymUnknown.Value;
                Check("analysis-empty-collection", call.Span, path, call.Arguments[0].Value, [[Constraint.Same(items, 0)]], [Constraint.AtLeast(items, 1)], call.Arguments[0].Value);
                if (!Constrain(path, [Constraint.AtLeast(items, 1)])) throw new PathEnded();
                return SymUnknown.Value;

            case "max" or "min" when given is [SymNumber a, SymNumber b]:
                return Choose(call, Condition.Of(Constraint.AtMost(a.Term, b.Term)), path) == (name == "min") ? a : b;

            case "abs" when given is [SymNumber magnitude]:
                return Choose(call, Condition.Of(Constraint.AtLeast(magnitude.Term, 0)), path) ? magnitude : magnitude with { Term = -magnitude.Term };

            case "floor" or "ceil" when given is [SymNumber number]:
                if (number.Whole) return new SymNumber(number.Term, false);
                var rounded = _symbols.New("a rounded number", SymbolOrigin.Derived);
                path.Constraints = path.Constraints.AddRange(name == "floor"
                    ? [Constraint.AtMost(rounded, number.Term), Constraint.Above(rounded, number.Term - LinearTerm.Of(1))]
                    : [Constraint.AtLeast(rounded, number.Term), Constraint.Below(rounded, number.Term + LinearTerm.Of(1))]);
                return new SymNumber(rounded, false);

            // Nothing to add up comes to 0.
            case "array_sum" when HowManyIn(0) is { IsConstant: true, Constant.IsZero: true }:
                return new SymNumber(0, true);

            case "rand" or "mt_rand" or "random_int" when given is [SymNumber least, SymNumber most]:
                var drawn = _symbols.New(Subject(call), SymbolOrigin.Outside);
                path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(drawn, least.Term), Constraint.AtMost(drawn, most.Term)]);
                return new SymNumber(drawn, true);

            case "array_keys" or "array_values" or "array_reverse" when given.Count == 1 && HowManyIn(0) is { } all:
                return given[0] is SymSequence { Items: not null } whole && name == "array_values" ? whole : Items(all);
            case "array_map" when given.Count == 2 && HowManyIn(1) is { } mapped:
                return Items(mapped);
            case "array_filter" or "array_slice" or "array_diff" or "array_diff_key" or "array_intersect" or "array_intersect_key" or "array_unique" or "array_flip" or "array_column" when HowManyIn(0) is { } most:
                return Items(PhpLength(path, LinearTerm.Of(0), most));
            case "explode" or "str_split":
                return Items(AtLeastOne(path));

            case "strtoupper" or "strtolower" or "strrev" or "ucfirst" or "lcfirst" or "ucwords" when given is [SymText text, ..]:
                return new SymText(text.Length);
            case "trim" or "ltrim" or "rtrim" or "chop" when given is [SymText { TypedAt: not null } typed]:
                return Trimmed(typed, path);
            case "trim" or "ltrim" or "rtrim" or "chop" when given is [SymText text, ..]:
                return new SymText(PhpLength(path, LinearTerm.Of(0), text.Length));
        }

        return PhpFunctions.Named(name) switch
        {
            { Returns: ["int"] } => new SymNumber(_symbols.New(Subject(call), SymbolOrigin.Outside), true),
            { Returns: ["float"] } => new SymNumber(_symbols.New(Subject(call), SymbolOrigin.Outside, isWhole: false), false),
            { Returns: ["string"] } => new SymText(ApproximateLength(path)),
            { Returns: ["array"] } => Items(ApproximateLength(path)),
            { Returns: ["bool"] } => new SymTruth(Condition.Either),
            { Returns: ["null"] or ["void"] } => SymNull.Value,
            _ => SymUnknown.Value,
        };
    }

    // ---- What is written ----

    /// <summary>What is written to an item or a property, where PHP's rules differ. False where the shared ones see to it.</summary>
    private bool PhpAssign(Expr target, SymbolicValue value, Path path)
    {
        switch (target)
        {
            case Member member when FieldName(member) is null:
                Receiver(member, path);
                return true;

            case ElementAccess element:
                PhpItemGiven(element, value, path);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// <c>$items[$key] = 5</c> gives $items another array: as many items as it had, or one more. Nothing else that held the old one
    /// is changed. A variable that held null holds an array from then on.
    /// </summary>
    private void PhpItemGiven(ElementAccess element, SymbolicValue value, Path path)
    {
        Expr root = element;
        while (root is ElementAccess inner)
        {
            Evaluate(inner.Key, path);
            root = inner.Target;
        }

        if (VariableOf(root) is not { } name)
        {
            // $user->items[] = 5 changes a property, so where $user is null it is an error, as giving it a value is.
            if (root is Member property) Receiver(property, path);
            else Evaluate(root, path);
            return;
        }

        var directly = ReferenceEquals(root, element.Target);
        SymbolicValue given = Evaluate(root, path) switch
        {
            SymNull => new SymSequence(CollectionKind.Tuple, 1),
            SymRange range => new SymSequence(CollectionKind.Tuple, PhpLength(path, HowMany(range), HowMany(range) + LinearTerm.Of(1))),
            SymSequence { Items: { } items } listed when Evaluate(element.Key, path) is SymNumber { Whole: true, Term: { IsConstant: true, Constant: { IsInteger: true } place } } && directly && place.Sign >= 0 && place <= new Rational(items.Count, 1) =>
                Replaced(listed, items, (int)place.Numerator, value),
            SymSequence array => new SymSequence(CollectionKind.Tuple, AtLeastOneOf(PhpLength(path, array.Length, array.Length + LinearTerm.Of(1)), path)),
            _ => SymUnknown.Value,
        };

        Unalias(path, name);
        Set(path, name, given);
        path.Reassigned = path.Reassigned.Add(name);
    }

    private static LinearTerm AtLeastOneOf(LinearTerm length, Path path)
    {
        path.Constraints = path.Constraints.Add(Constraint.AtLeast(length, 1));
        return length;
    }

    private static SymSequence Replaced(SymSequence array, IReadOnlyList<SymbolicValue> items, int place, SymbolicValue value) =>
        place == items.Count
            ? array with { Length = array.Length + LinearTerm.Of(1), Items = [.. items, value] }
            : array with { Items = items.Select((item, at) => at == place ? value : item).ToList() };
}
