using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Turns one Swift file's syntax tree into the IR, writing Swift's rules in the IR's terms: if let, guard let and ?. are tests for nil;
/// name! stops the program where name is nil; an array, a dictionary or a struct given to another name is a copy; a sum its type does not
/// hold stops the program; a switch is a test for each of its cases; and what defer holds runs however the block is left. A variable
/// declared again in another block gets a name of its own.
/// </summary>
/// <remarks>
/// Each expression is worked out with its type, as far as the declarations and the way it is written tell it. Where the type is
/// not known nothing is taken for granted: the value is not known either.
/// </remarks>
internal sealed partial class SwiftReader(string text, SwiftDeclared declared)
{
    private const string Itself = "self";

    /// <summary>What self is called in the IR, as what a method is asked of is in every language but Python.</summary>
    private const string ItsOwn = "this";

    private readonly string[] _lines = text.Split('\n');
    private readonly List<IrFunction> _functions = [];
    private readonly List<IrClass> _classes = [];
    private readonly List<Dictionary<string, Variable>> _scopes = [];
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    /// <summary>Names read that nothing here declares: in let valueName = valueName ?? "", the second is one of another file's, and not the one being made.</summary>
    private readonly HashSet<string> _fromElsewhere = new(StringComparer.Ordinal);
    private readonly HashSet<string> _closures = new(StringComparer.Ordinal);
    private Context _context = new() { Name = IrFunction.ModuleBody };
    private List<Stmt> _out = [];
    private int _made;

    /// <summary>A variable of the function being read: its name in the IR, its type where that is known, and whether it can be given another value.</summary>
    private sealed record Variable(string Ir, SwiftType? Type, bool Changes);

    /// <summary>A value worked out, and the type it has - null where the reader cannot tell.</summary>
    private readonly record struct Worked(Expr Value, SwiftType? Type);

    private sealed class Context
    {
        public required string Name { get; init; }
        public Context? Around { get; init; }

        /// <summary>The type self is of here, by its name.</summary>
        public string? Self { get; init; }

        /// <summary>Whether self is the type and not one of its values, as in a static function.</summary>
        public bool IsOfTheType { get; init; }

        public SwiftType? Gives { get; init; }

        /// <summary>Variables a closure or a function inside this one gives a value, which any call may then run.</summary>
        public HashSet<string> Held { get; } = new(StringComparer.Ordinal);

        /// <summary>What a return does here where it does not leave the function: in forEach's closure, it goes on with the next item.</summary>
        public Func<SourceSpan, Stmt>? Returns { get; set; }

        /// <summary>What a break with no label leaves, the innermost last: a loop, or a switch by the label it is given.</summary>
        public Stack<Left> Leaving { get; } = new();
    }

    private sealed class Left(string? label)
    {
        public string? Label => label;
        public bool IsUsed { get; set; }
    }

    /// <summary>Where the value of an expression is wanted.</summary>
    private abstract record Destination;

    private sealed record Nowhere : Destination;

    private sealed record GivenBack : Destination;

    private sealed record Kept(string Variable, SwiftType? Expected) : Destination
    {
        /// <summary>The type of the first value stored whose type is known, which may be nil where one of the values is.</summary>
        public SwiftType? Learned { get; set; }

        public bool MayBeNil { get; set; }

        public SwiftType? Given => Learned is null ? null : MayBeNil ? OrNil(Learned) : Learned;
    }

    private static readonly Nowhere Dropped = new();
    private static readonly GivenBack ToTheCaller = new();

    /// <param name="runsFromTheTop">Whether what stands outside every function in this file is what the program does as it starts.</param>
    public (List<IrFunction> Functions, List<IrClass> Classes) ReadFile(IReadOnlyList<SwiftNode> nodes, bool runsFromTheTop)
    {
        var plain = SwiftDeclared.Plain(nodes).ToList();
        foreach (var node in plain)
        {
            switch (node)
            {
                case SwiftFunction function: ReadFunction(function, null, null); break;
                case SwiftTypeDeclaration type: ReadType(type); break;
            }
        }

        var steps = plain.Where(node => node is not (SwiftFunction or SwiftTypeDeclaration or SwiftImport or SwiftTypeName or SwiftOther)).ToList();
        if (!runsFromTheTop)
        {
            // What is declared outside every function in a file that is not run is set as it is first asked for. A number written out never changes again.
            steps = [.. steps.Where(node => node is SwiftVariables { Changes: false, Made: [{ Value: SwiftConstant { Kind: LiteralKind.Integer or LiteralKind.Real } }] })];
        }

        foreach (var worked in plain.OfType<SwiftVariables>().SelectMany(variables => variables.Made).Where(made => made is { Get: not null, Name: not null })) ReadWorkedOut(worked, null, null, isShared: false);
        if (steps.Count == 0) return (_functions, _classes);

        var body = InFunction(new Context { Name = IrFunction.ModuleBody }, () =>
        {
            _taken.Clear();
            foreach (var changed in plain.Where(node => node is SwiftFunction or SwiftTypeDeclaration).SelectMany(ChangedIn).Where(declared.HasVariable)) _context.Held.Add(changed);
            Within(steps, Dropped);
            return new IrFunction(steps[0].Span, IrFunction.ModuleBody, null, [], IrType.Unknown, _out) { AddressTaken = [.. _context.Held] };
        });
        _functions.Add(body);
        return (_functions, _classes);
    }

    // ---- Types ----

    private void ReadType(SwiftTypeDeclaration type)
    {
        var own = declared.Own(type.Name);
        var members = SwiftDeclared.Plain(type.Members).ToList();
        foreach (var inner in members.OfType<SwiftTypeDeclaration>()) ReadType(inner);

        // What the program adds to one of Swift's own types is read as functions that are handed the value they are asked of.
        if (type.Kind == SwiftKind.Extension && own is null)
        {
            foreach (var function in members.OfType<SwiftFunction>().Where(function => function.Body is not null && function.Name is not (SwiftFunction.Maker or SwiftFunction.Subscript))) ReadFunction(function, type.Name, type);
            foreach (var variables in members.OfType<SwiftVariables>())
                foreach (var made in variables.Made.Where(made => made is { Get: not null, Name: not null })) ReadWorkedOut(made, type.Name, type, SwiftDeclared.IsShared(variables));
            return;
        }

        var methods = new List<IrFunction>();
        var fields = new List<IrField>();
        foreach (var member in members)
        {
            switch (member)
            {
                case SwiftFunction { Name: SwiftFunction.Maker } maker: methods.Add(Constructed(type, maker)); break;
                case SwiftFunction function: methods.Add(ReadFunction(function, type.Name, type)); break;
                case SwiftVariables variables:
                    foreach (var made in variables.Made.Where(made => made.Name is not null))
                    {
                        if (made.Get is not null) methods.Add(ReadWorkedOut(made, type.Name, type, SwiftDeclared.IsShared(variables)));
                        else fields.Add(new IrField(made.Span, SwiftForms.PropertyName(made.Name!), declared.Ir(made.Type), null, SwiftDeclared.IsShared(variables))
                        {
                            IsPrivate = variables.Is("private") || variables.Is("fileprivate"),
                        });
                        foreach (var watcher in made.Watchers.Where(watcher => watcher.Body is not null && watcher.Word is "willSet" or "didSet" or "set")) methods.Add(ReadWatcher(made, watcher, type));
                    }

                    break;
            }
        }

        if (type.Kind is SwiftKind.Struct or SwiftKind.Class or SwiftKind.Actor && own is not null && !own.Functions.Any(function => function.Name == SwiftFunction.Maker)) methods.Add(Constructed(type, null));
        _classes.Add(new IrClass(type.Span, type.Name, [.. type.Above.Select(above => above.Name)], fields, methods)
        {
            Cases = own is { HasPlainCases: true } && type.Kind == SwiftKind.Enum ? [.. own.Cases.Select(made => made.Name)] : [],
        });
    }

