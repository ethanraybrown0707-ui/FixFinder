using System.Globalization;
using System.Runtime.CompilerServices;
using FixFinder.Core.Analysis.Flow;

namespace FixFinder.Core.Analysis.Ir;

/// <summary>Writes IR and control-flow graphs as short readable text, for tests, logs and messages.</summary>
public static class IrText
{
    /// <summary>
    /// The mark a reader adds to a variable's name when the name is declared again while an outer variable of that name is
    /// still in reach - the parameter options of a function written inside another that has a parameter options becomes
    /// options' - so that the IR keeps the two apart. The JavaScript, C and Go readers add it; no language FixFinder reads
    /// lets a name end with it, so taking it away gives back the name the program wrote.
    /// </summary>
    public const char DeclaredAgain = '\'';

    /// <summary>What JavaScript's for (const name in object) goes through: none, where the object is null or undefined.</summary>
    public const string ObjectsNames = "the names in an object";

    /// <summary>What Swift's and Kotlin's ages.keys gives: each key the map has.</summary>
    public const string KeysOfAMap = "the keys of a map";

    /// <summary>
    /// Expressions kept with their own text, by a reader whose language has words of its own for what every other writes the
    /// same way: PowerShell's -gt, [int] and Get-Area 3 4. One an analysis makes, or changes, is nowhere in the program and is not here.
    /// </summary>
    private static readonly ConditionalWeakTable<Expr, string> OwnText = [];
    private static volatile bool _anyOwnText;

    /// <summary>The expression, which <see cref="AsWritten(Expr)"/> writes from now on as the program does.</summary>
    internal static Expr Keeping(Expr expression, string text)
    {
        _anyOwnText = true;
        OwnText.TryAdd(expression, text);
        return expression;
    }

    /// <summary>The text an expression was given to be shown as, or null where it was given none.</summary>
    internal static string? Kept(Expr expression) => _anyOwnText && OwnText.TryGetValue(expression, out var text) ? text : null;

    public static string Of(Expr expression) => Write(expression, nested: false, written: false);

    /// <summary>
    /// An expression for a person to read: as <see cref="Of(Expr)"/> writes it, but with each variable by the name its program
    /// gives it - see <see cref="AsWritten(string)"/>.
    /// </summary>
    public static string AsWritten(Expr expression) => Write(expression, nested: false, written: true);

    /// <summary>
    /// A variable's name for a person to read: the name the program wrote, without the <see cref="DeclaredAgain"/> marks the
    /// IR's own name may carry - options'' is shown as options, as the program wrote it. The IR's name stays what every
    /// analysis goes by; this is only for what is shown.
    /// </summary>
    public static string AsWritten(string name) => name.TrimEnd(DeclaredAgain);

    private static string Write(Expr expression, bool nested, bool written) =>
        written && _anyOwnText && OwnText.TryGetValue(expression, out var own)
            ? Grouped(own, nested && !own.StartsWith('(') && expression is Binary or Unary or Cast or Conditional or AssignValue or Call { Callee: Name })
            : WriteInAxiomsWords(expression, nested, written);

