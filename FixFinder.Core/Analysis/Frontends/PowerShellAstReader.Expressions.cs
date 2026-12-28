using System.Globalization;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>The expressions, commands and pipelines of a script.</summary>
internal sealed partial class PowerShellAstReader
{
    // ---- Variables ----

    /// <summary>
    /// The variable a use of one means, as the analyses name it, or null for one that is not the script's own: $env:PATH, $null,
    /// or one of the session's, such as $LASTEXITCODE.
    /// </summary>
    private string? NameOf(PowerShellNode variable)
    {
        if (variable.Kind != "VariableExpression") return null;

        var plain = PowerShellNames.Unscoped(variable.Text);
        switch (PowerShellNames.ScopeOf(variable.Text))
        {
            case "" or "local" or "private" or "using" or "variable":
                if (plain.ToLowerInvariant() is "true" or "false" or "null" or "this" || names.IsAutomatic(plain)) return null;
                if (plain.ToLowerInvariant() is "_" or "psitem") return _code.Items.TryPeek(out var item) ? item : null;
                return names.Variable(_file, plain);

            // At the script's own level $script:total is $total; inside a function it is the script's, whatever the function has.
            case "script" when _code.Kind == CodeKind.Script && !names.IsAutomatic(plain):
                return names.Variable(_file, plain);

            case "script" or "global" when !names.IsAutomatic(plain):
                var name = names.Variable(_file, variable.Text);
                _code.Shared.Add(name);
                return name;

            default:
                return null;
        }
    }

    private Expr Variable(PowerShellNode variable)
    {
        var span = variable.Span;
        if (variable.Is("splat")) return Opaque.Of(span, IrWalk.Unpacked, NameOf(variable) is { } given ? [new Name(span, given)] : ParametersRead(span));

        switch (variable.Text.ToLowerInvariant())
        {
            case "true": return new Literal(span, LiteralKind.Boolean, true);
            case "false": return new Literal(span, LiteralKind.Boolean, false);
            case "null": return new Literal(span, LiteralKind.Null, null);
            case "this": return _code.Kind == CodeKind.Method ? new Name(span, "this") : Opaque.Of(span, "the object a block belongs to");
            case "psboundparameters" or "myinvocation" or "pscmdlet": return Opaque.Of(span, "what the call was given", ParametersRead(span));
        }

        return NameOf(variable) is { } name ? new Name(span, name) : Opaque.Of(span, "a value from outside the script");
    }

    /// <summary>Every parameter the code has: $PSBoundParameters holds them all.</summary>
    private Expr[] ParametersRead(SourceSpan span) => _code.Parameters.Select(parameter => (Expr)new Name(span, parameter.Identifier)).ToArray();

    /// <summary>The variables a piece of the script names, each as something it reads.</summary>
    private List<Expr> NamesUsed(PowerShellNode piece) =>
        piece.Within().Where(node => node.Kind == "VariableExpression").Select(node => NameOf(node) is { } name ? new Name(node.Span, name) : null).OfType<Expr>().ToList();

    // ---- Expressions ----

    /// <summary>What a statement used as a value gives: a test, the right of an =, what foreach goes through.</summary>
    private Expr Value(PowerShellNode statement) => AsWritten(ValueOf(statement), statement);

    private Expr ValueOf(PowerShellNode statement)
    {
        switch (statement.Kind)
        {
            case "Pipeline":
                return Pipeline(statement);
            case "CommandExpression":
                return Expression(statement.Value!);
            case "AssignmentStatement":
                return Assigned(statement);
            default:
                _code.Shared.UnionWith(SetIn(statement, intoBlocks: true));
                return new Opaque(statement.Span, "what a statement puts out", NamesUsed(statement));
        }
    }

    /// <summary>An assignment used as a value: <c>while (($line = $reader.ReadLine()) -ne $null)</c>.</summary>
    private Expr Assigned(PowerShellNode assignment)
    {
        var target = assignment.Left!;
        var value = Value(assignment.Right!);
        return Given(assignment.Span, target, value, CompoundOf(assignment.Operator)) switch
        {
            Assign { Compound: { } op } joined => new AssignValue(assignment.Span, joined.Target, new Binary(assignment.Span, op, joined.Target, joined.Value)),
            Assign set => new AssignValue(assignment.Span, set.Target, set.Value),
            OpaqueStmt several => Shared(several.MayAssign, value),
            _ => value,
        };
    }

