using System.Globalization;
using System.Numerics;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Turns one script, as PowerShell's own parser gives it, into the IR: the script's own code, each function and class it
/// defines, and each script block, which is code of its own that something else runs.
/// </summary>
/// <remarks>
/// Every rule kept here was seen in Windows PowerShell 5.1. A function gives back whatever its statements put out, so only one
/// whose single output is the last thing it does is said to give that. A block handed to ForEach-Object runs in the scope it is
/// written in, so a variable set there is the one outside. Where what the script does cannot be told - it runs text as code, or
/// reads another script in with a dot - every variable is taken to have been read and changed.
/// </remarks>
internal sealed partial class PowerShellAstReader(PowerShellNode script, PowerShellNames names)
{
    private readonly SourceText _text = new();

    /// <summary>What an output becomes: what a function returns, or what a variable is given.</summary>
    private delegate Stmt Taking(SourceSpan span, Expr value);

    private enum CodeKind { Script, Function, Block, Method }

    /// <summary>The function, block or script being read.</summary>
    private sealed class Code(CodeKind kind, string name, PowerShellNode whole, Code? around)
    {
        public CodeKind Kind => kind;
        public string Name => name;
        public PowerShellNode Whole => whole;

        /// <summary>The function or script a block is written in, however many blocks are between them, or the code itself.</summary>
        public Code Outermost => around is null || kind != CodeKind.Block ? this : around.Outermost;

        /// <summary>Variables other code can read or change while this runs.</summary>
        public HashSet<string> Shared { get; } = new(StringComparer.Ordinal);

        /// <summary>Variables written with a type, which turns whatever they are given into it: [int]$count.</summary>
        public Dictionary<string, IrType> Typed { get; } = new(StringComparer.Ordinal);

        /// <summary>What $_ is called at each place it means something new, the innermost last; nothing where it is a switch's.</summary>
        public Stack<string?> Items { get; } = [];

        /// <summary>Whether each loop or switch around the statement being read is a switch, the innermost first.</summary>
        public Stack<bool> InSwitch { get; } = [];

        /// <summary>How many try statements with a catch the statement being read is inside.</summary>
        public int TriesAround { get; set; }

        /// <summary>The loop return goes round again, in code run once for each thing piped to it.</summary>
        public string? ReturnGoesRound { get; set; }

        /// <summary>Whether it puts out more than its last statement does, so that what a call gives is not known.</summary>
        public bool PutsOutOnTheWay { get; set; }

        /// <summary>Whether an error is passed over: throw is then not the end.</summary>
        public bool PassesErrorsOver { get; set; }

        public IrType Returns { get; init; } = IrType.Unknown;
        public IReadOnlyList<PowerShellParameter> Parameters { get; init; } = [];
    }

    private readonly string _file = script.Span.File;
    private readonly List<IrFunction> _functions = [];
    private readonly List<IrClass> _classes = [];
    private readonly HashSet<string> _blockNames = new(StringComparer.Ordinal);
    private readonly Dictionary<PowerShellNode, Dictionary<string, int>> _uses = new(ReferenceEqualityComparer.Instance);
    private Code _code = new(CodeKind.Script, IrFunction.ModuleBody, script, null);

    public (IReadOnlyList<IrFunction> Functions, IReadOnlyList<IrClass> Classes) ReadScript()
    {
        var parameters = (script.Left?.Inside ?? []).Where(node => node.Kind == "Parameter").Select(node => names.Parameter(node, _file)).ToList();
        var code = new Code(CodeKind.Script, IrFunction.ModuleBody, script, null) { Parameters = parameters };
        _functions.Insert(0, Read(code, script.Span, script, null, null));
        return (_functions, _classes);
    }

