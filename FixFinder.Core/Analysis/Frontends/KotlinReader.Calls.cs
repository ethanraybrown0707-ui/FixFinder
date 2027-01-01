using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

internal sealed partial class KotlinReader
{
    // ---- when ----

    private void When(KotlinWhen choice, Destination to) => InScope(() =>
    {
        Worked? subject = null;
        if (choice.Subject is KotlinProperty property)
        {
            Local(property);
            subject = new Worked(new Name(property.NameSpan, Lookup(property.Name)!.Ir), Lookup(property.Name)!.Type);
        }
        else if (choice.Subject is KotlinExpr asked)
        {
            var worked = Value(asked, null);
            subject = worked with { Value = Held(worked.Value, asked.Span, worked.Type) };
        }

        Branches(choice, 0, subject, to);
    });

    private void Branches(KotlinWhen choice, int at, Worked? subject, Destination to)
    {
        if (at == choice.Branches.Count) return;

        var branch = choice.Branches[at];

        // A when that gives a value has a branch for whatever is asked, so the last one is reached with what is left.
        if (branch.IsElse || at == choice.Branches.Count - 1 && to is not Nowhere && branch.Guard is null)
        {
            InScope(() => Into(branch.Body, to));
            return;
        }

        Expr? test = null;
        foreach (var condition in branch.Conditions)
        {
            var one = Condition(condition, subject);
            test = test is null ? one : new Binary(branch.Conditions[0].Span, BinaryOperator.Or, test, one);
        }

        if (branch.Guard is { } guard) test = new Binary(guard.Span, BinaryOperator.And, test!, Value(guard, Truth).Value);
        var then = Collected(() => InScope(() => Into(branch.Body, to)));
        var otherwise = Collected(() => Branches(choice, at + 1, subject, to));
        _out.Add(new If(branch.Span, test!, then, otherwise) { TestsACase = subject is not null });
    }

    private Expr Condition(KotlinCondition condition, Worked? subject)
    {
        var span = condition.Span;
        if (subject is not { } about) return condition.Value is { } plain ? Value(plain, Truth).Value : Opaque.Of(span, "a test");
        if (condition.Type is { } type) return AsWritten(TypeTest(span, about.Value, type, condition.Sign == "!is"), span);
        if (condition.Sign is "in" or "!in") return HoldsValue(about, condition.Value!, condition.Sign == "!in", span).Value;
        return new Binary(span, BinaryOperator.Equal, about.Value, Value(condition.Value!, about.Type).Value);
    }

    // ---- Lambdas that run where they are written ----

    /// <summary>The functions of Kotlin's own that run the lambda they are given once, there and then, and what each hands it.</summary>
    private static bool RunsItsLambdaOnce(string name) => name is "let" or "also" or "run" or "apply" or "with";

    private static KotlinLambda? OnlyLambda(KotlinCall call) => call.Arguments is [.., { Value: KotlinLambda lambda }] ? lambda : null;

    /// <summary>Whether a lambda can be read as lines of the function it is in: nothing in it leaves the lambda alone by its label.</summary>
    private static bool CanBeReadHere(KotlinLambda lambda, string calledBy) =>
        !KotlinWalk.Within(lambda.Body).OfType<KotlinReturn>().Any(back => back.Label == calledBy) && !lambda.Parameters.Any(parameter => parameter.TakenApart is not null);

    private bool IsKotlins(string name) => declared.Functions(name, ofAType: false).Count == 0 && declared.Functions(name, ofAType: true).Count == 0 && Lookup(name) is null;

    private bool RunsHere(KotlinExpr expression) => expression switch
    {
        KotlinCall { Callee: KotlinName { Name: "run" }, Arguments: [{ Value: KotlinLambda lambda }] } => IsKotlins("run") && CanBeReadHere(lambda, "run"),
        KotlinCall { Callee: KotlinName { Name: "with" }, Arguments: [_, { Value: KotlinLambda lambda }] } => IsKotlins("with") && CanBeReadHere(lambda, "with"),
        KotlinDot { Selector: KotlinCall { Callee: KotlinName { Name: var name and not "with" }, Arguments: [{ Value: KotlinLambda lambda }] } } => RunsItsLambdaOnce(name) && IsKotlins(name) && CanBeReadHere(lambda, name),
        _ => false,
    };

