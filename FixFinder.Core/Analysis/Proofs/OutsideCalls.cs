using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>
/// The edges of whole-program reasoning, said so a reader knows what nothing found rests on: the calls the program makes to
/// functions that are not in it - its language's library, or code Axiom was not given - which are not followed into; calls
/// sharing a name with one of the program's own functions that could not be tied to it - a method called on an object
/// whose class is not worked out, or a library function of the same name - which are not followed into either; calls to a method a class made from its own could replace, where which one runs depends on the object, so what it gives back
/// is not taken from the one written; calls through a variable holding what is called - a function or class passed in or
/// worked out - where which one is not known; and
/// the functions that call themselves, directly or round a ring, whose calls are followed only by a summary of what each
/// gives back, never call by call. What any of them does inside is never made up.
/// </summary>
public static class OutsideCalls
{
    /// <summary>How many of the functions called from outside, and of those calling themselves, are named; how many there are in all is always said.</summary>
    public const int MostNamed = 8;

    /// <summary>
    /// What the program's calls reach: how many go outside it and the functions they call, most called first, each with how
    /// many times; how many go to a method that could be replaced, and how many of those a class of the program does
    /// replace; how many go through a variable; and the functions that call themselves.
    /// </summary>
    public sealed record Seen(int Calls, IReadOnlyList<(string Function, int Calls)> Functions)
    {
        public IReadOnlyList<(string Function, int Calls)> OwnNotTied { get; init; } = [];
        public int ReplaceableCalls { get; init; }
        public int ReplacedCalls { get; init; }
        public int ThroughVariables { get; init; }
        public IReadOnlyList<string> CallingThemselves { get; init; } = [];
    }

    public static Seen Of(IrProgram program)
    {
        var targets = new CallTargets(program);
        var counted = new Dictionary<string, int>(StringComparer.Ordinal);
        var ownNotTied = new Dictionary<string, int>(StringComparer.Ordinal);
        var ownNames = program.AllFunctions.Where(function => function.Name != IrFunction.ModuleBody).Select(function => function.Name).ToHashSet(StringComparer.Ordinal);
        var calledBy = new Dictionary<IrFunction, HashSet<IrFunction>>(ReferenceEqualityComparer.Instance);
        var (replaceable, replaced, throughVariables) = (0, 0, 0);

        foreach (var function in program.AllFunctions)
        {
            var locals = IrWalk.LocalNames(function, assigningDeclares: program.Language.AssigningDeclares());
            var calls = calledBy[function] = new HashSet<IrFunction>(ReferenceEqualityComparer.Instance);

            foreach (var call in IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>())
            {
                if (targets.Resolve(call, function, locals) is { } target)
                {
                    calls.Add(target.Function);
                    if (!target.Overridable || target.Function.IsConstructor) continue;
                    replaceable++;
                    if (ReplacedBelow(program, target.Function)) replaced++;
                    continue;
                }

                if (call.Callee is Name { Identifier: var local } && locals.Contains(local))
                {
                    throughVariables++;
                    continue;
                }

                if (call.CalleeName is not { Length: > 0 } name) continue;
                var tally = ownNames.Contains(name) ? ownNotTied : counted;
                tally[name] = tally.GetValueOrDefault(name) + 1;
            }
        }

        return new Seen(counted.Values.Sum(), MostCalledFirst(counted))
        {
            OwnNotTied = MostCalledFirst(ownNotTied),
            ReplaceableCalls = replaceable,
            ReplacedCalls = replaced,
            ThroughVariables = throughVariables,
            CallingThemselves = [.. CallingThemselves(calledBy).Select(function => IrText.AsWritten(function.FullName)).Distinct().Order(StringComparer.Ordinal)],
        };
    }

