using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class SwiftReader
{
    /// <summary>What stands before a ?. whose rest is being read, now known to be there.</summary>
    private readonly Dictionary<SwiftMaybe, Worked> _there = new(ReferenceEqualityComparer.Instance);

    private Worked Unknown(SourceSpan span, string what, params Expr[] parts) => new(AsWritten(Opaque.Of(span, what, parts), span), null);

    private static Literal Nil(SourceSpan span) => new(span, LiteralKind.Null, null);

    private static Literal Number(SourceSpan span, long value) => new(span, LiteralKind.Integer, value);

    /// <summary>Whether a value is there, shown as the program could ask it: `name != nil`.</summary>
    private Expr IsThere(Expr value, SourceSpan span, bool asked) => Told(new Binary(span, BinaryOperator.NotEqual, value, Nil(span)) { AskedInPassing = !asked }, span, "!=");

    /// <summary>A test a value has to pass before it can be used at all: if let name, guard let name, name ?? "nobody".</summary>
    private Expr Opens(Expr value, SourceSpan span) => Told(new Binary(span, BinaryOperator.NotEqual, value, Nil(span)) { IsNeededToUseIt = true }, span, "!=");

    private Expr IsNil(Expr value, SourceSpan span) => Told(new Binary(span, BinaryOperator.Equal, value, Nil(span)), span, "==");

    private Expr Told(Binary test, SourceSpan span, string sign) => Written(span) is { Length: > 0 } written ? IrText.Keeping(test, $"{written} {sign} nil") : test;

    private static Member LengthOf(SourceSpan span, Expr measured) => new(span, measured, SwiftForms.Size);

    private Worked Value(SwiftExpr expression, SwiftType? expected)
    {
        var worked = ReadValue(expression, declared.Meant(expected));
        return new Worked(AsWritten(worked.Value, expression.Span), declared.Meant(worked.Type));
    }

    private Worked ReadValue(SwiftExpr expression, SwiftType? expected)
    {
        var span = expression.Span;
        switch (expression)
        {
            case SwiftConstant constant: return ConstantValue(constant, expected);
            case SwiftText text: return TextValue(text, expected);
            case SwiftRegex: return Unknown(span, "a pattern of text");
            case SwiftName name: return NameValue(name);
            case SwiftImplicit implied: return ImpliedValue(implied.Name, null, expected, span);
            case SwiftList list: return ListValue(list, expected);
            case SwiftMap map: return MapValue(map, expected);
            case SwiftTuple { Items: [{ Label: null, Value: var only }] }: return Value(only, expected);
            case SwiftTuple tuple: return TupleValue(tuple, expected);
            case SwiftTypeValue type: return Unknown(span, "a type");
            case SwiftKeyPath: return Unknown(span, "a path to a property");
            case SwiftMacro macro: return new Worked(AsWritten(Opaque.Of(span, "a macro", [.. Arguments(macro.Arguments, null, out _).Select(argument => argument.Value)]), span), null);
            case SwiftPrefix prefix: return PrefixValue(prefix, expected);
            case SwiftPostfix postfix: return Unknown(span, postfix.Sign, Value(postfix.Operand, null).Value);

            case SwiftForced or SwiftDot or SwiftCall or SwiftIndex when FirstMaybe(expression) is { } maybe: return ChainValue(expression, maybe);
            case SwiftForced forced: return ForcedValue(forced, expected);
            case SwiftMaybe maybe when _there.TryGetValue(maybe, out var there): return there;
            case SwiftMaybe maybe: return Value(maybe.Operand, OrNil(expected));

            case SwiftBinary binary when SwiftSigns.Assigns(binary.Sign):
                Assign(binary);
                return new Worked(Opaque.Of(span, "nothing given"), NoValue);

            case SwiftBinary binary: return BinaryValue(binary, expected);
            case SwiftChoice choice: return ChoiceValue(choice, expected);
            case SwiftTypeTest test: return new Worked(Opaque.Of(span, "is pattern", Value(test.Value, null).Value) with { AsksFor = test.Type.Written }, Truth);
            case SwiftCast cast: return CastValue(cast);
            case SwiftTry { How: "try?" } attempt:
                var tried = Value(attempt.Value, NotNil(expected));
                return new Worked(Opaque.Of(span, "what try? gives", tried.Value), OrNil(tried.Type));
            case SwiftTry attempt: return Value(attempt.Value, expected);
            case SwiftWorded worded: return Value(worded.Value, expected);
            case SwiftCall call: return CallValue(call, expected);
            case SwiftIndex element: return ElementValue(element);
            case SwiftDot dot: return DotValue(dot, expected);
            case SwiftClosure closure: return ClosureValue(closure, expected is { Name: SwiftType.Function, Arguments: { Count: > 0 } wanted } ? [.. wanted.SkipLast(1)] : []);
            case SwiftPatternValue: return Unknown(span, "a pattern");
            case SwiftIf or SwiftSwitch or SwiftDo or SwiftBlock: return BranchingValue(expression, expected);
            default:
                Into(expression, Dropped);
                return new Worked(Opaque.Of(span, "nothing given"), NoValue);
        }
    }

    /// <summary>An if or a switch used as a value: it is stored by whichever branch gives it, under a name of the reader's.</summary>
    private Worked BranchingValue(SwiftExpr expression, SwiftType? expected)
    {
        var place = _out.Count;
        var name = MadeNames.For("value", _made++);
        var kept = new Kept(name, expected);
        Into(expression, kept);
        var type = expected ?? kept.Given;
        _out.Insert(place, new Declare(expression.Span, name, declared.Ir(type), null));
        return new Worked(AsWrittenName(name, expression.Span), type);
    }

    // ---- What is written out ----

    internal static SwiftType TypeOf(SwiftConstant constant) => constant.Kind switch
    {
        LiteralKind.Integer => Whole,
        LiteralKind.Real => Fraction,
        LiteralKind.Boolean => Truth,
        LiteralKind.Null => Never with { Optional = true },
        _ => Words,
    };

    /// <summary>A number written out takes the type wanted of it: let share: Double = 5 is 5.0.</summary>
    private static Worked ConstantValue(SwiftConstant constant, SwiftType? expected)
    {
        var (type, wanted) = (TypeOf(constant), NotNil(expected));
        if (constant.Kind == LiteralKind.Integer && IsReal(wanted) && constant.Value is long whole) return new Worked(new Literal(constant.Span, LiteralKind.Real, (double)whole), wanted);
        if (constant.Kind == LiteralKind.Integer && IsWhole(wanted) || constant.Kind == LiteralKind.Real && IsReal(wanted)) type = wanted!;
        if (constant.Kind == LiteralKind.Integer && constant.Value is not long) return new Worked(Opaque.Of(constant.Span, "a number too large to follow"), type);
        return new Worked(new Literal(constant.Span, constant.Kind, constant.Value), constant.Kind == LiteralKind.Null ? OrNil(wanted) ?? type : type);
    }

    /// <summary>Whether a value is numbers written out, whose type is the one that is wanted of them.</summary>
    private static bool IsWritten(SwiftExpr expression) => expression switch
    {
        SwiftConstant { Kind: LiteralKind.Integer or LiteralKind.Real } => true,
        SwiftPrefix { Sign: "-" or "+", Operand: var operand } => IsWritten(operand),
        SwiftTuple { Items: [{ Label: null, Value: var only }] } => IsWritten(only),
        SwiftBinary { Sign: "+" or "-" or "*" or "/" or "%" } binary => IsWritten(binary.Left) && IsWritten(binary.Right),
        _ => false,
    };

    private Worked TextValue(SwiftText text, SwiftType? expected)
    {
        if (text.Plain is { } plain)
            return NotNil(expected) is { Name: "Character" } letter ? new Worked(Opaque.Of(text.Span, "a letter") with { Constant = Written(text.Span) }, letter) : new Worked(new Literal(text.Span, LiteralKind.Text, plain), Words);

        var parts = InOrder([.. text.Parts.Where(part => part.Put is not null).SelectMany(part => part.Put!).Select(put => (Func<Worked>)(() => Value(put.Value, null)))]);
        return new Worked(Opaque.Of(text.Span, SwiftForms.Text, [.. parts.Select(part => part.Value)]), Words);
    }

    /// <summary>The type every one of several values has, where the way they are written says it.</summary>
    private static SwiftType? OneTypeOf(IReadOnlyList<Worked> values)
    {
        var types = values.Where(value => value.Value is not Literal { Kind: LiteralKind.Null }).Select(value => value.Type).ToList();
        if (types.Count == 0 || types.Any(type => type is null || type.Written != types[0]!.Written && type.Name != types[0]!.Name || type.Arguments.Count != types[0]!.Arguments.Count)) return null;
        return types.Count < values.Count ? OrNil(types[0]) : types[0];
    }

    private Worked ListValue(SwiftList list, SwiftType? expected)
    {
        var wanted = NotNil(expected);
        if (wanted is not null && !IsAList(wanted) && !IsASet(wanted)) return Unknown(list.Span, "a list of another kind", [.. list.Items.Select(item => Value(item, null).Value)]) with { Type = wanted };

        var item = wanted is { Arguments: [var said] } ? said : null;
        if (item is null && list.Items.Any(each => !IsWritten(each)) && list.Items.FirstOrDefault(each => each is SwiftConstant { Kind: LiteralKind.Real }) is not null) item = Fraction;
        var items = InOrder([.. list.Items.Select(each => (Func<Worked>)(() => Value(each, item)))]);
        item ??= items.Any(each => IsReal(each.Type)) && items.All(each => IsReal(each.Type) || each.Value is Literal { Kind: LiteralKind.Integer }) ? Fraction : OneTypeOf(items);
        return new Worked(new CollectionLiteral(list.Span, IsASet(wanted) ? CollectionKind.Set : CollectionKind.List, [.. items.Select(GivenOn)]),
            wanted ?? (item is null ? Named("Array") : Named("Array", item)));
    }

    private Worked MapValue(SwiftMap map, SwiftType? expected)
    {
        var wanted = NotNil(expected);
        if (wanted is not null && !IsAMap(wanted)) return Unknown(map.Span, "a map of another kind", [.. map.Pairs.SelectMany(pair => new[] { Value(pair.Key, null).Value, Value(pair.Value, null).Value })]) with { Type = wanted };

        var (key, held) = wanted is { Arguments: [var one, var other] } ? (one, other) : (null, null);
        var places = InOrder([.. map.Pairs.SelectMany(pair => new Func<Worked>[] { () => Value(pair.Key, key), () => Value(pair.Value, held) })]);
        var (keys, values) = (places.Where((_, at) => at % 2 == 0).ToList(), places.Where((_, at) => at % 2 == 1).ToList());
        (key, held) = (key ?? OneTypeOf(keys), held ?? OneTypeOf(values));
        return new Worked(new CollectionLiteral(map.Span, CollectionKind.Dictionary, [.. values.Select(GivenOn)], [.. keys.Select(each => each.Value)]),
            wanted ?? (key is null || held is null ? Named("Dictionary") : Named("Dictionary", key, held)));
    }

    private Worked TupleValue(SwiftTuple tuple, SwiftType? expected)
    {
        if (tuple.Items.Count == 0) return new Worked(Opaque.Of(tuple.Span, "nothing given"), NoValue);

        var wanted = NotNil(expected) is { Name: SwiftType.Tuple } said && said.Arguments.Count == tuple.Items.Count ? said : null;
        var items = InOrder([.. tuple.Items.Select((item, at) => (Func<Worked>)(() => Value(item.Value, wanted?.Arguments[at])))]);
        var type = wanted ?? (items.All(item => item.Type is not null) ? Named(SwiftType.Tuple, [.. items.Select(item => item.Type!)]) with { Labels = [.. tuple.Items.Select(item => item.Label)] } : null);
        return new Worked(new CollectionLiteral(tuple.Span, CollectionKind.Tuple, [.. items.Select(GivenOn)]), type);
    }

    // ---- Names ----

    /// <summary>The value self is here: the one a function was asked of, or the type where it is the type's own function.</summary>
    private Worked SelfValue(SourceSpan span)
    {
        if (Lookup(Itself) is { } kept) return new Worked(new Name(span, kept.Ir), kept.Type);
        if (_context.Self is not { } self) return new Worked(new Name(span, ItsOwn), null);
        return _context.IsOfTheType ? new Worked(new Name(span, self), null) : new Worked(new Name(span, ItsOwn), Named(self));
    }

    private Worked NameValue(SwiftName name)
    {
        var span = name.Span;
        if (name.Name == Itself) return SelfValue(span);
        if (name.Labels is not null) return Unknown(span, "a function by its name");
        if (Lookup(name.Name) is { } variable) return new Worked(new Name(span, variable.Ir), variable.Type);

        foreach (var kind in declared.AndAbove(_context.Self))
        {
            if (kind.Properties.ContainsKey(name.Name)) return PropertyValue(kind.Shared.Contains(name.Name) ? new Worked(new Name(span, kind.Name), null) : SelfValue(span), kind, name.Name, span);
            if (kind.Functions.Any(function => function.Name == name.Name)) return Unknown(span, "a function by its name");
        }

        if (declared.HasVariable(name.Name)) return new Worked(new Name(span, name.Name), declared.Variable(name.Name));
        if (declared.Functions(name.Name).Count > 0) return Unknown(span, "a function by its name");

        // What this is of has a count of its own where it is an array: count, in an extension of Array.
        if (_context.Self is { } self && declared.Own(self) is null && !_context.IsOfTheType && Property(SelfValue(span), name.Name, span) is { } ofSelf) return ofSelf;
        if (_taken.Contains(name.Name)) return Unknown(span, "a name from another file");
        _fromElsewhere.Add(name.Name);
        return new Worked(new Name(span, name.Name), null);
    }

    private Worked PropertyValue(Worked target, SwiftDeclared.Kind kind, string name, SourceSpan span)
    {
        var type = kind.Properties[name];
        if (!kind.WorkedOut.Contains(name)) return new Worked(new Member(span, target.Value, SwiftForms.PropertyName(name)), type);
        if (kind.Functions.Any(function => function.Name == name) || kind.Made?.Kind == SwiftKind.Protocol || !IsReadHere(kind, name)) return Unknown(span, "a property worked out when it is read", target.Value) with { Type = type };
        return kind.Made is null
            ? new Worked(new Call(span, new Name(span, $"{kind.Name}.{name}"), kind.Shared.Contains(name) ? [] : [new Argument(null, target.Value)]), type)
            : new Worked(new Call(span, new Member(span, target.Value, name), []), type);
    }

    /// <summary>Whether what works a property out is code of the program's own that is read here: not that of lazy or a wrapper such as @Published.</summary>
    private static bool IsReadHere(SwiftDeclared.Kind kind, string name) => kind.Made is null ||
        !SwiftDeclared.Plain(kind.Made.Members).OfType<SwiftVariables>().Any(variables => variables.Made.Any(made => made.Name == name && made.Get is null));

    /// <summary>What a property gives where the type it is asked of is known to have it, or null.</summary>
    private Worked? Property(Worked target, string name, SourceSpan span)
    {
        var type = target.Type;
        if (type is not { Optional: false }) return null;
        foreach (var kind in declared.AndAbove(type.Name))
            if (kind.Properties.ContainsKey(name) && !kind.Shared.Contains(name)) return PropertyValue(target, kind, name, span);

        if (type.Name == SwiftType.Tuple)
        {
            var at = int.TryParse(name, out var place) ? place : type.Labels.ToList().IndexOf(name);
            if (at < 0 || at >= type.Arguments.Count) return null;
            if (target.Value is CollectionLiteral { Items: var items } && at < items.Count) return new Worked(items[at], type.Arguments[at]);
            return new Worked(new Member(span, target.Value, type.Labels.ElementAtOrDefault(at) ?? name), type.Arguments[at]);
        }

        if (declared.Own(type.Name) is not null) return null;
        switch (name)
        {
            case "count" when HasALength(type):
                return new Worked(LengthOf(span, target.Value), Whole);
            case "isEmpty" when HasALength(type):
                return new Worked(new Binary(span, BinaryOperator.Equal, LengthOf(span, target.Value), Number(span, 0)), Truth);
            case "first" or "last" when HasALength(type) && (name == "first" || IsAList(type) || IsText(type)):
                return new Worked(Opaque.Of(span, SwiftForms.AnItemIfAny, target.Value), OrNil(ItemOf(type)));
            case "startIndex" when IsAList(type):
                return new Worked(type.Name == "ArraySlice" ? Opaque.Of(span, "where a part starts", target.Value) : Number(span, 0), Whole);
            case "endIndex" when IsAList(type):
                return new Worked(type.Name == "ArraySlice" ? Opaque.Of(span, "where a part ends", target.Value) : LengthOf(span, target.Value), Whole);
            case "indices" when IsAList(type) && type.Name != "ArraySlice":
                return new Worked(new Opaque(span, SwiftForms.Numbers, [Number(span, 0), LengthOf(span, target.Value)]), Named("Range", Whole));
            case "keys" when IsAMap(type):
                return new Worked(Opaque.Of(span, IrText.KeysOfAMap, target.Value), type.Arguments is [var key, _] ? Named("Array", key) : Named("Array"));
            case "values" when IsAMap(type):
                return new Worked(Opaque.Of(span, "the values of a map", target.Value), type.Arguments is [_, var held] ? Named("Array", held) : Named("Array"));
            case "description" or "debugDescription":
                return new Worked(Opaque.Of(span, SwiftForms.Text, target.Value), Words);
            case "magnitude" when IsReal(type):
                return new Worked(new Call(span, new Member(span, new Name(span, "Math"), "Abs"), [new Argument(null, target.Value)]), type);
            default:
                return null;
        }
    }

    private Worked DotValue(SwiftDot dot, SwiftType? expected)
    {
        var span = dot.Span;
        if (dot.Labels is not null) return Unknown(span, "a function by its name");

        // Shape.circle and Int.max are asked of a type.
        if (TypeNamed(dot.Target) is { } type)
        {
            if (dot.Name == Itself) return Unknown(span, "a type");
            return ImpliedValue(dot.Name, null, type, span, writtenOut: true);
        }

        var target = Value(dot.Target, null);
        if (dot.Name == Itself) return target;
        if (Property(target, dot.Name, span) is { } known) return known;

        // A function of a value's by its name alone: numbers.map(other.twice).
        if (declared.AndAbove(NotNil(target.Type)?.Name).Any(kind => kind.Functions.Any(function => function.Name == dot.Name))) return Unknown(span, "a function by its name", target.Value);
        // Whatever holds several things says how many with count, which is never below 0.
        if (dot.Name == "count" && (target.Type is null || declared.Own(NotNil(target.Type)!.Name) is null)) return new Worked(LengthOf(span, target.Value), Whole);
        return target.Type is { } holder && declared.Own(holder.Name) is null
            ? Unknown(span, "a property", target.Value)
            : new Worked(new Member(span, target.Value, SwiftForms.PropertyName(dot.Name)), null);
    }

    /// <summary>The type an expression names, where it names one and no value: Shape, Int, [Int], Self.</summary>
    private SwiftType? TypeNamed(SwiftExpr expression) => expression switch
    {
        SwiftTypeValue value => value.Type,
        SwiftName { Name: "Self" } when _context.Self is { } self => Named(self),
        SwiftName { Name: [>= 'A' and <= 'Z', ..] name, Types: var types } when Lookup(name) is null && !declared.HasVariable(name) => Named(name, [.. types ?? []]),
        SwiftDot { Target: var within, Name: [>= 'A' and <= 'Z', ..] name, Labels: null, Types: var types } when TypeNamed(within) is not null => Named(name, [.. types ?? []]),
        SwiftList { Items: [var item] } when TypeNamed(item) is { } of && IsATypeFor(item) => Named("Array", of),
        SwiftMap { Pairs: [var pair] } when TypeNamed(pair.Key) is { } key && TypeNamed(pair.Value) is { } held => Named("Dictionary", key, held),
        _ => null,
    };

    /// <summary>Whether what stands in brackets is a type, [Int](), and not a list of one value.</summary>
    private static bool IsATypeFor(SwiftExpr item) => item is SwiftTypeValue or SwiftName or SwiftDot or SwiftList or SwiftMap;

    /// <summary>What .circle or Shape.circle is: one of an enum's cases, or what the type has under that name.</summary>
    /// <param name="arguments">What it is handed, where it is called, or null where it is not.</param>
    private Worked ImpliedValue(string name, IReadOnlyList<SwiftArgument>? arguments, SwiftType? expected, SourceSpan span, bool writtenOut = false)
    {
        var type = NotNil(expected);
        if (type is not null && !writtenOut && expected is { Optional: true } && name == "none" && arguments is null) return new Worked(Nil(span), expected);
        var target = new Name(span, type?.Name ?? "a type");
        foreach (var kind in declared.AndAbove(type?.Name))
        {
            if (kind.Cases.FirstOrDefault(made => made.Name == name) is { } one)
            {
                if (arguments is null && one.Holds.Count == 0) return new Worked(new Member(span, target, name), type);
                var held = arguments is null ? [] : Arguments(arguments, null, out _, [.. one.Holds.Select(hold => hold.Type)]);
                return new Worked(Opaque.Of(span, "one of an enum's with what it holds", [.. held.Select(argument => argument.Value)]), type);
            }

            if (arguments is null && kind.Properties.ContainsKey(name) && kind.Shared.Contains(name)) return PropertyValue(new Worked(new Name(span, kind.Name), null), kind, name, span);
        }

        if (arguments is null && type is not null && declared.Own(type.Name) is null)
        {
            var number = (type.Name, name) switch
            {
                ("Int" or "Int64", "max") => long.MaxValue,
                ("Int" or "Int64", "min") => long.MinValue,
                ("Int32", "max") => int.MaxValue,
                ("Int32", "min") => int.MinValue,
                ("Int16", "max") => short.MaxValue,
                ("Int16", "min") => short.MinValue,
                ("Int8", "max") => sbyte.MaxValue,
                ("Int8", "min") => sbyte.MinValue,
                ("UInt8", "max") => byte.MaxValue,
                ("UInt16", "max") => ushort.MaxValue,
                ("UInt32", "max") => uint.MaxValue,
                ("UInt" or "UInt8" or "UInt16" or "UInt32" or "UInt64", "min") => 0,
                _ => (long?)null,
            };
            if (number is { } known) return new Worked(Number(span, known), type);
            if (IsReal(type) && name is "pi" or "zero") return new Worked(new Literal(span, LiteralKind.Real, name == "pi" ? Math.PI : 0.0), type);
            if (IsReal(type) || IsWhole(type)) return Unknown(span, "a number of the type's") with { Type = type };
        }

        return Unknown(span, "what a type has", [.. arguments is null ? [] : Arguments(arguments, null, out _).Select(argument => argument.Value)]) with { Type = arguments is null && !writtenOut ? type : null };
    }

    // ---- What may be nil ----

    /// <summary>The first ? of a chain, the one asked before any other: user? of user?.address?.street.</summary>
    private SwiftMaybe? FirstMaybe(SwiftExpr expression)
    {
        SwiftMaybe? first = null;
        for (var at = expression; ;)
        {
            if (at is SwiftMaybe maybe && !_there.ContainsKey(maybe)) first = maybe;
            at = at switch
            {
                SwiftDot dot => dot.Target,
                SwiftCall call => call.Callee,
                SwiftIndex element => element.Target,
                SwiftMaybe inner => inner.Operand,
                SwiftForced forced => forced.Operand,
                _ => null,
            };
            if (at is null) return first;
        }
    }

    /// <summary>user?.name: what is asked where the value is there, and nil where it is not, whatever follows in the chain.</summary>
    private Worked ChainValue(SwiftExpr chain, SwiftMaybe maybe)
    {
        var target = Value(maybe.Operand, null);
        var value = Held(target.Value, maybe.Operand.Span, target.Type);
        _there[maybe] = new Worked(value, NotNil(target.Type));
        Worked asked = default;
        var before = Collected(() => asked = Value(chain, null));
        _there.Remove(maybe);
        if (before.Count == 0) return new Worked(new Conditional(chain.Span, IsThere(value, maybe.Operand.Span, asked: false), asked.Value, Nil(chain.Span)), OrNil(asked.Type));

        var name = MadeNames.For("value", _made++);
        var kept = new Name(chain.Span, name);
        _out.Add(new Declare(chain.Span, name, declared.Ir(OrNil(asked.Type)), null));
        _out.Add(new If(chain.Span, IsThere(value, maybe.Operand.Span, asked: false), [.. before, new Assign(chain.Span, kept, asked.Value)], [new Assign(chain.Span, kept, Nil(chain.Span))]));
        return new Worked(AsWrittenName(name, chain.Span), OrNil(asked.Type));
    }

    /// <summary>user?.save() on a line of its own, and user?.name = "Ada": done where the value is there, and not where it is not.</summary>
    private void WhereThere(SwiftMaybe maybe, SourceSpan span, Action does)
    {
        var target = Value(maybe.Operand, null);
        var value = Held(target.Value, maybe.Operand.Span, target.Type);
        _there[maybe] = new Worked(value, NotNil(target.Type));
        var done = Collected(does);
        _there.Remove(maybe);
        _out.Add(new If(span, IsThere(value, maybe.Operand.Span, asked: false), done, []));
    }

    private Worked ForcedValue(SwiftForced forced, SwiftType? expected)
    {
        var said = Value(forced.Operand, OrNil(expected));
        return new Worked(new Opaque(forced.Span, SwiftForms.SaidToBeThere, [said.Value]), NotNil(said.Type));
    }

    /// <summary>name ?? "nobody": the first where it is there, and what stands after it where it is nil.</summary>
    private Worked OrElseValue(SwiftBinary either, SwiftType? expected)
    {
        var first = Value(either.Left, OrNil(expected));
        var value = Held(first.Value, either.Left.Span, first.Type);
        var there = NotNil(first.Type);
        Worked other = default;
        var before = Collected(() => other = Value(either.Right, there ?? expected));
        var type = other.Type is { Optional: true } ? OrNil(there) : there ?? other.Type ?? expected;
        if (before.Count == 0) return new Worked(new Conditional(either.Span, Opens(value, either.Left.Span), value, other.Value), type);

        var name = MadeNames.For("value", _made++);
        var kept = new Name(either.Span, name);
        _out.Add(new Declare(either.Span, name, declared.Ir(type), null));
        _out.Add(new If(either.Span, IsNil(value, either.Left.Span), other.Type is { Name: "Never", Optional: false } ? before : [.. before, new Assign(either.Span, kept, other.Value)], [new Assign(either.Span, kept, value)]));
        return new Worked(AsWrittenName(name, either.Span), type);
    }

    // ---- Operators ----

    private Worked PrefixValue(SwiftPrefix prefix, SwiftType? expected)
    {
        var span = prefix.Span;
        switch (prefix.Sign)
        {
            // A number with a minus is written out whole, so that the least Int is one the type holds.
            case "-" when prefix.Operand is SwiftConstant { Kind: LiteralKind.Integer or LiteralKind.Real } constant:
                var positive = ConstantValue(constant, expected);
                object? negated = positive.Value is Literal { Value: var number } ? number switch { long whole => -whole, double real => -real, _ => null } : null;
                return negated is null ? Unknown(span, "a number", positive.Value) with { Type = positive.Type } : new Worked(new Literal(span, negated is long ? LiteralKind.Integer : LiteralKind.Real, negated), positive.Type);

            case "-" or "+":
                var operand = Value(prefix.Operand, expected);
                return IsWhole(operand.Type) || IsReal(operand.Type) || operand.Type is null
                    ? new Worked(new Unary(span, prefix.Sign == "-" ? UnaryOperator.Negate : UnaryOperator.Plus, operand.Value), operand.Type)
                    : Unknown(span, prefix.Sign, operand.Value);

            case "!":
                return new Worked(new Unary(span, UnaryOperator.Not, Value(prefix.Operand, Truth).Value), Truth);

            case "&":
                return Value(prefix.Operand, expected);

            case "~" when Value(prefix.Operand, expected) is var turned && IsWhole(turned.Type):
                return new Worked(Opaque.Of(span, SwiftForms.WorkedOut, turned.Value), turned.Type);

            default:
                return Unknown(span, prefix.Sign, Value(prefix.Operand, null).Value);
        }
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
        "&" => BinaryOperator.BitAnd,
        "|" => BinaryOperator.BitOr,
        "^" => BinaryOperator.BitXor,
        _ => null,
    };

    /// <summary>The type an answer has to fit, which a program stops at where it does not. Null for a sum that is not of whole numbers, or cannot pass the type's ends.</summary>
    private IrType? HasToFit(BinaryOperator op, SwiftType? type) => op is BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply && IsWhole(type) ? declared.Ir(type) : null;

    private Worked BinaryValue(SwiftBinary binary, SwiftType? expected)
    {
        var span = binary.Span;
        switch (binary.Sign)
        {
            case "&&" or "||": return JoinedValue(binary);
            case "??": return OrElseValue(binary, expected);
            case "..." or "..<": return RangeValue(binary);
        }

        var isACompare = binary.Sign is "==" or "!=" or "===" or "!==" or "<" or "<=" or ">" or ">=" or "~=";
        var wanted = isACompare ? null : NotNil(expected);

        // A number written out has the type of what it is put beside: 2 * share is a Double where share is one.
        Worked left, right;
        if (IsWritten(binary.Left) && !IsWritten(binary.Right))
        {
            right = Value(binary.Right, wanted);
            left = Value(binary.Left, NotNil(right.Type));
        }
        else if (IsWritten(binary.Right) && !IsWritten(binary.Left) || binary.Right is SwiftImplicit or SwiftCall { Callee: SwiftImplicit } or SwiftList or SwiftText)
        {
            var sides = InOrder([() => Value(binary.Left, wanted), () => default]);
            left = sides[0];
            var before = _out.Count;
            right = Value(binary.Right, NotNil(left.Type));
            if (_out.Count > before && left.Value is not (Name or Literal))
            {
                var later = _out[before..];
                _out.RemoveRange(before, later.Count);
                left = left with { Value = Held(left.Value, binary.Left.Span, left.Type) };
                _out.AddRange(later);
            }
        }
        else
        {
            // 1 / 2 is 0, and 0.5 where a Double is wanted of it, or stands in it: 1 / 2.0.
            if (IsWritten(binary.Left) && IsWritten(binary.Right) && !IsReal(wanted) && SwiftWalk.Within(binary).Any(part => part is SwiftConstant { Kind: LiteralKind.Real })) wanted = Fraction;
            var sides = InOrder([() => Value(binary.Left, wanted), () => Value(binary.Right, wanted)]);
            (left, right) = (sides[0], sides[1]);
        }

        if (isACompare) return CompareValue(binary, left, right);

        var type = left.Type ?? right.Type;
        if (OperatorOf(binary.Sign) is not { } op || OwnSign(binary.Sign, left.Type, right.Type))
            return IsWhole(type) && binary.Sign is "&+" or "&-" or "&*" or "<<" or ">>" or "&<<" or "&>>"
                ? new Worked(Opaque.Of(span, SwiftForms.WorkedOut, left.Value, right.Value), type)
                : Unknown(span, binary.Sign, left.Value, right.Value);

        if (IsWhole(type) || IsReal(type))
            return new Worked(new Binary(span, op, left.Value, right.Value) { OfWholeNumbers = IsWhole(type), HasToFit = HasToFit(op, type) }, type);
        if (IsText(type) && op == BinaryOperator.Add) return new Worked(new Binary(span, op, left.Value, right.Value), Words);
        if (IsAList(type) && op == BinaryOperator.Add) return new Worked(Opaque.Of(span, "a list with another after it", left.Value, right.Value), type);
        return Unknown(span, binary.Sign, left.Value, right.Value);
    }

    /// <summary>Whether a sign is one the program says the meaning of for these two, or for what is not known to be a number or a text.</summary>
    private bool OwnSign(string sign, SwiftType? left, SwiftType? right) =>
        declared.Functions(sign).Count > 0 && !(IsWhole(left) && IsWhole(right) || IsReal(left) && IsReal(right) || IsText(left) && IsText(right));

    private Worked CompareValue(SwiftBinary binary, Worked left, Worked right)
    {
        var span = binary.Span;
        if (OperatorOf(binary.Sign) is not { } op) return Unknown(span, binary.Sign, left.Value, right.Value) with { Type = Truth };

        // What is equal is for a type of the program's own to say, but for one of an enum's plain cases, and for nil.
        var own = new[] { left.Type, right.Type }.Select(type => declared.Own(NotNil(type)?.Name)).FirstOrDefault(kind => kind is not null);
        var isForNil = left.Value is Literal { Kind: LiteralKind.Null } || right.Value is Literal { Kind: LiteralKind.Null };
        if (!isForNil && op is not (BinaryOperator.Is or BinaryOperator.IsNot) && own is not null && !(own.HasPlainCases && op is BinaryOperator.Equal or BinaryOperator.NotEqual && !own.Functions.Any(function => function.Name == binary.Sign)))
            return Unknown(span, "compared", left.Value, right.Value) with { Type = Truth };
        return new Worked(new Binary(span, op, left.Value, right.Value), Truth);
    }

    private Worked JoinedValue(SwiftBinary binary)
    {
        var span = binary.Span;
        var isAnd = binary.Sign == "&&";
        var left = Value(binary.Left, Truth);
        Worked right = default;
        var first = Collected(() => right = Value(binary.Right, Truth));
        if (first.Count == 0) return new Worked(new Binary(span, isAnd ? BinaryOperator.And : BinaryOperator.Or, left.Value, right.Value), Truth);

        var name = MadeNames.For("value", _made++);
        _out.Add(new Declare(span, name, declared.Ir(Truth), left.Value));
        var holds = new Name(span, name);
        _out.Add(new If(span, isAnd ? holds : new Unary(span, UnaryOperator.Not, holds), [.. first, new Assign(span, holds, right.Value)], []));
        return new Worked(AsWrittenName(name, span), Truth);
    }

    private Worked ChoiceValue(SwiftChoice choice, SwiftType? expected)
    {
        var test = Value(choice.Test, Truth).Value;
        Worked one = default, other = default;
        var ifSo = Collected(() => one = Value(choice.WhenTrue, expected));
        var ifNot = Collected(() => other = Value(choice.WhenFalse, expected));

        // ready ? 1 : 2.5 is a Double either way.
        if (expected is null && IsReal(other.Type) && IsWritten(choice.WhenTrue)) one = Value(choice.WhenTrue, other.Type);
        if (expected is null && IsReal(one.Type) && IsWritten(choice.WhenFalse)) other = Value(choice.WhenFalse, one.Type);
        var isNil = one.Value is Literal { Kind: LiteralKind.Null } || other.Value is Literal { Kind: LiteralKind.Null };
        var first = one.Value is Literal { Kind: LiteralKind.Null } ? other.Type : one.Type ?? other.Type;
        var type = expected ?? (isNil || other.Type is { Optional: true } ? OrNil(first) : first);
        if (ifSo.Count == 0 && ifNot.Count == 0) return new Worked(new Conditional(choice.Span, test, one.Value, other.Value), type);

        var name = MadeNames.For("value", _made++);
        var kept = new Name(choice.Span, name);
        _out.Add(new Declare(choice.Span, name, declared.Ir(type), null));
        _out.Add(new If(choice.Span, test, [.. ifSo, new Assign(choice.Span, kept, one.Value)], [.. ifNot, new Assign(choice.Span, kept, other.Value)]));
        return new Worked(AsWrittenName(name, choice.Span), type);
    }

    /// <summary>x in 1...10, asked as Swift asks it - (1...10).contains(x), 1...10 ~= x - which is whether x is no less than the one and no more than the other.</summary>
    private Expr HeldIn(Worked sought, SwiftExpr holder, SourceSpan span)
    {
        if (holder is not SwiftBinary { Sign: "..." or "..<" } range) return Opaque.Of(span, "whether it is among them", sought.Value, Value(holder, null).Value);

        var ends = InOrder([() => Value(range.Left, sought.Type), () => Value(range.Right, sought.Type)]);
        var value = Held(sought.Value, sought.Value.Span, sought.Type);
        return new Binary(span, BinaryOperator.And, new Binary(span, BinaryOperator.GreaterOrEqual, value, ends[0].Value),
            new Binary(span, range.Sign == "..." ? BinaryOperator.LessOrEqual : BinaryOperator.Less, value, ends[1].Value));
    }

    private Worked RangeValue(SwiftBinary binary)
    {
        var span = binary.Span;
        if (Range(binary) is not { } range)
        {
            var ends = InOrder([() => Value(binary.Left, null), () => Value(binary.Right, null)]);
            return Unknown(span, "a range", ends[0].Value, ends[1].Value);
        }

        var past = range.HoldsItsEnd ? new Binary(span, BinaryOperator.Add, range.To.Value, Number(span, 1)) : range.To.Value;
        return new Worked(new Opaque(span, SwiftForms.Numbers, [range.From.Value, past]), Named(range.HoldsItsEnd ? "ClosedRange" : "Range", range.From.Type!));
    }

    private Worked CastValue(SwiftCast cast)
    {
        var span = cast.Span;
        switch (cast.How)
        {
            case "as":
                var same = Value(cast.Value, cast.Type);
                return same with { Type = cast.Type };
            case "as?":
                return new Worked(Opaque.Of(span, "a value if it is of the type", Value(cast.Value, null).Value), OrNil(cast.Type));
            default:
                return new Worked(Opaque.Of(span, "a value said to be of the type", Value(cast.Value, null).Value), cast.Type);
        }
    }

    // ---- Items ----

    private Worked ElementValue(SwiftIndex element)
    {
        var target = Value(element.Target, null);
        return ElementOf(target, element);
    }

    private Worked ElementOf(Worked target, SwiftIndex element)
    {
        var span = element.Span;
        if (element.Keys is [{ Label: null, Value: var part }] && IsAList(target.Type) && PartOfAList(target, part, span) is { } some) return some;

        var wanted = IsAList(target.Type) ? Whole : target.Type is { Name: "Dictionary", Arguments: [var keyed, _] } ? keyed : null;
        var parts = InOrder([() => target, .. element.Keys.Select((key, at) => (Func<Worked>)(() => Value(key.Value, at == 0 ? wanted : target.Type is { Arguments: [_, var usual] } ? usual : null)))]);
        target = parts[0];
        if (declared.AndAbove(target.Type?.Name).Any(kind => kind.Functions.Any(function => function.Name == SwiftFunction.Subscript))) return Unknown(span, "an item the program works out", [.. parts.Select(each => each.Value)]);

        if (element.Keys is [{ Label: null }] && IsAList(target.Type) && target.Type!.Name != "ArraySlice" && IsWhole(parts[1].Type)) return new Worked(new ElementAccess(span, target.Value, parts[1].Value), ItemOf(target.Type));
        if (IsAMap(target.Type))
        {
            var held = target.Type!.Arguments.ElementAtOrDefault(1);

            // A dictionary gives nil for a key it does not hold, or what is written after default.
            if (element.Keys is [{ Label: null }]) return new Worked(new Call(span, new Member(span, target.Value, "get"), [new Argument(null, parts[1].Value)]), OrNil(held));
            if (element.Keys is [{ Label: null }, { Label: "default" }]) return new Worked(Opaque.Of(span, "what a key holds, or what is usual", target.Value, parts[1].Value, parts[2].Value), held);
        }

        return Unknown(span, "an item", [.. parts.Select(each => each.Value)]) with { Type = IsAList(target.Type) ? ItemOf(target.Type) : IsText(target.Type) && element.Keys is [{ Value: not (SwiftBinary or SwiftPrefix or SwiftPostfix) }] ? Letter : null };
    }

    /// <summary>marks[1...3], marks[2...] and marks[..&lt;2], which are parts of a list.</summary>
    private Worked? PartOfAList(Worked target, SwiftExpr part, SourceSpan span)
    {
        var (lower, upper, holdsItsEnd) = part switch
        {
            SwiftBinary { Sign: "..." or "..<" } range => (range.Left, range.Right, range.Sign == "..."),
            SwiftPostfix { Sign: "..." } from => (from.Operand, null, false),
            SwiftPrefix { Sign: "..." or "..<" } to => (null, to.Operand, to.Sign == "..."),
            _ => (null, (SwiftExpr?)null, false),
        };
        if (lower is null && upper is null) return null;

        var parts = InOrder([() => target, () => lower is null ? default : Value(lower, Whole), () => upper is null ? default : Value(upper, Whole)]);
        var end = upper is null ? null : holdsItsEnd ? new Binary(upper.Span, BinaryOperator.Add, parts[2].Value, Number(upper.Span, 1)) : parts[2].Value;
        return new Worked(new Slice(span, parts[0].Value, lower is null ? null : parts[1].Value, end, null), target.Type! with { Name = "ArraySlice" });
    }

    // ---- Giving a value ----

    private void Assign(SwiftBinary assign)
    {
        var span = assign.Span;
        var op = assign.Sign == "=" ? null : OperatorOf(assign.Sign[..^1]);
        var place = Unwrapped(assign.Left);
        if (FirstMaybe(place) is { } maybe)
        {
            WhereThere(maybe, span, () => Assign(assign with { Left = place }));
            return;
        }

        switch (place)
        {
            case SwiftName { Name: "_" }:
                Into(assign.Right, Dropped);
                return;

            // (a, b) = (b, a) works out both before either is given.
            case SwiftTuple { Items.Count: > 1 } several when assign.Sign == "=":
                var given = Value(assign.Right, null);
                var whole = given.Value is CollectionLiteral { Items: var each } ? new CollectionLiteral(given.Value.Span, CollectionKind.Tuple, [.. each.Select((item, at) => Sure(item, given.Type?.Arguments.ElementAtOrDefault(at)))]) : Held(given.Value, assign.Right.Span, given.Type);
                for (var i = 0; i < several.Items.Count; i++)
                {
                    if (several.Items[i].Value is SwiftName { Name: "_" }) continue;
                    var target = Value(several.Items[i].Value, null);
                    Put(span, target.Value, PartOf(given with { Value = whole }, i, span).Value);
                }

                return;

            case SwiftIndex { Keys: [var key, ..] } element:
                AssignItem(assign, element, key.Value, op);
                return;
        }

        var held = Value(place, null);
        if (assign.Sign == "=")
        {
            if (place is SwiftDot { Target: var of, Name: var name } && IsWatchedOrWorkedOut(of, name))
            {
                _out.Add(new Evaluate(span, AsWritten(Opaque.Of(span, "a property given a value that the program works on", Value(assign.Right, held.Type).Value), span)));
                return;
            }

            Store(span, held.Value, assign.Right, held.Type);
            return;
        }

        var worked = Value(assign.Right, held.Type);
        if (IsAList(held.Type) && assign.Sign == "+=")
        {
            _out.Add(new Evaluate(span, AsWritten(new Call(span, new Member(span, held.Value, "addAll"), [new Argument(null, worked.Value)]), span)));
            return;
        }

        if (op is { } known && (IsWhole(held.Type) || IsReal(held.Type) || IsText(held.Type)) && held.Value is Name or Member or ElementAccess)
            _out.Add(new Assign(span, held.Value, worked.Value, known) { HasToFit = HasToFit(known, held.Type) });
        else Put(span, held.Value, Opaque.Of(span, assign.Sign, held.Value, worked.Value));
    }

    /// <summary>A value of several given at once, kept as it was before any of them is given: a, in (a, b) = (b, a).</summary>
    private Expr Sure(Expr value, SwiftType? type)
    {
        if (value is Literal || value is Name { Identifier: var name } && name.StartsWith(MadeNames.For("value", 0)[..1], StringComparison.Ordinal)) return value;
        var kept = MadeNames.For("value", _made++);
        _out.Add(new Declare(value.Span, kept, declared.Ir(type), value));
        return new Name(value.Span, kept);
    }

    private static SwiftExpr Unwrapped(SwiftExpr expression) => expression is SwiftTuple { Items: [{ Label: null, Value: var only }] } ? Unwrapped(only) : expression;

    /// <summary>Whether giving a property a value runs code of the program's own, or is done by it.</summary>
    private bool IsWatchedOrWorkedOut(SwiftExpr of, string name)
    {
        var type = of is SwiftName { Name: Itself } ? _context.Self : of is SwiftName { Name: var held } ? Lookup(held)?.Type?.Name ?? declared.Variable(held)?.Name : null;
        return type is not null && declared.AndAbove(type).Any(kind => kind.WorkedOut.Contains(name));
    }

    private void AssignItem(SwiftBinary assign, SwiftIndex element, SwiftExpr key, BinaryOperator? op)
    {
        var span = assign.Span;
        var target = Value(element.Target, null);
        var item = ItemOf(target.Type);
        if (IsAMap(target.Type))
        {
            var (keyType, heldType) = target.Type!.Arguments is [var one, var other] ? (one, other) : (null, null);
            var given = InOrder([() => target, () => Value(key, keyType), () => Value(assign.Right, element.Keys.Count > 1 ? heldType : OrNil(heldType))]);
            var isGone = assign.Sign == "=" && given[2].Value is Literal { Kind: LiteralKind.Null } && heldType is not { Optional: true };
            _out.Add(new Evaluate(span, AsWritten(isGone
                ? new Call(span, new Member(span, given[0].Value, "remove"), [new Argument(null, given[1].Value)])
                : new Call(span, new Member(span, given[0].Value, "put"), [new Argument(null, given[1].Value), new Argument(null, assign.Sign == "=" ? GivenOn(given[2]) : Opaque.Of(span, "what was there and more", given[2].Value))]), span)));

            // ages["Ada"] = found takes the key out where found is nil.
            if (!isGone && assign.Sign == "=" && given[2].Type is not { Optional: false } && given[2].Value is not Literal) Forget(span, element.Target);
            return;
        }

        if (element.Keys.Count > 1 || !IsAList(target.Type) || target.Type!.Name == "ArraySlice" || key is SwiftBinary { Sign: "..." or "..<" } or SwiftPostfix { Sign: "..." } or SwiftPrefix { Sign: "..." or "..<" })
        {
            var parts = InOrder([() => target, .. element.Keys.Select(each => (Func<Worked>)(() => Value(each.Value, null))), () => Value(assign.Right, null)]);
            _out.Add(new Evaluate(span, AsWritten(Opaque.Of(span, "an item given a value", [.. parts.Select(part => part.Value)]), span)));
            Forget(span, element.Target);
            return;
        }

        var steps = InOrder([() => target, () => Value(key, Whole), () => Value(assign.Right, item)]);
        var place = AsWritten(new ElementAccess(element.Span, steps[0].Value, steps[1].Value), element.Span);
        if (assign.Sign == "=") _out.Add(new Assign(span, place, GivenOn(steps[2] with { Type = steps[2].Type ?? item })));
        else if (op is { } known && (IsWhole(item) || IsReal(item) || IsText(item))) _out.Add(new Assign(span, place, steps[2].Value, known) { HasToFit = HasToFit(known, item) });
        else _out.Add(new Assign(span, place, Opaque.Of(span, assign.Sign, place, steps[2].Value)));
    }

    /// <summary>What a variable holds is not known from here on.</summary>
    private void Forget(SourceSpan span, SwiftExpr place)
    {
        if (RootOf(place) is { } root && Lookup(root) is { } variable) _out.Add(new OpaqueStmt(span, "what was changed", [variable.Ir], []));
        else if (RootOf(place) is { } outer && declared.HasVariable(outer)) _out.Add(new OpaqueStmt(span, "what was changed", [outer], []));
    }

    private void Store(SourceSpan span, Expr place, SwiftExpr value, SwiftType? type)
    {
        var worked = Value(value, type);
        Put(span, place, GivenOn(worked with { Type = type ?? worked.Type }));
    }

    private void Put(SourceSpan span, Expr place, Expr value) =>
        _out.Add(place is Name or Member or ElementAccess ? new Assign(span, place, value) : new Evaluate(span, AsWritten(Opaque.Of(span, "a value given", place, value), span)));
}