    /// <summary>Reads a call as the lines it is, where Kotlin says what it does: repeat, forEach, let, require, error. False where it is a call like any other.</summary>
    private bool RunHere(KotlinCall call, Destination to)
    {
        if (call.Callee is not KotlinName { Name: var name } || !IsKotlins(name) || HasOwn(name)) return false;

        var span = call.Span;
        switch (name)
        {
            case "run" when RunsHere(call):
                InScope(() => Within(OnlyLambda(call)!.Body.Statements, to));
                return true;

            case "with" when RunsHere(call):
                var given = Value(call.Arguments[0].Value, null);
                AsThis(given with { Value = Held(given.Value, call.Arguments[0].Value.Span, given.Type) }, OnlyLambda(call)!, to);
                return true;

            case "repeat" when to is Nowhere && call.Arguments is [var times, { Value: KotlinLambda does }] && does.Parameters.Count <= 1:
                var count = Value(times.Value, Whole);
                var range = new Numbers(new Worked(Number(span, 0), Whole), count, false, false, null);
                LoopWithALambda(does, "repeat", label => Counted(span, label, does.NamesParameters ? does.Parameters[0].Name : "it", Whole, range, () => Within(does.Body.Statements, Dropped)));
                return true;

            case "require" or "check" when call.Arguments is [var asked, ..]:
                var holds = Value(asked.Value, Truth).Value;
                Refuse(span, new Unary(asked.Value.Span, UnaryOperator.Not, holds), name == "require" ? "IllegalArgumentException" : "IllegalStateException", call.Arguments.Count > 1 ? call.Arguments[1].Value : null);
                return true;

            case "error" when call.Arguments is [var why]:
                _out.Add(new Throw(span, AsWritten(new NewObject(span, IrType.Named("IllegalStateException"), [new Argument(null, Value(why.Value, Words).Value)]), span)));
                return true;

            case "TODO":
                _out.Add(new Throw(span, AsWritten(new NewObject(span, IrType.Named("NotImplementedError"), []), span)));
                return true;

            default:
                return false;
        }
    }

    /// <summary>Whether the class this is in, or one around it, has a function of this name, which is then the one called.</summary>
    private bool HasOwn(string name) => declared.Class(_context.Self) is { } self && self.Functions.Contains(name);

    private void Refuse(SourceSpan span, Expr where, string raises, KotlinExpr? says)
    {
        var does = Collected(() =>
        {
            Expr? message = null;
            if (says is KotlinLambda { Body.Statements: [KotlinExpr said] }) message = Value(said, Words).Value;
            _out.Add(new Throw(span, AsWritten(new NewObject(span, IrType.Named(raises), message is null ? [] : [new Argument(null, message)]), span)));
        });
        _out.Add(new If(span, where, does, []));
    }

    private bool RunHere(KotlinDot dot, Destination to)
    {
        if (dot.Selector is not KotlinCall { Callee: KotlinName { Name: var name } } call) return SafelyDropped(dot, to);

        var span = dot.Span;
        if (name is "forEach" or "forEachIndexed" && to is Nowhere && IsKotlins(name) && call.Arguments is [{ Value: KotlinLambda each }] && !dot.Safe)
        {
            var isIndexed = name == "forEachIndexed";
            if (each.Parameters.Count != (isIndexed ? 2 : each.NamesParameters ? 1 : 0) || isIndexed && each.Parameters.Any(parameter => parameter.TakenApart is not null)) return false;

            void Body() => Within(each.Body.Statements, Dropped);
            if (!isIndexed && Range(dot.Target) is { } range && each.Parameters is not [{ TakenApart: not null }])
            {
                LoopWithALambda(each, name, label => Counted(span, label, each.NamesParameters ? each.Parameters[0].Name : "it", null, range, Body));
                return true;
            }

            var items = Value(dot.Target, null);
            IReadOnlyList<KotlinParameter> names = each.Parameters is [{ TakenApart: { } parts } whole]
                ? [.. parts.Select(part => new KotlinParameter(whole.Span, part, null, null, null, false, null))]
                : each.NamesParameters ? each.Parameters : [new KotlinParameter(each.Span, "it", null, null, null, false, null)];
            LoopWithALambda(each, name, label => Walk(span, label, items, isIndexed, names, each.Parameters is [{ TakenApart: not null }], Body));
            return true;
        }

        if (!RunsHere(dot)) return SafelyDropped(dot, to);

        var lambda = OnlyLambda(call)!;
        var worked = Value(dot.Target, null);
        var value = worked with { Value = Held(worked.Value, dot.Target.Span, worked.Type), Type = dot.Safe ? NotNull(worked.Type) : worked.Type };
        void Does()
        {
            var gives = name is "let" or "run" ? to : Dropped;
            if (name is "run" or "apply") AsThis(value, lambda, gives);
            else
                InScope(() =>
                {
                    var called = lambda.NamesParameters ? lambda.Parameters[0].Name : "it";

                    // it is another name for the variable it is handed, unless that is given another value while it is in use.
                    if (value.Value is Name { Identifier: var held } && !KotlinWalk.Within(lambda.Body).Any(part => part is KotlinAssign { Target: KotlinName { Name: var given } } && Lookup(given)?.Ir == held))
                        _scopes[^1][called] = new Variable(held, value.Type, false);
                    else
                        _out.Add(new Declare(lambda.Span, Declare(called, value.Type, false), KotlinDeclared.Ir(value.Type), value.Value) { Constant = true });
                    Within(lambda.Body.Statements, gives);
                });

            if (name is "also" or "apply" && to is not Nowhere) Give(span, value, to);
        }

        if (!dot.Safe)
        {
            Does();
            return true;
        }

        _out.Add(new If(span, IsThere(value.Value, dot.Target.Span), Collected(Does), Collected(() => { if (to is not Nowhere) Give(span, new Worked(Null(span), null), to); })));
        return true;
    }

