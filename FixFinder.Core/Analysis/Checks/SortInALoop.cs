using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// A Python list sorted again on every pass of a loop that does not change it: sorted(items) makes a new list and sorts it
/// each time it is called, so a loop calling it on a list the loop leaves alone sorts the same items into the same order
/// on every pass, and the work grows with the number of passes times what sorting the list takes. Sorted once before the
/// loop and kept in a name, the loop reads the same list without sorting it again.
/// </summary>
/// <remarks>
/// <para>
/// Only Python's sorted of a list the code names, as the first thing it is given, with nothing else but its key and
/// reverse; a list the loop gives a new value, changes through one of its items, adds to or takes from, or walks over as
/// its own loop variable, is a different list on each pass and is left alone, as is a loop that runs a number of times
/// written into the code. A program that defines a sorted of its own is left alone too.
/// </para>
/// <para>
/// No change is offered: where the sorted list is to be kept, and under what name, is for whoever knows the program to
/// decide - and a list some function the loop calls changes, out of sight of this function, would be sorted rightly each
/// pass.
/// </para>
/// </remarks>
internal static class SortInALoop
{
    public const string Rule = "analysis-sort-in-loop";

    public static IEnumerable<AnalysisFinding> In(IrProgram program, IrFunction function, SourceText source)
    {
        if (program.Language != SourceLanguage.Python || program.AllFunctions.Any(defined => defined.Name == "sorted")) yield break;

        var reported = new HashSet<Call>(ReferenceEqualityComparer.Instance);

        // Outer loops come first, so a sort inside two loops is said against the outer one when neither changes the list.
        foreach (var loop in IrWalk.Statements(function.Body).Where(statement => statement is For or ForEach or While))
        {
            if (FrontOfAListInALoop.RunsAFixedNumberOfTimes(loop, program.Language)) continue;

            var body = PerformanceChecks.BodyOf(loop);
            var changed = PerformanceChecks.ChangedIn(body);
            if (loop is ForEach { Target: var walking }) changed.UnionWith(IrWalk.Names(walking));

            foreach (var call in IrWalk.Statements(body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>())
            {
                if (SortedList(call) is not { } list || changed.Contains(list) || !reported.Add(call)) continue;

                yield return new AnalysisFinding(
                    Rule,
                    call.Span,
                    Message(call, list, loop, source),
                    Severity.Suggestion,
                    Confidence.Likely,
                    FindingKind.Performance,
                    PerformanceChecks.FoundBy)
                {
                    Function = function.FullName,
                };
            }
        }
    }

    /// <summary>The list a call of sorted sorts, when it is a list the code names, given nothing but its key and reverse besides.</summary>
    private static string? SortedList(Call call) =>
        call is { Callee: Name { Identifier: "sorted" }, Arguments: [{ Name: null, Value: Name { Identifier: var list } }, ..] } &&
        call.Arguments.Skip(1).All(argument => argument.Name is "key" or "reverse")
            ? list
            : null;

    private static string Message(Call call, string list, Stmt loop, SourceText source)
    {
        var code = source.Of(call.Span);
        var shown = code.Length is > 0 and <= 80 ? code : $"sorted({list})";

        return $"`{shown}` sorts `{list}` again on every pass of the loop that begins on line {loop.Span.Line}, though nothing in the loop " +
               $"changes `{list}` - the same sorted list, made again each time, so the work grows with the number of passes times sorting `{list}`";
    }
}