    private static IReadOnlyList<(string Function, int Calls)> MostCalledFirst(Dictionary<string, int> counted) =>
        [.. counted.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => (pair.Key, pair.Value))];

    /// <summary>The functions named, most called first, each with how many times, and how many more there are.</summary>
    private static string Named(IReadOnlyList<(string Function, int Calls)> functions) =>
        string.Join(", ", functions.Take(MostNamed).Select(called => $"{IrText.AsWritten(called.Function).TrimStart('\\')} ({called.Calls})")) +
        (functions.Count > MostNamed ? $" and {functions.Count - MostNamed} more" : "");

    /// <summary>Whether a class made from the method's own - or from one made from it - writes a method of the same name.</summary>
    private static bool ReplacedBelow(IrProgram program, IrFunction method)
    {
        if (method.Owner is not { } owner) return false;

        var below = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Stack<string>([owner]);
        while (waiting.Count > 0)
        {
            var parent = waiting.Pop();
            foreach (var child in program.Classes.Where(type => type.Bases.Contains(parent) && below.Add(type.Name)))
            {
                if (child.Methods.Any(written => written.Name == method.Name)) return true;
                waiting.Push(child.Name);
            }
        }

        return false;
    }

    /// <summary>
    /// The functions on a ring of calls - one calling itself, or each of several calling the next until the last calls the
    /// first - found as the groups of functions that can each reach every other, walked without recursion so a long chain
    /// of calls cannot run out of stack.
    /// </summary>
    private static IEnumerable<IrFunction> CallingThemselves(Dictionary<IrFunction, HashSet<IrFunction>> calledBy)
    {
        var finishedOrder = new List<IrFunction>();
        var visited = new HashSet<IrFunction>(ReferenceEqualityComparer.Instance);

        foreach (var start in calledBy.Keys)
        {
            if (!visited.Add(start)) continue;
            var walking = new Stack<(IrFunction Function, IEnumerator<IrFunction> Next)>();
            walking.Push((start, calledBy[start].GetEnumerator()));

            while (walking.Count > 0)
            {
                var (function, next) = walking.Peek();
                if (next.MoveNext())
                {
                    var callee = next.Current;
                    if (calledBy.ContainsKey(callee) && visited.Add(callee)) walking.Push((callee, calledBy[callee].GetEnumerator()));
                    continue;
                }

                walking.Pop();
                finishedOrder.Add(function);
            }
        }

        var callers = calledBy.Keys.ToDictionary(function => function, _ => new List<IrFunction>(), ReferenceEqualityComparer.Instance);
        foreach (var (caller, callees) in calledBy)
        foreach (var callee in callees.Where(callers.ContainsKey))
            callers[callee].Add(caller);

        var grouped = new HashSet<IrFunction>(ReferenceEqualityComparer.Instance);
        for (var index = finishedOrder.Count - 1; index >= 0; index--)
        {
            var leader = finishedOrder[index];
            if (!grouped.Add(leader)) continue;

            var group = new List<IrFunction> { leader };
            var waiting = new Stack<IrFunction>([leader]);
            while (waiting.Count > 0)
                foreach (var caller in callers[waiting.Pop()].Where(grouped.Add))
                {
                    group.Add(caller);
                    waiting.Push(caller);
                }

            if (group.Count > 1 || calledBy[leader].Contains(leader))
                foreach (var member in group) yield return member;
        }
    }

    /// <summary>The edges of what was followed, as the coverage says them; null when the program has none.</summary>
    public static string? Said(Seen seen)
    {
        var parts = new List<string>();

        if (seen.Calls > 0)
            parts.Add($"Calls to code outside the program: {seen.Calls} call{(seen.Calls == 1 ? "" : "s")} to {seen.Functions.Count} function{(seen.Functions.Count == 1 ? "" : "s")} " +
                      $"from its language's library or code not given - {Named(seen.Functions)} - were not followed into, so nothing found rests on what they do inside.");

        if (seen.OwnNotTied.Count > 0)
        {
            var calls = seen.OwnNotTied.Sum(untied => untied.Calls);
            parts.Add($"{calls} call{(calls == 1 ? " shares a name" : "s share a name")} with one of the program's own functions but could not be tied to it - a method " +
                      $"called on an object whose class was not worked out, or a library function of the same name - so {(calls == 1 ? "it was" : "they were")} not " +
                      $"followed into: {Named(seen.OwnNotTied)}.");
        }

        if (seen.ReplaceableCalls > 0)
        {
            var one = seen.ReplaceableCalls == 1;
            var calls = one ? "1 call goes to a method a class made from its own" : $"{seen.ReplaceableCalls} calls go to methods a class made from their own";
            var replacedSaid = seen.ReplacedCalls == 0 ? ", though no class of the program does" :
                seen.ReplacedCalls == seen.ReplaceableCalls ? (one ? ", and a class of the program does" : ", and a class of the program does replace each") :
                $", {seen.ReplacedCalls} of them to one a class of the program does replace";
            parts.Add($"{calls} could replace{replacedSaid}: which one runs depends on the object, so what such a call gives back is taken as unknown rather " +
                      "than from the method written.");
        }

        if (seen.ThroughVariables > 0)
            parts.Add($"{seen.ThroughVariables} call{(seen.ThroughVariables == 1 ? " goes" : "s go")} through a variable holding what is called - a function or class " +
                      $"passed in or worked out - so which one runs is not known and {(seen.ThroughVariables == 1 ? "it was" : "they were")} not followed into.");

        if (seen.CallingThemselves.Count > 0)
        {
            var named = string.Join(", ", seen.CallingThemselves.Take(MostNamed).Select(function => $"`{function}`"));
            var more = seen.CallingThemselves.Count > MostNamed ? $" and {seen.CallingThemselves.Count - MostNamed} more" : "";
            parts.Add($"{named}{more} call{(seen.CallingThemselves.Count == 1 ? "s itself" : " themselves")}, directly or round a ring: such a call is followed " +
                      $"only by a summary of what the function gives back, worked out from the others' in at most {AbstractChecks.SummaryRounds} rounds, never call by call.");
        }

        return parts.Count == 0 ? null : string.Join(" ", parts);
    }
}
