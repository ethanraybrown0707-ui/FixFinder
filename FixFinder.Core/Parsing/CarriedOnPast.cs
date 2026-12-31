namespace FixFinder.Core.Parsing;

/// <summary>
/// The messages a language prints and carries on past, rather than stopping the program: PHP's warnings, notices and
/// deprecation notices, Perl's, Elixir's and F#'s warnings, and the errors PowerShell and Bash print as a script goes on - all but
/// those of code they could not read.
/// </summary>
public static class CarriedOnPast
{
    /// <summary>What the message was, in words - "a warning", "a notice", "a deprecation notice" - or null for one that stopped the program.</summary>
    public static string? WhatItWas(ParsedError error) =>
        Parsers.PhpParser.CarriedOnPast(error) ?? Parsers.PerlParser.CarriedOnPast(error) ?? Parsers.ElixirParser.CarriedOnPast(error) ??
        Parsers.FSharpParser.CarriedOnPast(error) ?? Parsers.BashParser.CarriedOnPast(error) ??
        (error.LanguageId == "powershell" && error.ExceptionType != Parsers.PowerShellParser.ParserError ? "an error" : null);
}
