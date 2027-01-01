using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Which collections a call to one of the program's own functions certainly leaves as they were - not an item added,
/// taken out or replaced - so what the caller knew of one before the call still holds after it. Once
/// <c>if len(prices) == 0: return 0</c> has run, <c>total(prices) / len(prices)</c> cannot divide by zero when
/// <c>total</c> only adds the prices up.
/// </summary>
/// <remarks>
/// It is a bound, not a guess. A collection is left alone only when the function it is handed to - and every function
/// that one calls - changes nothing that was there before the call, only values it makes itself, and the parameter the
/// collection fills is only looked at: measured, gone through, read from, compared, tested, or handed to a builtin that
/// reads it or to another function that only looks at it. Anything else counts as a change: a method not known only to
/// look, code that is not the program's own or that a subclass can replace, a field or item written to, the collection
/// kept under another name or handed back, or the function waiting or yielding, which lets other code run in between.
/// </remarks>
public sealed partial class ArgumentsLeftAlone(IrProgram program, CallTargets targets)
{
    /// <summary>
    /// Python builtins that change nothing they are given. Those that call a function they are handed - map and filter
    /// the first thing given, sorted, min and max their key - are asked about that function too.
    /// </summary>
    private static readonly IReadOnlySet<string> LookingBuiltins = new HashSet<string>(StringComparer.Ordinal)
    {
        "abs", "all", "any", "ascii", "bin", "bool", "chr", "dict", "divmod", "enumerate", "filter", "float", "format", "frozenset",
        "hash", "hex", "id", "input", "int", "isinstance", "issubclass", "iter", "len", "list", "map", "max", "min", "oct", "ord",
        "pow", "print", "range", "repr", "reversed", "round", "set", "sorted", "str", "sum", "tuple", "type", "zip",
    };

    /// <summary>Python builtins whose result is a value of its own, not one of the things they were given.</summary>
    private static readonly IReadOnlySet<string> MakingBuiltins = new HashSet<string>(StringComparer.Ordinal)
    {
        "abs", "bin", "bool", "chr", "dict", "divmod", "float", "format", "frozenset", "hash", "hex", "id", "input", "int",
        "isinstance", "len", "list", "oct", "ord", "pow", "range", "repr", "round", "set", "sorted", "str", "sum", "tuple",
    };

    /// <summary>
    /// Methods that only look at what they are called on, in the languages they belong to: Python's list, dictionary,
    /// set and text methods, and the collection and text readers of Java, C# and JavaScript. A view that can change
    /// what it shows - Java's keySet, values and subList - is not one of them.
    /// </summary>
    internal static readonly IReadOnlySet<string> LookingMethods = new HashSet<string>(StringComparer.Ordinal)
    {
        "count", "index", "copy", "get", "isdisjoint", "issubset", "issuperset", "union", "intersection", "difference",
        "symmetric_difference", "capitalize", "casefold", "center", "endswith", "find", "isalnum", "isalpha", "isdecimal", "isdigit",
        "islower", "isnumeric", "isspace", "istitle", "isupper", "join", "ljust", "lower", "lstrip", "partition", "removeprefix",
        "removesuffix", "replace", "rfind", "rindex", "rjust", "rpartition", "rsplit", "rstrip", "split", "splitlines", "startswith",
        "strip", "swapcase", "title", "upper", "zfill", "format",
        "size", "isEmpty", "contains", "containsKey", "containsValue", "indexOf", "lastIndexOf", "getOrDefault", "equals", "hashCode",
        "toString", "charAt", "substring", "startsWith", "endsWith", "trim", "toUpperCase", "toLowerCase", "includes", "at", "slice",
        "concat", "Contains", "ContainsKey", "ContainsValue", "IndexOf", "LastIndexOf", "Equals", "GetHashCode", "ToString",
        "StartsWith", "EndsWith", "Trim", "ToUpper", "ToLower", "Substring",
    };

    /// <summary>Python's dictionary views, which only show what the dictionary holds: nothing is added or taken out through one.</summary>
    private static readonly IReadOnlySet<string> PythonViews = new HashSet<string>(StringComparer.Ordinal) { "keys", "values", "items" };

