using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>A function of the program that a call runs; <paramref name="Bound"/> when the call supplies its first parameter (self).</summary>
public sealed record CallTarget(IrFunction Function, bool Bound)
{
    /// <summary>
    /// A method a subclass can replace, so what this one returns says nothing certain about what the call returns. Only
    /// top-level, nested and static functions are certainly the code that runs.
    /// </summary>
    public bool Overridable => MayBeReplaced || Function.Owner is not null && !Function.IsStatic && Function.EnclosedBy is null or IrFunction.ModuleBody;

    /// <summary>Whether another class's method may run in its place though it is static, as PHP's <c>static::make()</c> runs the class's own that it is called on.</summary>
    public bool MayBeReplaced { get; init; }

    /// <summary>The parameters the call's own arguments fill.</summary>
    public IReadOnlyList<IrParameter> Parameters => Bound ? Function.Parameters.Skip(1).ToList() : Function.Parameters;
}

/// <summary>
/// Which of the program's own functions a call runs, where the code says so plainly: a function called by name, a
/// method called on self or this, a class's static method, a Python class called to make an object - in the caller's
/// file or, through what its module imports, in another of the program's files. Anything ambiguous - two functions with
/// the name, overloads with the same number of parameters, a name set again - is left unresolved.
/// </summary>
public sealed class CallTargets(IrProgram program)
{
    private JavaScriptModules? _javaScript;
    private PythonModules? _python;
    private readonly Dictionary<IrFunction, HashSet<string>> _localsOf = new(ReferenceEqualityComparer.Instance);

    private JavaScriptModules JavaScript => _javaScript ??= new JavaScriptModules(program);

    private PythonModules Python => _python ??= new PythonModules(program);

    private readonly ILookup<string, IrFunction> _topLevel = program.Functions
        .Where(f => f is { Owner: null, IsMethodOfAnObject: false } && f.Name != IrFunction.ModuleBody && f.EnclosedBy is null or IrFunction.ModuleBody)
        .ToLookup(f => f.Name, StringComparer.Ordinal);

    private readonly ILookup<string, IrFunction> _nested = program.Functions
        .Where(f => !f.IsMethodOfAnObject && f.EnclosedBy is { } outer && outer != IrFunction.ModuleBody)
        .ToLookup(f => $"{f.EnclosedBy}/{f.Name}", StringComparer.Ordinal);

    private readonly ILookup<string, IrClass> _classes = program.Classes.ToLookup(c => c.Name, StringComparer.Ordinal);

    private readonly ILookup<string, IrFunction> _byFullName = program.AllFunctions.ToLookup(f => f.FullName, StringComparer.Ordinal);

    private bool IsPython => program.Language == SourceLanguage.Python;

    /// <summary>
    /// The function a lambda or nested function is written in. Overloads share a name, so it is the one whose code
    /// contains this one's.
    /// </summary>
    public IrFunction? Enclosing(IrFunction function)
    {
        if (function.EnclosedBy is not { } outer) return null;

        var named = _byFullName[outer].Where(f => !ReferenceEquals(f, function)).ToList();
        return named.FirstOrDefault(f => Contains(f.Span, function.Span)) ?? (named.Count == 1 ? named[0] : null);
    }

    private static bool Contains(SourceSpan outer, SourceSpan inner) =>
        outer.File == inner.File && (outer.Line, outer.Column).CompareTo((inner.Line, inner.Column)) <= 0 &&
        (outer.EndLine, outer.EndColumn).CompareTo((inner.EndLine, inner.EndColumn)) >= 0;

    /// <summary>
    /// The class whose methods a function calls by name or on this and self: its own, or - for a lambda or a function
    /// written inside a method - the class of that method, whose object it still has.
    /// </summary>
    public string? ClassOf(IrFunction function)
    {
        if (_classOf.TryGetValue(function, out var known)) return known;

        string? found = null;
        var current = function;

        for (var depth = 0; current is not null && depth < MostNesting; depth++)
        {
            if (current.Owner is { } owner && _classes[owner].Any())
            {
                found = owner;
                break;
            }

            current = Enclosing(current);
        }

        return _classOf[function] = found;
    }

    /// <summary>Worked out once per function: every call a function makes asks, and abstract interpretation asks on every pass.</summary>
    private readonly Dictionary<IrFunction, string?> _classOf = new(ReferenceEqualityComparer.Instance);

    /// <summary>Lambdas inside lambdas are rarely more than a few deep; this only stops a malformed program looping.</summary>
    private const int MostNesting = 32;

