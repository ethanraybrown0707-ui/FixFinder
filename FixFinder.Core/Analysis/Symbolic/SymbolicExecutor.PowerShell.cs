using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>
/// How a path goes on in PowerShell, by the same rules, seen in Windows PowerShell 5.1, that <see cref="Abstract.Evaluator"/>
/// follows. The one that matters most to a path is that an error stops its statement alone: dividing by zero, or calling a
/// method on $null, says so and goes on with the next statement, with what the failed one would have set left as it was.
/// </summary>
public sealed partial class SymbolicExecutor
{
    private bool IsPowerShell => _language == SourceLanguage.PowerShell;

    /// <summary>The path as it was before the step being followed, for a step that fails and is left undone.</summary>
    private Path? _beforeStep;

    /// <summary>
    /// The way on where a step fails, in PowerShell: the next statement runs, and what the failed one was to set may hold what it
    /// did before. Nothing on that way is reported, as a script whose errors are made to stop it never takes it. Inside a try the
    /// handler takes over instead, which is followed from the try itself.
    /// </summary>
    private void GoesOnWithout(IReadOnlyList<Constraint> failing)
    {
        if (!IsPowerShell || _beforeStep is not { } before) return;

        var block = _graph.Blocks[before.Block];
        if (block.ExceptionTargets.Count > 0) return;
        if (before.Instruction >= block.Instructions.Count)
        {
            // A test that fails leaves its whole if or while undone, which no step here stands for.
            _report.Complete = false;
            return;
        }

        var undone = before.Copy();
        undone.Constraints = undone.Constraints.AddRange(failing.Where(constraint => constraint.Constant != true));
        Drop(undone, AssignedBy(block.Instructions[before.Instruction]));
        undone.Approximated = true;
        undone.Instruction++;
        FinishRun(undone);
        if (_seen.Add($"{undone.Instruction} without the step before|{Fingerprint(undone)}")) _pending.Push(undone);
    }

    private static IEnumerable<string> AssignedBy(Instruction instruction) => instruction switch
    {
        AssignInstruction assign => IrWalk.Names(assign.Target).Concat(Assigned(assign.Value)),
        DeclareInstruction declare => [declare.Variable],
        EvaluateInstruction evaluate => Assigned(evaluate.Value),
        _ => [],
    };