    private static string WriteInAxiomsWords(Expr expression, bool nested, bool written) => expression switch
    {
        Literal { Kind: LiteralKind.Text } text => $"\"{text.Value}\"",
        Literal { Kind: LiteralKind.Character } character => $"'{character.Value}'",
        Literal { Kind: LiteralKind.Null, Nothing: NothingKind.Undefined } => "undefined",
        Literal { Kind: LiteralKind.Null } => "null",
        Literal { Kind: LiteralKind.Boolean, Value: bool flag } => flag ? "true" : "false",
        Literal literal => Convert.ToString(literal.Value, CultureInfo.InvariantCulture) ?? "",
        Name name => written ? AsWritten(name.Identifier) : name.Identifier,
        Unary unary => Symbol(unary.Operator) + Write(unary.Operand, nested: true, written),
        Binary binary => Grouped($"{Write(binary.Left, true, written)} {Symbol(binary.Operator)} {Write(binary.Right, true, written)}", nested),
        Conditional choice when written && AsShortened(choice) is var (shortened, isAChain) => Grouped(shortened, nested && !isAChain),
        Conditional choice => Grouped($"{Write(choice.Test, true, written)} ? {Write(choice.WhenTrue, true, written)} : {Write(choice.WhenFalse, true, written)}", nested),
        Call call => $"{Write(call.Callee, true, written)}({Arguments(call.Arguments, written)})",
        Member member => $"{Write(member.Target, true, written)}.{member.MemberName}",
        ElementAccess element => $"{Write(element.Target, true, written)}[{Write(element.Key, false, written)}]",
        Slice slice => $"{Write(slice.Target, true, written)}[{Optional(slice.Lower, written)}:{Optional(slice.Upper, written)}{(slice.Step is null ? "" : ":" + Write(slice.Step, false, written))}]",
        NewObject created => $"new {created.Type}({Arguments(created.Arguments, written)})",
        Cast cast => $"({cast.Type}) {Write(cast.Value, true, written)}",
        CollectionLiteral { Kind: CollectionKind.Dictionary } dictionary =>
            "{" + string.Join(", ", dictionary.Keys!.Zip(dictionary.Items, (k, v) => $"{Write(k, false, written)}: {Write(v, false, written)}")) + "}",
        CollectionLiteral collection => collection.Kind switch
        {
            CollectionKind.Tuple => $"({string.Join(", ", collection.Items.Select(item => Write(item, false, written)))})",
            CollectionKind.Set or CollectionKind.Array => "{" + string.Join(", ", collection.Items.Select(item => Write(item, false, written))) + "}",
            _ => $"[{string.Join(", ", collection.Items.Select(item => Write(item, false, written)))}]",
        },
        // A value the analysis holds under a name of its own, to use it twice, is read as the value.
        AssignValue { Target: Name { Identifier: var held }, Value: var value } when written && MadeNames.IsMade(held) => Write(value, nested, written),
        AssignValue { Target: var given, Value: Opaque { What: Opaque.SetByTheCall } } when written => Write(given, nested, written),
        AssignValue assigned => Grouped($"{Write(assigned.Target, true, written)} := {Write(assigned.Value, true, written)}", nested),
        MoreItems more => $"more({Write(more.Items, false, written)})",
        NextItem next => $"next({Write(next.Items, false, written)})",
        Opaque { What: ObjectsNames, Parts: [var walked] } when written => Write(walked, nested, written),
        Opaque { What: GoForms.InAnInterface or GoForms.PerhapsInAnInterface, Parts: [var kept] } => Write(kept, nested, written),
        Opaque { Constant: { } named } => named,
        Opaque { What: "instanceof" or "is pattern", AsksFor: { } type, Parts: [var tested, ..] } test =>
            Grouped($"{Write(tested, true, written)} {(test.What == "instanceof" ? "instanceof" : "is")} {type}", nested),
        Opaque { What: "typeof", Parts: [var asked] } => Grouped($"typeof {Write(asked, true, written)}", nested),
        Opaque opaque => $"<{opaque.What}>",
        _ => expression.GetType().Name,
    };

    /// <summary>
    /// a ?? b and a?.b as the program writes them: the reader keeps each as a test for nothing, whose span is the whole
    /// expression's, with a name of the reader's own for a value it would otherwise work out twice.
    /// </summary>
    private static (string Text, bool IsAChain)? AsShortened(Conditional choice)
    {
        if (choice.Test is not Binary { Operator: BinaryOperator.NotEqual, Right: Literal { Kind: LiteralKind.Null } } test || test.Span != choice.Span) return null;

        var (value, again) = test.Left is AssignValue { Target: var held, Value: var worked } ? (worked, held) : (test.Left, test.Left);
        var (first, name, whenThere) = (Write(value, nested: true, written: true), Write(again, nested: true, written: true), Write(choice.WhenTrue, nested: true, written: true));
        if (whenThere == name) return ($"{first} ?? {Write(choice.WhenFalse, nested: true, written: true)}", false);
        if (!whenThere.StartsWith(name, StringComparison.Ordinal) || choice.WhenFalse is not Literal { Kind: LiteralKind.Null }) return null;

        var rest = whenThere[name.Length..];
        return (rest.StartsWith('.') ? $"{first}?{rest}" : $"{first}?.{rest}", true);
    }

