using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Turns one Kotlin file's syntax tree into the IR, writing Kotlin's rules in the IR's terms: an if, a when or a try that gives a
/// value stores it where the value is wanted; name?.length is null where name is; name!! stops the program there; a class's own
/// constructor and what its body sets are one function; and a lambda that Kotlin runs where it is written - forEach, repeat, let -
/// is read as the loop or the lines it is. A variable declared again in another block gets a name of its own.
/// </summary>
/// <remarks>
/// Each expression is worked out with its type, as far as the declarations and the way it is written tell it. Where the type is
/// not known nothing is taken for granted: the value is not known either.
/// </remarks>
internal sealed partial class KotlinReader(string text, KotlinDeclared declared, IReadOnlyList<(string Path, string Name)> broughtIn)
{
    private readonly string[] _lines = text.Split('\n');
    private readonly List<IrFunction> _functions = [];
    private readonly List<IrClass> _classes = [];
    private readonly List<Dictionary<string, Variable>> _scopes = [];
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lambdas = new(StringComparer.Ordinal);

    /// <summary>The variables of the functions around an object made in place: what the object's own functions call by one of these names is the variable.</summary>
    private HashSet<string> _aroundTheObject = new(StringComparer.Ordinal);
    private Context _context = new() { Name = IrFunction.ModuleBody };
    private List<Stmt> _out = [];
    private int _made;

    /// <summary>A variable of the function being read: its name in the IR, its type where that is known, and whether it can be given another value.</summary>
    private sealed record Variable(string Ir, KotlinType? Type, bool Changes);

    /// <summary>A value worked out, and the type it has - null where the reader cannot tell.</summary>
    private readonly record struct Worked(Expr Value, KotlinType? Type);

    private sealed class Context
    {
        public required string Name { get; init; }
        public Context? Around { get; init; }

        /// <summary>The class this stands for here, by its name.</summary>
        public string? Self { get; init; }

        /// <summary>The type this has in a function of a type: String in fun String.shout().</summary>
        public KotlinType? Of { get; init; }

        public KotlinType? Gives { get; init; }

        /// <summary>Variables a lambda or a function inside this one gives a value, which any call may then run.</summary>
        public HashSet<string> Held { get; } = new(StringComparer.Ordinal);

        /// <summary>What return@forEach means here: the label it names, and what it does.</summary>
        public List<(string Label, Func<SourceSpan, Stmt> Leaves)> Leaving { get; } = [];
    }

    /// <summary>Where the value of an expression is wanted.</summary>
    private abstract record Destination;

    private sealed record Nowhere : Destination;

    private sealed record GivenBack : Destination;

    private sealed record Kept(string Variable, KotlinType? Expected) : Destination
    {
        /// <summary>The type of the first value stored whose type is known, which may be null where one of the values is.</summary>
        public KotlinType? Learned { get; set; }

        public bool MayBeNull { get; set; }

        /// <summary>Whether a value stored has a type that is not known here, which may leave room for null.</summary>
        public bool MayBeAnything { get; set; }

        /// <summary>The type of what is kept, as far as the values stored say it.</summary>
        public KotlinType? Given => Learned is null ? null : MayBeNull ? OrNull(Learned) : MayBeAnything ? Learned with { MayBeAnything = true } : Learned;
    }

    private static readonly Nowhere Dropped = new();
    private static readonly GivenBack ToTheCaller = new();

    public (List<IrFunction> Functions, List<IrClass> Classes) ReadFile(IReadOnlyList<KotlinDeclaration> declarations)
    {
        foreach (var declaration in declarations)
        {
            switch (declaration)
            {
                case KotlinFunction function: ReadFunction(function, owner: null); break;
                case KotlinClass type: ReadClass(type); break;
                case KotlinProperty { Get.Body: { } } property: ReadAccessor(property, owner: null); break;
            }
        }

        // What stands outside every function runs as the program starts. A number written out there never changes again.
        var constants = declarations.OfType<KotlinProperty>().Where(property => !property.Changes && property.Value is KotlinConstant { Kind: LiteralKind.Integer or LiteralKind.Real })
            .Select(Stmt (property) => new Declare(property.Span, property.Name, KotlinDeclared.Ir(property.Type ?? TypeOf((KotlinConstant)property.Value!)), ConstantValue((KotlinConstant)property.Value!, property.Type).Value) { Constant = true }).ToList();
        if (constants.Count > 0) _functions.Add(new IrFunction(constants[0].Span, IrFunction.ModuleBody, null, [], IrType.Unknown, constants));
        return (_functions, _classes);
    }

