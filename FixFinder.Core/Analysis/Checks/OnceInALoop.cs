using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Work written inside a loop that the loop does once, if at all: it has found what it was looking for, and every way on from there leaves it -
/// <c>at = names.index(wanted)</c>, then <c>break</c>. Nothing about it grows with the number of passes.
/// </summary>
internal static class OnceInALoop
{
    private enum After { FallsOut, LeavesTheLoop, MayGoRoundAgain }

    /// <summary>Whether the loop is always over once it has worked this out.</summary>
    public static bool IsDone(Stmt loop, Expr worked) => From(PerformanceChecks.BodyOf(loop), worked, leaving: new Leaving(Break: true, Throw: true)) == After.LeavesTheLoop;

    /// <summary>What leaves the loop where a statement stands: a break does not inside a loop of its own, nor an exception a try there may catch.</summary>
    private readonly record struct Leaving(bool Break, bool Throw);

    /// <summary>Where a block's statements lead once the one holding the expression has run, or null where none holds it.</summary>
    private static After? From(IReadOnlyList<Stmt> block, Expr worked, Leaving leaving)
    {
        for (var at = 0; at < block.Count; at++)
        {
            if (FromInside(block[at], worked, leaving) is not { } after) continue;
            return after == After.FallsOut ? Ending(block.Skip(at + 1), leaving) : after;
        }

        return null;
    }

    private static After? FromInside(Stmt statement, Expr worked, Leaving leaving)
    {
        if (IrWalk.Expressions(statement).SelectMany(IrWalk.Within).Contains(worked, ReferenceEqualityComparer.Instance)) return Ending([statement], leaving);

        foreach (var block in IrWalk.Blocks(statement))
        {
            if (From(block, worked, Inside(statement, block, leaving)) is { } after) return after;
        }

        return null;
    }

    private static Leaving Inside(Stmt statement, IReadOnlyList<Stmt> block, Leaving leaving) => statement switch
    {
        While or For or ForEach or Switch => leaving with { Break = false },
        Try { Handlers.Count: > 0 } attempt when ReferenceEquals(block, attempt.Body) => leaving with { Throw = false },
        _ => leaving,
    };

    private static After Ending(IEnumerable<Stmt> statements, Leaving leaving)
    {
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case Return:
                case Break { Label: null } when leaving.Break:
                case Throw when leaving.Throw:
                    return After.LeavesTheLoop;

                case If choice:
                    var (then, otherwise) = (Ending(choice.Then, leaving), Ending(choice.Else, leaving));
                    if (then == After.MayGoRoundAgain || otherwise == After.MayGoRoundAgain) return After.MayGoRoundAgain;
                    if (then == After.LeavesTheLoop && otherwise == After.LeavesTheLoop) return After.LeavesTheLoop;
                    break;

                default:
                    if (IrWalk.Statements([statement]).Any(inner => inner is Continue or Break or Throw)) return After.MayGoRoundAgain;
                    break;
            }
        }

        return After.FallsOut;
    }
}
