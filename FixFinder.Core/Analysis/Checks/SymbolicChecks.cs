using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Settles, path by path, what abstract interpretation could only call possible. A line that can fail gets the inputs
/// that make it fail; a line no path can make fail - once every path has been followed - is dropped as a false alarm;
/// and a line that some path is certain to fail on is reported even where the joined-up abstract values could not see it.
/// </summary>
public static class SymbolicChecks
{
    public const string FoundBy = "symbolic execution";

    public const string Confirmed = "abstract interpretation, confirmed by symbolic execution";

    private static readonly HashSet<string> Settled = new(StringComparer.Ordinal)
    {
        "analysis-division-by-zero", "analysis-null-used", "analysis-index-out-of-range", "analysis-empty-collection", Failures.BelowZero, Failures.RangeBackwards,
    };

    /// <summary>Whether following paths settles what this check found - fails for the inputs found, or no path makes it fail.</summary>
    public static bool CanSettle(string checkId) => Settled.Contains(checkId);

    /// <param name="following">What following paths has come to so far in this check of the program, to add this search to.</param>
    public static IEnumerable<AnalysisFinding> Refine(ControlFlowGraph graph, Evaluator evaluator, IReadOnlyList<AnalysisFinding> found, SourceText source,
        PathFollowing? following = null)
    {
        var report = new SymbolicExecutor(graph, evaluator.Language, evaluator.Locals ?? new HashSet<string>(), evaluator.Volatile, evaluator.DeclaredTypes)
        {
            MostWork = following?.Share ?? SymbolicExecutor.MostWorkOfOneFunction,
            MayReturnNull = call => evaluator.CallReturns?.Invoke(call) is { MayBeNull: true },
            GivesBackNumber = call => evaluator.CallReturns?.Invoke(call) is { IsNumber: true } given ? (given.Number, given.MayBe(ValueKind.Real)) : null,
            OwnTypes = evaluator.OwnTypes,
            EnumCases = evaluator.EnumCases,
            Addresses = evaluator.Addresses,
            LeavesArgumentAlone = evaluator.LeavesArgumentAlone,
            Quoted = evaluator.Language is SourceLanguage.PowerShell or SourceLanguage.Php or SourceLanguage.Rust or SourceLanguage.Bash or SourceLanguage.Swift or
                SourceLanguage.C or SourceLanguage.Cpp or SourceLanguage.Go
                ? expression => IrText.Kept(expression) ?? (source.Whole(expression.Span) is { Length: > 0 } text ? text : IrText.AsWritten(expression))
                : null,
        }.Explore();
        following?.Add(report);
        var refined = new List<AnalysisFinding>();

        foreach (var finding in found)
        {
            if (!Settled.Contains(finding.CheckId))
            {
                refined.Add(finding);
                continue;
            }

            var mayDrop = report.Complete && finding.Confidence == Confidence.Possible;

            var isThere = report.Outcomes.TryGetValue((finding.CheckId, finding.Span), out var outcome);

            if (finding.Confidence == Confidence.Possible && outcome is not { Witness.Facts.Count: > 0 } && SameQuestion.AskedWhereGivenAndWhereUsed(graph.Function, finding.Span)) continue;

            // Most of Rust's numbers are of a type that starts at 0, which says nothing of whether one is ever 0: only a way the
            // code can go that makes it 0 does.
            if (evaluator.Language == SourceLanguage.Rust && finding.Confidence == Confidence.Possible && outcome?.Witness is not { Facts.Count: > 0 }) continue;
            if (evaluator.Language == SourceLanguage.Swift && finding is { Confidence: Confidence.Possible, CheckId: not "analysis-null-used" } && outcome?.Witness is not { Facts.Count: > 0 }) continue;

            // current!! after a walk down a chain: that index is 4 is not why current is null, so an example that names nothing
            // null or empty has left the reason out.
            if (evaluator.Language is SourceLanguage.Kotlin or SourceLanguage.Swift && finding is { Confidence: Confidence.Possible, CheckId: "analysis-null-used" } &&
                outcome?.Witness is { IsComplete: false, Facts: { Count: > 0 } facts } && !facts.Any(SaysNothingIsThere)) continue;
            if (evaluator.Language == SourceLanguage.Swift && RestsOnWhatIsNotFollowed(finding, outcome?.Witness, graph.Function)) continue;

            if (isThere && outcome is not null)
            {
                // A line that could fail, now shown to fail for the inputs found: said as that - "When `flag` is False, `items`
                // is empty here, so `items.pop()` fails" - in place of "can still be empty here", which said only that it might.
                if (outcome.CanFail)
                    refined.Add(outcome.Witness is { Facts.Count: > 0 } witness
                        ? finding with
                        {
                            Message = finding.Confidence == Confidence.Possible ? Message(finding.CheckId, finding.Span, outcome, evaluator.Language, source, graph.Function) : finding.Message,
                            Witness = witness.ToString(), WitnessValues = witness.Values, WitnessIsComplete = witness.IsComplete, FoundBy = Confirmed,
                        }
                        : finding);
                else if (!(mayDrop && !outcome.Unsure))
                    refined.Add(finding);
            }
            else if (!(mayDrop && !report.Evaluated.Contains(finding.Span)))
            {
                refined.Add(finding);
            }
        }

        foreach (var ((check, span), outcome) in report.Outcomes)
        {
            // A way that fails only if items of the function's own list are as it took them is said as possible: FixFinder
            // does not follow what such a list holds, so it cannot say the way is ever taken.
            if (!(outcome.Forced || outcome.FromInput || outcome.Unfollowed is not null) ||
                found.Any(f => f.CheckId == check && f.Span.File == span.File && f.Span.Line == span.Line)) continue;

            var ofNull = evaluator.Language == SourceLanguage.Php && check == "analysis-null-used" ? PhpNull.At(graph.Function, span, outcome.Culprit) : null;
            refined.Add(new AnalysisFinding(check, span, Message(check, span, outcome, evaluator.Language, source, graph.Function), ofNull is { Stops: false } ? Severity.Warning : Severity.Error,
                outcome.Forced ? Confidence.Likely : Confidence.Possible, FindingKind.Runtime, FoundBy)
            {
                Raises = ofNull?.Raises,
                Witness = outcome.Witness is { Facts.Count: > 0 } witness ? witness.ToString() : null,
                WitnessValues = outcome.Witness?.Values,
                WitnessIsComplete = outcome.Witness is { Facts.Count: > 0, IsComplete: true },
            });
        }

        return refined;
    }