    // ---- Classes ----

    private void ReadClass(KotlinClass type)
    {
        var name = type.Name ?? $"object at line {type.Span.Line}";
        var methods = new List<IrFunction>();
        var fields = (type.Parameters ?? []).Where(parameter => parameter.Holds is not null).Select(parameter => new IrField(parameter.Span, KotlinForms.PropertyName(parameter.Name), KotlinDeclared.Ir(parameter.Type), null, false)).ToList();
        var isShared = type.Kind is KotlinKind.Object or KotlinKind.Companion;

        void Gather(IEnumerable<KotlinDeclaration> members, bool shared)
        {
            foreach (var member in members)
            {
                switch (member)
                {
                    case KotlinFunction function: methods.Add(ReadFunction(function, name, shared, type)); break;
                    case KotlinProperty { Of: null } property:
                        if (property.Get?.Body is not null) methods.Add(ReadAccessor(property, name));
                        else fields.Add(new IrField(property.Span, KotlinForms.PropertyName(property.Name), KotlinDeclared.Ir(property.Type), null, shared) { IsVolatile = property.Annotations.Contains("Volatile") });
                        break;
                    case KotlinClass { Kind: KotlinKind.Companion } companion: Gather(companion.Members, shared: true); break;
                    case KotlinClass { Kind: not KotlinKind.Case } inner: ReadClass(inner); break;
                }
            }
        }

        Gather(type.Members, isShared);
        if (type.Kind is KotlinKind.Class && Constructed(type, name) is { } made) methods.Add(made);

        _classes.Add(new IrClass(type.Span, name, [.. type.Above.Select(above => above.Type?.Name).OfType<string>()], fields, methods)
        {
            Cases = type.Kind == KotlinKind.Enum ? [.. type.Members.OfType<KotlinClass>().Where(member => member.Kind == KotlinKind.Case).Select(member => member.Name!)] : [],
        });
    }

    /// <summary>What making one of a class does: keep what it is handed, then what its body sets and its init blocks do, from the top.</summary>
    private IrFunction? Constructed(KotlinClass type, string name)
    {
        var steps = type.Members.Where(member => member is KotlinStart or KotlinProperty { Of: null, Value: not null }).ToList();
        if ((type.Parameters is not { Count: > 0 }) && steps.Count == 0) return null;

        return InFunction(new Context { Name = $"{name}.{name}", Self = name }, () =>
        {
            var parameters = (type.Parameters ?? []).Select(Parameter).ToList();
            foreach (var held in (type.Parameters ?? []).Where(parameter => parameter.Holds is not null))
                _out.Add(new Assign(held.Span, OwnField(held.Name, held.Span), new Name(held.Span, Lookup(held.Name)!.Ir)));

            foreach (var step in steps)
            {
                if (step is KotlinStart start) Block(start.Body, Dropped);
                else if (step is KotlinProperty { Value: { } value } property) Store(property.Span, OwnField(property.Name, property.NameSpan), value, property.Type);
            }

            return new IrFunction(type.NameSpan, name, name, parameters, IrType.Nothing, _out) { IsConstructor = true, AddressTaken = [.. _context.Held] };
        });
    }

    private static Member OwnField(string name, SourceSpan span) => new(span, new Name(span, "this"), KotlinForms.PropertyName(name));

    private IrFunction ReadAccessor(KotlinProperty property, string? owner)
    {
        var get = property.Get!;
        var function = new KotlinFunction(property.Span, property.Name, property.NameSpan, [], property.Type, get.Body, get.GivesItsBody) { Of = property.Of, Words = property.Words };
        return ReadFunction(function, owner);
    }

    // ---- Functions ----