    /// <summary>name?.show() on a line of its own: it is done where the value is there, and nothing is where it is not.</summary>
    private bool SafelyDropped(KotlinDot dot, Destination to)
    {
        if (!dot.Safe || to is not Nowhere) return false;

        var target = Value(dot.Target, null);
        var value = Held(target.Value, dot.Target.Span, target.Type);
        var does = Collected(() => Give(dot.Span, Selected(new Worked(value, NotNull(target.Type)), dot.Selector, dot.Span), Dropped));
        _out.Add(new If(dot.Span, IsThere(value, dot.Target.Span), does, []));
        return true;
    }

    private void AsThis(Worked value, KotlinLambda lambda, Destination to)
    {
        _receivers.Add(value);
        try
        {
            InScope(() => Within(lambda.Body.Statements, to));
        }
        finally
        {
            _receivers.RemoveAt(_receivers.Count - 1);
        }
    }

    /// <summary>A loop whose body is a lambda: return@forEach goes on with the next item, from inside another loop too.</summary>
    private void LoopWithALambda(KotlinLambda lambda, string calledBy, Action<string?> read)
    {
        var goesOn = KotlinWalk.Within(lambda.Body).OfType<KotlinReturn>().Any(back => back.Label == calledBy);
        var label = goesOn ? MadeNames.For(calledBy, _made++) : null;
        _context.Leaving.Add((calledBy, span => new Continue(span, label)));
        read(label);
        _context.Leaving.RemoveAt(_context.Leaving.Count - 1);
    }

    // ---- Lambdas kept for later ----

    private string NameOfTheLambda(SourceSpan span)
    {
        var name = $"lambda at line {span.Line}";
        for (var again = 2; !_lambdas.Add(name); again++) name = $"lambda at line {span.Line} ({again})";
        return name;
    }

    private Worked LambdaValue(KotlinLambda lambda)
    {
        HoldWhatIsChangedIn(lambda.Body);
        IReadOnlyList<KotlinParameter> parameters = lambda.NamesParameters ? lambda.Parameters : [new KotlinParameter(lambda.Span, "it", null, null, null, false, null)];
        ReadInside(parameters, lambda.Body, NameOfTheLambda(lambda.Span), lambda.Span, null, givesItsBody: true);

        // A return that names no lambda leaves the function around it, if what this is handed to runs it: lock.withLock { if (done) return false }.
        foreach (var back in KotlinWalk.LeavingFrom(lambda.Body))
        {
            var given = back.Value switch
            {
                null or KotlinName { Name: "Unit" } => null,
                KotlinConstant constant => ConstantValue(constant, _context.Gives).Value,
                var worked => Opaque.Of(worked.Span, "what a lambda gives back"),
            };
            _out.Add(new If(back.Span, Opaque.Of(back.Span, "whether the lambda is run"), [new Return(back.Span, given)], []));
        }

        return Unknown(lambda.Span, "lambda expression");
    }

    /// <summary>A lambda, or a function written inside another: it can see and change the variables of the function it is in.</summary>
    private void ReadInside(IReadOnlyList<KotlinParameter> given, KotlinExpr? body, string name, SourceSpan span, KotlinType? gives, bool givesItsBody)
    {
        var (context, output) = (_context, _out);
        _context = new Context { Name = name, Around = context, Self = context.Self, Of = context.Of, Gives = gives };
        _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
        _out = [];
        var parameters = given.Select(each =>
        {
            if (each.TakenApart is not { } parts) return Parameter(each);
            var whole = MadeNames.For("given", _made++);
            TakeApart(parts, new Name(each.Span, whole), each.Type, each.Span, changes: false);
            return new IrParameter(each.Span, whole, KotlinDeclared.Ir(each.Type));
        }).ToList();
        if (body is not null) Into(body, givesItsBody ? ToTheCaller : Dropped);

        var read = new IrFunction(span, name, null, parameters, KotlinDeclared.Ir(gives), _out) { EnclosedBy = context.Name, AddressTaken = [.. _context.Held] };
        (_context, _out) = (context, output);
        _scopes.RemoveAt(_scopes.Count - 1);

        var own = IrWalk.LocalNames(read, assigningDeclares: false);
        _functions.Add(read with
        {
            OuterNames = [.. IrWalk.Statements(read.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names).Where(each => each != "this" && !own.Contains(each)).Distinct(StringComparer.Ordinal)],
        });
    }

    /// <summary>Notes every variable of the function around it that code kept for later gives a value or changes what is in.</summary>
    private void HoldWhatIsChangedIn(KotlinExpr? body)
    {
        foreach (var part in KotlinWalk.Within(body))
        {
            var changed = part switch
            {
                KotlinAssign assign => RootOf(assign.Target),
                KotlinUnary { Sign: "++" or "--" } step => RootOf(step.Operand),
                KotlinDot { Selector: KotlinCall { Callee: KotlinName { Name: var method } } } call when ChangesWhatItIsAskedOf(method) => RootOf(call.Target),
                _ => null,
            };
            if (changed is not null && Lookup(changed) is { } variable) Hold(variable.Ir);
        }
    }

