using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Turns a PHP file's syntax tree into the IR: the file's own code, each function, and each class with its methods, with every
/// closure a function of its own.
/// </summary>
/// <remarks>
/// Every rule kept here was seen in PHP 8.4.29. An array is a value: giving it to another variable, or to a function, gives a copy,
/// so <c>$items[] = 5</c> is read as $items being given another array. A variable that something else can reach - one bound with
/// <c>&amp;</c>, one that is <c>global</c> or <c>static</c>, one a closure uses by reference - is taken to change at any time.
/// </remarks>
internal sealed partial class PhpReader(string file, string text, PhpDeclared declared)
{
    /// <summary>The function, method, closure or file being read.</summary>
    private sealed class Code(string? owner, bool inATrait = false)
    {
        public bool InATrait => inATrait;

        /// <summary>The class whose code it is, for self and static.</summary>
        public string? Owner => owner;

        /// <summary>Variables something other than this code can change, or read when it ends.</summary>
        public HashSet<string> Shared { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether something here can change any variable at all: extract, eval, a file read in.</summary>
        public bool AnyVariable { get; set; }

        /// <summary>Whether its steps cannot be followed in the order they are written: it has a goto.</summary>
        public bool Jumps { get; set; }

        public bool Yields { get; set; }

        /// <summary>The loops and switches around the statement being read, the innermost first.</summary>
        public Stack<Round> Around { get; } = [];
    }

    /// <summary>A loop or a switch, and the name it is given when a break or continue from further in leaves it.</summary>
    private sealed class Round(bool isSwitch, string label)
    {
        public bool IsSwitch => isSwitch;
        public string Label => label;
        public bool IsNamed { get; set; }
    }

    private readonly SourceLines _lines = new(text);
    private readonly List<IrFunction> _functions = [];
    private readonly List<IrClass> _classes = [];
    private readonly Dictionary<string, string> _brought = new(StringComparer.OrdinalIgnoreCase);
    private Code _code = new(null);
    private string _enclosing = IrFunction.ModuleBody;
    private int _made;

    public (IReadOnlyList<IrFunction> Functions, IReadOnlyList<IrClass> Classes) ReadFile(IReadOnlyList<PhpStatement> statements, IReadOnlyList<PhpItemDeclared> alsoDeclared)
    {
        foreach (var use in PhpWalk.Statements(statements).OfType<PhpDeclareItem>().Select(each => each.Item).Concat(alsoDeclared).OfType<PhpUse>().Where(use => use.What == ""))
            _brought[use.Name] = use.Path[(use.Path.LastIndexOf('\\') + 1)..];

        var whole = new SourceSpan(file, 1, 0, _lines.Count, 0);
        var body = Read(new Code(null), statements, whole, out var code);
        _functions.Insert(0, new IrFunction(whole, IrFunction.ModuleBody, null, [], IrType.Unknown, body)
        {
            OuterNames = [.. code.Shared.Union(declared.Globals)],
        });
        return (_functions, _classes);
    }

    // ---- Functions and classes ----

    private List<Stmt> Read(Code code, IReadOnlyList<PhpStatement> statements, SourceSpan span, out Code read)
    {
        var before = _code;
        _code = code;
        var body = Statements(statements);
        if (code.Jumps) body = [new OpaqueStmt(span, "code with a goto in it", [], [])];
        if (code.AnyVariable) code.Shared.UnionWith(NamesIn(body));
        _code = before;
        read = code;
        return body;
    }

    private static IEnumerable<string> NamesIn(IReadOnlyList<Stmt> body) =>
        IrWalk.Statements(body).SelectMany(statement => IrWalk.GivenBy(statement).Concat(IrWalk.Expressions(statement).SelectMany(IrWalk.Names))).Where(name => name.StartsWith('$'));

