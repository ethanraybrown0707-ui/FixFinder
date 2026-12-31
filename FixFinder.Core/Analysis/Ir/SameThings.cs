namespace FixFinder.Core.Analysis.Ir;

/// <summary>
/// What is the same as what, once two have been given the same: after <c>at = head</c> and <c>least = head->data</c>, at is head, so
/// at->data is head->data, and so it is least.
/// </summary>
internal static class SameThings
{
    /// <summary>The most names one thing is looked for under. A list walked in a loop gives no more than a few.</summary>
    private const int MostNames = 32;

    /// <param name="one">A variable, or a field reached through names alone, as it is written: at, at.data.</param>
    /// <param name="other">The other, in the same way.</param>
    /// <param name="pairs">Every two known to be the same.</param>
    public static bool AreTheSame(string one, string other, IReadOnlyCollection<(string One, string Other)> pairs)
    {
        if (pairs.Count == 0) return false;

        var names = new List<string> { one };
        for (var at = 0; at < names.Count && names.Count < MostNames; at++)
        {
            foreach (var pair in pairs)
            {
                if (Renamed(names[at], pair.One, pair.Other) is { } further && !names.Contains(further)) names.Add(further);
                if (Renamed(names[at], pair.Other, pair.One) is { } back && !names.Contains(back)) names.Add(back);
            }

            if (names.IndexOf(other) > 0) return true;
        }

        return false;
    }

    /// <summary>What a value is in the end: head, for the last of p = p1 = head.</summary>
    public static Expr InTheEnd(Expr value) => value is AssignValue { ValueBeforeAssigning: false, Value: not Opaque, Value: var given } ? InTheEnd(given) : value;

    /// <summary>
    /// Whether what is written into a variable's field may be written into a copy of what it was given: struct point to = from; to.x = 3;
    /// leaves from.x as it was. A pointer to it is no copy, and neither is anything in a language that hands objects on as they are.
    /// </summary>
    public static bool MayHoldACopy(string variable, SourceLanguage language, IReadOnlyDictionary<string, IrType> declared) =>
        language is SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.Go or SourceLanguage.Rust && !(declared.TryGetValue(variable, out var type) && (type.Name.Contains('*') || type.Name == "&"));

    /// <summary>The variable a field is reached through: to, for to.x and to.at.x; null for one reached any other way.</summary>
    public static string? HolderOf(Expr field) => field is Member { Target: var holder } ? holder is Name { Identifier: var name } ? name : HolderOf(holder) : null;

    /// <summary>head.data, for at.data where at is head; null for what does not begin with at.</summary>
    private static string? Renamed(string name, string from, string to) =>
        name == from ? to : name.Length > from.Length && name[from.Length] == '.' && name.StartsWith(from, StringComparison.Ordinal) ? to + name[from.Length..] : null;
}