    private static bool ChangesWhatItIsAskedOf(string method) => method is
        "add" or "addAll" or "addFirst" or "addLast" or "remove" or "removeAt" or "removeAll" or "removeIf" or "removeFirst" or "removeLast" or "removeFirstOrNull" or "removeLastOrNull" or "retainAll" or
        "clear" or "set" or "put" or "putAll" or "putIfAbsent" or "getOrPut" or "sort" or "sortBy" or "sortDescending" or "sortByDescending" or "sortWith" or "reverse" or "shuffle" or "fill" or
        "append" or "appendLine" or "insert" or "deleteAt" or "setLength" or "merge" or "compute" or "computeIfAbsent" or "computeIfPresent" or "push" or "pop" or "poll" or "offer";

    private static string? RootOf(KotlinExpr place) => place switch
    {
        KotlinName name => name.Name,
        KotlinIndex element => RootOf(element.Target),
        KotlinDot dot => RootOf(dot.Target),
        KotlinUnary { Sign: "!!" } said => RootOf(said.Operand),
        _ => null,
    };

    /// <summary>object : Listener { ... }, a class of one, made there and then.</summary>
    private Worked MadeObject(KotlinClass made)
    {
        foreach (var member in made.Members) HoldWhatIsChangedIn(member switch { KotlinFunction function => function.Body, KotlinStart start => start.Body, _ => null });

        var around = _aroundTheObject;
        _aroundTheObject = [.. around, .. _scopes.SelectMany(scope => scope.Keys)];
        ReadClass(made);
        _aroundTheObject = around;
        return Unknown(made.Span, "an object made here") with { Type = made.Above is [{ Type: { } above }, ..] ? above : null };
    }

    // ---- Calls ----

    private List<Argument> Arguments(IReadOnlyList<KotlinArgument> arguments, IReadOnlyList<KotlinParameter>? wanted = null)
    {
        var values = InOrder([.. arguments.Select((argument, at) => (Func<Worked>)(() =>
            Value(argument.Value, (argument.Name is { } name ? wanted?.FirstOrDefault(parameter => parameter.Name == name) : wanted?.ElementAtOrDefault(at)) is { TakesMany: false } parameter ? parameter.Type : null)))]);
        return [.. arguments.Select((argument, at) => new Argument(argument.Name, argument.IsSpread ? Opaque.Of(argument.Value.Span, "all of them", values[at].Value) : values[at].Value))];
    }

    private List<Expr> Items(KotlinCall call, KotlinType? expected) => [.. InOrder([.. call.Arguments.Select(argument => (Func<Worked>)(() => Value(argument.Value, expected)))]).Select(item => item.Value)];

    private KotlinType? SharedType(KotlinCall call, KotlinType? expected)
    {
        if (call.Types is [var said]) return said;
        if (expected is not null) return expected;

        var types = call.Arguments.Select(argument => argument.Value switch
        {
            KotlinConstant constant => TypeOf(constant),
            KotlinText => Words,
            KotlinUnary { Sign: "-", Operand: KotlinConstant constant } => TypeOf(constant),
            KotlinName name => Lookup(name.Name)?.Type,
            KotlinCall { Callee: KotlinName { Name: var made } } when declared.Class(made) is not null => Named(made),
            _ => null,
        }).ToList();
        var mayBeNull = types.Any(type => type is { Nullable: true });
        var kinds = types.Where(type => type is not { Name: "Nothing" }).ToList();
        if (kinds.Count == 0 || kinds.Any(type => type is null || type.Name != kinds[0]!.Name || type.Arguments.Count > 0)) return null;
        return mayBeNull ? OrNull(kinds[0]) : NotNull(kinds[0]);
    }

