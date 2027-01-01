namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Goes through everything a piece of Kotlin's tree holds.</summary>
internal static class KotlinWalk
{
    /// <summary>A piece and every piece inside it, what lambdas and functions written in it hold included.</summary>
    public static IEnumerable<KotlinNode> Within(KotlinNode? start)
    {
        if (start is null) yield break;

        var waiting = new Stack<KotlinNode>();
        waiting.Push(start);
        while (waiting.TryPop(out var node))
        {
            yield return node;
            foreach (var part in Parts(node).Reverse())
                if (part is not null) waiting.Push(part);
        }
    }

    /// <summary>Every return in a lambda that names no lambda to leave, and so leaves the function the lambda is in. One in a function written inside it leaves only that.</summary>
    public static IEnumerable<KotlinReturn> LeavingFrom(KotlinNode? start) => start switch
    {
        null or KotlinFunction => [],
        KotlinReturn { Label: null } back => LeavingFrom(back.Value).Prepend(back),
        _ => Parts(start).SelectMany(LeavingFrom),
    };

    private static IEnumerable<KotlinNode?> Parts(KotlinNode node) => node switch
    {
        KotlinText text => text.Parts.Select(part => part.Value),
        KotlinItems items => items.Items,
        KotlinUnary unary => [unary.Operand],
        KotlinBinary binary => [binary.Left, binary.Right],
        KotlinAssign assign => [assign.Target, assign.Value],
        KotlinTypeTest test => [test.Value],
        KotlinCast cast => [cast.Value],
        KotlinCall call => [call.Callee, .. call.Arguments.Select(argument => argument.Value)],
        KotlinIndex element => [element.Target, .. element.Keys],
        KotlinDot dot => [dot.Target, dot.Selector],
        KotlinReference reference => [reference.Of],
        KotlinLambda lambda => [lambda.Body],
        KotlinMade made => [made.Declaration],
        KotlinBlock block => block.Statements,
        KotlinIf branch => [branch.Condition, branch.Then, branch.Else],
        KotlinWhen choice => [choice.Subject, .. choice.Branches.SelectMany(branch => (IEnumerable<KotlinNode?>)[.. branch.Conditions.Select(condition => condition.Value), branch.Guard, branch.Body])],
        KotlinTry attempt => [attempt.Body, .. attempt.Catches.Select(caught => caught.Body), attempt.Finally],
        KotlinFor loop => [loop.Items, loop.Body],
        KotlinWhile loop => [loop.Condition, loop.Body],
        KotlinReturn back => [back.Value],
        KotlinThrow thrown => [thrown.Value],
        KotlinLabelled labelled => [labelled.Labelled],
        KotlinProperty property => [property.Value, property.By, property.Get?.Body, property.Set?.Body],
        KotlinSeveral several => [several.Value],
        KotlinFunction function => [.. function.Parameters.Select(parameter => parameter.Usual), function.Body],
        KotlinClass type => [.. (type.Parameters ?? []).Select(parameter => parameter.Usual), .. type.Above.SelectMany(above => (above.Arguments ?? []).Select(argument => argument.Value)), .. type.Members],
        KotlinConstructor made => [.. made.Arguments.Select(argument => argument.Value), made.Body],
        KotlinStart start => [start.Body],
        _ => [],
    };
}
