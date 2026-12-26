using System.Runtime.CompilerServices;

namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// A program's functions grouped once, by their own name and by the function each is written inside, for the checks that
/// ask about other functions while they look at each function in turn. Looking through every function of the program for
/// each would grow with the square of their number: 29,728 functions asked about 29,728 others was most of a 106-second
/// analysis of the 150,000-line Java benchmark, and 250,000 asked about 250,000 others kept a 1,000,000-line Python file's
/// analysis going past 40 minutes. Each answer is the one looking through them all gives, in the same order.
/// </summary>
public static class FunctionIndex
{
    /// <summary>The groups of one program, made the first time it is asked about and kept while the program is.</summary>
    private sealed record Groups(ILookup<string, IrFunction> ByName, ILookup<string, IrFunction> ByEnclosingName);

    private static readonly ConditionalWeakTable<IrProgram, Groups> GroupsOf = new();

    private static Groups Of(IrProgram program) => GroupsOf.GetValue(program, read =>
    {
        var all = read.AllFunctions.ToList();
        return new Groups(
            all.ToLookup(each => each.Name, StringComparer.Ordinal),
            all.Where(each => each.EnclosedBy is not null).ToLookup(each => each.EnclosedBy!, StringComparer.Ordinal));
    });

    /// <summary>Every function of the program with this name, in the order the program holds them; none for a name it lacks.</summary>
    public static IEnumerable<IrFunction> Named(IrProgram program, string name) => Of(program).ByName[name];

    /// <summary>
    /// The functions written inside this one: those whose enclosing function is named as this one is, or by its full name
    /// with its class - every function of the program but this one that says so.
    /// </summary>
    public static IEnumerable<IrFunction> Within(IrProgram program, IrFunction function)
    {
        var byEnclosingName = Of(program).ByEnclosingName;
        var fullName = function.FullName;
        var writtenInside = fullName == function.Name
            ? byEnclosingName[function.Name]
            : byEnclosingName[function.Name].Concat(byEnclosingName[fullName]);
        return writtenInside.Where(nested => !ReferenceEquals(nested, function));
    }
}
