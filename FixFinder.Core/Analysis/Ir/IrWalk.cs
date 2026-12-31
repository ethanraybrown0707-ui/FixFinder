namespace FixFinder.Core.Analysis.Ir;

/// <summary>Walks the IR: every statement inside a block, every expression inside a statement, every name inside an expression.</summary>
public static class IrWalk
{
    public static IEnumerable<Stmt> Statements(IEnumerable<Stmt> block)
    {
        foreach (var statement in block)
        {
            yield return statement;

            foreach (var inner in Statements(Children(statement)))
                yield return inner;
        }
    }

    private static IEnumerable<Stmt> Children(Stmt statement) => statement switch
    {
        If branch => branch.Then.Concat(branch.Else),
        While loop => loop.Body.Concat(loop.Else),
        For loop => loop.Setup.Concat(loop.Body).Concat(loop.Step),
        ForEach loop => loop.Body.Concat(loop.Else),
        Try attempt => attempt.Body.Concat(attempt.Handlers.SelectMany(h => h.Body)).Concat(attempt.Else).Concat(attempt.Finally),
        Switch choice => choice.Cases.SelectMany(c => c.Body),
        Using used => used.Body,
        Labeled labeled => labeled.Body,
        _ => [],
    };

    /// <summary>The blocks of statements a statement holds, each apart from the others.</summary>
    public static IEnumerable<IReadOnlyList<Stmt>> Blocks(Stmt statement) => statement switch
    {
        If branch => [branch.Then, branch.Else],
        While loop => [loop.Body, loop.Else],
        For loop => [loop.Setup, loop.Body, loop.Step],
        ForEach loop => [loop.Body, loop.Else],
        Try attempt => [attempt.Body, .. attempt.Handlers.Select(handler => handler.Body), attempt.Else, attempt.Finally],
        Switch choice => choice.Cases.Select(option => option.Body),
        Using used => [used.Body],
        Labeled labeled => [labeled.Body],
        _ => [],
    };

    /// <summary>The expressions a statement itself holds, not those of statements nested in it.</summary>
    public static IEnumerable<Expr> Expressions(Stmt statement)
    {
        Expr?[] held = statement switch
        {
            Evaluate evaluate => [evaluate.Value],
            Assign assign => [assign.Target, assign.Value],
            Declare declare => [declare.Initial],
            If branch => [branch.Condition],
            While loop => [loop.Condition],
            For loop => [loop.Condition],
            ForEach loop => [loop.Target, loop.Items],
            Return leave => [leave.Value],
            Throw raise => [raise.Exception],
            AssertThat check => [check.Condition, check.Message],
            Switch choice => [choice.Subject, .. choice.Cases.SelectMany(c => c.Labels)],
            Using used => [used.Resource, used.Variable],
            OpaqueStmt opaque => [.. opaque.Parts],
            _ => [],
        };

        return held.OfType<Expr>();
    }

    public static IEnumerable<Expr> Children(Expr expression) => expression switch
    {
        Unary unary => [unary.Operand],
        Binary binary => [binary.Left, binary.Right],
        Conditional choice => [choice.Test, choice.WhenTrue, choice.WhenFalse],
        Call call => [call.Callee, .. call.Arguments.Select(a => a.Value)],
        Member member => [member.Target],
        ElementAccess element => [element.Target, element.Key],
        Slice slice => new[] { slice.Target, slice.Lower, slice.Upper, slice.Step }.OfType<Expr>(),
        NewObject created => created.Arguments.Select(a => a.Value),
        Cast cast => [cast.Value],
        CollectionLiteral collection => collection.Items.Concat(collection.Keys ?? []),
        AssignValue assigned => [assigned.Target, assigned.Value],
        MoreItems more => [more.Items],
        NextItem next => [next.Items],
        Opaque opaque => opaque.Parts,
        _ => [],
    };

    public static IEnumerable<string> Names(Expr expression) =>
        expression is Name name ? [name.Identifier] : Children(expression).SelectMany(Names);

    /// <summary>Every expression inside an expression, the expression itself first.</summary>
    /// <summary>What is worked out whenever an expression is, and with the values it starts with: not the right of an and, or either arm of a choice.</summary>
    public static IEnumerable<Expr> CertainlyWorkedOut(Expr expression, SourceLanguage language)
    {
        // Something given a value on the way may be used before it or after.
        var given = Within(expression).OfType<AssignValue>().Select(assigned => assigned.Target).OfType<Name>().Select(name => name.Identifier).ToHashSet(StringComparer.Ordinal);
        var certain = Certain(expression);
        return given.Count == 0 ? certain : certain.Where(part => part is AssignValue || !Names(part).Any(given.Contains));

        IEnumerable<Expr> Certain(Expr part) => (part switch
        {
            Binary { Operator: BinaryOperator.And or BinaryOperator.Or, Left: var first } => [first],
            Conditional { Test: var test } => [test],
            Opaque { What: "written to a stream" or "a cast" or "formatted text", Parts: var parts } => parts,
            Opaque => [],

            // A Go method can be called on nil: it is handed nil, and may ask for it.
            Call { Callee: Member { Target: var receiver } } call when language == SourceLanguage.Go => call.Arguments.Select(argument => argument.Value).Prepend(receiver),
            _ => Children(part),
        }).SelectMany(Certain).Prepend(part);
    }

