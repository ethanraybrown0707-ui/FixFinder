namespace FixFinder.Core.Analysis.Ir;

/// <summary>What Bash's reader calls the forms no other language has, for the analyses that follow them.</summary>
public static class BashForms
{
    /// <summary>How many items an array has: <c>${#names[@]}</c>.</summary>
    public const string Items = "Length";

    /// <summary>How many characters a value has: <c>${#name}</c>.</summary>
    public const string Characters = "length";

    /// <summary>How many values a script or function was given: <c>$#</c>.</summary>
    public const string HowManyGiven = "$#";

    /// <summary>Everything a script or function was given: <c>$@</c>, <c>$*</c>.</summary>
    public const string EveryGiven = "every value given";

    /// <summary>How the command before this one ended: <c>$?</c>, read straight after one of the script's own functions.</summary>
    public const string Answer = "$?";

    /// <summary><c>{1..5}</c>, which holds both its ends, and counts down where the second is smaller.</summary>
    public const string Range = "the numbers from one to another";

    /// <summary><c>$(seq 1 $last)</c>, which holds both its ends, and nothing where the second is smaller.</summary>
    public const string Upward = "the numbers from one up to another";

    /// <summary>Words that become as many as what is put in them holds: the fewest, the most or -1 where there is no limit, and then what is put in.</summary>
    public const string Words = "words, however many they become";

    /// <summary>A command of the computer's, or of Bash's own, run for what it does.</summary>
    public const string Command = "a command run";

    /// <summary>What a command prints, kept as text.</summary>
    public const string Printed = "what a command prints";

    /// <summary>What <c>wc -l</c> or <c>grep -c</c> prints: a count, or nothing where the file is not there.</summary>
    public const string Count = "a count a command prints";

    /// <summary>A whole number not known.</summary>
    public const string WholeNumber = "a whole number";

    /// <summary>A whole number not known, but never below 0: <c>$SECONDS</c>, <c>$$</c>.</summary>
    public const string NeverBelowZero = "a whole number of 0 or more";

    /// <summary><c>$RANDOM</c>: from 0 to 32767, another each time it is read.</summary>
    public const string Random = "a number drawn at random";

    /// <summary>How a command ended: 0 where it succeeded, up to 255.</summary>
    public const string Status = "how a command ended";

    /// <summary>Text put together from what is known and what is not.</summary>
    public const string Joined = "text put together";

    /// <summary>Text put together with a letter or a mark in it, which is no whole number whatever is put in.</summary>
    public const string NoNumber = "text put together that is no whole number";

    /// <summary>The text someone typed, which <c>read</c> gives a variable.</summary>
    public const string TypedText = "typed text";

    /// <summary>Text <c>read</c> takes from a file, or from what a command printed.</summary>
    public const string ReadText = "text read in";

    /// <summary>What is left of a value some of which was replaced: <c>${name//\'/}</c>.</summary>
    public const string Replaced = "text with some of it replaced";

    /// <summary>A command the script does not make and Axiom does not know, which may be a function of a script this one is read into.</summary>
    public const string CommandFromElsewhere = "a command that may be another script's";

    /// <summary>What the command a variable holds comes to: <c>if "$found"; then</c>.</summary>
    public const string WhatItHoldsRun = "the command it holds, run";

    /// <summary>How the name of a call that runs a text as a script of its own ends: <c>bash -c</c>.</summary>
    public const string RunsACommand = " -c";

    /// <summary>How the name of a call that gives a database a query ends: <c>sqlite3, a query</c>.</summary>
    public const string RunsAQuery = ", a query";

    /// <summary>Whether a call is one no function of the script's answers: <c>$( )</c>, eval, <c>bash -c</c>, and a query.</summary>
    public static bool RunsTextOrPrints(string called) =>
        called is OutputOf or "eval" || called.EndsWith(RunsACommand, StringComparison.Ordinal) || called.EndsWith(RunsAQuery, StringComparison.Ordinal);

    /// <summary>Whether a command succeeded.</summary>
    public const string Worked = "whether a command succeeds";

    /// <summary>
    /// Whether a value is of a pattern - <c>[[ $n =~ ^[0-9]+$ ]]</c>, a case's <c>*.txt)</c> - given the value and, where it can be said of all of
    /// each, whether the numbers above 0, 0 itself and those below 0 are of it.
    /// </summary>
    public const string OfAPattern = "whether it is of a pattern";

    /// <summary>What an array becomes when one of its items is given a value: <c>names[2]=Ann</c>.</summary>
    public const string WithAnItem = "an array with an item given";

    /// <summary>What <c>unset 'names[2]'</c> leaves of an array.</summary>
    public const string WithoutAnItem = "an array without an item";

    /// <summary>What an array becomes with more put at its end: <c>names+=(Ann)</c>, given the array and then the words.</summary>
    public const string WithMore = "an array with more at its end";

    /// <summary>What <c>$( )</c> is called where it runs one of the script's own functions: the call is what it is given.</summary>
    public const string OutputOf = "$( )";

    /// <summary>Commands run in a shell of their own, whose changes to variables are lost with it.</summary>
    public const string OwnShell = "a shell of its own";

    /// <summary>What code run in a shell of its own is called, before the line it is on: it has no name.</summary>
    public const string OwnShellName = "the shell of its own on line";

    /// <summary>Whether a function is code run in a shell of its own rather than one the script names.</summary>
    public static bool IsAnOwnShell(IrFunction function) => function.Name.StartsWith(OwnShellName, StringComparison.Ordinal);
}