    private IrFunction Read(Code code, SourceSpan span, PowerShellNode block, string? owner, string? enclosedBy)
    {
        var before = _code;
        _code = code;

        foreach (var parameter in code.Parameters.Where(parameter => !parameter.Type.IsUnknown)) code.Typed[parameter.Identifier] = parameter.Type;
        foreach (var written in block.WithinItsOwnCode().Where(node => node is { Kind: "AssignmentStatement", Left.Kind: "ConvertExpression" }))
            if (TypedVariable(written.Left!) is var (typed, type)) code.Typed[typed] = type;

        code.PassesErrorsOver = names.SilenceErrors.Contains(_file) || block.WithinItsOwnCode().Any(node => node.Kind == "TrapStatement");
        code.PutsOutOnTheWay = code.Kind == CodeKind.Function &&
            block.Items.Any(named => named.Text == "End" ? PutsOutBeforeItsEnd(named.Inside) : PowerShellOutput.AnyIn(named.Inside, names) || ReturnsAValue(named));

        var body = new List<Stmt>();
        var parameters = code.Parameters.Select(Parameter).ToList();
        if (code.Kind == CodeKind.Block)
        {
            code.Items.Push("$_");
            parameters.Add(new IrParameter(span, "$_", IrType.Unknown));
        }

        body.AddRange(code.Parameters.SelectMany(Requirements));
        if (code.PassesErrorsOver) body.Add(new OpaqueStmt(span, PowerShellForms.ErrorsExpected, [], []));
        foreach (var named in block.Items) body.AddRange(NamedBlock(named));

        if (code.PutsOutOnTheWay && body is not [.., Return or Throw])
        {
            var end = new SourceSpan(_file, span.EndLine, Math.Max(0, span.EndColumn - 1), span.EndLine, span.EndColumn);
            body.Add(new Return(end, Opaque.Of(end, EverythingPutOut)));
        }

        var set = body.SelectMany(statement => IrWalk.Statements([statement])).SelectMany(IrWalk.GivenBy).Concat(parameters.Select(parameter => parameter.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var variable in set.Where(name => name.StartsWith('$')))
        {
            var plain = variable.TrimEnd(IrText.DeclaredAgain)[1..];
            if (names.ReadFromCallers.Contains(plain) || code.Kind == CodeKind.Script && names.SetAcrossScopes.Contains(plain)) code.Shared.Add(variable);
        }

        if (code.Kind == CodeKind.Block) code.Shared.UnionWith(SetForOthers(block, code));

        _code = before;
        return new IrFunction(span, owner is null ? code.Name : code.Name[(owner.Length + 1)..], owner, parameters, code.Returns, body)
        {
            EnclosedBy = enclosedBy,
            OuterNames = [.. code.Shared],
        };
    }

    private const string EverythingPutOut = "everything a function puts out";

    private static bool ReturnsAValue(PowerShellNode block) => block.WithinItsOwnCode().Any(node => node is { Kind: "ReturnStatement", Value: not null });

    /// <summary>The variables a block sets that are used outside it too, in the function or script around it, and so may be that code's.</summary>
    private IEnumerable<string> SetForOthers(PowerShellNode block, Code code)
    {
        var own = code.Parameters.Select(parameter => parameter.Identifier).ToHashSet(StringComparer.Ordinal);
        var (inside, everywhere) = (Uses(block), Uses(code.Outermost.Whole));
        return SetIn(block, intoBlocks: true).Where(name => !own.Contains(name) && everywhere.GetValueOrDefault(name[1..]) > inside.GetValueOrDefault(name[1..]));
    }

    private Dictionary<string, int> Uses(PowerShellNode whole)
    {
        if (_uses.TryGetValue(whole, out var known)) return known;

        var uses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in whole.Within().Where(node => node.Kind == "VariableExpression"))
            uses[PowerShellNames.Unscoped(node.Text)] = uses.GetValueOrDefault(PowerShellNames.Unscoped(node.Text)) + 1;
        return _uses[whole] = uses;
    }