    private IrFunction Function(PhpFunction function, string? owner, string? enclosedBy, IReadOnlyList<(string Name, bool ByReference)>? uses = null, bool inATrait = false)
    {
        var code = new Code(owner, inATrait || _code.InATrait);
        var (before, around) = (_enclosing, _code);
        _enclosing = owner is null ? function.Name : $"{owner}.{function.Name}";

        var parameters = function.Parameters.Select(Parameter).ToList();
        var body = Read(code, function.Body ?? [], function.Span, out _);

        // __construct(private int $size) gives the object's own $size what it is called with, before anything else.
        var promoted = function.Parameters.Where(parameter => parameter.IsAProperty)
            .Select(parameter => (Stmt)new Assign(parameter.Span, new Member(parameter.Span, new Name(parameter.Span, "this"), PhpForms.PropertyName(parameter.Name)), new Name(parameter.Span, "$" + parameter.Name)));
        var held = (uses ?? []).Select(use => "$" + use.Name).ToList();
        body = [.. promoted, .. held.Count == 0 ? Array.Empty<Stmt>() : [new OpaqueStmt(function.Span, "what a closure was made with", held, [])], .. body];

        code.Shared.UnionWith((uses ?? []).Where(use => use.ByReference).Select(use => "$" + use.Name));
        code.Shared.UnionWith(function.Parameters.Where(parameter => parameter.ByReference).Select(parameter => "$" + parameter.Name));
        if (code.AnyVariable) code.Shared.UnionWith(parameters.Select(parameter => parameter.Name));

        _enclosing = before;
        _code = around;
        return new IrFunction(function.Span, function.Name, owner, parameters, TypeOf(function.Returns), body)
        {
            IsStatic = function.IsStatic,
            IsConstructor = owner is not null && PhpDeclared.Same(function.Name, "__construct"),
            IsGenerator = code.Yields,
            EnclosedBy = enclosedBy,
            OuterNames = [.. code.Shared],
        };
    }

    private IrParameter Parameter(PhpParameter parameter)
    {
        var type = parameter.TakesTheRest ? IrType.Named(ArrayType) : TypeOf(parameter.Type);
        var starting = parameter.Default is { } written ? Value(written) : null;

        // function show(string $name = null) may be given null, whatever its type says.
        if (starting is Literal { Kind: LiteralKind.Null }) type = type with { Nullable = true };
        return new IrParameter(parameter.Span, "$" + parameter.Name, type, starting, parameter.TakesTheRest ? ParameterKind.Rest : ParameterKind.Normal) { ByReference = parameter.ByReference };
    }

    /// <summary>What PHP's arrays are followed as: values of a fixed size, each change to one making another.</summary>
    internal const string ArrayType = "tuple";

    /// <summary>
    /// A type as the analyses know it. One that is none of those they follow is still said to leave no room for null where it does,
    /// as PHP refuses null for a parameter of the type.
    /// </summary>
    private IrType TypeOf(PhpType? type)
    {
        if (type is null || type.IsAllOfThem) return IrType.Unknown;
        var kinds = type.Names.Where(name => name is not "null").ToList();
        var named = kinds is [var only]
            ? only switch
            {
                "int" => IrType.Named("long"),
                "float" => IrType.Named("double"),
                "bool" or "true" or "false" => IrType.Boolean,
                "string" => IrType.Text,
                "array" => IrType.Named(ArrayType),
                "self" or "static" when _code.Owner is { } owner => IrType.Named(owner),
                "mixed" or "object" or "iterable" or "callable" or "void" or "never" or "self" or "static" or "parent" => IrType.Unknown,
                _ => IrType.Named(TypeName(only)),
            }
            : IrType.Unknown;
        return named with { Nullable = type.Names.Contains("null"), NothingIs = NothingKind.Null, SaidToBeThere = !type.MayBeNull && kinds is not ["void"] };
    }

    private void Class(PhpClass type, string name)
    {
        var methods = type.Methods.Where(method => method.Body is not null).Select(method => Function(method, name, null, inATrait: type.Kind == PhpClassKind.Trait)).ToList();
        var fields = type.Fields.Select(field => new IrField(field.Span, PhpForms.PropertyName(field.Name), TypeOf(field.Type), field.Initial is { } initial ? Value(initial) : null, field.IsStatic))
            .Concat(type.Methods.Where(method => PhpDeclared.Same(method.Name, "__construct")).SelectMany(method => method.Parameters).Where(parameter => parameter.IsAProperty)
                .Select(parameter => new IrField(parameter.Span, PhpForms.PropertyName(parameter.Name), TypeOf(parameter.Type), null, false)))
            .ToList();
        _classes.Add(new IrClass(type.Span, name, [.. type.Bases.Select(TypeName), .. type.Traits.Select(TypeName)], fields, methods) { Cases = type.Cases });
    }