    /// <summary>Sizes read as a field: an array's length, a list's Count.</summary>
    private static readonly IReadOnlySet<string> SizeFields = new HashSet<string>(StringComparer.Ordinal) { "length", "Length", "Count" };

    /// <summary>What prints - System.out.println, Console.WriteLine, console.log - which shows values and changes none of them.</summary>
    private static readonly IReadOnlySet<(string Receiver, string Method)> Printing = new HashSet<(string, string)>
    {
        ("out", "println"), ("out", "print"), ("out", "printf"), ("Console", "WriteLine"), ("Console", "Write"),
        ("console", "log"), ("console", "error"), ("console", "warn"), ("console", "info"),
        ("fmt", "Println"), ("fmt", "Printf"), ("fmt", "Print"), ("fmt", "Sprintf"),
    };

    private readonly IrProgram _program = program;
    private readonly CallTargets _targets = targets;

    private readonly Dictionary<IrFunction, int> _numberOf = program.AllFunctions
        .Select((function, number) => (function, number))
        .ToDictionary(each => each.function, each => each.number, (IEqualityComparer<IrFunction>)ReferenceEqualityComparer.Instance);

    /// <summary>Every name the program gives a function or class of its own: a builtin or a method by that name is the program's, not the library's.</summary>
    private readonly HashSet<string> _namesTheProgramDefines =
        program.AllFunctions.Select(function => function.Name).Concat(program.Classes.Select(type => type.Name)).ToHashSet(StringComparer.Ordinal);

    private readonly Dictionary<int, IReadOnlySet<string>> _localsOf = [];
    private readonly Dictionary<int, bool> _changesNothing = [];
    private readonly HashSet<int> _askingWhetherChangesNothing = [];
    private readonly Dictionary<(int Function, string Parameter), bool> _onlyLooksAt = [];
    private readonly HashSet<(int Function, string Parameter)> _askingWhetherOnlyLooksAt = [];

    /// <summary>Whether an answer being worked out leaned on a question still being answered further out.</summary>
    private bool _leanedOnUnanswered;

    private bool IsPython => _program.Language == SourceLanguage.Python;

    /// <summary>
    /// Whether the call certainly leaves the collection given as its argument at <paramref name="position"/> as it was:
    /// the call runs one of the program's own functions, which no subclass can replace, that changes nothing that was
    /// there before it ran and only looks at the parameter that argument fills.
    /// </summary>
    public bool LeavesAlone(Call call, int position, IrFunction caller, IReadOnlySet<string> callerLocals) =>
        position < call.Arguments.Count &&
        _targets.Resolve(call, caller, callerLocals) is { Overridable: false } target &&
        ParameterFilled(call, position, target) is { } parameter &&
        ChangesNothing(target.Function) &&
        OnlyLooksAt(target.Function, parameter);

    /// <summary>The parameter an argument fills - by its keyword, or by its place when none before it is named - or null when that is not plain.</summary>
    private static string? ParameterFilled(Call call, int position, CallTarget target)
    {
        if (call.Arguments.Any(argument => argument.Value is Opaque { What: "unpacked" })) return null;

        var given = call.Arguments[position];
        var parameters = target.Parameters;
        var filled = given.Name is { } keyword
            ? parameters.FirstOrDefault(parameter => parameter.Name == keyword && parameter.Kind is ParameterKind.Normal or ParameterKind.KeywordOnly)
            : call.Arguments.Take(position).All(argument => argument.Name is null) && position < parameters.Count && parameters[position].Kind == ParameterKind.Normal
                ? parameters[position]
                : null;

        return filled is { ByReference: false } ? filled.Name : null;
    }

