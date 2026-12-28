namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// The names the analysis gives values the program never names: the collection a loop goes through, the subject a switch tests,
/// a value worked out once and used twice. Each starts with a mark no language Axiom reads lets a variable's name start with,
/// so none can be taken for one of the program's own - as <c>$items0</c>, which these were before, could be in JavaScript,
/// where a name may start with a dollar sign, and in PowerShell, where every variable's does.
/// </summary>
public static class MadeNames
{
    private const char Mark = '~';

    /// <summary>The name of what a function gives back, as a contract speaks of it.</summary>
    public const string Result = "~result";

    /// <summary>What the copy of the collection a loop goes through is held for.</summary>
    public const string Items = "items";

    /// <summary>A name for a value held for <paramref name="purpose"/>, told from others of the purpose by its number.</summary>
    public static string For(string purpose, int number) => $"{Mark}{purpose}{number}";

    public static bool IsMade(string name) => name.StartsWith(Mark);

    /// <summary>Whether a name was made to hold a value for this purpose.</summary>
    public static bool IsMadeFor(string purpose, string name) => IsMade(name) && name.AsSpan(1).StartsWith(purpose, StringComparison.Ordinal);
}
