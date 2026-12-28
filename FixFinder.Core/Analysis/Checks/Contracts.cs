using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Proofs;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>One thing a function refuses: when <paramref name="Failure"/> holds of its arguments, it raises <paramref name="Raises"/>.</summary>
public sealed record Precondition(Expr Failure, string Raises, SourceSpan Span)
{
    /// <summary>Where a requirement the program declares explicitly is declared - "its @require on line 3" - and null for a check its code makes.</summary>
    public string? DeclaredBy { get; init; }

    /// <summary>A declared requirement as the program writes it: "amount &gt; 0".</summary>
    public string? Written { get; init; }

    /// <summary>What breaking a declared requirement does as the program runs, said after a comma: "so it raises icontract.ViolationError".</summary>
    public string? Consequence { get; init; }

    /// <summary>Whether breaking it raises <see cref="Raises"/> as the program runs; false for a declaration nothing checks then, like JML's.</summary>
    public bool RaisedWhenRun { get; init; } = true;

    /// <summary>Whether breaking it stops the whole program - C and C++'s assert calls abort - rather than raising anything a caller could catch.</summary>
    public bool StopsTheProgram { get; init; }

    /// <summary>
    /// For an assert, the condition it asserts, which a caller is told does not hold: "when `count > 0` does not hold".
    /// <see cref="Failure"/> is its opposite, placed at the whole assert, and quoting it gave the assert's own words.
    /// </summary>
    public Expr? Asserted { get; init; }

    /// <summary>For a parameter that says in words of its own what it takes - PowerShell's [ValidateRange(1, 10)] - what that is.</summary>
    public string? Takes { get; init; }
}

/// <summary>
/// Contracts: the checks a function makes on its arguments as it starts - <c>if x &lt; 0: raise ValueError</c>,
/// <c>assert n &gt; 0</c>, <c>Objects.requireNonNull(p)</c>, <c>ArgumentNullException.ThrowIfNull(p)</c>. They are its
/// preconditions, and every call the program makes to it can be checked against them.
/// </summary>
public static class Contracts
{
    /// <summary>
    /// A function's preconditions: the checks its code makes as it starts and, when <paramref name="declared"/> is given, the
    /// requirements the program declares for it explicitly - icontract's @require, deal's @pre, JML's requires, Code
    /// Contracts' Contract.Requires - but never anything read from a comment or a name.
    /// </summary>
    public static IReadOnlyList<Precondition> Of(IrFunction function, ExplicitContracts? declared)
    {
        var own = Of(function);
        if (declared is null || declared.Of(function).Requires is not { Count: > 0 } requires) return own;

        var declaredHere = requires.Where(r => r.Condition is not null).Select(requirement => new Precondition(
            new Unary(requirement.Span, UnaryOperator.Not, requirement.Condition!), requirement.Raises ?? "nothing", requirement.Span)
        {
            DeclaredBy = requirement.DeclaredBy,
            Written = requirement.Written,
            Consequence = RequirementConsequence(requirement),
            RaisedWhenRun = requirement.Raises is not null,
        });

        return [.. own, .. declaredHere];
    }

    /// <summary>What breaking a declared requirement does as the program runs, as what declares it checks it - or that nothing does.</summary>
    private static string RequirementConsequence(DeclaredCondition requirement) => requirement switch
    {
        { Raises: { } raised } => $"so it raises {raised}",
        { DeclaredBy: var by } when by.Contains("JML", StringComparison.Ordinal) =>
            "though javac treats JML as comments, so only a JML tool such as OpenJML's runtime checking would stop the run",
        { DeclaredBy: var by } when by.Contains("Contract.", StringComparison.Ordinal) =>
            "though only the Code Contracts rewriter, ccrewrite, checks it while the program runs",
        _ => "breaking what it declares",
    };

    public static IReadOnlyList<Precondition> Of(IrFunction function)
    {
        var parameters = function.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var found = new List<Precondition>();

        foreach (var statement in function.Body)
        {
            if (statement is Evaluate { Value: Literal { Kind: LiteralKind.Text } }) continue;

            // Code Contracts' declarations come first in a method and run nothing of its own; the guards after them still count.
            if (ExplicitContracts.ContractCall(statement) is not null) continue;

            if (Guard(statement, parameters) is not { } precondition) break;
            found.Add(precondition);
        }

        return found;
    }