    /// <summary>A class's name as its own declaration spells it, without its namespace, and by what a use line says it is.</summary>
    private string TypeName(string written)
    {
        var last = written[(written.LastIndexOf('\\') + 1)..];
        if (!written.Contains('\\') && _brought.TryGetValue(written, out var brought)) last = brought;
        return declared.ClassName(last);
    }

    // ---- Statements ----

    private List<Stmt> Statements(IReadOnlyList<PhpStatement> statements)
    {
        var read = new List<Stmt>();
        foreach (var statement in statements) Statement(statement, read);
        return read;
    }

    private void Statement(PhpStatement statement, List<Stmt> into)
    {
        var span = statement.Span;
        switch (statement)
        {
            case PhpBlock block:
                foreach (var inner in block.Body) Statement(inner, into);
                break;

            case PhpDo { Value: var value }:
                Do(value, value.Span, into);
                break;

            case PhpEcho echo:
                into.Add(new Evaluate(span, new Opaque(span, "what is printed", echo.Values.Select(Value).ToList())));
                break;

            case PhpIf choice:
                into.Add(new If(span, Value(choice.Condition), Statements(choice.Then), Statements(choice.Else)));
                break;

            case PhpWhile loop:
                Around(isSwitch: false, span, into, () => new While(span, Value(loop.Condition), Statements(loop.Body), [], loop.TestsFirst));
                break;

            case PhpFor loop:
                Around(isSwitch: false, span, into, () => new For(span, Each(loop.Setup), LastOf(loop.Conditions), Each(loop.Step), Statements(loop.Body)));
                break;

            case PhpForEach loop:
                ForEach(loop, into);
                break;

            case PhpSwitch choice:
                Around(isSwitch: true, span, into, () => new Switch(span, Value(choice.Subject),
                    choice.Cases.Select(each => new SwitchCase(each.Label is { } label ? [Value(label)] : [], Statements(each.Body), FallsThrough: true)).ToList()));
                break;

            case PhpLeave leave:
                Leave(leave, into);
                break;

            case PhpReturn leave:
                into.Add(new Return(span, leave.Value is { } given ? Value(given) : null));
                break;

            case PhpTry attempt:
                into.Add(new Try(span, Statements(attempt.Body),
                    attempt.Catches.Select(each => new Handler(each.Span, each.Types.Select(TypeName).ToList(), each.Variable is { } caught ? "$" + caught : null, Statements(each.Body))).ToList(),
                    [], Statements(attempt.Finally)));
                break;

            case PhpGlobal global:
                Share(global.Names.Select(name => "$" + name));
                break;

            // Set up once, and kept from one call to the next, so what it holds as the function starts is not known.
            case PhpStatic kept:
                Share(kept.Variables.Select(each => "$" + each.Name));
                break;

            case PhpUnset unset:
                foreach (var gone in unset.Values) Unset(gone, span, into);
                break;

            case PhpGoto or PhpLabel:
                _code.Jumps = true;
                break;

            case PhpDeclareItem { Item: PhpFunction function }:
                _functions.Add(Function(function, null, _enclosing == IrFunction.ModuleBody ? null : _enclosing));
                break;

            case PhpDeclareItem { Item: PhpClass type }:
                Class(type, type.Name);
                break;
        }
    }

    private void Share(IEnumerable<string> variables) => _code.Shared.UnionWith(variables);

    private void Around(bool isSwitch, SourceSpan span, List<Stmt> into, Func<Stmt> read)
    {
        var round = new Round(isSwitch, $"line {span.Line}, column {span.Column + 1}");
        _code.Around.Push(round);
        var statement = read();
        _code.Around.Pop();
        into.Add(round.IsNamed ? new Labeled(span, round.Label, [statement]) : statement);
    }

