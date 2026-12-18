using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>
/// The edge of whole-program reasoning: the calls the program makes to functions that are not in it - its language's
/// library, or code Axiom was not given - which are not followed into. What they do inside is never made up; the report
/// says which they are, so a reader knows what nothing found rests on.
/// </summary>
public static class OutsideCalls
{
    /// <summary>How many of the functions called from outside are named; how many there are in all is always said.</summary>
    public const int MostNamed = 8;

    /// <summary>The calls not followed into: how many, and the functions they call, most called first, each with how many times.</summary>
    public sealed record Seen(int Calls, IReadOnlyList<(string Function, int Calls)> Functions);

    public static Seen Of(IrProgram program)
    {
        var targets = new CallTargets(program);
        var counted = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var function in program.AllFunctions)
        {
            var locals = IrWalk.LocalNames(function, assigningDeclares: program.Language == SourceLanguage.Python);
            foreach (var call in IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>())
            {
                if (targets.Resolve(call, function, locals) is not null || call.CalleeName is not { Length: > 0 } name) continue;
                if (call.Callee is Name { Identifier: var local } && locals.Contains(local)) continue;
                counted[name] = counted.GetValueOrDefault(name) + 1;
            }
        }

        return new Seen(counted.Values.Sum(), [.. counted.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value))]);
    }

    /// <summary>The calls not followed into, as the coverage says them; null when the program makes none.</summary>
    public static string? Said(Seen seen)
    {
        if (seen.Calls == 0) return null;

        var named = string.Join(", ", seen.Functions.Take(MostNamed).Select(f => $"{f.Function} ({f.Calls})"));
        var more = seen.Functions.Count > MostNamed ? $" and {seen.Functions.Count - MostNamed} more" : "";
        return $"Calls to code outside the program: {seen.Calls} call{(seen.Calls == 1 ? "" : "s")} to {seen.Functions.Count} function{(seen.Functions.Count == 1 ? "" : "s")} " +
               $"from its language's library or code not given - {named}{more} - were not followed into, so nothing found rests on what they do inside.";
    }
}