    private static string Message(string check, SourceSpan span, Outcome outcome, SourceLanguage language, SourceText source, IrFunction function) =>
        Failing(check, span, outcome, language, source, function) + SharedWith(outcome);

    /// <summary>What a value is where a check says it fails: nothing, 0 or empty. An index is outside by more than its own value.</summary>
    private static string? FailingState(string check, string none) => check switch
    {
        "analysis-null-used" => none,
        "analysis-division-by-zero" => "0",
        "analysis-empty-collection" => "empty",
        Failures.BelowZero => "below 0",
        _ => null,
    };

    /// <summary>
    /// What a witness says besides that the value itself is what makes it fail - `wait` is 0 - which the message has said:
    /// for a parameter, that it is left out, or what it is passed.
    /// </summary>
    private static (string When, bool ItselfFails) Besides(Witness witness, string culprit, string? state, IrFunction function)
    {
        // What random.nextInt(4) returns is what `random.nextInt(4)` is, so it is said once: it is 0, or outside the list when it is 3.
        var returned = $"what `{culprit}` returns is ";
        var facts = witness.Facts.Select(fact => fact.StartsWith(returned, StringComparison.Ordinal) ? $"{(state is null ? "it" : $"`{culprit}`")} is {fact[returned.Length..]}" : fact).ToList();
        var itself = $"`{culprit}` is {state}";
        if (state is null || !facts.Contains(itself)) return ((witness with { Facts = facts }).ToString(), false);

        var parameter = function.Parameters.FirstOrDefault(candidate => IrText.AsWritten(candidate.Name) == culprit);
        var others = facts.Where(fact => fact != itself).ToList();
        if (parameter is not null)
            others.Insert(0, state switch
            {
                "0" => "it is passed 0",
                "empty" => "it is passed an empty one",

                // JavaScript gives a parameter nothing was passed for the value undefined.
                "undefined" => "it is left out or passed undefined",
                _ when parameter.Default is Literal { Kind: LiteralKind.Null } => "it is left out",
                _ => $"it is passed {state}",
            });
        return (string.Join(" and ", others), parameter is null);
    }