    private Expr Shared(IEnumerable<string> set, Expr value)
    {
        _code.Shared.UnionWith(set);
        return value;
    }

    private Expr Expression(PowerShellNode node) => AsWritten(ExpressionOf(node), node);

    /// <summary>The longest text of an expression a finding shows as it is written.</summary>
    private const int LongestShown = 160;

    /// <summary>The expression, kept with the script's own text for it: no other language writes -gt for >, or a call with no brackets.</summary>
    private Expr AsWritten(Expr expression, PowerShellNode node) =>
        expression is not Name && _text.Of(node.Span) is { Length: > 0 and <= LongestShown } own ? IrText.Keeping(expression, own) : expression;

    private Expr ExpressionOf(PowerShellNode node)
    {
        var span = node.Span;
        switch (node.Kind)
        {
            case "VariableExpression":
                return Variable(node);

            case "StringConstantExpression":
                return new Literal(span, LiteralKind.Text, node.Text);

            case "ConstantExpression":
                return Constant(node);

            case "ExpandableStringExpression":
                return Opaque.Of(span, "formatted text", node.Inside.Select(Expression).ToArray());

            case "ParenExpression":
                return Value(node.Inside[0]);

            case "SubExpression":
                return PutOut(node, wholeOfIt: "what is worked out inside");

            case "ArrayExpression":
                return ArrayOf(node);

            case "ArrayLiteral":
                return new CollectionLiteral(span, CollectionKind.Tuple, node.Inside.Select(Expression).ToList());

            case "Hashtable":
                var (keys, values) = (new List<Expr>(), new List<Expr>());
                for (var at = 0; at + 1 < node.Items.Count; at += 2)
                {
                    keys.Add(Expression(node.Items[at]));
                    values.Add(Value(node.Items[at + 1]));
                }

                return new CollectionLiteral(span, CollectionKind.Dictionary, values, keys);

            case "UnaryExpression":
                return UnaryOf(node);

            case "BinaryExpression":
                return BinaryOf(node);

            case "ConvertExpression":
                return Converted(node);

            case "AttributedExpression" or "UsingExpression":
                return Expression(node.Value ?? node.Inside[0]);

            case "MemberExpression":
                return MemberOf(node);

            case "InvokeMemberExpression":
                return Invoked(node);

            case "IndexExpression":
                return Indexed(node);

            case "ScriptBlockExpression":
                return Block(node);

            case "TypeExpression":
                return Opaque.Of(span, "a type");

            case "Command":
                return Command(node, isGivenInput: false);

            case "Pipeline" or "CommandExpression" or "AssignmentStatement":
                return Value(node);

            default:
                return new Opaque(span, node.Kind, NamesUsed(node));
        }
    }

