using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// Erlang's copy: each clause of a function renamed where its name is, the function of the old name put after the . that ends
/// the last, and Axiom's own two after the module's last line of code. A function keeps its place among the exports, and in a
/// -spec, as both name it by the name it keeps.
/// </summary>
/// <remarks>
/// Erlang has no one word for nothing. undefined is always read as it. false, none and error, which Erlang/OTP's functions
/// give back when they find nothing, are read as it only in a function that gives back a tuple in another place -
/// {ok, Value} beside error - as false beside true is an answer, and error beside ok says how something went.
/// </remarks>
internal sealed class ErlangGivingNothing : RenamingGivingNothing
{
    private const string Undefined = "undefined";

    /// <summary>The atoms Erlang/OTP's functions give back for nothing found, where a tuple is what they give back for something.</summary>
    private static readonly string[] NothingBesideATuple = ["false", "none", "error"];

    protected override IReadOnlyList<string> Blanked(IReadOnlyList<string> lines) => CodeText.MaskAll(lines, Syntax.Erlang);

    public override IReadOnlyList<GivesNothing> FunctionsOf(CodeLines code)
    {
        var module = new ErlangModule(code.Written, code.Masked);
        return Givers(module.RenamableFunctions().Select(function => WithItsPlaces(function, module)));
    }

    private static (string Name, int Header, int End, string Missing, IReadOnlyList<GivenBack> Places) WithItsPlaces(ErlangModule.Function function, ErlangModule module)
    {
        var ends = function.Clauses.SelectMany(module.EndsOf).ToList();
        var atoms = ends.Select(end => module.AtomAlone(end.Start, end.End)).OfType<string>().ToList();
        var givesATuple = ends.Any(end => module.IsATuple(end.Start, end.End));
        var missing = atoms.Contains(Undefined) ? Undefined : givesATuple ? atoms.FirstOrDefault(NothingBesideATuple.Contains) ?? "" : "";

        var places = ends.Select(end => new GivenBack(module.LineOf(end.Start), module.StartOf(end.Start), null, module.AtomAlone(end.Start, end.End) == missing ? missing : null));
        return (function.Name, module.LineOf(function.Clauses[0].First), module.LineOf(function.Clauses[^1].End), missing, [.. places]);
    }

    protected override IEnumerable<LineChange> ChangesTo(GivesNothing given, CodeLines code)
    {
        var module = new ErlangModule(code.Written, code.Masked);
        if (module.RenamableFunctions().FirstOrDefault(each => module.LineOf(each.Clauses[0].First) == given.Id) is not { } function) yield break;

        var inner = InnerName(given.Id);
        foreach (var clause in function.Clauses) yield return new LineChange(module.LineOf(clause.First), module.StartOf(clause.First), function.Name.Length, inner);

        var parameters = string.Join(", ", Parameters(function.Arity, "Axiom_"));
        var lastDot = function.Clauses[^1].End;
        yield return new LineChange(module.LineOf(lastDot), module.EndOf(lastDot), 0,
            $" {function.Name}({parameters}) -> Axiom_at = axiom_called_from({function.Name}, {function.Arity}, ?FILE), " +
            $"axiom_gave({given.Id}, {given.Missing}, {inner}({parameters}), Axiom_at).");
    }

    /// <summary>
    /// Axiom's functions. axiom_called_from reads the stack as the function of the old name is entered: the frame below it is
    /// its call - unless that is the function itself again, whose call a tail call has taken off the stack, which cannot be
    /// told. axiom_gave prints what the function gave the first time it gives anything but the word for nothing, and gives that
    /// word back in its place in the run asked to.
    /// </summary>
    protected override IEnumerable<LineChange> Helpers(CodeLines code) =>
    [
        AtTheEnd(code,
            " axiom_called_from(Name, Arity, File) -> {current_stacktrace, Frames} = erlang:process_info(erlang:self(), current_stacktrace), " +
            "case lists:dropwhile(fun({_, Function, _, _}) -> Function =/= Name end, Frames) of " +
            $"[{{?MODULE, Name, Arity, _}}, {{?MODULE, Name, Arity, _}} | _] -> {NotKnown}; " +
            "[{?MODULE, Name, Arity, _}, {_, _, _, At} | _] -> case filename:basename(proplists:get_value(file, At, \"\")) =:= filename:basename(File) of " +
            $"true -> proplists:get_value(line, At, {NotKnown}); false -> {CalledFromOutside} end; _ -> {NotKnown} end." +
            " axiom_gave(Id, Nothing, Value, At) -> case Value =:= Nothing orelse persistent_term:get({axiom_what_if, Id}, false) of true -> Value; " +
            "false -> persistent_term:put({axiom_what_if, Id}, true), " +
            $"io:format(standard_error, \"{Gave}~b ~b ~ts~n\", [Id, At, io_lib:format(\"~0tp\", [Value], [{{chars_limit, 200}}])]), " +
            $"case os:getenv(\"{AskedBy}\") =:= erlang:integer_to_list(Id) of true -> Nothing; false -> Value end end."),
    ];
}