    /// <summary>
    /// When other names hold the same list on the failing path - b after b = a - a change made through one of them may be
    /// why this one is empty, and saying so turns a puzzling finding into an obvious one.
    /// </summary>
    private static string SharedWith(Outcome outcome)
    {
        if (outcome.Collection is not { } collection || outcome.SharedWith.Count == 0) return "";

        var name = IrText.AsWritten(collection);
        var named = string.Join(" and ", outcome.SharedWith.Select(other => $"`{IrText.AsWritten(other)}`"));
        return outcome.SharedWith.Count == 1
            ? $". {named} is the same list as `{name}`, so a change made through {named} is made to `{name}` too"
            : $". {named} are the same list as `{name}`, so a change made through any of them is made to `{name}` too";
    }

    private static string Failing(string check, SourceSpan span, Outcome outcome, SourceLanguage language, SourceText source, IrFunction function)
    {
        string Quote(Expr expression) => source.Of(expression.Span) is { Length: > 0 } text ? text : IrText.AsWritten(expression);

        var whole = source.Of(span) is { Length: > 0 } text ? text : "this";
        var culprit = outcome.Culprit is { } value ? Quote(value) : "the value";
        var none = Failures.Nothing(language, outcome.Nothing ?? NothingKind.NullOrUndefined);

        var onNothing = language == SourceLanguage.Php ? PhpNull.At(function, span, outcome.Culprit).Does($"`{whole}`") : $"`{whole}` fails with {OnNothing(language, whole, culprit, SetAt(function, span))}";
        var onEmpty = language == SourceLanguage.Php ? Failures.GivenNothing(whole) : Failures.TakingFromEmpty(language, whole);
        var onZero = Failures.DividingByZero(language, forWhatIsLeft: language == SourceLanguage.Rust && check == "analysis-division-by-zero" && TakesWhatIsLeft(function, span));
        var state = FailingState(check, none);
        var (indexed, onOutside) = Failures.OutsideOf(language, check == "analysis-index-out-of-range" ? TypeIndexedAt(function, span) : null);

        if (check == Failures.RangeBackwards) return EndsBeforeItStarts(whole, outcome);

        if (!outcome.Forced)
        {
            var unfollowed = outcome.FromInput ? null : outcome.Unfollowed;
            var when = unfollowed is { Count: > 0 } ways ? WaysTaken(ways, Quote, language) : outcome.Witness?.ToString() ?? "for some input";
            if (unfollowed is not { Count: > 0 } && outcome.Witness is { } shown && Besides(shown, culprit, state, function) is var (besides, itself))
            {
                if (itself || besides.Length == 0)
                {
                    var fails = check switch
                    {
                        "analysis-null-used" => onNothing,
                        "analysis-division-by-zero" => $"`{whole}` fails with {onZero}",
                        Failures.BelowZero => $"it fails with {Failures.TakingBelowZero(language)}",
                        _ => $"`{whole}` fails with {onEmpty}",
                    };
                    return $"`{culprit}` can be {state} here,{(besides.Length == 0 ? "" : $" when {besides},")} and then {fails}";
                }

                when = besides;
            }

            var failing = check switch
            {
                "analysis-division-by-zero" => $"`{culprit}` is 0 when {when}, so `{whole}` fails with {onZero}",
                "analysis-index-out-of-range" => $"`{culprit}` is outside the {indexed} when {when}, so `{whole}` fails with {onOutside}",
                "analysis-null-used" => $"`{culprit}` is {none} when {when}, so {onNothing}",
                Failures.BelowZero => $"`{culprit}` is below 0 when {when}, so it fails with {Failures.TakingBelowZero(language)}",
                _ => $"`{culprit}` is empty when {when}, so `{whole}` fails with {onEmpty}",
            };
            return unfollowed is { Count: > 0 } tested ? $"{failing} - Axiom cannot tell what {ListsOf(tested, Quote)} by then, so this may never happen" : failing;
        }

        // The way through that is certain to fail, with an input that takes the program down it when one is known. The input
        // is one example the solver found, not every input that fails - if a == b: 1 / (a - b) fails for every a equal to b,
        // and the solver gives a = 0 and b = 0 - so it is said as an example of the way, never as its whole condition.
        if (outcome.Witness is { Facts.Count: > 0 } path)
        {
            var said = Besides(path, culprit, state, function).When;
            var example = said.Length == 0 ? "," : $" - for example when {said} -";
            return check switch
            {
                "analysis-division-by-zero" => $"On one way through the code `{culprit}` is always 0 here{example} so `{whole}` fails with {onZero}",
                "analysis-index-out-of-range" => $"On one way through the code `{culprit}` is always outside the {indexed} here{example} so `{whole}` fails with {onOutside}",
                "analysis-null-used" => $"On one way through the code `{culprit}` is always {none} here{example} so {onNothing}",
                Failures.BelowZero => $"On one way through the code `{culprit}` is always below 0 here{example} so it fails with {Failures.TakingBelowZero(language)}",
                _ => $"On one way through the code `{culprit}` is always empty here{example} so `{whole}` fails with {onEmpty}",
            };
        }

        return check switch
        {
            "analysis-division-by-zero" => $"On one way through the code `{culprit}` is always 0 here, so `{whole}` fails with {onZero}",
            "analysis-index-out-of-range" => $"On one way through the code `{culprit}` is always outside the {indexed} here, so `{whole}` fails with {onOutside}",
            "analysis-null-used" => $"On one way through the code `{culprit}` is always {none} here, so {onNothing}",
            Failures.BelowZero => $"On one way through the code `{culprit}` is always below 0 here, so it fails with {Failures.TakingBelowZero(language)}",
            _ => $"On one way through the code `{culprit}` is always empty here, so `{whole}` fails with {onEmpty}",
        };
    }

