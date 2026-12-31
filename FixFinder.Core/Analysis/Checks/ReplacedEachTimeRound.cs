using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// A total given a new value each time round a loop instead of being added to: <c>total = 0</c>, then
/// <c>for price in prices: total = price</c>, then <c>print(total)</c>. Each time round throws the last value away, so after
/// the loop the variable holds only what the last time round gave - 0 when there was none - not all of them together.
/// </summary>
/// <remarks>
/// Said only when all of it holds: the variable starts at 0 or at empty text just before the loop; the loop gives it a value
/// on one line of its own body, not under a test, and on no other line; that value does not use the variable's old one but
/// does use something that changes each time round - the loop's item, its counter, or what its body works out; nothing else
/// in the loop reads the variable, and the loop has no break, which would make the last value the one it stopped at; and the
/// lines after the loop read the variable before giving it another value. A variable kept as the last one seen starts at
/// None or null rather than 0, and is left alone - and so is one a loop gives from a chain it follows to its end,
/// <c>while (tree) { max = tree->GetMaxItem(); tree = tree->GetRightmostChild(); }</c>, where the last node is the one wanted.
/// </remarks>
internal static class ReplacedEachTimeRound
{
    public const string CheckId = "analysis-total-replaced-each-time";

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, SourceText source, string foundBy)
    {
        foreach (var function in program.AllFunctions)
        foreach (var finding in InBlock(function.Body, function, program.Language, source, foundBy))
            yield return finding;
    }

    private static IEnumerable<AnalysisFinding> InBlock(IReadOnlyList<Stmt> block, IrFunction function, SourceLanguage language, SourceText source, string foundBy)
    {
        for (var index = 0; index < block.Count; index++)
        {
            foreach (var inner in Blocks(block[index]))
            foreach (var finding in InBlock(inner, function, language, source, foundBy))
                yield return finding;

            if (Loop(block[index]) is not var (body, changing, readByTheLoop)) continue;
            if (IrWalk.Statements(body).Any(statement => statement is Break)) continue;

            foreach (var replacing in body)
            {
                if (Given(replacing) is not var (total, newValue) || IrWalk.Names(newValue).Contains(total)) continue;
                if (!IrWalk.Names(newValue).Any(changing.Contains)) continue;
                if (FollowsAChain(body, newValue, changing)) continue;
                if (newValue is Name { Identifier: var position } && MovedOnByAnInnerLoop(body, position)) continue;
                if (readByTheLoop.Contains(total) || ReadOrGivenElsewhereInTheLoop(body, replacing, total)) continue;
                if (StartingValueBefore(block, index, total, language) is not var (startedAt, startedWith)) continue;
                if (!ReadAfter(block, index, total)) continue;

                var value = Quote(newValue, source);
                yield return new AnalysisFinding(CheckId, replacing.Span,
                    $"`{IrText.AsWritten(total)}` starts at {startedWith} on line {startedAt.Line}, and each time round the loop on line {block[index].Span.Line}, line " +
                    $"{replacing.Span.Line} gives it `{value}` without using the value it had, so after the loop it holds only what the last time round gave " +
                    $"({startedWith} when the loop never runs), not all of them together; if each time round was meant to add to it, " +
                    $"`{IrText.AsWritten(total)} += {value}` keeps every one",
                    Severity.Warning, Confidence.Likely, FindingKind.Logic, foundBy)
                {
                    Function = function.FullName,
                };
            }
        }
    }

    /// <summary>
    /// A loop's body, the names that change each time round it - a for-each loop's item, a counted loop's counter, and what
    /// a while loop's body gives a value to - and the names its own test and step read.
    /// </summary>
    private static (IReadOnlyList<Stmt> Body, HashSet<string> Changing, HashSet<string> ReadByTheLoop)? Loop(Stmt statement) => statement switch
    {
        ForEach each => (each.Body, IrWalk.Names(each.Target).ToHashSet(StringComparer.Ordinal), IrWalk.Names(each.Items).ToHashSet(StringComparer.Ordinal)),
        For counted => (counted.Body,
            counted.Setup.Concat(counted.Step).SelectMany(GivenNames).ToHashSet(StringComparer.Ordinal),
            (counted.Condition is { } test ? IrWalk.Names(test) : []).Concat(counted.Step.SelectMany(step => IrWalk.Expressions(step).SelectMany(IrWalk.Names)))
                .ToHashSet(StringComparer.Ordinal)),
        While looped => (looped.Body, IrWalk.Statements(looped.Body).SelectMany(GivenNames).ToHashSet(StringComparer.Ordinal),
            IrWalk.Names(looped.Condition).ToHashSet(StringComparer.Ordinal)),
        _ => null,
    };

    /// <summary>
    /// The name and new value of a statement giving a plain name a value - total = price, or the same written as an
    /// assignment expression standing alone, as JavaScript and C keep it, where total += price is kept as total = total + price.
    /// A compound assignment kept apart from its value reads the name, and is not one.
    /// </summary>
    internal static (string Name, Expr Value)? Given(Stmt statement) => statement switch
    {
        Assign { Target: Name { Identifier: var name }, Compound: null, Value: var value } => (name, value),
        Evaluate { Value: AssignValue { Target: Name { Identifier: var name }, Value: var value } } => (name, value),
        _ => null,
    };

    /// <summary>The names a statement gives a value to: x = ..., x += ..., a declaration with a value, and x++ standing alone.</summary>
    internal static IEnumerable<string> GivenNames(Stmt statement) => statement switch
    {
        Assign assign => IrWalk.Names(assign.Target),
        Declare declared => [declared.Variable],
        Evaluate { Value: AssignValue { Target: var target } } => IrWalk.Names(target),
        OpaqueStmt opaque => opaque.MayAssign,
        _ => [],
    };

    /// <summary>The blocks of statements a statement holds, each searched for loops of its own.</summary>
    internal static IEnumerable<IReadOnlyList<Stmt>> Blocks(Stmt statement) => statement switch
    {
        If choice => [choice.Then, choice.Else],
        While looped => [looped.Body, looped.Else],
        For counted => [counted.Body],
        ForEach each => [each.Body, each.Else],
        Labeled labeled => [labeled.Body],
        Using used => [used.Body],
        Switch choice => choice.Cases.Select(@case => @case.Body),
        Try attempt => attempt.Handlers.Select(handler => handler.Body).Prepend(attempt.Body).Append(attempt.Else).Append(attempt.Finally),
        _ => [],
    };

    /// <summary>
    /// Whether the new value reads a name the loop moves along a chain, giving it what its own old value leads to -
    /// tree = tree->GetRightmostChild(), node = node.next, node = node->children[0]. Such a loop goes to the end of the
    /// chain, and the value from the last node is what it is for: the largest item of a search tree is its rightmost one.
    /// </summary>
    private static bool FollowsAChain(IReadOnlyList<Stmt> body, Expr newValue, HashSet<string> changing) =>
        IrWalk.Names(newValue).Where(changing.Contains).Any(moved => IrWalk.Statements(body).Any(statement =>
            Given(statement) is var (name, value) && name == moved && LeadsOnFrom(value, moved)));

    /// <summary>
    /// Whether a loop inside this one moves the position on - Duval's while (i &lt;= k) i += j - k - so the position is
    /// where a search got to, and keeping it, ans = i, keeps the start of the last stretch looked at, as such a loop means
    /// to; a total is worked out from the items, not from where a search stands.
    /// </summary>
    private static bool MovedOnByAnInnerLoop(IReadOnlyList<Stmt> body, string position) =>
        IrWalk.Statements(body).Any(statement => Loop(statement) is var (innerBody, _, _) &&
            IrWalk.Statements(innerBody).Concat(statement is For counted ? counted.Step : []).Any(inner => GivenNames(inner).Contains(position)));

    /// <summary>Whether a value is reached through a member of the name's own value: a field, a method's answer, or an item of one.</summary>
    private static bool LeadsOnFrom(Expr value, string moved)
    {
        var throughAMember = false;
        while (true)
        {
            switch (value)
            {
                case Call called:
                    value = called.Callee;
                    break;
                case ElementAccess item:
                    value = item.Target;
                    break;
                case Member member:
                    throughAMember = true;
                    value = member.Target;
                    break;
                case Name { Identifier: var root }:
                    return throughAMember && root == moved;
                default:
                    return false;
            }
        }
    }

    /// <summary>Whether any other statement of the loop - however deep - reads the variable, or gives it a value of its own.</summary>
    private static bool ReadOrGivenElsewhereInTheLoop(IReadOnlyList<Stmt> body, Stmt replacing, string total) =>
        IrWalk.Statements(body).Where(statement => !ReferenceEquals(statement, replacing)).Any(statement =>
            GivenNames(statement).Contains(total) || IrWalk.Expressions(statement).SelectMany(IrWalk.Names).Contains(total));

    /// <summary>
    /// The line and value the variable starts with, when the last statement before the loop that names it gives it 0 or
    /// empty text - empty text only where text can be added to with +=, which C's char arrays cannot.
    /// </summary>
    private static (SourceSpan At, string Written)? StartingValueBefore(IReadOnlyList<Stmt> block, int loopIndex, string total, SourceLanguage language)
    {
        for (var earlier = loopIndex - 1; earlier >= 0; earlier--)
        {
            var statement = block[earlier];
            var startingValue = statement switch
            {
                _ when Given(statement) is var (name, value) && name == total => value,
                Declare { Initial: { } initial } declared when declared.Variable == total => initial,
                _ => null,
            };

            if (startingValue is not null) return Starting(startingValue, language) is { } written ? (statement.Span, written) : null;
            if (IrWalk.Statements([statement]).Any(inner => GivenNames(inner).Contains(total) || IrWalk.Expressions(inner).SelectMany(IrWalk.Names).Contains(total)))
                return null;
        }

        return null;
    }

    private static string? Starting(Expr value, SourceLanguage language) => value switch
    {
        Literal { Kind: LiteralKind.Integer, Value: long and 0 } => "0",
        Literal { Kind: LiteralKind.Real, Value: var written } when Convert.ToDouble(written) == 0 => "0",
        Literal { Kind: LiteralKind.Text, Value: "" } when language is not SourceLanguage.C => "empty text",
        _ => null,
    };

    /// <summary>Whether the statements after the loop read the variable before giving it another value.</summary>
    private static bool ReadAfter(IReadOnlyList<Stmt> block, int loopIndex, string total)
    {
        for (var later = loopIndex + 1; later < block.Count; later++)
        {
            var statement = block[later];
            if (Given(statement) is var (name, value) && name == total) return IrWalk.Names(value).Contains(total);
            if (statement is Declare declared && declared.Variable == total)
                return declared.Initial is { } initial && IrWalk.Names(initial).Contains(total);
            if (IrWalk.Statements([statement]).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Names).Contains(total)) return true;
        }

        return false;
    }

    private static string Quote(Expr expression, SourceText source) =>
        source.Of(expression.Span) is { Length: > 0 } written && expression.Span.EndColumn > expression.Span.Column ? written : IrText.AsWritten(expression);
}
