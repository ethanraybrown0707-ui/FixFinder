using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// A loop inside another that counts with the same variable - <c>for (i = 0; i &lt; 3; i++)</c> holding
/// <c>for (i = 0; i &lt; 2; i++)</c>, or Python's <c>for row in rows:</c> holding <c>for row in ...</c> - so the one
/// variable is shared where two were meant. A counted outer loop carries on from wherever the inner loop left the counter:
/// it ends early, or never ends. An outer loop over items still takes its next item, but the lines after the inner loop
/// read the inner loop's last value in place of the outer loop's item.
/// </summary>
/// <remarks>
/// The inner loop must start the variable again - a counted loop whose setup gives it a value not worked out from its old
/// one, or a for-each loop over it - since a loop that carries on from the counter, such as <c>while (i &lt; n &amp;&amp;
/// text[i] == ' ') i++</c>, moves it on on purpose. A counter declared again in the inner loop is a variable of its own
/// and is left alone - except JavaScript's <c>var</c>, which is one variable for the whole function. A counted outer loop is said only when nothing else in its body gives the counter a value; how it
/// ends is worked out only when both loops count up by one from and to whole numbers written in them, with no break,
/// continue or return to cut either short, and the inner loop sits in the outer loop's body itself.
/// </remarks>
internal static class InnerLoopSharesCounter
{
    public const string CheckId = "analysis-inner-loop-shares-counter";