    /// <summary>
    /// A question about a function asked again while it is being answered - a function that calls itself - is taken as
    /// yes for now: a change has to be made somewhere, and whichever function makes it answers no. An answer of yes that
    /// leaned on such a question is kept only once nothing it leaned on is still being answered.
    /// </summary>
    private bool Answer<TQuestion>(Dictionary<TQuestion, bool> answered, HashSet<TQuestion> asking, TQuestion question, Func<bool> workOut)
        where TQuestion : notnull
    {
        if (answered.TryGetValue(question, out var known)) return known;
        if (!asking.Add(question))
        {
            _leanedOnUnanswered = true;
            return true;
        }

        var leanedBefore = _leanedOnUnanswered;
        _leanedOnUnanswered = false;
        var answer = workOut();
        asking.Remove(question);

        var nothingStillAsked = _askingWhetherChangesNothing.Count == 0 && _askingWhetherOnlyLooksAt.Count == 0;
        if (!answer || !_leanedOnUnanswered || nothingStillAsked) answered[question] = answer;
        _leanedOnUnanswered |= leanedBefore;
        return answer;
    }

    private IReadOnlySet<string> LocalsOf(IrFunction function)
    {
        var number = _numberOf[function];
        if (!_localsOf.TryGetValue(number, out var locals))
            _localsOf[number] = locals = IrWalk.LocalNames(function, assigningDeclares: _program.Language.AssigningDeclares());
        return locals;
    }

    /// <summary>
    /// Whether running the function changes nothing that was there before it ran: it writes only its own variables and
    /// the lists and objects it makes itself, and calls only what changes nothing either.
    /// </summary>
    private bool ChangesNothing(IrFunction function) =>
        Answer(_changesNothing, _askingWhetherChangesNothing, _numberOf[function], () =>
        {
            if (function.OuterNames.Count > 0 || function.IsAsync) return false;

            var locals = LocalsOf(function);
            var made = MadeByTheFunction(function, locals);
            var statements = IrWalk.Statements(function.Body).ToList();

            return statements.All(statement => StatementChangesNothing(statement, locals, made)) &&
                statements.SelectMany(IrWalk.Expressions).SelectMany(expression => IrWalk.WithinAndApart(expression))
                    .All(each => ExpressionChangesNothing(each.Expression, each.BoundAround, function, locals, made));
        });

    private bool StatementChangesNothing(Stmt statement, IReadOnlySet<string> locals, IReadOnlySet<string> made) => statement switch
    {
        Assign assign => WritesOnlyItsOwn(assign.Target, locals, made, compound: assign.Compound is not null),
        ForEach loop => BindsOnlyLocals(loop.Target, locals),
        Using or OpaqueStmt => false,
        _ => true,
    };

    /// <summary>
    /// Whether a write goes only to the function's own: one of its variables, or an item or field of a list or object it
    /// made itself. Adding to a variable in place - total += price - is adding to what it holds, so that has to be its own.
    /// </summary>
    private static bool WritesOnlyItsOwn(Expr target, IReadOnlySet<string> locals, IReadOnlySet<string> made, bool compound) => target switch
    {
        Name { Identifier: var name } => locals.Contains(name) && (!compound || made.Contains(name)),
        CollectionLiteral unpacked => !compound && unpacked.Items.All(item => WritesOnlyItsOwn(item, locals, made, compound: false)),
        ElementAccess or Member or Slice => Root(target) is { } root && made.Contains(root),
        _ => false,
    };

    private static bool BindsOnlyLocals(Expr target, IReadOnlySet<string> locals) => target switch
    {
        Name { Identifier: var name } => locals.Contains(name),
        CollectionLiteral unpacked => unpacked.Items.All(item => BindsOnlyLocals(item, locals)),
        _ => false,
    };

    /// <summary>The variable an item or field belongs to: items for items[0], point for point.x.y.</summary>
    private static string? Root(Expr expression) => expression switch
    {
        Name { Identifier: var name } => name,
        ElementAccess element => Root(element.Target),
        Member member => Root(member.Target),
        Slice slice => Root(slice.Target),
        _ => null,
    };