    /// <summary><c>break 2;</c> leaves two loops or switches at once. A switch counts as one for continue too, which there does what break does.</summary>
    private void Leave(PhpLeave leave, List<Stmt> into)
    {
        var round = _code.Around.ElementAtOrDefault(Math.Max(leave.Levels, 1) - 1);
        if (round is null) return;

        var label = leave.Levels > 1 ? round.Label : null;
        round.IsNamed |= label is not null;
        into.Add(leave.GoesOn && !round.IsSwitch ? new Continue(leave.Span, label) : new Break(leave.Span, label));
    }

    private void ForEach(PhpForEach loop, List<Stmt> into)
    {
        var span = loop.Span;
        if (loop.ByReference)
        {
            if (RootOf(loop.Value) is { } each) Share([each]);
            if (RootOf(loop.Items) is { } walked) Share([walked]);
        }

        Around(isSwitch: false, span, into, () =>
        {
            var items = Value(loop.Items);
            var body = new List<Stmt>();
            Expr target = loop.Value switch
            {
                PhpVariable { Name: var name } => new Name(loop.Value.Span, "$" + name),
                PhpArray { Items: var parts } when parts.All(part => part is { Key: null, ByReference: false, Spread: false, Value: PhpVariable }) =>
                    new CollectionLiteral(loop.Value.Span, CollectionKind.Tuple, parts.Select(part => (Expr)new Name(part!.Value.Span, "$" + ((PhpVariable)part.Value).Name)).ToList()),
                _ => new Name(loop.Value.Span, MadeNames.For("each", _made++)),
            };

            if (target is Name { Identifier: var held } && MadeNames.IsMade(held)) Give(loop.Value, span, target, body);
            if (loop.Key is { } key) body.Add(new OpaqueStmt(key.Span, "the key of an item", NamesGivenBy(key).ToList(), []));
            body.AddRange(Statements(loop.Body));
            return new ForEach(span, target, items, body, []);
        });
    }

    /// <summary>The variables a target gives a value to: those of <c>[$first, [$second]]</c>.</summary>
    private static IEnumerable<string> NamesGivenBy(PhpExpr target) => target switch
    {
        PhpVariable { Name: not "this" } variable => ["$" + variable.Name],
        PhpArray array => array.Items.OfType<PhpItem>().SelectMany(item => NamesGivenBy(item.Value)),
        PhpIndex or PhpProperty => RootOf(target) is { } root && root != "this" ? [root] : [],
        _ => [],
    };

    /// <summary>The variable a place is in: <c>$cart</c> of <c>$cart['items'][0]</c>, and the property's name for one of this object's own.</summary>
    private static string? RootOf(PhpExpr place) => place switch
    {
        PhpVariable variable => variable.Name == "this" ? "this" : "$" + variable.Name,
        PhpIndex index => RootOf(index.Target),
        PhpProperty { Target: PhpVariable { Name: "this" }, Name: { } name } => PhpForms.PropertyName(name),
        PhpProperty property => RootOf(property.Target),
        _ => null,
    };

    private List<Stmt> Each(IReadOnlyList<PhpExpr> expressions)
    {
        var read = new List<Stmt>();
        foreach (var expression in expressions) Do(expression, expression.Span, read);
        return read;
    }

    /// <summary>What <c>for (...; $i &lt; 3, $j &lt; 5; ...)</c> tests: the last of the tests, the others worked out for what they do.</summary>
    private Expr? LastOf(IReadOnlyList<PhpExpr> conditions) => conditions switch
    {
        [] => null,
        [var only] => Value(only),
        _ => Shown(new Opaque(conditions[^1].Span, "several tests", conditions.Select(Value).ToList()), conditions[^1].Span),
    };

    private void Unset(PhpExpr gone, SourceSpan span, List<Stmt> into)
    {
        switch (gone)
        {
            case PhpIndex { Key: { } key } index when index.Target is PhpVariable or PhpProperty { Name: not null }:
                var array = Value(index.Target);
                into.Add(new Assign(span, array, Shown(Opaque.Of(span, PhpForms.WithoutAKey, array, Value(key)), index.Target.Span)));
                break;
            case PhpVariable { Name: var name }:
                into.Add(new OpaqueStmt(span, "a variable no longer set", ["$" + name], []));
                break;
            default:
                if (RootOf(gone) is { } root && root.StartsWith('$')) into.Add(new OpaqueStmt(span, "a part no longer set", [], [Value(gone)]));
                break;
        }
    }