    private static string Grouped(string text, bool nested) => nested ? $"({text})" : text;

    private static string Optional(Expr? expression, bool written) => expression is null ? "" : Write(expression, false, written);

    private static string Arguments(IReadOnlyList<Argument> arguments, bool written) =>
        string.Join(", ", arguments.Select(a => a.Name is null ? Write(a.Value, false, written) : $"{a.Name}={Write(a.Value, false, written)}"));

    public static string Symbol(BinaryOperator op) => op switch
    {
        BinaryOperator.Add => "+",
        BinaryOperator.Subtract => "-",
        BinaryOperator.Multiply => "*",
        BinaryOperator.Divide => "/",
        BinaryOperator.FloorDivide => "//",
        BinaryOperator.Modulo => "%",
        BinaryOperator.Power => "**",
        BinaryOperator.Equal => "==",
        BinaryOperator.NotEqual => "!=",
        BinaryOperator.Less => "<",
        BinaryOperator.LessOrEqual => "<=",
        BinaryOperator.Greater => ">",
        BinaryOperator.GreaterOrEqual => ">=",
        BinaryOperator.And => "and",
        BinaryOperator.Or => "or",
        BinaryOperator.BitAnd => "&",
        BinaryOperator.BitOr => "|",
        BinaryOperator.BitXor => "^",
        BinaryOperator.ShiftLeft => "<<",
        BinaryOperator.ShiftRight => ">>",
        BinaryOperator.In => "in",
        BinaryOperator.NotIn => "not in",
        BinaryOperator.Is => "is",
        BinaryOperator.IsNot => "is not",
        BinaryOperator.MatrixMultiply => "@",
        _ => op.ToString(),
    };

    private static string Symbol(UnaryOperator op) => op switch
    {
        UnaryOperator.Negate => "-",
        UnaryOperator.Plus => "+",
        UnaryOperator.Not => "not ",
        _ => "~",
    };

    public static string Of(Instruction instruction) => instruction switch
    {
        AssignInstruction assign => $"{Of(assign.Target)} = {Of(assign.Value)}",
        EvaluateInstruction evaluate => Of(evaluate.Value),
        DeclareInstruction declare => $"declare {declare.Variable}: {declare.Type}",
        ForgetInstruction forget => $"forget {string.Join(", ", forget.Names)}",
        ReleaseInstruction release => $"release {Of(release.Resource)}",
        _ => instruction.GetType().Name,
    };

    public static string Of(Terminator terminator) => terminator switch
    {
        Jump jump => $"goto B{jump.Target}",
        Branch branch => $"if {Of(branch.Condition)} then B{branch.WhenTrue} else B{branch.WhenFalse}",
        Leave leave => leave.Value is null ? "return" : $"return {Of(leave.Value)}",
        Raise raise => raise.Exception is null ? "raise" : $"raise {Of(raise.Exception)}",
        Finish => "end",
        _ => terminator.GetType().Name,
    };

    /// <summary>One line per block: its instructions, how it ends, and where exceptions from it go.</summary>
    public static string Of(ControlFlowGraph graph) => string.Join("\n", graph.Blocks.Select(block =>
        $"B{block.Id}{(block.IsLoopHead ? "*" : "")}: " +
        string.Concat(block.Instructions.Select(i => Of(i) + "; ")) +
        (block.Terminator is { } end ? Of(end) : "(open)") +
        (block.ExceptionTargets.Count > 0 ? $" ! {string.Join(",", block.ExceptionTargets.Select(t => "B" + t))}" : "")));
}