    /// <summary>Whether a fact of an example is of something that is not there, and so may be why a value is null: "`head` is null", "`marks` is empty".</summary>
    private static bool SaysNothingIsThere(string fact) => fact.EndsWith(" is null", StringComparison.Ordinal) || fact.EndsWith(" is nil", StringComparison.Ordinal) || fact.EndsWith(" is empty", StringComparison.Ordinal);

    /// <summary>
    /// Whether the way a Swift line fails rests on something that is not followed, and that the code around it may well rule out: a number
    /// another function gives being 0, a count below 0, a map without a key the loop around is taking from it, or an iterator that gave nil
    /// and then an item, which none does.
    /// </summary>
    private static bool RestsOnWhatIsNotFollowed(AnalysisFinding finding, Witness? witness, IrFunction function)
    {
        if (finding.CheckId == "analysis-null-used" && finding.Confidence == Confidence.Possible && IsOfAMapGoneThrough(function, finding.Span)) return true;
        if (witness is not { IsComplete: false }) return false;
        if (witness.Facts.Any(fact => Regex.IsMatch(fact, @"count` is -\d"))) return true;
        if (finding.CheckId == "analysis-below-zero") return witness.Facts.Any(fact => fact.StartsWith("what `", StringComparison.Ordinal));
        return finding.CheckId == "analysis-index-out-of-range" && IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Opaque>()
            .Where(part => part.What == SwiftForms.NextIfAny).GroupBy(next => IrText.Of(next.Parts[0])).Any(sameIterator => sameIterator.Count() > 1);
    }

    /// <summary>
    /// Whether what may be nil at a place is an item of a map, <c>ages[name]!</c>, whose key comes from that map: from its keys, kept in a
    /// list or not, or from the map itself, by a loop around or by where it stands in the list.
    /// </summary>
    private static bool IsOfAMapGoneThrough(IrFunction function, SourceSpan span)
    {
        var statements = IrWalk.Statements(function.Body).ToList();
        if (statements.SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).FirstOrDefault(part => part.Span == span) is not { } place) return false;
        if (IrWalk.Within(place).OfType<ElementAccess>().FirstOrDefault() is not { } item) return false;

        var map = IrText.Of(item.Target);
        bool IsFromTheMap(Expr items) => IrWalk.Within(items).Any(part => IrText.Of(part) == map);
        var fromIt = statements.SelectMany(statement => statement switch
        {
            Declare { Initial: { } given } kept when IsFromTheMap(given) => [kept.Variable],
            Assign { Target: Name { Identifier: var kept }, Value: var given } when IsFromTheMap(given) => [kept],
            _ => Array.Empty<string>(),
        }).ToHashSet(StringComparer.Ordinal);

