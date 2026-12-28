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
    private sealed record Kept(string Call, string Variable, SourceSpan At, string Function, bool Tested, Expr? UsedFirst);

    public static IEnumerable<AnalysisFinding> Find(IrProgram program, string foundBy)
    {
        if (program.Language is not (SourceLanguage.Python or SourceLanguage.Java or SourceLanguage.CSharp or SourceLanguage.JavaScript)) return [];

        var kept = program.AllFunctions.SelectMany(function => KeptIn(function.Body, function.FullName)).ToList();
        var findings = new List<AnalysisFinding>();
        var nothing = Failures.Nothing(program.Language);
        var whereCounted = program.LinesHeld is var (first, last) ? $" in lines {first} to {last}" : "";

        foreach (var sameCall in kept.GroupBy(k => k.Call, StringComparer.Ordinal))
        {
            var places = sameCall.ToList();
            var testing = places.Count(p => p.Tested);
            var notTesting = places.Where(p => !p.Tested && p.UsedFirst is not null).ToList();
            if (testing < FewestChecking || notTesting.Count == 0 || notTesting.Count * 4 > places.Count) continue;

            foreach (var odd in notTesting)
            {
                var use = odd.UsedFirst!;
                findings.Add(new AnalysisFinding(CheckId, use.Span,
                    $"`{IrText.AsWritten(odd.Variable)}` holds what `{sameCall.Key}` gives back, which {testing} of the {places.Count} places{whereCounted} that keep it test for {nothing} before using it - " +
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
    private static IEnumerable<Kept> KeptIn(IReadOnlyList<Stmt> block, string function)
    {
        for (var index = 0; index < block.Count; index++)
        {
            var (variable, call) = block[index] switch
            {
                Assign { Target: Name { Identifier: var name }, Value: Call made, Compound: null } => (name, made),
                Declare { Variable: var name, Initial: Call made } => (name, made),
                _ => ((string?)null, (Call?)null),
            };

            if (variable is not null && call is not null && CallKey(call) is { } key)
            {
                var following = block.Skip(index + 1).Take(StatementsRead).ToList();
                var (tested, used) = TestedOrUsed(following, variable);
                yield return new Kept(key, variable, block[index].Span, function, tested, used);
            }

            foreach (var inner in Inner(block[index]))
                foreach (var found in KeptIn(inner, function)) yield return found;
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

    /// <summary>
    /// Whether the statements after the one that keeps the value test it for nothing before anything else is done with it,
    /// and - when they do not - the first expression that uses it as an object: reads a member of it, indexes it or calls
    /// a method on it.
    /// </summary>
    private static (bool Tested, Expr? Used) TestedOrUsed(IReadOnlyList<Stmt> following, string variable)
    {
        foreach (var statement in following)
        {
            if (Assigns(statement, variable)) return (false, null);

            var tests = statement switch
            {
                If branch => [branch.Condition],
                While loop => [loop.Condition],
                AssertThat check => [check.Condition],
                Return { Value: Conditional choice } => [choice.Test],
                _ => Array.Empty<Expr>(),
            };
            if (tests.Any(test => TestsForNothing(test, variable))) return (true, null);

            var used = IrWalk.Expressions(statement).SelectMany(IrWalk.Within).FirstOrDefault(e => UsesAsObject(e, variable));
            if (used is not null) return (false, used);
            if (statement is If or While or For or ForEach or Try or Switch) return (false, null);
        }

        return (false, null);
    }

    private static bool Assigns(Stmt statement, string variable) =>
        statement is Assign { Target: Name { Identifier: var name } } && name == variable || statement is Declare { Variable: var declared } && declared == variable;

    /// <summary>A test of the variable for nothing: x is None, x == null, x != null, if x, if not x, x is not None and the rest.</summary>
    private static bool TestsForNothing(Expr test, string variable) => IrWalk.Within(test).Any(e => e switch
    {
        Binary { Operator: BinaryOperator.Is or BinaryOperator.IsNot or BinaryOperator.Equal or BinaryOperator.NotEqual } compare =>
            IsVariable(compare.Left, variable) && compare.Right is Literal { Kind: LiteralKind.Null } ||
            IsVariable(compare.Right, variable) && compare.Left is Literal { Kind: LiteralKind.Null },
        Unary { Operator: UnaryOperator.Not, Operand: var operand } => IsVariable(operand, variable),
        _ => false,
    }) || IsVariable(test, variable) || test is Binary { Operator: BinaryOperator.And or BinaryOperator.Or } both && (IsVariable(both.Left, variable) || IsVariable(both.Right, variable));

    private static bool IsVariable(Expr expression, string variable) => expression is Name { Identifier: var name } && name == variable;

    private static bool UsesAsObject(Expr expression, string variable) => expression switch
    {
        Member { Target: var target } => IsVariable(target, variable),
        ElementAccess { Target: var target } => IsVariable(target, variable),
        _ => false,
    };
}
