using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class SwiftReader
{
    // ---- Closures ----

    private string NameOfTheClosure(SourceSpan span)
    {
        var name = $"closure at line {span.Line}";
        for (var again = 2; !_closures.Add(name); again++) name = $"closure at line {span.Line} ({again})";
        return name;
    }

    /// <summary>The names a closure's values go by: the ones it writes before in, or $0, $1 and on where it writes none.</summary>
    private static IReadOnlyList<SwiftParameter> Named(SwiftClosure closure, IReadOnlyList<SwiftType> given)
    {
        if (closure.NamesParameters) return [.. closure.Parameters.Select((parameter, at) => parameter.Type is null && at < given.Count ? parameter with { Type = given[at] } : parameter)];

        var used = SwiftWalk.Within(closure.Body, node => node is not SwiftClosure { NamesParameters: false }).OfType<SwiftName>().Where(name => name.Name is ['$', >= '0' and <= '9', ..])
            .Select(name => int.TryParse(name.Name[1..], out var at) ? at + 1 : 0).DefaultIfEmpty(0).Max();
        return [.. Enumerable.Range(0, Math.Max(used, given.Count)).Select(at => new SwiftParameter(closure.Span, null, $"${at}", given.ElementAtOrDefault(at), null, false))];
    }

    private Worked ClosureValue(SwiftClosure closure, IReadOnlyList<SwiftType> given)
    {
        HoldWhatIsChangedIn(closure.Body);
        foreach (var capture in closure.Captures.Where(capture => capture.Value is not null)) Value(capture.Value!, null);
        ReadInside(Named(closure, given), closure.Body, NameOfTheClosure(closure.Span), closure.Span, closure.Gives, closure.Captures, closure.Body.Statements.Count == 1);
        return Unknown(closure.Span, "lambda expression");
    }

    /// <summary>A closure, or a function written inside another: it can see and change the variables of the function it is in.</summary>
    private void ReadInside(IReadOnlyList<SwiftParameter> given, SwiftBlock body, string name, SourceSpan span, SwiftType? gives, IReadOnlyList<SwiftCapture> captures, bool givesItsValue)
    {
        var (context, output) = (_context, _out);
        _context = new Context { Name = name, Around = context, Self = context.Self, IsOfTheType = context.IsOfTheType, Gives = gives };
        _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
        _out = [];
        var parameters = given.Select(Parameter).ToList();

        // What a closure keeps weakly may be gone when it runs: self is then one that may be nil.
        foreach (var capture in captures)
        {
            var type = capture.Name == Itself && context.Self is { } self ? Named(self) : Lookup(capture.Name)?.Type;
            if (capture.How == "weak" || capture.Value is not null)
                _out.Add(new Declare(capture.Span, Declare(capture.Name, capture.How == "weak" ? OrNil(type) : type, false), capture.How == "weak" ? declared.Ir(OrNil(type)) : IrType.Unknown, Opaque.Of(capture.Span, "what a closure keeps")));
        }

        Within(body.Statements, givesItsValue ? ToTheCaller : Dropped);
        var read = new IrFunction(span, name, null, parameters, declared.Ir(gives), _out) { EnclosedBy = context.Name, AddressTaken = [.. _context.Held] };
        (_context, _out) = (context, output);
        _scopes.RemoveAt(_scopes.Count - 1);

        var own = IrWalk.LocalNames(read, assigningDeclares: false);
        _functions.Add(read with
        {
            OuterNames = [.. IrWalk.Statements(read.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names).Where(each => each != ItsOwn && !own.Contains(each)).Distinct(StringComparer.Ordinal)],
        });
    }

    /// <summary>The names of what a piece of code gives a value to or changes what is in, wherever it is declared.</summary>
    private static IEnumerable<string> ChangedIn(SwiftNode? code) => SwiftWalk.Within(code).SelectMany(part => part switch
    {
        SwiftBinary assign when SwiftSigns.Assigns(assign.Sign) => assign.Left is SwiftTuple several ? several.Items.Select(item => RootOf(item.Value)) : [RootOf(assign.Left)],
        SwiftPrefix { Sign: "&" } lent => [RootOf(lent.Operand)],
        SwiftCall { Callee: SwiftDot { Name: var method, Target: var target } } when ChangesWhatItIsAskedOf(method) => [RootOf(target)],
        _ => new string?[] { },
    }).OfType<string>();

    /// <summary>Notes every variable of the function around it that code kept for later gives a value or changes what is in.</summary>
    private void HoldWhatIsChangedIn(SwiftNode? body)
    {
        foreach (var changed in ChangedIn(body))
            if (Lookup(changed) is { } variable) Hold(variable.Ir);
    }

    private static bool ChangesWhatItIsAskedOf(string method) => method is
        "append" or "insert" or "remove" or "removeFirst" or "removeLast" or "removeAll" or "removeSubrange" or "removeValue" or "popLast" or "popFirst" or "sort" or "reverse" or "shuffle" or "swapAt" or
        "updateValue" or "merge" or "formUnion" or "formIntersection" or "formSymmetricDifference" or "subtract" or "update" or "toggle" or "negate" or "replaceSubrange" or "reserveCapacity" or "partition";

    private static string? RootOf(SwiftExpr place) => place switch
    {
        SwiftName name => name.Name,
        SwiftIndex element => RootOf(element.Target),
        SwiftDot dot => RootOf(dot.Target),
        SwiftForced forced => RootOf(forced.Operand),
        SwiftMaybe maybe => RootOf(maybe.Operand),
        SwiftPrefix { Sign: "&" } lent => RootOf(lent.Operand),
        SwiftTuple { Items: [{ Value: var only }] } => RootOf(only),
        _ => null,
    };

    // ---- What a call is handed ----

    /// <summary>What a call is handed, in the order it is written, and the variables it is lent to change: &amp;marks.</summary>
    private List<Argument> Arguments(IReadOnlyList<SwiftArgument> arguments, SwiftFunction? called, out List<string> lent, IReadOnlyList<SwiftType?>? types = null)
    {
        var places = called is null ? null : PlacesOf(arguments, called);
        var values = InOrder([.. arguments.Select((argument, at) => (Func<Worked>)(() =>
        {
            var parameter = places is not null && places[at] is >= 0 and var place ? called!.Parameters[place] : null;
            var wanted = parameter?.Type ?? types?.ElementAtOrDefault(at);
            return argument.Value is SwiftClosure closure && wanted is not { Name: SwiftType.Function } && _handed is { } handed ? ClosureValue(closure, handed) : Value(argument.Value, wanted);
        }))]);
        lent = [.. arguments.Where(argument => argument.Value is SwiftPrefix { Sign: "&" }).Select(argument => RootOf(argument.Value)).OfType<string>()
            .Select(root => Lookup(root)?.Ir ?? (declared.HasVariable(root) ? root : null)).OfType<string>()];

        _givenOneOfAnotherType = places is not null &&
            arguments.Where((_, at) => places[at] >= 0 && called!.Parameters[places[at]].Type is { MayBeAnything: false } takes && values[at].Type?.Name != takes.Name).Any();

        // Once a value that has a usual one is left out, what follows is told by the name it goes by in the function.
        var named = false;
        return [.. arguments.Select((argument, at) =>
        {
            if (places is null) return new Argument(null, GivenOn(values[at]));
            named |= places[at] != at;
            return new Argument(named && places[at] >= 0 ? called!.Parameters[places[at]].Name : null, GivenOn(values[at]));
        })];
    }

    /// <summary>Whether a value of the call last read is not seen to be of the type the function says it takes.</summary>
    private bool _givenOneOfAnotherType;

    /// <summary>What a closure a call is handed is given, where the function it is handed to is one of Swift's own.</summary>
    private IReadOnlyList<SwiftType>? _handed;

    /// <summary>Which of a function's parameters each value of a call goes to, by the labels; null where they do not fit.</summary>
    private static int[]? PlacesOf(IReadOnlyList<SwiftArgument> arguments, SwiftFunction function)
    {
        var places = new int[arguments.Count];
        var next = 0;
        for (var i = 0; i < arguments.Count; i++)
        {
            // One more for a parameter that takes many has no label.
            if (i > 0 && arguments[i].Label is null && !arguments[i].IsAfter && places[i - 1] is >= 0 and var before && function.Parameters[before].TakesMany && (next >= function.Parameters.Count || function.Parameters[next].Label is not null))
            {
                places[i] = before;
                continue;
            }

            while (next < function.Parameters.Count && !Fits(arguments[i], function.Parameters[next]))
            {
                if (function.Parameters[next] is { Usual: null, TakesMany: false }) return null;
                next++;
            }

            if (next == function.Parameters.Count) return null;
            places[i] = next++;
        }

        return function.Parameters.Skip(next).All(parameter => parameter.Usual is not null || parameter.TakesMany) ? places : null;

        static bool Fits(SwiftArgument argument, SwiftParameter parameter) =>
            argument.IsAfter && argument.Label is null ? parameter.Type is null or { Name: SwiftType.Function } || char.IsUpper(parameter.Type.Name.FirstOrDefault()) && parameter.Usual is null : argument.Label == parameter.Label;
    }

    /// <summary>The one function of several that a call's labels fit, or null where none does, or more than one.</summary>
    private static SwiftFunction? Fitting(IEnumerable<SwiftFunction> functions, IReadOnlyList<SwiftArgument> arguments) =>
        functions.Where(function => PlacesOf(arguments, function) is not null).Take(2).ToList() is [var only] ? only : null;

    /// <summary>What a call gives, and after it, nothing known of what it was lent to change.</summary>
    private Worked After(Expr call, SourceSpan span, SwiftType? type, IReadOnlyList<string> lent)
    {
        if (lent.Count == 0) return new Worked(call, type);

        call = AsWritten(call, span);
        Expr answer;
        if (type is { Name: "Void" })
        {
            _out.Add(new Evaluate(span, call));
            answer = Opaque.Of(span, "nothing given");
        }
        else answer = Held(call, span, type);

        _out.Add(new OpaqueStmt(span, "what the call was lent", [.. lent.Distinct(StringComparer.Ordinal)], []));
        return new Worked(answer, type);
    }

    private Worked NotFollowed(SourceSpan span, IReadOnlyList<SwiftArgument> arguments, params Expr[] parts)
    {
        var given = Arguments(arguments, null, out var lent);
        return After(Opaque.Of(span, "a call of a value", [.. parts, .. given.Select(argument => argument.Value)]), span, null, lent);
    }

    /// <summary>What a function of the program's own gives, with what stands for a type in it not known.</summary>
    private static SwiftType? GivenBy(SwiftFunction function) => GivesNothing(function.Gives) ? NoValue : function.Gives is { MayBeAnything: true } ? null : function.Gives;

    // ---- Calls ----

    private Worked CallValue(SwiftCall call, SwiftType? expected)
    {
        var span = call.Span;
        switch (call.Callee)
        {
            case SwiftName { Name: var name, Labels: null } named when TypeNamed(named) is not { } type:
                return CalledByName(name, call, expected);

            case SwiftImplicit implied when expected is not null:
                if (implied.Name == SwiftFunction.Maker) return MadeValue(NotNil(expected)!, call, expected);
                return Static(NotNil(expected)!, implied.Name, call);

            case SwiftDot { Name: SwiftFunction.Maker, Target: SwiftName { Name: Itself or "super" } }:
                return NotFollowed(span, call.Arguments);

            case SwiftDot { Name: SwiftFunction.Maker, Target: var made } when TypeNamed(made) is { } type:
                return MadeValue(type, call, expected);

            case SwiftDot { Labels: null, Target: var of, Name: var name } when TypeNamed(of) is { } type:
                return Static(type, name, call);

            case SwiftDot { Target: SwiftName { Name: "super" } }:
                return NotFollowed(span, call.Arguments);

            case SwiftDot { Labels: null } dot:
                return MethodValue(Value(dot.Target, null), dot, call, expected);

            case var callee when TypeNamed(callee) is { } type:
                return MadeValue(type, call, expected);

            default:
                return NotFollowed(span, call.Arguments, Value(call.Callee, null).Value);
        }
    }

    private Worked CalledByName(string name, SwiftCall call, SwiftType? expected)
    {
        var span = call.Span;
        if (name == SwiftFunction.Maker) return NotFollowed(span, call.Arguments);
        if (Lookup(name) is { } variable)
        {
            var given = Arguments(call.Arguments, null, out var lentHere);
            return variable.Type is { Name: SwiftType.Function, Optional: false }
                ? After(Opaque.Of(span, "a call of a value", [new Name(call.Callee.Span, variable.Ir), .. given.Select(argument => argument.Value)]), span, variable.Type.Arguments[^1] is var gives && GivesNothing(gives) ? NoValue : gives, lentHere)
                : After(new Call(span, new Name(call.Callee.Span, variable.Ir), given), span, null, lentHere);
        }

        // A type's own function comes before one of the same name outside it.
        foreach (var kind in declared.AndAbove(_context.Self))
        {
            var own = kind.Functions.Where(function => function.Name == name).ToList();
            if (own.Count > 0) return Called(kind, own, SelfValue(span), call);
            if (kind.Properties.ContainsKey(name)) return NotFollowed(span, call.Arguments);
        }

        if (declared.Functions(name) is { Count: > 0 } free)
        {
            if (Fitting(free, call.Arguments) is not { } one) return NotFollowed(span, call.Arguments);
            var given = Arguments(call.Arguments, one, out var lent);
            return After(new Call(span, new Name(call.Callee.Span, NameOf(one, null)), given), span, GivenBy(one), lent);
        }

        if (declared.HasVariable(name)) return NotFollowed(span, call.Arguments);

        // A function of the array this is of: append(5), in an extension of Array.
        if (_context.Self is { } self && declared.Own(self) is null && !_context.IsOfTheType && name is not ("print" or "min" or "max" or "abs"))
            return NotFollowed(span, call.Arguments);

        return Swifts(name, call, expected) ?? OfTheLibrary(name, call);
    }

    private Worked OfTheLibrary(string name, SwiftCall call)
    {
        var arguments = Arguments(call.Arguments, null, out var lent);
        return After(new Call(call.Span, new Name(call.Callee.Span, name), arguments), call.Span, null, lent);
    }

    /// <summary>A call of one of several functions of a type of the program's own, by the labels it is called with.</summary>
    private Worked Called(SwiftDeclared.Kind kind, IReadOnlyList<SwiftFunction> functions, Worked target, SwiftCall call)
    {
        var span = call.Span;
        if (Fitting(functions, call.Arguments) is not { } one || one.Body is null && kind.Made?.Kind != SwiftKind.Protocol) return NotFollowed(span, call.Arguments, target.Value);

        var arguments = Arguments(call.Arguments, one, out var lent);

        // A type from another file may have a function of the same name there, for another type: item(at: bucket.offset), in item(at: Bucket).
        if (kind.Made is null && _givenOneOfAnotherType) return After(Opaque.Of(span, "a call of a value", [target.Value, .. arguments.Select(argument => argument.Value)]), span, null, lent);

        var name = NameOf(one, kind.Name);
        if (kind.Made is null)
            return After(new Call(span, new Name(call.Callee.Span, name), SwiftDeclared.IsShared(one) ? arguments : [new Argument(null, target.Value), .. arguments]), span, GivenBy(one),
                one.Is("mutating") && target.Value is Name { Identifier: var changed } ? [.. lent, changed] : lent);
        return After(new Call(span, new Member(call.Callee.Span, target.Value, name), arguments), span, GivenBy(one), lent);
    }

    /// <summary>Shape.standard(), and Shape.circle(2), which is one of an enum's.</summary>
    private Worked Static(SwiftType type, string name, SwiftCall call)
    {
        var span = call.Span;
        foreach (var kind in declared.AndAbove(type.Name))
        {
            if (kind.Cases.Any(made => made.Name == name)) return ImpliedValue(name, call.Arguments, type, span, writtenOut: true) with { Type = type };
            var own = kind.Functions.Where(function => function.Name == name && SwiftDeclared.IsShared(function)).ToList();
            if (own.Count > 0) return Called(kind, own, new Worked(new Name(call.Callee.Span, kind.Name), null), call);
        }

        if (name == "random" && call.Arguments is [{ Label: "in", Value: SwiftBinary { Sign: "..." or "..<" } range }] && IsWhole(type) && Range(range) is { } numbers)
        {
            // One of the numbers of the range, whichever it is: as many as from the first to the one past the last.
            var past = numbers.HoldsItsEnd ? new Binary(range.Span, BinaryOperator.Add, numbers.To.Value, Number(range.Span, 1)) : numbers.To.Value;
            return new Worked(new Call(span, new Member(span, new Name(span, "random"), "nextInt"), [new Argument(null, numbers.From.Value), new Argument(null, past)]) { ReadsIn = ReadIn.Nothing }, type);
        }

        if (name == "random" && (IsReal(type) || IsWhole(type) || type.Name == "Bool")) return NotFollowed(span, call.Arguments) with { Type = type };
        return NotFollowed(span, call.Arguments);
    }

    // ---- Making a value ----

    private Worked MadeValue(SwiftType type, SwiftCall call, SwiftType? expected)
    {
        var span = call.Span;
        type = declared.Meant(type)!;
        if (declared.Own(type.Name) is { } own)
        {
            if (own.Made!.Kind is SwiftKind.Protocol or SwiftKind.Enum) return NotFollowed(span, call.Arguments) with { Type = call.Arguments is [{ Label: "rawValue" }] ? OrNil(type) : type };

            var makers = own.Functions.Where(function => function.Name == SwiftFunction.Maker).ToList();
            var made = makers.Count > 0 ? Fitting(makers, call.Arguments) : null;
            if (makers.Count == 0 && own.Made.Kind == SwiftKind.Struct)
                made = new SwiftFunction(own.Made.Span, SwiftFunction.Maker, own.Made.NameSpan, [.. Handed(own.Made).Select(property =>
                    new SwiftParameter(property.Span, property.Name, property.Name!, property.Type ?? own.Properties.GetValueOrDefault(property.Name!), property.Value ?? (property.Type is { Optional: true } ? new SwiftConstant(property.Span, LiteralKind.Null, null, "nil") : null), false))], null, null);
            var given = Arguments(call.Arguments, made is not null && PlacesOf(call.Arguments, made) is not null ? made : null, out var lent);

            // An init? may give nil, and what an init that does not fit does is not followed.
            if (makers.Any(maker => maker.MayGiveNil)) return After(Opaque.Of(span, "what may not be made", [.. given.Select(argument => argument.Value)]), span, OrNil(type), lent);
            return After(new NewObject(span, IrType.Named(type.Name), given), span, type, lent);
        }

        // An init the program adds to one of Swift's own types may be the one meant or not: Int(text) may give nil beside an added Int(octal).
        if (declared.Added(type.Name) is { } added && added.Functions.Any(function => function.Name == SwiftFunction.Maker && PlacesOf(call.Arguments, function) is not null))
            return NotFollowed(span, call.Arguments) with { Type = call.Arguments is [{ Label: null }] ? null : type };

        switch (type.Name, call.Arguments)
        {
            case ("Array" or "ContiguousArray" or "Set" or "Dictionary", []):
                var wanted = type.Arguments.Count == 0 && NotNil(expected) is { } hoped && hoped.Name == type.Name ? hoped : type;
                return new Worked(new CollectionLiteral(span, type.Name switch { "Set" => CollectionKind.Set, "Dictionary" => CollectionKind.Dictionary, _ => CollectionKind.List }, [], type.Name == "Dictionary" ? [] : null), wanted);

            case ("Array" or "ContiguousArray", [{ Label: "repeating" } each, { Label: "count" } many]):
                var parts = InOrder([() => Value(each.Value, type.Arguments.ElementAtOrDefault(0)), () => Value(many.Value, Whole)]);
                var listed = type.Arguments.Count > 0 ? type : parts[0].Type is { } item ? Named("Array", item) : Named("Array");
                return new Worked(new NewObject(span, new IrType("array", [declared.Ir(listed.Arguments.ElementAtOrDefault(0))]), [new Argument(null, parts[1].Value)]), listed);

            case ("Array" or "Set", [{ Label: null } from]):
                var held = Value(from.Value, null);
                var kept = type.Arguments.Count > 0 ? type : ItemOf(held.Type) is { } one ? Named(type.Name, one) : Named(type.Name);
                return new Worked(type.Name == "Array" && IsAList(held.Type) ? Opaque.Of(span, SwiftForms.Copy, held.Value) : Opaque.Of(span, type.Name == "Array" ? "a list of what it holds" : "a set of what it holds", held.Value), kept);

            case ("String", []):
                return new Worked(new Literal(span, LiteralKind.Text, ""), Words);

            case ("String", [{ Label: null or "describing" } from]):
                var said = Value(from.Value, null);
                return new Worked(IsText(said.Type) ? said.Value : Opaque.Of(span, SwiftForms.Text, said.Value), Words);

            case ("String" or "Character", _):
                return NotFollowed(span, call.Arguments) with { Type = call.Arguments is [{ Label: "contentsOfFile" or "contentsOf" or "repeating" or "format" or "decoding" }, ..] or [{ Label: null }, ..] ? type : null };
        }

        if ((IsWhole(type) || IsReal(type)) && call.Arguments is [{ Label: null, Value: var number }]) return NumberMade(type, number, span);
        if (IsWhole(type) || IsReal(type))
            return NotFollowed(span, call.Arguments) with { Type = call.Arguments is [_, { Label: "radix" }] or [{ Label: "exactly" }] ? OrNil(type) : call.Arguments is [{ Label: "truncatingIfNeeded" or "bitPattern" or "clamping" }] ? type : null };
        if (type.Name == "Bool" && call.Arguments is [{ Label: null }]) return NotFollowed(span, call.Arguments) with { Type = OrNil(type) };

        var arguments = Arguments(call.Arguments, null, out var borrowed);
        return After(Opaque.Of(span, "one of the library's", [.. arguments.Select(argument => argument.Value)]), span, type.Name is "Date" or "UUID" or "JSONEncoder" or "JSONDecoder" or "DateFormatter" ? type : null, borrowed);
    }

    /// <summary>Int(x): another number made a whole one, or the number a text says, where it says one.</summary>
    private Worked NumberMade(SwiftType type, SwiftExpr from, SourceSpan span)
    {
        var given = Value(from, IsWritten(from) && !SwiftWalk.Within(from).Any(part => part is SwiftConstant { Kind: LiteralKind.Real }) ? type : null);
        if (IsText(given.Type))
        {
            if (given.Value is Literal { Value: string said }) return ReadFrom(said, type, span);
            return new Worked(Opaque.Of(span, SwiftForms.NumberRead, given.Value), OrNil(type));
        }

        if (given.Type?.Name == type.Name && !given.Type.Optional) return given;
        if (IsReal(type) && (IsWhole(given.Type) || IsReal(given.Type))) return new Worked(new Cast(span, declared.Ir(type), given.Value), type);
        if (IsWhole(type) && IsWhole(given.Type)) return new Worked(Opaque.Of(span, SwiftForms.MadeToFit, new Cast(span, declared.Ir(type), given.Value)), type);
        if (IsWhole(type) && IsReal(given.Type)) return new Worked(new Cast(span, declared.Ir(type), given.Value), type);

        // What is made of a value of a type that is not known is a number or may be nil, by what the value is.
        return Unknown(span, "a number made of a value", given.Value);
    }

    /// <summary>The number a text written out says, as Int("42") and Double("4.2") read it: digits with a sign before them, and nothing beside them.</summary>
    private Worked ReadFrom(string said, SwiftType type, SourceSpan span)
    {
        var digits = said is ['+' or '-', ..] ? said[1..] : said;
        if (IsWhole(type))
        {
            var isANumber = digits.Length > 0 && digits.All(char.IsAsciiDigit);
            if (!isANumber) return new Worked(Nil(span), OrNil(type));
            return type.Name == "Int" && long.TryParse(said, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var whole)
                ? new Worked(Number(span, whole), OrNil(type))
                : new Worked(Opaque.Of(span, SwiftForms.NumberRead, new Literal(span, LiteralKind.Text, said)), OrNil(type));
        }

        return new Worked(Opaque.Of(span, SwiftForms.NumberRead, new Literal(span, LiteralKind.Text, said)), OrNil(type));
    }

    // ---- Swift's own functions ----

    private Worked? Swifts(string name, SwiftCall call, SwiftType? expected)
    {
        var span = call.Span;
        switch (name)
        {
            case "readLine" when call.Arguments.Count <= 1:
                return new Worked(new Call(span, new Name(call.Callee.Span, name), []), OrNil(Words));

            case "print" or "debugPrint" or "dump":
                return new Worked(new Call(span, new Name(call.Callee.Span, name), [.. Arguments(call.Arguments, null, out _).Select(argument => argument with { Name = null })]), NoValue);

            case "abs" when call.Arguments is [{ Label: null, Value: var number }]:
                var worked = Value(number, expected);
                return IsWhole(worked.Type) || IsReal(worked.Type) ? new Worked(new Call(span, new Member(span, new Name(span, "Math"), "Abs"), [new Argument(null, worked.Value)]), worked.Type) : Unknown(span, "how far from 0", worked.Value) with { Type = worked.Type };

            case "min" or "max" when call.Arguments.Count == 2:
                var (first, second) = (call.Arguments[0].Value, call.Arguments[1].Value);
                var isSecondFirst = IsWritten(first) && !IsWritten(second);
                Worked one, other;
                if (isSecondFirst)
                {
                    other = Value(second, expected);
                    one = Value(first, NotNil(other.Type));
                }
                else
                {
                    var both = InOrder([() => Value(first, expected), () => IsWritten(second) ? default : Value(second, expected)]);
                    one = both[0];
                    other = IsWritten(second) ? Value(second, NotNil(one.Type)) : both[1];
                }

                var type = one.Type ?? other.Type;
                return IsWhole(type) || IsReal(type)
                    ? new Worked(new Call(span, new Member(span, new Name(span, "Math"), name == "min" ? "Min" : "Max"), [new Argument(null, one.Value), new Argument(null, other.Value)]), type)
                    : Unknown(span, "one of two", one.Value, other.Value) with { Type = type };

            case "sqrt" or "pow" or "floor" or "ceil" or "round" or "sin" or "cos" or "tan" or "log" or "log10" or "exp" or "hypot":
                var given = InOrder([.. call.Arguments.Select(argument => (Func<Worked>)(() => Value(argument.Value, expected ?? Fraction)))]);
                return new Worked(Opaque.Of(span, "a number worked out", [.. given.Select(each => each.Value)]), given.FirstOrDefault().Type);

            case "swap" when call.Arguments is [{ Value: SwiftPrefix { Sign: "&", Operand: var here } }, { Value: SwiftPrefix { Sign: "&", Operand: var there } }]:
                var (left, right) = (Value(here, null), Value(there, null));
                var kept = Sure(left.Value, left.Type);
                Put(span, left.Value, right.Value);
                Put(span, right.Value, kept);
                return new Worked(Opaque.Of(span, "nothing given"), NoValue);

            case "fatalError" or "preconditionFailure" or "exit" or "abort":
                _out.Add(new Evaluate(span, AsWritten(new Call(span, new Name(call.Callee.Span, name), Arguments(call.Arguments, null, out _)), span)) { NeverReturns = true });
                return new Worked(Opaque.Of(span, "never given"), Never);

            case "precondition" or "assert" when call.Arguments is [{ Label: null, Value: var holds }, ..]:
                var asked = Value(holds, Truth).Value;
                _out.Add(new AssertThat(span, asked, call.Arguments.Count > 1 && call.Arguments[1] is { Label: null, Value: SwiftText says } ? Value(says, Words).Value : null) { StopsTheProgram = true });
                return new Worked(Opaque.Of(span, "nothing given"), NoValue);

            case "assertionFailure":
                return new Worked(AsWritten(Opaque.Of(span, "a failure told", [.. Arguments(call.Arguments, null, out _).Select(argument => argument.Value)]), span), NoValue);

            case "zip" when call.Arguments is [{ Label: null }, { Label: null }]:
                var pairs = InOrder([.. call.Arguments.Select(argument => (Func<Worked>)(() => Value(argument.Value, null)))]);
                return new Worked(Opaque.Of(span, "two lists side by side", pairs[0].Value, pairs[1].Value), ItemOf(pairs[0].Type) is { } firstItem && ItemOf(pairs[1].Type) is { } secondItem ? Named("Sequence", Named(SwiftType.Tuple, firstItem, secondItem)) : null);

            default:
                return null;
        }
    }

    /// <summary>Reads a call on a line of its own as the lines it is, where Swift says what it does: marks.forEach { }, marks.sort(), user?.save().</summary>
    private bool RunHere(SwiftCall call)
    {
        if (FirstMaybe(call) is { } maybe)
        {
            WhereThere(maybe, call.Span, () => Into(call, Dropped));
            return true;
        }

        if (call is not { Callee: SwiftDot { Name: "forEach", Target: var walked }, Arguments: [{ Value: SwiftClosure each }] } || each.Captures.Count > 0) return false;
        if (each.NamesParameters && each.Parameters.Count != 1) return false;

        // A return in what forEach runs goes on with the next item, from inside another loop too.
        var label = SwiftWalk.Returns(each.Body).Any() ? MadeNames.For("forEach", _made++) : null;
        var returns = _context.Returns;
        List<Stmt> Does()
        {
            _context.Returns = span => new Continue(span, label);
            _context.Leaving.Push(new Left(null));
            var does = Collected(() => Block(each.Body, Dropped));
            _context.Leaving.Pop();
            _context.Returns = returns;
            return does;
        }

        var name = each.NamesParameters ? each.Parameters[0].Name : "$0";
        if (Ranges(walked) && Range(walked) is { } range)
        {
            Counted(call.Span, label, name, range, Does);
            return true;
        }

        var items = Value(walked, null);
        if (!HasALength(items.Type) && ItemOf(items.Type) is null)
        {
            _out.Add(new Evaluate(call.Span, MethodOf(items, (SwiftDot)call.Callee, call, null).Value));
            return true;
        }

        Walk(call.Span, label, items, () => new Name(each.Span, Declare(name, each.NamesParameters && each.Parameters[0].Type is { } said ? said : ItemOf(items.Type), false)), items.Value, Does);
        return true;
    }

    // ---- What a value is asked to do ----

    private Worked MethodValue(Worked target, SwiftDot dot, SwiftCall call, SwiftType? expected)
    {
        var (span, name) = (call.Span, dot.Name);
        if (target.Type is { Optional: false } known)
        {
            foreach (var kind in declared.AndAbove(known.Name))
            {
                var own = kind.Functions.Where(function => function.Name == name).ToList();
                if (own.Count > 0 && (kind.Made is not null || Fitting(own, call.Arguments) is not null)) return Called(kind, own, target, call);
            }

            if (declared.Own(known.Name) is not null) return NotFollowed(span, call.Arguments, target.Value);
        }

        return MethodOf(target, dot, call, expected);
    }

    /// <summary>What the functions of Swift's own collections, texts and numbers give, and what they change.</summary>
    private Worked MethodOf(Worked target, SwiftDot dot, SwiftCall call, SwiftType? expected)
    {
        var (span, name, type) = (call.Span, dot.Name, target.Type);
        var item = ItemOf(type);
        var around = _handed;
        _handed = item is null || type is null ? null : GivenToAClosure(name, type, item, call);
        try
        {
            if (IsAList(type) || IsASet(type)) return OfACollection(target, name, call, item, expected) ?? Changed(target, dot, call);
            if (IsAMap(type)) return OfAMap(target, name, call, item) ?? Changed(target, dot, call);
            if (IsText(type)) return OfAText(target, name, call) ?? Changed(target, dot, call);
            if (name == "contains" && Unwrapped(dot.Target) is SwiftBinary { Sign: "..." or "..<" } range && call.Arguments is [{ Label: null, Value: var sought }] && Value(sought, null) is var worked && IsWhole(worked.Type))
                return new Worked(HeldIn(worked, range, span), Truth);
            if (type is { Name: "Range" or "ClosedRange" or "Sequence", Optional: false }) return OfASequence(target, name, call, item, expected) ?? NotFollowed(span, call.Arguments, target.Value);
            if (IsWhole(type) || IsReal(type)) return OfANumber(target, name, call);
            return Changed(target, dot, call, isOfATypeNotKnown: true);
        }
        finally
        {
            _handed = around;
        }
    }

    /// <summary>
    /// A call that may change what it is asked of, in a way that is not followed: one of Swift's own that does, or any function of a type
    /// written in another file, queue.dequeue(), asked of a variable - which a let, never changed, is not.
    /// </summary>
    private Worked Changed(Worked target, SwiftDot dot, SwiftCall call, bool isOfATypeNotKnown = false)
    {
        var worked = dot.Name == "next" && call.Arguments.Count == 0
            ? new Worked(AsWritten(Opaque.Of(call.Span, SwiftForms.NextIfAny, target.Value), call.Span), null)
            : NotFollowed(call.Span, call.Arguments, target.Value);
        var mayChangeIt = ChangesWhatItIsAskedOf(dot.Name) || isOfATypeNotKnown && RootOf(dot.Target) is { } asked && Lookup(asked) is { Changes: true };
        if (!mayChangeIt || RootOf(dot.Target) is not { } root || (Lookup(root)?.Ir ?? (declared.HasVariable(root) ? root : null)) is not { } changed) return worked;
        return After(worked.Value, call.Span, worked.Type, [changed]);
    }

    /// <summary>What Swift's own functions hand the closure they are given: an item, or two of them.</summary>
    private static IReadOnlyList<SwiftType>? GivenToAClosure(string name, SwiftType type, SwiftType item, SwiftCall call) => name switch
    {
        "map" or "compactMap" or "flatMap" or "filter" or "forEach" or "contains" or "allSatisfy" or "first" or "last" or "firstIndex" or "lastIndex" or "prefix" or "drop" or "removeAll" or "partition" or "split" or "count" => [item],
        "sorted" or "sort" or "min" or "max" or "elementsEqual" => [item, item],
        "mapValues" or "compactMapValues" when type.Arguments is [_, var held] => [held],
        "reduce" when call.Arguments is [{ Value: SwiftConstant { Kind: not LiteralKind.Null } start }, ..] => [IsWhole(item) || IsReal(item) ? item : TypeOf(start), item],
        "reduce" when call.Arguments is [{ Value: SwiftText }, ..] => [Words, item],
        _ => null,
    };

    private Worked? OfACollection(Worked target, string name, SwiftCall call, SwiftType? item, SwiftType? expected)
    {
        var (span, type, arguments) = (call.Span, target.Type!, call.Arguments);
        var isList = IsAList(type);

        Worked Done(string method, SwiftType? gives, params SwiftType?[] types)
        {
            var given = Arguments(arguments, null, out var lent, types);
            return After(new Call(span, new Member(call.Callee.Span, target.Value, method), given), span, gives, lent);
        }

        switch (name, arguments)
        {
            case ("append", [{ Label: null }]): return Done("append", NoValue, item);
            case ("append", [{ Label: "contentsOf" }]): return Done("addAll", NoValue, type);
            case ("insert", [{ Label: null }, { Label: "at" }]) when isList: return Done("Insert", NoValue, item, Whole);
            case ("insert", [{ Label: null }]): return Done("add", null, item);
            case ("remove", [{ Label: "at" }]) when isList: return Done("RemoveAt", item, Whole);
            case ("remove", [{ Label: null }]): return Done("remove", OrNil(item), item);

            // Taking one from an empty list stops the program; popLast gives nil of one.
            case ("removeFirst" or "removeLast", []): return Done(name, item);
            case ("popLast" or "popFirst", []): return Done("poll", OrNil(item));
            case ("removeAll", [] or [{ Label: "keepingCapacity" }]): return new Worked(new Call(span, new Member(call.Callee.Span, target.Value, "clear"), []), NoValue);
            case ("removeAll", [{ Label: "where" or null }]): return Done("removeIf", NoValue);
            case ("sort" or "reverse" or "shuffle" or "swapAt", _) when isList: return Done(name == "reverse" ? "reverse" : "sort", NoValue, Whole, Whole);
            case ("reserveCapacity", _): return NotFollowed(span, arguments, target.Value) with { Type = NoValue };

            case ("contains", [{ Label: null, Value: not SwiftClosure }]): return Done("contains", Truth, item);
            case ("contains" or "allSatisfy", _): return Read("whether any is", Truth);
            case ("first" or "last", [{ Label: "where" or null }]): return Read("an item that may not be there", OrNil(item));
            case ("firstIndex" or "lastIndex", _): return Read("where it is, if it is there", OrNil(Whole));
            case ("min" or "max" or "randomElement", _) when arguments.All(argument => argument.Label is "by" || argument.IsAfter):
                var items = Arguments(arguments, null, out _);
                return new Worked(new Opaque(span, SwiftForms.AnItemIfAny, [target.Value, .. items.Select(argument => argument.Value)]), OrNil(item));
        }

        return OfASequence(target, name, call, item, expected);

        Worked Read(string what, SwiftType? gives) => new(Opaque.Of(span, what, [target.Value, .. Arguments(arguments, null, out _, [item]).Select(argument => argument.Value)]), gives);
    }

    /// <summary>What can be asked of anything gone through in order, which changes none of it.</summary>
    private Worked? OfASequence(Worked target, string name, SwiftCall call, SwiftType? item, SwiftType? expected)
    {
        var (span, arguments) = (call.Span, call.Arguments);

        // The same number of items, or no more: the evaluators know these by name.
        Worked Listed(string method, SwiftType? of) =>
            new(new Call(span, new Member(call.Callee.Span, target.Value, method), Arguments(arguments, null, out _)), of is null ? Named("Array") : Named("Array", of));

        switch (name)
        {
            case "map": return Listed("map", GivenByTheClosure(arguments, item));
            case "sorted" or "shuffled" or "reversed" when arguments.All(argument => argument.Label is null or "by"): return Listed(name, item);
            case "filter" or "dropFirst" or "dropLast" or "prefix" or "suffix" or "drop": return Listed(name is "filter" or "drop" || name == "prefix" && arguments is [{ Label: not null }] or [{ IsAfter: true }] ? "filter" : name, item) is var some && IsASet(target.Type) && name == "filter" ? some with { Type = target.Type } : Listed(name is "filter" or "drop" ? "filter" : name, item);
            case "compactMap" or "flatMap": return Listed("compactMap", null);
            case "reduce" when arguments is [var start, ..]:
                var given = Arguments(arguments, null, out _);
                var begins = start.Value is SwiftConstant { Kind: LiteralKind.Integer or LiteralKind.Real } ? item is not null && (IsWhole(item) || IsReal(item)) && arguments[^1].Value is SwiftName ? item : expected : Value(start.Value, expected).Type;
                return new Worked(Opaque.Of(span, "what they come to", [target.Value, .. given.Select(argument => argument.Value)]), begins);
            case "joined" when IsText(item) || item?.Name == "Character":
                return new Worked(Opaque.Of(span, SwiftForms.Text, [target.Value, .. Arguments(arguments, null, out _).Select(argument => argument.Value)]), Words);
            case "enumerated" when arguments.Count == 0:
                return new Worked(Opaque.Of(span, "the items and where each stands", target.Value), item is null ? null : Named("Sequence", Named(SwiftType.Tuple, Whole, item) with { Labels = ["offset", "element"] }));
            case "contains" or "allSatisfy" or "starts" or "elementsEqual":
                return new Worked(Opaque.Of(span, "whether any is", [target.Value, .. Arguments(arguments, null, out _, [item]).Select(argument => argument.Value)]), Truth);
            case "makeIterator" or "split" or "index" or "firstRange":
                return new Worked(Opaque.Of(span, "what is made of it", [target.Value, .. Arguments(arguments, null, out _).Select(argument => argument.Value)]), name == "index" && IsAList(target.Type) ? Whole : null);
            default: return null;
        }
    }

    /// <summary>What a closure of one expression gives, where the way that is written says its type: { $0 * 2 }.</summary>
    private SwiftType? GivenByTheClosure(IReadOnlyList<SwiftArgument> arguments, SwiftType? item)
    {
        if (arguments is not [{ Value: SwiftClosure closure }]) return arguments is [{ Value: SwiftName { Name: "String" } }] ? Words : null;
        if (closure.Gives is { } said) return said;
        if (closure.Body.Statements is not [SwiftExpr only]) return null;
        return only switch
        {
            SwiftText => Words,
            SwiftCall { Callee: SwiftName { Name: "String" or "Double" or "Float" } made, Arguments: [{ Label: null, Value: not SwiftText }] } => Named(made.Name),
            SwiftBinary { Sign: "+" or "-" or "*" or "/" or "%", Left: SwiftName { Name: "$0" } } or SwiftBinary { Sign: "+" or "-" or "*" or "/" or "%", Right: SwiftName { Name: "$0" } } when IsWhole(item) || IsReal(item) => item,
            SwiftName { Name: "$0" } => item,
            _ => null,
        };
    }

    private Worked? OfAMap(Worked target, string name, SwiftCall call, SwiftType? entry)
    {
        var (span, type, arguments) = (call.Span, target.Type!, call.Arguments);
        var (key, held) = type.Arguments is [var one, var other] ? (one, other) : (null, null);
        switch (name, arguments)
        {
            case ("updateValue", [{ Label: null } value, { Label: "forKey" } place]):
                var given = InOrder([() => Value(value.Value, held), () => Value(place.Value, key)]);
                return new Worked(new Call(span, new Member(call.Callee.Span, target.Value, "put"), [new Argument(null, given[1].Value), new Argument(null, given[0].Value)]), OrNil(held));
            case ("removeValue", [{ Label: "forKey" } gone]):
                return new Worked(new Call(span, new Member(call.Callee.Span, target.Value, "remove"), [new Argument(null, Value(gone.Value, key).Value)]), OrNil(held));
            case ("removeAll", []): return new Worked(new Call(span, new Member(call.Callee.Span, target.Value, "clear"), []), NoValue);
            case ("sorted" or "map" or "filter" or "min" or "max" or "first" or "reduce" or "contains" or "allSatisfy" or "compactMap" or "mapValues" or "randomElement" or "merging", _):
                var handed = Arguments(arguments, null, out _);
                var gives = name switch
                {
                    "sorted" when entry is not null => Named("Array", entry),
                    "filter" => type,
                    "contains" or "allSatisfy" => Truth,
                    "min" or "max" or "first" or "randomElement" => OrNil(entry),
                    "map" => GivenByTheClosure(arguments, null) is { } made ? Named("Array", made) : Named("Array"),
                    "merging" => type,
                    _ => null,
                };
                return new Worked(new Opaque(span, name is "min" or "max" or "randomElement" ? SwiftForms.AnItemIfAny : "what is made of it", [target.Value, .. handed.Select(argument => argument.Value)]), gives);
            default: return null;
        }
    }

    private Worked? OfAText(Worked target, string name, SwiftCall call)
    {
        var (span, arguments) = (call.Span, call.Arguments);
        Worked Read(string what, SwiftType? gives) => new(Opaque.Of(span, what, [target.Value, .. Arguments(arguments, null, out _).Select(argument => argument.Value)]), gives);
        return name switch
        {
            "uppercased" or "lowercased" or "trimmingCharacters" or "replacingOccurrences" or "prefix" or "suffix" or "dropFirst" or "dropLast" or "appending" or "padding" or "replacing" => Read(SwiftForms.Text, Words),
            "hasPrefix" or "hasSuffix" or "contains" or "allSatisfy" or "starts" => Read("asked of a text", Truth),
            "split" => Read("the parts of a text", Named("Array", Named("Substring"))),
            "components" => Read("the parts of a text", Named("Array", Words)),
            "reversed" or "sorted" or "filter" or "shuffled" => Read("the letters of a text", name == "filter" ? Words : Named("Array", Letter)),
            "map" => Read("the letters of a text", GivenByTheClosure(arguments, Letter) is { } made ? Named("Array", made) : Named("Array")),
            "firstIndex" or "lastIndex" or "index" or "range" or "distance" or "first" or "last" or "min" or "max" or "randomElement" or "data" or "enumerated" or "compactMap" or "reduce" or "makeIterator" => Read("what is made of a text", null),
            _ => null,
        };
    }

    private Worked OfANumber(Worked target, string name, SwiftCall call)
    {
        var (span, type, arguments) = (call.Span, target.Type!, call.Arguments);
        var given = Arguments(arguments, null, out var lent, [type]);
        Expr[] parts = [target.Value, .. given.Select(argument => argument.Value)];
        return name switch
        {
            // isMultiple(of: 0) is true of 0 alone and divides by nothing, so only a number written out can take its place.
            "isMultiple" when given is [{ Value: Literal { Value: long and not 0 } divisor }] => new Worked(new Binary(span, BinaryOperator.Equal, new Binary(span, BinaryOperator.Modulo, target.Value, divisor), Number(span, 0)), Truth),
            "isMultiple" or "isLess" or "isEqual" => new Worked(Opaque.Of(span, "asked of a number", parts), Truth),
            "rounded" or "squareRoot" or "signum" or "truncatingRemainder" or "remainder" or "advanced" => new Worked(Opaque.Of(span, IsWhole(type) ? SwiftForms.WorkedOut : "a number worked out", parts), type),
            "distance" => new Worked(Opaque.Of(span, SwiftForms.WorkedOut, parts), Whole),
            "formatted" => new Worked(Opaque.Of(span, SwiftForms.Text, parts), Words),
            _ => After(Opaque.Of(span, "a call of a value", parts), span, null, target.Value is Name { Identifier: var changed } && name is "round" or "negate" or "formRemainder" or "formSquareRoot" ? [.. lent, changed] : lent),
        };
    }
}