    private static Expr Constant(PowerShellNode node)
    {
        var (span, text) = (node.Span, node.Text);
        return node.ConstantKind switch
        {
            "whole" when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) => new Literal(span, LiteralKind.Integer, whole),
            "whole" or "real" or "decimal" when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) => new Literal(span, LiteralKind.Real, real),
            "text" => new Literal(span, LiteralKind.Text, text),
            "null" => new Literal(span, LiteralKind.Null, null),
            _ => Opaque.Of(span, "a constant"),
        };
    }

    /// <summary>The statements inside $( ) or @( ), whose worth is whatever they put out.</summary>
    private Expr PutOut(PowerShellNode node, string wholeOfIt)
    {
        var statements = node.Inside.SelectMany(inside => inside.Kind == "StatementBlock" ? inside.Inside : [inside]).ToList();
        if (statements.Any(statement => statement.Kind is not ("Pipeline" or "CommandExpression")))
        {
            _code.Shared.UnionWith(SetIn(node, intoBlocks: true));
            return new Opaque(node.Span, wholeOfIt, NamesUsed(node));
        }

        // An array in $( ) is taken apart and put together again, so an empty one is $null and one of a single item that item.
        return statements is [var only] && IsSingle(only) ? Value(only) : new Opaque(node.Span, wholeOfIt, statements.Select(Value).ToList());
    }

    /// <summary>Whether a statement certainly puts out one thing that is there: a text, a number, a hashtable or an object made from one.</summary>
    private static bool IsSingle(PowerShellNode statement) => statement switch
    {
        { Kind: "Pipeline", Items: [{ Kind: "CommandExpression", Value: { } value }] } => IsSingle(value),
        { Kind: "CommandExpression", Value: { } value } => IsSingle(value),
        { Kind: "StringConstantExpression" or "ConstantExpression" or "ExpandableStringExpression" or "Hashtable" } => true,
        { Kind: "ConvertExpression", Value.Kind: "Hashtable" } => true,
        _ => false,
    };

    /// <summary>
    /// @( ... ), which is always an array: with nothing inside, an empty one; around things written out, one that holds them;
    /// around anything else, one of however many things that gives.
    /// </summary>
    private Expr ArrayOf(PowerShellNode node)
    {
        var statements = node.Inside.SelectMany(inside => inside.Kind == "StatementBlock" ? inside.Inside : [inside]).ToList();
        if (statements.Count == 0) return new CollectionLiteral(node.Span, CollectionKind.Tuple, []);

        if (statements is [{ Kind: "Pipeline", Items: [{ Kind: "CommandExpression", Value: { Kind: "ArrayLiteral" } written }] }]) return ItemsIn(written);
        if (statements is [{ Kind: "CommandExpression", Value: { Kind: "ArrayLiteral" } alone }]) return ItemsIn(alone);
        if (statements.All(IsSingle)) return new CollectionLiteral(node.Span, CollectionKind.Tuple, statements.Select(Value).ToList());

        var given = statements is [{ Kind: "Pipeline" or "CommandExpression" } only] ? Value(only) : PutOut(node, wholeOfIt: "what several statements put out");
        return Opaque.Of(node.Span, PowerShellForms.ItemsOf, given);

        Expr ItemsIn(PowerShellNode items) => new CollectionLiteral(node.Span, CollectionKind.Tuple, items.Inside.Select(Expression).ToList());
    }

    private Expr UnaryOf(PowerShellNode node)
    {
        var (span, inner) = (node.Span, node.Value!);
        switch (node.Operator)
        {
            case "Not" or "Exclaim": return new Unary(span, UnaryOperator.Not, Expression(inner));
            case "Minus": return new Unary(span, UnaryOperator.Negate, Expression(inner));
            case "Plus": return new Unary(span, UnaryOperator.Plus, Expression(inner));
            case "Bnot": return new Unary(span, UnaryOperator.BitNot, Expression(inner));
            case "Comma": return new CollectionLiteral(span, CollectionKind.Tuple, [Expression(inner)]);
            case "Join": return Opaque.Of(span, "formatted text", Expression(inner));

            case "PlusPlus" or "MinusMinus" or "PostfixPlusPlus" or "PostfixMinusMinus":
                var counting = node.Operator.EndsWith("PlusPlus", StringComparison.Ordinal) ? BinaryOperator.Add : BinaryOperator.Subtract;
                return Given(span, inner, new Literal(span, LiteralKind.Integer, 1L), counting) is Assign { Target: var target, Value: var by, Compound: not null }
                    ? new AssignValue(span, target, new Binary(span, counting, target, by), ValueBeforeAssigning: node.Operator.StartsWith("Postfix", StringComparison.Ordinal))
                    : Shared(PowerShellNames.SetBy(inner).Select(name => names.Variable(_file, name)), Opaque.Of(span, "a count"));

            default: return Opaque.Of(span, "the pieces of a text", Expression(inner));
        }
    }

    private Expr BinaryOf(PowerShellNode node)
    {
        var (span, left, right) = (node.Span, Expression(node.Left!), Expression(node.Right!));
        Expr Plain(BinaryOperator op) => new Binary(span, op, left, right);

        // -ceq asks for the letters' case to be the same; -eq and -ieq do not.
        Expr Compared(BinaryOperator op) => new Binary(span, op, left, right) { Strict = node.Operator.StartsWith('C') };

        return node.Operator switch
        {
            "Plus" => Plain(BinaryOperator.Add),
            "Minus" => Plain(BinaryOperator.Subtract),
            "Multiply" => Plain(BinaryOperator.Multiply),
            "Divide" => Plain(BinaryOperator.Divide),
            "Rem" => Plain(BinaryOperator.Modulo),
            "And" => Plain(BinaryOperator.And),
            "Or" => Plain(BinaryOperator.Or),
            "Band" => Plain(BinaryOperator.BitAnd),
            "Bor" => Plain(BinaryOperator.BitOr),
            "Bxor" => Plain(BinaryOperator.BitXor),
            "Shl" => Plain(BinaryOperator.ShiftLeft),
            "Shr" => Plain(BinaryOperator.ShiftRight),
            "Ieq" or "Ceq" => Compared(BinaryOperator.Equal),
            "Ine" or "Cne" => Compared(BinaryOperator.NotEqual),
            "Igt" or "Cgt" => Compared(BinaryOperator.Greater),
            "Ige" or "Cge" => Compared(BinaryOperator.GreaterOrEqual),
            "Ilt" or "Clt" => Compared(BinaryOperator.Less),
            "Ile" or "Cle" => Compared(BinaryOperator.LessOrEqual),
            "Iin" or "Cin" => Compared(BinaryOperator.In),
            "Inotin" or "Cnotin" => Compared(BinaryOperator.NotIn),
            "Icontains" or "Ccontains" => new Binary(span, BinaryOperator.In, right, left) { Strict = node.Operator.StartsWith('C') },
            "Inotcontains" or "Cnotcontains" => new Binary(span, BinaryOperator.NotIn, right, left) { Strict = node.Operator.StartsWith('C') },
            "Is" => Opaque.Of(span, "instanceof", left, right) with { AsksFor = IrText.Of(right) },
            "Format" or "Join" => Opaque.Of(span, "formatted text", left, right),
            "DotDot" => Opaque.Of(span, PowerShellForms.Range, left, right),
            _ => Opaque.Of(span, "what PowerShell's own operator gives", left, right),
        };
    }

    private Expr Converted(PowerShellNode node)
    {
        var (span, type, inner) = (node.Span, node.Type?.Text ?? "", node.Value!);
        switch (type.ToLowerInvariant())
        {
            case "void" or "system.void":
                return Opaque.Of(span, "void", Expression(inner));

            // [ref]$found hands over the variable itself, which whatever takes it can change from then on.
            case "ref" or "system.management.automation.psreference":
                if (NameOf(inner) is { } handed) _code.Shared.Add(handed);
                return Opaque.Of(span, "a reference", Expression(inner));

            case "ordered" or "system.collections.specialized.ordereddictionary":
                return Expression(inner);

            case "pscustomobject" or "psobject" or "system.management.automation.pscustomobject" when inner.Kind == "Hashtable":
                var given = (CollectionLiteral)Expression(inner);
                return new NewObject(span, IrType.Named("object"), given.Items.Select(item => new Argument(null, item)).ToList());

            default:
                var made = names.TypeOf(type);
                var value = Expression(inner);
                return made.Name == "object" ? value : new Cast(span, made, value);
        }
    }

    // ---- Members, methods and items ----

    /// <summary>
    /// What .NET's rounding and roots give: a Double, dividing by which gives Infinity rather than an error - or a Decimal, for
    /// Floor of a whole number, which does fail but is not told apart here.
    /// </summary>
    private static readonly HashSet<string> GiveFractions = new(StringComparer.Ordinal)
    {
        "Floor", "Ceiling", "Round", "Truncate", "Sqrt", "Pow", "Exp", "Log", "Log10", "Sin", "Cos", "Tan", "Atan", "Atan2",
    };

    private Expr MemberOf(PowerShellNode node)
    {
        // $row.$column reads $column too, for the name of what it takes.
        if (node.Member is not { Kind: "StringConstantExpression", Text: var written })
            return Opaque.Of(node.Span, "a member named by a value", [Expression(node.Target!), .. node.Member is null ? [] : NamesUsed(node.Member)]);

        var member = names.Member(written);
        if (node.Is("static"))
            return node.Target is { Kind: "TypeExpression", Text: var type } ? new Member(node.Span, new Name(node.Target.Span, names.TypeOf(type).Name), member) : Opaque.Of(node.Span, "a type's member");

        var target = Expression(node.Target!);
        return names.MayBeAKey(member) || node.Is("maybe") ? Opaque.Of(node.Span, "a member that may be a key", target) : new Member(node.Span, target, member);
    }

    private Expr Invoked(PowerShellNode node)
    {
        var span = node.Span;
        var arguments = node.Items.Select(given => new Argument(null, Expression(given))).ToList();
        if (node.Member is not { Kind: "StringConstantExpression", Text: var written }) return Opaque.Of(span, "a method named by a value", [Expression(node.Target!), .. node.Member is null ? [] : NamesUsed(node.Member), .. arguments.Select(a => a.Value)]);

        var method = names.Member(written);
        var called = new SourceSpan(_file, node.Target!.Span.Line, node.Target.Span.Column, node.Member.Span.EndLine, node.Member.Span.EndColumn);
        if (!node.Is("static"))
        {
            var target = Expression(node.Target);
            return node.Is("maybe") ? Opaque.Of(span, "a method called when there is something", [target, .. arguments.Select(a => a.Value)]) : new Call(span, new Member(called, target, method), arguments);
        }

        if (node.Target is not { Kind: "TypeExpression", Text: var type }) return Opaque.Of(span, "a type's method", [.. arguments.Select(a => a.Value)]);
        if (method.Equals("new", StringComparison.OrdinalIgnoreCase)) return Made(span, type, arguments);

        var call = new Call(span, new Member(called, new Name(node.Target.Span, names.TypeOf(type).Name), method), arguments);
        return names.TypeOf(type).Name == "Math" && GiveFractions.Contains(method) ? new Cast(span, IrType.Named("double"), call) : call;
    }

    /// <summary>A new object: [T]::new(...) or New-Object T. An array made to a size is named so, as no type of PowerShell's is.</summary>
    private NewObject Made(SourceSpan span, string type, IReadOnlyList<Argument> arguments)
    {
        var made = names.TypeOf(type);
        return new NewObject(span, made.Name == "tuple" ? IrType.Named("array") : made, arguments);
    }

    private Expr Indexed(PowerShellNode node)
    {
        var (target, index) = (Expression(node.Target!), Expression(node.Index!));

        // $marks[0, 2] and $marks[1..3] pick several out.
        return index is CollectionLiteral or Opaque { What: PowerShellForms.Range } || node.Is("maybe")
            ? Opaque.Of(node.Span, "several of its items", target, index)
            : new ElementAccess(node.Span, target, index);
    }

    // ---- Commands ----

    private Expr Pipeline(PowerShellNode pipeline)
    {
        if (pipeline.Items is [var only]) return only.Kind == "Command" ? Command(only, isGivenInput: false) : Expression(only.Value!);

        var parts = new List<Expr> { pipeline.Items[0].Kind == "Command" ? Command(pipeline.Items[0], isGivenInput: false) : Expression(pipeline.Items[0].Value!) };
        foreach (var next in pipeline.Items.Skip(1))
        {
            var part = next.Kind == "Command" ? Command(next, isGivenInput: true) : Expression(next.Value!);

            // $typed | Invoke-Expression runs what is piped to it.
            if (part is Call { Callee: Name { Identifier: var command }, Arguments.Count: 0 } run && RunsText(command)) parts[^1] = run with { Arguments = [new Argument(null, parts[^1])] };
            else parts.Add(part);
        }

        return new Opaque(pipeline.Span, "what a pipeline gives", parts);
    }

    /// <summary>
    /// <c>$marks | ForEach-Object { $total += $_ }</c> on its own as the loop it is, as the block runs in the scope it is written in -
    /// unless it leaves with break or continue, which leave more than the block.
    /// </summary>
    private Stmt? AsALoop(PowerShellNode pipeline)
    {
        if (pipeline.Items is not [.., { Kind: "Command", Operator: "Unknown", Items: [{ Kind: "StringConstantExpression", Text: var command }, { Kind: "ScriptBlockExpression" } expression] } last] ||
            pipeline.Items.Count < 2 || command.ToLowerInvariant() is not ("foreach-object" or "foreach" or "%") || names.Defines(command) || last.Is("redirected")) return null;

        var block = expression.Inside[0];
        if (block.Left is not null || block.Items is not [{ Text: "End" } body] || LeavesTheBlock(body)) return null;

        var first = pipeline.Items[0];
        var given = first.Kind == "Command" ? Command(first, isGivenInput: false) : Expression(first.Value!);
        foreach (var between in pipeline.Items.Skip(1).SkipLast(1)) given = Opaque.Of(between.Span, "what a pipeline gives", given, Command(between, isGivenInput: true));

        // Only what is written out is known to be gone through item by item: $null | ForEach-Object runs its block once.
        var items = pipeline.Items.Count == 2 && given is CollectionLiteral { Kind: CollectionKind.Tuple } or Opaque { What: PowerShellForms.Range } ? given : Opaque.Of(given.Span, PowerShellForms.PipedIn, given);

        var returns = body.WithinItsOwnCode().Any(node => node.Kind == "ReturnStatement");
        var label = $"what is piped in, from line {expression.Span.Line}";
        var before = _code.ReturnGoesRound;
        if (returns) _code.ReturnGoesRound = label;
        var item = NewItem();
        _code.InSwitch.Push(false);
        var read = Statements(body.Inside);
        _code.InSwitch.Pop();
        _code.Items.Pop();
        _code.ReturnGoesRound = before;

        var loop = new ForEach(pipeline.Span, new Name(expression.Span, item), items, read, []);
        return returns ? new Labeled(pipeline.Span, label, [loop]) : loop;
    }

    /// <summary>Whether a break or continue in a block is for something outside it: not in a loop or switch of the block's own, or for a label.</summary>
    private static bool LeavesTheBlock(PowerShellNode body) => body.WithinItsOwnCode().Where(node => node.Kind is "BreakStatement" or "ContinueStatement").Any(leave =>
    {
        if (leave.Value is not null) return true;
        for (var around = leave.Around; around is not null && !ReferenceEquals(around, body); around = around.Around)
            if (around.Kind is "WhileStatement" or "DoWhileStatement" or "DoUntilStatement" or "ForStatement" or "ForEachStatement" or "SwitchStatement") return false;
        return true;
    });

    /// <summary>
    /// Whether a command runs code that can read and change any variable here: another script or a block read in with a dot, text
    /// run as code, and a variable got or set by a name that is worked out.
    /// </summary>
    private bool RunsAnything(PowerShellNode command)
    {
        if (command.Operator == "Dot") return true;
        if (command.Items is not [{ Kind: "StringConstantExpression", Text: { } name }, ..] || names.Defines(name)) return false;

        var words = command.Items.Skip(1).ToList();
        return name.ToLowerInvariant() switch
        {
            "invoke-expression" or "iex" => true,
            "set-variable" or "sv" or "set" or "new-variable" or "nv" or "clear-variable" or "clv" or "remove-variable" or "rv" or "get-variable" or "gv" => PowerShellNames.Given(words, "Name") is null,
            _ => false,
        };
    }

    /// <summary>The command that runs text as PowerShell, by its name or its short one.</summary>
    private static bool RunsText(string command) => command.ToLowerInvariant() is "invoke-expression" or "iex";

    private Stmt AnythingMayHappen(PowerShellNode command)
    {
        var set = SetIn(_code.Whole, intoBlocks: true);
        set.UnionWith(_code.Parameters.Select(parameter => parameter.Identifier));
        var read = set.Select(name => (Expr)new Name(command.Span, name));
        IEnumerable<Expr> run = command.Items is [{ Kind: "StringConstantExpression", Text: { } name } first, ..] && RunsText(name)
            ? [new Call(command.Span, new Name(first.Span, name), Arguments(command.Items.Skip(1).ToList()))]
            : command.Items.Where(word => word.Kind != "CommandParameter").Select(Expression);
        return new OpaqueStmt(command.Span, "code that can change any variable", [.. set], [.. read, .. run]);
    }

    /// <summary>The parameters that take the name of a variable for a command to put something in: -OutVariable, -ErrorVariable, and their short names.</summary>
    private void NoteVariablesNamed(IReadOnlyList<PowerShellNode> words)
    {
        for (var at = 0; at < words.Count; at++)
        {
            if (words[at] is not { Kind: "CommandParameter", Text: var parameter }) continue;
            if (!parameter.EndsWith("Variable", StringComparison.OrdinalIgnoreCase) && parameter.ToLowerInvariant() is not ("ov" or "ev" or "wv" or "iv" or "pv" or "sv")) continue;

            if ((words[at].Value ?? (at + 1 < words.Count ? words[at + 1] : null)) is { Kind: "StringConstantExpression", Text: var named })
                _code.Shared.Add(names.Variable(_file, PowerShellNames.Unscoped(named.TrimStart('+'))));
        }
    }

    private Expr Command(PowerShellNode command, bool isGivenInput)
    {
        var span = command.Span;
        if (command.Items.Count == 0) return Opaque.Of(span, "a command");
        var (first, words) = (command.Items[0], command.Items.Skip(1).ToList());
        NoteVariablesNamed(words);

        if (RunsAnything(command)) _code.Shared.UnionWith(SetIn(_code.Whole, intoBlocks: true));
        if (first is not { Kind: "StringConstantExpression", Text: var name }) return new Call(span, Opaque.Of(first.Span, "a command held in a value", Expression(first)), Arguments(words));

        if (!isGivenInput && command.Operator != "Dot" && names.Function(name) is { } own && Bound(own, words) is { } bound) return new Call(span, new Name(first.Span, own.Name), bound);
        if (names.Defines(name)) return new Call(span, Opaque.Of(first.Span, "a command"), Arguments(words));

        switch (name.ToLowerInvariant())
        {
            case "write-output" or "echo" or "write" when !isGivenInput && words is [{ Kind: not "CommandParameter" } alone]:
                return IsSingle(alone) ? Expression(alone) : Opaque.Of(span, "what a command puts out", Expression(alone));

            case "read-host" when words.All(word => word is not { Kind: "CommandParameter", Text: var asked } || !asked.StartsWith("a", StringComparison.OrdinalIgnoreCase) && !asked.StartsWith("m", StringComparison.OrdinalIgnoreCase)):
                Arguments(words);
                return Opaque.Of(span, PowerShellForms.TypedText);

            case "new-object" when !isGivenInput && NewObjectOf(span, words) is { } made:
                return made;

            case "set-variable" or "sv" or "set" or "new-variable" or "nv" or "clear-variable" or "clv" or "remove-variable" or "rv" or "get-variable" or "gv"
                when PowerShellNames.Given(words, "Name") is { } named:
                var variable = names.Variable(_file, PowerShellNames.Unscoped(named));
                _code.Shared.Add(variable);
                return new Call(span, new Name(first.Span, name), [.. Arguments(words), new Argument(null, new Name(span, variable))]);

            default:
                return new Call(span, new Name(first.Span, name), Arguments(words));
        }
    }

    private List<Argument> Arguments(IReadOnlyList<PowerShellNode> words) =>
        words.Select(word => word.Kind == "CommandParameter" ? word.Value : word).OfType<PowerShellNode>().Select(word => new Argument(null, Expression(word))).ToList();

    /// <summary>New-Object with its type written out, or null: what it is given with -Property only fills the object in.</summary>
    private Expr? NewObjectOf(SourceSpan span, IReadOnlyList<PowerShellNode> words)
    {
        var (type, given) = ((PowerShellNode?)null, (PowerShellNode?)null);
        var others = new List<PowerShellNode>();
        for (var at = 0; at < words.Count; at++)
        {
            if (words[at] is not { Kind: "CommandParameter", Text: var parameter } said)
            {
                if (type is null) type = words[at];
                else if (given is null) given = words[at];
                else others.Add(words[at]);
                continue;
            }

            var value = said.Value ?? (at + 1 < words.Count ? words[++at] : null);
            if (value is null) return null;
            if ("TypeName".StartsWith(parameter, StringComparison.OrdinalIgnoreCase)) type = value;
            else if ("ArgumentList".StartsWith(parameter, StringComparison.OrdinalIgnoreCase) || parameter.Equals("Args", StringComparison.OrdinalIgnoreCase)) given = value;
            else if ("Property".StartsWith(parameter, StringComparison.OrdinalIgnoreCase)) others.Add(value);
            else return null;
        }

        if (type is not { Kind: "StringConstantExpression", Text: var written }) return null;

        while (given is { Kind: "ParenExpression", Inside: [{ Kind: "Pipeline", Items: [{ Kind: "CommandExpression", Value: { } inner }] }] }) given = inner;
        IEnumerable<PowerShellNode> arguments = given is null ? [] : given.Kind == "ArrayLiteral" ? given.Inside : [given];
        return Made(span, written, arguments.Concat(others).Select(argument => new Argument(null, Expression(argument))).ToList());
    }

    /// <summary>The parameters every advanced function takes besides its own that change nothing of what it works out.</summary>
    private static readonly string[] SaysMore = ["Verbose", "Debug"];

    /// <summary>
    /// The arguments a call gives the program's own function, each for its parameter - by its name, the start of its name that is
    /// no other's, another name it has, or the order they are in - and turned into the parameter's type. Null when the call does
    /// not say plainly what goes where.
    /// </summary>
    private List<Argument>? Bound(PowerShellFunction function, IReadOnlyList<PowerShellNode> words)
    {
        var given = new List<(PowerShellParameter Parameter, PowerShellNode? Value)>();
        var inOrder = new List<PowerShellNode>();
        for (var at = 0; at < words.Count; at++)
        {
            if (words[at] is not { Kind: "CommandParameter", Text: var asked } said)
            {
                if (words[at].Is("splat")) return null;
                inOrder.Add(words[at]);
                continue;
            }

            if (ParameterNamed(function, asked) is not { } parameter)
            {
                if (function.IsAdvanced && said.Value is null && SaysMore.Contains(asked, StringComparer.OrdinalIgnoreCase)) continue;
                return null;
            }

            if (parameter.IsSwitch)
            {
                given.Add((parameter, said.Value));
                continue;
            }

            var value = said.Value ?? (at + 1 < words.Count && words[at + 1].Kind != "CommandParameter" ? words[++at] : null);
            if (value is null || value.Is("splat")) return null;
            given.Add((parameter, value));
        }

        var left = function.Parameters.Where(parameter => !parameter.IsSwitch && given.All(each => !ReferenceEquals(each.Parameter, parameter))).ToList();
        if (inOrder.Count > 0 && !function.TakesArgumentsInOrder || inOrder.Count > left.Count) return null;
        given.AddRange(inOrder.Select((value, at) => (left[at], (PowerShellNode?)value)));
        if (given.Select(each => each.Parameter).Distinct().Count() != given.Count) return null;

        // One that must be given and is not, PowerShell stops to ask for.
        var askedFor = function.Parameters.Where(parameter => parameter.Written.Items.Any(PowerShellNames.SaysMandatory) && given.All(each => !ReferenceEquals(each.Parameter, parameter)))
            .Select(parameter => new Argument(parameter.Identifier, Opaque.Of(function.Definition.Span, "what PowerShell asks for")));

        return given.Select(each => new Argument(each.Parameter.Identifier,
            each.Value is { } value ? AsTyped(each.Parameter.Type, Expression(value)) : new Literal(function.Definition.Span, LiteralKind.Boolean, true))).Concat(askedFor).ToList();
    }

    private static PowerShellParameter? ParameterNamed(PowerShellFunction function, string asked)
    {
        if (function.Parameters.FirstOrDefault(parameter => parameter.Plain.Equals(asked, StringComparison.OrdinalIgnoreCase) ||
                                                            parameter.Aliases.Contains(asked, StringComparer.OrdinalIgnoreCase)) is { } exact) return exact;

        var starting = function.Parameters.Where(parameter => parameter.Plain.StartsWith(asked, StringComparison.OrdinalIgnoreCase) ||
                                                              parameter.Aliases.Any(alias => alias.StartsWith(asked, StringComparison.OrdinalIgnoreCase))).ToList();
        return starting is [var only] ? only : null;
    }
}
