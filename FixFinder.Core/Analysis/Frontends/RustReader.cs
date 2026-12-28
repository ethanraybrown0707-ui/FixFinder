using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Turns one Rust file's syntax tree into the IR, writing Rust's rules in the IR's terms: everything is an expression, so an
/// <c>if</c>, a <c>match</c> or a block that gives a value stores it where the value is wanted; None is nothing and Some(x) is x;
/// a panic is a throw; a reference is the value it refers to, and a variable that can be changed through a reference kept for
/// later is taken as changing at any time. A variable declared again - <c>let line = line.trim();</c> - gets a name of its own.
/// </summary>
/// <remarks>
/// Each expression is worked out with its type, as far as the declarations and the way it is written tell it. Where the type is
/// not known nothing is taken for granted: the value is not known either.
/// </remarks>
internal sealed partial class RustReader(string text, RustDeclared declared)
{
    private readonly string[] _lines = text.Split('\n');
    private readonly List<IrFunction> _functions = [];
    private readonly List<IrFunction> _methods = [];
    private readonly List<Dictionary<string, Variable>> _scopes = [];
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly HashSet<string> _closures = new(StringComparer.Ordinal);
    private Context _context = new() { Name = IrFunction.ModuleBody };
    private List<Stmt> _out = [];
    private int _made;

    /// <summary>A variable of the function being read: its name in the IR, its type where that is known, and whether it can change.</summary>
    private sealed record Variable(string Ir, RustType? Type, bool Mutable)
    {
        /// <summary>Whether it is a &amp;mut the function was given, which a call it is handed on to can change what it refers to through.</summary>
        public bool IsLent { get; init; }
    }

    /// <summary>A value worked out, and the type it has - null where the reader cannot tell.</summary>
    private readonly record struct Worked(Expr Value, RustType? Type);

    private sealed class Context
    {
        public required string Name { get; init; }
        public Context? Around { get; init; }

        /// <summary>The type Self stands for here.</summary>
        public string? Self { get; init; }

        public IReadOnlySet<string> TypeParameters { get; init; } = new HashSet<string>();
        public RustType? Returns { get; init; }

        /// <summary>Variables something else holds a way to change: a reference kept in a variable, a closure that changes them.</summary>
        public HashSet<string> Held { get; } = new(StringComparer.Ordinal);

        /// <summary>What each loop's and labelled block's value goes to, by its label, the innermost last.</summary>
        public List<(string? Label, bool IsLoop, Destination To)> Leaving { get; } = [];
    }

    /// <summary>Where the value of an expression is wanted.</summary>
    private abstract record Destination;

    private sealed record Nowhere : Destination;

    private sealed record GivenBack : Destination;

    private sealed record Kept(string Variable, RustType? Expected) : Destination
    {
        /// <summary>The type of the first value stored whose type is known.</summary>
        public RustType? Learned { get; set; }
    }

    private static readonly Nowhere Dropped = new();
    private static readonly GivenBack ToTheCaller = new();

    public (List<IrFunction> Functions, List<IrFunction> Methods) ReadFile(IReadOnlyList<RustItem> items)
    {
        GatherNamesInReach(items);
        _typesFromElsewhere = [.. _broughtIn.Keys.Where(name => IsFromElsewhere(name) && declared.NamesAType(name))];
        ReadItems(items, owner: null, typeParameters: []);
        if (Constants(items).ToList() is { Count: > 0 } constants)
            _functions.Add(new IrFunction(constants[0].Span, IrFunction.ModuleBody, null, [], IrType.Unknown, constants));
        return (_functions, _methods);
    }

    /// <summary>The functions this file declares outside every type, and what its use lines bring in, by the path each comes by.</summary>
    private readonly HashSet<string> _declaredHere = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _broughtIn = new(StringComparer.Ordinal);
    private bool _bringsInAll;

    /// <summary>Types this file brings in from a library though another of the program's files declares one of that name: std's Path, and a Path of its own.</summary>
    private IReadOnlyList<string> _typesFromElsewhere = [];

