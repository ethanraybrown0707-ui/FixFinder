using FixFinder.Core.Analysis.Dynamic;

namespace FixFinder.Tests;

/// <summary>
/// What held None, read from the line an F# script stopped on and what F# said: the one name Option.get is given or .Value is
/// read from, or the one call of the script's own whose result Option.get is given - and nothing for a line that does it
/// twice, or an error F# does not stop on None with.
/// </summary>
public class FSharpNoneOriginTests
{
    private const string OptionGet = "System.ArgumentException";
    private const string OptionGetSaid = "The option value was None (Parameter 'option')";
    private const string NullRead = "System.NullReferenceException";
    private const string NullReadSaid = "Object reference not set to an instance of an object.";

    [Theory]
    [InlineData(OptionGet, OptionGetSaid, "let name = Option.get found", "calls Option.get on {0}", "found", null)]
    [InlineData(OptionGet, OptionGetSaid, "printfn \"%d\" (age |> Option.get)", "calls Option.get on {0}", "age", null)]
    [InlineData(OptionGet, OptionGetSaid, "printfn \"%d\" (Option.get (largest []))", "calls Option.get on {0}", null, "largest")]
    [InlineData(OptionGet, OptionGetSaid, "printfn \"%d\" (Option.get (findIn \"Alan\" (List.rev ages)))", "calls Option.get on {0}", null, "findIn")]
    [InlineData(NullRead, NullReadSaid, "let shown = longest.Value.ToUpper()", "reads .Value from {0}", "longest", null)]
    [InlineData(NullRead, NullReadSaid, "printfn \"%d\" best.Value // not \"other.Value\"", "reads .Value from {0}", "best", null)]
    public void WhatHeldNoneIsReadFromTheLine(string type, string message, string line, string doing, string? name, string? calledFunction)
    {
        Assert.Equal((doing, name, calledFunction), FSharpNoneOrigin.Read(type, message, line));
    }

    [Theory]
    [InlineData(OptionGet, OptionGetSaid, "printfn \"%d %d\" (Option.get first) (Option.get second)")]
    [InlineData(OptionGet, OptionGetSaid, "printfn \"%d\" (Option.get member.Age)")]
    [InlineData(OptionGet, "The input list was empty.", "let first = Option.get (List.tryHead marks)")]
    [InlineData(NullRead, NullReadSaid, "printfn \"%d\" (first.Value + second.Value)")]
    [InlineData(NullRead, NullReadSaid, "printfn \"%d\" name.Length")]
    [InlineData("System.Collections.Generic.KeyNotFoundException", "The given key was not present in the dictionary.", "let age = ages.[\"Alan\"]")]
    public void ALineThatDoesNotSayWhatHeldNoneGivesNothing(string type, string message, string line)
    {
        Assert.Null(FSharpNoneOrigin.Read(type, message, line));
    }
}
