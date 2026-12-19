using System.Numerics;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Bounded schedule exploration for an update two threads can lose. An update such as <c>count += step</c> is two steps
/// for a thread: it reads the variable, then writes back what it read changed. With two threads running it, the four steps
/// can run in six orders - each thread's own two in order. Every order is tried, with whole numbers, and an order is
/// losing when the variable ends at a value neither thread running wholly after the other gives.
/// </summary>
public static class LostUpdateSchedules
{
    /// <summary>One of the two steps a thread takes: reading the variable into what it holds, or writing back what it holds changed.</summary>
    private sealed record Step(char Thread, bool Reads);

    /// <summary>
    /// The losing orders of an update, said step by step with the values read and written, and how many of the six orders
    /// lose an update - or null when the update is not a sum, difference or product of whole numbers, or when no order loses one.
    /// </summary>
    /// <param name="type">The class the update's field belongs to, whose declared starting value the exploration starts from.</param>
    public static IReadOnlyList<string>? Losing(Stmt update, Expr target, IrClass? type)
    {
        if (Operation(update, target) is not var (op, change, changeSaid)) return null;

        var variable = IrText.AsWritten(target);
        var declaredStart = StartOf(target, type);
        var start = declaredStart ?? (op == BinaryOperator.Multiply ? BigInteger.One : BigInteger.Zero);
        BigInteger Apply(BigInteger held) => op switch
        {
            BinaryOperator.Add => held + change,
            BinaryOperator.Subtract => held - change,
            _ => held * change,
        };

        var orders = Orders().ToList();
        var oneAfterTheOther = new HashSet<BigInteger> { Apply(Apply(start)) };
        var losing = new List<(List<Step> Order, BigInteger Ends, List<string> Said)>();

        foreach (var order in orders)
        {
            var shared = start;
            var held = new Dictionary<char, BigInteger>();
            var said = new List<string>();

            foreach (var step in order)
            {
                if (step.Reads)
                {
                    held[step.Thread] = shared;
                    said.Add($"thread {step.Thread} reads `{variable}`: {shared}");
                }
                else
                {
                    shared = Apply(held[step.Thread]);
                    said.Add($"thread {step.Thread} writes `{variable}` = {held[step.Thread]} {Symbol(op)} {change}: {shared}");
                }
            }

            if (!oneAfterTheOther.Contains(shared)) losing.Add((order, shared, said));
        }

        if (losing.Count == 0) return null;

        var (_, ends, steps) = losing[0];
        var startSaid = declaredStart is null
            ? $"starting from {start}{(changeSaid is null ? "" : $", with `{changeSaid}` {change}")} (example values)"
            : $"starting from {start}, its declared value{(changeSaid is null ? "" : $", with `{changeSaid}` {change} (an example value)")}";

        return
        [
            $"Every order two threads' steps can run in was tried, {startSaid}: {losing.Count} of the {orders.Count} lose an update.",
            .. steps.Select((step, index) => $"{index + 1}. {step}"),
            $"`{variable}` ends at {ends}; one thread wholly after the other ends at {oneAfterTheOther.Single()}.",
        ];
    }

    /// <summary>Every order of two threads' two steps each, with each thread's own steps in order: six of them.</summary>
    private static IEnumerable<List<Step>> Orders()
    {
        var all = new[] { new Step('A', true), new Step('A', false), new Step('B', true), new Step('B', false) };

        IEnumerable<List<Step>> From(List<Step> so, int aTaken, int bTaken)
        {
            if (aTaken == 2 && bTaken == 2)
            {
                yield return so;
                yield break;
            }

            if (aTaken < 2)
                foreach (var order in From([.. so, all[aTaken]], aTaken + 1, bTaken)) yield return order;
            if (bTaken < 2)
                foreach (var order in From([.. so, all[2 + bTaken]], aTaken, bTaken + 1)) yield return order;
        }

        return From([], 0, 0);
    }

    /// <summary>
    /// What an update does to its variable: add, take away or multiply by a whole number - the number written, or 1 when it
    /// is a variable, which is then named so the example says so.
    /// </summary>
    private static (BinaryOperator Op, BigInteger Change, string? ChangeSaid)? Operation(Stmt update, Expr target)
    {
        var (op, changeBy) = update switch
        {
            Assign { Compound: { } compound, Value: var by } => (compound, by),
            Assign { Value: Binary { Left: var read, Operator: var binary, Right: var by } } when Same(read, target) => (binary, by),
            Evaluate { Value: AssignValue { Value: Binary { Left: var read, Operator: var binary, Right: var by } } } when Same(read, target) => (binary, by),
            _ => ((BinaryOperator?)null, (Expr?)null),
        };

        if (op is not (BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply) || changeBy is null) return null;

        return changeBy switch
        {
            Literal { Kind: LiteralKind.Integer, Value: var written } when ToWhole(written) is { } whole && (op != BinaryOperator.Multiply || BigInteger.Abs(whole) > 1) =>
                (op.Value, whole, null),
            Literal => null,
            _ when op == BinaryOperator.Multiply => (op.Value, new BigInteger(2), IrText.AsWritten(changeBy)),
            _ => (op.Value, BigInteger.One, IrText.AsWritten(changeBy)),
        };
    }

    private static BigInteger? StartOf(Expr target, IrClass? type)
    {
        var name = target switch
        {
            Name named => named.Identifier,
            Member member => member.MemberName,
            _ => null,
        };

        return type?.Fields.FirstOrDefault(f => f.Name == name)?.Initial is Literal { Kind: LiteralKind.Integer, Value: var written } ? ToWhole(written) : null;
    }

    private static BigInteger? ToWhole(object? written) => written switch
    {
        long value => value,
        int value => value,
        BigInteger value => value,
        _ => null,
    };

    private static string Symbol(BinaryOperator op) => op switch
    {
        BinaryOperator.Add => "+",
        BinaryOperator.Subtract => "-",
        _ => "*",
    };

    private static bool Same(Expr a, Expr b) => (a, b) switch
    {
        (Name x, Name y) => x.Identifier == y.Identifier,
        (Member x, Member y) => x.MemberName == y.MemberName && Same(x.Target, y.Target),
        _ => false,
    };
}
