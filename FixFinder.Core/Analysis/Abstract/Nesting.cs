using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// Which of a function's variables other code written inside it can see and change, for every function in one program.
/// </summary>
/// <remarks>
/// The answer for a single function depends on every other function in the program, so asking the question afresh each
/// time reads the whole program once per function - and the walk that finds which function encloses which rebuilt its
/// index of the program on every step, making it once per pair of functions. On a ten thousand line file that was
/// sixty-six of the sixty-seven seconds an entire check took, while the analyses it was preparing for took thirty-five
/// milliseconds between them. Both the index and each function's free names are worked out once here and kept - and so
/// is which functions are written inside which, as asking it of every pair of functions made a Go file of 50,000 lines
/// take five seconds here alone.
/// </remarks>
public sealed class Nesting
{
    private readonly IrProgram _program;
    private readonly EnclosingFunctions _enclosing;
    private readonly Dictionary<IrFunction, HashSet<string>> _freeNames = new(ReferenceEqualityComparer.Instance);

    /// <summary>The functions written inside each function.</summary>
    private readonly Dictionary<IrFunction, List<IrFunction>> _writtenInside = new(ReferenceEqualityComparer.Instance);

    /// <summary>Every function but a module's own code, by the file it is in: what a module's variables can be changed by.</summary>
    private readonly Dictionary<string, List<IrFunction>> _inFile = new(StringComparer.OrdinalIgnoreCase);

    public Nesting(IrProgram program)
    {
        _program = program;
        _enclosing = new EnclosingFunctions(program.AllFunctions);

        foreach (var inner in program.AllFunctions)
        {
            if (inner.Name != IrFunction.ModuleBody)
            {
                var file = inner.Span.File;
                if (!_inFile.TryGetValue(file, out var written)) _inFile[file] = written = [];
                written.Add(inner);
            }

            foreach (var outer in _enclosing.Around(inner))
            {
                if (!_writtenInside.TryGetValue(outer, out var inside)) _writtenInside[outer] = inside = [];
                inside.Add(inner);
            }
        }
    }

    /// <summary>
    /// Variables of <paramref name="function"/> that a function written inside it uses - or, for the module, that any
    /// function uses. Those can change during any call, so they are never treated as known.
    /// </summary>
    public HashSet<string> Volatile(IrFunction function)
    {
        // No function of PHP's sees another's variables but those its own words share: global, static, & and use (&$total).
        if (_program.Language == SourceLanguage.Php) return function.OuterNames.ToHashSet(StringComparer.Ordinal);

        // A Bash function changes the script's variables only as it is called, and the reader says which; a trap runs at any time.
        if (_program.Language == SourceLanguage.Bash) return function.AddressTaken.ToHashSet(StringComparer.Ordinal);

        var shared = new HashSet<string>(StringComparer.Ordinal);

        var inside = function.Name == IrFunction.ModuleBody
            ? _inFile.GetValueOrDefault(function.Span.File)
            : _writtenInside.GetValueOrDefault(function);
        foreach (var other in inside ?? [])
        {
            if (ReferenceEquals(other, function)) continue;
            shared.UnionWith(FreeNamesOf(other));
        }

        // A Go variable whose address was taken can be changed through that pointer by any code at all - a goroutine included.
        // C and C++ follow what can change such a variable more closely: see HandedAddresses.
        // Kotlin's and Swift's readers say there which variables code kept for later changes.
        if (_program.Language is SourceLanguage.Go or SourceLanguage.Rust or SourceLanguage.Kotlin or SourceLanguage.Swift) shared.UnionWith(function.AddressTaken);
        if (_program.Language is SourceLanguage.Python or SourceLanguage.JavaScript or SourceLanguage.CSharp) shared.UnionWith(ChangedThroughAMethodKept(function));
        shared.IntersectWith(IrWalk.LocalNames(function));
        return shared;
    }

    /// <summary>
    /// The variables one of whose methods is kept as a value rather than called - pop = stack.pop - so that a call to pop,
    /// which does not name the stack, takes an item out of it.
    /// </summary>
    private static IEnumerable<string> ChangedThroughAMethodKept(IrFunction function)
    {
        var expressions = IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.WithinAndApart).Select(each => each.Expression).ToList();
        var called = new HashSet<Expr>(expressions.OfType<Call>().Select(call => call.Callee), ReferenceEqualityComparer.Instance);
        return expressions.OfType<Member>()
            .Where(member => ChangeWhatTheyAreCalledOn.Contains(member.MemberName) && !called.Contains(member))
            .Select(member => member.Target).OfType<Name>().Select(name => name.Identifier);
    }

    private static readonly HashSet<string> ChangeWhatTheyAreCalledOn = new(StringComparer.Ordinal)
    {
        "append", "appendleft", "extend", "extendleft", "insert", "pop", "popleft", "popitem", "remove", "clear", "add", "discard", "update", "setdefault",
        "push", "shift", "unshift", "splice", "set", "delete", "Add", "AddRange", "Insert", "Remove", "RemoveAt", "Clear", "Push", "Pop", "Enqueue", "Dequeue",
    };

    /// <summary>
    /// The names a function uses that belong to code around it. Only Python makes a variable of the function's own by
    /// assigning it - and there nonlocal or global say when it does not. Elsewhere a C++ lambda's rows += 7, or a
    /// JavaScript function declared inside another assigning its variable, changes the variable outside.
    /// </summary>
    private HashSet<string> FreeNamesOf(IrFunction function) =>
        _freeNames.TryGetValue(function, out var known)
            ? known
            : _freeNames[function] = new HashSet<string>(
                IrWalk.FreeNames(function, assigningDeclares: _program.Language.AssigningDeclares()), StringComparer.Ordinal);

    /// <summary>The functions a function is written inside, from the one around it outwards.</summary>
    public IEnumerable<IrFunction> AroundIt(IrFunction inner) => _enclosing.Around(inner);
}
