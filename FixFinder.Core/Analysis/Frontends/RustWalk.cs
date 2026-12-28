using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Goes through a Rust expression and every expression in it, closures' bodies and blocks' statements too.</summary>
internal static partial class RustWalk
{
    [GeneratedRegex(@"(?<!\{)\{(?<name>[A-Za-z_]\w*)[^{}]*\}")]
    private static partial Regex NameInText();

    /// <summary>The variables a text with places in it names itself, as in <c>"{total} of {count:>3}"</c>.</summary>
    public static IEnumerable<string> NamesInText(string text) => NameInText().Matches(text).Select(named => named.Groups["name"].Value);

    public static IEnumerable<RustExpr> Within(RustExpr? expression)
    {
        if (expression is null) yield break;

        var waiting = new Stack<RustExpr>([expression]);
        while (waiting.Count > 0)
        {
            var next = waiting.Pop();
            yield return next;
            foreach (var part in Parts(next).Reverse()) waiting.Push(part);
        }
    }

    private static IEnumerable<RustExpr> Parts(RustExpr expression) => (expression switch
    {
        RustUnary unary => [unary.Operand],
        RustBinary binary => [binary.Left, binary.Right],
        RustAssign assign => [assign.Target, assign.Value],
        RustCast cast => [cast.Value],
        RustRange range => [range.Low, range.High],
        RustCall call => [call.Callee, .. call.Arguments],
        RustMethodCall call => [call.Target, .. call.Arguments],
        RustField field => [field.Target],
        RustIndex element => [element.Target, element.Key],
        RustTry attempt => [attempt.Value],
        RustTuple tuple => tuple.Items,
        RustList list => list.Items,
        RustRepeated repeated => [repeated.Value, repeated.Count],
        RustMade made => [.. made.Fields.Select(field => field.Value), made.Rest],
        RustClosure closure => [closure.Body],
        RustBlock block => [.. block.Statements.SelectMany(Parts), block.Value],
        RustLetCondition let => [let.Value],
        RustIf branch => [branch.Condition, branch.Then, branch.Else],
        RustMatch match => [match.Subject, .. match.Arms.SelectMany(arm => new[] { arm.Guard, arm.Body })],
        RustLoop loop => [loop.Body],
        RustWhile loop => [loop.Condition, loop.Body],
        RustFor loop => [loop.Items, loop.Body],
        RustBreak leaving => [leaving.Value],
        RustReturn back => [back.Value],
        RustOnlySometimes sometimes => [sometimes.Inner],
        RustMacro macro => [.. macro.Arguments ?? [], .. macro.NamesWithin, macro.Guard],
        _ => (IEnumerable<RustExpr?>)[],
    }).OfType<RustExpr>();

    private static IEnumerable<RustExpr?> Parts(RustStatement statement) => statement switch
    {
        RustLet let => [let.Value, let.Otherwise],
        RustDo done => [done.Value],
        _ => [],
    };

    /// <summary>The names a pattern gives what it meets.</summary>
    public static IEnumerable<RustBinding> Bindings(RustPattern pattern) => pattern switch
    {
        RustBinding { Within: { } within } named => Bindings(within).Prepend(named),
        RustBinding named => [named],
        RustReferencePattern reference => Bindings(reference.Inner),
        RustTuplePattern tuple => tuple.Items.SelectMany(Bindings),
        RustSlicePattern slice => slice.Items.SelectMany(Bindings),
        RustVariantPattern variant => variant.Items.SelectMany(Bindings),
        RustFieldsPattern fields => fields.Fields.SelectMany(field => Bindings(field.Pattern)),
        RustEitherPattern either => Bindings(either.Options[0]),
        _ => [],
    };
}