    public CallTarget? Resolve(Call call, IrFunction caller, IReadOnlySet<string> callerLocals)
    {
        var arguments = call.Arguments.Count;

        switch (call.Callee)
        {
            case Name { Identifier: var name }:
                if (Single(_nested[$"{caller.FullName}/{name}"]) is { } nested) return new CallTarget(nested, false);
                if (callerLocals.Contains(name) && caller.Name != IrFunction.ModuleBody) return null;

                return program.Language switch
                {
                    SourceLanguage.Python => Around(caller, name) is { Bound: true } around ? around.Inside : Python.Named(name, caller, call.Span),
                    SourceLanguage.JavaScript => Around(caller, name) is { Bound: true } around ? around.Inside : JavaScript.Named(name, caller, call.Span),

                    // Go calls the package's own functions by name, whichever file they are written in.
                    SourceLanguage.Go => Single(_topLevel[name].Where(f => f.Parameters.Count == arguments)) is { } packaged ? new CallTarget(packaged, false) : null,

                    SourceLanguage.C or SourceLanguage.Cpp => Native(name, arguments, caller),

                    // A Rust function called by its name alone is one of no type's own, whichever file and module it is in.
                    SourceLanguage.Rust => Single(_topLevel[name].Where(function => function.Parameters.Count == arguments)) is { } free ? new CallTarget(free, false) : null,

                    // PowerShell looks for a function in every scope open at the time, so one written anywhere may be meant.
                    SourceLanguage.PowerShell => Single(_byFullName[name]) is { Owner: null } only ? new CallTarget(only, false) : null,

                    // A PHP function is every file's once it is declared, and runs whatever it is given over what it takes.
                    SourceLanguage.Php => Single(_topLevel[name]) is { } declared ? new CallTarget(declared, false) : null,

                    // A Bash script calls its own functions, whatever it gives them.
                    SourceLanguage.Bash => Single(_topLevel[name].Where(function => function.Span.File == caller.Span.File)) is { } written ? new CallTarget(written, false) : null,
                    _ => ClassOf(caller) is { } within ? Method(within, name, arguments, bound: false) : null,
                };

            case Member { Target: Name { Identifier: ("self" or "cls" or "this") and var receiver }, MemberName: var method } when ClassOf(caller) is { } owner:
                var found = Method(owner, method, arguments, bound: IsPython);
                return found is not null && program.Language == SourceLanguage.Php && receiver == "this" ? found with { MayBeReplaced = true } : found;

            case Member { Target: Name { Identifier: var type }, MemberName: var method } when !callerLocals.Contains(type) && _classes[type].Any():
                return Method(type, method, arguments, bound: false) is { Function.IsStatic: true } ofTheType ? ofTheType : null;

            // helpers.total(): a function of another module, reached through the module.
            case Member { Target: var holder, MemberName: var key } when program.Language is SourceLanguage.Python or SourceLanguage.JavaScript &&
                                                                         !HeldLocally(holder, caller, callerLocals):
                return IsPython ? Python.Member(holder, key, caller, call.Span) : JavaScript.Member(holder, key, caller, call.Span);

            default:
                return null;
        }
    }

    /// <summary>
    /// The key of a function a call runs that is not in the program read but may be written elsewhere in its file - in
    /// another part of a file read in parts. In Java, a method called by name or on this, or a class's method called on the
    /// class, when that class in the program has no method of the name with as many parameters; in Python, a function called
    /// by a name the program binds nowhere. Null for every other call, and when the class has such a method, which the call
    /// runs or which makes the name an overload that is not told apart.
    /// </summary>
    public string? ElsewhereKey(Call call, IrFunction caller, IReadOnlySet<string> callerLocals)
    {
        // Code outside every function runs in order, before a function in a later part is there to call.
        if (IsPython)
            return call.Callee is Name { Identifier: var called } && caller.Name != IrFunction.ModuleBody && !callerLocals.Contains(called) &&
                   !_nested[$"{caller.FullName}/{called}"].Any() && !Around(caller, called).Bound && Python.BindsNowhere(called, caller)
                ? MethodsElsewhere.KeyOf("", called, 0)
                : null;

        if (program.Language != SourceLanguage.Java) return null;
        var arguments = call.Arguments.Count;

        switch (call.Callee)
        {
            case Name { Identifier: var name }:
                if (_nested[$"{caller.FullName}/{name}"].Any() || callerLocals.Contains(name)) return null;
                return ClassOf(caller) is { } within ? KeyUnlessHeldHere(within, name, arguments) : null;

            case Member { Target: Name { Identifier: "this" }, MemberName: var method } when ClassOf(caller) is { } owner:
                return KeyUnlessHeldHere(owner, method, arguments);

            case Member { Target: Name { Identifier: var type }, MemberName: var method } when !callerLocals.Contains(type) && _classes[type].Any():
                return KeyUnlessHeldHere(type, method, arguments);

            default:
                return null;
        }
    }