    private Worked CallValue(KotlinCall call, KotlinType? expected)
    {
        var span = call.Span;
        if (call.Callee is not KotlinName { Name: var name })
        {
            var callee = Value(call.Callee, null).Value;
            return new Worked(Opaque.Of(span, "a call of a value", [callee, .. Arguments(call.Arguments).Select(argument => argument.Value)]), null);
        }

        if (Lookup(name) is { } variable) return new Worked(new Call(span, new Name(call.Callee.Span, variable.Ir), Arguments(call.Arguments)), null);

        if (_aroundTheObject.Contains(name)) return new Worked(Opaque.Of(span, "a call of a value", [.. Arguments(call.Arguments).Select(argument => argument.Value)]), null);

        for (var i = _receivers.Count - 1; i >= 0; i--)
        {
            if (declared.Class(_receivers[i].Type?.Name) is { } known && !known.Functions.Contains(name)) continue;
            if (declared.Class(_receivers[i].Type?.Name) is not null || IsKotlins(name) && !HasOwn(name) && declared.Class(name) is null && !char.IsUpper(name[0])) return MethodValue(_receivers[i], name, call, span);

            // generator.run { generateKeyPair() } runs the generator's where it has one, before the program's own of that name.
            if (MayHaveItsOwn(_receivers[i].Type, name)) return new Worked(Opaque.Of(span, "a call of a value", [.. Arguments(call.Arguments).Select(argument => argument.Value)]), null);
        }

        // A class's own function comes before one of the same name outside it.
        if (declared.Class(_context.Self) is { } self && self.Functions.Contains(name))
        {
            var own = self.Functions[name].ToList();
            return new Worked(new Call(span, new Member(span, new Name(span, "this"), name), Arguments(call.Arguments, own is [var only] ? only.Parameters : null)), own is [var one] ? GivenBy(one) : null);
        }

        if (declared.Functions(name, ofAType: false) is { Count: > 0 } free)
            return new Worked(new Call(span, new Name(call.Callee.Span, name), Arguments(call.Arguments, free is [var only] ? only.Parameters : null)), free is [var one] ? GivenBy(one) : null);

        // fun Int.stepped(by: Int), called by its name alone where there is an Int to ask it of: this is handed over unwritten.
        if (declared.Functions(name, ofAType: true) is { Count: > 0 } added)
        {
            var asked = _receivers.Count > 0 ? _receivers[^1] : new Worked(new Name(span, "this"), _context.Of ?? (_context.Self is { } within ? Named(within) : null));
            return !MayHaveItsOwn(asked.Type, name) && Fitting(added, asked.Type, call) is { } extension
                ? new Worked(new Call(span, new Name(call.Callee.Span, name), [new Argument(null, asked.Value), .. Arguments(call.Arguments, extension.Parameters)]), GivenBy(extension))
                : new Worked(Opaque.Of(span, "a call of a value", [.. Arguments(call.Arguments).Select(argument => argument.Value)]), null);
        }

        if (declared.Class(name) is { } type)
            return new Worked(new NewObject(span, IrType.Named(name), Arguments(call.Arguments, type.Class.Parameters)), Named(name, [.. call.Types]));

        return Kotlins(name, call, expected) ?? (char.IsUpper(name[0])
            ? new Worked(new NewObject(span, IrType.Named(name), Arguments(call.Arguments)), Named(name, [.. call.Types]))
            : new Worked(new Call(span, new Name(call.Callee.Span, name), Arguments(call.Arguments)), null));
    }

    /// <summary>What a function of the program's own gives: nothing where it is written with braces and says nothing of it.</summary>
    private static KotlinType? GivenBy(KotlinFunction function) => function.Gives ?? (function.GivesItsBody ? null : NoValue);

