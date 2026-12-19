using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>
/// What held None, read from the line an OCaml program stopped on and what OCaml said: the one name Option.get is given, or the
/// one call of the program's own whose result Option.get is given - and nothing for a line that calls Option.get twice, gives
/// it something other than a name or a call, or an error OCaml does not stop on None with.
/// </summary>
public class OCamlNoneOriginTests
{
    private const string OptionGet = "Invalid_argument";
    private const string OptionGetSaid = "option is None";

    [Theory]
    [InlineData("  print_int (Option.get age)", "calls Option.get on {0}", "age", null)]
    [InlineData("  let total = Option.get found + 1 in", "calls Option.get on {0}", "found", null)]
    [InlineData("  grace |> Option.get |> print_int", "calls Option.get on {0}", "grace", null)]
    [InlineData("  print_endline (Option.get (find_member 3 members))", "calls Option.get on {0}", null, "find_member")]
    [InlineData("  print_endline (Option.get (grade' 75))", "calls Option.get on {0}", null, "grade'")]
    [InlineData("  print_string \"Option.get other\"; print_int (Option.get best) (* not Option.get worst *)", "calls Option.get on {0}", "best", null)]
    public void WhatHeldNoneIsReadFromTheLine(string line, string doing, string? name, string? calledFunction)
    {
        Assert.Equal((doing, name, calledFunction), OCamlNoneOrigin.Read(OptionGet, OptionGetSaid, line));
    }

    [Theory]
    [InlineData(OptionGet, OptionGetSaid, "  print_int (Option.get first + Option.get second)")]
    [InlineData(OptionGet, OptionGetSaid, "  print_int (Option.get !total)")]
    [InlineData(OptionGet, OptionGetSaid, "  print_int (Option.get member.age)")]
    [InlineData(OptionGet, OptionGetSaid, "  print_int (Option.get (List.assoc_opt \"Alan\" ages))")]
    [InlineData(OptionGet, "index out of bounds", "  print_int (Option.get marks.(3))")]
    [InlineData("Failure", "hd", "  print_int (Option.get (List.hd marks))")]
    public void ALineThatDoesNotSayWhatHeldNoneGivesNothing(string type, string message, string line)
    {
        Assert.Null(OCamlNoneOrigin.Read(type, message, line));
    }
}