    public static IEnumerable<Expr> Within(Expr expression) => Children(expression).SelectMany(Within).Prepend(expression);

    private static readonly IReadOnlySet<string> NothingBound = new HashSet<string>();

    /// <summary>
    /// Every expression inside an expression, as <see cref="Within"/> gives them, and also those in the code a construct
    /// keeps apart from its value - a Python comprehension's element, conditions and later lists, a Python lambda's body,
    /// and the defaults Python works out as a def, a class or a lambda runs - in the order written, each with the names the
    /// constructs around it bind for themselves: a comprehension's own variables and a lambda's parameters, which mean
    /// those and not anything of the function's when that code names them. Elsewhere - a lambda's defaults among them, as
    /// they are worked out before its parameters are bound - the set is empty.
    /// </summary>
    public static IEnumerable<(Expr Expression, IReadOnlySet<string> BoundAround)> WithinAndApart(Expr expression) => WithinAndApart(expression, NothingBound);

    private static IEnumerable<(Expr Expression, IReadOnlySet<string> BoundAround)> WithinAndApart(Expr expression, IReadOnlySet<string> boundAround)
    {
        if (expression is not Opaque { Apart.Count: > 0 } opaque)
            return Children(expression).SelectMany(child => WithinAndApart(child, boundAround)).Prepend((expression, boundAround));

        // A comprehension's first list runs where it is written; the rest, and a lambda's body, run inside, where their own names are bound.
        var boundInside = boundAround.Concat(opaque.BoundApart).ToHashSet(StringComparer.Ordinal);
        return opaque.Parts.Select(part => (Expression: part, Bound: boundAround))
            .Concat(opaque.Apart.Select(apart => (Expression: apart, Bound: (IReadOnlySet<string>)boundInside)))
            .OrderBy(each => each.Expression.Span.Line).ThenBy(each => each.Expression.Span.Column)
            .SelectMany(each => WithinAndApart(each.Expression, each.Bound))
            .Prepend((expression, boundAround));
    }

    /// <summary>What Python's reader calls a starred part: *rest, which as a target is given a list of what the others leave.</summary>
    public const string Unpacked = "unpacked";

    /// <summary>Whether assigning to a target binds the name: the target is the name, or a tuple or list that holds it.</summary>
    public static bool Binds(Expr target, string name) => Bound(target).Contains(name, StringComparer.Ordinal);

    /// <summary>
    /// The names a statement itself gives a value: what it assigns, declares or unpacks to, a loop's variable, a with
    /// block's, and any given one inside an expression it works out - not those given one by the statements inside it.
    /// </summary>
    public static IEnumerable<string> GivenBy(Stmt statement) => (statement switch
    {
        Assign { Compound: null } assign => Bound(assign.Target),
        Declare declare => [declare.Variable],
        ForEach loop => Bound(loop.Target),
        Using { Variable: { } variable } => Bound(variable),
        OpaqueStmt opaque => opaque.MayAssign,
        _ => [],
    }).Concat(Expressions(statement).SelectMany(AssignedInside).SelectMany(Bound));

    /// <summary>
    /// The names a function binds for itself: its parameters, what it declares, and - where assigning a name creates it,
    /// as in Python - everything it assigns, less what it declares as outer. In Java or C# an assigned name may be a field.
    /// </summary>
    public static HashSet<string> LocalNames(IrFunction function, bool assigningDeclares = true)
    {
        var locals = function.Parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        foreach (var statement in Statements(function.Body))
        {
            var bound = statement switch
            {
                Assign assign when assigningDeclares => Bound(assign.Target),
                Declare declare => [declare.Variable],
                ForEach loop => Bound(loop.Target),
                Using { Variable: { } variable } => Bound(variable),
                Try attempt => attempt.Handlers.Select(h => h.Variable).OfType<string>(),
                OpaqueStmt opaque when assigningDeclares => opaque.MayAssign,
                _ => [],
            };

            locals.UnionWith(bound);
            if (assigningDeclares) locals.UnionWith(Expressions(statement).SelectMany(AssignedInside).SelectMany(Bound));
        }

        locals.ExceptWith(function.OuterNames);
        return locals;
    }

    private static IEnumerable<Expr> AssignedInside(Expr expression) =>
        expression is AssignValue assigned ? [assigned.Target, .. AssignedInside(assigned.Value)] : Children(expression).SelectMany(AssignedInside);

    public static IEnumerable<string> Bound(Expr target) => target switch
    {
        Name name => [name.Identifier],
        CollectionLiteral unpacked => unpacked.Items.SelectMany(Bound),
        Opaque { What: Unpacked, Parts: [var rest] } => Bound(rest),
        _ => [],
    };

    /// <summary>
    /// Names a function uses without binding them itself: they belong to an enclosing function or the module. Where
    /// assigning does not declare - in every language but Python - a name the function only assigns is one of them too.
    /// </summary>
    public static HashSet<string> FreeNames(IrFunction function, bool assigningDeclares = true)
    {
        var used = Statements(function.Body).SelectMany(Expressions).SelectMany(Names).ToHashSet(StringComparer.Ordinal);
        used.UnionWith(function.OuterNames);
        used.ExceptWith(LocalNames(function, assigningDeclares));
        return used;
    }
}