    /// <summary>What the functions Kotlin's own library has for making collections, choosing numbers and reading lines give.</summary>
    private Worked? Kotlins(string name, KotlinCall call, KotlinType? expected)
    {
        var span = call.Span;
        var item = expected is { Arguments: [var held] } ? held : null;
        switch (name)
        {
            case "listOf" or "mutableListOf" or "arrayListOf" or "arrayOf" or "setOf" or "mutableSetOf" or "hashSetOf" or "linkedSetOf" or "emptyList" or "emptySet" or "emptyArray"
                when call.Arguments.All(argument => !argument.IsSpread && argument.Name is null):
                var isASet = name.Contains("Set", StringComparison.Ordinal);
                var isAnArray = name is "arrayOf" or "emptyArray";
                var type = SharedType(call, item);
                var kind = isASet ? "Set" : isAnArray ? "Array" : name is "mutableListOf" or "arrayListOf" ? "MutableList" : "List";
                if (name is "mutableSetOf" or "hashSetOf" or "linkedSetOf") kind = "MutableSet";
                return new Worked(new CollectionLiteral(span, isASet ? CollectionKind.Set : isAnArray ? CollectionKind.Array : CollectionKind.List, Items(call, type)), type is null ? Named(kind) : Named(kind, type));

            case "intArrayOf" or "longArrayOf" or "doubleArrayOf" or "floatArrayOf" or "booleanArrayOf" or "charArrayOf" or "shortArrayOf" or "byteArrayOf"
                when call.Arguments.All(argument => !argument.IsSpread):
                var numbers = Named(char.ToUpperInvariant(name[0]) + name[1..^2]);
                return new Worked(new CollectionLiteral(span, CollectionKind.Array, Items(call, ItemOf(numbers))), numbers);

            case "IntArray" or "LongArray" or "DoubleArray" or "FloatArray" or "BooleanArray" or "CharArray" or "ShortArray" or "ByteArray" when call.Arguments is [var room, ..]:
                return new Worked(MadeArray(span, ItemOf(Named(name)), room.Value, call.Arguments.ElementAtOrDefault(1)?.Value), Named(name));

            case "Array" or "List" or "MutableList" when call.Arguments is [var many, var each]:
                var made = call.Types is [var saidType] ? saidType : item;
                return new Worked(MadeArray(span, made, many.Value, each.Value), made is null ? Named(name) : Named(name, made));

            case "arrayOfNulls" when call.Arguments is [var nulls]:
                return new Worked(MadeArray(span, OrNull(call.Types.FirstOrDefault()), nulls.Value, null), call.Types is [var each1] ? Named("Array", OrNull(each1)!) : Named("Array"));

            case "ArrayList" or "ArrayDeque" or "HashSet" or "LinkedHashSet" when call.Arguments.Count == 0:
                var list = call.Types is [var saidItem] ? saidItem : item;
                return new Worked(new CollectionLiteral(span, name.EndsWith("Set", StringComparison.Ordinal) ? CollectionKind.Set : CollectionKind.List, []), list is null ? Named(name) : Named(name, list));

            case "mapOf" or "mutableMapOf" or "hashMapOf" or "linkedMapOf" or "emptyMap" or "HashMap" or "LinkedHashMap"
                when call.Arguments.All(argument => argument.Value is KotlinBinary { Sign: "to" }):
                var pairs = call.Arguments.Select(argument => (KotlinBinary)argument.Value).ToList();
                var places = InOrder([.. pairs.SelectMany(pair => new Func<Worked>[] { () => Value(pair.Left, null), () => Value(pair.Right, null) })]);
                var called = name is "mapOf" or "emptyMap" ? "Map" : name is "HashMap" or "LinkedHashMap" ? name : "MutableMap";
                var types = call.Types is [var keySaid, var valueSaid] ? (keySaid, valueSaid) : expected is { Arguments: [var keyWanted, var valueWanted] } ? (keyWanted, valueWanted) : (One(places.Where((_, at) => at % 2 == 0)), One(places.Where((_, at) => at % 2 == 1)));
                return new Worked(new CollectionLiteral(span, CollectionKind.Dictionary, [.. places.Where((_, at) => at % 2 == 1).Select(place => place.Value)], [.. places.Where((_, at) => at % 2 == 0).Select(place => place.Value)]),
                    types is ({ } key, { } value) ? Named(called, key, value) : Named(called));

            case "readln" when call.Arguments.Count == 0:
                return new Worked(new Call(span, new Name(span, name), []), Words);

            case "readLine" or "readlnOrNull" when call.Arguments.Count == 0:
                return new Worked(new Call(span, new Name(span, name), []), OrNull(Words));

            case "maxOf" or "minOf" when call.Arguments is [{ Value: not KotlinLambda }, { Value: not KotlinLambda }]:
                return Chosen(span, name[..3], call);

            case "max" or "min" or "abs" when call.Arguments.Count is 1 or 2 && Brings("kotlin.math", name):
                return Chosen(span, name, call);

            case "sqrt" or "floor" or "ceil" or "round" or "pow" or "sin" or "cos" or "tan" or "ln" or "log10" or "exp" when Brings("kotlin.math", name):
                return new Worked(new Call(span, new Member(span, new Name(span, "Math"), name), Arguments(call.Arguments)), Fraction);

            case "buildString" when OnlyLambda(call) is not null:
                return new Worked(new Call(span, new Name(span, name), Arguments(call.Arguments)), Words);

            case "requireNotNull" or "checkNotNull" when call.Arguments is [var asked, ..]:
                var worked = Value(asked.Value, null);
                var there = Held(worked.Value, asked.Value.Span, worked.Type);
                Refuse(span, IsNull(there, asked.Value.Span), name == "requireNotNull" ? "IllegalArgumentException" : "IllegalStateException", call.Arguments.Count > 1 ? call.Arguments[1].Value : null);
                return new Worked(there, NotNull(worked.Type));

            case "error" or "TODO":
                RunHere(call, Dropped);
                return new Worked(Opaque.Of(span, "never given"), Never);

            case "exitProcess":
                _out.Add(new Evaluate(span, AsWritten(new Call(span, new Name(span, name), Arguments(call.Arguments)), span)));
                return new Worked(Opaque.Of(span, "never given"), Never);

            default:
                return null;
        }
    }

    private static KotlinType? One(IEnumerable<Worked> places)
    {
        var types = places.Select(place => place.Type).ToList();
        return types.Count > 0 && types.All(type => type is { Arguments.Count: 0, Nullable: false } && type.Name == types[0]!.Name) ? types[0] : null;
    }

    private bool Brings(string from, string name) => broughtIn.Any(each => each.Path == $"{from}.{name}" || each.Name == "*" && each.Path.StartsWith(from, StringComparison.Ordinal));

    private Worked Chosen(SourceSpan span, string which, KotlinCall call)
    {
        var values = InOrder([.. call.Arguments.Select(argument => (Func<Worked>)(() => Value(argument.Value, null)))]);
        var type = values is [var one, var two] ? TypeOfTheAnswer(one.Type, two.Type) : values[0].Type;
        return new Worked(new Call(span, new Member(span, new Name(span, "Math"), which), [.. values.Select(value => new Argument(null, value.Value))]), type);
    }

    /// <summary>IntArray(5), Array(5) { 0 }: an array of so many items, each what the lambda gives for its place.</summary>
    private NewObject MadeArray(SourceSpan span, KotlinType? item, KotlinExpr many, KotlinExpr? each)
    {
        var values = InOrder(each is null ? [() => Value(many, Whole)] : [() => Value(many, Whole), () => Value(each, null)]);
        return new NewObject(span, IrType.Named("array", KotlinDeclared.Ir(item)), [new Argument(null, values[0].Value)]);
    }

