using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <remarks>
/// A call that is not known to leave a collection alone may be to code that is not here, which a correct program calls for what it
/// does - shuffle(prices) - and nothing says it takes an item out. The program's own functions are here to be read, and say so.
/// </remarks>
public sealed partial class ArgumentsLeftAlone
{
    private readonly Dictionary<int, bool> _takesSomethingOut = [];

    /// <summary>
    /// Whether the collection given as an argument may have something taken out of it by the program's own code before the caller
    /// looks at it again: by the function the call runs, by one that function calls, or by the caller itself, under a name the
    /// call gave the collection - <c>alias = same(prices)</c> and then <c>alias.clear()</c>, or <c>keep(prices, saved)</c> and then <c>saved[0].clear()</c>.
    /// </summary>
    public bool MayTakeSomethingFrom(Call call, int position, IrFunction caller, IReadOnlySet<string> callerLocals)
    {
        if (position >= call.Arguments.Count || _targets.Resolve(call, caller, callerLocals) is not { } target) return false;

        // What is handed over is a copy, unless the function says it takes the collection itself.
        if (_program.Language is SourceLanguage.Cpp or SourceLanguage.Php && !(position < target.Parameters.Count && target.Parameters[position].ByReference)) return false;

        return TakesSomethingOut(target.Function) || TakenOutUnderAnotherName(call, position, caller);
    }

    /// <summary>
    /// Whether the function's own variable is the only way to what it holds, with everything it is ever given made there and then:
    /// no call can change that without being handed it. What <c>items = shop.items</c> holds, <c>shop.take()</c> can empty.
    /// </summary>
    public bool IsItsOwn(string variable, IrFunction function) => MadeByTheFunction(function, LocalsOf(function)).Contains(variable);

    /// <summary>Whether a call changes nothing that was there before it: it prints, it only looks, or it runs a function of the program's that does no more.</summary>
    public bool ChangesNothing(Call call, IrFunction caller) =>
        call.Callee is Name { Identifier: var command } && _program.Language == SourceLanguage.PowerShell ? command.StartsWith("Write-", StringComparison.OrdinalIgnoreCase)
            : CallChangesNothing(call, new HashSet<string>(), caller, LocalsOf(caller), MadeByTheFunction(caller, LocalsOf(caller)));

    private bool TakenOutUnderAnotherName(Call call, int position, IrFunction caller)
    {
        var otherNames = call.Arguments.Where((_, place) => place != position).SelectMany(argument => IrWalk.Names(argument.Value))
            .Concat(IrWalk.Statements(caller.Body).SelectMany(statement => statement switch
            {
                Assign { Target: Name { Identifier: var given }, Value: var value } when IrWalk.Within(value).Contains(call, ReferenceEqualityComparer.Instance) => [given],
                Declare { Variable: var given, Initial: { } value } when IrWalk.Within(value).Contains(call, ReferenceEqualityComparer.Instance) => [given],
                _ => Array.Empty<string>(),
            }))
            .ToHashSet(StringComparer.Ordinal);

        return otherNames.Count > 0 && TakenFrom(caller).Any(taken => taken is not null && otherNames.Contains(taken));
    }

    /// <summary>Whether a function, or one it calls, takes something out of a collection that it did not make itself.</summary>
    private bool TakesSomethingOut(IrFunction function)
    {
        var number = _numberOf[function];
        if (_takesSomethingOut.TryGetValue(number, out var known)) return known;

        // Asked again on the way round - a function that calls itself - the answer is the one its own code gives.
        _takesSomethingOut[number] = false;

        var locals = LocalsOf(function);
        var made = MadeByTheFunction(function, locals);
        return _takesSomethingOut[number] = TakenFrom(function).Any(taken => taken is null || !made.Contains(taken)) ||
            IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>()
                .Any(called => _targets.Resolve(called, function, locals) is { } target && TakesSomethingOut(target.Function));
    }

    /// <summary>The variable each item a function takes out of a collection is taken from: saved for saved[0].clear(), and null where it is no variable.</summary>
    private IEnumerable<string?> TakenFrom(IrFunction function)
    {
        var leavingSome = LeavingSome(function);

        foreach (var statement in IrWalk.Statements(function.Body))
        {
            switch (statement)
            {
                // prices[:] = [] and JavaScript's prices.length = 0. What prices[:] = sorted(prices) leaves is as much as before.
                case Assign { Target: Slice replaced, Value: CollectionLiteral { Items.Count: 0 } }:
                    yield return Root(replaced);
                    break;
                case Assign { Target: Member { MemberName: "length" } cut, Value: var left } when _program.Language == SourceLanguage.JavaScript && left is not Literal { Value: > 0L }:
                    yield return Root(cut);
                    break;
            }

            foreach (var call in IrWalk.Expressions(statement).SelectMany(IrWalk.Within).OfType<Call>())
                if (call.Callee is Member { Target: var from, MemberName: var method } && CollectionCalls.TakesSomethingOut(method) && !_namesTheProgramDefines.Contains(method) &&
                    !leavingSome.Contains(call) && !(method == "__delitem__" && CollectionCalls.LeftAfterDeletingPart(call, Interval.Exactly(long.MaxValue)) is not { Low: 0 }))
                    yield return Root(from);
        }
    }

    /// <summary>The calls made only where a test has just shown that more than one item is there: while len(prices) > 3: prices.pop() never takes the last.</summary>
    private static HashSet<Call> LeavingSome(IrFunction function)
    {
        var leaving = new HashSet<Call>(ReferenceEqualityComparer.Instance);
        foreach (var statement in IrWalk.Statements(function.Body))
        {
            var (test, within) = statement switch
            {
                While loop => (loop.Condition, loop.Body),
                If choice => (choice.Condition, choice.Then),
                _ => (null, []),
            };
            if (test is null || MeasuredAsSeveral(test) is not { } several) continue;

            leaving.UnionWith(IrWalk.Statements(within).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<Call>().Where(call => call.Callee is Member { Target: var from } && Root(from) == several));
        }

        return leaving;
    }

    /// <summary>The variable a test shows to hold two items or more: prices, for len(prices) > 1 and for prices.size() >= 2.</summary>
    private static string? MeasuredAsSeveral(Expr test) => test switch
    {
        Binary { Operator: BinaryOperator.And } both => MeasuredAsSeveral(both.Left) ?? MeasuredAsSeveral(both.Right),
        Binary { Operator: BinaryOperator.Greater, Left: var size, Right: Literal { Kind: LiteralKind.Integer, Value: >= 1L } } => MeasuredVariable(size),
        Binary { Operator: BinaryOperator.GreaterOrEqual, Left: var size, Right: Literal { Kind: LiteralKind.Integer, Value: >= 2L } } => MeasuredVariable(size),
        _ => null,
    };

    private static string? MeasuredVariable(Expr size) => size switch
    {
        Call { Callee: Name { Identifier: "len" }, Arguments: [{ Value: var measured }] } => Root(measured),
        Call { Callee: Member { MemberName: "size" or "length" or "Count" or "count", Target: var measured }, Arguments.Count: 0 } => Root(measured),
        Member { MemberName: "size" or "length" or "Length" or "Count", Target: var measured } => Root(measured),
        _ => null,
    };
}
