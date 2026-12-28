using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// What the files read declare between them - functions, classes and constants - so that a call is read by the function it runs.
/// PHP pays no heed to the case of a function's, a class's or a method's name, so each is kept as its own declaration spells it.
/// </summary>
internal sealed class PhpDeclared
{
    private readonly Dictionary<string, List<PhpFunction>> _functions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<PhpClass>> _classes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<PhpFunction>> _methods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<PhpExpr>> _constants = new(StringComparer.Ordinal);

    /// <summary>The variables outside every function that a function says are <c>global</c>, and so may change.</summary>
    public HashSet<string> Globals { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether a file reads another in, so that there may be code, and names, that are not among those read.</summary>
    public bool ReadsOthersIn { get; private set; }

    public void Gather(IReadOnlyList<PhpStatement> statements, IReadOnlyList<PhpItemDeclared> alsoDeclared)
    {
        foreach (var statement in PhpWalk.Statements(statements)) Gather(statement);
        foreach (var item in alsoDeclared) Gather(item);
    }

    private void Gather(PhpStatement statement)
    {
        switch (statement)
        {
            case PhpDeclareItem { Item: var item }:
                Gather(item);
                break;
            case PhpGlobal { Names: var names }:
                Globals.UnionWith(names);
                break;
            case PhpDo { Value: PhpCall { Callee: PhpName called, Arguments: [{ Value: PhpLiteral { Value: string name } }, { Value: var value }, ..] } } when Same(called.Last, "define"):
                Add(_constants, name, value);
                break;
        }

        foreach (var expression in PhpWalk.Expressions(statement).SelectMany(PhpWalk.Within))
        {
            switch (expression)
            {
                case PhpInclude:
                    ReadsOthersIn = true;
                    break;
                case PhpNew { Written: { } written }:
                    GatherMethods(written);
                    break;
            }
        }
    }

    private void Gather(PhpItemDeclared item)
    {
        switch (item)
        {
            case PhpFunction function:
                Add(_functions, function.Name, function);
                break;
            case PhpClass type:
                Add(_classes, type.Name, type);
                GatherMethods(type);
                break;
            case PhpConstant constant:
                Add(_constants, constant.Name, constant.Value);
                break;
        }
    }

    private void GatherMethods(PhpClass type)
    {
        foreach (var method in type.Methods) Add(_methods, method.Name, method);
    }

    private static void Add<T>(Dictionary<string, List<T>> into, string name, T value)
    {
        if (!into.TryGetValue(name, out var held)) into[name] = held = [];
        held.Add(value);
    }

    public static bool Same(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

    /// <summary>The functions of the program a name can mean, whichever namespace each is in.</summary>
    public IReadOnlyList<PhpFunction> Functions(string name) => _functions.GetValueOrDefault(name) ?? [];

    public IReadOnlyList<PhpFunction> Methods(string name) => _methods.GetValueOrDefault(name) ?? [];

    /// <summary>The one class of the program that has a name, or null where none or several do.</summary>
    public PhpClass? Class(string name) => _classes.GetValueOrDefault(name) is [var only] ? only : null;

    /// <summary>A class's name as its declaration spells it.</summary>
    public string ClassName(string name) => _classes.GetValueOrDefault(name) is [var first, ..] ? first.Name : name;

    /// <summary>A method's name as its declarations spell it, where they agree.</summary>
    public string MethodName(string name) => Methods(name) is [var first, ..] all && all.All(each => each.Name == first.Name) ? first.Name : name;

    /// <summary>The value of a constant declared once, in all the files read, and written out: a number, a text, true or false.</summary>
    public PhpLiteral? Constant(string name) => _constants.GetValueOrDefault(name) is [var only] ? WrittenOut(only) : null;

    /// <summary>The value of a class's own constant where no other class can give it another: <c>private const</c>, or one of a class that is final or that none here extends.</summary>
    public PhpLiteral? ClassConstant(PhpClass type, string name) =>
        type.Constants.Where(constant => constant.Name == name).ToList() is [var only] ? WrittenOut(only.Value) : null;

    private static PhpLiteral? WrittenOut(PhpExpr value) => value switch
    {
        PhpLiteral { Kind: LiteralKind.Integer or LiteralKind.Real or LiteralKind.Boolean or LiteralKind.Text } literal => literal,
        PhpUnary { Sign: "-", Operand: PhpLiteral { Value: long whole } number } => number with { Value = -whole },
        PhpUnary { Sign: "-", Operand: PhpLiteral { Value: double real } number } => number with { Value = -real },
        _ => null,
    };

    /// <summary>
    /// Whether a call by a function's name may change the variable it is given at a place: a parameter of the program's own
    /// written <c>&amp;$items</c>, one of PHP's own that it says it takes by reference, or a function that is neither, which is
    /// written somewhere that was not read.
    /// </summary>
    public bool MayChange(string function, int place) =>
        Functions(function) is { Count: > 0 } own ? own.Any(each => TakesByReference(each, place))
        : PhpFunctions.Named(function)?.Changes(place) ?? true;

    /// <summary>As <see cref="MayChange"/>, for a method: which class's it is is not known, so any the program has of the name may be meant.</summary>
    public bool MethodMayChange(string method, int place) =>
        Methods(method) is { Count: > 0 } own ? own.Any(each => TakesByReference(each, place)) : true;

    private static bool TakesByReference(PhpFunction function, int place) =>
        place < function.Parameters.Count ? function.Parameters[place].ByReference : function.Parameters is [.., { TakesTheRest: true, ByReference: true }];
}

/// <summary>Goes through PHP's syntax tree.</summary>
internal static class PhpWalk
{
    /// <summary>Every statement of a run and those inside them, but not those of a function, a class or a closure written among them.</summary>
    public static IEnumerable<PhpStatement> Statements(IEnumerable<PhpStatement> statements)
    {
        foreach (var statement in statements)
        {
            yield return statement;
            foreach (var inner in Statements(Inside(statement))) yield return inner;
        }
    }

    private static IEnumerable<PhpStatement> Inside(PhpStatement statement) => statement switch
    {
        PhpBlock block => block.Body,
        PhpIf choice => choice.Then.Concat(choice.Else),
        PhpWhile loop => loop.Body,
        PhpFor loop => loop.Body,
        PhpForEach loop => loop.Body,
        PhpSwitch choice => choice.Cases.SelectMany(each => each.Body),
        PhpTry attempt => attempt.Body.Concat(attempt.Catches.SelectMany(each => each.Body)).Concat(attempt.Finally),
        _ => [],
    };

    /// <summary>The expressions a statement itself holds, not those of the statements inside it.</summary>
    public static IEnumerable<PhpExpr> Expressions(PhpStatement statement) => statement switch
    {
        PhpDo { Value: var value } => [value],
        PhpEcho echo => echo.Values,
        PhpIf choice => [choice.Condition],
        PhpWhile loop => [loop.Condition],
        PhpFor loop => [.. loop.Setup, .. loop.Conditions, .. loop.Step],
        PhpForEach { Key: { } key } loop => [loop.Items, key, loop.Value],
        PhpForEach loop => [loop.Items, loop.Value],
        PhpSwitch choice => [choice.Subject, .. choice.Cases.Select(each => each.Label).OfType<PhpExpr>()],
        PhpReturn { Value: { } value } => [value],
        PhpStatic kept => kept.Variables.Select(each => each.Initial).OfType<PhpExpr>(),
        PhpUnset unset => unset.Values,
        _ => [],
    };

    /// <summary>An expression and all those inside it, but not a closure's own code.</summary>
    public static IEnumerable<PhpExpr> Within(PhpExpr expression) => Children(expression).SelectMany(Within).Prepend(expression);

    public static IEnumerable<PhpExpr> Children(PhpExpr expression) => expression switch
    {
        PhpTemplate template => template.Parts,
        PhpVariableVariable variable => [variable.Name],
        PhpUnary unary => [unary.Operand],
        PhpBinary binary => [binary.Left, binary.Right],
        PhpStep step => [step.Target],
        PhpAssign assign => [assign.Target, assign.Value],
        PhpCast cast => [cast.Value],
        PhpConditional choice => [choice.Test, .. choice.WhenTrue is { } first ? [first] : Array.Empty<PhpExpr>(), choice.WhenFalse],
        PhpInstanceOf test => [test.Value, test.Type],
        PhpIndex index => index.Key is { } key ? [index.Target, key] : [index.Target],
        PhpProperty property => property.Worked is { } worked ? [property.Target, worked] : [property.Target],
        PhpStaticProperty property => property.Worked is { } worked ? [property.Type, worked] : [property.Type],
        PhpClassConstant constant => constant.Worked is { } worked ? [constant.Type, worked] : [constant.Type],
        PhpCall call => [call.Callee, .. Given(call.Arguments)],
        PhpMethodCall call => [call.Target, .. call.Worked is { } worked ? [worked] : Array.Empty<PhpExpr>(), .. Given(call.Arguments)],
        PhpStaticCall call => [call.Type, .. call.Worked is { } worked ? [worked] : Array.Empty<PhpExpr>(), .. Given(call.Arguments)],
        PhpNew created => [created.Type, .. Given(created.Arguments)],
        PhpArray array => array.Items.OfType<PhpItem>().SelectMany(item => item.Key is { } key ? new[] { key, item.Value } : [item.Value]),
        PhpMatch match => [match.Subject, .. match.Arms.SelectMany(arm => (arm.Values ?? []).Append(arm.Gives))],
        PhpIsSet test => test.Values,
        PhpIsEmpty test => [test.Value],
        PhpThrow thrown => [thrown.Value],
        PhpExit { Value: { } value } => [value],
        PhpPrint print => [print.Value],
        PhpClone clone => [clone.Value],
        PhpInclude include => [include.File],
        PhpYield yielded => new[] { yielded.Key, yielded.Value }.OfType<PhpExpr>(),
        _ => [],
    };

    private static IEnumerable<PhpExpr> Given(IReadOnlyList<PhpArgument>? arguments) => (arguments ?? []).Select(argument => argument.Value);
}