    /// <summary>A call of one of a value's functions: one the program declares for its class, one Kotlin's library has, or one that is not known.</summary>
    private Worked MethodValue(Worked target, string name, KotlinCall call, SourceSpan span)
    {
        var type = target.Type;
        if (declared.Class(type?.Name) is { } known && known.Functions.Contains(name))
        {
            var own = known.Functions[name].ToList();
            return new Worked(new Call(span, new Member(span, target.Value, name), Arguments(call.Arguments, own is [var only] ? only.Parameters : null)), own is [var one] ? GivenBy(one) : null);
        }

        if (target.Value is Name { Identifier: var holder } && declared.Class(holder) is { } shared && Lookup(holder) is null)
            return new Worked(new Call(span, new Member(span, target.Value, name), Arguments(call.Arguments)), shared.Functions[name].ToList() is [var one] ? GivenBy(one) : null);

        // fun String.shout() is a function handed the text it is asked of.
        if (declared.Functions(name, ofAType: true) is { Count: > 0 } added && Fitting(added, type, call) is { } extension)
            return new Worked(new Call(span, new Name(span, name), [new Argument(null, target.Value), .. Arguments(call.Arguments, extension.Parameters)]), GivenBy(extension));

        if (LibraryMethod(target, name, call, span) is { } library) return library;
        return new Worked(new Call(span, new Member(span, target.Value, name), Arguments(call.Arguments)), LibraryGives(type, name));
    }

    private static KotlinFunction? Fitting(IReadOnlyList<KotlinFunction> added, KotlinType? type, KotlinCall call) =>
        added.Where(function => type is not null && function.Of!.Name == type.Name && Takes(function, call)).ToList() is [var one] ? one : null;

    private static bool Takes(KotlinFunction function, KotlinCall call) =>
        call.Arguments.Count >= function.Parameters.Count(parameter => parameter is { Usual: null, TakesMany: false }) &&
        (call.Arguments.Count <= function.Parameters.Count || function.Parameters.Any(parameter => parameter.TakesMany));

    /// <summary>
    /// Whether a type may have a function of this name itself, which Kotlin then runs rather than one added to it: a class of the program
    /// that has one or is made from another, a type from elsewhere, or a number, a text or a collection asked for what each of them has.
    /// </summary>
    private bool MayHaveItsOwn(KotlinType? type, string name) => type switch
    {
        null => true,
        { Name: var own } when declared.Class(own) is { } known => known.Functions.Contains(name) || known.Class.Above.Count > 0,
        { Name: "Int" or "Long" or "Short" or "Byte" or "Double" or "Float" or "Boolean" or "Char" or "String" or "StringBuilder" } or { Name: "List" or "Set" or "Map" or "Array" or "IntArray" } or
            { Name: "MutableList" or "MutableSet" or "MutableMap" or "ArrayList" or "HashMap" or "HashSet" } => TheirOwn.Contains(name),
        _ => true,
    };

    private static readonly HashSet<string> TheirOwn = new(StringComparer.Ordinal)
    {
        "plus", "minus", "times", "div", "rem", "inc", "dec", "unaryPlus", "unaryMinus", "rangeTo", "rangeUntil", "compareTo", "equals", "hashCode", "toString", "not", "and", "or", "xor", "inv", "shl", "shr", "ushr",
        "toByte", "toShort", "toInt", "toLong", "toFloat", "toDouble", "toChar", "get", "set", "subSequence", "contains", "containsAll", "containsKey", "containsValue", "getOrDefault", "forEach", "indexOf",
        "lastIndexOf", "isEmpty", "iterator", "listIterator", "subList", "stream", "parallelStream", "spliterator", "toArray", "clone",
        "add", "addAll", "addFirst", "addLast", "remove", "removeAll", "removeAt", "removeFirst", "removeLast", "removeIf", "retainAll", "clear", "put", "putAll", "putIfAbsent", "replace", "replaceAll", "sort",
        "compute", "computeIfAbsent", "computeIfPresent", "merge", "getFirst", "getLast", "reversed", "append", "insert", "delete", "deleteAt", "deleteCharAt", "setCharAt", "setLength", "reverse", "charAt", "substring",
        "ensureCapacity", "trimToSize", "capacity",
    };

