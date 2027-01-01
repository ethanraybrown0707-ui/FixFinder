using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class KotlinReader
{
    /// <summary>What this stands for inside apply { }, run { } and with(x) { }, the innermost last.</summary>
    private readonly List<Worked> _receivers = [];

    private Worked Unknown(SourceSpan span, string what, params Expr[] parts) => new(AsWritten(Opaque.Of(span, what, parts), span), null);

    private static Literal Null(SourceSpan span) => new(span, LiteralKind.Null, null);

    private static Literal Number(SourceSpan span, long value) => new(span, LiteralKind.Integer, value);

    private static Binary IsNull(Expr value, SourceSpan span) => new(span, BinaryOperator.Equal, value, Null(span));

    /// <summary>Whether a value is there, asked by a ?. - which the compiler wants written, whatever is known of the value.</summary>
    private static Binary IsThere(Expr value, SourceSpan span) => new(span, BinaryOperator.NotEqual, value, Null(span)) { AskedInPassing = true };

    /// <summary>What a ?: asks of what stands before it, told as a test: `name != null`.</summary>
    /// <param name="afterASafeCall">Whether that is a ?. - cause?.let { throw it } ?: missing() - where the two are one question, of the cause.</param>
    private Expr Asked(Expr value, SourceSpan span, bool there, bool afterASafeCall)
    {
        var test = new Binary(span, there ? BinaryOperator.NotEqual : BinaryOperator.Equal, value, Null(span));
        return Written(span) is { Length: > 0 } written ? IrText.Keeping(test with { AskedInPassing = afterASafeCall }, $"{written} {(there ? "!=" : "==")} null") : test;
    }

    private static Member LengthOf(SourceSpan span, Expr measured) => new(span, measured, KotlinForms.Size);

    private Worked Value(KotlinExpr expression, KotlinType? expected)
    {
        var worked = ReadValue(expression, expected);
        return worked with { Value = AsWritten(worked.Value, expression.Span) };
    }

    private Worked ReadValue(KotlinExpr expression, KotlinType? expected)
    {
        var span = expression.Span;
        switch (expression)
        {
            case KotlinConstant constant: return ConstantValue(constant, expected);
            case KotlinText text: return TextValue(text);
            case KotlinName name: return NameValue(name);
            case KotlinThis itself: return ThisValue(itself);
            case KotlinSuper: return new Worked(new Name(span, "super"), null);
            case KotlinItems items: return new Worked(new CollectionLiteral(span, CollectionKind.Array, [.. InOrder([.. items.Items.Select(item => (Func<Worked>)(() => Value(item, null)))]).Select(item => item.Value)]), null);
            case KotlinUnary unary: return UnaryValue(unary, expected);
            case KotlinBinary binary: return BinaryValue(binary, expected);
            case KotlinTypeTest test: return new Worked(TypeTest(span, Value(test.Value, null).Value, test.Type, test.Negated), Truth);
            case KotlinCast cast: return CastValue(cast);
            case KotlinCall call when RunsHere(call): return BranchingValue(call, expected);
            case KotlinCall call: return CallValue(call, expected);
            case KotlinDot dot when RunsHere(dot): return BranchingValue(dot, expected);
            case KotlinDot { Safe: true } dot: return SafeValue(dot);
            case KotlinDot dot: return Selected(TargetValue(dot.Target), dot.Selector, span);
            case KotlinIndex element: return ElementValue(element);
            // kept::add, of a variable, is { kept.add(it) }.
            case KotlinReference { Of: KotlinName { Name: var held } of, Name: not "class" and var method } when Lookup(held) is not null:
                var adds = new KotlinCall(span, new KotlinName(span, method), [], [new KotlinArgument(null, false, new KotlinName(span, "it"), false)]);
                return LambdaValue(new KotlinLambda(span, [], new KotlinBlock(span, [new KotlinDot(span, of, adds, Safe: false)])));
            case KotlinReference: return Unknown(span, "a function by its name");
            case KotlinLambda lambda: return LambdaValue(lambda);
            case KotlinMade { Declaration: KotlinClass made }: return MadeObject(made);
            case KotlinMade { Declaration: KotlinFunction made }:
                ReadInside(made.Parameters, made.Body, NameOfTheLambda(span), span, made.Gives, made.GivesItsBody);
                return Unknown(span, "lambda expression");
            case KotlinLabelled labelled: return Value(labelled.Labelled, expected);
            case KotlinBlock or KotlinIf or KotlinWhen or KotlinTry: return BranchingValue(expression, expected);
            case KotlinReturn or KotlinThrow or KotlinLeave:
                Into(expression, Dropped);
                return new Worked(Opaque.Of(span, "never given"), Never);
            default:
                Into(expression, Dropped);
                return new Worked(Opaque.Of(span, "nothing given"), NoValue);
        }
    }

    /// <summary>An if, a when, a try or a block used as a value: it is stored by whichever branch gives it, under a name of the reader's.</summary>
    private Worked BranchingValue(KotlinExpr expression, KotlinType? expected)
    {
        var place = _out.Count;
        var name = MadeNames.For("value", _made++);
        var kept = new Kept(name, expected);
        Into(expression, kept);
        var type = expected ?? kept.Given;
        _out.Insert(place, new Declare(expression.Span, name, KotlinDeclared.Ir(type), null));
        return new Worked(AsWrittenName(name, expression.Span), type);
    }

    // ---- What is written out ----

    internal static KotlinType TypeOf(KotlinConstant constant) => constant.Kind switch
    {
        LiteralKind.Integer when constant.Written.EndsWith("uL", StringComparison.OrdinalIgnoreCase) => Named("ULong"),
        LiteralKind.Integer when constant.Written.EndsWith('u') || constant.Written.EndsWith('U') => Named("UInt"),
        LiteralKind.Integer when constant.Written.EndsWith('L') || constant.Value is long and (> int.MaxValue or < int.MinValue) => LongWhole,
        LiteralKind.Integer => Whole,
        LiteralKind.Real when constant.Written.EndsWith('f') || constant.Written.EndsWith('F') => Named("Float"),
        LiteralKind.Real => Fraction,
        LiteralKind.Boolean => Truth,
        LiteralKind.Character => Letter,
        LiteralKind.Null => Never with { Nullable = true },
        _ => Words,
    };

    /// <summary>A number written out takes the type wanted of it where it is a whole one: val total: Long = 5.</summary>
    private static Worked ConstantValue(KotlinConstant constant, KotlinType? expected)
    {
        var type = TypeOf(constant);
        if (constant.Kind == LiteralKind.Integer && ReferenceEquals(type, Whole) && NotNull(expected) is { } wanted && IsWhole(wanted)) type = wanted;
        return new Worked(new Literal(constant.Span, constant.Kind, constant.Value), type);
    }

    private Worked TextValue(KotlinText text)
    {
        if (text.Plain is { } plain) return new Worked(new Literal(text.Span, LiteralKind.Text, plain), Words);

        var parts = InOrder([.. text.Parts.Where(part => part.Value is not null).Select(part => (Func<Worked>)(() => Value(part.Value!, null)))]);
        return new Worked(Opaque.Of(text.Span, KotlinForms.Text, [.. parts.Select(part => part.Value)]), Words);
    }

    // ---- Names ----

    private Worked ThisValue(KotlinThis itself)
    {
        if (itself.Label is { } label && label != _context.Self) return Unknown(itself.Span, "another this");
        if (itself.Label is null && _receivers.Count > 0) return _receivers[^1];
        return new Worked(new Name(itself.Span, "this"), _context.Of ?? (_context.Self is { } self ? Named(self) : null));
    }

    private Worked NameValue(KotlinName name)
    {
        var span = name.Span;
        if (Lookup(name.Name) is { } variable) return new Worked(new Name(span, variable.Ir), variable.Type);

        for (var i = _receivers.Count - 1; i >= 0; i--)
        {
            if (declared.Class(_receivers[i].Type?.Name) is { } known && known.Properties.ContainsKey(name.Name)) return PropertyValue(_receivers[i], name.Name, span);
            if (declared.Class(_receivers[i].Type?.Name) is null) return Unknown(span, "a name of what this is");
        }

        if (_context.Of is { } of && Property(new Worked(new Name(span, "this"), of), name.Name, span) is { } ofThis) return ofThis;
        if (OwnedBy(_context.Self, name.Name) is { } owner) return PropertyValue(new Worked(new Name(span, "this"), Named(owner)), name.Name, span);
        if (declared.HasProperty(name.Name)) return new Worked(new Name(span, name.Name), declared.Property(name.Name));
        if (EnumOfTheCase(name.Name) is { } cases) return new Worked(new Member(span, new Name(span, cases), name.Name), Named(cases));
        return new Worked(new Name(span, name.Name), null);
    }

    /// <summary>The class, this one or one it is made from, that declares a property of this name.</summary>
    private string? OwnedBy(string? self, string name) => declared.Class(self) is { } own && own.Properties.ContainsKey(name) ? self : null;

    /// <summary>The enum whose case is brought in under this name: import Colour.RED.</summary>
    private string? EnumOfTheCase(string name) =>
        broughtIn.Where(each => each.Name == name).Select(each => each.Path.Split('.')).Where(path => path.Length >= 2 && declared.Class(path[^2]) is { } known && known.Cases.Contains(name)).Select(path => path[^2]).FirstOrDefault();

    private Worked PropertyValue(Worked target, string name, SourceSpan span)
    {
        var known = declared.Class(target.Type?.Name)!;

        // A property may have the name of a function beside it: val localhost by lazy { ... } and fun localhost() = localhost.
        if (known.WorkedOut.Contains(name) && known.Functions.Contains(name)) return Unknown(span, "a property worked out when it is read", target.Value) with { Type = known.Properties[name] };
        return known.WorkedOut.Contains(name)
            ? new Worked(new Call(span, new Member(span, target.Value, name), []), known.Properties[name])
            : new Worked(new Member(span, target.Value, KotlinForms.PropertyName(name)), known.Properties[name]);
    }

    /// <summary>What a property gives where the type it is asked of is known to have it, or null.</summary>
    private Worked? Property(Worked target, string name, SourceSpan span)
    {
        var type = target.Type;
        if (declared.Class(type?.Name) is { } own && own.Properties.ContainsKey(name)) return PropertyValue(target, name, span);

        switch (name)
        {
            case "size" when HasALength(type) && !IsText(type):
            case "length" when HasALength(type) && type!.Name is "String" or "CharSequence" or "StringBuilder":
                return new Worked(LengthOf(span, target.Value), Whole);
            case "lastIndex" when IsAList(type) || IsText(type):
                return new Worked(new Binary(span, BinaryOperator.Subtract, LengthOf(span, target.Value), Number(span, 1)), Whole);
            case "first" or "second" when type is { Name: "Pair", Arguments: [var first, var second] }:
                return new Worked(new Member(span, target.Value, name), name == "first" ? first : second);
            case "key" or "value" when type is { Name: "Entry", Arguments: [var key, var value] }:
                return new Worked(new Member(span, target.Value, name), name == "key" ? key : value);
            case "keys" when IsAMap(type):
                return new Worked(Opaque.Of(span, "the keys of a map", target.Value), type!.Arguments is [var each, _] ? Named("Set", each) : Named("Set"));
            case "values" when IsAMap(type):
                return new Worked(Opaque.Of(span, "the values of a map", target.Value), type!.Arguments is [_, var held] ? Named("Collection", held) : Named("Collection"));
            case "indices" when IsAList(type) || IsText(type):
                return new Worked(new Opaque(span, KotlinForms.Numbers, [Number(span, 0), LengthOf(span, target.Value)]), Named("IntRange"));
            default:
                return null;
        }
    }

    /// <summary>What a value is asked for by a dot: one of its properties, or a call of one of its functions.</summary>
    private Worked Selected(Worked target, KotlinExpr selector, SourceSpan span)
    {
        switch (selector)
        {
            case KotlinName name:
                if (target.Value is Name { Identifier: var type } && declared.Class(type) is { } known && Lookup(type) is null)
                    return new Worked(new Member(span, target.Value, name.Name), known.Cases.Contains(name.Name) ? Named(type) : known.Properties.GetValueOrDefault(name.Name));
                return Property(target, name.Name, span) ?? new Worked(new Member(span, target.Value, KotlinForms.PropertyName(name.Name)), null);

            case KotlinCall { Callee: KotlinName named } call:
                return MethodValue(target, named.Name, call, span);

            default:
                return Unknown(span, "what a value is asked for", target.Value);
        }
    }

    /// <summary>What stands before a dot: a value, or a class or a package by its name.</summary>
    private Worked TargetValue(KotlinExpr target) => Value(target, null);

    // ---- What may be null ----

    /// <summary>name?.length: what is asked where the value is there, and null where it is not.</summary>
    private Worked SafeValue(KotlinDot dot)
    {
        var target = Value(dot.Target, null);
        var value = Held(target.Value, dot.Target.Span, target.Type);
        Worked asked = default;
        var before = Collected(() => asked = Selected(new Worked(value, NotNull(target.Type)), dot.Selector, dot.Span));
        if (before.Count == 0) return new Worked(new Conditional(dot.Span, IsThere(value, dot.Target.Span), asked.Value, Null(dot.Span)), OrNull(asked.Type));

        var name = MadeNames.For("value", _made++);
        var kept = new Name(dot.Span, name);
        _out.Add(new Declare(dot.Span, name, KotlinDeclared.Ir(OrNull(asked.Type)), null));
        _out.Add(new If(dot.Span, IsThere(value, dot.Target.Span), [.. before, new Assign(dot.Span, kept, asked.Value)], [new Assign(dot.Span, kept, Null(dot.Span))]));
        return new Worked(AsWrittenName(name, dot.Span), OrNull(asked.Type));
    }

    /// <summary>name ?: "nobody": the first where it is there, and what stands after it - a value, a return, a throw - where it is null.</summary>
    private Worked OrElseValue(KotlinBinary either, KotlinType? expected)
    {
        var first = Value(either.Left, OrNull(expected));
        var value = Held(first.Value, either.Left.Span, first.Type);
        Worked other = default;
        var before = Collected(() => other = Value(either.Right, expected));
        var there = NotNull(first.Type);
        var isOneQuestion = either.Left is KotlinDot { Safe: true };
        var type = expected ?? (other.Type is { Nullable: true } ? OrNull(there) : other.Type is null && there is not null ? there with { MayBeAnything = true } : there ?? other.Type);

        if (other.Type is { Name: "Nothing", Nullable: false })
        {
            _out.Add(new If(either.Span, Asked(value, either.Left.Span, there: false, isOneQuestion), before, []));
            return new Worked(value, there);
        }

        if (before.Count == 0) return new Worked(new Conditional(either.Span, Asked(value, either.Left.Span, there: true, isOneQuestion), value, other.Value), type);

        var name = MadeNames.For("value", _made++);
        var kept = new Name(either.Span, name);
        _out.Add(new Declare(either.Span, name, KotlinDeclared.Ir(type), null));
        _out.Add(new If(either.Span, Asked(value, either.Left.Span, there: false, isOneQuestion), [.. before, new Assign(either.Span, kept, other.Value)], [new Assign(either.Span, kept, value)]));
        return new Worked(AsWrittenName(name, either.Span), type);
    }

    // ---- Operators ----

    private Worked UnaryValue(KotlinUnary unary, KotlinType? expected)
    {
        var span = unary.Span;
        switch (unary.Sign)
        {
            case "!!":
                var said = Value(unary.Operand, null);
                return new Worked(new Opaque(span, KotlinForms.SaidToBeThere, [said.Value]), NotNull(said.Type));

            case "++" or "--":
                var stepped = Value(unary.Operand, null);
                if (stepped.Value is not (Name or Member or ElementAccess)) return Unknown(span, "a step", stepped.Value);
                var next = new Binary(span, unary.Sign == "++" ? BinaryOperator.Add : BinaryOperator.Subtract, stepped.Value, Number(span, 1));
                return new Worked(new AssignValue(span, stepped.Value, next, unary.After), stepped.Type);

            // A number with a minus is written out whole, so that the least Int is one the type holds.
            case "-" when unary.Operand is KotlinConstant { Kind: LiteralKind.Integer or LiteralKind.Real } constant:
                var positive = ConstantValue(constant, expected);
                object? negated = positive.Value is Literal { Value: var number } ? number switch { long whole => -whole, double real => -real, _ => null } : null;
                return negated is null ? Unknown(span, "a number", positive.Value) : new Worked(new Literal(span, constant.Kind, negated), positive.Type);

            case "-" or "+":
                var operand = Value(unary.Operand, expected);
                return new Worked(new Unary(span, unary.Sign == "-" ? UnaryOperator.Negate : UnaryOperator.Plus, operand.Value), operand.Type is { Name: "Short" or "Byte" } ? Whole : operand.Type);

            case "!":
                return new Worked(new Unary(span, UnaryOperator.Not, Value(unary.Operand, Truth).Value), Truth);

            default:
                return Unknown(span, unary.Sign, Value(unary.Operand, null).Value);
        }
    }

    private void Step(KotlinUnary step)
    {
        var stepped = Value(step.Operand, null);
        if (stepped.Value is Name or Member or ElementAccess)
            _out.Add(new Assign(step.Span, stepped.Value, Number(step.Span, 1), step.Sign == "++" ? BinaryOperator.Add : BinaryOperator.Subtract));
        else
            _out.Add(new Evaluate(step.Span, Opaque.Of(step.Span, "a step", stepped.Value)));
    }

    private static BinaryOperator? OperatorOf(string sign) => sign switch
    {
        "+" => BinaryOperator.Add,
        "-" => BinaryOperator.Subtract,
        "*" => BinaryOperator.Multiply,
        "/" => BinaryOperator.Divide,
        "%" => BinaryOperator.Modulo,
        "==" => BinaryOperator.Equal,
        "!=" => BinaryOperator.NotEqual,
        "===" => BinaryOperator.Is,
        "!==" => BinaryOperator.IsNot,
        "<" => BinaryOperator.Less,
        "<=" => BinaryOperator.LessOrEqual,
        ">" => BinaryOperator.Greater,
        ">=" => BinaryOperator.GreaterOrEqual,
        "and" => BinaryOperator.BitAnd,
        "or" => BinaryOperator.BitOr,
        "xor" => BinaryOperator.BitXor,
        "shl" => BinaryOperator.ShiftLeft,
        "shr" => BinaryOperator.ShiftRight,
        _ => null,
    };

    private Worked BinaryValue(KotlinBinary binary, KotlinType? expected)
    {
        var span = binary.Span;
        switch (binary.Sign)
        {
            case "&&" or "||": return JoinedValue(binary);
            case "?:": return OrElseValue(binary, expected);
            case "in" or "!in": return HoldsValue(Value(binary.Left, null), binary.Right, binary.Sign == "!in", span);
            case ".." or "..<" or "until" or "downTo" or "step": return RangeValue(binary);
        }

        var isACompare = binary.Sign is "==" or "!=" or "===" or "!==" or "<" or "<=" or ">" or ">=";
        var sides = InOrder([() => Value(binary.Left, isACompare ? null : expected), () => Value(binary.Right, isACompare ? null : expected)]);
        var (left, right) = (sides[0], sides[1]);
        if (isACompare) return new Worked(new Binary(span, OperatorOf(binary.Sign)!.Value, left.Value, right.Value), Truth);

        if (binary.Sign == "to") return new Worked(Opaque.Of(span, "a pair", left.Value, right.Value), left.Type is { } one && right.Type is { } two ? Named("Pair", one, two) : null);

        // Functions of the program's own can be called between two values, and can be named and or shl.
        if (OperatorOf(binary.Sign) is not { } op || binary.Sign.All(char.IsLetter) && !(IsWhole(left.Type) && IsWhole(right.Type) || left.Type is { Name: "Boolean" }))
            return declared.Functions(binary.Sign, ofAType: true) is [var own]
                ? new Worked(new Call(span, new Name(span, binary.Sign), [new Argument(null, left.Value), new Argument(null, right.Value)]), own.Gives)
                : Unknown(span, binary.Sign, left.Value, right.Value);

        if (left.Type is { Name: "Boolean" }) return Unknown(span, binary.Sign, left.Value, right.Value) with { Type = Truth };
        if (IsText(left.Type) && op == BinaryOperator.Add) return new Worked(new Binary(span, op, left.Value, right.Value), Words);
        if (TypeOfTheAnswer(left.Type, right.Type) is { } type) return new Worked(new Binary(span, op, left.Value, right.Value) { OfWholeNumbers = IsWhole(type) }, type);

        // List + item is a longer list, and a class of the program's own can say what + means for it.
        if (IsAList(left.Type) || IsASet(left.Type) || IsAMap(left.Type)) return Unknown(span, "a collection with more or less in it", left.Value, right.Value) with { Type = left.Type };
        return left.Type is null || declared.Class(left.Type.Name) is not null
            ? Unknown(span, binary.Sign, left.Value, right.Value)
            : new Worked(new Binary(span, op, left.Value, right.Value), null);
    }

    /// <summary>What two numbers give: a Double where one is, a Long where one is, and an Int for anything smaller.</summary>
    private static KotlinType? TypeOfTheAnswer(KotlinType? left, KotlinType? right)
    {
        if (!(IsWhole(left) || IsReal(left)) || !(IsWhole(right) || IsReal(right))) return null;
        if (left!.Name == "Double" || right!.Name == "Double") return Fraction;
        if (left.Name == "Float" || right.Name == "Float") return Named("Float");
        if (left.Name.StartsWith('U') || right.Name.StartsWith('U')) return left.Name == "ULong" || right.Name == "ULong" ? Named("ULong") : Named("UInt");
        return left.Name == "Long" || right.Name == "Long" ? LongWhole : Whole;
    }

    private Worked JoinedValue(KotlinBinary binary)
    {
        var span = binary.Span;
        var isAnd = binary.Sign == "&&";
        var left = Value(binary.Left, Truth);
        Worked right = default;
        var first = Collected(() => right = Value(binary.Right, Truth));
        if (first.Count == 0) return new Worked(new Binary(span, isAnd ? BinaryOperator.And : BinaryOperator.Or, left.Value, right.Value), Truth);

        var name = MadeNames.For("value", _made++);
        _out.Add(new Declare(span, name, KotlinDeclared.Ir(Truth), left.Value));
        var holds = new Name(span, name);
        _out.Add(new If(span, isAnd ? holds : new Unary(span, UnaryOperator.Not, holds), [.. first, new Assign(span, holds, right.Value)], []));
        return new Worked(AsWrittenName(name, span), Truth);
    }

    /// <summary>x in 1..10, which asks whether x is no less than the one and no more than the other, and x in marks.</summary>
    private Worked HoldsValue(Worked sought, KotlinExpr holder, bool negated, SourceSpan span)
    {
        if (IsWhole(sought.Type) && holder is KotlinBinary { Sign: ".." or "..<" or "until" } && Range(holder) is { } range)
        {
            var value = Held(sought.Value, sought.Value.Span, sought.Type);
            var above = new Binary(span, BinaryOperator.GreaterOrEqual, value, range.From.Value);
            var below = new Binary(span, range.HoldsItsEnd ? BinaryOperator.LessOrEqual : BinaryOperator.Less, value, range.To.Value);
            var within = new Binary(span, BinaryOperator.And, above, below);
            return new Worked(negated ? new Unary(span, UnaryOperator.Not, within) : within, Truth);
        }

        var worked = Value(holder, null);
        return new Worked(new Binary(span, negated ? BinaryOperator.NotIn : BinaryOperator.In, sought.Value, worked.Value), Truth);
    }

    private Worked RangeValue(KotlinBinary binary)
    {
        if (Range(binary) is not { By: null, GoesDown: false } range) return Unknown(binary.Span, "a range") with { Type = null };

        var past = range.HoldsItsEnd ? new Binary(binary.Span, BinaryOperator.Add, range.To.Value, Number(binary.Span, 1)) : range.To.Value;
        return new Worked(new Opaque(binary.Span, KotlinForms.Numbers, [range.From.Value, past]), Named(range.From.Type is { Name: "Long" } ? "LongRange" : "IntRange"));
    }

    private static Expr TypeTest(SourceSpan span, Expr tested, KotlinType type, bool negated)
    {
        var test = Opaque.Of(span, "is pattern", tested) with { AsksFor = type.Written };
        return negated ? new Unary(span, UnaryOperator.Not, test) : test;
    }

    private Worked CastValue(KotlinCast cast)
    {
        var value = Value(cast.Value, null);
        return cast.Safe
            ? new Worked(Opaque.Of(cast.Span, "the value where it is of that type", value.Value), OrNull(cast.Type))
            : new Worked(new Cast(cast.Span, KotlinDeclared.Ir(cast.Type), value.Value), cast.Type);
    }

    // ---- Items ----

    private Worked ElementValue(KotlinIndex element)
    {
        var parts = InOrder([() => Value(element.Target, null), .. element.Keys.Select(key => (Func<Worked>)(() => Value(key, null)))]);
        return parts is [var target, var only] ? ElementOf(target, only, element.Span) : Unknown(element.Span, "an item", [.. parts.Select(part => part.Value)]);
    }

    private Worked ElementOf(Worked target, Worked key, SourceSpan span)
    {
        if (IsAList(target.Type) || IsText(target.Type)) return new Worked(new ElementAccess(span, target.Value, key.Value), ItemOf(target.Type));

        // A map gives null for a key it does not hold.
        if (IsAMap(target.Type)) return new Worked(new Call(span, new Member(span, target.Value, "get"), [new Argument(null, key.Value)]), target.Type!.Arguments is [_, var held] ? OrNull(held) : null);
        return Unknown(span, "an item", target.Value, key.Value);
    }

    // ---- Giving a value ----

    private void Assign(KotlinAssign assign)
    {
        var span = assign.Span;
        var op = assign.Sign == "=" ? (BinaryOperator?)null : OperatorOf(assign.Sign[..^1]);
        switch (assign.Target)
        {
            case KotlinIndex { Keys: [var key] } element:
                var parts = InOrder([() => Value(element.Target, null), () => Value(key, null), () => Value(assign.Value, null)]);
                if (IsAList(parts[0].Type)) _out.Add(new Assign(span, AsWritten(new ElementAccess(element.Span, parts[0].Value, parts[1].Value), element.Span), parts[2].Value, op));
                else if (IsAMap(parts[0].Type)) _out.Add(new Evaluate(span, AsWritten(new Call(span, new Member(span, parts[0].Value, "put"), [new Argument(null, parts[1].Value), new Argument(null, op is null ? parts[2].Value : Opaque.Of(span, "a new value", parts[2].Value))]), span)));
                else _out.Add(new Evaluate(span, AsWritten(Opaque.Of(span, "an item given a value", [.. parts.Select(part => part.Value)]), span)));
                return;

            case KotlinDot { Safe: true } dot:
                var holder = Value(dot.Target, null);
                var held = Held(holder.Value, dot.Target.Span, holder.Type);
                var does = Collected(() => Store(span, Selected(new Worked(held, NotNull(holder.Type)), dot.Selector, dot.Span).Value, assign.Value, null));
                _out.Add(new If(span, IsThere(held, dot.Target.Span), does, []));
                return;
        }

        var target = Value(assign.Target, null);
        if (op is null)
        {
            Store(span, target.Value, assign.Value, target.Type);
            return;
        }

        // marks += 5 puts 5 on the end of a list that is changed in place, and makes a new list where the variable can be given one.
        if (IsAList(target.Type) || IsASet(target.Type) || IsAMap(target.Type))
        {
            var more = Value(assign.Value, null);
            var isChanged = target.Type!.Name.StartsWith("Mutable", StringComparison.Ordinal) || target.Type.Name is "ArrayList" or "HashSet" or "LinkedHashSet" or "HashMap" or "LinkedHashMap" or "ArrayDeque";
            _out.Add(isChanged
                ? new Evaluate(span, AsWritten(new Call(span, new Member(span, target.Value, "plusAssign"), [new Argument(null, more.Value)]), span))
                : new Assign(span, target.Value, Opaque.Of(span, "a collection with more or less in it", target.Value, more.Value)));
            return;
        }

        var worked = Value(assign.Value, target.Type);
        if (target.Value is not (Name or Member or ElementAccess)) _out.Add(new Evaluate(span, Opaque.Of(span, "a value given", target.Value, worked.Value)));
        else if (target.Type is null && assign.Target is KotlinName { Name: var name } && Lookup(name) is not { Changes: true })
            _out.Add(new Evaluate(span, AsWritten(new Call(span, new Member(span, target.Value, "plusAssign"), [new Argument(null, worked.Value)]), span)));
        else if (target.Type is null || !IsWhole(target.Type) && !IsReal(target.Type) && !IsText(target.Type) && target.Type.Name != "Char")
            _out.Add(assign.Target is KotlinName { Name: var held } && Lookup(held) is { Changes: false }
                ? new Evaluate(span, AsWritten(new Call(span, new Member(span, target.Value, "plusAssign"), [new Argument(null, worked.Value)]), span))
                : new Assign(span, target.Value, Opaque.Of(span, assign.Sign, target.Value, worked.Value)));
        else _out.Add(new Assign(span, target.Value, worked.Value, op));
    }

    /// <summary>Gives a place the value of an expression, which a branch of an if or a when may give.</summary>
    private void Store(SourceSpan span, Expr place, KotlinExpr value, KotlinType? type)
    {
        var worked = Value(value, type);
        _out.Add(place is Name or Member or ElementAccess ? new Assign(span, place, worked.Value) : new Evaluate(span, Opaque.Of(span, "a value given", place, worked.Value)));
    }
}