    /// <summary>The properties a value of a type holds, in the order they are written, each with what it is given to start with.</summary>
    private static IEnumerable<(SwiftVariables Variables, SwiftVariable Made)> Stored(SwiftTypeDeclaration type) =>
        SwiftDeclared.Plain(type.Members).OfType<SwiftVariables>().Where(variables => !SwiftDeclared.IsShared(variables))
            .SelectMany(variables => variables.Made.Where(made => made is { Get: null, IsOnlyAsked: false, Name: not null }).Select(made => (variables, made)));

    /// <summary>What making one of a type does: give each property what it starts with, and then what its init does, or keep what it is handed where a struct has no init.</summary>
    private IrFunction Constructed(SwiftTypeDeclaration type, SwiftFunction? maker)
    {
        var made = declared.Own(type.Name)?.Made ?? type;
        return InFunction(new Context { Name = $"{type.Name}.{type.Name}", Self = type.Name }, () =>
        {
            List<IrParameter> parameters = [];
            var handed = maker is null && made.Kind == SwiftKind.Struct ? Handed(made).ToList() : [];
            if (maker is not null)
            {
                parameters = [.. maker.Parameters.Select(Parameter)];

                // An init that asks another of the type's own to do it leaves what the properties start with to that one.
                if (!maker.Is("convenience") && !SwiftWalk.Within(maker.Body).Any(part => part is SwiftCall { Callee: SwiftDot { Target: SwiftName { Name: Itself }, Name: SwiftFunction.Maker } }))
                    foreach (var (variables, property) in Stored(made)) StartsWith(variables, property);
                _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
                if (maker.Body is { } body) Within(body.Statements, Dropped);
            }
            else
            {
                foreach (var (variables, property) in Stored(made))
                {
                    if (!handed.Contains(property))
                    {
                        StartsWith(variables, property);
                        continue;
                    }

                    parameters.Add(Parameter(new SwiftParameter(property.Span, property.Name, property.Name!, property.Type ?? declared.Own(type.Name)?.Properties.GetValueOrDefault(property.Name!),
                        property.Value ?? (property.Type is { Optional: true } && variables.Changes ? new SwiftConstant(property.Span, LiteralKind.Null, null, "nil") : null), false)));
                    _out.Add(new Assign(property.Span, OwnField(property.Name!, property.Span), new Name(property.Span, Lookup(property.Name!)!.Ir)));
                }
            }

            return new IrFunction(maker?.Span ?? type.NameSpan, type.Name, type.Name, parameters, IrType.Named("void"), _out) { IsConstructor = true, AddressTaken = [.. _context.Held] };
        });
    }

    /// <summary>The properties a struct with no init of its own is handed as it is made: every one but a let that has its value already.</summary>
    private static IEnumerable<SwiftVariable> Handed(SwiftTypeDeclaration type) =>
        Stored(type).Where(each => (each.Variables.Changes || each.Made.Value is null) && !each.Variables.Is("lazy")).Select(each => each.Made);

    private void StartsWith(SwiftVariables variables, SwiftVariable property)
    {
        if (variables.Is("lazy") || variables.Attributes.Count > 0) return;
        var place = OwnField(property.Name!, property.Span);
        if (property.Value is { } value) Store(property.Span, place, value, property.Type);
        else if (property.Type is { Optional: true } && variables.Changes) _out.Add(new Assign(property.Span, place, Nil(property.Span)));
    }

    private static Member OwnField(string name, SourceSpan span) => new(span, new Name(span, ItsOwn), SwiftForms.PropertyName(name));

    private IrFunction ReadWorkedOut(SwiftVariable made, string? owner, SwiftTypeDeclaration? within, bool isShared)
    {
        var function = new SwiftFunction(made.Span, made.Name!, made.Span, [], made.Type, made.Get) { Words = isShared ? ["static"] : [] };
        return ReadFunction(function, owner, within);
    }

    private IrFunction ReadWatcher(SwiftVariable made, SwiftAccessor watcher, SwiftTypeDeclaration within)
    {
        var usual = watcher.Word == "didSet" ? "oldValue" : "newValue";
        var function = new SwiftFunction(watcher.Span, $"{made.Name}'s {watcher.Word}", watcher.Span, [new SwiftParameter(watcher.Span, null, watcher.Parameter ?? usual, made.Type, null, false)], null, watcher.Body);
        return ReadFunction(function, within.Name, within);
    }

    // ---- Functions ----

    private IrFunction InFunction(Context context, Func<IrFunction> read)
    {
        var (around, output, scopes, taken) = (_context, _out, _scopes.ToList(), _taken.ToList());
        _scopes.Clear();
        _taken.Clear();

        // A variable of the function named as one outside every type is another one.
        _taken.UnionWith(declared.VariableNames);
        (_context, _out) = (context, []);
        _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
        try
        {
            return read();
        }
        finally
        {
            (_context, _out) = (around, output);
            _scopes.Clear();
            _scopes.AddRange(scopes);
            _taken.Clear();
            _taken.UnionWith(taken);
        }
    }

    /// <summary>
    /// The name a function goes by in the IR: its own where the program has one of it there, and with the labels it is called with, as
    /// Swift itself writes it, where there are several - <c>area(of:)</c> and <c>area(width:height:)</c>.
    /// </summary>
    private string NameOf(SwiftFunction function, string? owner)
    {
        var sameName = owner is null ? declared.Functions(function.Name).Count : declared.AndAbove(owner).SelectMany(kind => kind.Functions).Count(each => each.Name == function.Name);
        var name = sameName > 1 ? $"{function.Name}({string.Concat(function.Parameters.Select(parameter => $"{parameter.Label ?? "_"}:"))})" : function.Name;
        return owner is not null && declared.Own(owner) is null ? $"{owner}.{name}" : name;
    }

    /// <summary>Whether a class made from this one may have a function of its own in this one's place, or a type that answers to a protocol.</summary>
    private bool MayBeReplaced(SwiftFunction function, SwiftTypeDeclaration type) =>
        declared.Own(type.Name)?.Made?.Kind is SwiftKind.Protocol || declared.Own(type.Name)?.Made is { Kind: SwiftKind.Class } made && !made.Is("final") && !function.Is("final") && !function.Is("private") &&
        !function.Is("static") && declared.HasOneBelow(type.Name);