    private static Precondition? Guard(Stmt statement, HashSet<string> parameters) => statement switch
    {
        If { Else.Count: 0, Then: [.., Throw thrown] then } guard
            when then.Take(then.Count - 1).All(s => s is Evaluate { Value: Call }) && ReadsOnly(guard.Condition, parameters) && !StopsTheProgram(thrown) =>
            new Precondition(guard.Condition, Raised(thrown), guard.Span)
            {
                Takes = thrown.Exception is NewObject { Type.Name: PowerShellForms.RefusedArgument, Arguments: [{ Value: Literal { Value: string takes } }] } ? takes : null,
            },

        AssertThat check when ReadsOnly(check.Condition, parameters) =>
            new Precondition(new Unary(check.Span, UnaryOperator.Not, check.Condition), check.StopsTheProgram ? "abort" : "AssertionError", check.Span)
            {
                StopsTheProgram = check.StopsTheProgram,
                Asserted = check.Condition,
            },

        Evaluate { Value: Call call } => Library(call, parameters),
        Assign { Value: Call call } => Library(call, parameters),
        _ => null,
    };

    /// <summary>The standard library's own argument checks.</summary>
    private static Precondition? Library(Call call, HashSet<string> parameters)
    {
        if (call is not { Callee: Member { Target: Name { Identifier: var type }, MemberName: var method }, Arguments: [{ Value: Name { Identifier: var checkedName } }, ..] } ||
            !parameters.Contains(checkedName)) return null;

        var name = new Name(call.Span, checkedName);
        Expr Compare(BinaryOperator op) => new Binary(call.Span, op, name, new Literal(call.Span, LiteralKind.Integer, 0L));

        return (type, method) switch
        {
            ("Objects", "requireNonNull") => new Precondition(new Binary(call.Span, BinaryOperator.Equal, name, new Literal(call.Span, LiteralKind.Null, null)),
                "NullPointerException", call.Span),
            ("ArgumentNullException", "ThrowIfNull") => new Precondition(new Binary(call.Span, BinaryOperator.Equal, name, new Literal(call.Span, LiteralKind.Null, null)),
                "ArgumentNullException", call.Span),
            ("ArgumentOutOfRangeException", "ThrowIfNegative") => new Precondition(Compare(BinaryOperator.Less), "ArgumentOutOfRangeException", call.Span),
            ("ArgumentOutOfRangeException", "ThrowIfNegativeOrZero") => new Precondition(Compare(BinaryOperator.LessOrEqual), "ArgumentOutOfRangeException", call.Span),
            ("ArgumentOutOfRangeException", "ThrowIfZero") => new Precondition(Compare(BinaryOperator.Equal), "ArgumentOutOfRangeException", call.Span),
            _ => null,
        };
    }

    /// <summary>A test that reads only the parameters - the functions it calls, like len or isinstance, aside.</summary>
    private static bool ReadsOnly(Expr condition, HashSet<string> parameters)
    {
        var read = Variables(condition).ToList();
        return read.Count > 0 && read.All(parameters.Contains);
    }

    private static IEnumerable<string> Variables(Expr expression) => expression switch
    {
        Name name => [name.Identifier],
        Call { Callee: Name { Identifier: "isinstance" or "issubclass" or "hasattr" or "callable" }, Arguments: [var tested, ..] } => Variables(tested.Value),
        Call call => call.Arguments.SelectMany(a => Variables(a.Value)).Concat(call.Callee is Member { Target: var owner } ? Variables(owner) : []),
        _ => IrWalk.Children(expression).SelectMany(Variables),
    };

    /// <summary>
    /// A call that ends the whole program - C's exit and abort, sys.exit, System.exit and the like - which the readers end
    /// a path with: a guard that stops the program raises nothing a caller could be said to trigger, so it is not a
    /// contract whose breaking can be described as raising something.
    /// </summary>
    private static bool StopsTheProgram(Throw thrown) => ProgramStops.Stops(thrown);

    private static string Raised(Throw thrown) => thrown.Exception switch
    {
        NewObject created => created.Type.Name,
        Call { CalleeName: { } name } => name,
        Name name => name.Identifier,
        _ => "an error",
    };
}
