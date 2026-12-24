using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Generation;

namespace FixFinder.Core.PreciseFixes.Rules.Concurrency;

/// <summary>
/// For a thread's code run here, on this thread - `worker.run()` - where it was meant to run on the new thread, the call made
/// `worker.start()`, which Java's Thread and Python's threading.Thread both have for that.
/// </summary>
/// <remarks>
/// Only a call of `run` with nothing given to it, on the thread the finding names, on the finding's line, where the program's
/// reading says the call is: the word `run` at the end of what is called is the only thing changed.
/// </remarks>
public sealed class ThreadStartRule : IPreciseFixRule
{
    public string Id => "precise-thread-start";

    public FixRuleMetadata Metadata { get; } = new(
        "precise-thread-start", FixRuleCategory.Concurrency, FixRuleTrigger.Analysis,
        new HashSet<string>(StringComparer.Ordinal) { "Java", "Python" },
        new HashSet<string>(StringComparer.Ordinal) { "analysis-run-not-start" },
        new HashSet<string>(StringComparer.Ordinal) { "call" },
        RequiresSemanticModel: true, SupportsBatchApplication: true,
        "a copy with the change must read and build, and the problem must no longer be found");

    public bool IsApplicable(FixContext context) => Change(context) is not null;

    public IEnumerable<RepairCandidate> Generate(FixContext context)
    {
        if (Change(context) is not { } found || context.Request.Line is not { } line) yield break;

        var (newText, thread) = found;
        var title = $"Start `{thread}` on line {line} with `start()`, instead of running its code here with `run()`";
        var explanation = $"`{thread}.run()` runs the thread's code on this thread and waits for it to finish. `{thread}.start()` runs it on the new thread, beside this one.";
        var assumptions = new[]
        {
            $"`{thread}` is meant to run beside this thread. With `start()` this line no longer waits for it, so code after it that needs what the thread did has to wait for it first (`join`).",
        };

        var change = LocalFix.ReplaceLine(Id, title, explanation, context.Source.Path, line, newText);
        yield return new RepairCandidate(Id, CandidateGenerator.SemanticRule, [change], title, explanation, assumptions) { CameFrom = FixOrigin.OwnRule(Id) };
    }

    /// <summary>The line with the thread's `run()` made `start()`, and the thread; null when the finding's call is not there as the reading says.</summary>
    private static (string NewText, string Thread)? Change(FixContext context)
    {
        if (context.Statement is null || context.Request.Line is not { } line || context.Source.Line(line) is not { } text) return null;
        var said = context.Finding.Found ?? context.Finding.Explanation;

        foreach (var call in IrWalk.Expressions(context.Statement).SelectMany(IrWalk.Within).OfType<Call>())
        {
            if (call is not { Callee: Member { Target: Name thread, MemberName: "run" } callee, Arguments.Count: 0 }) continue;
            if (!said.Contains($"`{thread.Identifier}.start()`", StringComparison.Ordinal)) continue;
            if (RuleText.Slice(text, callee.Span, line) is not { } written || !written.EndsWith("run", StringComparison.Ordinal)) continue;

            var runAt = callee.Span.EndColumn - "run".Length;
            return (RuleText.Replaced(text, runAt, callee.Span.EndColumn, "start"), thread.Identifier);
        }

        return null;
    }
}