    private static bool GivesNothing(SwiftType? gives) => gives is null or { Name: "Void", Optional: false } or { Name: SwiftType.Tuple, Arguments.Count: 0, Optional: false };

    private IrFunction ReadFunction(SwiftFunction function, string? owner, SwiftTypeDeclaration? within)
    {
        var name = NameOf(function, owner);
        var isShared = function.Is("static") || function.Is("class");
        var isAdded = owner is not null && declared.Own(owner) is null;
        var givesNothing = GivesNothing(function.Gives);
        var read = InFunction(new Context { Name = owner is null ? name : $"{owner}.{name}", Self = owner, IsOfTheType = isShared, Gives = givesNothing ? null : function.Gives }, () =>
        {
            var parameters = function.Parameters.Select(Parameter).ToList();
            if (isAdded && !isShared) parameters.Insert(0, new IrParameter(function.NameSpan, Itself, declared.Ir(Named(owner!))) { ByReference = true });

            _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
            if (function.Body is { } body) Within(body.Statements, !givesNothing && body.Statements.Count == 1 ? ToTheCaller : Dropped);

            return new IrFunction(function.Span, name, isAdded ? null : owner, parameters, givesNothing ? IrType.Named("void") : declared.Ir(function.Gives), _out)
            {
                IsStatic = isShared || owner is null || isAdded,
                CannotBeReplaced = within is not null && !MayBeReplaced(function, within),
                IsAsync = function.IsAsync,
                DiffersByComputer = SwiftWalk.Within(function.Body).Any(part => part is SwiftWays),
                AddressTaken = [.. _context.Held],
            };
        });

        if (function.Body is null) return read with { Body = [new OpaqueStmt(function.Span, "a function with no body here", [], [])] };
        if (owner is null || isAdded) _functions.Add(read);
        return read;
    }

    private IrParameter Parameter(SwiftParameter parameter)
    {
        var type = parameter.TakesMany && parameter.Type is { } each ? Named("Array", each) : parameter.Type;
        var usual = parameter.Usual switch
        {
            null => null,
            SwiftConstant constant => ConstantValue(constant, type).Value,
            SwiftText { Plain: { } plain } said => new Literal(said.Span, LiteralKind.Text, plain),
            var other => Opaque.Of(other.Span, "what it usually is"),
        };
        return new IrParameter(parameter.Span, Declare(parameter.Name, type, changes: type is { IsInOut: true }), declared.Ir(type), usual, parameter.TakesMany ? ParameterKind.Rest : ParameterKind.Normal)
        {
            // A closure's that says no type of its own may be one it is handed to change.
            ByReference = type is null or { IsInOut: true },
        };
    }

    // ---- Types, names and text ----

    private static SwiftType Named(string name, params SwiftType[] arguments) =>
        new(SourceSpan.None, name, arguments, false, arguments.Length == 0 ? name : $"{name}<{string.Join(',', arguments.Select(argument => argument.Written))}>");

    private static readonly SwiftType Whole = Named("Int");
    private static readonly SwiftType Fraction = Named("Double");
    private static readonly SwiftType Truth = Named("Bool");
    private static readonly SwiftType Words = Named("String");
    private static readonly SwiftType Letter = Named("Character");
    private static readonly SwiftType NoValue = Named("Void");
    private static readonly SwiftType Never = Named("Never");

    private static SwiftType? OrNil(SwiftType? type) => type is null || type.Optional ? type : type with { Optional = true, Written = type.Written + "?" };

    private static SwiftType? NotNil(SwiftType? type) => type is null || !type.Optional ? type : type with { Optional = false, OpensItself = false, Written = type.Written.TrimEnd('?', '!') };

    private static bool IsWhole(SwiftType? type) =>
        type is { Optional: false, Name: "Int" or "Int8" or "Int16" or "Int32" or "Int64" or "UInt" or "UInt8" or "UInt16" or "UInt32" or "UInt64" };

    private static bool IsReal(SwiftType? type) => type is { Optional: false, Name: "Double" or "Float" or "CGFloat" or "TimeInterval" or "Float32" or "Float64" };

    private static bool IsText(SwiftType? type) => type is { Optional: false, Name: "String" or "Substring" };

    /// <summary>Whether it holds items that are asked for by where they stand.</summary>
    private static bool IsAList(SwiftType? type) => type is { Optional: false, Name: "Array" or "ArraySlice" or "ContiguousArray" };

    private static bool IsAMap(SwiftType? type) => type is { Optional: false, Name: "Dictionary" };

    private static bool IsASet(SwiftType? type) => type is { Optional: false, Name: "Set" };

    /// <summary>Whether how many things it holds can be asked of it.</summary>
    private static bool HasALength(SwiftType? type) => IsAList(type) || IsAMap(type) || IsASet(type) || IsText(type);

    /// <summary>The type of one item of what is gone through or indexed, or null where it is not known.</summary>
    private static SwiftType? ItemOf(SwiftType? type) => type switch
    {
        { Optional: true } => null,
        { Name: "String" or "Substring" } => Letter,
        { Name: "Array" or "ArraySlice" or "ContiguousArray" or "Set" or "Range" or "ClosedRange" or "Sequence", Arguments: [var item] } => item,
        { Name: "Dictionary", Arguments: [var key, var held] } => Named(SwiftType.Tuple, key, held) with { Labels = ["key", "value"] },
        _ => null,
    };

    /// <summary>Whether giving a value of a type to another name makes a copy, which the program can tell: of a number or a text it cannot.</summary>
    private bool IsCopied(SwiftType? type) => type is { Name: not SwiftType.Function } && (declared.Own(type.Name) is { IsAValue: true } || IsAList(NotNil(type)) || IsAMap(NotNil(type)) || IsASet(NotNil(type)) || type.Name == SwiftType.Tuple);

    /// <summary>Whether one of a type is the same one under every name it is given: one of a class. Null where it is not known.</summary>
    private bool? IsShared(SwiftType? type) =>
        type is null || type.MayBeAnything ? null
        : IsCopied(type) || IsWhole(NotNil(type)) || IsReal(NotNil(type)) || IsText(NotNil(type)) || type.Name is "Bool" or "Character" ? false
        : declared.Own(type.Name)?.Made?.Kind is SwiftKind.Class or SwiftKind.Actor ? true : null;

    /// <summary>A value as another name is given it: a copy where the type is one of values, and not followed where the type is not known.</summary>
    private Expr GivenOn(Worked worked)
    {
        if (worked.Value is not (Name or Member or ElementAccess)) return worked.Value;
        if (IsCopied(worked.Type)) return Opaque.Of(worked.Value.Span, SwiftForms.Copy, worked.Value);
        return worked.Value;
    }

