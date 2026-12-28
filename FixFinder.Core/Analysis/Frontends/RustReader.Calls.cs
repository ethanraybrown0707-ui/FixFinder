using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class RustReader
{
    // ---- What a call is given ----

    /// <summary>
    /// An argument as the analyses follow it. One lent with &amp; cannot be changed by the call, so what is known of it holds after;
    /// one lent with &amp;mut may be, and is noted in <paramref name="lent"/> to be forgotten once the call is made.
    /// </summary>
    private Worked Given(RustExpr argument, RustType? expected, List<string> lent)
    {
        switch (argument)
        {
            case RustUnary { Sign: RustSign.Borrow, Operand: var looked }:
                var seen = Value(looked, expected);
                return seen.Value is Name or Member ? seen with { Value = AsWritten(Opaque.Of(argument.Span, RustForms.Copy, seen.Value), argument.Span) } : seen;

            case RustUnary { Sign: RustSign.BorrowToChange, Operand: var changed }:
                NoteLent(changed, lent);
                return Value(changed, expected);

            // A parameter that is itself a &mut, handed on.
            case RustPath { Words: [var name] } when Lookup(name) is { IsLent: true } handedOn:
                lent.Add(handedOn.Ir);
                return Value(argument, expected);

            default:
                return Value(argument, expected);
        }
    }

    private void NoteLent(RustExpr place, List<string> lent)
    {
        if (RootOf(place) is not { } root) return;
        if (root == "self") lent.AddRange(OwnFields);
        else if (Lookup(root) is { } variable) lent.Add(variable.Ir);
    }

    /// <summary>The value of a call, once what it was lent to change has been forgotten - so the call is made first, and its answer kept.</summary>
    private Worked After(Expr call, SourceSpan span, RustType? type, List<string> lent, bool givesNothing = false)
    {
        if (lent.Count == 0) return new Worked(call, type);

        call = AsWritten(call, span);
        Worked answer;
        if (givesNothing)
        {
            _out.Add(new Evaluate(span, call));
            answer = Unit(span);
        }
        else
        {
            answer = new Worked(Held(call, span, type), type);
        }

        _out.Add(new OpaqueStmt(span, "what the call was lent", lent.Distinct(StringComparer.Ordinal).ToList(), []));
        return answer;
    }

    private static IReadOnlyList<Argument> Arguments(IEnumerable<Worked> values) => values.Select(value => new Argument(null, value.Value)).ToList();

    private static readonly HashSet<string> NoTypeParameters = new(StringComparer.Ordinal);

    /// <summary>The type a function of the program gives back, with Self as the type the function is written for.</summary>
    private RustType? ReturnsOf(RustDeclaredFunction called)
    {
        var parameters = called.Function.TypeParameters.Count == 0 ? NoTypeParameters : called.Function.TypeParameters.ToHashSet(StringComparer.Ordinal);
        return declared.Plain(WithSelf(called.Function.Returns, called.Owner), called.Owner, parameters);
    }

    private static RustType? WithSelf(RustType? type, string? self) =>
        type is null || self is null ? type
        : type.Name == "Self" ? type with { Name = self }
        : type.Arguments.Count == 0 ? type
        : type with { Arguments = type.Arguments.Select(argument => WithSelf(argument, self)!).ToList() };

    // ---- Functions ----

    private Worked CallValue(RustCall call, RustType? expected)
    {
        var span = call.Span;
        var lent = new List<string>();

        if (call.Callee is not RustPath path)
        {
            var called = InOrder([() => Value(call.Callee, null), .. call.Arguments.Select(each => (Func<Worked>)(() => Given(each, null, lent)))]);
            return After(new Call(span, called[0].Value, Arguments(called.Skip(1))), span, null, lent);
        }

        var name = path.Last;
        var owner = path.Words.Count == 1 ? null : path.Words[^2] == "Self" ? _context.Self ?? "Self" : path.Words[^2];
        var local = owner is null ? Lookup(name) : null;

        if (local is null && name is "Some" && owner is null or "Option" && call.Arguments is [var something])
        {
            var held = Value(something, HeldBy(expected));
            return held.Type is { Name: not "Option" }
                ? new Worked(held.Value, Named("Option", held.Type))
                : new Worked(Opaque.Of(span, RustForms.Something, held.Value), Named("Option", held.Type ?? Named("_")));
        }

        var isInReach = CanBeItsOwn(path.Words);
        var wanted = local is not null ? null
            : owner is null ? isInReach ? declared.Function(null, name) : null
            : (IsFromElsewhere(owner) ? null : declared.Function(owner, name)) ?? (isInReach ? declared.Function(null, name) : null);
        var takesSelf = wanted is { Function.Self: not RustSelf.None };
        var values = InOrder([.. call.Arguments.Select((each, i) => (Func<Worked>)(() =>
            Given(each, Plain(wanted?.Function.Parameters.ElementAtOrDefault(takesSelf ? i - 1 : i).Type), lent)))]);
        var arguments = Arguments(values);

        if (wanted is not null)
        {
            var callee = wanted.Owner is { } type ? (Expr)new Member(path.Span, new Name(path.Span, type), name) : new Name(path.Span, name);
            return After(new Call(span, callee, arguments), span, ReturnsOf(wanted), lent, wanted.Function.Returns is null);
        }

        if (local is not null) return After(new Call(span, new Name(path.Span, local.Ir), arguments), span, null, lent);

        if (owner is null)
        {
            switch (name)
            {
                case "Ok" or "Err": return new Worked(new Opaque(span, name, arguments.Select(each => each.Value).ToList()), Named("Result", name == "Ok" && values is [{ Type: { } ok }] ? ok : Named("_")));
                case "max" or "min" when values.Length == 2 && !declared.DeclaresFunction(name): return Larger(span, name, values);
            }

            if (StructOf(path.Words) is not null) return new Worked(new NewObject(span, IrType.Named(name), arguments), Named(name));
            return After(new Call(span, declared.DeclaresFunction(name) || declared.IsComparedWith(name) ? Opaque.Of(path.Span, "a function") : new Name(path.Span, name), arguments), span, null, lent);
        }

        if (EnumOf(owner) is { } variants && variants.Variants.Any(variant => variant.Name == name)) return new Worked(new NewObject(span, IrType.Named(owner), arguments), Named(owner));
        if ((!declared.DeclaresType(owner) || IsFromElsewhere(owner)) && LibraryFunction(call, path, owner, name, values, expected, lent) is { } ofTheLibrary) return ofTheLibrary;
        return After(new Call(span, Opaque.Of(path.Span, "a function from elsewhere"), arguments), span, null, lent);
    }

    private static Worked Larger(SourceSpan span, string which, IReadOnlyList<Worked> values)
    {
        var type = ReferenceEquals(values[0].Type, Whole) || values[0].Type is null ? values[1].Type : values[0].Type;
        return IsOther(values[0].Type) || IsOther(values[1].Type) || type is null
            ? new Worked(Opaque.Of(span, $"the {which} of two", values[0].Value, values[1].Value), type)
            : new Worked(new Call(span, new Member(span, new Name(span, "Math"), which == "max" ? "Max" : "Min"), Arguments(values)), type);
    }

    /// <summary>A function of the standard library's written with its type or module, or null for one the reader has no form for.</summary>
    private Worked? LibraryFunction(RustCall call, RustPath path, string owner, string name, IReadOnlyList<Worked> values, RustType? expected, List<string> lent)
    {
        var span = call.Span;
        var types = path.OwnerTypes.Count > 0 ? path.OwnerTypes : expected is { } hoped && hoped.Name == owner ? hoped.Arguments : [];

        // Vec::with_capacity(count - 1) starts empty, but what it is given is worked out first.
        if (name == "with_capacity")
            foreach (var room in values.Where(value => value.Value is not (Name or Literal))) _out.Add(new Evaluate(span, room.Value));

        switch (owner, name)
        {
            case ("Vec" or "VecDeque" or "LinkedList" or "BinaryHeap", "new" or "with_capacity" or "default"):
                return new Worked(new CollectionLiteral(span, CollectionKind.List, []), Named(owner, types.Count > 0 ? types[0] : Named("_")));

            case ("HashSet" or "BTreeSet", "new" or "with_capacity" or "default"):
                return new Worked(new CollectionLiteral(span, CollectionKind.Set, []), Named(owner, types.Count > 0 ? types[0] : Named("_")));

            case ("HashMap" or "BTreeMap", "new" or "with_capacity" or "default"):
                return new Worked(new CollectionLiteral(span, CollectionKind.Dictionary, [], []), Named(owner, types.Count > 1 ? [types[0], types[1]] : [Named("_"), Named("_")]));

            case ("Vec" or "VecDeque" or "BinaryHeap", "from") when values is [{ Type: var from } list] && RustDeclared.IsList(from):
                return new Worked(Opaque.Of(span, RustForms.Copy, list.Value), Named(owner, from!.Arguments[0]));

            case ("String", "new" or "with_capacity" or "default"):
                return new Worked(new Literal(span, LiteralKind.Text, ""), Words);

            case ("String", "from") when values is [{ Type: var from } words] && RustDeclared.IsText(from):
                return new Worked(Opaque.Of(span, RustForms.Copy, words.Value), Words);

            case ("Box" or "Rc" or "Arc", "new") when values is [var boxed]:
                return boxed;

            case ("process", "exit"):
                _out.Add(new Throw(span, new NewObject(span, IrType.Named("exit"), Arguments(values))));
                return Unit(span);

            case ("cmp" or "f32" or "f64" or "Ord", "max" or "min") when values.Count == 2:
                return Larger(span, name, values);

            case ("mem", "swap" or "take" or "replace"):
                return After(new Call(span, Opaque.Of(path.Span, "a function from elsewhere"), Arguments(values)), span, name == "swap" ? null : values.FirstOrDefault().Type, lent, name == "swap");

            case (_, "from") when (RustDeclared.IsWhole(Named(owner)) || RustDeclared.IsReal(Named(owner))) && values is [var number] && !IsOther(number.Type):
                return new Worked(new Cast(span, IrOf(Named(owner)), number.Value), Named(owner));

            case (_, "try_from" or "from_str_radix") when RustDeclared.IsWhole(Named(owner)):
                return new Worked(new Opaque(span, "a number that may not fit", values.Select(value => value.Value).ToList()), Named("Result", Named(owner)));

            case ("io", "stdin"):
                return new Worked(Opaque.Of(span, "standard input"), Named("Stdin"));

            default:
                return null;
        }
    }

    // ---- Methods ----

    private Worked MethodValue(RustMethodCall call, RustType? expected)
    {
        var (span, method) = (call.Span, call.Method);

        // "5".parse::<i32>().unwrap() is a number, read from the text.
        if (RustForms.TakesOut(method) && call.Target is RustMethodCall { Method: "parse", Arguments: [] } parsed && (Plain(parsed.Types.ElementAtOrDefault(0)) ?? expected) is { } number &&
            (IsWhole(number) || IsReal(number)))
        {
            var read = Value(parsed.Target, null);
            if (RustDeclared.IsText(read.Type))
                return new Worked(new Call(span, new Member(span, new Name(span, IsWhole(number) ? "int" : "double"), "Parse"), [new Argument(null, read.Value)]), number);
        }

        if (method is "iter_mut" or "as_mut" or "as_mut_slice" or "get_mut" or "first_mut" or "last_mut" or "borrow_mut" or "entry" or "or_insert" or "or_insert_with") HoldRootOf(call.Target);

        var lent = new List<string>();
        var own = Collected(() => { });
        Worked target = default;
        var before = Collected(() => target = Value(call.Target, null));
        own.AddRange(before);
        var function = target.Type is { } type ? declared.Function(type.Name, method) : null;

        var values = InOrder([
            () =>
            {
                _out.AddRange(own);
                return target;
            },
            .. call.Arguments.Select((each, i) => (Func<Worked>)(() => Given(each, Plain(function?.Function.Parameters.ElementAtOrDefault(i).Type) ?? ArgumentOf(target.Type, method, i), lent))),
        ]);
        target = values[0];
        var arguments = values[1..];

        if (method == "await") return new Worked(Opaque.Of(span, "await", target.Value), target.Type);

        if (target.Type is { } known && declared.DeclaresType(known.Name))
        {
            if (method == "clone") return new Worked(Opaque.Of(span, RustForms.Copy, target.Value), known);
            var made = new Call(span, new Member(span, target.Value, method), Arguments(arguments));
            return function is null ? After(made, span, null, lent) : After(made, span, ReturnsOf(function), lent, function.Function.Returns is null);
        }

        var worked = IsOption(target.Type) ? OptionMethod(call, target, arguments)
            : RustDeclared.IsText(target.Type) ? TextMethod(call, target, arguments, expected)
            : RustDeclared.IsList(target.Type) || RustDeclared.IsMap(target.Type) || RustDeclared.IsSet(target.Type) || target.Type is { Name: "LinkedList" or "BinaryHeap" } ? CollectionMethod(call, target, arguments, lent)
            : IsWhole(target.Type) || IsReal(target.Type) ? NumberMethod(call, target, arguments)
            : target.Type is { Name: "Stdin" } && method == "read_line" ? ReadLine(call, target, lent)
            : null;
        if (worked is { } followed) return followed;

        // What the method does is not known: that it runs, and what it is given, is all that is said of it.
        var asked = new Call(span, AsWritten(Opaque.Of(call.MethodSpan, "a method", target.Value), span), Arguments(arguments));
        return After(asked, span, AnswerOf(call, target.Type, expected), lent);
    }

    /// <summary>The type an argument is to have, where the method called says it: an index is a usize, and what is pushed is an item.</summary>
    private RustType? ArgumentOf(RustType? target, string method, int at) => method switch
    {
        "push" or "push_back" or "push_front" or "contains" => ItemOf(target),
        "insert" when RustDeclared.IsList(target) => at == 0 ? Size : ItemOf(target),
        "remove" or "swap_remove" or "swap" or "get" or "truncate" when RustDeclared.IsList(target) => Size,
        "max" or "min" or "saturating_sub" or "saturating_add" or "clamp" => IsWhole(target) || IsReal(target) ? target : null,
        "unwrap_or" => HeldBy(target),
        _ => null,
    };

    /// <summary>
    /// The type of an answer that is known from the method's name, or from the types written with it, whatever it is called
    /// on: <c>count()</c> is a usize, and <c>sum::&lt;i32&gt;()</c> an i32.
    /// </summary>
    private RustType? AnswerOf(RustMethodCall call, RustType? target, RustType? expected) => call.Method switch
    {
        "count" when call.Arguments.Count == 0 => Size,
        "sum" or "product" or "collect" => Plain(call.Types.ElementAtOrDefault(0)) ?? expected,
        "parse" => Named("Result", call.Types.ElementAtOrDefault(0) ?? Named("_")),
        "position" => Named("Option", Size),
        "any" or "all" or "is_ok" or "is_err" or "is_empty" or "exists" => Truth,
        "unwrap" or "expect" or "unwrap_or" or "unwrap_or_default" or "unwrap_or_else" => target is { Name: "Result", Arguments: [var held, ..] } ? Plain(held) ?? expected : expected,
        "map_err" => target,
        "ok" when target is { Name: "Result", Arguments: [var held, ..] } => Named("Option", held),
        "max" or "min" or "next" or "last" or "find" or "max_by_key" or "min_by_key" or "max_by" or "min_by" or "reduce" or "nth" or "peek" or "next_back" when target is null => Named("Option", Named("_")),
        _ => null,
    };

    private Worked? OptionMethod(RustMethodCall call, Worked option, IReadOnlyList<Worked> arguments)
    {
        var span = call.Span;
        var held = HeldBy(option.Type);

        switch (call.Method)
        {
            case "is_some" or "is_none":
                return new Worked(IsNothing(option.Value, span, call.Method == "is_none"), Truth);

            // What it holds, or a panic: the analyses take it as a value used where it has to be something.
            case "unwrap" or "expect":
                return new Worked(new Opaque(span, RustForms.TakenOut, [option.Value, .. arguments.Select(each => each.Value)]), held);

            case "unwrap_or" when held is not null && arguments is [var other]:
                var tested = Readable(option, call.Target.Span);
                return new Worked(new Conditional(span, IsNothing(tested.Value, span, false), tested.Value, other.Value), held);

            case "unwrap_or" or "unwrap_or_default" or "unwrap_or_else" or "map_or" or "map_or_else":
                return new Worked(new Opaque(span, "what it holds or something else", [option.Value, .. arguments.Select(each => each.Value)]), call.Method.StartsWith("map", StringComparison.Ordinal) ? null : held);

            case "as_ref" or "as_deref" or "cloned" or "copied" or "clone":
                return new Worked(Opaque.Of(span, RustForms.Copy, option.Value), option.Type);

            case "take" when option.Value is Name or Member:
                var taken = Held(Opaque.Of(span, RustForms.Copy, option.Value), span, option.Type);
                _out.Add(new Assign(span, option.Value, new Literal(span, LiteralKind.Null, null)));
                return new Worked(taken, option.Type);

            case "ok_or" or "ok_or_else":
                return new Worked(new Opaque(span, "Ok or Err", [option.Value, .. arguments.Select(each => each.Value)]), Named("Result", held ?? Named("_")));

            case "is_some_and" or "is_none_or":
                return new Worked(new Opaque(span, "what is said of what it holds", [option.Value, .. arguments.Select(each => each.Value)]), Truth);

            case "insert" or "replace" or "get_or_insert" or "get_or_insert_with" when option.Value is Name { Identifier: var changed }:
                return After(new Call(span, Opaque.Of(call.MethodSpan, "a method", option.Value), Arguments(arguments)), span, null, [changed]);

            default:
                return null;
        }
    }

    private Worked? TextMethod(RustMethodCall call, Worked text, IReadOnlyList<Worked> arguments, RustType? expected)
    {
        var span = call.Span;

        switch (call.Method)
        {
            case "len" when arguments.Count == 0:
                return new Worked(AsWritten(LengthOf(span, text.Value), span), Size);

            case "is_empty":
                return new Worked(new Binary(span, BinaryOperator.Equal, LengthOf(span, text.Value), new Literal(span, LiteralKind.Integer, 0L)), Truth);

            case "trim" or "trim_end" or "trim_start":
                return new Worked(new Call(span, new Member(span, text.Value, "Trim"), []), Named("str"));

            case "to_string" or "to_owned" or "clone" or "as_str" or "into" or "as_ref" or "to_lowercase" or "to_uppercase" or "to_ascii_lowercase" or "to_ascii_uppercase" or "replace" or "repeat":
                return call.Method.StartsWith("to_") && call.Method is not ("to_string" or "to_owned") || call.Method is "replace" or "repeat"
                    ? new Worked(new Opaque(span, "formatted text", [text.Value, .. arguments.Select(each => each.Value)]), Words)
                    : new Worked(Opaque.Of(span, RustForms.Copy, text.Value), Words);

            case "push_str" when text.Value is Name or Member && arguments is [{ Type: var added } more] && RustDeclared.IsText(added):
                _out.Add(new Assign(span, text.Value, new Binary(span, BinaryOperator.Add, text.Value, more.Value)));
                return Unit(span);

            case "push" or "push_str" or "insert" or "insert_str" or "pop" or "truncate" or "remove" or "retain" when text.Value is Name or Member:
                var before = call.Method is "pop" or "remove" ? Held(new Opaque(span, "a letter taken out", [text.Value, .. arguments.Select(each => each.Value)]), span) : null;
                _out.Add(new Assign(span, text.Value, new Opaque(span, "formatted text", [text.Value, .. arguments.Select(each => each.Value)])));
                return before is null ? Unit(span) : new Worked(before, null);

            case "clear" when text.Value is Name or Member:
                _out.Add(new Assign(span, text.Value, new Literal(span, LiteralKind.Text, "")));
                return Unit(span);

            case "contains" or "starts_with" or "ends_with" or "is_char_boundary" or "eq_ignore_ascii_case":
                return new Worked(new Opaque(span, "asked of a text", [text.Value, .. arguments.Select(each => each.Value)]), Truth);

            case "find" or "rfind":
                return new Worked(new Opaque(span, "where it is", [text.Value, .. arguments.Select(each => each.Value)]), Named("Option", Size));

            case "parse":
                var into = Plain(call.Types.ElementAtOrDefault(0)) ?? (expected is { Name: "Result", Arguments: [var hoped, ..] } ? Plain(hoped) : null);
                return new Worked(Opaque.Of(span, "a number that may not be one", text.Value), Named("Result", into ?? Named("_")));

            case "as_bytes" or "into_bytes" or "bytes" or "chars" or "char_indices" or "lines" or "split" or "split_whitespace" or "splitn" or "rsplit" or "split_once" or "strip_prefix" or "strip_suffix" or "get":
                return new Worked(new Opaque(span, "what a text is made of", [text.Value, .. arguments.Select(each => each.Value)]), call.Method switch
                {
                    "as_bytes" => Named("slice", Named("u8")),
                    "into_bytes" => Named("Vec", Named("u8")),
                    "strip_prefix" or "strip_suffix" or "get" => Named("Option", Named("str")),
                    "split_once" => Named("Option", Named("tuple", Named("str"), Named("str"))),
                    _ => null,
                });

            default:
                return null;
        }
    }

    private Worked? CollectionMethod(RustMethodCall call, Worked collection, IReadOnlyList<Worked> arguments, List<string> lent)
    {
        var (span, type) = (call.Span, collection.Type!);
        var item = ItemOf(type) ?? (RustDeclared.IsSet(type) ? Plain(type.Arguments.ElementAtOrDefault(0)) : null);
        var held = Named("Option", item ?? Named("_"));
        var isList = RustDeclared.IsList(type) || type.Name is "LinkedList" or "BinaryHeap";

        Call Done(string method) => new(span, new Member(span, collection.Value, method), Arguments(arguments));
        Worked Seen(string what, RustType? gives) => new(new Opaque(span, what, [collection.Value, .. arguments.Select(each => each.Value)]), gives);

        switch (call.Method)
        {
            case "len" when arguments.Count == 0:
                return new Worked(AsWritten(LengthOf(span, collection.Value), span), Size);

            case "is_empty":
                return new Worked(new Binary(span, BinaryOperator.Equal, LengthOf(span, collection.Value), new Literal(span, LiteralKind.Integer, 0L)), Truth);

            case "push" or "push_back" or "push_front":
                return After(Done("push"), span, NoValue, lent, true);

            case "insert" when isList:
                return After(Done("Insert"), span, NoValue, lent, true);

            case "insert" when RustDeclared.IsMap(type):
                return After(Done("put"), span, Named("Option", type.Arguments.ElementAtOrDefault(1) ?? Named("_")), lent);

            case "insert":
                return After(Done("add"), span, Truth, lent);

            // A pop of nothing gives None in Rust, and takes nothing out.
            case "pop" or "pop_front" or "pop_back" when isList:
                return After(Done("poll"), span, held, lent);

            case "remove" or "swap_remove" when isList && type.Name != "VecDeque":
                return After(Done("RemoveAt"), span, item, lent);

            case "remove":
                return After(Done("remove"), span, RustDeclared.IsMap(type) ? Named("Option", type.Arguments.ElementAtOrDefault(1) ?? Named("_")) : RustDeclared.IsSet(type) ? Truth : held, lent);

            case "clear":
                return After(Done("clear"), span, NoValue, lent, true);

            case "sort" or "sort_unstable" or "sort_by" or "sort_by_key" or "sort_unstable_by" or "sort_unstable_by_key" or "swap" or "fill" or "rotate_left" or "rotate_right" or "reverse":
                return After(Done(call.Method == "reverse" ? "reverse" : "sort"), span, NoValue, lent, true);

            case "contains":
                return After(Done("contains"), span, Truth, lent);

            case "contains_key":
                return After(Done("containsKey"), span, Truth, lent);

            case "clone" or "to_vec" or "to_owned" or "as_slice" or "into_vec":
                return new Worked(Opaque.Of(span, RustForms.Copy, collection.Value), call.Method is "to_vec" or "into_vec" && type.Arguments.Count > 0 ? Named("Vec", type.Arguments[0]) : type);

            case "first" or "last" or "front" or "back" or "peek":
                return Seen("an item that may not be there", held);

            case "get" when RustDeclared.IsMap(type):
                return Seen("a value that may not be there", Named("Option", type.Arguments.ElementAtOrDefault(1) ?? Named("_")));

            case "get" when arguments is [{ Type: { } place }] && RustDeclared.IsWhole(place) || call.Arguments is [RustLiteral]:
                return Seen("an item that may not be there", held);

            case "join" or "concat":
                return Seen("formatted text", RustDeclared.IsText(item) ? Words : null);

            case "iter" or "into_iter" or "keys" or "values" or "windows" or "chunks" or "split_at" or "split_first" or "split_last" or "binary_search":
                return Seen("what it holds", null);

            default:
                // Whatever else it does to the collection, it may leave it with more items, or fewer.
                return isList || RustDeclared.IsMap(type) || RustDeclared.IsSet(type) ? After(Done(call.Method), span, AnswerOf(call, type, null), lent) : null;
        }
    }

    private Worked? NumberMethod(RustMethodCall call, Worked number, IReadOnlyList<Worked> arguments)
    {
        var (span, type) = (call.Span, number.Type);
        Worked Some(RustType? gives) =>
            new(AsWritten(new Opaque(span, IsWhole(gives) ? RustForms.WorkedOut : "what a number's method gives", [number.Value, .. arguments.Select(each => each.Value)]), span), gives);

        switch (call.Method)
        {
            case "abs":
                return new Worked(new Call(span, new Member(span, new Name(span, "Math"), "Abs"), [new Argument(null, number.Value)]), type);

            case "max" or "min" when arguments is [var other]:
                return Larger(span, call.Method, [number, other]);

            // What is taken away is never more than there is, so the least it gives is 0.
            case "saturating_sub" when RustDeclared.NeverBelowZero(type) && arguments is [var taken]:
                return new Worked(new Call(span, new Member(span, new Name(span, "Math"), "Max"),
                    [new Argument(null, new Binary(span, BinaryOperator.Subtract, number.Value, taken.Value)), new Argument(null, new Literal(span, LiteralKind.Integer, 0L))]), type);

            case "clone" or "to_owned" or "into_inner":
                return number;

            case "to_string":
                return new Worked(Opaque.Of(span, "formatted text", number.Value), Words);

            // is_multiple_of(0) is no division by 0, so only a number written out can take its place.
            case "is_multiple_of" when arguments is [{ Value: Literal { Value: long and not 0 } } divisor]:
                return new Worked(AsWritten(new Binary(span, BinaryOperator.Equal, new Binary(span, BinaryOperator.Modulo, number.Value, divisor.Value), new Literal(span, LiteralKind.Integer, 0L)), span), Truth);

            case var checkedOne when checkedOne.StartsWith("checked_", StringComparison.Ordinal):
                return Some(Named("Option", type!));

            case var asked when asked.StartsWith("is_", StringComparison.Ordinal) || asked is "eq" or "ne" or "lt" or "le" or "gt" or "ge":
                return Some(Truth);

            case "cmp" or "partial_cmp" or "total_cmp" or "into" or "try_into" or "overflowing_add" or "overflowing_sub" or "overflowing_mul" or "sin_cos" or "to_le_bytes" or "to_be_bytes" or "to_ne_bytes" or "to_bits":
                return Some(null);

            case "count_ones" or "count_zeros" or "leading_zeros" or "trailing_zeros" or "ilog2" or "ilog10":
                return Some(Named("u32"));

            case "abs_diff" or "unsigned_abs":
                return Some(null);

            // A method a trait gives numbers can answer with anything at all.
            default:
                return Some(GiveTheirOwnType.Contains(call.Method) || call.Method.StartsWith("wrapping_", StringComparison.Ordinal) || call.Method.StartsWith("saturating_", StringComparison.Ordinal) ? type : null);
        }
    }

    /// <summary>The methods of a number that give one of the same type.</summary>
    private static readonly HashSet<string> GiveTheirOwnType = new(StringComparer.Ordinal)
    {
        "pow", "powi", "powf", "sqrt", "isqrt", "cbrt", "floor", "ceil", "round", "trunc", "fract", "signum", "rem_euclid", "div_euclid", "div_ceil", "next_multiple_of",
        "next_power_of_two", "clamp", "rotate_left", "rotate_right", "swap_bytes", "reverse_bits", "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "sinh", "cosh", "tanh",
        "exp", "exp2", "ln", "log", "log2", "log10", "hypot", "mul_add", "recip", "to_radians", "to_degrees", "copysign", "to_ascii_uppercase", "to_ascii_lowercase",
    };

    /// <summary>io::stdin().read_line(&amp;mut line): what is typed is put on the end of the text, which most programs start empty.</summary>
    private Worked? ReadLine(RustMethodCall call, Worked input, List<string> lent)
    {
        if (call.Arguments is not [RustUnary { Sign: RustSign.BorrowToChange, Operand: RustPath { Words: [var name] } }] || Lookup(name) is not { } line) return null;

        var read = new Name(call.Arguments[0].Span, line.Ir);
        _out.Add(new Evaluate(call.Span, AsWritten(Opaque.Of(call.Span, "a line read", input.Value, read), call.Span)));
        _out.Add(new Assign(call.Span, read, new Opaque(call.Span, RustForms.TypedText, [read])));
        lent.Clear();
        return new Worked(Opaque.Of(call.Span, "how much was read"), Named("Result", Size));
    }
}
