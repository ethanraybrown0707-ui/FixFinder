using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class RustReader
{
    private static readonly RustType NoValue = Named("tuple");

    private Worked Unknown(SourceSpan span, string what, params Expr[] parts) => new(AsWritten(Opaque.Of(span, what, parts), span), null);

    /// <summary>What an expression that is only done, and gives nothing, is worth: Rust's ().</summary>
    private static Worked Unit(SourceSpan span) => new(Opaque.Of(span, "()"), NoValue);

    private Worked Value(RustExpr expression, RustType? expected)
    {
        var worked = ReadValue(expression, expected);
        return worked with { Value = AsWritten(worked.Value, expression.Span) };
    }

    private Worked ReadValue(RustExpr expression, RustType? expected)
    {
        var span = expression.Span;

        switch (expression)
        {
            case RustLiteral literal: return LiteralValue(literal, expected);
            case RustPath path: return PathValue(path);
            case RustUnary unary: return UnaryValue(unary, expected);
            case RustBinary binary: return BinaryValue(binary, expected);
            case RustCast cast: return CastValue(cast);
            case RustCall call: return CallValue(call, expected);
            case RustMethodCall call: return MethodValue(call, expected);
            case RustField field: return FieldValue(field);
            case RustIndex element: return ElementValue(element);
            case RustTry attempt: return TryValue(attempt);
            case RustMade made: return MadeValue(made);
            case RustClosure closure: return ClosureValue(closure);
            case RustMacro macro: return Macro(macro) ?? Unit(span);

            // #[cfg(windows)] { ... }: it runs in some builds and in others is not there, and what it gives is one of several.
            case RustOnlySometimes sometimes:
                _out.Add(new If(span, Opaque.Of(span, "how it is built"), Collected(() => InScope(() => Into(sometimes.Inner, Dropped))), []));
                return Unknown(span, "what one build gives");

            case RustRange range:
                var ends = InOrder([.. new[] { range.Low, range.High }.OfType<RustExpr>().Select(end => (Func<Worked>)(() => Value(end, null)))]);
                return Unknown(span, "a range", ends.Select(end => end.Value).ToArray());

            case RustTuple { Items.Count: 0 }:
                return Unit(span);

            case RustTuple tuple:
                var places = InOrder([.. tuple.Items.Select((item, i) => (Func<Worked>)(() => Value(item, expected is { Name: "tuple" } wanted ? Plain(wanted.Arguments.ElementAtOrDefault(i)) : null)))]);
                return new Worked(new CollectionLiteral(span, CollectionKind.Tuple, places.Select(place => place.Value).ToList()),
                    Named("tuple", [.. places.Select(place => place.Type ?? Named("_"))]));

            case RustList list:
                return ListValue(span, list, "array", expected);

            case RustRepeated repeated:
                return RepeatedValue(span, repeated, "array", expected);

            case RustLetCondition let:
                var subject = SubjectOf(let.Value, null);
                return new Worked(Test(let.Pattern, subject) ?? new Literal(span, LiteralKind.Boolean, true), Truth);

            case RustReturn or RustBreak or RustContinue or RustAssign or RustWhile or RustFor:
                Into(expression, Dropped);
                return Unit(span);

            default:
                return BranchingValue(expression, expected);
        }
    }

    /// <summary>
    /// An if, a match or a block used as a value: each way through it stores what it gives in a variable of the reader's own.
    /// An if whose ways only give a value and do nothing else is a choice between the two.
    /// </summary>
    private Worked BranchingValue(RustExpr expression, RustType? expected)
    {
        var name = MadeNames.For("value", _made++);
        var kept = new Kept(name, expected);
        var steps = Collected(() => Into(expression, kept));
        var type = expected ?? kept.Learned;

        if (steps is [If { Then: [Assign { Target: Name { Identifier: var then }, Value: var whenTrue }], Else: [Assign { Target: Name { Identifier: var other }, Value: var whenFalse }] } branch] &&
            then == name && other == name)
            return new Worked(new Conditional(expression.Span, branch.Condition, whenTrue, whenFalse), type);

        if (steps is [Assign { Target: Name { Identifier: var only }, Value: var single }] && only == name) return new Worked(single, type);

        _out.Add(new Declare(expression.Span, name, IrOf(type), null));
        _out.AddRange(steps);
        return new Worked(Written(expression.Span) is { Length: > 0 } written ? IrText.Keeping(new Name(expression.Span, name), written) : new Name(expression.Span, name), type);
    }

    private static Worked LiteralValue(RustLiteral literal, RustType? expected)
    {
        var suffix = literal.Suffix is { } written ? Named(written) : null;

        switch (literal.Kind)
        {
            case LiteralKind.Integer when literal.Bytes:
                return new Worked(new Literal(literal.Span, LiteralKind.Integer, literal.Value), Named("u8"));
            case LiteralKind.Integer:
                var whole = suffix ?? (IsWhole(expected) ? expected : Whole);
                return new Worked(literal.Value is null ? Opaque.Of(literal.Span, "large number") : new Literal(literal.Span, LiteralKind.Integer, literal.Value), whole);
            case LiteralKind.Real:
                var fraction = suffix ?? (RustDeclared.IsReal(expected) ? expected : Fraction);
                return new Worked(literal.Value is null ? Opaque.Of(literal.Span, "number")
                    : new Literal(literal.Span, LiteralKind.Real, fraction is { Name: "f32" } && literal.Value is double real ? (object)(float)real : literal.Value), fraction);
            case LiteralKind.Character:
                return new Worked(new Literal(literal.Span, LiteralKind.Integer, literal.Value), Named("char"));
            case LiteralKind.Text when literal.Bytes:
                return new Worked(Opaque.Of(literal.Span, "bytes"), null);

            // The length of a text is how many bytes it takes, which for other than plain letters is more than how many it shows.
            case LiteralKind.Text when literal.Value is string shown && shown.Any(letter => letter > 127):
                return new Worked(Opaque.Of(literal.Span, "formatted text"), Named("str"));
            case LiteralKind.Text:
                return new Worked(new Literal(literal.Span, LiteralKind.Text, literal.Value), Named("str"));
            default:
                return new Worked(new Literal(literal.Span, literal.Kind, literal.Value), Truth);
        }
    }

    private Worked PathValue(RustPath path)
    {
        var span = path.Span;

        if (path.Words is [var name])
        {
            if (name == "self") return new Worked(new Name(span, "this"), _context.Self is { } self && declared.DeclaresType(self) ? Named(self) : null);
            if (Lookup(name) is { } variable) return new Worked(new Name(span, variable.Ir), variable.Type);
            if (name == "None") return new Worked(new Literal(span, LiteralKind.Null, null), Named("Option"));
            if (ConstantOf(name) is { } constant) return ConstantValue(constant, new Name(span, name));
            return declared.DeclaresFunction(name) ? Unknown(span, "function") : Unknown(span, declared.IsComparedWith(name) ? RustForms.Constant : "a name from elsewhere");
        }

        var (owner, last) = (path.Words[^2] == "Self" ? _context.Self ?? "Self" : path.Words[^2], path.Last);
        if (last == "None" && owner is "Option") return new Worked(new Literal(span, LiteralKind.Null, null), Named("Option"));
        if (Limit(owner, last) is { } limit) return new Worked(new Literal(span, LiteralKind.Integer, limit), Named(owner));
        if (EnumOf(owner) is { } known && known.Variants.Any(variant => variant.Name == last)) return new Worked(new Member(span, new Name(span, owner), last), Named(owner));
        if (declared.Constant($"{owner}::{last}") is { } own) return ConstantValue(own, new Member(span, new Name(span, owner), last));
        if (owner is "f32" or "f64" || path.Words is [.., "consts", _]) return new Worked(AsWritten(Opaque.Of(span, "number"), span), Named(owner is "f32" ? "f32" : "f64"));
        return declared.IsModule(owner) && !IsALibrarys(path.Words) && declared.Constant(last) is { } elsewhere ? ConstantValue(elsewhere, new Name(span, last)) : Unknown(span, "a name from elsewhere");
    }

    /// <summary>
    /// One of the program's constants. One that is a number written out is known by its name; what any other holds is written
    /// where it is declared, and is not something that could be anything: a table of names is not empty because it could be.
    /// </summary>
    private Worked ConstantValue(RustConstant constant, Expr named) =>
        new(IsANumberWrittenOut(constant) ? named : AsWritten(Opaque.Of(named.Span, RustForms.Constant), named.Span), Plain(constant.Type));

    /// <summary>How many things a collection or a text holds. For a constant's it is a number written elsewhere, not one that could be any.</summary>
    private static Expr LengthOf(SourceSpan span, Expr measured) =>
        measured is Opaque { What: RustForms.Constant } ? Opaque.Of(span, RustForms.WorkedOut, measured) : new Member(span, measured, "Length");

    /// <summary>What i32::MAX and the like are, for the types a long holds.</summary>
    private static object? Limit(string type, string which) => (type, which) switch
    {
        ("i8", "MAX") => (long)sbyte.MaxValue,
        ("i8", "MIN") => (long)sbyte.MinValue,
        ("i16", "MAX") => (long)short.MaxValue,
        ("i16", "MIN") => (long)short.MinValue,
        ("i32", "MAX") => (long)int.MaxValue,
        ("i32", "MIN") => (long)int.MinValue,
        ("i64" or "isize", "MAX") => long.MaxValue,
        ("i64" or "isize", "MIN") => long.MinValue,
        ("u8", "MAX") => (long)byte.MaxValue,
        ("u16", "MAX") => (long)ushort.MaxValue,
        ("u32", "MAX") => (long)uint.MaxValue,
        ("u8" or "u16" or "u32" or "u64" or "usize" or "u128", "MIN") => 0L,
        _ => null,
    };

    private Worked UnaryValue(RustUnary unary, RustType? expected)
    {
        var span = unary.Span;

        switch (unary.Sign)
        {
            case RustSign.Borrow:
                return Value(unary.Operand, expected);

            case RustSign.BorrowToChange:
                HoldRootOf(unary.Operand);
                return Value(unary.Operand, expected);

            case RustSign.Follow:
                return Value(unary.Operand, expected);

            case RustSign.Negate:
                var number = Value(unary.Operand, expected);
                return number.Value is Literal { Kind: LiteralKind.Integer, Value: long whole }
                    ? new Worked(new Literal(span, LiteralKind.Integer, -whole), number.Type)
                    : IsOther(number.Type) ? Unknown(span, "negated", number.Value) : new Worked(new Unary(span, UnaryOperator.Negate, number.Value), number.Type);

            default:
                var operand = Value(unary.Operand, expected);
                if (IsOther(operand.Type) && operand.Type is not { Name: "bool" }) return Unknown(span, "not", operand.Value);
                return operand.Type is { Name: "bool" } ? new Worked(new Unary(span, UnaryOperator.Not, operand.Value), Truth)
                    : IsWhole(operand.Type) ? new Worked(new Unary(span, UnaryOperator.BitNot, operand.Value), operand.Type)
                    : Unknown(span, "not", operand.Value);
        }
    }

    /// <summary>Whether a type is known and is no number: what + and / do to it is for the type itself to say.</summary>
    private static bool IsOther(RustType? type) => type is not null && !IsWhole(type) && !IsReal(type);

    private static BinaryOperator? OperatorOf(string sign) => sign switch
    {
        "+" => BinaryOperator.Add,
        "-" => BinaryOperator.Subtract,
        "*" => BinaryOperator.Multiply,
        "/" => BinaryOperator.Divide,
        "%" => BinaryOperator.Modulo,
        "&" => BinaryOperator.BitAnd,
        "|" => BinaryOperator.BitOr,
        "^" => BinaryOperator.BitXor,
        "<<" => BinaryOperator.ShiftLeft,
        ">>" => BinaryOperator.ShiftRight,
        "==" => BinaryOperator.Equal,
        "!=" => BinaryOperator.NotEqual,
        "<" => BinaryOperator.Less,
        "<=" => BinaryOperator.LessOrEqual,
        ">" => BinaryOperator.Greater,
        ">=" => BinaryOperator.GreaterOrEqual,
        _ => null,
    };

    private Worked BinaryValue(RustBinary binary, RustType? expected)
    {
        var span = binary.Span;
        if (binary.Operator is "&&" or "||") return JoinedValue(binary);

        var op = OperatorOf(binary.Operator)!.Value;
        var compares = binary.Operator is "==" or "!=" or "<" or "<=" or ">" or ">=";
        var wanted = compares ? null : expected;
        var sides = InOrder([() => Value(binary.Left, wanted), () => Value(binary.Right, op is BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight ? null : wanted)]);
        var (left, right) = (sides[0], sides[1]);

        if (compares)
        {
            // The order of two values of a type of the program's own is what that type says it is.
            var comparable = !IsOther(left.Type) || RustDeclared.IsText(left.Type) || left.Type is { Name: "bool" or "char" or "Option" };
            return comparable ? new Worked(new Binary(span, op, left.Value, right.Value), Truth) : new Worked(AsWritten(Opaque.Of(span, "compared", left.Value, right.Value), span), Truth);
        }

        if (op == BinaryOperator.Add && RustDeclared.IsText(left.Type)) return new Worked(new Binary(span, op, left.Value, right.Value), Words);
        if (left.Type is { Name: "bool" } || IsOther(left.Type) || IsOther(right.Type)) return new Worked(AsWritten(Opaque.Of(span, "worked out", left.Value, right.Value), span), left.Type is { Name: "bool" } ? Truth : null);

        var type = op is BinaryOperator.ShiftLeft or BinaryOperator.ShiftRight ? left.Type
            : left.Type is null || ReferenceEquals(left.Type, Whole) || ReferenceEquals(left.Type, Fraction) ? right.Type ?? left.Type
            : left.Type;
        return new Worked(Calculated(span, op, left.Value, right.Value, type), type);
    }

    /// <summary>A sum of two numbers, marked with the type its answer has to fit, where the type is known.</summary>
    private Binary Calculated(SourceSpan span, BinaryOperator op, Expr left, Expr right, RustType? type) => new(span, op, left, right) { HasToFit = HasToFit(op, type) };

    private IrType? HasToFit(BinaryOperator op, RustType? type) =>
        op is BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply && RustDeclared.IsWhole(type) && IrOf(type) is { IsUnknown: false } held ? held : null;

    /// <summary>&amp;&amp; and ||, whose second side is worked out only where the first does not decide.</summary>
    private Worked JoinedValue(RustBinary binary)
    {
        var span = binary.Span;
        var isAnd = binary.Operator == "&&";
        var left = Value(binary.Left, Truth);
        Worked right = default;
        var first = Collected(() => right = Value(binary.Right, Truth));
        if (first.Count == 0) return new Worked(new Binary(span, isAnd ? BinaryOperator.And : BinaryOperator.Or, left.Value, right.Value), Truth);

        var name = MadeNames.For("value", _made++);
        _out.Add(new Declare(span, name, IrOf(Truth), left.Value));
        var holds = new Name(span, name);
        _out.Add(new If(span, isAnd ? holds : new Unary(span, UnaryOperator.Not, holds), [.. first, new Assign(span, holds, right.Value)], []));
        return new Worked(Written(span) is { Length: > 0 } written ? IrText.Keeping(new Name(span, name), written) : holds, Truth);
    }

    private Worked CastValue(RustCast cast)
    {
        var value = Value(cast.Value, null);
        var type = Plain(cast.Type);
        if (!IsWhole(type) && !IsReal(type) && type is not { Name: "char" }) return new Worked(AsWritten(Opaque.Of(cast.Span, "converted", value.Value), cast.Span), type);

        var made = new Cast(cast.Span, IrOf(type), value.Value);
        return new Worked(KeepsItsValue(value.Type, type!) ? made : Opaque.Of(cast.Span, RustForms.MadeToFit, made), type);
    }

    /// <summary>
    /// Whether every number of one type is one of the other. A usize is taken to fit whatever it is made: it counts things a
    /// program holds, and <c>marks.len() as i32</c> is only another number past two thousand million of them.
    /// </summary>
    private static bool KeepsItsValue(RustType? from, RustType to)
    {
        if (from is null || !IsWhole(to) && to is not { Name: "char" }) return IsWhole(from) || IsReal(from);
        if (from is { Name: "usize" or "bool" } || ReferenceEquals(from, Whole)) return true;
        if (!IsWhole(from) && from is not { Name: "char" }) return false;
        return Bits(from) is var (bits, signed) && Bits(to) is var (holds, holdsNegative) && (signed == holdsNegative ? bits <= holds : !signed && bits < holds);
    }

    private static (int Bits, bool Signed) Bits(RustType type) => type.Name switch
    {
        "char" => (21, false),
        "isize" => (64, true),
        "usize" => (64, false),
        var name => (int.Parse(name[1..], System.Globalization.CultureInfo.InvariantCulture), name[0] == 'i'),
    };

    private Worked FieldValue(RustField field)
    {
        var whole = Value(field.Target, null);
        var span = field.Span;

        if (whole.Type is { Name: "tuple" } tuple && int.TryParse(field.Name, out var place))
            return new Worked(new ElementAccess(span, whole.Value, new Literal(span, LiteralKind.Integer, (long)place)), Plain(tuple.Arguments.ElementAtOrDefault(place)));

        var known = whole.Type is { } type ? declared.Struct(type.Name) : null;
        var fieldType = known is { TypeParameters.Count: 0 } ? Plain(known.Fields.FirstOrDefault(each => each.Name == field.Name)?.Type) : null;
        return new Worked(new Member(span, whole.Value, field.Name), fieldType);
    }

    private Worked ElementValue(RustIndex element)
    {
        var span = element.Span;

        if (element.Key is RustRange range)
        {
            var parts = InOrder([() => Value(element.Target, null), .. new[] { range.Low, range.High }.OfType<RustExpr>().Select(end => (Func<Worked>)(() => Value(end, Size)))]);
            var from = range.Low is null ? null : parts[1].Value;
            var to = range.High is null ? null : parts[^1].Value;
            if (to is not null && range.HoldsItsEnd) to = new Binary(range.High!.Span, BinaryOperator.Add, to, new Literal(range.High.Span, LiteralKind.Integer, 1L));
            var sliced = RustDeclared.IsText(parts[0].Type) ? Named("str") : parts[0].Type is { Arguments: [var item, ..] } list && RustDeclared.IsList(list) ? Named("slice", item) : null;
            return sliced is null ? Unknown(span, "part of it", parts.Select(part => part.Value).ToArray()) : new Worked(new Slice(span, parts[0].Value, from, to, null), sliced);
        }

        var worked = InOrder([() => Value(element.Target, null), () => Value(element.Key, null)]);
        var (target, key) = (worked[0], worked[1]);
        if (RustDeclared.IsList(target.Type)) return new Worked(new ElementAccess(span, target.Value, key.Value), ItemOf(target.Type));

        // What [] gives of any other type - a map, a type of the program's own - is for that type to say.
        var held = RustDeclared.IsMap(target.Type) ? Plain(target.Type!.Arguments.ElementAtOrDefault(1)) : null;
        return new Worked(AsWritten(Opaque.Of(span, "looked up", target.Value, key.Value), span), held);
    }

    /// <summary>value?: what an Option or a Result holds, or the function left with the None or the error.</summary>
    private Worked TryValue(RustTry attempt)
    {
        var span = attempt.Span;
        var worked = Value(attempt.Value, null);

        if (IsOption(worked.Type))
        {
            var option = Readable(worked, attempt.Value.Span);
            _out.Add(new If(span, IrText.Keeping(IsNothing(option.Value, span, true), $"{Written(attempt.Value.Span)}.is_none()"), [new Return(span, new Literal(span, LiteralKind.Null, null))], []));
            var inside = Inside(option, span);
            return new Worked(inside.Value, inside.Type);
        }

        var tried = Held(worked.Value, attempt.Value.Span);
        _out.Add(new If(span, IrText.Keeping(Opaque.Of(span, "whether it failed", tried), $"{Written(attempt.Value.Span)}.is_err()"), [new Return(span, Opaque.Of(span, "Err", tried))], []));
        var held = worked.Type is { Name: "Result" or "Option", Arguments: [var gives, ..] } ? Plain(gives) : null;
        return new Worked(AsWritten(Opaque.Of(span, "what Ok holds", tried), span), held);
    }

    private Worked ListValue(SourceSpan span, RustList list, string kind, RustType? expected)
    {
        var item = ItemOf(expected);
        var items = InOrder([.. list.Items.Select(each => (Func<Worked>)(() => Value(each, item)))]);
        var type = items.Select(each => each.Type).FirstOrDefault(each => each is not null);
        return new Worked(new CollectionLiteral(span, CollectionKind.List, items.Select(each => each.Value).ToList()), Named(kind, item ?? type ?? Named("_")));
    }

    private Worked RepeatedValue(SourceSpan span, RustRepeated repeated, string kind, RustType? expected)
    {
        var item = ItemOf(expected);
        var parts = InOrder([() => Value(repeated.Value, item), () => Value(repeated.Count, Size)]);
        return new Worked(new NewObject(span, IrType.Named("array"), [new Argument(null, parts[1].Value)]), Named(kind, item ?? parts[0].Type ?? Named("_")));
    }

    private Worked MadeValue(RustMade made)
    {
        var name = made.Path[^1] == "Self" ? _context.Self ?? "Self" : made.Path[^1];
        var owner = made.Path.Count == 1 || declared.IsModule(made.Path[^2]) ? name : made.Path[^2] == "Self" ? _context.Self ?? "Self" : made.Path[^2];
        var fields = InOrder([.. made.Fields.Select(field => (Func<Worked>)(() => Value(field.Value, Plain(declared.Struct(owner)?.Fields.FirstOrDefault(each => each.Name == field.Name)?.Type)))),
            .. made.Rest is { } rest ? [() => Value(rest, null)] : (Func<Worked>[])[]]);
        var arguments = fields.Select((value, i) => new Argument(i < made.Fields.Count ? made.Fields[i].Name : null, value.Value)).ToList();
        return new Worked(new NewObject(made.Span, IrType.Named(owner), arguments), declared.DeclaresType(owner) ? Named(owner) : null);
    }

    /// <summary>
    /// A closure is a function of its own, written inside this one. What it changes of this one's variables can change
    /// whenever it is called, so those are taken as not known from here on.
    /// </summary>
    private Worked ClosureValue(RustClosure closure)
    {
        var name = $"closure at line {closure.Span.Line}";
        for (var again = 2; !_closures.Add(name); again++) name = $"closure at line {closure.Span.Line} ({again})";

        foreach (var part in RustWalk.Within(closure.Body))
        {
            var changed = part switch
            {
                RustAssign assign => RootOf(assign.Target),
                RustMethodCall call when !OnlyLook.Contains(call.Method) => RootOf(call.Target),
                RustUnary { Sign: RustSign.BorrowToChange, Operand: var lent } => RootOf(lent),
                RustMacro { Arguments: null, NamesWithin: var names } => names.Select(each => each.Last).FirstOrDefault(each => Lookup(each) is { Mutable: true }),
                _ => null,
            };
            if (changed is not null && Lookup(changed) is { Mutable: true } variable) Hold(variable.Ir);
        }

        var (context, output) = (_context, _out);
        _context = new Context { Name = name, Around = context, Self = context.Self, TypeParameters = context.TypeParameters };
        _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
        _out = [];
        var parameters = closure.Parameters.Select(parameter => Parameter((parameter.Pattern, parameter.Type ?? new RustType(parameter.Pattern.Span, "_", [])))).ToList();
        Into(closure.Body, ToTheCaller);

        var read = new IrFunction(closure.Span, name, null, parameters, IrType.Unknown, _out) { EnclosedBy = context.Name, AddressTaken = [.. _context.Held] };
        (_context, _out) = (context, output);
        _scopes.RemoveAt(_scopes.Count - 1);

        var own = IrWalk.LocalNames(read, assigningDeclares: false);
        _functions.Add(read with
        {
            OuterNames = IrWalk.Statements(read.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names).Where(each => each != "this" && !own.Contains(each)).Distinct(StringComparer.Ordinal).ToList(),
        });
        return new Worked(AsWritten(Opaque.Of(closure.Span, "lambda expression"), closure.Span), null);
    }

    // ---- Storing ----

    private void Assign(RustAssign assign)
    {
        var span = assign.Span;

        if (assign.Target is RustPath { Words: ["_"] })
        {
            Into(assign.Value, Dropped);
            return;
        }

        if (assign.Target is RustTuple { Items: var places } && assign.Operator is null)
        {
            // (a, b) = (b, a): every value is worked out before any is stored.
            var values = assign.Value is RustTuple { Items: var given } && given.Count == places.Count
                ? InOrder([.. given.Select(each => (Func<Worked>)(() => Value(each, null)))]).Select(each => each.Value).ToList()
                : null;
            var whole = values is null ? Value(assign.Value, null).Value : new CollectionLiteral(assign.Value.Span, CollectionKind.Tuple, values);
            _out.Add(new Assign(span, new CollectionLiteral(assign.Target.Span, CollectionKind.Tuple, places.Select(place => place is RustPath { Words: ["_"] } ? new Name(place.Span, "_") : Value(place, null).Value).ToList()), whole));
            return;
        }

        Worked target = default;
        var before = Collected(() => target = Value(assign.Target, null));
        if (assign.Operator is null && IsBlockLike(assign.Value) && target.Value is Name { Identifier: var stored } && before.Count == 0)
        {
            Into(assign.Value, new Kept(stored, target.Type));
            ThroughAReference(assign);
            return;
        }

        var value = Value(assign.Value, target.Type);
        _out.AddRange(before);

        if (target.Value is not (Name or Member or ElementAccess))
        {
            _out.Add(new Evaluate(span, Opaque.Of(span, "stored somewhere", target.Value, value.Value)));
            return;
        }

        if (assign.Operator is { } sign)
        {
            var op = OperatorOf(sign)!.Value;
            var type = target.Type ?? value.Type;
            if (IsOther(type) && !(op == BinaryOperator.Add && RustDeclared.IsText(type)))
                _out.Add(new Assign(span, target.Value, AsWritten(Opaque.Of(span, "worked out", target.Value, value.Value), span)));
            else
                _out.Add(new Assign(span, target.Value, value.Value, op) { HasToFit = HasToFit(op, type) });
        }
        else
        {
            _out.Add(new Assign(span, target.Value, OwnItems(value)));
        }

        ThroughAReference(assign);
    }

    /// <summary>
    /// *place = 5 changes what a reference refers to. Where that is a parameter it is the caller's; a reference made here is to a
    /// variable already taken as changing at any time, or to a field, and so nothing is known of the fields after it.
    /// </summary>
    private void ThroughAReference(RustAssign assign)
    {
        if (assign.Target is not RustUnary { Sign: RustSign.Follow } place) return;

        // *mark = 0 is read elsewhere, as the item mark refers to: nothing after it need read mark for it to count.
        HoldRootOf(place);
        if (OwnFields is { Count: > 0 } fields) _out.Add(new OpaqueStmt(assign.Span, "a change through a reference", fields, []));
    }

    // ---- Macros ----

    /// <summary>What a macro gives, or null for one that only does something, which is added to the steps.</summary>
    private Worked? Macro(RustMacro macro)
    {
        var span = macro.Span;

        if (macro.Arguments is not { } arguments)
        {
            // A macro of the program's own, or of a library's, can do anything with the names it is given.
            var names = macro.NamesWithin.Where(name => Lookup(name.Last) is not null).ToList();
            var parts = names.Select(name => (Expr)new Name(name.Span, Lookup(name.Last)!.Ir)).ToArray();
            var changed = names.Select(name => Lookup(name.Last)!).Where(variable => variable.Mutable).Select(variable => variable.Ir).Distinct(StringComparer.Ordinal).ToList();
            if (changed.Count > 0 || OwnFields.Count > 0) _out.Add(new OpaqueStmt(span, "a macro", [.. changed, .. OwnFields], parts));
            return new Worked(AsWritten(new Opaque(span, "a macro", parts), span), null);
        }

        switch (macro.Name)
        {
            case "panic" or "unreachable" or "todo" or "unimplemented":
                var given = InOrder([.. arguments.Select(each => (Func<Worked>)(() => Value(each, null)))]).Select(each => new Argument(null, each.Value)).ToList();
                _out.Add(new Throw(span, new NewObject(span, IrType.Named(RustForms.Panic), given)));
                return null;

            case "assert" or "debug_assert" when arguments.Count > 0:
                var held = Value(arguments[0], Truth).Value;
                _out.Add(new AssertThat(span, AsWritten(held, arguments[0].Span), Message(arguments, 1)));
                return null;

            case "assert_eq" or "assert_ne" or "debug_assert_eq" or "debug_assert_ne" when arguments.Count > 1:
                var sides = InOrder([() => Value(arguments[0], null), () => Value(arguments[1], null)]);
                var same = macro.Name.EndsWith("eq", StringComparison.Ordinal);
                var asked = IsOther(sides[0].Type) && !RustDeclared.IsText(sides[0].Type) && sides[0].Type is not { Name: "bool" or "char" }
                    ? (Expr)Opaque.Of(span, "compared", sides[0].Value, sides[1].Value)
                    : new Binary(span, same ? BinaryOperator.Equal : BinaryOperator.NotEqual, sides[0].Value, sides[1].Value);
                _out.Add(new AssertThat(span, IrText.Keeping(asked, $"{Written(arguments[0].Span)} {(same ? "==" : "!=")} {Written(arguments[1].Span)}"), Message(arguments, 2)));
                return null;

            case "vec":
                return arguments[0] is RustRepeated repeated ? RepeatedValue(span, repeated, "Vec", null) : ListValue(span, (RustList)arguments[0], "Vec", null);

            case "matches":
                var subject = SubjectOf(arguments[0], null);
                var fits = Test(macro.Pattern!, subject);
                if (macro.Guard is not null) return new Worked(AsWritten(Opaque.Of(span, "whether it fits", subject.Value), span), Truth);
                return new Worked(fits is null ? new Literal(span, LiteralKind.Boolean, true) : Told(fits, span, Written(span)), Truth);

            case "dbg" when arguments is [var shown]:
                return Value(shown, null);

            case "format" or "concat" or "stringify" or "env" or "include_str" or "file" or "module_path":
                return new Worked(AsWritten(new Opaque(span, "formatted text", Shown(arguments)), span), Words);

            case "println" or "print" or "eprintln" or "eprint":
                _out.Add(new Evaluate(span, AsWritten(new Opaque(span, "shown", Shown(arguments)), span)));
                return null;

            default:
                return new Worked(AsWritten(new Opaque(span, macro.Name, Shown(arguments)), span), null);
        }
    }

    private Expr? Message(IReadOnlyList<RustExpr> arguments, int from) =>
        arguments.Count <= from ? null : new Opaque(arguments[from].Span, "formatted text", Shown(arguments.Skip(from).ToList()));

    /// <summary>What a text with places in it shows: the arguments after it, and the variables it names itself, as in "{total}".</summary>
    private List<Expr> Shown(IReadOnlyList<RustExpr> arguments)
    {
        var shown = InOrder([.. arguments.Select(each => (Func<Worked>)(() => Value(each, null)))]).Select(each => each.Value).ToList();
        foreach (var text in arguments.OfType<RustLiteral>().Where(each => each.Kind == LiteralKind.Text))
            foreach (var named in RustWalk.NamesInText((string)text.Value!))
                if (Lookup(named) is { } variable) shown.Add(new Name(text.Span, variable.Ir));
        return shown;
    }
}