    private void GatherNamesInReach(IReadOnlyList<RustItem> items)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case RustFunction function: _declaredHere.Add(function.Name); break;
                case RustUse { Name: "*", Path: var from }: _bringsInAll |= !IsALibrarys(from); break;
                case RustUse use: _broughtIn[use.Name] = use.Path; break;
                case RustModule { Items: { } inner }: GatherNamesInReach(inner); break;
            }
        }
    }

    private static bool IsALibrarys(IReadOnlyList<string> path) => path.Count > 0 && path[0] is "std" or "core" or "alloc";

    /// <summary>Whether a use line brings this name in from a library or a crate, so that what the program declares by that name is another thing.</summary>
    private bool IsFromElsewhere(string name) =>
        _broughtIn.TryGetValue(name, out var from) && (IsALibrarys(from) || from.Count > 1 && !declared.IsModule(from[^2]) && declared.Enum(from[^2]) is null);

    private RustEnum? EnumOf(string? name) => name is null || IsFromElsewhere(name) ? null : declared.Enum(name);

    private RustConstant? ConstantOf(string name) => IsFromElsewhere(name) ? null : declared.Constant(name);

    /// <summary>
    /// Whether a function called by this path can be the program's own: <c>current_dir()</c> where the file declares it or brings
    /// it in from one of the program's modules, and <c>ages::oldest()</c> where ages is one of them - not <c>std::env::current_dir()</c>.
    /// </summary>
    private bool CanBeItsOwn(IReadOnlyList<string> path)
    {
        if (path is [var name])
            return _broughtIn.TryGetValue(name, out var from) ? !IsALibrarys(from) && (from.Count < 2 || declared.IsModule(from[^2])) : _declaredHere.Contains(name) || _bringsInAll;

        if (IsALibrarys(path) || _broughtIn.TryGetValue(path[0], out var start) && IsALibrarys(start)) return false;
        return declared.IsModule(path[^2]);
    }

    /// <summary>The file's constants that are numbers written out: <c>const MOST: usize = 10;</c>. Nothing in a program can change one.</summary>
    private IEnumerable<Declare> Constants(IReadOnlyList<RustItem> items) => items.SelectMany(item => item switch
    {
        RustConstant { Value: RustLiteral value } constant when IsANumberWrittenOut(constant) =>
            [new Declare(constant.Span, constant.Name, IrOf(constant.Type), LiteralValue(value, constant.Type).Value)],
        RustModule { Items: { } inner } => Constants(inner),
        _ => (IEnumerable<Declare>)[],
    });

    private static bool IsANumberWrittenOut(RustConstant constant) =>
        constant is { CanChange: false, Value: RustLiteral { Kind: LiteralKind.Integer or LiteralKind.Real, Value: not null, Bytes: false } };

    private void ReadItems(IReadOnlyList<RustItem> items, string? owner, IReadOnlyList<string> typeParameters)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case RustFunction { Body: not null } function: ReadFunction(function, owner, typeParameters); break;
                case RustModule { Items: { } inner }: ReadItems(inner, owner, typeParameters); break;
                case RustImplementation implementation: ReadItems(implementation.Items, implementation.Name, implementation.TypeParameters); break;
            }
        }
    }

    private void ReadFunction(RustFunction function, string? owner, IReadOnlyList<string> typeParameters)
    {
        var (context, output, scopes) = (_context, _out, _scopes.ToList());
        _scopes.Clear();
        _taken.Clear();
        _context = new Context
        {
            Name = owner is null ? function.Name : $"{owner}.{function.Name}",
            Self = owner,
            TypeParameters = typeParameters.Concat(function.TypeParameters).Concat(_typesFromElsewhere).ToHashSet(StringComparer.Ordinal),
            Returns = function.Returns,
        };

        _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
        _out = [];
        var parameters = function.Parameters.Select(Parameter).ToList();
        _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
        Into(function.Body!, function.Returns is null ? Dropped : ToTheCaller);

        var read = new IrFunction(function.Span, function.Name, owner, parameters, function.Returns is null ? IrType.Named("void") : IrOf(function.Returns), _out)
        {
            IsStatic = function.Self == RustSelf.None,
            AddressTaken = [.. _context.Held],
            ExpectedToRaise = function.Attributes.Any(attribute => attribute.StartsWith("should_panic", StringComparison.Ordinal)) ? [RustForms.Panic] : [],
        };

        (owner is null ? _functions : _methods).Add(read);
        (_context, _out) = (context, output);
        _scopes.Clear();
        _scopes.AddRange(scopes);
    }

    private IrParameter Parameter((RustPattern Pattern, RustType Type) parameter)
    {
        var (pattern, type) = parameter;
        var changing = type is { Name: "&", Mutable: true };

        if (pattern is RustBinding { Within: null } simple)
            return new IrParameter(simple.Span, Declare(simple.Name, type, simple.Mutable || changing), IrOf(type)) { ByReference = changing };

        var made = MadeNames.For("given", _made++);
        if (pattern is not RustAnything) Bind(pattern, new Subject(new Name(pattern.Span, made), Plain(type)));
        return new IrParameter(pattern.Span, pattern is RustAnything ? "_" : made, IrOf(type));
    }

    // ---- Types, names and text ----

    private RustType? Plain(RustType? type) => declared.Plain(type, _context.Self, _context.TypeParameters);

    private IrType IrOf(RustType? type) => declared.Ir(type, _context.Self, _context.TypeParameters);

    private static RustType Named(string name, params RustType[] arguments) => new(SourceSpan.None, name, arguments);

    private static readonly RustType Whole = Named("{integer}");
    private static readonly RustType Fraction = Named("{float}");
    private static readonly RustType Truth = Named("bool");
    private static readonly RustType Size = Named("usize");
    private static readonly RustType Words = Named("String");

    private static bool IsWhole(RustType? type) => ReferenceEquals(type, Whole) || RustDeclared.IsWhole(type);

    private static bool IsReal(RustType? type) => ReferenceEquals(type, Fraction) || RustDeclared.IsReal(type);

    /// <summary>What an Option holds, where that is a type of its own that is not an Option; null for any other type.</summary>
    private RustType? HeldBy(RustType? option) =>
        option is { Name: "Option", Arguments: [var held] } && Plain(held) is { Name: not "Option" } plain ? plain : null;

    private static bool IsOption(RustType? type) => type is { Name: "Option" };

    private Variable? Lookup(string name)
    {
        for (var i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].TryGetValue(name, out var variable)) return variable;
        return null;
    }

    /// <summary>Declares a variable, under a name no other variable of the function has.</summary>
    private string Declare(string name, RustType? type, bool mutable)
    {
        var ir = name;
        while (!_taken.Add(ir)) ir += IrText.DeclaredAgain;
        _scopes[^1][name] = new Variable(ir, Plain(type), mutable) { IsLent = type is { Name: "&", Mutable: true } };
        return ir;
    }

    private void InScope(Action read)
    {
        _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
        try
        {
            read();
        }
        finally
        {
            _scopes.RemoveAt(_scopes.Count - 1);
        }
    }

    private List<Stmt> Collected(Action read)
    {
        var outer = _out;
        _out = [];
        try
        {
            read();
            return _out;
        }
        finally
        {
            _out = outer;
        }
    }

    /// <summary>The program's own words between two places, each run of spaces and line ends as one space.</summary>
    private string Written(SourceSpan span)
    {
        if (span.Line < 1 || span.Line > _lines.Length || span.EndLine > _lines.Length) return "";
        if (span.Line == span.EndLine) return _lines[span.Line - 1][span.Column..Math.Min(span.EndColumn, _lines[span.Line - 1].Length)];

        var parts = new List<string> { _lines[span.Line - 1][span.Column..] };
        for (var line = span.Line; line < span.EndLine - 1; line++) parts.Add(_lines[line]);
        parts.Add(_lines[span.EndLine - 1][..span.EndColumn]);
        return string.Join(' ', parts.Select(part => part.Trim()).Where(part => part.Length > 0));
    }

    /// <summary>An expression shown to a person as the program writes it.</summary>
    private Expr AsWritten(Expr expression, SourceSpan span) =>
        expression is Name or Literal { Kind: not LiteralKind.Null } || Written(span) is not { Length: > 0 } written ? expression : IrText.Keeping(expression, written);

    /// <summary>Notes that something else can change a variable from here on: every analysis then takes it as not known.</summary>
    private void Hold(string variable)
    {
        for (var context = _context; context is not null; context = context.Around) context.Held.Add(variable);
    }

    private void HoldRootOf(RustExpr place)
    {
        if (RootOf(place) is { } root && Lookup(root) is { } variable) Hold(variable.Ir);
    }

    /// <summary>The variable a place is in: <c>cart</c> of <c>&amp;mut cart.items[0]</c>.</summary>
    private static string? RootOf(RustExpr place) => place switch
    {
        RustPath { Words: [var name] } => name,
        RustField field => RootOf(field.Target),
        RustIndex element => RootOf(element.Target),
        RustUnary { Sign: RustSign.Follow or RustSign.Borrow or RustSign.BorrowToChange } reference => RootOf(reference.Operand),
        RustMethodCall { Method: "iter_mut" or "as_mut" or "as_mut_slice" or "get_mut" or "last_mut" or "first_mut" or "borrow_mut" or "entry" } way => RootOf(way.Target),
        _ => null,
    };

    /// <summary>The fields a change through a reference may have changed, where methods of a struct are being read.</summary>
    private IReadOnlyList<string> OwnFields => _context.Self is { } self && declared.Struct(self) is { } own ? own.Fields.Select(each => each.Name).ToList() : [];

    // ---- Statements ----

    private void Block(RustBlock block, Destination to)
    {
        if (block.Label is { } label)
        {
            _context.Leaving.Add((label, false, to));
            var body = Collected(() => InScope(() => Within(block, to)));
            _context.Leaving.RemoveAt(_context.Leaving.Count - 1);
            _out.Add(new Labeled(block.Span, label, body));
            return;
        }

        InScope(() => Within(block, to));
    }

    private void Within(RustBlock block, Destination to)
    {
        // A function written inside another is one of its own: it sees none of the variables around it.
        foreach (var inner in block.Statements.OfType<RustItemStatement>()) ReadInnerItem(inner.Item);

        // A constant written in a block is known from its start, wherever in it the line is.
        foreach (var constant in block.Statements.OfType<RustItemStatement>().Select(statement => statement.Item).OfType<RustConstant>())
        {
            var held = constant is { CanChange: false, Value: { } worked } ? Value(worked, Plain(constant.Type)) : Unknown(constant.Span, "what can change anywhere");
            _out.Add(new Declare(constant.Span, Declare(constant.Name, constant.Type, false), IrOf(constant.Type), held.Value) { Constant = true });
        }

        foreach (var statement in block.Statements)
        {
            switch (statement)
            {
                case RustLet let: Let(let); break;
                case RustDo { Value: var done }: Into(done, Dropped); break;
            }
        }

        if (block.Value is { } value) Into(value, to);
    }

    private void ReadInnerItem(RustItem item)
    {
        var taken = _taken.ToList();
        ReadItems([item], owner: null, typeParameters: []);
        _taken.Clear();
        _taken.UnionWith(taken);
    }

    private void Let(RustLet let)
    {
        var type = Plain(let.Type);

        if (let.Pattern is RustBinding { Within: null } simple && !(let.Otherwise is not null && declared.IsComparedWith(simple.Name)))
        {
            if (let.Value is null)
            {
                _out.Add(new Declare(let.Span, Declare(simple.Name, let.Type, simple.Mutable), IrOf(let.Type), null));
                return;
            }

            if (IsBlockLike(let.Value))
            {
                // The value is stored by whichever branch gives it; the variable is not in reach inside them.
                var place = _out.Count;
                var ir = Fresh(simple.Name);
                var kept = new Kept(ir, type);
                Into(let.Value, kept);
                var learned = type ?? kept.Learned;
                _out.Insert(place, new Declare(simple.Span, ir, IrOf(learned), null));
                _scopes[^1][simple.Name] = new Variable(ir, learned, simple.Mutable);
                return;
            }

            var worked = Value(let.Value, type);
            var known = type ?? worked.Type;
            _out.Add(new Declare(let.Span, Declare(simple.Name, known, simple.Mutable), IrOf(known), OwnItems(worked)) { Constant = !simple.Mutable });
            return;
        }

        if (let.Value is null)
        {
            Bind(let.Pattern, new Subject(Opaque.Of(let.Span, "not given yet"), type));
            return;
        }

        if (let.Pattern is RustAnything)
        {
            Into(let.Value, Dropped);
            return;
        }

        var subject = SubjectOf(let.Value, type);
        if (let.Otherwise is { } otherwise && Test(let.Pattern, subject) is { } matches)
            _out.Add(new If(let.Span, new Unary(let.Pattern.Span, UnaryOperator.Not, Told(matches, let.Span, $"let {Written(let.Pattern.Span)} = {Written(let.Value.Span)}")),
                Collected(() => Block(otherwise, Dropped)), []));
        Bind(let.Pattern, subject);
    }

    private string Fresh(string name)
    {
        while (!_taken.Add(name)) name += IrText.DeclaredAgain;
        return name;
    }

    private static Expr Told(Expr test, SourceSpan span, string words) =>
        IrText.Keeping(test is Name or Literal ? Opaque.Of(span, "a match", test) : test with { Span = span }, words);

    /// <summary>An array given to another variable is a copy with items of its own; a Vec is moved, and no longer used by its old name.</summary>
    private static Expr OwnItems(Worked worked) =>
        worked is { Value: Name, Type.Name: "array" or "tuple" } ? Opaque.Of(worked.Value.Span, RustForms.Copy, worked.Value) : worked.Value;

    private static bool IsBlockLike(RustExpr expression) => expression is RustBlock or RustIf or RustMatch or RustLoop;

    /// <summary>Works an expression out, its value going to where it is wanted.</summary>
    private void Into(RustExpr expression, Destination to)
    {
        switch (expression)
        {
            case RustBlock block:
                Block(block, to);
                return;

            case RustIf branch:
                Branch(branch, to);
                return;

            case RustMatch match:
                Match(match, to);
                return;

            case RustLoop loop:
                Loop(loop.Span, loop.Label, to, () => Collected(() => Block(loop.Body, Dropped)),
                    body => new While(loop.Span, new Literal(loop.Span, LiteralKind.Boolean, true), body, []));
                return;

            case RustWhile loop:
                While(loop);
                return;

            case RustFor loop:
                For(loop);
                return;

            case RustReturn { Value: { } given } back:
                if (_context.Returns is null && !_context.Name.StartsWith("closure", StringComparison.Ordinal))
                {
                    Into(given, Dropped);
                    _out.Add(new Return(back.Span, null));
                    return;
                }

                Into(given, ToTheCaller);
                return;

            case RustReturn back:
                _out.Add(new Return(back.Span, null));
                return;

            case RustBreak leaving:
                Break(leaving);
                return;

            case RustContinue again:
                _out.Add(new Continue(again.Span, again.Label));
                return;

            case RustAssign assign:
                Assign(assign);
                return;

            case RustMacro macro when Macro(macro) is null:
                return;
        }

        Give(expression, Value(expression, to switch { Kept kept => kept.Expected, GivenBack => Plain(_context.Returns), _ => null }), to);
    }

    private void Give(RustExpr expression, Worked worked, Destination to)
    {
        switch (to)
        {
            case GivenBack:
                _out.Add(new Return(expression.Span, worked.Value));
                break;

            case Kept kept:
                kept.Learned ??= worked.Type;
                _out.Add(new Assign(expression.Span, new Name(expression.Span, kept.Variable), OwnItems(worked)));
                break;

            default:
                if (worked.Value is not (Name or Literal or Opaque { Parts.Count: 0 })) _out.Add(new Evaluate(expression.Span, worked.Value));
                break;
        }
    }

    private void Break(RustBreak leaving)
    {
        var target = _context.Leaving.FindLastIndex(around => leaving.Label is null ? around.IsLoop : around.Label == leaving.Label);
        if (leaving.Value is { } value) Into(value, target >= 0 ? _context.Leaving[target].To : Dropped);
        _out.Add(new Break(leaving.Span, leaving.Label));
    }

    private void Loop(SourceSpan span, string? label, Destination to, Func<List<Stmt>> read, Func<IReadOnlyList<Stmt>, Stmt> made)
    {
        _context.Leaving.Add((label, true, to));
        var body = read();
        _context.Leaving.RemoveAt(_context.Leaving.Count - 1);
        var loop = made(body);
        _out.Add(label is null ? loop : new Labeled(span, label, [loop]));
    }

    private void While(RustWhile loop)
    {
        List<Stmt> worked = [];
        Expr? plain = null;
        if (Conditions(loop.Condition).All(condition => condition is not RustLetCondition))
        {
            worked = Collected(() => plain = Value(loop.Condition, Truth).Value);
            if (worked.Count > 0) plain = null;
        }

        if (plain is { } test)
        {
            Loop(loop.Span, loop.Label, Dropped, () => Collected(() => Block(loop.Body, Dropped)), body => new While(loop.Span, test, body, []));
            return;
        }

        // while let Some(x) = next() { ... } asks again each time round, and leaves where the answer does not fit.
        Loop(loop.Span, loop.Label, Dropped, () => Collected(() =>
        {
            if (worked.Count > 0) _out.Clear();
            When(Conditions(loop.Condition), () =>
            {
                Block(loop.Body, Dropped);
                _out.Add(new Continue(loop.Span));
            });
            _out.Add(new Break(loop.Span));
        }), body => new While(loop.Span, new Literal(loop.Span, LiteralKind.Boolean, true), body, []));
    }

    /// <summary>The conditions joined with &amp;&amp;, in order, each one that takes a value apart by itself.</summary>
    private static IReadOnlyList<RustExpr> Conditions(RustExpr condition) =>
        condition is RustBinary { Operator: "&&" } both && HoldsALet(both) ? [.. Conditions(both.Left), .. Conditions(both.Right)] : [condition];

    private static bool HoldsALet(RustExpr condition) =>
        condition is RustLetCondition || condition is RustBinary { Operator: "&&" } both && (HoldsALet(both.Left) || HoldsALet(both.Right));

    /// <summary>Runs what follows only where each condition holds, one inside the other, with what each takes apart in reach of the next.</summary>
    private void When(IReadOnlyList<RustExpr> conditions, Action then)
    {
        if (conditions.Count == 0)
        {
            then();
            return;
        }

        if (conditions[0] is RustLetCondition let)
        {
            var subject = SubjectOf(let.Value, null);
            var test = Test(let.Pattern, subject);
            var inside = Collected(() => InScope(() =>
            {
                Bind(let.Pattern, subject);
                When([.. conditions.Skip(1)], then);
            }));
            if (test is null) _out.AddRange(inside);
            else _out.Add(new If(let.Span, Told(test, let.Span, Written(let.Span)), inside, []));
            return;
        }

        var condition = Value(conditions[0], Truth).Value;
        _out.Add(new If(conditions[0].Span, condition, Collected(() => When([.. conditions.Skip(1)], then)), []));
    }

    private void Branch(RustIf branch, Destination to)
    {
        var conditions = Conditions(branch.Condition);

        if (conditions is [not RustLetCondition])
        {
            var condition = Value(branch.Condition, Truth).Value;
            var then = Collected(() => Block(branch.Then, to));
            _out.Add(new If(branch.Span, condition, then, branch.Else is { } other ? Collected(() => Into(other, to)) : []));
            return;
        }

        if (conditions is [RustLetCondition let])
        {
            var subject = SubjectOf(let.Value, null);
            var test = Test(let.Pattern, subject);
            var inside = Collected(() => InScope(() =>
            {
                Bind(let.Pattern, subject);
                Block(branch.Then, to);
            }));

            if (test is null) _out.AddRange(inside);
            else _out.Add(new If(branch.Span, Told(test, let.Span, Written(let.Span)), inside, branch.Else is { } other ? Collected(() => Into(other, to)) : []));
            return;
        }

        if (branch.Else is null)
        {
            When(conditions, () => Block(branch.Then, to));
            return;
        }

        // Several conditions, and an else for whichever fails: the block is left where they all hold, and goes on to the else.
        var label = $"if at line {branch.Span.Line}#{_made++}";
        var body = Collected(() =>
        {
            When(conditions, () =>
            {
                Block(branch.Then, to);
                _out.Add(new Break(branch.Span, label));
            });
            Into(branch.Else, to);
        });
        _out.Add(new Labeled(branch.Span, label, body));
    }

    // ---- Loops through things ----

    private void For(RustFor loop)
    {
        var items = loop.Items;

        if (items is RustRange { Low: { } low } range && loop.Pattern is RustAnything or RustBinding { Within: null, Mutable: false })
        {
            CountedLoop(loop, low, range.High, range.HoldsItsEnd);
            return;
        }

        // for (place, item) in items.iter().enumerate(): the place is a number of its own.
        RustPattern? place = null;
        var pattern = loop.Pattern;
        if (items is RustMethodCall { Method: "enumerate", Arguments: [] } counted && pattern is RustTuplePattern { Items: [var first, var second], RestAt: -1 })
            (items, place, pattern) = (counted.Target, first, second);

        var (walked, item) = Walked(items);
        Loop(loop.Span, loop.Label, Dropped, () => Collected(() => InScope(() =>
        {
            var simple = pattern as RustBinding is { Within: null } named ? named : null;
            var target = simple is not null ? Declare(simple.Name, item, simple.Mutable) : MadeNames.For("item", _made++);
            _out.Add(new Evaluate(pattern.Span, new Name(pattern.Span, target)));
            if (place is RustBinding { Within: null } at) _out.Add(new Declare(at.Span, Declare(at.Name, Size, at.Mutable), IrOf(Size), Opaque.Of(at.Span, "position")));
            if (simple is null && pattern is not RustAnything) Bind(pattern, new Subject(new Name(pattern.Span, target), item));
            Block(loop.Body, Dropped);
        })), body => new ForEach(loop.Span, ((Evaluate)body[0]).Value, walked, body.Skip(1).ToList(), []));
    }

    /// <summary>
    /// for i in 0..n counts as a C-like loop does. Its ends are worked out once, before the first round; one the body cannot
    /// change is kept as it is written, so that i &lt; marks.len() is seen for what it is.
    /// </summary>
    private void CountedLoop(RustFor loop, RustExpr low, RustExpr? high, bool holdsItsEnd)
    {
        var start = Value(low, null);
        Worked? end = null;
        if (high is not null)
        {
            end = Value(high, start.Type is { } known && !ReferenceEquals(known, Whole) ? known : null);
            if (!StaysTheSame(high, loop.Body)) end = new Worked(Held(end.Value.Value, high.Span), end.Value.Type);
        }

        var type = end?.Type is { } endType && !ReferenceEquals(endType, Whole) ? endType : start.Type;
        InScope(() =>
        {
            var name = loop.Pattern is RustBinding named ? named : null;
            var counter = name is null ? MadeNames.For("count", _made++) : Declare(name.Name, type, false);
            var at = new Name(loop.Pattern.Span, counter);
            var words = $"{Written(loop.Pattern.Span)} in {Written(loop.Items.Span)}";
            var condition = end is { } last ? IrText.Keeping(new Binary(loop.Items.Span, holdsItsEnd ? BinaryOperator.LessOrEqual : BinaryOperator.Less, at, last.Value), words) : null;

            Loop(loop.Span, loop.Label, Dropped, () => Collected(() => Block(loop.Body, Dropped)), body =>
                new For(loop.Span, [new Declare(loop.Pattern.Span, counter, IrOf(type), start.Value)], condition,
                    [new Assign(loop.Pattern.Span, at, new Literal(loop.Pattern.Span, LiteralKind.Integer, 1L), BinaryOperator.Add)], body));
        });
    }

    /// <summary>What a loop goes through and the type of each item. What is not a list, a text or a range is walked as something not known.</summary>
    private (Expr Walked, RustType? Item) Walked(RustExpr items)
    {
        var looked = items;
        while (true)
        {
            if (looked is RustUnary { Sign: RustSign.Borrow } borrowed) looked = borrowed.Operand;
            else if (looked is RustUnary { Sign: RustSign.BorrowToChange } changing)
            {
                HoldRootOf(changing.Operand);
                looked = changing.Operand;
            }
            else if (looked is RustMethodCall { Method: "iter" or "into_iter" or "iter_mut", Arguments: [], Target: var under })
            {
                if (looked is RustMethodCall { Method: "iter_mut" }) HoldRootOf(under);
                looked = under;
            }
            else break;
        }

        if (looked is RustMethodCall { Method: "rev" or "step_by", Target: RustRange { Low: { } low, High: { } high } counted } turned)
        {
            var (from, to) = (Value(low, null), Value(high, null));
            var step = turned.Method == "rev" ? new Literal(items.Span, LiteralKind.Integer, -1L) : Value(turned.Arguments[0], Size).Value;
            var type = to.Type is { } known && !ReferenceEquals(known, Whole) ? known : from.Type;
            var past = counted.HoldsItsEnd ? new Binary(high.Span, BinaryOperator.Add, to.Value, new Literal(high.Span, LiteralKind.Integer, 1L)) : to.Value;
            return (AsWritten(new Opaque(items.Span, RustForms.Numbers, [from.Value, past, step]), items.Span), type);
        }

        var walked = Value(looked, null);
        if (walked.Value is Opaque { What: RustForms.Constant }) return (walked.Value, null);
        if (RustDeclared.IsList(walked.Type) || walked.Type is { Name: "LinkedList" }) return (walked.Value, ItemOf(walked.Type));
        return (AsWritten(Opaque.Of(items.Span, "what the loop goes through", walked.Value), items.Span), null);
    }

    private RustType? ItemOf(RustType? list) => list is { Name: "Vec" or "slice" or "array" or "VecDeque" or "LinkedList" or "BinaryHeap", Arguments: [var item, ..] } ? Plain(item) : null;

    private static readonly HashSet<string> OnlyLook = new(StringComparer.Ordinal)
    {
        "len", "is_empty", "get", "first", "last", "iter", "contains", "contains_key", "clone", "to_vec", "to_string", "to_owned", "chars", "bytes", "as_bytes",
        "as_str", "as_slice", "starts_with", "ends_with", "keys", "values", "sqrt", "abs", "pow", "min", "max", "swap", "sort", "reverse", "sort_unstable",
        "rows", "cols", "width", "height", "copied", "cloned", "sum", "count", "join", "binary_search", "windows", "chunks", "unwrap", "eq", "cmp", "is_some", "is_none",
    };

    /// <summary>Whether nothing in the body can change what an expression is worth: it names no variable the body stores in, lends or calls on to change.</summary>
    private bool StaysTheSame(RustExpr expression, RustBlock body)
    {
        if (expression is RustLiteral) return true;
        if (!OnlyReads(expression)) return false;

        var names = RustWalk.Within(expression).OfType<RustPath>().Where(path => path.Words.Count == 1).Select(path => path.Last)
            .Where(name => name == "self" || Lookup(name) is not { Mutable: false }).ToHashSet(StringComparer.Ordinal);
        if (names.Count == 0) return true;

        return !RustWalk.Within(body).Any(part => part switch
        {
            RustAssign { Target: var written } => RootOf(written) is { } root && names.Contains(root) && !(written is RustIndex && root != "self"),
            RustMethodCall call => RootOf(call.Target) is { } root && names.Contains(root) && !OnlyLook.Contains(call.Method),
            RustUnary { Sign: RustSign.BorrowToChange, Operand: var lent } => RootOf(lent) is { } root && names.Contains(root),
            RustMacro { Arguments: null } => true,
            _ => false,
        });
    }

    private static bool OnlyReads(RustExpr expression) => RustWalk.Within(expression).All(part => part switch
    {
        RustPath or RustLiteral or RustField or RustBinary or RustCast or RustIndex or RustUnary { Sign: not RustSign.BorrowToChange } => true,
        RustMethodCall call => OnlyLook.Contains(call.Method),
        _ => false,
    });
}