    private Variable? Lookup(string name)
    {
        for (var i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].TryGetValue(name, out var variable)) return variable;
        return null;
    }

    /// <summary>Declares a variable, under a name no other variable of the function has.</summary>
    private string Declare(string name, SwiftType? type, bool changes)
    {
        var ir = Fresh(name);
        _scopes[^1][name] = new Variable(ir, type, changes);
        return ir;
    }

    private string Fresh(string name)
    {
        while (_fromElsewhere.Contains(name) || !_taken.Add(name)) name += IrText.DeclaredAgain;
        return name;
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
        if (span.Line < 1 || span.Line > _lines.Length || span.EndLine > _lines.Length || span.EndLine < span.Line) return "";
        if (span.Line == span.EndLine) return _lines[span.Line - 1][Math.Min(span.Column, _lines[span.Line - 1].Length)..Math.Min(span.EndColumn, _lines[span.Line - 1].Length)];

        var parts = new List<string> { _lines[span.Line - 1][Math.Min(span.Column, _lines[span.Line - 1].Length)..] };
        for (var line = span.Line; line < span.EndLine - 1; line++) parts.Add(_lines[line]);
        parts.Add(_lines[span.EndLine - 1][..Math.Min(span.EndColumn, _lines[span.EndLine - 1].Length)]);
        return string.Join(' ', parts.Select(part => part.Trim()).Where(part => part.Length > 0));
    }

    /// <summary>An expression shown to a person as the program writes it.</summary>
    private Expr AsWritten(Expr expression, SourceSpan span) =>
        expression is Name or Literal { Kind: not LiteralKind.Null } || Written(span) is not { Length: > 0 } written ? expression : IrText.Keeping(expression, written);

    /// <summary>A value kept under a name of the reader's own, so that it can be used twice and is worked out once.</summary>
    private Expr Held(Expr value, SourceSpan span, SwiftType? type)
    {
        if (value is Name or Literal) return value;

        var name = MadeNames.For("value", _made++);
        _out.Add(new Declare(span, name, declared.Ir(type), value));
        return AsWrittenName(name, span);
    }

    private Expr AsWrittenName(string name, SourceSpan span) => Written(span) is { Length: > 0 } written ? IrText.Keeping(new Name(span, name), written) : new Name(span, name);

    /// <summary>The values of several expressions in the order they are written: one whose work comes before another's is worked out before it.</summary>
    private Worked[] InOrder(IReadOnlyList<Func<Worked>> expressions)
    {
        var values = new Worked[expressions.Count];
        for (var i = 0; i < expressions.Count; i++)
        {
            var before = _out.Count;
            values[i] = expressions[i]();
            if (_out.Count == before) continue;

            // What the later one does first - declares, tests, changes - is done after the earlier ones are worked out.
            var later = _out[before..];
            _out.RemoveRange(before, later.Count);
            for (var j = 0; j < i; j++)
                if (values[j].Value is not (Name or Literal)) values[j] = values[j] with { Value = Held(values[j].Value, values[j].Value.Span, values[j].Type) };
            _out.AddRange(later);
        }

        return values;
    }

    /// <summary>Notes that something else can change a variable from here on: every analysis then takes it as not known.</summary>
    private void Hold(string variable)
    {
        for (var context = _context; context is not null; context = context.Around) context.Held.Add(variable);
    }

    // ---- Blocks and statements ----

    private void Block(SwiftBlock block, Destination to) => InScope(() => Within(block.Statements, to));

    private void Within(IReadOnlyList<SwiftNode> statements, Destination to)
    {
        statements = [.. SwiftDeclared.Plain(statements)];

        // A function written inside another can be called before the line it is written on.
        foreach (var function in statements.OfType<SwiftFunction>()) _scopes[^1][function.Name] = new Variable(function.Name, null, false);
        for (var i = 0; i < statements.Count; i++)
        {
            if (statements[i] is SwiftDefer last)
            {
                var rest = Collected(() => Within([.. statements.Skip(i + 1)], to));
                var ends = Collected(() => Block(last.Body, Dropped));
                _out.Add(new Try(last.Span, rest, [], [], ends));
                return;
            }

            One(statements[i], i == statements.Count - 1 ? to : Dropped);
        }
    }

    private void One(SwiftNode statement, Destination to, string? label = null)
    {
        switch (statement)
        {
            case SwiftVariables variables:
                foreach (var made in variables.Made) Local(made, variables.Changes);
                return;

            case SwiftFunction function: LocalFunction(function); return;
            case SwiftTypeDeclaration type: ReadType(type); return;
            case SwiftDeclaration: return;
            case SwiftGuard guard: Guard(guard); return;
            case SwiftWhile loop: While(loop, label); return;
            case SwiftRepeat loop: Repeat(loop, label); return;
            case SwiftFor loop: For(loop, label); return;
            case SwiftLabelled { Labelled: SwiftWhile or SwiftRepeat or SwiftFor } labelled: One(labelled.Labelled, Dropped, labelled.Label); return;
            case SwiftLabelled labelled:
                _out.Add(new Labeled(labelled.Span, labelled.Label, Collected(() => One(labelled.Labelled, to))));
                return;

            case SwiftReturn back: Return(back); return;
            case SwiftThrow thrown:
                _out.Add(new Throw(thrown.Span, AsWritten(ErrorMade(thrown.Value), thrown.Value.Span)));
                return;

            case SwiftLeave { Word: "continue" } again: _out.Add(new Continue(again.Span, again.Label)); return;
            case SwiftLeave { Word: "break" } leave:
                var left = leave.Label is null && _context.Leaving.TryPeek(out var inner) ? inner : null;
                if (left is not null) left.IsUsed = true;
                _out.Add(new Break(leave.Span, leave.Label ?? left?.Label));
                return;

            case SwiftLeave: return;
            case SwiftExpr expression: Into(expression, to); return;
        }
    }

    /// <summary>An error as it is thrown: one of an enum's is read as an object of it, so that a catch of the enum is known to take it.</summary>
    private Expr ErrorMade(SwiftExpr thrown)
    {
        var (made, arguments) = thrown is SwiftCall { Callee: SwiftDot called } call ? (called, call.Arguments) : (thrown as SwiftDot, []);
        if (made is { Target: SwiftName { Name: var type } } && declared.Own(type) is { } own && own.Cases.Any(one => one.Name == made.Name))
            return new NewObject(thrown.Span, IrType.Named(type), Arguments(arguments, null, out _));
        return Value(thrown, null).Value;
    }

    private void Local(SwiftVariable made, bool changes)
    {
        var type = made.Type;
        if (made.Get is not null) return;
        if (made.Name is not { } name)
        {
            if (made.Value is null) return;
            var worked = Value(made.Value, type);
            var from = _out.Count;
            Fit(made.Pattern, worked with { Value = worked.Value is CollectionLiteral ? worked.Value : Held(GivenOn(worked), made.Value.Span, worked.Type) });
            for (var at = from; at < _out.Count; at++)
                if (_out[at] is Declare part && !MadeNames.IsMade(part.Variable)) _out[at] = part with { IsOneOfSeveral = true };
            return;
        }

        if (made.Value is null)
        {
            // A variable that may be nil and is given nothing is nil; any other is given a value before it is read, or the compiler refuses the program.
            _out.Add(new Declare(made.Span, Declare(name, type, changes), declared.Ir(type), type is { Optional: true } && changes ? Nil(made.Span) : null));
            return;
        }

        if (IsBlockLike(made.Value))
        {
            // The value is stored by whichever branch gives it; the variable is not in reach inside them.
            var place = _out.Count;
            var ir = Fresh(name);
            var kept = new Kept(ir, type);
            Into(made.Value, kept);
            var learned = type ?? kept.Given;
            _out.Insert(place, new Declare(made.Span, ir, declared.Ir(learned), null));
            _scopes[^1][name] = new Variable(ir, learned, changes);
            return;
        }

        var value = Value(made.Value, type);
        var known = type ?? value.Type;
        _out.Add(new Declare(made.Span, Declare(name, known, changes), declared.Ir(known), GivenOn(value with { Type = known })) { Constant = !changes });
    }

    private void LocalFunction(SwiftFunction function)
    {
        if (function.Body is null) return;
        HoldWhatIsChangedIn(function.Body);
        ReadInside(function.Parameters, function.Body, function.Name, function.Span, GivesNothing(function.Gives) ? null : function.Gives, [], !GivesNothing(function.Gives) && function.Body.Statements.Count == 1);
    }

    private static bool IsBlockLike(SwiftExpr expression) => expression is SwiftIf or SwiftSwitch or SwiftDo or SwiftBlock;

    /// <summary>Works an expression out, its value going to where it is wanted.</summary>
    private void Into(SwiftExpr expression, Destination to)
    {
        switch (expression)
        {
            case SwiftBlock block: Block(block, to); return;
            case SwiftIf branch: If(branch, to); return;
            case SwiftSwitch choice: Switch(choice, to); return;
            case SwiftDo attempt: Do(attempt, to); return;
            case SwiftWorded { Word: "await" or "unsafe" } worded: Into(worded.Value, to); return;
            case SwiftTry { How: "try" } attempt: Into(attempt.Value, to); return;
            case SwiftTuple { Items: [{ Label: null, Value: var only }] }: Into(only, to); return;
            case SwiftBinary binary when SwiftSigns.Assigns(binary.Sign): Assign(binary); return;
            case SwiftCall call when to is Nowhere && RunHere(call): return;
        }

        Give(expression.Span, Value(expression, to switch { Kept kept => kept.Expected, GivenBack => _context.Gives, _ => null }), to);
    }

    private void Give(SourceSpan span, Worked worked, Destination to)
    {
        switch (to)
        {
            case GivenBack:
                _out.Add(worked.Type is { Name: "Never" } ? new Evaluate(span, worked.Value) : new Return(span, GivenOn(worked)));
                break;

            case Kept kept:
                if (worked.Value is Literal { Kind: LiteralKind.Null } || worked.Type is { Optional: true }) kept.MayBeNil = true;
                if (worked.Value is not Literal { Kind: LiteralKind.Null } && worked.Type is not { Name: "Never" }) kept.Learned ??= worked.Type;
                _out.Add(new Assign(span, new Name(span, kept.Variable), GivenOn(worked)));
                break;

            default:
                if (worked.Value is not (Name or Literal or Opaque { Parts.Count: 0 })) _out.Add(new Evaluate(span, worked.Value));
                break;
        }
    }

    private void Return(SwiftReturn back)
    {
        if (_context.Returns is { } leaves)
        {
            if (back.Value is { } dropped) Into(dropped, Dropped);
            _out.Add(leaves(back.Span));
            return;
        }

        if (back.Value is null or SwiftTuple { Items.Count: 0 }) _out.Add(new Return(back.Span, null));
        else Into(back.Value, ToTheCaller);
    }

    // ---- What an if, a guard and a while ask ----

    /// <summary>One question of an if, with what is worked out before it can be asked.</summary>
    private sealed record Question(IReadOnlyList<Stmt> Before, Expr Test);

    /// <summary>The questions an if asks, each group of them one that is asked without anything worked out between: an if inside an if for each.</summary>
    private List<Question> Questions(IReadOnlyList<SwiftCondition> conditions)
    {
        var questions = new List<Question>();
        foreach (var condition in conditions)
        {
            Expr? test = null;
            var before = Collected(() => test = Asked(condition));
            test ??= new Literal(condition.Span, LiteralKind.Boolean, true);
            if (before.Count == 0 && questions.Count > 0) questions[^1] = questions[^1] with { Test = new Binary(condition.Span, BinaryOperator.And, questions[^1].Test, test) };
            else questions.Add(new Question(before, test));
        }

        return questions;
    }

    private Expr? Asked(SwiftCondition condition)
    {
        var span = condition.Span;
        if (condition.Pattern is not { } pattern) return condition.Value is { } plain ? Value(plain, Truth).Value : Opaque.Of(span, "a test of the system");
        if (!condition.OpensIt) return Fit(pattern, Subject(condition.Value!));

        // if let name = value asks whether the value is there, and calls it name where it is.
        var (named, type) = pattern switch { SwiftNamed one => (one, null), SwiftTyped { Inner: SwiftNamed one, Type: var said } => (one, said), _ => (null, null) };
        var opened = condition.Value ?? new SwiftName(named!.Span, named.Name);
        var worked = Value(opened, OrNil(type));
        var isOne = NotNil(type ?? worked.Type);
        if (named is null) return Opens(worked.Value, opened.Span);

        var held = GivenOn(worked);
        var ir = Fresh(named.Name);
        _out.Add(new Declare(named.Span, ir, declared.Ir(OrNil(isOne)), held) { Constant = !named.Changes });
        _scopes[^1][named.Name] = new Variable(ir, isOne, named.Changes);
        return Opens(new Name(opened.Span, ir), opened.Span);
    }

    private Worked Subject(SwiftExpr expression)
    {
        // What is asked of several values at once, switch (a, b), is asked of each of them.
        if (expression is SwiftTuple { Items.Count: > 1 } several)
        {
            var parts = InOrder([.. several.Items.Select(item => (Func<Worked>)(() => Value(item.Value, null)))]);
            var values = parts.Select((part, at) => part with { Value = Held(part.Value, several.Items[at].Value.Span, part.Type) }).ToList();
            return new Worked(new CollectionLiteral(expression.Span, CollectionKind.Tuple, [.. values.Select(value => value.Value)]),
                values.All(value => value.Type is not null) ? Named(SwiftType.Tuple, [.. values.Select(value => value.Type!)]) : null);
        }

        var worked = Value(expression, null);
        return worked with { Value = Held(worked.Value, expression.Span, worked.Type) };
    }

    private void If(SwiftIf branch, Destination to)
    {
        List<Question> questions = [];
        List<Stmt> then = [];
        InScope(() =>
        {
            questions = Questions(branch.Conditions);
            then = Collected(() => Block(branch.Then, to));
        });
        var otherwise = Collected(() => { if (branch.Else is { } does) Into(does, to); });
        Ask(branch.Span, questions, then, otherwise);
    }

    private void Ask(SourceSpan span, List<Question> questions, IReadOnlyList<Stmt> then, IReadOnlyList<Stmt> otherwise)
    {
        if (questions is [var only])
        {
            _out.AddRange(only.Before);
            _out.Add(new If(span, only.Test, then, otherwise));
            return;
        }

        // What is worked out for a later question is worked out only where the ones before it hold.
        Name? held = null;
        if (otherwise.Count > 0)
        {
            held = new Name(span, MadeNames.For("held", _made++));
            _out.Add(new Declare(span, held.Identifier, IrType.Boolean, new Literal(span, LiteralKind.Boolean, false)));
            then = [new Assign(span, held, new Literal(span, LiteralKind.Boolean, true)), .. then];
        }

        for (var i = questions.Count - 1; i >= 0; i--) then = [.. questions[i].Before, new If(span, questions[i].Test, then, [])];
        _out.AddRange(then);
        if (held is not null) _out.Add(new If(span, new Unary(span, UnaryOperator.Not, held), otherwise, []));
    }

    private void Guard(SwiftGuard guard)
    {
        // What a guard names is in reach after it, and not in what it does where it is not met.
        foreach (var question in Questions(guard.Conditions))
        {
            _out.AddRange(question.Before);
            var leaves = Collected(() => Block(guard.Else, Dropped));
            _out.Add(new If(guard.Span, question.Test, [], leaves));
        }
    }

    // ---- switch ----

    private void Switch(SwiftSwitch choice, Destination to) => InScope(() =>
    {
        var subject = Subject(choice.Subject);
        var left = new Left(MadeNames.For("switch", _made++));
        _context.Leaving.Push(left);
        var does = Collected(() => Branches(choice, 0, subject, to));
        _context.Leaving.Pop();
        if (left.IsUsed) _out.Add(new Labeled(choice.Span, left.Label!, does));
        else _out.AddRange(does);
    });

    private void Branches(SwiftSwitch choice, int at, Worked subject, Destination to)
    {
        if (at >= choice.Cases.Count) return;

        var branch = choice.Cases[at];
        InScope(() =>
        {
            var test = branch.IsDefault ? null : Chosen(branch, subject);

            // A switch has a case for whatever is asked, so the last one is reached with what is left.
            var isWhatIsLeft = branch.IsDefault || at == choice.Cases.Count - 1 && branch.Labels.All(label => label.Where is null);
            if (isWhatIsLeft || test is null)
            {
                CaseBody(choice, at, to);
                return;
            }

            var then = Collected(() => CaseBody(choice, at, to));
            var otherwise = Collected(() => Branches(choice, at + 1, subject, to));
            _out.Add(new If(branch.Span, test, then, otherwise) { TestsACase = true });
        });
    }

    /// <summary>What a case asks, or null where it takes whatever is left.</summary>
    private Expr? Chosen(SwiftCase branch, Worked subject)
    {
        if (branch.Labels.Count > 1 && SwiftDeclared.NamesIn(branch.Labels[0].Pattern).ToList() is { Count: > 0 } names)
        {
            // The same names stand for a part of whichever of several patterns fits.
            foreach (var name in names) _out.Add(new Declare(branch.Span, Declare(name, null, false), IrType.Unknown, Opaque.Of(branch.Span, "a part of it", subject.Value)));
            return Opaque.Of(branch.Span, "a test of its case", subject.Value);
        }

        Expr? any = null;
        foreach (var (pattern, where) in branch.Labels)
        {
            var one = Fit(pattern, subject);
            if (where is not null)
            {
                var also = Value(where, Truth).Value;
                one = one is null ? also : new Binary(pattern.Span, BinaryOperator.And, one, also);
            }

            if (one is null) return null;
            any = any is null ? one : new Binary(branch.Span, BinaryOperator.Or, any, one);
        }

        return any;
    }

    private void CaseBody(SwiftSwitch choice, int at, Destination to)
    {
        var statements = choice.Cases[at].Body.Statements;
        InScope(() => Within(statements, to));
        if (statements is [.., SwiftLeave { Word: "fallthrough" }] && at + 1 < choice.Cases.Count) CaseBody(choice, at + 1, to);
    }

    // ---- Patterns ----

    private static Expr? Both(SourceSpan span, Expr? one, Expr? other) => one is null ? other : other is null ? one : new Binary(span, BinaryOperator.And, one, other);

    /// <summary>What has to hold for a value to fit a pattern, or null where every value does. What the pattern names is declared before it is asked.</summary>
    private Expr? Fit(SwiftPattern pattern, Worked subject)
    {
        var span = pattern.Span;
        switch (pattern)
        {
            case SwiftAnything:
                return null;

            case SwiftNamed named:
                _out.Add(new Declare(span, Declare(named.Name, subject.Type, named.Changes), declared.Ir(subject.Type), GivenOn(subject)) { Constant = !named.Changes });
                return null;

            case SwiftTyped typed:
                return Fit(typed.Inner, subject with { Type = typed.Type });

            case SwiftParts parts:
                Expr? all = null;
                for (var i = 0; i < parts.Items.Count; i++) all = Both(span, all, Fit(parts.Items[i].Part, PartOf(subject, i, span)));
                return all;

            case SwiftThere there:
                return Both(span, Opens(subject.Value, span), Fit(there.Inner, subject with { Type = NotNil(subject.Type) }));

            case SwiftCasePattern { Name: "some", Values: [{ Part: var held }] } when subject.Type is null or { Optional: true }:
                return Both(span, Opens(subject.Value, span), Fit(held, subject with { Type = NotNil(subject.Type) }));

            case SwiftCasePattern { Name: "none", Values: null } when subject.Type is { Optional: true }:
                return IsNil(subject.Value, span);

            case SwiftCasePattern one:
                return CaseTest(one, subject);

            case SwiftOfType of:
                var test = Opaque.Of(span, "is pattern", subject.Value) with { AsksFor = of.Type.Written };
                return of.Inner is { } inner ? Both(span, test, Fit(inner, new Worked(Opaque.Of(span, "a value of the type", subject.Value), of.Type))) : test;

            case SwiftSame same:
                return SameAs(same.Value, subject, span);

            default:
                return Opaque.Of(span, "a pattern", subject.Value);
        }
    }

    private Worked PartOf(Worked whole, int at, SourceSpan span)
    {
        if (whole.Value is CollectionLiteral { Kind: CollectionKind.Tuple, Items: var items } && at < items.Count) return new Worked(items[at], whole.Type?.Arguments.ElementAtOrDefault(at));
        return new Worked(new Member(span, whole.Value, whole.Type is { Name: SwiftType.Tuple, Labels: { } labels } && labels.ElementAtOrDefault(at) is { } label ? label : $"{at}"),
            whole.Type is { Name: SwiftType.Tuple, Optional: false } type ? type.Arguments.ElementAtOrDefault(at) : null);
    }

    private Expr CaseTest(SwiftCasePattern one, Worked subject)
    {
        var span = one.Span;
        var own = declared.Own(one.Of ?? NotNil(subject.Type)?.Name);
        var made = own?.Cases.FirstOrDefault(each => each.Name == one.Name);
        if (one.Values is { } values)
        {
            Expr? within = null;
            for (var i = 0; i < values.Count; i++)
                within = Both(span, within, Fit(values[i].Part, new Worked(Opaque.Of(span, "what a case holds", subject.Value), values.Count == made?.Holds.Count ? made.Holds[i].Type : null)));
            var isIt = Opaque.Of(span, "a test of its case", subject.Value) with { AsksFor = $".{one.Name}" };
            return within is null ? isIt : Both(span, isIt, within)!;
        }

        return own is { HasPlainCases: true } && made is not null
            ? new Binary(span, BinaryOperator.Equal, subject.Value, new Member(span, new Name(span, own.Name), one.Name))
            : Opaque.Of(span, "a test of its case", subject.Value) with { AsksFor = $".{one.Name}" };
    }

    private Expr SameAs(SwiftExpr wanted, Worked subject, SourceSpan span)
    {
        if (wanted is SwiftBinary { Sign: "..." or "..<" } && IsWhole(subject.Type)) return HeldIn(subject, wanted, span);
        var value = Value(wanted, NotNil(subject.Type));
        return value.Type is { } type && (IsWhole(type) || IsReal(type) || IsText(type) || type.Name is "Bool" or "Character") || value.Value is Literal
            ? new Binary(span, BinaryOperator.Equal, subject.Value, value.Value)
            : Opaque.Of(span, "a pattern", subject.Value, value.Value);
    }

    // ---- do and catch ----

    private void Do(SwiftDo attempt, Destination to)
    {
        if (attempt.Catches.Count == 0)
        {
            Block(attempt.Body, to);
            return;
        }

        var body = Collected(() => Block(attempt.Body, to));
        var handlers = attempt.Catches.Select(caught =>
        {
            string? name = null;
            var types = new List<string>();
            var isFiltered = caught.Labels.Any(label => label.Where is not null);
            var does = Collected(() => InScope(() =>
            {
                foreach (var (pattern, _) in caught.Labels)
                {
                    switch (pattern)
                    {
                        case SwiftNamed named: name = Declare(named.Name, null, false); break;
                        case SwiftOfType { Inner: null or SwiftNamed } of:
                            types.Add(of.Type.Name);
                            if (of.Inner is SwiftNamed caughtAs) name = Declare(caughtAs.Name, of.Type, false);
                            break;
                        default:
                            isFiltered = true;
                            if (pattern is SwiftCasePattern { Of: { } from }) types.Add(from);
                            else if (pattern is SwiftSame { Value: SwiftDot { Target: SwiftName { Name: var of } } }) types.Add(of);
                            foreach (var part in SwiftDeclared.NamesIn(pattern)) _out.Add(new Declare(caught.Span, Declare(part, null, false), IrType.Unknown, Opaque.Of(caught.Span, "what a case holds")));
                            break;
                    }
                }

                if (name is null) name = Declare("error", null, false);
                Within(caught.Body.Statements, to);
            }));
            return new Handler(caught.Span, types, name, does, isFiltered);
        }).ToList();
        _out.Add(new Try(attempt.Span, body, handlers, [], []));
    }

    // ---- Loops ----

    private void AddLoop(SourceSpan span, string? label, Stmt loop) => _out.Add(label is null ? loop : new Labeled(span, label, [loop]));

    private List<Stmt> Body(SwiftBlock body, Action? first = null)
    {
        _context.Leaving.Push(new Left(null));
        var does = Collected(() =>
        {
            first?.Invoke();
            Block(body, Dropped);
        });
        _context.Leaving.Pop();
        return does;
    }

    private void While(SwiftWhile loop, string? label) => InScope(() =>
    {
        var questions = Questions(loop.Conditions);
        var body = Body(loop.Body);
        if (questions is [{ Before.Count: 0 } only])
        {
            AddLoop(loop.Span, label, new While(loop.Span, only.Test, body, []));
            return;
        }

        // What is asked is worked out in more than one step, so it is asked inside the loop, which is left where it does not hold.
        var steps = questions.SelectMany(question => (IEnumerable<Stmt>)[.. question.Before, new If(question.Test.Span, new Unary(question.Test.Span, UnaryOperator.Not, question.Test), [new Break(loop.Span)], [])]);
        AddLoop(loop.Span, label, new While(loop.Span, new Literal(loop.Span, LiteralKind.Boolean, true), [.. steps, .. body], []));
    });

    private void Repeat(SwiftRepeat loop, string? label)
    {
        var body = Body(loop.Body);
        Expr asked = null!;
        var before = Collected(() => asked = Value(loop.Condition, Truth).Value);
        if (before.Count == 0) AddLoop(loop.Span, label, new While(loop.Span, asked, body, [], TestsFirst: false));
        else if (!IrWalk.Statements(body).Any(statement => statement is Continue))
            AddLoop(loop.Span, label, new While(loop.Span, new Literal(loop.Span, LiteralKind.Boolean, true),
                [.. body, .. before, new If(loop.Condition.Span, new Unary(loop.Condition.Span, UnaryOperator.Not, asked), [new Break(loop.Span)], [])], []));
        else AddLoop(loop.Span, label, new OpaqueStmt(loop.Span, "a loop that asks in more than one step", [.. IrWalk.Statements(body).SelectMany(IrWalk.GivenBy).Distinct()], [asked]));
    }

    private void For(SwiftFor loop, string? label)
    {
        void Left()
        {
            if (loop.Where is not { } where) return;
            _out.Add(new If(where.Span, new Unary(where.Span, UnaryOperator.Not, Value(where, Truth).Value), [new Continue(where.Span)], []));
        }

        if (!loop.IsCase && loop.Item is SwiftNamed or SwiftAnything or SwiftTyped { Inner: SwiftNamed } && Range(loop.Items) is { } range)
        {
            var name = SwiftDeclared.NamesIn(loop.Item).FirstOrDefault() ?? MadeNames.For("round", _made++);
            Counted(loop.Span, label, name, range, () => Body(loop.Body, Left));
            return;
        }

        // for (place, mark) in marks.enumerated()
        if (loop is { IsCase: false, Item: SwiftParts { Items: [var place, var held] }, Items: SwiftCall { Callee: SwiftDot { Name: "enumerated", Target: var walked }, Arguments.Count: 0 } } &&
            place.Part is SwiftNamed or SwiftAnything && held.Part is SwiftNamed or SwiftAnything)
        {
            var items = Value(walked, null);
            Walk(loop.Span, label, items, () => new CollectionLiteral(loop.Item.Span, CollectionKind.Tuple, [ItemName(place.Part, Whole), ItemName(held.Part, ItemOf(items.Type))]),
                Opaque.Of(loop.Items.Span, "the items and where each stands", items.Value), () => Body(loop.Body, Left));
            return;
        }

        var worked = Value(loop.Items, null);
        var item = ItemOf(worked.Type);
        if (!loop.IsCase && loop.Item is SwiftNamed or SwiftAnything or SwiftTyped { Inner: SwiftNamed })
        {
            Walk(loop.Span, label, worked, () => ItemName(loop.Item, item), worked.Value, () => Body(loop.Body, Left));
            return;
        }

        var whole = MadeNames.For("item", _made++);
        Walk(loop.Span, label, worked, () => new Name(loop.Item.Span, whole), worked.Value, () => Body(loop.Body, () =>
        {
            if (Fit(loop.Item, new Worked(new Name(loop.Item.Span, whole), item)) is { } test) _out.Add(new If(loop.Item.Span, new Unary(loop.Item.Span, UnaryOperator.Not, test), [new Continue(loop.Span)], []));
            Left();
        }));
    }

    private Name ItemName(SwiftPattern pattern, SwiftType? type) => pattern switch
    {
        SwiftNamed named => new Name(pattern.Span, Declare(named.Name, type, named.Changes)),
        SwiftTyped { Inner: SwiftNamed named, Type: var said } => new Name(pattern.Span, Declare(named.Name, said, named.Changes)),
        _ => new Name(pattern.Span, MadeNames.For("item", _made++)),
    };

    private void Walk(SourceSpan span, string? label, Worked items, Func<Expr> item, Expr walked, Func<List<Stmt>> body) => InScope(() =>
    {
        // An array is gone through as it was when the loop began, whatever the loop does to it.
        if (walked is Name or Member && IsCopied(items.Type) && !ReferenceEquals(walked, items.Value)) walked = Opaque.Of(walked.Span, SwiftForms.Copy, walked);
        var target = item();
        AddLoop(span, label, new ForEach(span, target, walked, body(), []));
    });

    /// <summary>The numbers a loop counts through: from where, up or down to where, whether that one is among them, and by how much.</summary>
    private sealed record Numbers(Worked From, Worked To, bool HoldsItsEnd, bool GoesDown, Expr? By);

    /// <summary>The numbers written here - 0..&lt;count, 1...9, stride(from: 9, to: 0, by: -2), marks.indices, (0..&lt;9).reversed() - or null for anything else.</summary>
    private Numbers? Range(SwiftExpr expression)
    {
        switch (expression)
        {
            case SwiftTuple { Items: [{ Label: null, Value: var only }] }:
                return Range(only);

            case SwiftBinary { Sign: "..<" or "..." } range:
                var isLiteral = IsWritten(range.Left);
                var ends = isLiteral
                    ? InOrder([() => Value(range.Right, null)])
                    : InOrder([() => Value(range.Left, null), () => Value(range.Right, null)]);
                var (start, stop) = isLiteral ? (Value(range.Left, ends[0].Type), ends[0]) : (ends[0], ends[1]);
                if (IsWritten(range.Right) && !isLiteral) stop = Value(range.Right, start.Type);
                if (!IsWhole(start.Type) || !IsWhole(stop.Type)) return null;
                (start, stop) = (start with { Value = Held(start.Value, range.Left.Span, start.Type) }, stop with { Value = Held(stop.Value, range.Right.Span, stop.Type) });
                Made(range, start, stop);
                return new Numbers(start, stop, range.Sign == "...", false, null);

            case SwiftDot { Name: "indices", Target: var held }:
                var worked = Value(held, null);
                return IsAList(worked.Type) ? new Numbers(new Worked(Number(expression.Span, 0), Whole), new Worked(AsWritten(LengthOf(expression.Span, worked.Value), expression.Span), Whole), false, false, null) : null;

            case SwiftCall { Callee: SwiftDot { Name: "reversed", Target: var forwards }, Arguments.Count: 0 } when Ranges(forwards) && Range(forwards) is { GoesDown: false, By: null } numbers:
                // From the last of them down to the first, which is among them.
                var last = numbers.HoldsItsEnd ? numbers.To.Value : new Binary(expression.Span, BinaryOperator.Subtract, numbers.To.Value, Number(expression.Span, 1));
                return new Numbers(numbers.To with { Value = last }, numbers.From, true, true, null);

            case SwiftCall { Callee: SwiftName { Name: "stride" }, Arguments: [{ Label: "from" } first, { Label: "to" or "through" } end, { Label: "by" } by] } when declared.Functions("stride").Count == 0:
                var steps = InOrder([() => Value(first.Value, null), () => Value(end.Value, null), () => Value(by.Value, null)]);
                if (!IsWhole(steps[0].Type) || !IsWhole(steps[1].Type) || steps[2].Value is not Literal { Kind: LiteralKind.Integer, Value: long and not 0 and not long.MinValue and var size }) return null;
                return new Numbers(steps[0], steps[1], end.Label == "through", size < 0, Number(by.Value.Span, Math.Abs(size)));

            default:
                return null;
        }
    }

    private static bool Ranges(SwiftExpr expression) => expression switch
    {
        SwiftTuple { Items: [{ Label: null, Value: var only }] } => Ranges(only),
        SwiftBinary { Sign: "..<" or "..." } or SwiftDot { Name: "indices" } => true,
        _ => false,
    };

    /// <summary>A range being made, which stops the program where it would end before it starts.</summary>
    private void Made(SwiftBinary range, Worked from, Worked to)
    {
        if (from.Value is Literal { Value: long first } && to.Value is Literal { Value: long last } && first <= last) return;
        var past = range.Sign == "..." ? new Binary(range.Span, BinaryOperator.Add, to.Value, Number(range.Span, 1)) : to.Value;
        _out.Add(new Evaluate(range.Span, AsWritten(new Opaque(range.Span, SwiftForms.RangeMade, [from.Value, to.Value, past]), range.Span)));
    }

    private void Counted(SourceSpan span, string? label, string name, Numbers range, Func<List<Stmt>> body)
    {
        // Where it ends is worked out once, before the first time round.
        var to = Held(range.To.Value, range.To.Value.Span, range.To.Type);
        InScope(() =>
        {
            var ir = Declare(name, range.From.Type, changes: false);
            var counter = new Name(span, ir);
            var starts = new Declare(span, ir, declared.Ir(range.From.Type), range.From.Value);
            var goesOn = new Binary(range.To.Value.Span, range.GoesDown ? range.HoldsItsEnd ? BinaryOperator.GreaterOrEqual : BinaryOperator.Greater : range.HoldsItsEnd ? BinaryOperator.LessOrEqual : BinaryOperator.Less, counter, to);
            var steps = new Assign(span, counter, range.By ?? Number(span, 1), range.GoesDown ? BinaryOperator.Subtract : BinaryOperator.Add);
            AddLoop(span, label, new For(span, [starts], goesOn, [steps], body()));
        });
    }
}