    /// <summary>An expression that is a statement of its own.</summary>
    private void Do(PhpExpr expression, SourceSpan span, List<Stmt> into)
    {
        switch (expression)
        {
            case PhpAssign assign:
                Assign(assign, span, into);
                break;

            case PhpStep step:
                Give(step.Target, span, new Literal(span, LiteralKind.Integer, 1L), into, step.Up ? BinaryOperator.Add : BinaryOperator.Subtract);
                break;

            case PhpThrow { Value: var thrown }:
                into.Add(new Throw(span, Value(thrown)));
                break;

            case PhpCall { Callee: PhpName asserting, Arguments: [{ Spread: false, Name: null } asserted, ..] claims } when PhpDeclared.Same(asserting.Last, "assert") && IsPhpsOwn(asserting):
                into.Add(new AssertThat(span, Value(asserted.Value), claims.Count > 1 ? Value(claims[1].Value) : null));
                break;

            case PhpExit exit:
                into.Add(new Throw(span, new NewObject(span, IrType.Named("exit"), exit.Value is { } said ? [new Argument(null, Value(said))] : [])));
                break;

            // $file = fopen(...) or die("..."): the right side is a statement that runs where the left is false.
            case PhpBinary { Sign: "or" or "||" } either when EndsHere(either.Right):
                into.Add(new If(span, new Unary(either.Left.Span, UnaryOperator.Not, Value(either.Left)), One(either.Right), []));
                break;

            case PhpBinary { Sign: "and" or "&&" } both when EndsHere(both.Right):
                into.Add(new If(span, Value(both.Left), One(both.Right), []));
                break;

            case PhpConditional { WhenTrue: { } whenTrue } choice when Acts(whenTrue) || Acts(choice.WhenFalse):
                into.Add(new If(span, Value(choice.Test), One(whenTrue), One(choice.WhenFalse)));
                break;

            case PhpMatch match:
                into.Add(MatchDone(match, ArmsOf(match), 0, match.Subject is PhpLiteral ? Value(match.Subject) : HeldAs(Value(match.Subject), match.Subject.Span, into)));
                break;

            // sort($items); array_push($items, 5); preg_match($pattern, $text, $found): a call that changes what it is given.
            case PhpCall { Callee: PhpName named, Arguments: [{ Value: var changed, Spread: false, Name: null }, ..] given } when IsPhpsOwn(named) && AfterChange(named.Last, changed, given, span) is { } left:
                Give(changed, span, left, into);
                break;

            default:
                into.Add(new Evaluate(span, Value(expression)));
                break;
        }

        List<Stmt> One(PhpExpr action)
        {
            var done = new List<Stmt>();
            Do(action, action.Span, done);
            return done;
        }

        static bool EndsHere(PhpExpr action) => action is PhpThrow or PhpExit;
        static bool Acts(PhpExpr action) => action is PhpThrow or PhpExit or PhpAssign or PhpStep;
    }

    private void Assign(PhpAssign assign, SourceSpan span, List<Stmt> into)
    {
        if (assign.ByReference)
        {
            // Two names for the one variable from here on, so either may change when the other is given something.
            Share(new[] { RootOf(assign.Target), RootOf(assign.Value) }.OfType<string>().Where(name => name != "this"));
            into.Add(new OpaqueStmt(span, "a variable bound to another", NamesGivenBy(assign.Target).ToList(), assign.Value is PhpVariable or PhpIndex or PhpProperty ? [] : [Value(assign.Value)]));
            return;
        }

        switch (assign)
        {
            // $user = find($id) ?? throw new NotFound(); the throw runs where there is nothing on the left.
            case { Sign: null, Value: PhpBinary { Sign: "??", Right: PhpThrow or PhpExit } otherwise }:
                var found = HeldAs(Quietly(otherwise.Left), otherwise.Left.Span, into);
                var stops = new List<Stmt>();
                Do(otherwise.Right, otherwise.Right.Span, stops);
                into.Add(new If(otherwise.Span, IsNothing(found, otherwise.Left.Span, holds: true), stops, []));
                Give(assign.Target, span, found, into);
                break;

            case { Sign: null }:
                Give(assign.Target, span, Value(assign.Value), into);
                break;

            case { Sign: "??" }:
                var target = Quietly(assign.Target);
                var kept = new List<Stmt>();
                Give(assign.Target, span, Value(assign.Value), kept);
                into.Add(new If(span, IsNothing(target, span, holds: true), kept, []));
                break;

            case { Sign: "." }:
                Give(assign.Target, span, Shown(Opaque.Of(span, "formatted text", Value(assign.Target), Value(assign.Value)), span), into);
                break;

            default:
                if (OperatorOf(assign.Sign!) is { } op) Give(assign.Target, span, Value(assign.Value), into, op);
                else Give(assign.Target, span, Opaque.Of(span, "worked out", Value(assign.Target), Value(assign.Value)), into);
                break;
        }
    }