    /// <summary>What Kotlin's library says a value's function gives, written in the IR's own terms where it has them.</summary>
    private Worked? LibraryMethod(Worked target, string name, KotlinCall call, SourceSpan span)
    {
        var type = target.Type;
        var given = call.Arguments;
        switch (name)
        {
            case "count" when given.Count == 0 && HasALength(type):
                return new Worked(LengthOf(span, target.Value), Whole);
            case "isEmpty" when given.Count == 0 && HasALength(type):
                return new Worked(new Binary(span, BinaryOperator.Equal, LengthOf(span, target.Value), Number(span, 0)), Truth);
            case "isNotEmpty" when given.Count == 0 && HasALength(type):
                return new Worked(new Binary(span, BinaryOperator.Greater, LengthOf(span, target.Value), Number(span, 0)), Truth);
            case "get" when given is [var place] && (IsAList(type) || IsText(type)):
                return ElementOf(target, Value(place.Value, Whole), span);
            case "getOrNull" or "elementAtOrNull" when given is [var maybe] && IsAList(type):
                return new Worked(Opaque.Of(span, "the item there or null", target.Value, Value(maybe.Value, Whole).Value), OrNull(ItemOf(type)));
            case "equals" when given is [var other]:
                return new Worked(new Binary(span, BinaryOperator.Equal, target.Value, Value(other.Value, null).Value), Truth);
            case "contains" when given is [var sought] && (IsAList(type) || IsASet(type) || IsText(type)):
                return new Worked(new Binary(span, BinaryOperator.In, Value(sought.Value, null).Value, target.Value), Truth);
            case "toInt" or "toLong" or "toDouble" or "toFloat" or "toShort" or "toByte" when given.Count == 0 && (IsWhole(type) || IsReal(type)):
                var wanted = Named(name[2..]);
                return new Worked(new Cast(span, KotlinDeclared.Ir(wanted), target.Value), wanted);
            case "createTempFile" when target is { Type: null, Value: Name { Identifier: "File" } } && declared.Class("File") is null:
                return new Worked(new Call(span, new Member(span, target.Value, name), Arguments(given)), Named("File"));
            case "bufferedReader" or "bufferedWriter" or "printWriter" or "inputStream" or "outputStream" when type is { Name: "File", Nullable: false } && declared.Class("File") is null:
                var (opens, putRound) = name switch { "bufferedReader" => ("FileReader", "BufferedReader"), "bufferedWriter" => ("FileWriter", "BufferedWriter"), "printWriter" => ("FileWriter", "PrintWriter"), "inputStream" => ("FileInputStream", null), _ => ("FileOutputStream", (string?)null) };
                var file = new NewObject(span, IrType.Named(opens), [new Argument(null, target.Value)]);
                return new Worked(putRound is null ? file : new NewObject(span, IrType.Named(putRound), [new Argument(null, file)]), Named(putRound ?? opens));
            case "coerceAtLeast" or "coerceAtMost" when given is [var limit] && (IsWhole(type) || IsReal(type)):
                return new Worked(new Call(span, new Member(span, new Name(span, "Math"), name == "coerceAtLeast" ? "max" : "min"), [new Argument(null, target.Value), new Argument(null, Value(limit.Value, type).Value)]), type);
            default:
                return null;
        }
    }

    /// <summary>The type a function of Kotlin's library gives, where that does not hang on the lambda it is handed.</summary>
    private static KotlinType? LibraryGives(KotlinType? type, string name)
    {
        if (type is { Nullable: true }) type = null;
        var item = ItemOf(type);
        var isACollection = IsAList(type) || IsASet(type) || type is { Name: "Collection" };
        return name switch
        {
            "toString" => Words,
            "toInt" when IsText(type) => Whole,
            "toLong" when IsText(type) => LongWhole,
            "toDouble" when IsText(type) => Fraction,
            "toIntOrNull" when IsText(type) => OrNull(Whole),
            "toLongOrNull" when IsText(type) => OrNull(LongWhole),
            "toDoubleOrNull" when IsText(type) => OrNull(Fraction),
            "trim" or "uppercase" or "lowercase" or "substring" or "replace" or "reversed" or "take" or "drop" or "takeLast" or "dropLast" or "removePrefix" or "removeSuffix" or "padStart" or "padEnd" or "repeat" or
                "substringBefore" or "substringAfter" or "substringBeforeLast" or "substringAfterLast" or "filter" when IsText(type) => Words,
            "split" or "lines" or "chunked" when IsText(type) => Named("List", Words),
            "indexOf" or "lastIndexOf" or "indexOfFirst" or "indexOfLast" or "compareTo" or "hashCode" or "count" => Whole,
            "startsWith" or "endsWith" or "contains" or "isBlank" or "isNotBlank" or "any" or "all" or "none" or "containsKey" or "containsValue" or "isDigit" or "isLetter" or "isWhitespace" => Truth,
            "first" or "last" or "single" or "random" or "max" or "min" or "removeAt" or "removeFirst" or "removeLast" when isACollection => item,
            "firstOrNull" or "lastOrNull" or "singleOrNull" or "maxOrNull" or "minOrNull" or "find" or "findLast" or "maxByOrNull" or "minByOrNull" or "removeFirstOrNull" or "removeLastOrNull" when isACollection => OrNull(item),
            "filter" or "filterNot" or "sorted" or "sortedDescending" or "sortedBy" or "sortedByDescending" or "reversed" or "take" or "drop" or "takeLast" or "dropLast" or "takeWhile" or "dropWhile" or "distinct" or "toList" or "shuffled"
                when isACollection => item is null ? Named("List") : Named("List", item),
            "toMutableList" when isACollection => item is null ? Named("MutableList") : Named("MutableList", item),
            "toSet" when isACollection => item is null ? Named("Set") : Named("Set", item),
            "map" or "mapIndexed" or "mapNotNull" or "flatMap" or "zip" or "chunked" or "windowed" when isACollection => Named("List"),
            "sum" when item is not null && (IsWhole(item) || IsReal(item)) => item.Name is "Short" or "Byte" ? Whole : item,
            "average" when isACollection => Fraction,
            "joinToString" => Words,
            "getValue" when IsAMap(type) && type!.Arguments is [_, var held] => held,
            "get" or "remove" or "put" when IsAMap(type) && type!.Arguments is [_, var held] => OrNull(held),
            "getOrDefault" or "getOrElse" or "getOrPut" when IsAMap(type) && type!.Arguments is [_, var held] => held,
            _ => null,
        };
    }
}