    private IrFunction InFunction(Context context, Func<IrFunction> read)
    {
        var (around, output, scopes, taken) = (_context, _out, _scopes.ToList(), _taken.ToList());
        _scopes.Clear();
        _taken.Clear();

        // A variable of the function named as one outside every class is another one.
        _taken.UnionWith(declared.PropertyNames);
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

    /// <summary>Whether a class made from this one may have a function of its own in this one's place.</summary>
    private static bool MayBeReplaced(KotlinFunction function, KotlinClass type) =>
        !function.Is("final") && !function.Is("private") && (type.Kind == KotlinKind.Interface ||
        (type.Is("open") || type.Is("abstract") || type.Is("sealed") || type.Kind == KotlinKind.Enum) && (function.Is("open") || function.Is("abstract") || function.Is("override")));

    private IrFunction ReadFunction(KotlinFunction function, string? owner, bool isShared = false, KotlinClass? within = null)
    {
        // What a function written with = gives is not always said, so its last value is given back all the same.
        var gives = function.Gives is { Name: "Unit" } ? null : function.Gives;
        var givesNothing = function.Gives is null && !function.GivesItsBody || function.Gives is { Name: "Unit" };
        var name = function.Name ?? $"function at line {function.Span.Line}";

        var read = InFunction(new Context { Name = owner is null ? name : $"{owner}.{name}", Self = owner, Of = function.Of, Gives = gives }, () =>
        {
            // What a function that overrides another takes is said by the other, so a null there is not this one's to rule out.
            var parameters = function.Parameters.Select(Parameter).Select(taken => function.Is("override") && taken.Type.Nullable ? taken with { Type = IrType.Unknown } : taken).ToList();
            if (function.Of is { } of) parameters.Insert(0, new IrParameter(function.NameSpan, "this", KotlinDeclared.Ir(of)));

            _scopes.Add(new Dictionary<string, Variable>(StringComparer.Ordinal));
            if (function.Body is { } body) Into(body, function.GivesItsBody && !givesNothing ? ToTheCaller : Dropped);

            return new IrFunction(function.Span, name, owner, parameters, givesNothing ? IrType.Named("void") : KotlinDeclared.Ir(function.Gives), _out)
            {
                IsStatic = isShared || owner is null,
                CannotBeReplaced = within is not null && !MayBeReplaced(function, within),
                IsAsync = function.Is("suspend"),
                IsDecorated = function.Annotations.Any(annotation => annotation is KotlinParser.HiddenFromCalls or "LowPriorityInOverloadResolution"),
                AddressTaken = [.. _context.Held],
            };
        });

        if (function.Body is null) return read with { Body = [new OpaqueStmt(function.Span, "a function with no body here", [], [])] };
        if (owner is null) _functions.Add(read);
        return read;
    }

    private IrParameter Parameter(KotlinParameter parameter)
    {
        var usual = parameter.Usual is KotlinConstant constant ? ConstantValue(constant, parameter.Type).Value : parameter.Usual is null ? null : Opaque.Of(parameter.Usual.Span, "what it usually is");
        var type = parameter.TakesMany && parameter.Type is { } each ? Named("Array", each) : parameter.Type;
        return new IrParameter(parameter.Span, Declare(parameter.Name, type, changes: false), KotlinDeclared.Ir(type), usual, parameter.TakesMany ? ParameterKind.Rest : ParameterKind.Normal);
    }

    // ---- Types, names and text ----

    private static KotlinType Named(string name, params KotlinType[] arguments) => new(SourceSpan.None, name, arguments, false, name);

    private static readonly KotlinType Whole = Named("Int");
    private static readonly KotlinType LongWhole = Named("Long");
    private static readonly KotlinType Fraction = Named("Double");
    private static readonly KotlinType Truth = Named("Boolean");
    private static readonly KotlinType Words = Named("String");
    private static readonly KotlinType Letter = Named("Char");
    private static readonly KotlinType NoValue = Named("Unit");
    private static readonly KotlinType Never = Named("Nothing");

    private static KotlinType? OrNull(KotlinType? type) => type is null || type.Nullable ? type : type with { Nullable = true, Written = type.Written + "?" };

    private static KotlinType? NotNull(KotlinType? type) => type is null || !type.Nullable ? type : type with { Nullable = false, Written = type.Written.TrimEnd('?') };

    private static bool IsWhole(KotlinType? type) => type is { Nullable: false, Name: "Int" or "Long" or "Short" or "Byte" or "UInt" or "ULong" or "UShort" or "UByte" };

    private static bool IsReal(KotlinType? type) => type is { Nullable: false, Name: "Double" or "Float" };

    private static bool IsText(KotlinType? type) => type is { Nullable: false, Name: "String" };

    /// <summary>Whether it holds items that are asked for by where they stand.</summary>
    private static bool IsAList(KotlinType? type) => type is { Nullable: false, Name: "List" or "MutableList" or "ArrayList" or "Array" or "ArrayDeque" } || IsArrayOfNumbers(type);

    private static bool IsArrayOfNumbers(KotlinType? type) =>
        type is { Nullable: false, Name: "IntArray" or "LongArray" or "ShortArray" or "ByteArray" or "DoubleArray" or "FloatArray" or "BooleanArray" or "CharArray" };

    private static bool IsAMap(KotlinType? type) => type is { Nullable: false, Name: "Map" or "MutableMap" or "HashMap" or "LinkedHashMap" };

    private static bool IsASet(KotlinType? type) => type is { Nullable: false, Name: "Set" or "MutableSet" or "HashSet" or "LinkedHashSet" };

    /// <summary>Whether how many things it holds can be asked of it.</summary>
    private static bool HasALength(KotlinType? type) => IsAList(type) || IsAMap(type) || IsASet(type) || IsText(type) || type is { Nullable: false, Name: "Collection" or "MutableCollection" or "CharSequence" or "StringBuilder" };

    /// <summary>The type of one item of what is gone through or indexed, or null where it is not known.</summary>
    private static KotlinType? ItemOf(KotlinType? type) => type switch
    {
        { Name: "String" or "CharSequence" or "StringBuilder" or "CharArray" } => Letter,
        { Name: "IntArray" or "IntRange" or "IntProgression" } => Whole,
        { Name: "LongArray" or "LongRange" } => LongWhole,
        { Name: "DoubleArray" } => Fraction,
        { Name: "BooleanArray" } => Truth,
        { Name: "Map" or "MutableMap" or "HashMap" or "LinkedHashMap", Arguments: [var key, var value] } => Named("Entry", key, value),
        { Arguments: [{ Name: not "*" } item], Name: "List" or "MutableList" or "ArrayList" or "Array" or "ArrayDeque" or "Set" or "MutableSet" or "HashSet" or "LinkedHashSet" or "Collection" or "Iterable" or "Sequence" } => item,
        _ => null,
    };

    private Variable? Lookup(string name)
    {
        for (var i = _scopes.Count - 1; i >= 0; i--)
            if (_scopes[i].TryGetValue(name, out var variable)) return variable;
        return null;
    }

    /// <summary>Declares a variable, under a name no other variable of the function has.</summary>
    private string Declare(string name, KotlinType? type, bool changes)
    {
        var ir = Fresh(name);
        _scopes[^1][name] = new Variable(ir, type, changes);
        return ir;
    }

    private string Fresh(string name)
    {
        while (!_taken.Add(name)) name += IrText.DeclaredAgain;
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

    /// <summary>A value kept under a name of the reader's own, so that it can be used twice and is worked out once.</summary>
    private Expr Held(Expr value, SourceSpan span, KotlinType? type)
    {
        if (value is Name or Literal) return value;

        var name = MadeNames.For("value", _made++);
        _out.Add(new Declare(span, name, KotlinDeclared.Ir(type), value));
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

    private void Block(KotlinBlock block, Destination to) => InScope(() => Within(block.Statements, to));

    private void Within(IReadOnlyList<KotlinNode> statements, Destination to)
    {
        for (var i = 0; i < statements.Count; i++)
        {
            var isLast = i == statements.Count - 1;
            switch (statements[i])
            {
                case KotlinProperty property: Local(property); break;
                case KotlinSeveral several: TakeApart(several); break;
                case KotlinFunction { Name: { } name } function: LocalFunction(function, name); break;
                case KotlinClass type: ReadClass(type); break;
                case KotlinExpr expression: Into(expression, isLast ? to : Dropped); break;
            }

            if (isLast && statements[i] is not KotlinExpr && to is not Nowhere) Give(statements[i].Span, new Worked(Opaque.Of(statements[i].Span, "nothing given"), NoValue), to);
        }
    }

    private void Local(KotlinProperty property)
    {
        var type = property.Type;
        if (property.Value is null)
        {
            // by lazy { ... } and lateinit have a value by the time they are asked for, or stop the program.
            var given = property.By is null ? null : Opaque.Of(property.By.Span, "what it is worked out to be");
            if (property.By is KotlinCall { Arguments: [{ Value: KotlinLambda later }] }) LambdaValue(later);
            _out.Add(new Declare(property.Span, Declare(property.Name, type, property.Changes), KotlinDeclared.Ir(type), given));
            return;
        }

        if (IsBlockLike(property.Value))
        {
            // The value is stored by whichever branch gives it; the variable is not in reach inside them.
            var place = _out.Count;
            var ir = Fresh(property.Name);
            var kept = new Kept(ir, type);
            Into(property.Value, kept);
            var learned = type ?? kept.Given;
            _out.Insert(place, new Declare(property.NameSpan, ir, KotlinDeclared.Ir(learned), null));
            _scopes[^1][property.Name] = new Variable(ir, learned, property.Changes);
            return;
        }

        var worked = Value(property.Value, type);
        var known = type ?? worked.Type;
        _out.Add(new Declare(property.Span, Declare(property.Name, known, property.Changes), KotlinDeclared.Ir(known), worked.Value) { Constant = !property.Changes });
    }

    private void TakeApart(KotlinSeveral several)
    {
        if (several.Value is null) return;
        var worked = Value(several.Value, null);
        var whole = Held(worked.Value, several.Value.Span, worked.Type);
        TakeApart(several.Names, whole, worked.Type, several.Span, several.Changes);
    }

    /// <summary>Gives each name the part of a value that stands where it does: the properties of a data class, a pair's two, a map entry's key and value.</summary>
    private void TakeApart(IReadOnlyList<string> names, Expr whole, KotlinType? type, SourceSpan span, bool changes)
    {
        var own = declared.Class(type?.Name) is { Class: { Parameters: { } held } } known && known.Class.Is("data") ? held : null;
        for (var i = 0; i < names.Count; i++)
        {
            if (names[i] == "_") continue;
            var part = own is not null && i < own.Count ? (own[i].Name, own[i].Type) : type switch
            {
                { Name: "Pair", Arguments: [var first, var second] } when i < 2 => (i == 0 ? "first" : "second", i == 0 ? first : second),
                { Name: "Entry", Arguments: [var key, var value] } when i < 2 => (i == 0 ? "key" : "value", i == 0 ? key : value),
                _ => (null, IsAList(type) ? ItemOf(type) : null),
            };
            var taken = part.Item1 is { } field ? (Expr)new Member(span, whole, KotlinForms.PropertyName(field)) : Opaque.Of(span, "a part of it", whole);
            _out.Add(new Declare(span, Declare(names[i], part.Item2, changes), KotlinDeclared.Ir(part.Item2), taken));
        }
    }

    private void LocalFunction(KotlinFunction function, string name)
    {
        HoldWhatIsChangedIn(function.Body);
        ReadInside(function.Parameters, function.Body, name, function.Span, function.Gives, function.GivesItsBody && function.Gives is not { Name: "Unit" });
        _scopes[^1][name] = new Variable(name, null, false);
    }

    private static bool IsBlockLike(KotlinExpr expression) => expression is KotlinBlock or KotlinIf or KotlinWhen or KotlinTry;

    /// <summary>Works an expression out, its value going to where it is wanted.</summary>
    private void Into(KotlinExpr expression, Destination to)
    {
        switch (expression)
        {
            case KotlinBlock block: Block(block, to); return;
            case KotlinIf branch: If(branch, to); return;
            case KotlinWhen choice: When(choice, to); return;
            case KotlinTry attempt: Try(attempt, to); return;
            case KotlinFor loop: For(loop, null); return;
            case KotlinWhile loop: While(loop, null); return;
            case KotlinReturn back: Return(back); return;
            case KotlinThrow thrown: Throw(thrown); return;
            case KotlinLeave { GoesOn: true } again: _out.Add(new Continue(again.Span, again.Label)); return;
            case KotlinLeave leave: _out.Add(new Break(leave.Span, leave.Label)); return;
            case KotlinAssign assign: Assign(assign); return;
            case KotlinUnary { Sign: "++" or "--" } step when to is Nowhere: Step(step); return;
            case KotlinLabelled { Labelled: KotlinFor loop } labelled: For(loop, labelled.Label); return;
            case KotlinLabelled { Labelled: KotlinWhile loop } labelled: While(loop, labelled.Label); return;
            case KotlinLabelled labelled: Into(labelled.Labelled, to); return;
            case KotlinCall call when RunHere(call, to): return;
            case KotlinDot dot when RunHere(dot, to): return;
        }

        Give(expression.Span, Value(expression, to switch { Kept kept => kept.Expected, GivenBack => _context.Gives, _ => null }), to);
    }

    private void Give(SourceSpan span, Worked worked, Destination to)
    {
        switch (to)
        {
            case GivenBack:
                _out.Add(new Return(span, worked.Value));
                break;

            case Kept kept:
                if (worked.Value is Literal { Kind: LiteralKind.Null } || worked.Type is { Nullable: true }) kept.MayBeNull = true;
                if (worked.Value is not Literal { Kind: LiteralKind.Null }) kept.Learned ??= worked.Type;
                if (worked.Type is null && worked.Value is not Literal) kept.MayBeAnything = true;
                _out.Add(new Assign(span, new Name(span, kept.Variable), worked.Value));
                break;

            default:
                if (worked.Value is not (Name or Literal or Opaque { Parts.Count: 0 })) _out.Add(new Evaluate(span, worked.Value));
                break;
        }
    }

    private void If(KotlinIf branch, Destination to)
    {
        var condition = Value(branch.Condition, Truth).Value;
        var then = Collected(() => InScope(() => { if (branch.Then is { } does) Into(does, to); }));
        var otherwise = Collected(() => InScope(() => { if (branch.Else is { } does) Into(does, to); }));
        _out.Add(new If(branch.Span, condition, then, otherwise));
    }

    private void Return(KotlinReturn back)
    {
        if (back.Label is { } label && _context.Leaving.LastOrDefault(each => each.Label == label) is { Leaves: { } leaves })
        {
            if (back.Value is { } dropped) Into(dropped, Dropped);
            _out.Add(leaves(back.Span));
            return;
        }

        if (back.Value is null or KotlinName { Name: "Unit" }) _out.Add(new Return(back.Span, null));
        else Into(back.Value, ToTheCaller);
    }

    private void Throw(KotlinThrow thrown)
    {
        var value = Value(thrown.Value, null).Value;
        _out.Add(new Throw(thrown.Span, value));
    }

    private void Try(KotlinTry attempt, Destination to)
    {
        var body = Collected(() => Block(attempt.Body, to));
        var handlers = attempt.Catches.Select(caught =>
        {
            var name = "";
            var does = Collected(() => InScope(() =>
            {
                name = Declare(caught.Name, caught.Type, changes: false);
                Within(caught.Body.Statements, to);
            }));
            return new Handler(caught.Span, caught.Type is { } type ? [type.Name] : [], name, does);
        }).ToList();
        var last = attempt.Finally is { } ends ? Collected(() => Block(ends, Dropped)) : [];
        _out.Add(new Try(attempt.Span, body, handlers, [], last));
    }

    // ---- Loops ----

    private void AddLoop(SourceSpan span, string? label, Stmt loop) => _out.Add(label is null ? loop : new Labeled(span, label, [loop]));

    private void While(KotlinWhile loop, string? label)
    {
        Expr asked = null!;
        var before = Collected(() => asked = Value(loop.Condition, Truth).Value);
        var body = Collected(() => InScope(() => { if (loop.Body is { } does) Into(does, Dropped); }));

        if (before.Count == 0)
        {
            AddLoop(loop.Span, label, new While(loop.Span, asked, body, [], !loop.AsksAfter));
            return;
        }

        // What is asked is worked out in more than one step, so it is asked inside the loop, which is left where it does not hold.
        var leaves = new If(loop.Condition.Span, new Unary(loop.Condition.Span, UnaryOperator.Not, asked), [new Break(loop.Span)], []);
        var always = new Literal(loop.Span, LiteralKind.Boolean, true);
        if (loop.AsksAfter)
        {
            AddLoop(loop.Span, label, new OpaqueStmt(loop.Span, "a loop that asks in more than one step", [.. IrWalk.Statements(body).SelectMany(IrWalk.GivenBy).Distinct()], [asked]));
            return;
        }

        AddLoop(loop.Span, label, new While(loop.Span, always, [.. before, leaves, .. body], []));
    }

    private void For(KotlinFor loop, string? label)
    {
        if (!loop.TakesApart && Range(loop.Items) is { } range)
        {
            Counted(loop.Span, label, loop.Names[0].Name, loop.Names[0].Type, range, () => { if (loop.Body is { } does) Into(does, Dropped); });
            return;
        }

        // for ((place, mark) in marks.withIndex())
        var items = loop.Items is KotlinDot { Safe: false, Selector: KotlinCall { Callee: KotlinName { Name: "withIndex" }, Arguments.Count: 0 }, Target: var walked } && loop is { TakesApart: true, Names.Count: 2 } ? walked : null;
        var worked = Value(items ?? loop.Items, null);
        Walk(loop.Span, label, worked, items is not null, loop.Names, loop.TakesApart, () => { if (loop.Body is { } does) Into(does, Dropped); });
    }

    /// <summary>A loop over what something holds, each item under the names it is given.</summary>
    private void Walk(SourceSpan span, string? label, Worked items, bool withPlaces, IReadOnlyList<KotlinParameter> names, bool takesApart, Action body)
    {
        var item = ItemOf(items.Type);
        Expr target = null!;
        var does = Collected(() => InScope(() =>
        {
            if (withPlaces)
            {
                target = new CollectionLiteral(span, CollectionKind.Tuple, [new Name(names[0].Span, Declare(names[0].Name, Whole, false)), new Name(names[1].Span, Declare(names[1].Name, names[1].Type ?? item, false))]);
            }
            else if (takesApart)
            {
                var whole = MadeNames.For("item", _made++);
                target = new Name(span, whole);
                TakeApart([.. names.Select(name => name.Name)], new Name(names[0].Span, whole), item, names[0].Span, changes: false);
            }
            else
            {
                target = new Name(names[0].Span, Declare(names[0].Name, names[0].Type ?? item, false));
            }

            body();
        }));

        var walked = withPlaces ? Opaque.Of(items.Value.Span, "the items and where each stands", items.Value) : items.Value;
        AddLoop(span, label, new ForEach(span, target, walked, does, []));
    }

    /// <summary>The numbers a loop counts through: from where, up or down to where, whether that one is among them, and by how much.</summary>
    private sealed record Numbers(Worked From, Worked To, bool HoldsItsEnd, bool GoesDown, Expr? By);

    /// <summary>The range written here - 0..9, 0 until size, 9 downTo 0 step 2, marks.indices - or null for anything else.</summary>
    private Numbers? Range(KotlinExpr expression)
    {
        switch (expression)
        {
            case KotlinBinary { Sign: "step", Left: KotlinBinary { Sign: ".." or "..<" or "until" or "downTo" } stepped, Right: var by }:
                if (Range(stepped) is not { } whole || Value(by, Whole) is not { Value: Literal { Kind: LiteralKind.Integer, Value: long and > 0 } } step) return null;
                return whole with { By = step.Value };

            case KotlinBinary { Sign: ".." or "..<" or "until" or "downTo" } range:
                var ends = InOrder([() => Value(range.Left, null), () => Value(range.Right, null)]);
                return IsWhole(ends[0].Type) && IsWhole(ends[1].Type) ? new Numbers(ends[0], ends[1], range.Sign is ".." or "downTo", range.Sign == "downTo", null) : null;

            case KotlinDot { Safe: false, Selector: KotlinName { Name: "indices" }, Target: var held } places:
                var worked = Value(held, null);
                if (!IsAList(worked.Type) && !IsText(worked.Type)) return null;
                return new Numbers(new Worked(new Literal(places.Span, LiteralKind.Integer, 0L), Whole), new Worked(LengthOf(places.Span, worked.Value), Whole), false, false, null);

            default:
                return null;
        }
    }

    private void Counted(SourceSpan span, string? label, string name, KotlinType? type, Numbers range, Action body)
    {
        // Where it ends is worked out once, before the first time round.
        var to = Held(range.To.Value, range.To.Value.Span, range.To.Type);
        var counts = type ?? range.From.Type;
        InScope(() =>
        {
            var ir = Declare(name, counts, changes: false);
            var counter = new Name(span, ir);
            var starts = new Declare(span, ir, KotlinDeclared.Ir(counts), range.From.Value);
            var goesOn = new Binary(range.To.Value.Span, range.GoesDown ? BinaryOperator.GreaterOrEqual : range.HoldsItsEnd ? BinaryOperator.LessOrEqual : BinaryOperator.Less, counter, to);
            var by = range.By ?? new Literal(span, LiteralKind.Integer, 1L);
            var steps = new Assign(span, counter, by, range.GoesDown ? BinaryOperator.Subtract : BinaryOperator.Add);
            var does = Collected(() => InScope(body));
            AddLoop(span, label, new For(span, [starts], goesOn, [steps], does));
        });
    }
}