    private bool ExpressionChangesNothing(Expr expression, IReadOnlySet<string> boundAround, IrFunction function, IReadOnlySet<string> locals,
        IReadOnlySet<string> made) => expression switch
    {
        Call call => CallChangesNothing(call, boundAround, function, locals, made),
        AssignValue assigned => WritesOnlyItsOwn(assigned.Target, locals, made, compound: false),
        Opaque { What: "await" or "yield" } => false,
        _ => true,
    };

    private bool CallChangesNothing(Call call, IReadOnlySet<string> boundAround, IrFunction function, IReadOnlySet<string> locals,
        IReadOnlySet<string> made)
    {
        switch (call.Callee)
        {
            case Name { Identifier: var builtin } when IsLibraryBuiltin(builtin, locals):
                return FunctionsHandedOnChangeNothing(builtin, call, locals);

            case Member { MemberName: var method } when IsLooking(method):
                return true;

            case Member { Target: var receiver } when Root(receiver) is { } root && made.Contains(root) && !boundAround.Contains(root):
                return true;

            case Member { Target: Name { Identifier: "math" } } when IsPython && IsLibraryName("math", locals):
                return true;

            case Member { Target: Name { Identifier: "Math" } } when !IsPython && IsLibraryName("Math", locals):
                return true;

            case Member { Target: var printer, MemberName: var method } when PrinterName(printer) is { } receiver && Printing.Contains((receiver, method)):
                return true;
        }

        return _targets.Resolve(call, function, locals) is { Overridable: false } target && ChangesNothing(target.Function);
    }

    /// <summary>The last name of what is printed through: out for System.out, Console, console.</summary>
    private string? PrinterName(Expr printer) => printer switch
    {
        Member { Target: Name { Identifier: "System" }, MemberName: "out" } when !_namesTheProgramDefines.Contains("System") => "out",
        Name { Identifier: var name and ("Console" or "console") } when !_namesTheProgramDefines.Contains(name) => name,
        Name { Identifier: "fmt" } when _program.Language == SourceLanguage.Go && !_namesTheProgramDefines.Contains("fmt") => "fmt",
        _ => null,
    };

    private bool IsLibraryBuiltin(string name, IReadOnlySet<string> locals) => IsPython && LookingBuiltins.Contains(name) && IsLibraryName(name, locals);

    /// <summary>A name that is the library's: not a variable of the function's, nor anything the program defines.</summary>
    private bool IsLibraryName(string name, IReadOnlySet<string> locals) => !locals.Contains(name) && !_namesTheProgramDefines.Contains(name);

    private bool IsLooking(string method) =>
        !_namesTheProgramDefines.Contains(method) && (LookingMethods.Contains(method) || IsPython && PythonViews.Contains(method));

    /// <summary>The functions a builtin is handed to call - map's and filter's first, the key of sorted, min and max - change nothing either.</summary>
    private bool FunctionsHandedOnChangeNothing(string builtin, Call call, IReadOnlySet<string> locals)
    {
        var handedOn = builtin switch
        {
            "map" or "filter" => call.Arguments.Where(argument => argument.Name is null).Take(1),
            "sorted" or "min" or "max" => call.Arguments.Where(argument => argument.Name == "key"),
            _ => [],
        };

        return handedOn.All(argument => argument.Value switch
        {
            // A lambda's body is walked with the function's own code, so what it calls is asked about there.
            Opaque { What: "lambda" } => true,
            Literal { Kind: LiteralKind.Null } => true,
            Name { Identifier: var name } when IsLibraryBuiltin(name, locals) => true,
            Name { Identifier: var name } when !locals.Contains(name) =>
                _program.AllFunctions.Where(each => each.Name == name && each.Owner is null).ToList() is { Count: > 0 } named && named.All(ChangesNothing),
            _ => false,
        });
    }

