using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>
/// The value Erlang said it could not use, read from what it wrote - as Erlang/OTP 29 writes it - when that value is one of
/// the atoms Erlang/OTP's functions give back for nothing found; and nothing for any other value, two of them, or an error
/// that names no value.
/// </summary>
public class ErlangUndefinedOriginTests
{
    private const string Arithmetic = "an error occurred when evaluating an arithmetic expression";

    [Theory]
    [InlineData("badarith", Arithmetic, "** exception error: an error occurred when evaluating an arithmetic expression\n  in operator  +/2\n     called as undefined + 100", "undefined")]
    [InlineData("badmatch", "no match of right hand side value false", "** exception error: no match of right hand side value false", "false")]
    [InlineData("badmatch", "no match of right hand side value error", "** exception error: no match of right hand side value error", "error")]
    [InlineData("badmap", "bad map: undefined", "** exception error: bad map: undefined\n  in function  map_get/2\n     called as map_get(name,undefined)", "undefined")]
    [InlineData("badarg", "bad argument: undefined", "** exception error: bad argument: undefined\n  in function  string:uppercase/1 (string.erl:650)", "undefined")]
    [InlineData("badarg", "bad argument", "** exception error: bad argument\n  in function  length/1\n     called as length(undefined)\n     *** argument 1: not a list", "undefined")]
    [InlineData("badarg", "bad argument", "** exception error: bad argument\n  in operator  ++/2\n     called as undefined ++ \" Hopper\"", "undefined")]
    [InlineData("function_clause", "no function clause matching lists:sum(undefined,0)", "** exception error: no function clause matching lists:sum(undefined,0) (lists.erl:572)", "undefined")]
    [InlineData("case_clause", "no case clause matching none", "** exception error: no case clause matching none", "none")]
    public void TheAtomErlangNamedIsRead(string reason, string message, string rawText, string nothing)
    {
        Assert.Equal(nothing, ErlangUndefinedOrigin.NothingIn(reason, message, rawText));
    }

    [Theory]
    [InlineData("badmatch", "no match of right hand side value {error,enoent}", "** exception error: no match of right hand side value {error,enoent}")]
    [InlineData("badarith", Arithmetic, "** exception error: an error occurred when evaluating an arithmetic expression\n  in operator  +/2\n     called as undefined + false")]
    [InlineData("badarith", Arithmetic, "** exception error: an error occurred when evaluating an arithmetic expression\n  in operator  +/2\n     called as \"10\" + 5")]
    [InlineData("badarg", "bad argument", "** exception error: bad argument\n  in function  list_to_integer/1\n     called as list_to_integer(\"ten\")")]
    [InlineData("badarg", "bad argument", "** exception error: bad argument\n  in function  atom_to_list/1\n     called as atom_to_list(\"undefined\")")]
    [InlineData("undef", "undefined function marks:average/1", "** exception error: undefined function marks:average/1")]
    public void AValueThatIsNotOneOfThoseAtomsGivesNothing(string reason, string message, string rawText)
    {
        Assert.Null(ErlangUndefinedOrigin.NothingIn(reason, message, rawText));
    }
}