    /// <summary>Names offered for the inner loop's own counter, the first the function does not use.</summary>
    private static readonly string[] OwnCounterNames = ["j", "k", "m", "inner"];

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, string foundBy)
    {
        foreach (var function in program.AllFunctions)
        foreach (var (outer, _, _) in Placed(function.Body))
        {
            var found = outer switch
            {
                For counted => CountedOuter(counted, function),
                ForEach each when each.Target is Name { Identifier: var item } => ItemOuter(each, item, function),
                _ => [],
            };

            foreach (var (span, message, severity, confidence) in found)
                yield return new AnalysisFinding(CheckId, span, message, severity, confidence, FindingKind.Logic, foundBy) { Function = function.FullName };
        }
    }

    /// <summary>A counted loop whose counter an inner loop starts again: the outer loop goes on from where the inner one stopped.</summary>
    private static IEnumerable<(SourceSpan, string, Severity, Confidence)> CountedOuter(For outer, IrFunction function)
    {
        var counters = outer.Setup.Concat(outer.Step).SelectMany(ReplacedEachTimeRound.GivenNames)
            .Where(name => outer.Condition is { } test && IrWalk.Names(test).Contains(name))
            .Distinct(StringComparer.Ordinal);

        foreach (var counter in counters)
        foreach (var (inner, holder, _) in Placed(outer.Body))
        {
            if (InnerName(inner, counter, outer) is not { } innerName) continue;
            if (GivenElsewhereInTheBody(outer.Body, inner, counter)) continue;

            var shown = IrText.AsWritten(counter);
            var ownName = OwnCounterName(function, counter);
            var opening = $"`{shown}` counts the loop on line {outer.Span.Line}, and the loop on line {inner.Span.Line} inside it starts `{shown}` again";

            if (ReferenceEquals(holder, outer.Body) && HowItEnds(outer, inner, counter, innerName) is { } ending)
            {
                var (endsAt, stepsTo, bound, runsAgain, meantRounds, start) = ending;
                var after = $"so when that loop finishes `{shown}` is {endsAt}, and the step on line {outer.Span.Line} makes it {stepsTo}";
                var message = runsAgain
                    ? $"{opening} at {start}, {after}, which `{bound}` still lets through - so the inner loop takes `{shown}` back to {start} each time and the loop " +
                      $"on line {outer.Span.Line} never ends; give the inner loop a counter of its own, such as `{ownName}`"
                    : $"{opening} at {start}, {after}, which `{bound}` stops - so the loop on line {outer.Span.Line} runs once{meantRounds}; give the inner " +
                      $"loop a counter of its own, such as `{ownName}`";
                yield return (inner.Span, message, Severity.Error, Confidence.Certain);
                continue;
            }

            yield return (inner.Span,
                $"{opening}, so each time that loop finishes, the loop on line {outer.Span.Line} carries on from the value it left in `{shown}`, not from " +
                $"where it was; give the inner loop a counter of its own, such as `{ownName}`",
                Severity.Warning, Confidence.Likely);
        }
    }

    /// <summary>A loop over items whose item an inner loop uses too: lines after the inner loop read its last value, not the item.</summary>
    private static IEnumerable<(SourceSpan, string, Severity, Confidence)> ItemOuter(ForEach outer, string item, IrFunction function)
    {
        foreach (var (inner, holder, index) in Placed(outer.Body))
        {
            if (!StartsAgain(inner, item)) continue;
            if (FirstReadAfter(holder, index, item) is not { } reading) continue;

            var shown = IrText.AsWritten(item);
            yield return (reading.Span,
                $"`{shown}` is the item of the loop on line {outer.Span.Line}, and the loop on line {inner.Span.Line} inside it gives `{shown}` values of its own, " +
                $"so line {reading.Span.Line} reads the inner loop's last `{shown}` whenever that loop runs, not the item of the loop on line {outer.Span.Line}; " +
                "give the inner loop's item a name of its own",
                Severity.Warning, Confidence.Likely);
        }
    }

    /// <summary>
    /// Whether a loop starts the variable again: a counted loop whose setup gives it a value not worked out from its old
    /// one - never a declaration, which makes a variable of its own - or a for-each loop over it.
    /// </summary>
    private static bool StartsAgain(Stmt statement, string counter) => InnerName(statement, counter) is not null;

    /// <summary>
    /// The name the inner loop gives the shared variable, when it starts it again: the counter's own, or - for a
    /// JavaScript <c>var</c> declared again in the inner loop's setup, which is the same variable as the outer loop's
    /// <c>var</c> or undeclared counter, though the reader names it apart - the inner declaration's.
    /// </summary>
    private static string? InnerName(Stmt statement, string counter, For? outer = null) => statement switch
    {
        For counted when counted.Setup.Any(setup => ReplacedEachTimeRound.Given(setup) is var (name, value) && name == counter && !IrWalk.Names(value).Contains(counter)) =>
            counter,
        For counted when outer is not null && OuterCounterIsVar(outer.Setup, counter) &&
                         counted.Setup.OfType<Declare>().FirstOrDefault(declared => SameVar(declared, counter)) is { } declaredAgain => declaredAgain.Variable,
        ForEach { Target: Name { Identifier: var target } } when target == counter => counter,
        _ => null,
    };

    /// <summary>Whether the outer loop's counter is one variable for the whole function: declared with var in its setup, or not declared there at all.</summary>
    private static bool OuterCounterIsVar(IReadOnlyList<Stmt> setup, string counter) =>
        setup.OfType<Declare>().FirstOrDefault(declared => declared.Variable == counter) is not { } declared || declared.WholeFunction;

    /// <summary>A var declared again with the counter's name, starting it at a value not worked out from the old one.</summary>
    private static bool SameVar(Declare declared, string counter) =>
        declared.WholeFunction && declared.Variable != counter && IrText.AsWritten(declared.Variable) == IrText.AsWritten(counter) &&
        (declared.Initial is null || !IrWalk.Names(declared.Initial).Any(name => IrText.AsWritten(name) == IrText.AsWritten(counter)));

    /// <summary>
    /// Whether a line of the outer loop's body gives the counter a value other than the inner loop and the setup and step
    /// of other loops that start it again - those are the same mistake, each said where it is.
    /// </summary>
    private static bool GivenElsewhereInTheBody(IReadOnlyList<Stmt> body, Stmt inner, string counter)
    {
        var countingLines = IrWalk.Statements([inner])
            .Concat(IrWalk.Statements(body).OfType<For>().Where(loop => StartsAgain(loop, counter)).SelectMany(loop => loop.Setup.Concat(loop.Step)))
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return IrWalk.Statements(body).Where(statement => !countingLines.Contains(statement))
            .Any(statement => ReplacedEachTimeRound.GivenNames(statement).Contains(counter));
    }

    /// <summary>The first statement after the inner loop, in the block that holds it, that reads the variable before anything gives it a value.</summary>
    private static Stmt? FirstReadAfter(IReadOnlyList<Stmt> holder, int innerIndex, string item)
    {
        for (var later = innerIndex + 1; later < holder.Count; later++)
        {
            var statement = holder[later];
            if (statement is ForEach { Target: Name { Identifier: var target } } each && target == item) return IrWalk.Names(each.Items).Contains(item) ? statement : null;
            if (StartsAgain(statement, item)) return null;
            if (ReplacedEachTimeRound.Given(statement) is var (name, value) && name == item) return IrWalk.Names(value).Contains(item) ? statement : null;
            if (statement is Declare declared && declared.Variable == item) return declared.Initial is { } initial && IrWalk.Names(initial).Contains(item) ? statement : null;
            if (IrWalk.Statements([statement]).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names).Contains(item)) return statement;
        }

        return null;
    }

    /// <summary>
    /// How the outer loop ends, when it can be worked out: both loops count up by one, from and to whole numbers written in
    /// them, with nothing to cut either short. The inner loop leaves the counter where its test stops it - or where it
    /// started, when it never runs - the outer loop's step moves it on by one, and the outer loop's test decides whether it
    /// runs again, which, with the inner loop starting it at the same place each time, it then does for ever.
    /// </summary>
    private static (long EndsAt, long StepsTo, string Bound, bool RunsAgain, string MeantRounds, long Start)? HowItEnds(For outer, Stmt inner, string counter, string innerName)
    {
        if (inner is not For innerLoop) return null;
        if (IrWalk.Statements(outer.Body).Any(CutsShort) ||
            IrWalk.Statements(innerLoop.Body).Any(statement => CutsShort(statement) || ReplacedEachTimeRound.GivenNames(statement).Contains(innerName)))
            return null;
        if (UpByOne(outer, counter) is not var (outerLimit, outerInclusive) || UpByOne(innerLoop, innerName) is not var (innerLimit, innerInclusive)) return null;
        if (StartOf(innerLoop.Setup, innerName) is not { } innerStart) return null;

        var innerRuns = innerInclusive ? innerStart <= innerLimit : innerStart < innerLimit;
        var endsAt = innerRuns ? (innerInclusive ? innerLimit + 1 : innerLimit) : innerStart;
        var stepsTo = endsAt + 1;
        var runsAgain = outerInclusive ? stepsTo <= outerLimit : stepsTo < outerLimit;

        var meantRounds = StartOf(outer.Setup, counter) is { } outerStart && (outerInclusive ? outerLimit - outerStart + 1 : outerLimit - outerStart) is > 1 and var rounds
            ? $" instead of {rounds} times"
            : "";
        var bound = $"{IrText.AsWritten(counter)} {(outerInclusive ? "<=" : "<")} {outerLimit}";
        return (endsAt, stepsTo, bound, runsAgain, meantRounds, innerStart);
    }

    private static bool CutsShort(Stmt statement) => statement is Break or Continue or Return or Throw;

    /// <summary>The whole number a loop's setup starts the counter at.</summary>
    private static long? StartOf(IReadOnlyList<Stmt> setup, string counter) =>
        setup.Select(statement => statement switch
            {
                _ when ReplacedEachTimeRound.Given(statement) is var (name, value) && name == counter => value,
                Declare { Initial: { } initial } declared when declared.Variable == counter => initial,
                _ => null,
            })
            .OfType<Literal>()
            .Select(literal => literal.Value as long?)
            .FirstOrDefault(start => start is not null);

    /// <summary>The limit of a loop counting up by one to a whole number - counter &lt; limit or counter &lt;= limit - and whether the limit is reached.</summary>
    private static (long Limit, bool Inclusive)? UpByOne(For loop, string counter)
    {
        if (loop.Step is not [var step] || !AddsOne(step, counter)) return null;
        return loop.Condition switch
        {
            Binary { Operator: BinaryOperator.Less, Left: Name { Identifier: var name }, Right: Literal { Value: long limit } } when name == counter => (limit, false),
            Binary { Operator: BinaryOperator.LessOrEqual, Left: Name { Identifier: var name }, Right: Literal { Value: long limit } } when name == counter => (limit, true),
            _ => null,
        };
    }

    /// <summary>Whether a step adds one to the counter: i++, ++i, i += 1 or i = i + 1.</summary>
    private static bool AddsOne(Stmt step, string counter) => step switch
    {
        Assign { Target: Name { Identifier: var name }, Compound: BinaryOperator.Add, Value: Literal { Value: 1L } } => name == counter,
        Assign { Target: Name { Identifier: var name }, Compound: null, Value: var value } => name == counter && IsCounterPlusOne(value, counter),
        Evaluate { Value: AssignValue { Target: Name { Identifier: var name }, Value: var value } } => name == counter && IsCounterPlusOne(value, counter),
        _ => false,
    };

    private static bool IsCounterPlusOne(Expr value, string counter) =>
        value is Binary { Operator: BinaryOperator.Add, Left: Name { Identifier: var name }, Right: Literal { Value: 1L } } && name == counter;

    /// <summary>A name the function does not use yet, offered for the inner loop's own counter.</summary>
    private static string OwnCounterName(IrFunction function, string counter)
    {
        var used = IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names)
            .Concat(IrWalk.Statements(function.Body).SelectMany(ReplacedEachTimeRound.GivenNames))
            .Select(IrText.AsWritten)
            .ToHashSet(StringComparer.Ordinal);
        var dollar = counter.StartsWith('$') ? "$" : "";
        return OwnCounterNames.Select(name => dollar + name).FirstOrDefault(name => name != counter && !used.Contains(name)) ?? $"{IrText.AsWritten(counter)}_inner";
    }

    /// <summary>Every statement in a block, however deep, with the block that holds it and where in it it stands.</summary>
    internal static IEnumerable<(Stmt Statement, IReadOnlyList<Stmt> Holder, int Index)> Placed(IReadOnlyList<Stmt> block)
    {
        for (var index = 0; index < block.Count; index++)
        {
            yield return (block[index], block, index);
            foreach (var inner in ReplacedEachTimeRound.Blocks(block[index]))
            foreach (var placed in Placed(inner))
                yield return placed;
        }
    }
}
