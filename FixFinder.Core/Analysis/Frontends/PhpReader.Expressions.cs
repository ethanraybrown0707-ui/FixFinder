using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class PhpReader
{
    /// <summary>More of the program's own words than this is no longer read as one thing, so a longer piece is shown in the IR's words.</summary>
    private const int LongestShown = 120;

    /// <summary>An expression that a message shows as the program writes it.</summary>
    private Expr Shown(Expr expression, SourceSpan span)
    {
        if (expression is Literal { Kind: not LiteralKind.Null } || expression is Name { Identifier: var name } && !MadeNames.IsMade(name)) return expression;
        return _lines.Of(span) switch
        {
            { Length: > 0 and <= LongestShown } written => IrText.Keeping(expression, written),
            { Length: > LongestShown } when expression is Call { Callee: var called } => IrText.Keeping(expression, $"{IrText.AsWritten(called)}(...)"),
            _ => expression,
        };
    }

    private Expr Value(PhpExpr expression) => Shown(ValueOf(expression), expression.Span);

    private Expr ValueOf(PhpExpr expression)
    {
        var span = expression.Span;
        switch (expression)
        {
            // A letter past ASCII is two bytes or more to strlen, so such a text's length is not said.
            case PhpLiteral { Kind: LiteralKind.Text, Value: string words } when !words.All(char.IsAscii):
                return Opaque.Of(span, "formatted text");

            case PhpLiteral literal:
                return new Literal(span, literal.Kind, literal.Kind == LiteralKind.Null ? NothingKind.Null : literal.Value);

            case PhpTemplate { RunsIt: true } command:
                return new Call(span, new Name(span, "\\shell_exec"), [new Argument(null, new Opaque(span, "formatted text", PartsOf(command)))]);

            case PhpTemplate template:
                return new Opaque(span, "formatted text", PartsOf(template));

            case PhpVariable { Name: "this" }:
                return new Name(span, "this");

            case PhpVariable { Name: var variable }:
                if (EveryPlacesOwn.Contains(variable)) Share(["$" + variable]);
                return new Name(span, "$" + variable);

            case PhpVariableVariable variable:
                _code.AnyVariable = true;
                return Opaque.Of(span, "a variable named as the program runs", Value(variable.Name));

            case PhpName constant:
                return Constant(constant);

            // @$row['name'] says that what is missing is no mistake.
            case PhpUnary { Sign: "@", Operand: var quietened }:
                return Quietly(quietened);

            case PhpUnary { Sign: "-", Operand: PhpLiteral { Value: long whole } }:
                return new Literal(span, LiteralKind.Integer, -whole);

            case PhpUnary { Sign: "-", Operand: PhpLiteral { Value: double real } }:
                return new Literal(span, LiteralKind.Real, -real);

            case PhpUnary unary:
                return new Unary(span, unary.Sign switch { "!" => UnaryOperator.Not, "-" => UnaryOperator.Negate, "+" => UnaryOperator.Plus, _ => UnaryOperator.BitNot }, Value(unary.Operand));

            case PhpBinary binary:
                return BinaryValue(binary);

            case PhpStep step:
                var counted = Place(step.Target);
                return new AssignValue(span, counted, new Binary(span, step.Up ? BinaryOperator.Add : BinaryOperator.Subtract, counted, new Literal(span, LiteralKind.Integer, 1L)), step.GivesOldValue);

            case PhpAssign assign:
                return AssignedValue(assign);

            case PhpCast { Type: "int" or "float" or "string" or "bool" } cast:
                return new Cast(span, Kind(cast.Type), Value(cast.Value));

            case PhpCast { Type: "array" } cast:
                return Opaque.Of(span, "a list made of a value", Value(cast.Value));

            case PhpCast cast:
                return Opaque.Of(span, cast.Type == "object" ? PhpForms.Clone : "a value made another", Value(cast.Value));

            case PhpConditional { WhenTrue: null } shorter:
                var tested = Twice(Value(shorter.Test), shorter.Test.Span);
                return new Conditional(span, tested.First, tested.Again, Value(shorter.WhenFalse));

            case PhpConditional choice:
                return new Conditional(span, Value(choice.Test), Value(choice.WhenTrue), Value(choice.WhenFalse));

            case PhpInstanceOf test:
                return test.Type is PhpName { Last: var type }
                    ? Opaque.Of(span, "instanceof", Value(test.Value)) with { AsksFor = type }
                    : Opaque.Of(span, "instanceof", Value(test.Value), Value(test.Type));

            case PhpIndex or PhpProperty or PhpMethodCall:
                return Chain(expression);

            case PhpStaticProperty property:
                return property.Name is { } kept
                    ? new Member(span, TypeOfClass(property.Type), "$" + kept)
                    : Opaque.Of(span, "a property named as the program runs", Value(property.Worked!));

            case PhpClassConstant constant:
                return ClassConstant(constant);

            case PhpCall or PhpStaticCall { Arguments: null }:
                return expression is PhpCall { Arguments: not null } run ? CallValue(run) : Opaque.Of(span, "function");

            case PhpStaticCall call:
                return new Call(span, call.Name is { } method ? CalledOnType(call.Type, new Member(span, TypeOfClass(call.Type), declared.MethodName(method)), method) : Value(call.Worked!), Given(call.Arguments!, place => MethodMayChange(call.Name, place)));

            case PhpNew created:
                return New(created);

            case PhpArray array:
                return ArrayValue(array);

            case PhpClosure closure:
                return Closure(closure);

            case PhpMatch match:
                return MatchValue(match);

            case PhpIsSet isSet:
                return isSet.Values.Select(each => IsNothing(Quietly(each), each.Span, holds: false)).Aggregate((one, more) => new Binary(span, BinaryOperator.And, one, more));

            case PhpIsEmpty isEmpty:
                return new Unary(span, UnaryOperator.Not, Quietly(isEmpty.Value));

            case PhpThrow thrown:
                return Opaque.Of(span, PhpForms.Thrown, Value(thrown.Value));

            case PhpExit exit:
                return new Opaque(span, PhpForms.Ending, exit.Value is { } said ? [Value(said)] : []);

            case PhpPrint print:
                return Opaque.Of(span, "what is printed", Value(print.Value));

            case PhpClone clone:
                return Opaque.Of(span, PhpForms.Clone, Value(clone.Value));

            // The file runs where it is read in, with every variable here in its reach.
            case PhpInclude include:
                _code.AnyVariable = true;
                return new Call(span, new Name(span, "include"), [new Argument(null, Value(include.File))]);

            case PhpYield yielded:
                _code.Yields = true;
                return new Opaque(span, "yield", new[] { yielded.Key, yielded.Value }.OfType<PhpExpr>().Select(Value).ToList());

            default:
                return new Opaque(span, "something not followed", PhpWalk.Children(expression).Select(Value).ToList());
        }
    }

    /// <summary>The variables every place in a program has, which PHP itself fills in.</summary>
    private static readonly HashSet<string> EveryPlacesOwn = new(StringComparer.Ordinal)
    {
        "GLOBALS", "_SERVER", "_GET", "_POST", "_FILES", "_COOKIE", "_SESSION", "_REQUEST", "_ENV", "argv", "argc", "http_response_header",
    };

    private List<Expr> PartsOf(PhpTemplate template) => template.Parts.Select(Value).ToList();

    /// <summary>The IR's name for one of PHP's own kinds, as a cast writes it.</summary>
    private static IrType Kind(string written) => written switch
    {
        "int" => IrType.Named("long"),
        "float" => IrType.Named("double"),
        "string" => IrType.Text,
        _ => IrType.Boolean,
    };

    // ---- Constants ----

    private Expr Constant(PhpName constant)
    {
        var span = constant.Span;
        return constant.Last switch
        {
            "PHP_INT_MAX" => new Literal(span, LiteralKind.Integer, long.MaxValue),
            "PHP_INT_MIN" => new Literal(span, LiteralKind.Integer, long.MinValue),
            _ when declared.Constant(constant.Last) is { } written => new Literal(span, written.Kind, written.Value),
            _ => Opaque.Of(span, PhpForms.Constant) with { Constant = constant.Last },
        };
    }

    private Expr ClassConstant(PhpClassConstant constant)
    {
        var span = constant.Span;
        if (constant.Name is null) return Opaque.Of(span, PhpForms.Constant, Value(constant.Worked!));

        // static::LIMIT is the constant of whichever class the object is of, which may have one of its own.
        if (constant.Type is PhpName { Name: var name } && !PhpDeclared.Same(name, "static") && ClassNamed(name) is { } type && declared.Class(type) is { } found &&
            declared.ClassConstant(found, constant.Name) is { } written)
            return new Literal(span, written.Kind, written.Value);
        return Opaque.Of(span, PhpForms.Constant) with { Constant = constant.Type is PhpName { Last: var owner } ? $"{owner}::{constant.Name}" : null };
    }

    /// <summary>The class a name stands for in the code being read: self is the one it is written in. Null for parent and static, which are not told here.</summary>
    private string? ClassNamed(string name) => name.ToLowerInvariant() switch
    {
        "self" => _code.Owner,
        "static" or "parent" => null,
        _ => TypeName(name),
    };

    private Expr TypeOfClass(PhpExpr type) => type switch
    {
        // static::find() runs this class's find unless a class made from it has one in its place, as $this->find() does.
        PhpName { Name: var name } when PhpDeclared.Same(name, "static") => new Name(type.Span, "this"),

        // A trait's own code runs as each class's that uses it, which may have another of its own in a method's place.
        PhpName { Name: var name } when PhpDeclared.Same(name, "self") => new Name(type.Span, _code.InATrait ? "this" : "self"),
        PhpName { Name: var name } when PhpDeclared.Same(name, "parent") => new Name(type.Span, "parent"),
        PhpName { Name: var name } => new Name(type.Span, TypeName(name)),
        _ => Value(type),
    };

    // ---- Signs ----

    private Expr BinaryValue(PhpBinary binary)
    {
        var span = binary.Span;
        switch (binary.Sign)
        {
            case ".":
                return Opaque.Of(span, "formatted text", Value(binary.Left), Value(binary.Right));

            case "??":
                var kept = Twice(Quietly(binary.Left), binary.Left.Span);
                return new Conditional(span, new Binary(span, BinaryOperator.NotEqual, kept.First, Nothing(span)) { Strict = true }, kept.Again, Value(binary.Right));

            case "<=>":
                return Opaque.Of(span, "which of two is the greater", Value(binary.Left), Value(binary.Right));

            case "xor":
                return Opaque.Of(span, "one of two and not both", Value(binary.Left), Value(binary.Right));

            case "|>":
                return new Call(span, Value(binary.Right), [new Argument(null, Value(binary.Left))]);
        }

        if (OperatorOf(binary.Sign) is not { } op) return Opaque.Of(span, "worked out", Value(binary.Left), Value(binary.Right));
        return new Binary(span, op, Value(binary.Left), Value(binary.Right)) { Strict = binary.Sign is "===" or "!==" };
    }

    private static BinaryOperator? OperatorOf(string sign) => sign switch
    {
        "+" => BinaryOperator.Add,
        "-" => BinaryOperator.Subtract,
        "*" => BinaryOperator.Multiply,
        "/" => BinaryOperator.Divide,
        "%" => BinaryOperator.Modulo,
        "**" => BinaryOperator.Power,
        "&" => BinaryOperator.BitAnd,
        "|" => BinaryOperator.BitOr,
        "^" => BinaryOperator.BitXor,
        "<<" => BinaryOperator.ShiftLeft,
        ">>" => BinaryOperator.ShiftRight,
        "==" or "===" => BinaryOperator.Equal,
        "!=" or "<>" or "!==" => BinaryOperator.NotEqual,
        "<" => BinaryOperator.Less,
        "<=" => BinaryOperator.LessOrEqual,
        ">" => BinaryOperator.Greater,
        ">=" => BinaryOperator.GreaterOrEqual,
        "&&" or "and" => BinaryOperator.And,
        "||" or "or" => BinaryOperator.Or,
        _ => null,
    };

    private static Literal Nothing(SourceSpan span) => new(span, LiteralKind.Null, NothingKind.Null);

    /// <summary>Whether a value is null: <c>$user === null</c>, which is what isset and ?? ask.</summary>
    private Expr IsNothing(Expr value, SourceSpan span, bool holds) =>
        new Binary(span, holds ? BinaryOperator.Equal : BinaryOperator.NotEqual, value, Nothing(span)) { Strict = true };

    /// <summary>A value read twice, once in a test and again for what it is: worked out once and held where working it out does something.</summary>
    private (Expr First, Expr Again) Twice(Expr value, SourceSpan span)
    {
        if (!IrWalk.Within(value).Any(part => part is Call or AssignValue or NewObject or Opaque { What: "yield" })) return (value, value);

        var held = new Name(span, MadeNames.For("value", _made++));
        return (Shown(new AssignValue(span, held, value), span), Shown(held, span));
    }

    private Expr AssignedValue(PhpAssign assign)
    {
        var span = assign.Span;
        if (assign.ByReference)
        {
            Share(new[] { RootOf(assign.Target), RootOf(assign.Value) }.OfType<string>().Where(name => name != "this"));
            return Opaque.Of(span, "a variable bound to another", Value(assign.Value));
        }

        if (assign.Target is PhpIndex { Key: null, Target: var grown })
        {
            var array = Place(grown);
            return Opaque.Of(span, "what was put in an array", new AssignValue(span, array, Shown(Opaque.Of(span, PhpForms.OneMore, array, Value(assign.Value)), span)));
        }

        if (assign.Target is PhpArray { Items: var parts } taken)
        {
            var value = Value(assign.Value);
            return parts.All(part => part is { Key: null, ByReference: false, Spread: false, Value: PhpVariable })
                ? new AssignValue(span, new CollectionLiteral(taken.Span, CollectionKind.Tuple, parts.Select(part => Value(part!.Value)).ToList()), value)
                : NamesGivenBy(taken).Aggregate(Opaque.Of(span, "an array taken apart", value), (all, name) => Opaque.Of(span, "an array taken apart", all, new AssignValue(span, new Name(span, name), Opaque.Of(span, "a part of it"))));
        }

        if (assign.Target is not (PhpVariable { Name: not "this" } or PhpIndex or PhpProperty { Name: not null } or PhpStaticProperty { Name: not null }))
        {
            if (assign.Target is PhpVariableVariable) _code.AnyVariable = true;
            return Opaque.Of(span, "a value kept somewhere worked out", Value(assign.Value));
        }

        var target = Place(assign.Target);
        var given = Value(assign.Value);
        return new AssignValue(span, target, assign.Sign switch
        {
            null => given,
            "." => Shown(Opaque.Of(span, "formatted text", target, given), span),
            "??" => new Conditional(span, IsNothing(target, span, holds: false), target, given),
            _ when OperatorOf(assign.Sign) is { } op => new Binary(span, op, target, given),
            _ => Opaque.Of(span, "worked out", target, given),
        });
    }

    // ---- What is reached through a value ----

    /// <summary>
    /// <c>$user?->address->street</c>: where $user is null the rest is not worked out and the whole is null, so each <c>?-></c>
    /// is a test around everything after it.
    /// </summary>
    private Expr Chain(PhpExpr expression)
    {
        var tests = new List<(Expr Asked, bool InPassing)>();
        var value = Reached(expression, tests);
        for (var i = tests.Count - 1; i >= 0; i--)
            value = new Conditional(expression.Span, new Binary(expression.Span, BinaryOperator.NotEqual, tests[i].Asked, Nothing(expression.Span)) { Strict = true, AskedInPassing = tests[i].InPassing }, value, Nothing(expression.Span));
        return value;
    }

    /// <summary>Whether what is being read says nothing of a part that is null: isset, empty, ?? and @ all let it be, so each step is read as <c>?-></c> is.</summary>
    private bool _quietly;

    private Expr Quietly(PhpExpr expression)
    {
        var before = _quietly;
        _quietly = true;
        var value = Value(expression);
        _quietly = before;
        return value;
    }

    private Expr Loudly(PhpExpr expression)
    {
        var before = _quietly;
        _quietly = false;
        var value = Value(expression);
        _quietly = before;
        return value;
    }

    private Expr Reached(PhpExpr expression, List<(Expr Asked, bool InPassing)> tests)
    {
        var span = expression.Span;
        switch (expression)
        {
            case PhpIndex { Key: { } key } index:
                var array = Safely(Through(index.Target, tests), index.Target.Span, onlyIfThere: false, tests);
                return Shown(new ElementAccess(span, array, Loudly(key)), span);

            case PhpIndex index:
                return Opaque.Of(span, "a place after the last", Through(index.Target, tests));

            case PhpProperty property:
                var holder = property.Target is PhpVariable { Name: "this" } ? Value(property.Target) : Safely(Through(property.Target, tests), property.Target.Span, property.OnlyIfThere, tests);
                return Shown(property.Name is { } name ? new Member(span, holder, PhpForms.PropertyName(name)) : Opaque.Of(span, "a property named as the program runs", holder, Loudly(property.Worked!)), span);

            case PhpMethodCall { Arguments: null } method:
                return Opaque.Of(span, "function", Through(method.Target, tests));

            case PhpMethodCall method:
                var receiver = Safely(Through(method.Target, tests), method.Target.Span, method.OnlyIfThere, tests, read: false);
                Expr callee = method.Name is { } called ? CalledOn(new Member(span, receiver, declared.MethodName(called)), $"{(method.OnlyIfThere ? "?->" : "->")}{called}") : Opaque.Of(span, "a method named as the program runs", receiver, Value(method.Worked!));
                return Shown(new Call(span, callee, Given(method.Arguments, place => MethodMayChange(method.Name, place))), span);

            default:
                return Value(expression);
        }
    }

    private static Expr CalledOnType(PhpExpr type, Member method, string called) => type is PhpName { Name: var written } ? IrText.Keeping(method, $"{written}::{called}") : method;

    /// <summary>The method a call names, shown as it is written: <c>$this->find</c>, <c>Locker::read</c>.</summary>
    private static Expr CalledOn(Member method, string written) => IrText.Keeping(method, IrText.AsWritten(method.Target) + written);

    private Expr Through(PhpExpr target, List<(Expr Asked, bool InPassing)> tests) => target is PhpIndex or PhpProperty or PhpMethodCall ? Reached(target, tests) : Value(target);

    /// <param name="onlyIfThere">Whether <c>?-></c> says the rest is read only where this is something.</param>
    /// <param name="read">Whether an item or a property is read of it, which isset, empty and ?? let be where it is null, and not a method called, which they do not.</param>
    private Expr Safely(Expr target, SourceSpan span, bool onlyIfThere, List<(Expr Asked, bool InPassing)> tests, bool read = true)
    {
        if (!onlyIfThere && !(read && _quietly)) return target;

        var (first, again) = Twice(target, span);
        tests.Add((first, !onlyIfThere));
        return again;
    }

    // ---- Calls ----

    /// <summary>Whether a function called by a name is PHP's own, and not one the program writes under it.</summary>
    private bool IsPhpsOwn(PhpName called) => declared.Functions(called.Last).Count == 0 && PhpFunctions.Named(called.Last) is not null;

    private bool MethodMayChange(string? method, int place) => method is null || declared.MethodMayChange(method, place);

    /// <summary>
    /// What a call is given. A variable the function takes by reference may hold anything once it has run, and is written as one the
    /// call sets.
    /// </summary>
    private List<Argument> Given(IReadOnlyList<PhpArgument> arguments, Func<int, bool> mayChange) => arguments.Select((argument, place) =>
    {
        var value = argument.Spread ? Opaque.Of(argument.Span, IrWalk.Unpacked, Loudly(argument.Value)) : Loudly(argument.Value);
        if (!argument.Spread && argument.Value is PhpVariable { Name: not "this" } or PhpIndex or PhpProperty or PhpStaticProperty && mayChange(place))
        {
            // $errors['name'] handed over may be given another value too, and so $errors other keys.
            var changed = argument.Value is PhpIndex && RootOf(argument.Value) is { } root && root.StartsWith('$') ? new Name(argument.Value.Span, root) : value;
            if (changed is Name or Member) value = new AssignValue(argument.Span, changed, Opaque.Of(argument.Span, PhpForms.SetByTheCall, value));
        }

        return new Argument(argument.Name is { } name ? "$" + name : null, value);
    }).ToList();

    private Expr CallValue(PhpCall call)
    {
        var span = call.Span;
        var given = call.Arguments!;
        if (call.Callee is not PhpName named)
            return new Call(span, Value(call.Callee), Given(given, _ => true));

        var name = named.Last;
        var own = declared.Functions(name);
        if (own.Count > 0) return new Call(span, new Name(named.Span, own.All(each => each.Name == own[0].Name) ? own[0].Name : name), Given(given, place => declared.MayChange(name, place)));

        name = name.ToLowerInvariant();
        if (given.All(argument => argument is { Spread: false, Name: null }) && Known(name, given, span) is { } known) return known;

        if (name is "extract" or "get_defined_vars" or "eval" or "compact" or "parse_str" && !(name == "compact" && given.All(argument => argument.Value is PhpLiteral { Value: string })))
            _code.AnyVariable = true;
        if (name is "func_get_args" or "func_get_arg") _code.AnyVariable = true;
        if (name == "compact") return new Opaque(span, "an array of variables", given.Select(argument => argument.Value).OfType<PhpLiteral>().Select(literal => (Expr)new Name(literal.Span, "$" + literal.Value)).ToList());

        // eval is no function, and leaves the variable whose text it runs as it is, unless that text changes it.
        if (name == "eval") return new Call(span, new Name(named.Span, name), given.Select(argument => new Argument(null, Loudly(argument.Value))).ToList());

        var changesFirst = given is [{ Value: var changed }, ..] ? AfterChange(name, changed, given, span) : null;
        var arguments = Given(given, place => declared.MayChange(name, place));
        if (changesFirst is not null && arguments[0].Value is AssignValue handed) arguments[0] = arguments[0] with { Value = handed with { Value = changesFirst } };
        return new Call(span, PhpsOwn(named, name), arguments);
    }

    /// <summary>
    /// The name a call to one of PHP's own functions has in the IR: <c>\strtoupper</c>, as PHP writes a name that is no namespace's,
    /// so that it is not taken for one of the program's. A function that is neither, written where it was not read, keeps its name.
    /// </summary>
    private static Expr PhpsOwn(PhpName called, string name) =>
        PhpFunctions.Named(name) is null ? new Name(called.Span, called.Last) : IrText.Keeping(new Name(called.Span, "\\" + name), called.Name);

    /// <summary>What a function of PHP's own leaves in the variable it is given first, for those whose work is followed.</summary>
    private Expr? AfterChange(string name, PhpExpr changed, IReadOnlyList<PhpArgument> given, SourceSpan span)
    {
        if (changed is not (PhpVariable { Name: not "this" } or PhpProperty { Name: not null, OnlyIfThere: false }) || given.Any(argument => argument.Spread || argument.Name is not null)) return null;

        Expr Array() => Place(changed);
        Expr More() => new Opaque(span, PhpForms.OneMore, [Array(), .. given.Skip(1).Select(argument => Value(argument.Value))]);
        return name.ToLowerInvariant() switch
        {
            "array_push" when given.Count > 1 => Shown(More(), span),
            "array_unshift" when given.Count > 1 => Shown(Opaque.Of(span, PhpForms.Reordered, More()), span),
            "array_pop" or "array_shift" => Shown(Opaque.Of(span, PhpForms.OneFewer, Array()), span),
            "sort" or "rsort" or "usort" or "uasort" or "uksort" or "asort" or "arsort" or "ksort" or "krsort" or "natsort" or "natcasesort" or "shuffle" =>
                Shown(new Opaque(span, PhpForms.Reordered, [Array(), .. given.Skip(1).Select(argument => Value(argument.Value))]), span),
            _ => null,
        };
    }

    /// <summary>The functions of PHP's own that are the same as something the IR has a form for.</summary>
    private Expr? Known(string name, IReadOnlyList<PhpArgument> given, SourceSpan span)
    {
        Expr Argument(int place) => Value(given[place].Value);

        switch (name, given.Count)
        {
            case ("count" or "sizeof", 1):
                return new Member(span, Argument(0), PhpForms.Size);
            case ("strlen", 1):
                return new Member(span, Argument(0), PhpForms.TextSize);
            case ("is_null", 1):
                return IsNothing(Argument(0), span, holds: true);

            // Exactly the division with what is after the point left off: intdiv(-7, 2) is -3, as (int) (-7 / 2) is.
            case ("intdiv", 2):
                return new Cast(span, Kind("int"), new Binary(span, BinaryOperator.Divide, Argument(0), Argument(1)));
            case ("intval", 1):
                return new Cast(span, Kind("int"), Argument(0));
            case ("floatval" or "doubleval", 1):
                return new Cast(span, Kind("float"), Argument(0));
            case ("strval", 1):
                return new Cast(span, Kind("string"), Argument(0));
            case ("boolval", 1):
                return new Cast(span, Kind("bool"), Argument(0));
            case ("range", 2):
                return Opaque.Of(span, PhpForms.Range, Argument(0), Argument(1));
            case ("is_int" or "is_integer" or "is_long" or "is_float" or "is_double" or "is_string" or "is_bool" or "is_array" or "is_object" or "is_numeric" or "is_callable" or "is_iterable"
                or "is_scalar" or "is_countable" or "is_resource", 1):
                return Opaque.Of(span, PhpForms.IsOfKind, Argument(0), new Literal(span, LiteralKind.Text, name[3..]));
            case ("readline", <= 1):
                return Opaque.Of(span, PhpForms.TypedText);
            case ("fgets", 1) when given[0].Value is PhpName { Last: "STDIN" }:
                return Opaque.Of(span, PhpForms.TypedText);
            default:
                return null;
        }
    }

    private Expr New(PhpNew created)
    {
        var span = created.Span;
        var name = created.Type is PhpName { Name: var written } ? ClassNamed(written) : null;
        if (created.Written is { } type)
        {
            name = $"class at line {span.Line}";
            Class(type, name);
        }

        var constructor = name is null ? null : declared.Class(name)?.Methods.FirstOrDefault(method => PhpDeclared.Same(method.Name, "__construct"));
        var given = Given(created.Arguments, place => constructor is null ? declared.MethodMayChange("__construct", place) : place < constructor.Parameters.Count && constructor.Parameters[place].ByReference);
        return name is not null ? new NewObject(span, IrType.Named(name), given) : new Opaque(span, PhpForms.Clone, [.. created.Type is PhpName ? Array.Empty<Expr>() : [Value(created.Type)], .. given.Select(each => each.Value)]);
    }

    /// <summary>An array written out. One with keys has as many items as it has keys that are not the same, so where a key is not written out it may have fewer.</summary>
    private Expr ArrayValue(PhpArray array)
    {
        var span = array.Span;
        var items = array.Items.OfType<PhpItem>().ToList();
        foreach (var bound in items.Where(item => item.ByReference))
            if (RootOf(bound.Value) is { } root) Share([root]);

        if (items.All(item => item is { Key: null, Spread: false })) return new CollectionLiteral(span, CollectionKind.Tuple, items.Select(item => Value(item.Value)).ToList());
        if (items.Any(item => item.Spread)) return new Opaque(span, "a list", items.SelectMany(PartsOf).ToList());

        var written = items.Select(item => item.Key as PhpLiteral).ToList();
        var different = written.All(key => key is { Value: string or long }) ? written.Select(key => AsKey(key!.Value!)).Distinct().Count() : (int?)null;
        return new Opaque(span, PhpForms.KeyedArray,
            [new Literal(span, LiteralKind.Integer, (long)(different ?? Math.Min(items.Count, 1))), new Literal(span, LiteralKind.Integer, (long)(different ?? items.Count)), .. items.SelectMany(PartsOf)]);

        IEnumerable<Expr> PartsOf(PhpItem item) => item.Key is { } key and not PhpLiteral ? [Value(key), Value(item.Value)] : [Value(item.Value)];

        // ['1' => 'a', 1 => 'b'] has one item: a text that is a whole number is the same key as the number.
        static string AsKey(object key) => key.ToString()!;
    }

    private Expr Closure(PhpClosure closure)
    {
        var name = $"function at line {closure.Span.Line}, column {closure.Span.Column + 1}";
        var own = closure.Function.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);

        // fn ($x) => $x * $rate has a copy of every variable it names; function () use ($rate) of those it says.
        var uses = closure.IsArrow
            ? VariablesOf(closure.Function.Body ?? []).Where(used => !own.Contains(used) && used != "this").Distinct(StringComparer.Ordinal).Select(used => (Name: used, ByReference: false)).ToList()
            : closure.Uses;
        Share(uses.Where(use => use.ByReference).Select(use => "$" + use.Name));

        _functions.Add(Function(closure.Function with { Name = name }, _code.Owner is null || closure.IsStatic ? null : _code.Owner, _enclosing, uses));
        return new Opaque(closure.Span, "function", uses.Where(use => !use.ByReference).Select(use => (Expr)new Name(closure.Span, "$" + use.Name)).ToList());
    }

    private static IEnumerable<string> VariablesOf(IReadOnlyList<PhpStatement> statements) =>
        PhpWalk.Statements(statements).SelectMany(PhpWalk.Expressions).SelectMany(PhpWalk.Within).SelectMany(expression => expression switch
        {
            PhpVariable variable => [variable.Name],
            PhpClosure { IsArrow: false } inner => inner.Uses.Select(use => use.Name),
            PhpClosure inner => VariablesOf(inner.Function.Body ?? []).Except(inner.Function.Parameters.Select(parameter => parameter.Name)),
            _ => Enumerable.Empty<string>(),
        });

    // ---- match ----

    /// <summary>A match's arms in the order they are tried: default last, wherever it is written.</summary>
    private static List<PhpMatchArm> ArmsOf(PhpMatch match) => [.. match.Arms.Where(arm => arm.Values is not null), .. match.Arms.Where(arm => arm.Values is null)];

    /// <summary>Whether an arm is the one taken: match compares with ===, and match(true) takes the first that is true.</summary>
    private Expr ArmTest(PhpExpr subject, Expr held, PhpMatchArm arm) => arm.Values!
        .Select(value => subject is PhpLiteral { Value: true } ? Value(value) : Shown(new Binary(value.Span, BinaryOperator.Equal, held, Value(value)) { Strict = true }, value.Span))
        .Aggregate((one, more) => new Binary(arm.Span, BinaryOperator.Or, one, more));

    private Expr MatchValue(PhpMatch match)
    {
        var (first, again) = Twice(Value(match.Subject), match.Subject.Span);
        var arms = ArmsOf(match);
        Expr value = Opaque.Of(match.Span, PhpForms.NoArm);
        for (var at = arms.Count - 1; at >= 0; at--)
            value = arms[at].Values is null ? Value(arms[at].Gives) : new Conditional(match.Span, ArmTest(match.Subject, at == 0 ? first : again, arms[at]), Value(arms[at].Gives), value);
        return value;
    }

    /// <summary>A match that is a statement of its own, whose arms are there for what they do.</summary>
    private Stmt MatchDone(PhpMatch match, IReadOnlyList<PhpMatchArm> arms, int at, Expr held)
    {
        if (at == arms.Count) return new Evaluate(match.Span, Opaque.Of(match.Span, PhpForms.NoArm));

        var body = new List<Stmt>();
        Do(arms[at].Gives, arms[at].Gives.Span, body);
        return new If(arms[at].Span, arms[at].Values is null ? new Literal(arms[at].Span, LiteralKind.Boolean, true) : ArmTest(match.Subject, held, arms[at]), body,
            arms[at].Values is null ? [] : [MatchDone(match, arms, at + 1, held)]) { TestsACase = true };
    }
}
