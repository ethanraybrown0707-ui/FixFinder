using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// What the program's own callers believe about a call, inferred from how they use it: when most places that keep what
/// <c>find_user(...)</c> gives back test it for nothing - None, null, undefined - before using it, and one place uses it
/// with no such test, that place is the odd one out. The belief is counted, not guessed: at least
/// <see cref="FewestChecking"/> places must test, and those that do not must be at most a quarter of all of them. It says
/// nothing about whether the call can give back nothing - only that the program's own code treats it as if it can.
/// </summary>
internal static class CallerBeliefs
{
    public const string CheckId = "analysis-caller-unchecked";

    /// <summary>The fewest places that must test what a call gives back before one that does not is reported.</summary>
    public const int FewestChecking = 3;

    /// <summary>How many statements after the one that keeps what a call gives back are read for a test or a use of it.</summary>
    private const int StatementsRead = 4;

    /// <summary>One place that keeps what a call gives back in a variable, and what follows it does with it.</summary>
    /// <param name="Key">What tells the call from others: as the program writes it, with the class for a call on the object's own field.</param>
    /// <param name="TestedForNothing">Whether what follows tests the variable for nothing itself, and not only for being empty or of a kind.</param>
    private sealed record Kept(string Key, string Call, string Variable, SourceSpan At, string Function, bool Tested, bool TestedForNothing, Expr? UsedFirst);

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, string foundBy)
    {
        if (program.Language is not (SourceLanguage.Python or SourceLanguage.Java or SourceLanguage.CSharp or SourceLanguage.JavaScript or SourceLanguage.PowerShell or SourceLanguage.Php)) return [];

        var kept = program.AllFunctions.SelectMany(function => KeptIn(function.Body, function, program.Language)).ToList();
        var findings = new List<AnalysisFinding>();
        var nothing = Failures.Nothing(program.Language);
        var whereCounted = program.LinesHeld is var (first, last) ? $" in lines {first} to {last}" : "";

        foreach (var sameCall in kept.GroupBy(k => k.Key, StringComparer.Ordinal))
        {
            var places = sameCall.ToList();
            var testing = places.Count(p => p.TestedForNothing);
            var notTesting = places.Where(p => !p.Tested && p.UsedFirst is not null).ToList();
            if (testing < FewestChecking || notTesting.Count == 0 || notTesting.Count * 4 > places.Count) continue;

            foreach (var odd in notTesting)
            {
                var use = odd.UsedFirst!;
                findings.Add(new AnalysisFinding(CheckId, use.Span,
                    $"`{IrText.AsWritten(odd.Variable)}` holds what `{odd.Call}` gives back, which {testing} of the {places.Count} places{whereCounted} that keep it test for {nothing} before using it - " +
                    $"here `{IrText.AsWritten(use)}` on line {use.Span.Line} uses it with no such test",
                    Severity.Warning, Confidence.Possible, FindingKind.Logic, foundBy)
                {
                    Function = odd.Function,
                });
            }
        }

        return findings;
    }

    /// <summary>Every place in a block, and the blocks inside it, that keeps what a call gives back in a variable.</summary>
    private static IEnumerable<Kept> KeptIn(IReadOnlyList<Stmt> block, IrFunction function, SourceLanguage language)
    {
        for (var index = 0; index < block.Count; index++)
        {
            var (variable, call) = block[index] switch
            {
                Assign { Target: Name { Identifier: var name }, Value: Call made, Compound: null } => (name, made),
                Declare { Variable: var name, Initial: Call made } => (name, made),
                _ => ((string?)null, (Call?)null),
            };

            if (variable is not null && call is not null && CallKey(call) is { } written && !GivesSomethingForNothing(call))
            {
                var following = block.Skip(index + 1).Take(StatementsRead).ToList();
                var (tested, testedForNothing, used) = TestedOrUsed(following, variable, language);
                var key = OnItsOwnObject(call) && function.Owner is { } owner ? $"{owner}: {written}" : written;
                yield return new Kept(key, written, variable, block[index].Span, function.FullName, tested, testedForNothing, used);
            }

            foreach (var inner in Inner(block[index]))
                foreach (var found in KeptIn(inner, function, language)) yield return found;
        }
    }

    private static IEnumerable<IReadOnlyList<Stmt>> Inner(Stmt statement) => statement switch
    {
        If branch => [branch.Then, branch.Else],
        While loop => [loop.Body, loop.Else],
        For loop => [loop.Body],
        ForEach loop => [loop.Body, loop.Else],
        Try attempt => [attempt.Body, .. attempt.Handlers.Select(h => h.Body), attempt.Else, attempt.Finally],
        Switch choice => choice.Cases.Select(c => c.Body),
        Using used => [used.Body],
        Labeled labeled => [labeled.Body],
        _ => [],
    };

    /// <summary>A call as the program writes it, when it is a call to something named: find_user, users.get, repo.findById.</summary>
    private static string? CallKey(Call call) => call.Callee switch
    {
        Name name => name.Identifier,
        Member { Target: Name or Member } member => IrText.AsWritten(member),
        _ => null,
    };

    /// <summary>Whether a call is on the object's own field - self.cache.find(key) - which in another class is another object.</summary>
    private static bool OnItsOwnObject(Call call)
    {
        var receiver = call.Callee;
        while (receiver is Member { Target: var target }) receiver = target;
        return receiver is Name { Identifier: "self" or "cls" or "this" };
    }

    /// <summary>
    /// A look-up told what to give when it finds nothing - config.get(key, "") - so that nothing is not what it gives; and
    /// getattr with no such value, which raises.
    /// </summary>
    private static bool GivesSomethingForNothing(Call call) => (call.CalleeName, call.Arguments) switch
    {
        ("get" or "pop" or "getattr" or "next" or "getOrDefault" or "GetValueOrDefault", [.., { Value: Literal { Kind: LiteralKind.Null } }]) => false,
        ("get" or "pop" or "getOrDefault" or "GetValueOrDefault" or "next", [_, _]) => true,
        ("getattr", _) => true,
        _ => false,
    };

    /// <summary>
    /// Whether the statements after the one that keeps the value test it for nothing before anything else is done with it,
    /// and - when they do not - the first expression that uses it as an object: reads a member of it, indexes it or calls
    /// a method on it.
    /// </summary>
    private static (bool Tested, bool ForNothing, Expr? Used) TestedOrUsed(IReadOnlyList<Stmt> following, string variable, SourceLanguage language)
    {
        foreach (var statement in following)
        {
            if (Assigns(statement, variable)) return (false, false, null);

            // invariant(user, "..."), Objects.requireNonNull(user), assertNotNull(user): refused there when it is nothing.
            if (statement is Evaluate { Value: Call { Arguments: var refused } guard } && guard.CalleeName is { } guarding && Refuses(guarding) &&
                refused.Any(argument => IsVariable(argument.Value, variable))) return (true, false, null);

            var tests = statement switch
            {
                If branch => [branch.Condition],
                While loop => [loop.Condition],
                AssertThat check => [check.Condition],
                Return { Value: Conditional choice } => [choice.Test],
                _ => Array.Empty<Expr>(),
            };
            if (tests.Any(test => TestsForNothing(test, variable)))
                return (true, language is not (SourceLanguage.Python or SourceLanguage.Php) && !tests.All(AsksOnlyAfterItsType) || tests.SelectMany(IrWalk.Within).Any(part => ComparesWithNothing(part, variable) && !IsAskedInPassing(part)), null);

            var parts = IrWalk.Expressions(statement).SelectMany(IrWalk.Within).ToList();
            var used = parts.FirstOrDefault(e => UsesAsObject(e, variable));

            // found and found.name, found.name if found else "", isinstance(found, Group): tested in the very line that uses it.
            if (parts.Any(part => TestsInPassing(part, variable))) return (true, parts.Any(part => ComparesWithNothing(part, variable) && !IsAskedInPassing(part)), null);
            if (used is not null) return (false, false, used);
            if (statement is If or While or For or ForEach or Try or Switch) return (false, false, null);
        }

        return (false, false, null);
    }

    /// <summary>Whether a call by this name stands for a test that stops the program, or the function, when it fails.</summary>
    private static bool Refuses(string called) =>
        StartsARefusal.Any(start => called.StartsWith(start, StringComparison.OrdinalIgnoreCase)) || called.Contains("NotNull", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] StartsARefusal = ["assert", "invariant", "require", "ensure", "expect", "check", "verify", "guard", "must", "throwIf"];

    private static bool Assigns(Stmt statement, string variable) =>
        statement is Assign { Target: Name { Identifier: var name } } && name == variable || statement is Declare { Variable: var declared } && declared == variable;

    private static bool ComparesWithNothing(Expr expression, string variable) =>
        expression is Binary { Operator: BinaryOperator.Is or BinaryOperator.IsNot or BinaryOperator.Equal or BinaryOperator.NotEqual } compare &&
        (IsVariable(compare.Left, variable) && compare.Right is Literal { Kind: LiteralKind.Null } ||
         IsVariable(compare.Right, variable) && compare.Left is Literal { Kind: LiteralKind.Null });

    /// <summary>A test the language makes by itself: isset($user['name']) is about the name, and not $user.</summary>
    private static bool IsAskedInPassing(Expr expression) => expression is Binary { AskedInPassing: true };

    private static bool TestsInPassing(Expr expression, string variable) => expression switch
    {
        Binary { Operator: BinaryOperator.And or BinaryOperator.Or } both => TestsForNothing(both.Left, variable),
        Conditional choice => TestsForNothing(choice.Test, variable),
        Call { Callee: Name { Identifier: "isinstance" or "hasattr" or "callable" }, Arguments: [{ Value: var asked }, ..] } => IsVariable(asked, variable),
        _ => false,
    };

    /// <summary>A test of the variable for nothing: x is None, x == null, x != null, if x, if not x, x is not None and the rest.</summary>
    private static bool TestsForNothing(Expr test, string variable) => IrWalk.Within(test).Any(e => e switch
    {
        Binary compare => ComparesWithNothing(compare, variable),
        Opaque { What: InstanceOf or IsPattern, Parts: [var asked, ..] } => IsVariable(asked, variable),
        Unary { Operator: UnaryOperator.Not, Operand: var operand } => IsVariable(operand, variable),
        _ => false,
    }) || IsVariable(test, variable) || test is Binary { Operator: BinaryOperator.And or BinaryOperator.Or } both && (IsVariable(both.Left, variable) || IsVariable(both.Right, variable));

    private const string InstanceOf = "instanceof", IsPattern = "is pattern";

    /// <summary>spring instanceof Gap is false where there is no spring, so the code past it is safe; but it asks which kind it is, and not whether there is one.</summary>
    private static bool AsksOnlyAfterItsType(Expr test) => IrWalk.Within(test).Any(part => part is Opaque { What: InstanceOf or IsPattern }) &&
        !IrWalk.Within(test).Any(part => part is Binary { Left: Literal { Kind: LiteralKind.Null } } or Binary { Right: Literal { Kind: LiteralKind.Null } });

    private static bool IsVariable(Expr expression, string variable) => expression is Name { Identifier: var name } && name == variable;

    private static bool UsesAsObject(Expr expression, string variable) => expression switch
    {
        Member { Target: var target } => IsVariable(target, variable),
        ElementAccess { Target: var target } => IsVariable(target, variable),
        _ => false,
    };
}