    /// <summary>
    /// The function's own variables that only ever hold what it makes itself - a literal, a new list or object, a sum or
    /// a copy - so a list one holds was not there before the call, and adding to it changes nothing anyone else has.
    /// </summary>
    private IReadOnlySet<string> MadeByTheFunction(IrFunction function, IReadOnlySet<string> locals)
    {
        var alwaysMade = new Dictionary<string, bool>(StringComparer.Ordinal);
        void Bound(string name, bool madeHere) => alwaysMade[name] = alwaysMade.GetValueOrDefault(name, true) && madeHere;

        foreach (var statement in IrWalk.Statements(function.Body))
        {
            switch (statement)
            {
                case Assign { Target: Name { Identifier: var name }, Compound: null, Value: var value }:
                    Bound(name, IsMadeHere(value, locals));
                    break;
                case Assign { Target: CollectionLiteral unpacked, Compound: null }:
                    foreach (var name in IrWalk.Names(unpacked)) Bound(name, false);
                    break;
                case Declare declared:
                    Bound(declared.Variable, declared.Initial is null || IsMadeHere(declared.Initial, locals));
                    break;
                case ForEach loop:
                    foreach (var name in IrWalk.Names(loop.Target)) Bound(name, false);
                    break;
                case Using { Variable: { } variable }:
                    foreach (var name in IrWalk.Names(variable)) Bound(name, false);
                    break;
                case Try attempt:
                    foreach (var name in attempt.Handlers.Select(handler => handler.Variable).OfType<string>()) Bound(name, false);
                    break;
                case OpaqueStmt opaque:
                    foreach (var name in opaque.MayAssign) Bound(name, false);
                    break;
            }

            foreach (var assigned in IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<AssignValue>())
                if (assigned.Target is Name { Identifier: var name }) Bound(name, IsMadeHere(assigned.Value, locals));
        }

        var parameters = function.Parameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
        return alwaysMade.Where(each => each.Value && locals.Contains(each.Key) && !parameters.Contains(each.Key))
            .Select(each => each.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>A value the expression makes there and then, rather than one that was already there: and and or hand back one of their sides.</summary>
    private bool IsMadeHere(Expr value, IReadOnlySet<string> locals) => value switch
    {
        Literal or CollectionLiteral or NewObject or Unary => true,
        Opaque { What: "list comprehension" or "set comprehension" or "dictionary comprehension" or "formatted text" } => true,
        Call { Callee: Name { Identifier: var builtin } } => IsPython && MakingBuiltins.Contains(builtin) && IsLibraryName(builtin, locals),
        Binary { Operator: not (BinaryOperator.And or BinaryOperator.Or) } => true,
        Conditional choice => IsMadeHere(choice.WhenTrue, locals) && IsMadeHere(choice.WhenFalse, locals),
        Cast cast => IsMadeHere(cast.Value, locals),
        _ => false,
    };

    /// <summary>
    /// Whether the function only looks at what fills the parameter: it never assigns the parameter or anything through
    /// it, and every use of it measures it, goes through it, reads an item, compares it, tests it, or hands it to a
    /// builtin that reads it or to another of the program's functions that only looks at it. Handing it back, keeping it
    /// under another name or in a list, or calling a method not known only to look, are not looking.
    /// </summary>
    private bool OnlyLooksAt(IrFunction function, string parameter) =>
        Answer(_onlyLooksAt, _askingWhetherOnlyLooksAt, (_numberOf[function], parameter), () =>
        {
            var reading = new ParameterReading(this, function, parameter, LocalsOf(function));
            return IrWalk.Statements(function.Body).All(reading.OnlyLooksIn);
        });

    /// <summary>The uses of one parameter in one function, each judged in its place.</summary>
    private sealed class ParameterReading(ArgumentsLeftAlone asking, IrFunction function, string parameter, IReadOnlySet<string> locals)
    {
        private bool IsParameter(Expr expression) => expression is Name { Identifier: var name } && name == parameter;

        private bool Mentions(Expr? expression) => expression is not null && IrWalk.Names(expression).Contains(parameter, StringComparer.Ordinal);

        public bool OnlyLooksIn(Stmt statement) => statement switch
        {
            Assign assign => !Mentions(assign.Target) && Looks(assign.Value),
            Declare declared => declared.Variable != parameter && (declared.Initial is null || Looks(declared.Initial)),
            If branch => Tests(branch.Condition),
            While loop => Tests(loop.Condition),
            For loop => loop.Condition is null || Tests(loop.Condition),
            AssertThat check => Tests(check.Condition) && (check.Message is null || Looks(check.Message)),
            ForEach loop => !Mentions(loop.Target) && (IsParameter(loop.Items) || Looks(loop.Items)),
            Using used => !Mentions(used.Variable) && Looks(used.Resource),
            Try attempt => attempt.Handlers.All(handler => handler.Variable != parameter),
            OpaqueStmt opaque => !opaque.MayAssign.Contains(parameter) && opaque.Parts.All(Looks),
            _ => IrWalk.Expressions(statement).All(Looks),
        };

        /// <summary>Whether an expression whose value goes on somewhere - assigned, handed back, handed on - only looks at the parameter.</summary>
        private bool Looks(Expr expression) => expression switch
        {
            Name { Identifier: var name } => name != parameter,
            Call call => CallOnlyLooks(call),
            Member { Target: var target, MemberName: var field } when IsParameter(target) => SizeFields.Contains(field),
            ElementAccess { Target: var target, Key: var key } when IsParameter(target) => Looks(key),
            Slice { Target: var target } slice when IsParameter(target) => new[] { slice.Lower, slice.Upper, slice.Step }.OfType<Expr>().All(Looks),
            Binary { Operator: BinaryOperator.And or BinaryOperator.Or } either => Looks(either.Left) && Looks(either.Right),
            Binary other => ReadsOrLooks(other.Left) && ReadsOrLooks(other.Right),
            Unary { Operator: UnaryOperator.Not } negation => Tests(negation.Operand),
            Conditional choice => Tests(choice.Test) && Looks(choice.WhenTrue) && Looks(choice.WhenFalse),
            AssignValue assigned => !Mentions(assigned.Target) && Looks(assigned.Value),
            Opaque { What: "list comprehension" or "set comprehension" or "dictionary comprehension" or "generator" or "formatted text" } opaque =>
                opaque.Parts.All(ReadsOrLooks) && opaque.Apart.All(Looks),
            Opaque opaque => opaque.Parts.All(Looks) && opaque.Apart.All(Looks),
            _ => IrWalk.Children(expression).All(Looks),
        };

        /// <summary>The parameter itself is read here - an operand, a list a comprehension goes through, a value shown - or the expression only looks.</summary>
        private bool ReadsOrLooks(Expr expression) => IsParameter(expression) || Looks(expression);

        /// <summary>Whether a condition only looks at the parameter: testing it for being empty is looking, as are and, or and not of tests.</summary>
        private bool Tests(Expr condition) => condition switch
        {
            _ when IsParameter(condition) => true,
            Binary { Operator: BinaryOperator.And or BinaryOperator.Or } either => Tests(either.Left) && Tests(either.Right),
            Unary { Operator: UnaryOperator.Not } negation => Tests(negation.Operand),
            _ => Looks(condition),
        };

        private bool CallOnlyLooks(Call call)
        {
            switch (call.Callee)
            {
                case Member { Target: var receiver, MemberName: var method } when IsParameter(receiver):
                    return asking.IsLooking(method) && call.Arguments.All(argument => Looks(argument.Value));

                case Name { Identifier: var builtin } when asking.IsLibraryBuiltin(builtin, locals):
                    return call.Arguments.All(argument => ReadsOrLooks(argument.Value));
            }

            if (!Looks(call.Callee)) return false;

            var handedTheParameter = call.Arguments.Select((argument, position) => (argument, position))
                .Where(each => IsParameter(each.argument.Value))
                .Select(each => each.position)
                .ToList();
            if (!call.Arguments.Where(argument => !IsParameter(argument.Value)).All(argument => Looks(argument.Value))) return false;
            if (handedTheParameter.Count == 0) return true;

            return asking._targets.Resolve(call, function, locals) is { Overridable: false } target &&
                handedTheParameter.All(position => ParameterFilled(call, position, target) is { } filled && asking.OnlyLooksAt(target.Function, filled));
        }
    }
}