    private Name HeldAs(Expr value, SourceSpan span, List<Stmt> into)
    {
        var name = new Name(span, MadeNames.For("value", _made++));
        into.Add(new Assign(span, name, value));
        return (Name)Shown(name, span);
    }

    /// <summary>A target given a value: a variable, an item, a property, or each part of an array taken apart.</summary>
    private void Give(PhpExpr target, SourceSpan span, Expr value, List<Stmt> into, BinaryOperator? compound = null)
    {
        switch (target)
        {
            case PhpVariable { Name: "this" }:
                into.Add(new Evaluate(span, value));
                break;

            case PhpVariable or PhpProperty { Name: not null } or PhpStaticProperty { Name: not null } or PhpIndex { Key: not null }:
                into.Add(new Assign(span, Place(target), value, compound));
                break;

            // $items[] = 5: $items is another array, with one more item.
            case PhpIndex { Key: null, Target: var grown }:
                Give(grown, span, Shown(Opaque.Of(span, PhpForms.OneMore, Value(grown), value), span), into);
                break;

            case PhpArray { Items: var parts } when parts.All(part => part is { Key: null, ByReference: false, Spread: false, Value: PhpVariable or PhpProperty { Name: not null } }):
                into.Add(new Assign(span, new CollectionLiteral(target.Span, CollectionKind.Tuple, parts.Select(part => Place(part!.Value)).ToList()), value));
                break;

            case PhpArray:
                into.Add(new OpaqueStmt(span, "an array taken apart", NamesGivenBy(target).ToList(), [value]));
                break;

            case PhpVariableVariable:
                _code.AnyVariable = true;
                into.Add(new Evaluate(span, value));
                break;

            default:
                into.Add(new OpaqueStmt(span, "a value kept somewhere worked out", NamesGivenBy(target).ToList(), [value]));
                break;
        }
    }

    private Expr Place(PhpExpr target) => target switch
    {
        PhpVariable or PhpStaticProperty => Value(target),
        PhpProperty { Name: { } name } property => Shown(new Member(target.Span, Value(property.Target), PhpForms.PropertyName(name)), target.Span),
        PhpIndex { Key: { } key } index => Shown(new ElementAccess(target.Span, Place(index.Target), Value(key)), target.Span),
        _ => Value(target),
    };
}

/// <summary>A file's own text, by line and column.</summary>
internal sealed class SourceLines(string text)
{
    private readonly string[] _lines = text.Split('\n');

    public int Count => _lines.Length;

    /// <summary>What is written at a place, with each line's end and the space around it made one space.</summary>
    public string Of(SourceSpan span)
    {
        if (span.Line < 1 || span.EndLine > _lines.Length || span.EndLine < span.Line) return "";
        if (span.Line == span.EndLine) return Part(_lines[span.Line - 1], span.Column, span.EndColumn);

        var between = Enumerable.Range(span.Line, span.EndLine - span.Line - 1).Select(line => _lines[line].Trim());
        return string.Join(" ", between.Prepend(Part(_lines[span.Line - 1], span.Column, int.MaxValue).Trim()).Append(Part(_lines[span.EndLine - 1], 0, span.EndColumn).Trim()).Where(part => part.Length > 0));
    }

    private static string Part(string line, int from, int to)
    {
        line = line.TrimEnd('\r');
        to = Math.Min(to, line.Length);
        return from < to ? line[from..to] : "";
    }
}