    /// <summary>The plain variables the code in a piece of the script gives a value, as the analyses name them.</summary>
    private HashSet<string> SetIn(PowerShellNode piece, bool intoBlocks)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in piece.WithinItsOwnCode(intoBlocks))
        {
            IEnumerable<string> given = node switch
            {
                { Kind: "AssignmentStatement", Left: { } target } => PowerShellNames.SetBy(target),
                { Kind: "ForEachStatement", Left: { } each } => PowerShellNames.SetBy(each),
                { Kind: "UnaryExpression", Operator: "PlusPlus" or "MinusMinus" or "PostfixPlusPlus" or "PostfixMinusMinus", Value: { } counted } => PowerShellNames.SetBy(counted),
                _ => [],
            };
            set.UnionWith(given.Where(name => !names.IsAutomatic(name)).Select(name => names.Variable(_file, name)));
        }

        return set;
    }

    private (string Variable, IrType Type)? TypedVariable(PowerShellNode converted) =>
        converted is { Type: { Kind: "TypeConstraint", Text: var type }, Value: { Kind: "VariableExpression" } variable } && NameOf(variable) is { } name && !type.Equals("ref", StringComparison.OrdinalIgnoreCase)
            ? (name, names.TypeOf(type))
            : null;

    // ---- Parameters ----

    private IrParameter Parameter(PowerShellParameter parameter)
    {
        Expr? given = parameter.Written.Value is { } value ? AsTyped(parameter.Type, Expression(value)) : null;

        // One left out is $null, or what its type makes of $null: 0, an empty text, or a switch that is off.
        given ??= parameter.IsSwitch ? new Literal(parameter.Written.Span, LiteralKind.Boolean, false) : OfNothing(parameter.Type, parameter.Written.Span);
        var type = parameter.Type.Name == "object" ? IrType.Unknown : parameter.Type;
        return new IrParameter(parameter.Written.Span, parameter.Identifier, type.IsUnknown && !parameter.IsSwitch && IsWalked(parameter) ? IrType.Named(PowerShellForms.WalkedType) : type, given);
    }

    /// <summary>Whether the code goes through a parameter with foreach and never gives it another value, so that it means an array or a list.</summary>
    private bool IsWalked(PowerShellParameter parameter) =>
        !SetIn(_code.Whole, intoBlocks: true).Contains(parameter.Identifier) &&
        _code.Whole.WithinItsOwnCode().Any(node => node is { Kind: "ForEachStatement", Value: { } items } && Unwrapped(items) is { Kind: "VariableExpression" } walked && NameOf(walked) == parameter.Identifier);

    /// <summary>An expression without the pipeline and the brackets around it.</summary>
    private static PowerShellNode Unwrapped(PowerShellNode node) => node switch
    {
        { Kind: "Pipeline", Items: [{ Kind: "CommandExpression" } only] } => Unwrapped(only),
        { Kind: "CommandExpression", Value: { } value } => Unwrapped(value),
        { Kind: "ParenExpression", Inside: [var inner] } => Unwrapped(inner),
        _ => node,
    };

    /// <summary>What a type makes of $null, for the types that never hold it; null for the rest.</summary>
    private static Literal? OfNothing(IrType type, SourceSpan span) => type.Name switch
    {
        "int" or "long" or "short" or "byte" => new Literal(span, LiteralKind.Integer, 0L),
        "float" or "double" or "decimal" => new Literal(span, LiteralKind.Real, 0.0),
        "string" => new Literal(span, LiteralKind.Text, ""),
        "bool" => new Literal(span, LiteralKind.Boolean, false),
        _ => null,
    };

    /// <summary>
    /// What a parameter refuses, as a check at the function's start: one that must be given takes no $null and no empty text or
    /// array, unless it is said to, and [ValidateRange(1, 10)] nothing outside it.
    /// </summary>
    private IEnumerable<Stmt> Requirements(PowerShellParameter parameter)
    {
        // What a parameter holds when it is left out is not checked, so its own words are only what it always holds when that fits them.
        var left = parameter.Written.Value is { } written ? NumberOf(Unwrapped(written)) : null;
        if (!parameter.Mandatory && left is null) yield break;

        bool Says(string attribute) => parameter.Written.Items.Any(said => said.Kind == "Attribute" && said.Text.Equals(attribute, StringComparison.OrdinalIgnoreCase));
        var span = parameter.Written.Span;
        var name = new Name(span, parameter.Identifier);
        var asWritten = "$" + PowerShellNames.Unscoped(parameter.Written.Text);
        var count = new Member(span, name, "Count");
        Expr Number(double number) => number == Math.Floor(number) ? new Literal(span, LiteralKind.Integer, (long)number) : new Literal(span, LiteralKind.Real, number);
        Stmt Refuses(Expr when, string said) => new If(span, when,
            [new Throw(span, new NewObject(span, IrType.Named(PowerShellForms.RefusedArgument), [new Argument(null, new Literal(span, LiteralKind.Text, said))]))], []);

        switch (parameter.Mandatory ? parameter.Type.Name : "")
        {
            case "string" when !Says("AllowEmptyString"):
                yield return Refuses(new Unary(span, UnaryOperator.Not, name), $"`{asWritten}` must be given, and an empty text or $null is refused");
                break;
            case "tuple" when !Says("AllowEmptyCollection") && !Says("AllowNull"):
                yield return Refuses(new Binary(span, BinaryOperator.Equal, count, Number(0)), $"`{asWritten}` must be given, and an empty array or $null is refused");
                break;
            case "?" or "object" when !parameter.IsSwitch && !Says("AllowNull"):
                yield return Refuses(new Binary(span, BinaryOperator.Equal, new Literal(span, LiteralKind.Null, null), name), $"`{asWritten}` must be given, and $null is refused");
                break;
        }

        foreach (var said in parameter.Written.Items.Where(said => said is { Kind: "Attribute", Items.Count: 2 }))
        {
            if (NumberOf(said.Items[0]) is not { } least || NumberOf(said.Items[1]) is not { } most) continue;
            if (!parameter.Mandatory && (left < least || left > most)) continue;

            Expr Outside(Expr measured) => new Binary(span, BinaryOperator.Or, new Binary(span, BinaryOperator.Less, measured, Number(least)), new Binary(span, BinaryOperator.Greater, measured, Number(most)));
            var (from, to) = (least.ToString(CultureInfo.InvariantCulture), most.ToString(CultureInfo.InvariantCulture));
            switch (said.Text.ToLowerInvariant())
            {
                case "validaterange" when parameter.Type.Name is "int" or "long" or "short" or "byte" or "double" or "float" or "decimal":
                    yield return Refuses(Outside(name), $"`{asWritten}` takes only {from} to {to}");
                    break;
                case "validatecount" when parameter.Mandatory && parameter.Type.Name == "tuple":
                    yield return Refuses(Outside(count), $"`{asWritten}` takes only {from} to {to} items");
                    break;
                case "validatelength" when parameter.Mandatory && parameter.Type.Name == "string":
                    yield return Refuses(Outside(new Member(span, name, "Length")), $"`{asWritten}` takes only {from} to {to} characters");
                    break;
            }
        }
    }

    private static double? NumberOf(PowerShellNode node) =>
        node is { Kind: "ConstantExpression", ConstantKind: "whole" or "real" or "decimal" } && double.TryParse(node.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    // ---- Blocks and statements ----

    private IReadOnlyList<Stmt> NamedBlock(PowerShellNode named)
    {
        if (named.Text != "Process")
        {
            var givesItsLast = _code is { Kind: CodeKind.Function, PutsOutOnTheWay: false } && named.Text == "End";
            return Statements(named.Inside, givesItsLast ? (span, value) => new Return(span, value) : null);
        }

        // Run once for each thing piped in, with $_ and the parameters that take what is piped set afresh each time.
        var label = $"what is piped in, from line {named.Span.Line}";
        var item = NewItem();
        var before = _code.ReturnGoesRound;
        _code.ReturnGoesRound = label;
        _code.InSwitch.Push(false);

        var body = new List<Stmt>();
        var piped = _code.Parameters.Where(TakesWhatIsPiped).Select(parameter => parameter.Identifier).ToList();
        if (piped.Count > 0) body.Add(new OpaqueStmt(named.Span, "what is piped in", piped, []));
        body.AddRange(Statements(named.Inside));

        _code.InSwitch.Pop();
        _code.ReturnGoesRound = before;
        _code.Items.Pop();
        return [new Labeled(named.Span, label, [new ForEach(named.Span, new Name(named.Span, item), Opaque.Of(named.Span, PowerShellForms.PipedIn), body, [])])];
    }

    private static bool TakesWhatIsPiped(PowerShellParameter parameter) => parameter.Written.Items.Any(said => said.Kind == "Attribute" &&
        said.Named.Any(named => named.Text.StartsWith("ValueFromPipeline", StringComparison.OrdinalIgnoreCase)));

    /// <summary>A new meaning for $_ - a loop's item, an error a catch takes - with a name of its own where another is still in reach.</summary>
    private string NewItem()
    {
        var name = "$_" + new string(IrText.DeclaredAgain, _code.Items.Count);
        _code.Items.Push(name);
        return name;
    }

    /// <param name="last">What becomes of what the last statement puts out, where something takes it.</param>
    /// <param name="orNothing">Whether a way through that puts nothing out gives $null to it.</param>
    private List<Stmt> Statements(IReadOnlyList<PowerShellNode> statements, Taking? last = null, bool orNothing = false)
    {
        var read = new List<Stmt>();
        for (var at = 0; at < statements.Count; at++)
        {
            var isLast = at == statements.Count - 1;
            Statement(statements[at], read, isLast ? last : null, isLast && orNothing);
        }

        if (orNothing && last is not null && statements.Count == 0) read.Add(last(_code.Whole.Span, new Literal(_code.Whole.Span, LiteralKind.Null, null)));
        return read;
    }

    /// <summary>Whether a run of statements puts something out anywhere but at its end, or its end may put out more than one thing.</summary>
    private bool PutsOutBeforeItsEnd(IReadOnlyList<PowerShellNode> statements)
    {
        for (var at = 0; at < statements.Count - 1; at++)
            if (PowerShellOutput.MayPutOut(statements[at], names)) return true;

        return statements is [.., var last] && last.Kind switch
        {
            "Pipeline" or "CommandExpression" => false,
            "IfStatement" => PowerShellOutput.Blocks(last).Any(block => PutsOutBeforeItsEnd(block.Inside)),
            "SwitchStatement" when ChoosesOne(last) => PowerShellOutput.Blocks(last).Any(block => PutsOutBeforeItsEnd(block.Inside)),
            "TryStatement" => PutsOutBeforeItsEnd(last.Body!.Inside) || last.Items.Any(clause => PutsOutBeforeItsEnd(clause.Body!.Inside)) ||
                              last.Else is { } final && PowerShellOutput.AnyIn(final.Inside, names),
            _ => PowerShellOutput.MayPutOut(last, names),
        };
    }

    private void Statement(PowerShellNode statement, List<Stmt> into, Taking? last = null, bool orNothing = false)
    {
        var span = statement.Span;
        var gives = last is not null && PowerShellOutput.MayPutOut(statement, names);

        void Give(Expr value) => into.Add(gives ? last!(span, value) : new Evaluate(span, value));

        switch (statement.Kind)
        {
            case "Pipeline" when statement.Items is [{ Kind: "CommandExpression" } alone]:
                Statement(alone, into, last, orNothing);
                return;

            // Write-Error stops the function only when it, or the script, says to stop at errors.
            case "Pipeline" when statement.Items is [{ Kind: "Command" } failing] && StopsHere(failing):
                into.Add(new Throw(span, new NewObject(span, IrType.Named("WriteErrorException"), Arguments(failing.Items.Skip(1).ToList()))));
                return;

            // $result | Should -Not -BeNullOrEmpty: a test goes on only where that holds, which is not worked out.
            case "Pipeline" when statement.Items is [.., { Kind: "Command", Items: [{ Text: var tested }, ..] }] && tested.Equals("Should", StringComparison.OrdinalIgnoreCase):
                var about = NamesUsed(statement);
                into.Add(new OpaqueStmt(span, "what a test expects", about.OfType<Name>().Select(name => name.Identifier).Distinct().ToList(), about));
                break;

            case "Pipeline" when statement.Items is [{ Kind: "Command" } command]:
                if (RunsAnything(command)) into.Add(AnythingMayHappen(command));
                else Give(Command(command, isGivenInput: false));
                break;

            case "Pipeline" when !gives && AsALoop(statement) is { } loop:
                into.Add(loop);
                break;

            case "Pipeline":
                Give(Pipeline(statement));
                break;

            // The function ends with an error its own catch can take; whatever called it goes on, as after any error of a command's.
            case "CommandExpression" when statement.Value is { Kind: "InvokeMemberExpression", Target: { Kind: "VariableExpression", Text: var asked }, Member.Text: var ending } &&
                                          asked.Equals("PSCmdlet", StringComparison.OrdinalIgnoreCase) && ending.Equals("ThrowTerminatingError", StringComparison.OrdinalIgnoreCase):
                var error = statement.Value.Items.Select(Expression).ToArray();
                into.Add(_code.TriesAround > 0 ? new Throw(span, error.FirstOrDefault()) : new Return(span, Opaque.Of(span, "an error that ends the function", error)));
                return;

            case "CommandExpression":
                ExpressionStatement(statement.Value!, into, Give);
                break;

            case "AssignmentStatement":
                Assignment(statement, into);
                break;

            case "IfStatement":
                into.Add(IfFrom(statement, 0, last, orNothing));
                return;

            case "SwitchStatement":
                Switch(statement, into, last, orNothing);
                return;

            case "WhileStatement" or "DoWhileStatement":
                into.Add(Labelled(statement, new While(span, Value(statement.Value!), Loop(statement.Body!), [], TestsFirst: statement.Kind == "WhileStatement")));
                break;

            case "DoUntilStatement":
                var until = Value(statement.Value!);
                into.Add(Labelled(statement, new While(span, new Unary(until.Span, UnaryOperator.Not, until), Loop(statement.Body!), [], TestsFirst: false)));
                break;

            case "ForStatement":
                var setup = new List<Stmt>();
                if (statement.Left is { } first) Statement(first, setup);
                var condition = statement.Value is { } test ? Value(test) : null;
                var step = new List<Stmt>();
                if (statement.Right is { } next) Statement(next, step);
                into.Add(Labelled(statement, new For(span, setup, condition, step, Loop(statement.Body!))));
                break;

            case "ForEachStatement":
                var items = Value(statement.Value!);
                var target = NameOf(statement.Left!) ?? names.Variable(_file, PowerShellNames.Unscoped(statement.Left!.Text));
                into.Add(Labelled(statement, new ForEach(span, new Name(statement.Left!.Span, target), items, Loop(statement.Body!), [])));
                break;

            case "TryStatement":
                if (statement.Items.Count > 0) _code.TriesAround++;
                var attempted = Statements(statement.Body!.Inside, last, orNothing);
                if (statement.Items.Count > 0) _code.TriesAround--;
                var handlers = statement.Items.Select(clause =>
                {
                    var error = NewItem();
                    var handled = Statements(clause.Body!.Inside, last, orNothing);
                    _code.Items.Pop();
                    return new Handler(clause.Span, clause.Items.SelectMany(Caught).ToList(), error, handled);
                }).ToList();
                into.Add(new Try(span, attempted, handlers, [], statement.Else is { } always ? Statements(always.Inside) : []));
                return;

            case "ReturnStatement":
                Leaving(statement, into);
                return;

            case "BreakStatement":
                into.Add(new Break(span, statement.Value?.Text));
                return;

            // continue in a switch goes on to the next thing the switch was given, which for one thing ends the switch.
            case "ContinueStatement":
                into.Add(statement.Value is null && _code.InSwitch.TryPeek(out var inSwitch) && inSwitch ? new Break(span) : new Continue(span, statement.Value?.Text));
                return;

            case "ThrowStatement":
                Thrown(statement, into);
                return;

            case "ExitStatement":
                into.Add(new Throw(span, new NewObject(span, IrType.Named("exit"), statement.Value is { } code ? [new Argument(null, Value(code))] : [])));
                return;

            case "FunctionDefinition":
                Function(statement);
                break;

            case "TypeDefinition":
                Class(statement);
                break;

            // It runs at any error, wherever in the function, so what it sets can change anywhere.
            case "TrapStatement":
                var changed = SetIn(statement, intoBlocks: true);
                _code.Shared.UnionWith(changed);
                into.Add(new OpaqueStmt(span, "a trap", [.. changed], NamesUsed(statement)));
                break;

            case "ParamBlock" or "UsingStatement" or "Attribute" or "TypeConstraint":
                break;

            default:
                into.Add(new OpaqueStmt(span, statement.Kind, [.. SetIn(statement, intoBlocks: true)], NamesUsed(statement)));
                break;
        }

        if (orNothing && !gives && last is not null) into.Add(last(span, new Literal(span, LiteralKind.Null, null)));
    }

    private bool StopsHere(PowerShellNode command)
    {
        if (_code.PassesErrorsOver || command.Items is not [{ Text: var name }, ..] || !name.Equals("Write-Error", StringComparison.OrdinalIgnoreCase) || names.Defines(name)) return false;

        for (var at = 1; at < command.Items.Count; at++)
            if (command.Items[at] is { Kind: "CommandParameter", Text: var said } asked && (said.StartsWith("ErrorA", StringComparison.OrdinalIgnoreCase) || said.Equals("EA", StringComparison.OrdinalIgnoreCase)))
                return (asked.Value ?? (at + 1 < command.Items.Count ? command.Items[at + 1] : null))?.Text.Equals("Stop", StringComparison.OrdinalIgnoreCase) == true;

        return names.StopsAtErrors;
    }

    /// <summary>The exceptions a catch names. PowerShell takes an argument its parameter refuses by the error behind it as well.</summary>
    private static IEnumerable<string> Caught(PowerShellNode type) =>
        type.Text.EndsWith("ValidationMetadataException", StringComparison.OrdinalIgnoreCase) ? [type.Text, PowerShellForms.RefusedArgument] : [type.Text];

    private Stmt Labelled(PowerShellNode statement, Stmt loop) => statement.Label is { } label ? new Labeled(statement.Span, label, [loop]) : loop;

    private List<Stmt> Loop(PowerShellNode body)
    {
        _code.InSwitch.Push(false);
        var read = Statements(body.Inside);
        _code.InSwitch.Pop();
        return read;
    }

    private void ExpressionStatement(PowerShellNode value, List<Stmt> into, Action<Expr> give)
    {
        switch (value)
        {
            case { Kind: "UnaryExpression", Operator: "PlusPlus" or "PostfixPlusPlus" or "MinusMinus" or "PostfixMinusMinus", Value: { } counted }:
                into.Add(Given(value.Span, counted, new Literal(value.Span, LiteralKind.Integer, 1L), value.Operator.EndsWith("PlusPlus", StringComparison.Ordinal) ? BinaryOperator.Add : BinaryOperator.Subtract));
                break;

            case { Kind: "ConvertExpression", Type.Text: var type, Value: { } discarded } when type.ToLowerInvariant() is "void" or "system.void":
                ExpressionStatement(discarded, into, inner => into.Add(new Evaluate(value.Span, inner)));
                break;

            case { Kind: "ParenExpression", Inside: [{ Kind: "AssignmentStatement" } assignment] }:
                Assignment(assignment, into);
                if (assignment.Left is { Kind: "VariableExpression" } set) give(Expression(set));
                break;

            default:
                give(Expression(value));
                break;
        }
    }

    private Stmt IfFrom(PowerShellNode choice, int at, Taking? last, bool orNothing)
    {
        var condition = Value(choice.Items[at]);
        var then = Statements(choice.Items[at + 1].Inside, last, orNothing);

        IReadOnlyList<Stmt> otherwise = at + 2 < choice.Items.Count ? [IfFrom(choice, at + 2, last, orNothing)]
            : choice.Else is { } last1 ? Statements(last1.Inside, last, orNothing)
            : orNothing && last is not null ? [last(choice.Span, new Literal(choice.Span, LiteralKind.Null, null))]
            : [];

        var span = at == 0 ? choice.Span : new SourceSpan(_file, condition.Span.Line, condition.Span.Column, choice.Span.EndLine, choice.Span.EndColumn);
        return new If(span, condition, then, otherwise);
    }

    /// <summary>
    /// Whether a switch certainly runs one of its blocks at most: its tests are different values written out, and what it is given
    /// is one thing. Given an array it goes through every item, and a test that is a pattern or an expression can match beside another.
    /// </summary>
    private bool ChoosesOne(PowerShellNode choice)
    {
        if (choice.Flags is not ("None" or "Exact" or "CaseSensitive" or "Exact, CaseSensitive") || !IsOneThing(choice.Value!)) return false;

        var seen = new HashSet<string>(choice.Flags.Contains("CaseSensitive", StringComparison.Ordinal) ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        for (var at = 0; at < choice.Items.Count; at += 2)
            if (choice.Items[at] is not { Kind: "StringConstantExpression" or "ConstantExpression" } test || !seen.Add(test.Text)) return false;
        return true;
    }

    /// <summary>Whether a value is certainly one thing rather than an array: a text, a number, or a variable with a type that only holds one.</summary>
    private bool IsOneThing(PowerShellNode value) => Unwrapped(value) switch
    {
        { Kind: "StringConstantExpression" or "ConstantExpression" or "ExpandableStringExpression" } => true,
        { Kind: "ConvertExpression", Type.Text: var type } => HoldsOneThing(names.TypeOf(type)),
        { Kind: "VariableExpression" } held => NameOf(held) is { } name && _code.Typed.TryGetValue(name, out var type) && HoldsOneThing(type),
        { Kind: "BinaryExpression", Operator: "Rem" or "Minus" or "Divide" } => true,
        _ => false,
    };

    private static bool HoldsOneThing(IrType type) => type.Name is "int" or "long" or "short" or "byte" or "float" or "double" or "decimal" or "bool" or "string";

    private void Switch(PowerShellNode choice, List<Stmt> into, Taking? last, bool orNothing)
    {
        var chosen = ChoosesOne(choice);
        var subject = Value(choice.Value!);

        // Where it may go round several times, what one block set can be there as another runs.
        var maySet = chosen ? [] : PowerShellOutput.Blocks(choice).SelectMany(block => ChangedIn(block)).Distinct(StringComparer.Ordinal).ToList();
        void Forget(List<Stmt> statements)
        {
            if (maySet.Count > 0) statements.Add(new OpaqueStmt(choice.Span, "each thing a switch is given", maySet, []));
        }

        _code.InSwitch.Push(true);
        _code.Items.Push(null);
        var cases = new List<SwitchCase>();
        for (var at = 0; at < choice.Items.Count; at += 2)
        {
            var test = Expression(choice.Items[at]);
            cases.Add(new SwitchCase([chosen ? test : Opaque.Of(test.Span, "whether a switch's test matches", test)], Case(choice.Items[at + 1]), FallsThrough: false));
        }

        if (choice.Else is { } otherwise) cases.Add(new SwitchCase([], Case(otherwise), FallsThrough: false));
        else if (chosen && orNothing && last is not null) cases.Add(new SwitchCase([], [last(choice.Span, new Literal(choice.Span, LiteralKind.Null, null))], FallsThrough: false));
        _code.Items.Pop();
        _code.InSwitch.Pop();

        List<Stmt> Case(PowerShellNode block)
        {
            var body = new List<Stmt>();
            Forget(body);
            body.AddRange(Statements(block.Inside, chosen ? last : null, chosen && orNothing));
            return body;
        }

        into.Add(Labelled(choice, new Ir.Switch(choice.Span, chosen ? subject : Opaque.Of(subject.Span, "each thing a switch is given", subject), cases)
        {
            Strict = choice.Flags.Contains("CaseSensitive", StringComparison.Ordinal),
        }));
        Forget(into);
    }

    /// <summary>The variables a block can change: those it sets, and those it calls a method on or writes into that the code around sets itself.</summary>
    private IEnumerable<string> ChangedIn(PowerShellNode block)
    {
        var own = SetIn(_code.Whole, intoBlocks: true);
        own.UnionWith(_code.Parameters.Select(parameter => parameter.Identifier));

        var written = block.WithinItsOwnCode(intoBlocks: true).Select(node => node switch
        {
            { Kind: "InvokeMemberExpression", Target: { Kind: "VariableExpression" } target } => target,
            { Kind: "AssignmentStatement", Left: { Kind: "MemberExpression" or "IndexExpression", Target: { Kind: "VariableExpression" } target } } => target,
            _ => null,
        }).OfType<PowerShellNode>().Select(NameOf).OfType<string>().Where(own.Contains);
        return SetIn(block, intoBlocks: true).Concat(written);
    }

    private void Leaving(PowerShellNode leave, List<Stmt> into)
    {
        var value = leave.Value is { } given ? Value(given) : null;

        if (_code.ReturnGoesRound is { } round)
        {
            if (value is not null) into.Add(new Evaluate(leave.Span, value));
            into.Add(new Continue(leave.Span, round));
            return;
        }

        switch (_code.Kind)
        {
            // What a script returns goes where its other output does.
            case CodeKind.Script:
                if (value is not null) into.Add(new Evaluate(leave.Span, value));
                into.Add(new Return(leave.Span, null));
                break;

            case CodeKind.Method when value is not null:
                into.Add(new Return(leave.Span, _code.Returns.IsUnknown ? value : AsTyped(_code.Returns, value)));
                break;

            case CodeKind.Function when _code.PutsOutOnTheWay:
                into.Add(new Return(leave.Span, value is null ? Opaque.Of(leave.Span, EverythingPutOut) : Opaque.Of(leave.Span, EverythingPutOut, value)));
                break;

            default:
                into.Add(new Return(leave.Span, value));
                break;
        }
    }

    /// <summary>throw stops the function, unless the script says to go on after errors or has a trap that does.</summary>
    private void Thrown(PowerShellNode thrown, List<Stmt> into)
    {
        var said = thrown.Value is { } value ? Value(value) : null;
        if (_code.PassesErrorsOver)
        {
            into.Add(new OpaqueStmt(thrown.Span, "an error that may be passed over", [], said is null ? [] : [said]));
            return;
        }

        // Anything but an exception is made the message of one: throw "No marks".
        into.Add(new Throw(thrown.Span, said is null or Name or NewObject or Call or Member ? said : new NewObject(thrown.Span, IrType.Named("RuntimeException"), [new Argument(null, said)])));
    }

    // ---- Assigning ----

    private void Assignment(PowerShellNode assignment, List<Stmt> into)
    {
        var (span, target, right) = (assignment.Span, assignment.Left!, assignment.Right!);
        if (assignment.Operator != "Equals")
        {
            var value = Value(right);
            into.Add(CompoundOf(assignment.Operator) is { } op
                ? Given(span, target, value, op)
                : new OpaqueStmt(span, "a value given where there is none", [.. PowerShellNames.SetBy(target).Select(name => names.Variable(_file, name))], [value]));
            return;
        }

        switch (right.Kind)
        {
            // $grade = if ($mark -ge 50) { 'pass' } else { 'fail' }: what the block that runs puts out.
            case "IfStatement" or "TryStatement" when !PutsOutBeforeItsEnd([right]):
            case "SwitchStatement" when ChoosesOne(right) && !PutsOutBeforeItsEnd([right]):
                Statement(right, into, (_, value) => Given(span, target, value), orNothing: true);
                break;

            case "Pipeline" or "CommandExpression" or "AssignmentStatement":
                into.Add(Given(span, target, Value(right)));
                break;

            default:
                Statement(right, into);
                into.Add(Given(span, target, Opaque.Of(right.Span, "what a statement puts out")));
                break;
        }
    }

    private static BinaryOperator? CompoundOf(string op) => op switch
    {
        "PlusEquals" => BinaryOperator.Add,
        "MinusEquals" => BinaryOperator.Subtract,
        "MultiplyEquals" => BinaryOperator.Multiply,
        "DivideEquals" => BinaryOperator.Divide,
        "RemainderEquals" => BinaryOperator.Modulo,
        _ => null,
    };

    /// <summary>A target given a value, or - with <paramref name="compound"/> - what it held joined with one.</summary>
    private Stmt Given(SourceSpan span, PowerShellNode target, Expr value, BinaryOperator? compound = null)
    {
        while (target is { Kind: "ConvertExpression" or "AttributedExpression", Value: { } inner }) target = inner;
        if (target is { Kind: "ParenExpression", Inside: [{ Kind: "Pipeline", Items: [{ Value: { } held }] }] }) target = held;

        switch (target.Kind)
        {
            case "VariableExpression":
                if (NameOf(target) is not { } name) return new Evaluate(span, value);

                var variable = new Name(target.Span, name);
                if (!_code.Typed.TryGetValue(name, out var type)) return new Assign(span, variable, value, compound);

                var fits = compound is null || type.Name is "int" or "long" && value is Literal { Kind: LiteralKind.Integer } && compound is not BinaryOperator.Divide;
                return fits
                    ? new Assign(span, variable, compound is null ? AsTyped(type, value) : value, compound)
                    : new Assign(span, variable, new Cast(span, type, new Binary(span, compound!.Value, variable, value)));

            case "MemberExpression" or "IndexExpression" when Expression(target) is (Ir.Member or ElementAccess) and var place:
                return new Assign(span, place, value, compound);

            default:
                return new OpaqueStmt(span, "several values given at once", [.. PowerShellNames.SetBy(target).Where(set => !names.IsAutomatic(set)).Select(set => names.Variable(_file, set))], [value]);
        }
    }

    /// <summary>A value turned into a type, or the value itself where it is one of that type written out.</summary>
    private static Expr AsTyped(IrType type, Expr value)
    {
        if (type.IsUnknown || type.Name == "object") return value;

        return (type.Name, value) switch
        {
            ("int" or "long", Literal { Kind: LiteralKind.Integer }) or ("float" or "double" or "decimal", Literal { Kind: LiteralKind.Real }) or
                ("string", Literal { Kind: LiteralKind.Text } or Opaque { What: "formatted text" or PowerShellForms.TypedText }) or ("bool", Literal { Kind: LiteralKind.Boolean }) or
                ("tuple", CollectionLiteral { Kind: CollectionKind.Tuple }) or ("Dictionary", CollectionLiteral { Kind: CollectionKind.Dictionary }) => value,
            (_, Literal { Kind: LiteralKind.Null }) when OfNothing(type, value.Span) is { } made => made,
            (_, NewObject made) when made.Type.Name == type.Name => value,
            _ => new Cast(value.Span, type, value),
        };
    }

    // ---- Functions, blocks and classes ----

    private void Function(PowerShellNode definition)
    {
        var parameters = (definition.Items.Count > 0 ? definition.Items : definition.Body!.Left?.Inside.Where(node => node.Kind == "Parameter").ToList() ?? [])
            .Select(node => names.Parameter(node, _file)).ToList();
        var code = new Code(CodeKind.Function, PowerShellNames.Unscoped(definition.Text), definition, _code) { Parameters = parameters };
        _functions.Add(Read(code, definition.Span, definition.Body!, null, _code.Name));
    }

    private Expr Block(PowerShellNode expression)
    {
        var block = expression.Inside[0];
        var name = $"{PowerShellForms.BlockName} {expression.Span.Line}";
        for (var again = 2; !_blockNames.Add(name); again++) name = $"{PowerShellForms.BlockName} {expression.Span.Line} ({again})";

        var parameters = (block.Left?.Inside ?? []).Where(node => node.Kind == "Parameter").Select(node => names.Parameter(node, _file)).ToList();
        _functions.Add(Read(new Code(CodeKind.Block, name, expression, _code) { Parameters = parameters }, expression.Span, block, null, _code.Name));
        return Opaque.Of(expression.Span, "lambda expression");
    }

    private void Class(PowerShellNode definition)
    {
        if (!definition.Flags.Contains("Class", StringComparison.Ordinal)) return;

        var name = names.Class(definition.Text) ?? definition.Text;
        var before = _code;
        _code = new Code(CodeKind.Method, name, definition, null);
        var fields = definition.Items.Where(member => member.Kind == "PropertyMember").Select(member =>
            new IrField(member.Span, names.Member(member.Text), member.Type is { } type ? names.TypeOf(type.Text) : IrType.Unknown, member.Value is { } value ? Expression(value) : null, member.Is("static"))).ToList();

        var methods = definition.Items.Where(member => member is { Kind: "FunctionMember", Body: not null }).Select(member =>
        {
            var returns = member.Type is { } type ? type.Text.ToLowerInvariant() is "void" or "system.void" ? IrType.Nothing : names.TypeOf(type.Text) : IrType.Unknown;
            var method = member.Is("constructor") ? name : names.Member(member.Text);
            var body = member.Body!.Kind == "FunctionDefinition" ? member.Body.Body! : member.Body;
            var code = new Code(CodeKind.Method, $"{name}.{method}", member, null)
            {
                Parameters = member.Items.Select(node => names.Parameter(node, _file)).ToList(),
                Returns = returns.Name == "object" ? IrType.Unknown : returns,
            };
            return Read(code, member.Span, body, name, null) with { IsStatic = member.Is("static"), IsConstructor = member.Is("constructor") };
        }).ToList();

        _code = before;
        _classes.Add(new IrClass(definition.Span, name, definition.Named.Select(made => names.Class(made.Text) ?? made.Text).ToList(), fields, methods));
    }
}
