using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// Text from outside in a Bash script: what someone types for read, and what the script is given, followed to eval and bash -c, which run
/// it as Bash, and to the SQL given to sqlite3, mysql and psql.
/// </summary>
/// <remarks>
/// Text put in quotes stays one word of the command it is given to and is never run, so only text that is read as code again is said.
/// A value a test has asked about - by a pattern, in a case, or by a command such as grep - is not followed past the test, whichever way
/// it came out, and neither is one some of which was replaced, as either may be how the script makes it safe.
/// </remarks>
internal sealed partial class Taint
{
    private bool IsBash => Language == SourceLanguage.Bash;

    private static bool IsAPlace(string name) => name is ['$', >= '1' and <= '9', ..];

    /// <summary>What the script itself was given: $1 in its own code, and in what it runs in a shell of its own.</summary>
    private Origin? GivenToTheScript(IrFunction function, Name place, IReadOnlyDictionary<string, HashSet<Origin>> state) =>
        IsAPlace(place.Identifier) && !state.ContainsKey(place.Identifier) && function.Name == IrFunction.ModuleBody
            ? new Origin($"given to the script as `{place.Identifier}`", place.Span) : null;

    private HashSet<Origin>? BashCarried(IrFunction function, Expr expression, IReadOnlyDictionary<string, HashSet<Origin>> state) => expression switch
    {
        Name place when GivenToTheScript(function, place, state) is { } given => [given],
        Opaque { What: BashForms.EveryGiven } all => function.Name == IrFunction.ModuleBody ? [new Origin($"given to the script as `{IrText.Kept(all) ?? "$@"}`", all.Span)] : [],
        Opaque { What: BashForms.Joined or BashForms.NoNumber } joined => Union(function, joined.Parts, state),

        // What one of the script's own functions gives back is how it ended.
        Call or Member => [],
        _ => null,
    };

    /// <summary>The variables a test asks after, none of which is followed past it.</summary>
    private static IEnumerable<string> BashSettles(Expr condition) => condition switch
    {
        Unary { Operator: UnaryOperator.Not, Operand: var denied } => BashSettles(denied),
        Binary { Operator: BinaryOperator.And or BinaryOperator.Or } both => BashSettles(both.Left).Concat(BashSettles(both.Right)),

        // Whether it is empty says nothing of what it holds.
        Binary { Left: Literal { Value: "" } } or Binary { Right: Literal { Value: "" } } => [],
        _ => IrWalk.Within(condition).OfType<Name>().Select(name => name.Identifier),
    };

    private static Sink? BashSinkOf(Call call) => call.Callee is not Name { Identifier: var command } ? null : command switch
    {
        "eval" => new Sink(CodeRule, call.Span, call),
        _ when command.EndsWith(BashForms.RunsACommand, StringComparison.Ordinal) => new Sink(CodeRule, call.Span, call),
        _ when command.EndsWith(BashForms.RunsAQuery, StringComparison.Ordinal) => new Sink(SqlRule, call.Span, call),
        _ => null,
    };

    private static string BashMessage(Sink sink, Origin source)
    {
        var call = IrText.Kept(sink.Call) ?? IrText.AsWritten(sink.Call.Callee);
        var text = source.DescribedFrom(sink.At);
        var runs = sink.Rule == SqlRule ? "as SQL" : "as commands";
        var what = sink is { Through: { } helper, ThroughAt: { } inside }
            ? $"`{call}` passes text {text} to `{helper}`, which runs it {runs} at {Places.Line(inside, sink.At)}"
            : $"`{call}` runs, {runs}, text {text}";

        return sink.Rule == SqlRule
            ? $"{what} - so typing `' OR '1'='1` changes what the query does (SQL injection). Ask what the text holds first, with [[ ... =~ ... ]], and go on only where it is letters and digits"
            : $"{what} - so typing `;` and another command runs that too. Write the command itself, with the text in double quotes as one of its arguments, which Bash passes on and never runs";
    }
}
