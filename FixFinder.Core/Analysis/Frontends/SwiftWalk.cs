namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Goes through everything a piece of Swift's tree holds.</summary>
internal static class SwiftWalk
{
    /// <summary>A piece and every piece inside it, what closures and functions written in it hold included.</summary>
    public static IEnumerable<SwiftNode> Within(SwiftNode? start) => Within(start, _ => true);

    /// <summary>A piece and every piece inside it, but for what is inside one the walk is told not to go into.</summary>
    public static IEnumerable<SwiftNode> Within(SwiftNode? start, Func<SwiftNode, bool> goesInto)
    {
        if (start is null) yield break;

        var waiting = new Stack<SwiftNode>();
        waiting.Push(start);
        while (waiting.TryPop(out var node))
        {
            yield return node;
            if (!ReferenceEquals(node, start) && !goesInto(node)) continue;
            foreach (var part in Parts(node).Reverse())
                if (part is not null) waiting.Push(part);
        }
    }

    /// <summary>Every return that leaves a closure or a function by itself, and not one written inside it.</summary>
    public static IEnumerable<SwiftReturn> Returns(SwiftBlock body) =>
        Within(body, node => node is not (SwiftClosure or SwiftFunction or SwiftTypeDeclaration)).OfType<SwiftReturn>();

    private static IEnumerable<SwiftNode?> Values(IEnumerable<SwiftArgument> arguments) => arguments.Select(argument => argument.Value);

    private static IEnumerable<SwiftNode?> Asked(IEnumerable<SwiftCondition> conditions) => conditions.SelectMany(condition => (IEnumerable<SwiftNode?>)[condition.Value, .. Asked(condition.Pattern)]);

    /// <summary>The values a pattern compares with.</summary>
    private static IEnumerable<SwiftNode?> Asked(SwiftPattern? pattern) => pattern switch
    {
        SwiftSame same => [same.Value],
        SwiftTyped typed => Asked(typed.Inner),
        SwiftThere there => Asked(there.Inner),
        SwiftOfType of => Asked(of.Inner),
        SwiftParts parts => parts.Items.SelectMany(item => Asked(item.Part)),
        SwiftCasePattern { Values: { } values } => values.SelectMany(item => Asked(item.Part)),
        _ => [],
    };

    private static IEnumerable<SwiftNode?> Parts(SwiftNode node) => node switch
    {
        SwiftText text => text.Parts.SelectMany(part => Values(part.Put ?? [])),
        SwiftList list => list.Items,
        SwiftMap map => map.Pairs.SelectMany(pair => new SwiftNode?[] { pair.Key, pair.Value }),
        SwiftTuple tuple => Values(tuple.Items),
        SwiftMacro macro => Values(macro.Arguments),
        SwiftPrefix prefix => [prefix.Operand],
        SwiftPostfix postfix => [postfix.Operand],
        SwiftForced forced => [forced.Operand],
        SwiftMaybe maybe => [maybe.Operand],
        SwiftBinary binary => [binary.Left, binary.Right],
        SwiftChoice choice => [choice.Test, choice.WhenTrue, choice.WhenFalse],
        SwiftTypeTest test => [test.Value],
        SwiftCast cast => [cast.Value],
        SwiftTry attempt => [attempt.Value],
        SwiftWorded worded => [worded.Value],
        SwiftCall call => [call.Callee, .. Values(call.Arguments)],
        SwiftIndex element => [element.Target, .. Values(element.Keys)],
        SwiftDot dot => [dot.Target],
        SwiftClosure closure => [.. closure.Captures.Select(capture => capture.Value), closure.Body],
        SwiftPatternValue value => Asked(value.Pattern),
        SwiftBlock block => block.Statements,
        SwiftIf branch => [.. Asked(branch.Conditions), branch.Then, branch.Else],
        SwiftGuard guard => [.. Asked(guard.Conditions), guard.Else],
        SwiftWhile loop => [.. Asked(loop.Conditions), loop.Body],
        SwiftRepeat loop => [loop.Body, loop.Condition],
        SwiftFor loop => [.. Asked(loop.Item), loop.Items, loop.Where, loop.Body],
        SwiftSwitch choice => [choice.Subject, .. choice.Cases],
        SwiftCase one => [.. one.Labels.SelectMany(label => (IEnumerable<SwiftNode?>)[.. Asked(label.Pattern), label.Where]), one.Body],
        SwiftDo attempt => [attempt.Body, .. attempt.Catches],
        SwiftDefer last => [last.Body],
        SwiftReturn back => [back.Value],
        SwiftThrow thrown => [thrown.Value],
        SwiftLabelled labelled => [labelled.Labelled],
        SwiftVariables variables => variables.Made.SelectMany(made => (IEnumerable<SwiftNode?>)[made.Value, made.Get, .. made.Watchers.Select(watcher => watcher.Body)]),
        SwiftFunction function => [.. function.Parameters.Select(parameter => parameter.Usual), function.Body, .. function.Watchers.Select(watcher => watcher.Body)],
        SwiftTypeDeclaration type => type.Members,
        SwiftWays ways => ways.Read,
        _ => [],
    };
}