        var keys = IrWalk.Names(item.Key).ToHashSet(StringComparer.Ordinal);
        if (keys.Overlaps(fromIt)) return true;
        return statements.OfType<ForEach>().Any(loop => (IsFromTheMap(loop.Items) || IrWalk.Names(loop.Items).Any(fromIt.Contains)) &&
            IrWalk.Bound(loop.Target).Concat(loop.Body.OfType<Declare>().Where(made => made.Initial is not null && IrWalk.Names(made.Initial).Intersect(IrWalk.Bound(loop.Target)).Any()).Select(made => made.Variable))
                .Any(keys.Contains));
    }

    /// <summary>What is said of a range that ends before it starts: <c>1...marks.count</c>, where marks is empty.</summary>
    private static string EndsBeforeItStarts(string range, Outcome outcome)
    {
        var fails = $"so it fails with {Failures.MakingARangeBackwards}";
        if (!outcome.Forced) return $"`{range}` ends before it starts when {outcome.Witness?.ToString() ?? "its numbers are so"}, {fails}";
        return outcome.Witness is { Facts.Count: > 0 } path
            ? $"On one way through the code `{range}` always ends before it starts here - for example when {path} - {fails}"
            : $"On one way through the code `{range}` always ends before it starts here, {fails}";
    }

    /// <summary>
    /// How the failing way took the items it tested: "`done[i]` is true every time it is tested" - the way a search that
    /// finds nothing goes, which is all that leaves its answer at the value it started with.
    /// </summary>
    private static string WaysTaken(IReadOnlyList<UnfollowedItem> ways, Func<Expr, string> quote, SourceLanguage language)
    {
        var (yes, no) = (Failures.True(language), Failures.False(language));

        return string.Join(" and ", ways.GroupBy(way => quote(way.Item), StringComparer.Ordinal).Take(2).Select(tested =>
        {
            var truths = tested.Select(way => way.True).Distinct().ToList();
            return truths switch
            {
                [var only] when tested.Count() == 1 => $"`{tested.Key}` is {(only ? yes : no)}",
                [var only] => $"`{tested.Key}` is {(only ? yes : no)} every time it is tested",
                _ => $"`{tested.Key}` is {yes} on some turns and {no} on others",
            };
        }));
    }

    /// <summary>The lists those items are taken from, each named once: "`done` holds", "`a` and `b` hold".</summary>
    private static string ListsOf(IReadOnlyList<UnfollowedItem> ways, Func<Expr, string> quote)
    {
        var lists = ways.Select(way => quote(way.Item is ElementAccess { Target: var list } ? list : way.Item)).Distinct(StringComparer.Ordinal).Take(2).ToList();
        return lists.Count == 1 ? $"`{lists[0]}` holds" : $"`{lists[0]}` and `{lists[1]}` hold";
    }

    /// <summary>What using nothing fails with, which in Python depends on the use: AttributeError for x.name, TypeError for x[0] and for walking it.</summary>
    private static string OnNothing(SourceLanguage language, string whole, string culprit, string? propertySet) =>
        language == SourceLanguage.Rust ? Failures.TakingOutOfNone(whole)
        : language == SourceLanguage.PowerShell && propertySet is not null ? Failures.SettingAPropertyOfNothing(propertySet) : Failures.UsingNothing(language, takingAnItem: !whole.StartsWith(culprit + ".", StringComparison.Ordinal));

    /// <summary>Whether the division at a place asks for what is left over: <c>total % groups</c>, or <c>total %= groups</c>.</summary>
    private static bool TakesWhatIsLeft(IrFunction function, SourceSpan span) =>
        IrWalk.Statements(function.Body).Any(statement => statement is Assign { Compound: BinaryOperator.Modulo } && statement.Span == span ||
            IrWalk.Expressions(statement).SelectMany(IrWalk.Within).Any(part => part is Binary { Operator: BinaryOperator.Modulo } && part.Span == span));

    /// <summary>The property given a value at a place, where one is: Name in $user.Name = "Ann".</summary>
    private static string? SetAt(IrFunction function, SourceSpan span) =>
        IrWalk.Statements(function.Body).OfType<Assign>().Select(assign => assign.Target).OfType<Member>().FirstOrDefault(target => target.Span == span)?.MemberName;

    /// <summary>The type declared of what is asked for a position at a place: String for word in word[3]. Null where none is.</summary>
    private static IrType? TypeIndexedAt(IrFunction function, SourceSpan span) =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<ElementAccess>().FirstOrDefault(item => item.Span == span) is { Target: Name { Identifier: var name } } &&
        AbstractChecks.DeclaredTypes(function).TryGetValue(name, out var type) ? type : null;
}