    /// <summary>
    /// The key a function of the program is called by from the other parts of a file read in parts: a static method's, by its
    /// class, name and number of parameters; in Python, that of a function written in the file itself, when its name stands
    /// for it. Null for any other, as what a call to one runs is not known from the call.
    /// </summary>
    public string? KeyFromOtherParts(IrFunction function)
    {
        if (function.EnclosedBy is not (null or IrFunction.ModuleBody)) return null;
        if (IsPython) return function.Owner is null && function.Name != IrFunction.ModuleBody && Python.IsWhatItsNameRuns(function) ? MethodsElsewhere.KeyOf("", function.Name, 0) : null;
        return function is { IsStatic: true, Owner: { } owner } ? MethodsElsewhere.KeyOf(owner, function.Name, function.Parameters.Count) : null;
    }

    private string? KeyUnlessHeldHere(string owner, string method, int arguments) =>
        _classes[owner].Any(type => type.Methods.Any(held => held.Name == method && held.Parameters.Count == arguments)) ? null : MethodsElsewhere.KeyOf(owner, method, arguments);

    /// <summary>
    /// What a name means to a function written inside others, before the module is asked: Bound when one of the
    /// functions around it binds the name - with the function it defines under that name, when that is what it binds.
    /// </summary>
    private (bool Bound, CallTarget? Inside) Around(IrFunction caller, string name)
    {
        var current = Enclosing(caller);
        for (var depth = 0; current is not null && current.Name != IrFunction.ModuleBody && depth < MostNesting; depth++)
        {
            if (Single(_nested[$"{current.FullName}/{name}"]) is { } defined) return (true, new CallTarget(defined, false));
            if (LocalsOf(current).Contains(name)) return (true, null);
            current = Enclosing(current);
        }

        return (false, null);
    }

    /// <summary>Whether the name an expression starts from belongs to the caller, or to a function around it, rather than to the module.</summary>
    private bool HeldLocally(Expr holder, IrFunction caller, IReadOnlySet<string> callerLocals) => holder switch
    {
        Name { Identifier: var name } => callerLocals.Contains(name) && caller.Name != IrFunction.ModuleBody || Around(caller, name).Bound,
        Member { Target: var outer } => HeldLocally(outer, caller, callerLocals),
        _ => false,
    };

    /// <summary>
    /// The names a function declares, its parameters among them, worked out once for each function: they depend only on
    /// its own code, and a check asks for them at every call it follows.
    /// </summary>
    internal IReadOnlySet<string> LocalsOf(IrFunction function) =>
        _localsOf.TryGetValue(function, out var known) ? known : _localsOf[function] = IrWalk.LocalNames(function, assigningDeclares: program.Language.AssigningDeclares());

    /// <summary>
    /// A C or C++ function called by name. In a C++ method the class's own methods come first, as C++ looks there before
    /// anywhere else. Otherwise it is the one free function with that name that takes that many arguments, among those
    /// in the caller's own file - where a static function hides any other - or, when that file has none of the name, in
    /// the rest of the program. Two that could both be meant are overloads or rivals, and neither is chosen.
    /// </summary>
    private CallTarget? Native(string name, int arguments, IrFunction caller)
    {
        if (ClassOf(caller) is { } within)
        {
            if (_classes[within].Any(type => type.Methods.Any(method => method.Name == name))) return Method(within, name, arguments, bound: false);

            // A method of that name in any class may be one this class inherits, which C++ would call instead.
            if (program.Classes.Any(type => type.Methods.Any(method => method.Name == name))) return null;
        }

        var named = _topLevel[name].ToList();
        var ownFile = named.Where(function => Places.SameFile(function.Span, caller.Span)).ToList();
        return Single((ownFile.Count > 0 ? ownFile : named).Where(function => Takes(function, arguments))) is { } chosen ? new CallTarget(chosen, false) : null;
    }

    /// <summary>Whether a function takes that many arguments: exactly its parameters, or at least those before a C ... .</summary>
    private static bool Takes(IrFunction function, int arguments) =>
        function.Parameters is [.., { Kind: ParameterKind.Rest }] ? arguments >= function.Parameters.Count - 1 : arguments == function.Parameters.Count;

    private CallTarget? Method(string owner, string name, int arguments, bool bound)
    {
        if (Single(_classes[owner]) is not { } type) return null;

        var named = type.Methods.Where(m => m.Name == name).ToList();
        if (program.MayRunAMethodNotHeld?.Invoke(MethodsElsewhere.KeyOf(owner, name, arguments)) == true) return null;
        if (IsPython) return Single(named) is { } method ? new CallTarget(method, bound && !method.IsStatic) : null;

        // A class of PHP's has one method of a name, and may be given more or fewer arguments than it takes.
        if (program.Language == SourceLanguage.Php) return Single(named) is { } only ? new CallTarget(only, false) : null;

        return Single(named.Where(m => m.Parameters.Count == arguments)) is { } overload ? new CallTarget(overload, false) : null;
    }

    private static T? Single<T>(IEnumerable<T> candidates) where T : class
    {
        using var each = candidates.GetEnumerator();
        if (!each.MoveNext()) return null;
        var first = each.Current;
        return each.MoveNext() ? null : first;
    }
}
