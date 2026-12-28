using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// A parameter given a new value that nothing in the function reads after - <c>a = b</c> in a <c>swap(a, b)</c> - when the
/// parameter is the function's own copy of what its caller passed: the caller's variable keeps its value, so the change is
/// lost when the function returns. Said in place of a value nothing reads, with the caller that reads its variable after
/// the call when the program holds one, and how the language lets a function change its caller's variable.
/// </summary>
/// <remarks>
/// A C# <c>ref</c> or <c>out</c> parameter and a C++ reference are the caller's own variable, and are never said. The caller
/// is looked for only among plain calls and calls through the class's own name - <c>swap(x, y)</c>, <c>Swap.swap(x, y)</c> - of
/// a function no other function of the program shares a name and a number of parameters with, so each argument is the
/// parameter in its place; and its variable must be read by the first line after the call that names it.
/// </remarks>
internal static class ParameterChangeLost
{
    public const string CheckId = "analysis-parameter-change-lost";

    /// <summary>A caller that hands its variable over and reads it after the call: the call as written, its line, the variable, and where it is read.</summary>
    private sealed record CallerReading(string Call, int CallLine, string Variable, int ReadLine);

    public static string Said(IrProgram program, IrFunction function, IrParameter parameter, string valueWritten, int givenOn, SourceText source)
    {
        var shown = IrText.AsWritten(parameter.Name);
        var owner = IrText.AsWritten(function.Name);
        var position = function.Parameters.ToList().IndexOf(parameter);
        var caller = CallerThatReadsAfter(program, function, position, source);

        var holds = program.Language is SourceLanguage.Python or SourceLanguage.JavaScript or SourceLanguage.PowerShell
            ? $"`{shown}` is `{owner}`'s own name for what its caller passes"
            : $"`{shown}` holds a copy of what the caller of `{owner}` passes";
        var opening = $"{holds}, so giving it `{valueWritten}` on line {givenOn} changes nothing " +
                      $"outside `{owner}`, and no line of `{owner}` reads it after";
        var chain = caller is null
            ? ""
            : $": `{caller.Call}` on line {caller.CallLine} leaves the caller's `{caller.Variable}` as it was, and line {caller.ReadLine} reads it after the call";
        return $"{opening}{chain}; {Fix(program.Language, parameter, shown, owner, caller?.Variable)}";
    }

    /// <summary>How the language lets a function change its caller's variable, in the program's own names.</summary>
    private static string Fix(SourceLanguage language, IrParameter parameter, string shown, string owner, string? callerVariable)
    {
        var typeName = parameter.Type.Name is { Length: > 0 } written && written.All(letter => char.IsLetterOrDigit(letter) || letter is '_')
            ? written
            : null;
        var passed = callerVariable is null ? "the variable's address" : $"`&{callerVariable}`";
        return language switch
        {
            SourceLanguage.C => typeName is null
                ? $"to change the caller's variable, have `{owner}` take a pointer, give what it points to the value, and pass {passed}"
                : $"to change the caller's variable, have `{owner}` take `{typeName} *{shown}`, give `*{shown}` the value, and pass {passed}",
            SourceLanguage.Cpp => typeName is null
                ? $"to change the caller's variable, have `{owner}` take `{shown}` by reference"
                : $"to change the caller's variable, have `{owner}` take `{typeName} &{shown}`, so `{shown}` is the caller's variable",
            SourceLanguage.CSharp => $"to change the caller's variable, give the new value back with return and assign it there, or make the parameter `ref`",
            SourceLanguage.Go => $"to change the caller's variable, give the new value back with return and assign it there, or take a pointer",
            SourceLanguage.Php => $"to change the caller's variable, give the new value back with return and assign it there, or have `{owner}` take `&{shown}`, which is the caller's variable",
            _ => "to change the caller's variable, give the new value back with return and assign it there",
        };
    }