    /// <summary>What an expression is worth on the path by PowerShell's own rules, or null where the rules every language shares say it.</summary>
    private SymbolicValue? PowerShellValue(Expr expression, Path path) => expression switch
    {
        Member field when FieldName(field) is not null => null,
        Member { MemberName: "Count" } counted => Counted(counted, path),
        Member { MemberName: "Length" } measured => Measured(measured, path),
        Member member => Evaluate(member.Target, path) switch
        {
            SymSequence { Kind: CollectionKind.Dictionary } table when member.MemberName is "Keys" or "Values" => new SymSequence(CollectionKind.Set, table.Length),

            // Any property of $null is $null, with no error.
            SymNull => SymNull.Value,
            _ => SymUnknown.Value,
        },
        ElementAccess element => ItemAt(element, path),
        Unary { Operator: UnaryOperator.Negate or UnaryOperator.Plus } signed => AsPowerShellNumber(signed.Operand, Evaluate(signed.Operand, path), path) is { } number
            ? signed.Operator == UnaryOperator.Plus ? number : number with { Term = -number.Term }
            : SymUnknown.Value,
        Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply or BinaryOperator.Divide or BinaryOperator.Modulo } arithmetic =>
            PowerShellArithmetic(arithmetic, path),
        NewObject created => PowerShellNew(created, path),
        Cast cast => PowerShellCast(cast, path),
        CollectionLiteral { Kind: CollectionKind.Tuple or CollectionKind.Dictionary } written => Written(written, path),
        NextItem next => PowerShellItem(next, path),
        Opaque { What: PowerShellForms.Range, Parts: [var first, var last] } range => FromOneToAnother(range, first, last, path),
        Opaque { What: PowerShellForms.ItemsOf, Parts: [var given] } items => ItemsOf(items, given, path),
        _ => null,
    };

    /// <summary>.Count: how many items there are, 0 of $null, and 1 of any single value.</summary>
    private SymbolicValue Counted(Member counted, Path path)
    {
        var target = Evaluate(counted.Target, path);
        if (target is SymUnknown && VariableOf(counted.Target) is { } name && !_volatile.Contains(name)) target = AsSequence(counted.Target, path);

        return target switch
        {
            SymNull => new SymNumber(0, true),
            SymSequence sequence => new SymNumber(sequence.Length, true),
            SymRange range => new SymNumber(HowMany(range), true),
            SymText or SymNumber or SymTruth => new SymNumber(1, true),
            SymUnknown => new SymNumber(Length(Subject(counted.Target), SymbolOrigin.Length, path), true),
            _ => SymUnknown.Value,
        };
    }

    /// <summary>.Length: how many letters or items there are - but not of an ArrayList, whose .Length is each item's own.</summary>
    private SymbolicValue Measured(Member measured, Path path)
    {
        var target = Evaluate(measured.Target, path);
        if (target is SymUnknown && InputName(VariableOf(measured.Target), path) is not null) target = AsSequence(measured.Target, path);

        return target switch
        {
            SymNull => new SymNumber(0, true),
            SymText text => new SymNumber(text.Length, true),
            SymSequence { Kind: CollectionKind.Tuple } array => new SymNumber(array.Length, true),
            SymSequence unknownKind when InputName(VariableOf(measured.Target), path) is not null => new SymNumber(unknownKind.Length, true),
            SymRange range => new SymNumber(HowMany(range), true),
            SymNumber or SymTruth => new SymNumber(1, true),
            _ => SymUnknown.Value,
        };
    }

    private static LinearTerm HowMany(SymRange range) => range.Step.Sign > 0 ? range.Stop - range.Start : range.Start - range.Stop;

    /// <summary>An item read by its place, which may count back from the end. A place that does not exist gives $null, with no error.</summary>
    private SymbolicValue ItemAt(ElementAccess element, Path path)
    {
        var target = Evaluate(element.Target, path);
        Dereferenced(element.Span, path, element.Target, target);
        var key = Evaluate(element.Key, path);

        if (target is not SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List, Items: { } items } || key is not SymNumber { Whole: true, Term: { IsConstant: true, Constant: var place } }) return SymUnknown.Value;
        if (Position(LinearTerm.Of(place), items.Count, fromEnd: true) is { } at) return items[at];
        return place.IsInteger ? SymNull.Value : SymUnknown.Value;
    }

    /// <summary>
    /// A value as arithmetic takes it: $null is 0, and something not known is a number from now on - whole or not, as nothing says
    /// which. Null for anything PowerShell would have to read as a number first.
    /// </summary>
    private SymNumber? AsPowerShellNumber(Expr source, SymbolicValue value, Path path)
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
            default:
                return null;
        }
    }

    private SymbolicValue PowerShellArithmetic(Binary arithmetic, Path path)
    {
        var left = Evaluate(arithmetic.Left, path);
        var right = Evaluate(arithmetic.Right, path);

        switch (arithmetic.Operator)
        {
            case BinaryOperator.Add when left is SymNull:
                return right;
            case BinaryOperator.Add when left is SymText start:
                var known = start.Known is { } first && right is SymText { Known: { } second } ? first + second : null;
                return right is SymText end ? new SymText(start.Length + end.Length, known) : new SymText(ApproximateLength(path));
            case BinaryOperator.Add when left is SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List } items:
                return right switch
                {
                    SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List } more =>
                        new SymSequence(CollectionKind.Tuple, items.Length + more.Length, items.Items is { } p && more.Items is { } q ? [.. p, .. q] : null),
                    SymRange more => new SymSequence(CollectionKind.Tuple, items.Length + HowMany(more)),
                    SymNull or SymText or SymNumber or SymTruth or SymSequence { Kind: CollectionKind.Dictionary } =>
                        new SymSequence(CollectionKind.Tuple, items.Length + LinearTerm.Of(1), items.Items is { } before ? [.. before, right] : null),
                    _ => new SymSequence(CollectionKind.Tuple, ApproximateLength(path)),
                };

            // Text and arrays can be added to and multiplied as well as numbers, so what is not known on the left is not taken for one.
            case BinaryOperator.Add or BinaryOperator.Multiply when left is not SymNumber:
                return SymUnknown.Value;
        }

        if (AsPowerShellNumber(arithmetic.Left, left, path) is not { } a || AsPowerShellNumber(arithmetic.Right, right, path) is not { } b) return SymUnknown.Value;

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
        }

        // Only a whole 0 is an error; a Double's gives Infinity, and the script goes on with it.
        if (couldBeWhole)
        {
            Check("analysis-division-by-zero", arithmetic.Span, path, arithmetic.Right, [[Constraint.Same(b.Term, 0)]], [Constraint.Different(b.Term, 0)]);
            if (Solve(path.Constraints.Add(Constraint.Same(b.Term, 0))) is { IsUnsatisfiable: false }) GoesOnWithout([Constraint.Same(b.Term, 0)]);
            if (!Constrain(path, [Constraint.Different(b.Term, 0)])) throw new PathEnded();
        }

        return DividedAsItComes(arithmetic.Operator, a, b, whole, couldBeWhole);
    }

    /// <summary>One number divided by another that is not 0, or what is left over: a whole number only where it is known to come out whole.</summary>
    private SymNumber DividedAsItComes(BinaryOperator op, SymNumber a, SymNumber b, bool whole, bool couldBeWhole)
    {
        if (!b.Term.IsConstant || b.Term.Constant.IsZero) return Applied(op.ToString(), op == BinaryOperator.Modulo && whole, a.Term, b.Term) with { CouldBeWhole = couldBeWhole };
        if (op == BinaryOperator.Divide)
        {
            var quotient = a.Term * (Rational.One / b.Term.Constant);
            var cameOutWhole = whole && quotient.IsConstant && quotient.Constant.IsInteger;
            return new SymNumber(quotient, cameOutWhole) { CouldBeWhole = couldBeWhole && !(quotient.IsConstant && !quotient.Constant.IsInteger) };
        }

        return whole && a.Term is { IsConstant: true, Constant.IsInteger: true } && b.Term.Constant.IsInteger
            ? new SymNumber(LinearTerm.Of(WholeQuotient(BinaryOperator.Modulo, a.Term.Constant.Numerator, b.Term.Constant.Numerator)), true)
            : Applied("remainder", whole, a.Term, b.Term) with { CouldBeWhole = couldBeWhole };
    }

    private static bool MayBeWhole(SymNumber number) => number.Whole || number.CouldBeWhole;

    private SymbolicValue PowerShellNew(NewObject created, Path path)
    {
        var arguments = created.Arguments.Select(argument => Evaluate(argument.Value, path)).ToList();
        var name = created.Type.Name;
        if (OwnTypes.Contains(name)) return new SymOther(name);
        if (name == "array") return new SymSequence(CollectionKind.Tuple, arguments is [SymNumber { Whole: true } size] ? size.Term : ApproximateLength(path));

        var kind = name switch
        {
            "ArrayList" or "List" or "Collection" or "ObservableCollection" => CollectionKind.List,
            "Hashtable" or "Dictionary" or "SortedDictionary" or "OrderedDictionary" or "SortedList" => CollectionKind.Dictionary,
            "HashSet" or "SortedSet" or "Queue" or "Stack" or "LinkedList" => CollectionKind.Set,
            _ => (CollectionKind?)null,
        };
        if (kind is not { } collection) return new SymOther(name);

        return arguments.All(argument => argument is SymNumber) ? new SymSequence(collection, 0, collection == CollectionKind.List ? [] : null)
            : arguments is [SymSequence source] && collection == CollectionKind.List ? new SymSequence(collection, source.Length)
            : new SymSequence(collection, ApproximateLength(path));
    }

    private SymbolicValue Written(CollectionLiteral written, Path path)
    {
        var items = written.Items.Select(item => Evaluate(item, path)).ToList();
        foreach (var key in written.Keys ?? []) Evaluate(key, path);

        // A key written twice in one hashtable is refused before the script runs, so there are as many as are written.
        return new SymSequence(written.Kind, items.Count, written.Kind == CollectionKind.Tuple ? items : null);
    }

    private SymbolicValue PowerShellCast(Cast cast, Path path)
    {
        if (cast.Type.Name == "bool") return new SymTruth(Truth(cast.Value, path));

        var value = Evaluate(cast.Value, path);
        switch (cast.Type.Name)
        {
            case "int" or "long" or "short" or "byte":
                return value switch
                {
                    SymNumber { Whole: true } => value,
                    SymNumber { Term.IsConstant: true } fraction => new SymNumber(LinearTerm.Of(Nearest(fraction.Term.Constant)), true),
                    SymNumber number => RoundedFrom(number, path),
                    SymNull => new SymNumber(0, true),
                    SymText { TypedAt: { } typedAt } typed => Parsed(typed, typedAt, true, path),
                    SymText { Known: { } text } when long.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) => new SymNumber(parsed, true),
                    SymText { Known: "" } => new SymNumber(0, true),
                    SymUnknown => new SymNumber(_symbols.New(Subject(cast), SymbolOrigin.Outside), true),
                    _ => Approximate(true),
                };

            case "double" or "float" or "decimal":
                return value switch
                {
                    SymNumber number => new SymNumber(number.Term, false),
                    SymNull => new SymNumber(0, false),
                    SymText { TypedAt: { } typedAt } typed => Parsed(typed, typedAt, false, path),
                    SymUnknown => new SymNumber(_symbols.New(Subject(cast), SymbolOrigin.Outside, isWhole: false), false),
                    _ => Approximate(false),
                };

            case "string":
                return value switch
                {
                    SymText => value,
                    SymNull => new SymText(0, ""),
                    _ => new SymText(ApproximateLength(path)),
                };

            case "tuple":
                return value switch
                {
                    SymNull => value,
                    SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List } items => items with { Kind = CollectionKind.Tuple },
                    SymRange range => new SymSequence(CollectionKind.Tuple, HowMany(range)),
                    SymText or SymNumber or SymTruth or SymSequence { Kind: CollectionKind.Dictionary } => new SymSequence(CollectionKind.Tuple, 1, [value]),
                    _ => SymUnknown.Value,
                };

            case "List" or "ArrayList":
                return value switch
                {
                    SymNull => value,
                    SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List } items => items with { Kind = CollectionKind.List },
                    SymRange range => new SymSequence(CollectionKind.List, HowMany(range)),
                    _ => SymUnknown.Value,
                };

            case "Dictionary":
                return value is SymNull or SymSequence { Kind: CollectionKind.Dictionary } ? value : SymUnknown.Value;

            default:
                return SymUnknown.Value;
        }
    }

    /// <summary>The nearest whole number, and of two as near the even one: [int]2.5 is 2 and [int]3.5 is 4.</summary>
    private static Rational Nearest(Rational number)
    {
        var below = number.Floor();
        var past = number - below;
        var half = new Rational(1, 2);
        if (past < half) return below;
        if (past > half) return below + Rational.One;
        return below.Numerator.IsEven ? below : below + Rational.One;
    }

    private SymNumber RoundedFrom(SymNumber number, Path path)
    {
        var half = LinearTerm.Of(new Rational(1, 2));
        var rounded = _symbols.New("a rounded number", SymbolOrigin.Derived);
        path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(rounded, number.Term - half), Constraint.AtMost(rounded, number.Term + half)]);
        return new SymNumber(rounded, true);
    }

    /// <summary>What foreach gives each time round: a text, a number or a hashtable is one item, which is itself.</summary>
    private SymbolicValue PowerShellItem(NextItem next, Path path)
    {
        var name = next.Items is Name { Identifier: var held } ? held : null;
        var index = name is null ? 0 : path.Taken.GetValueOrDefault(name) - 1;

        return Evaluate(next.Items, path) switch
        {
            SymText or SymNumber or SymTruth or SymSequence { Kind: CollectionKind.Dictionary } => Evaluate(next.Items, path),
            SymSequence { Items: { } known } when index >= 0 && index < known.Count => known[index],
            SymRange range => new SymNumber(range.Start + LinearTerm.Of(range.Step * Math.Max(index, 0)), true),
            _ => SymUnknown.Value,
        };
    }

    /// <summary>Whether foreach has another item to give, after as many as <paramref name="given"/>.</summary>
    private static Condition HasAnother(SymbolicValue items, int given) => items switch
    {
        SymNull => Condition.False,
        SymText or SymNumber or SymTruth or SymSequence { Kind: CollectionKind.Dictionary } => given == 0 ? Condition.True : Condition.False,
        SymSequence sequence => Condition.Of(Constraint.AtLeast(sequence.Length, given + 1)),
        SymRange range => Condition.Of(Constraint.AtLeast(HowMany(range), given + 1)),
        _ => Condition.Either,
    };

    /// <summary>1..5 holds both its ends, and counts down where the second is the smaller.</summary>
    private SymbolicValue FromOneToAnother(Expr range, Expr first, Expr last, Path path)
    {
        var (from, to) = (Evaluate(first, path), Evaluate(last, path));
        if (from is not SymNumber { Whole: true } start || to is not SymNumber { Whole: true } end) return new SymSequence(CollectionKind.Tuple, AtLeastOne(path));

        return Choose(range, Condition.Of(Constraint.AtMost(start.Term, end.Term)), path)
            ? new SymRange(start.Term, end.Term + LinearTerm.Of(1), Rational.One)
            : new SymRange(start.Term, end.Term - LinearTerm.Of(1), -Rational.One);
    }

    private LinearTerm AtLeastOne(Path path)
    {
        var length = ApproximateLength(path);
        path.Constraints = path.Constraints.Add(Constraint.AtLeast(length, 1));
        return length;
    }

    private SymbolicValue ItemsOf(Expr whole, Expr given, Path path) => Evaluate(given, path) switch
    {
        SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List } items => items with { Kind = CollectionKind.Tuple },
        SymRange range => new SymSequence(CollectionKind.Tuple, HowMany(range)),
        SymText or SymNumber or SymTruth or SymSequence { Kind: CollectionKind.Dictionary } => new SymSequence(CollectionKind.Tuple, 1),
        _ => new SymSequence(CollectionKind.Tuple, Length(Subject(whole), SymbolOrigin.Length, path)),
    };

    /// <summary>
    /// Whether PowerShell takes a value as true. A list of one item is as true as the item, so a list whose length is not known
    /// is true when it has two or more, and either when it has one.
    /// </summary>
    private Condition PowerShellTruth(SymbolicValue value, Path path)
    {
        switch (value)
        {
            case SymTruth truth:
                return truth.Condition;
            case SymNumber number:
                return Condition.Of(Constraint.Different(number.Term, 0));
            case SymText text:
                return Condition.Of(Constraint.AtLeast(text.Length, 1));
            case SymNull:
                return Condition.False;
            case SymOther other:
                return other.What is "object" or "this" or "lambda expression" || OwnTypes.Contains(other.What) ? Condition.True : Condition.Either;
            case SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List } items:
                return items switch
                {
                    { Length: { IsConstant: true } length } when length.Constant.IsZero => Condition.False,
                    { Length: { IsConstant: true } length } when length.Constant > Rational.One => Condition.True,
                    { Items: [var only] } => PowerShellTruth(only, path),
                    _ => TrueByLength(items.Length, path),
                };
            case SymSequence:
                return Condition.True;
            case SymRange range:
                return TrueByLength(HowMany(range), path);
            default:
                return Condition.Either;
        }
    }

    private Condition TrueByLength(LinearTerm length, Path path)
    {
        var bit = _symbols.New("whether a list is true", SymbolOrigin.Derived);
        path.Constraints = path.Constraints.AddRange([
            Constraint.AtLeast(bit, 0), Constraint.AtMost(bit, 1),
            Constraint.AtLeast(length, bit), Constraint.AtMost(length, LinearTerm.Of(1) + bit * LongestCollection),
        ]);
        return Condition.Of(Constraint.AtLeast(bit, 1));
    }

    /// <summary>
    /// What a comparison says in PowerShell: letters' case is ignored unless asked for, and a list on the left picks out the items
    /// the comparison is true of, so $list -eq $null is not whether there is a list, where $null -eq $list is.
    /// </summary>
    private Condition PowerShellCompare(Binary comparison, Path path)
    {
        var equality = comparison.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual;
        var asksIfSame = comparison.Operator == BinaryOperator.Equal;

        if (equality && (IsNullLiteral(comparison.Left) || IsNullLiteral(comparison.Right))) return ComparedWithNothing(comparison, asksIfSame, path);

        var left = Evaluate(comparison.Left, path);
        var right = Evaluate(comparison.Right, path);
        if (comparison.Operator is BinaryOperator.Is or BinaryOperator.IsNot) return Condition.Either;

        if (left is SymSequence { Kind: not CollectionKind.Dictionary } listed) return listed.Length is { IsConstant: true, Constant.IsZero: true } ? Condition.False : Condition.Either;
        if (left is SymRange or SymOther || right is SymSequence or SymRange or SymOther) return Condition.Either;

        if (left is SymNull || right is SymNull)
        {
            if (!equality || left is SymUnknown || right is SymUnknown) return Condition.Either;
            return (left is SymNull && right is SymNull) == asksIfSame ? Condition.True : Condition.False;
        }

        if (left is SymUnknown && (right is SymNumber || _numeric.Contains(VariableOf(comparison.Left) ?? ""))) left = AsPowerShellNumber(comparison.Left, left, path)!;
        if (right is SymUnknown && (left is SymNumber || _numeric.Contains(VariableOf(comparison.Right) ?? ""))) right = AsPowerShellNumber(comparison.Right, right, path)!;

        return (left, right) switch
        {
            (SymNumber a, SymNumber b) => comparison.Operator switch
            {
                BinaryOperator.Less => Condition.Of(Constraint.Below(a.Term, b.Term)),
                BinaryOperator.LessOrEqual => Condition.Of(Constraint.AtMost(a.Term, b.Term)),
                BinaryOperator.Greater => Condition.Of(Constraint.Above(a.Term, b.Term)),
                BinaryOperator.GreaterOrEqual => Condition.Of(Constraint.AtLeast(a.Term, b.Term)),
                BinaryOperator.Equal => Condition.Of(Constraint.Same(a.Term, b.Term)),
                BinaryOperator.NotEqual => Condition.Of(Constraint.Different(a.Term, b.Term)),
                _ => Condition.Either,
            },
            (SymText { Known: { } first }, SymText { Known: { } second }) when equality && first.All(char.IsAscii) && second.All(char.IsAscii) =>
                string.Equals(first, second, comparison.Strict ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) == asksIfSame ? Condition.True : Condition.False,
            _ => Condition.Either,
        };
    }

    private Condition ComparedWithNothing(Binary comparison, bool asksIfSame, Path path)
    {
        var nothingFirst = IsNullLiteral(comparison.Left);
        var tested = nothingFirst ? comparison.Right : comparison.Left;
        var value = Evaluate(tested, path);

        if (value is SymUnknown && VariableOf(tested) is var name && !(name is not null && _volatile.Contains(name)))
        {
            var parameter = InputName(name, path);
            if (Choose(comparison, IsNothing(tested, (Literal)(nothingFirst ? comparison.Left : comparison.Right), strictly: false, path) ?? Condition.Either, path))
            {
                value = SymNull.Value;
                if (name is not null) Changed(path, name, value, isLearned: true);
                if (parameter is null) path.OutsideDecided = true;
                else path.NullParameters = path.NullParameters.Add(parameter);
                path.Facts = path.Facts.Add($"{Subject(tested)} is {NullWord}");
            }
            else if (parameter is not null && !path.NotNullParameters.Contains(parameter))
            {
                path.NotNullParameters = path.NotNullParameters.Add(parameter);
            }
        }

        // With a list first, the comparison picks out its missing items, or those that are there: none, of a list with none.
        if (!nothingFirst && value is SymSequence { Kind: not CollectionKind.Dictionary } listed)
            return Choose(comparison, Condition.Of(Constraint.AtLeast(listed.Length, 1)), path) ? Condition.Either : Condition.False;
        if (!nothingFirst && (value is SymRange || value is SymOther other && PowerShellTruth(other, path) is not Known)) return Condition.Either;

        return value is SymNull == asksIfSame ? Condition.True : Condition.False;
    }

    private SymbolicValue PowerShellCall(Call call, Path path)
    {
        if (call.Callee is not Member member)
        {
            var given = call.Arguments.Select(argument => Evaluate(argument.Value, path)).ToList();
            AfterUnknownCall(call, given, path);
            return SymUnknown.Value;
        }

        if (member.Target is Name { Identifier: var type } && !type.StartsWith('$') && !IsOwn(type))
        {
            if (StaticCall(type, member.MemberName, call, path) is { } helped) return helped;
            AfterUnknownCall(call, call.Arguments.Select(argument => Evaluate(argument.Value, path)).ToList(), path);
            return SymUnknown.Value;
        }

        var receiver = Receiver(member, path);
        var arguments = call.Arguments.Select(argument => Evaluate(argument.Value, path)).ToList();
        if (PowerShellMethod(member, receiver, arguments, call, path) is { } known) return known;

        AfterUnknownCall(call, arguments, path);
        return SymUnknown.Value;
    }

    private SymbolicValue? PowerShellMethod(Member member, SymbolicValue receiver, IReadOnlyList<SymbolicValue> arguments, Call call, Path path)
    {
        var method = member.MemberName;

        void Update(SymbolicValue changed)
        {
            if (VariableOf(member.Target) is { } owner) Changed(path, owner, changed);
        }

        switch (receiver)
        {
            // An array's size never changes: the call is an error, and the array stays as it was.
            case SymSequence { Kind: CollectionKind.Tuple } when method is "Add" or "Remove" or "RemoveAt" or "Insert":
                GoesOnWithout([]);
                throw new PathEnded();

            case SymSequence { Kind: CollectionKind.Tuple } array when method == "Clear":
                Update(array with { Items = null });
                return SymUnknown.Value;

            case SymSequence sequence when method == "Clear":
                Update(sequence with { Length = 0, Items = sequence.Kind == CollectionKind.List ? [] : null });
                return SymUnknown.Value;

            case SymSequence { Kind: CollectionKind.List } list when method == "Add" && arguments.Count == 1:
                Update(list with { Length = list.Length + LinearTerm.Of(1), Items = list.Items is { } before ? [.. before, arguments[0]] : null });
                return SymUnknown.Value;

            case SymSequence { Kind: CollectionKind.List } list when method == "Insert":
                Update(list with { Length = list.Length + LinearTerm.Of(1), Items = null });
                return SymUnknown.Value;

            case SymSequence { Kind: CollectionKind.List } list when method == "AddRange" && arguments is [SymSequence { Kind: not CollectionKind.Dictionary } added]:
                Update(list with { Length = list.Length + added.Length, Items = null });
                return SymUnknown.Value;

            case SymSequence { Kind: CollectionKind.List } list when method is "Sort" or "Reverse":
                Update(list with { Items = null });
                return SymUnknown.Value;

            case SymSequence { Kind: CollectionKind.Tuple or CollectionKind.List } copied when method == "ToArray":
                return copied with { Kind = CollectionKind.Tuple };

            case SymSequence { Kind: CollectionKind.Set } waiting when method is "Enqueue" or "Push" or "AddFirst" or "AddLast":
                Update(waiting with { Length = waiting.Length + LinearTerm.Of(1) });
                return SymUnknown.Value;

            case SymSequence { Kind: CollectionKind.Set } waiting when method is "Dequeue" or "Pop" or "Peek" && arguments.Count == 0:
                var none = Constraint.Same(waiting.Length, 0);
                Check("analysis-empty-collection", call.Span, path, member.Target, [[none]], [Constraint.AtLeast(waiting.Length, 1)], member.Target);
                if (Solve(path.Constraints.Add(none)) is { IsUnsatisfiable: false }) GoesOnWithout([none]);
                if (!Constrain(path, [Constraint.AtLeast(waiting.Length, 1)])) throw new PathEnded();
                if (method != "Peek") Update(waiting with { Length = waiting.Length - LinearTerm.Of(1) });
                return SymUnknown.Value;

            case SymSequence { Kind: CollectionKind.Set or CollectionKind.Dictionary } keyed when method == "Add":
                var grown = ApproximateLength(path);
                path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(grown, keyed.Length), Constraint.AtMost(grown, keyed.Length + LinearTerm.Of(1))]);
                Update(keyed with { Length = grown });
                return SymUnknown.Value;

            case SymSequence when method is "Contains" or "ContainsKey" or "ContainsValue":
                return new SymTruth(Condition.Either);

            case SymText text when method is "ToUpper" or "ToLower" or "ToUpperInvariant" or "ToLowerInvariant":
                return new SymText(text.Length);

            case SymText when method is "Contains" or "StartsWith" or "EndsWith" or "Equals":
                return new SymTruth(Condition.Either);

            case SymText when method is "Split" or "ToCharArray":
                return new SymSequence(CollectionKind.Tuple, ApproximateLength(path));

            case SymText when method is "Trim" or "TrimStart" or "TrimEnd" or "Replace" or "Substring" or "PadLeft" or "PadRight" or "Insert" or "Remove" or "ToString":
                return new SymText(ApproximateLength(path));

            case SymText or SymSequence when method == "IndexOf":
                return Approximate(true);

            case SymNumber or SymTruth when method == "ToString":
                return new SymText(ApproximateLength(path));

            default:
                return null;
        }
    }

    /// <summary>What is written to an item or a property, where PowerShell's rules differ. False where the shared ones see to it.</summary>
    private bool PowerShellAssign(Expr target, Path path)
    {
        switch (target)
        {
            case Member member when FieldName(member) is null:
                var owner = Evaluate(member.Target, path);
                Dereferenced(member.Span, path, member.Target, owner);
                if (owner is SymSequence { Kind: CollectionKind.Dictionary } table && VariableOf(member.Target) is { } named) Changed(path, named, table with { Length = AtMostOneMore(table.Length, path) });
                return true;

            case ElementAccess element:
                var container = Evaluate(element.Target, path);
                Dereferenced(element.Span, path, element.Target, container);
                var key = Evaluate(element.Key, path);

                if (container is SymSequence { Kind: CollectionKind.Dictionary } keyed && VariableOf(element.Target) is { } holder)
                {
                    Changed(path, holder, keyed with { Length = AtMostOneMore(keyed.Length, path) });
                }
                else if (container is SymSequence { Kind: CollectionKind.Tuple } array && key is SymNumber { Whole: true, Term: var place })
                {
                    IReadOnlyList<Constraint> pastTheEnd = [Constraint.AtLeast(place, array.Length)], beforeTheStart = [Constraint.Below(place, -array.Length)];
                    IReadOnlyList<Constraint> inside = [Constraint.Below(place, array.Length), Constraint.AtLeast(place, -array.Length)];
                    Check("analysis-index-out-of-range", element.Span, path, element.Key, [pastTheEnd, beforeTheStart], inside, element.Target);
                    foreach (var outside in new[] { pastTheEnd, beforeTheStart })
                        if (Solve(path.Constraints.AddRange(outside)) is { IsUnsatisfiable: false }) GoesOnWithout(outside);
                    if (!Constrain(path, inside)) throw new PathEnded();
                }

                if (container is SymSequence { Items: not null } changed && VariableOf(element.Target) is { } listed) Changed(path, listed, changed with { Items = null });
                return true;

            default:
                return false;
        }
    }

    private LinearTerm AtMostOneMore(LinearTerm length, Path path)
    {
        var grown = ApproximateLength(path);
        path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(grown, length), Constraint.AtMost(grown, length + LinearTerm.Of(1))]);
        return grown;
    }
}