    /// <summary>
    /// A call of the function, anywhere in the program, whose argument in the parameter's place is a variable that the first
    /// line after the call to name it reads - so the caller goes on with the value it had.
    /// </summary>
    private static CallerReading? CallerThatReadsAfter(IrProgram program, IrFunction called, int position, SourceText source)
    {
        if (position < 0) return null;
        var sharingTheName = FunctionIndex.Named(program, called.Name).Count(other => other.Parameters.Count == called.Parameters.Count);
        if (sharingTheName != 1) return null;

        foreach (var caller in program.AllFunctions)
        foreach (var (statement, holder, index) in InnerLoopSharesCounter.Placed(caller.Body))
        foreach (var call in IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<Call>())
        {
            if (!CallsIt(call, called) || call.Arguments.Count != called.Parameters.Count) continue;
            if (call.Arguments[position] is not { Name: null, Value: Name { Identifier: var handed } }) continue;

            foreach (var later in IrWalk.Statements(holder.Skip(index + 1)))
            {
                if (ReadBy(later).Contains(handed))
                    return new CallerReading(Quote(call, source), statement.Span.Line, IrText.AsWritten(handed), later.Span.Line);
                if (ReplacedEachTimeRound.GivenNames(later).Contains(handed)) break;
            }
        }

        return null;
    }

    /// <summary>
    /// The names a statement reads: all it names, but for the plain variable an assignment gives a value to - C's
    /// clicks = 7; names clicks, and reads nothing of it.
    /// </summary>
    private static IEnumerable<string> ReadBy(Stmt statement) => statement switch
    {
        Assign { Target: Name, Compound: null, Value: var value } => IrWalk.Names(value),
        Evaluate { Value: AssignValue { Target: Name, Value: var value } } => IrWalk.Names(value),
        Declare declared => declared.Initial is { } initial ? IrWalk.Names(initial) : [],
        _ => IrWalk.Expressions(statement).SelectMany(IrWalk.Names),
    };

    /// <summary>
    /// Whether the new value hands the parameter to a call that may change what it refers to and give the same one back -
    /// ptr = shrink_array(ptr, size), whose changes to the stack the caller sees through its own pointer - so the change
    /// is not lost. A plain number or truth value is copied whole and cannot be changed that way, and a text method such as
    /// strip or toUpperCase gives a new value and leaves the one it is called on alone.
    /// </summary>
    internal static bool HandsItToACall(Expr value, IrParameter parameter) => IrWalk.Within(value).OfType<Call>().Any(call =>
        call.Arguments.Any(argument => IrWalk.Names(argument.Value).Contains(parameter.Name)) && !CopiedWhole(parameter.Type) ||
        call.Callee is Member { Target: var receiver, MemberName: var method } && IrWalk.Names(receiver).Contains(parameter.Name) &&
        !LeavesWhatItIsCalledOnAlone.Contains(method));

    /// <summary>Whether a type's values are copied whole when passed: whole numbers, real numbers and truth values, never a pointer.</summary>
    private static bool CopiedWhole(IrType type) =>
        type.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } words && words.All(PlainTypeWords.Contains);

    private static readonly HashSet<string> PlainTypeWords = new(StringComparer.Ordinal)
    {
        "int", "long", "short", "char", "signed", "unsigned", "float", "double", "bool", "_Bool", "boolean", "byte", "const", "size_t",
        "int8_t", "int16_t", "int32_t", "int64_t", "uint8_t", "uint16_t", "uint32_t", "uint64_t", "decimal", "uint", "ulong", "ushort", "sbyte",
        "int8", "int16", "int32", "int64", "uint16", "uint32", "uint64", "float32", "float64", "rune", "number",
    };

    /// <summary>Text methods of Python, JavaScript, Java and C# that give back new text and leave the text they are called on as it was.</summary>
    private static readonly HashSet<string> LeavesWhatItIsCalledOnAlone = new(StringComparer.Ordinal)
    {
        "strip", "lstrip", "rstrip", "lower", "upper", "title", "capitalize", "casefold", "replace", "trim", "trimStart", "trimEnd",
        "toUpperCase", "toLowerCase", "substring", "substr", "slice", "concat", "Trim", "TrimStart", "TrimEnd", "ToUpper", "ToLower",
        "Replace", "Substring",
    };

    /// <summary>Whether a call is of the function: by its name alone, or through its class's own name.</summary>
    private static bool CallsIt(Call call, IrFunction called) => call.Callee switch
    {
        Name { Identifier: var name } => name == called.Name,
        Member { Target: Name { Identifier: var owner }, MemberName: var name } => name == called.Name && owner == called.Owner,
        _ => false,
    };

    private static string Quote(Expr expression, SourceText source) =>
        source.Of(expression.Span) is { Length: > 0 } written && expression.Span.EndColumn > expression.Span.Column ? written : IrText.AsWritten(expression);
}
