namespace FixFinder.Core.Analysis.Ir;

/// <summary>What PowerShell's reader calls the forms no other language has, for the analyses that follow them.</summary>
public static class PowerShellForms
{
    /// <summary>1..5, which holds both its ends, and counts down where the second is smaller.</summary>
    public const string Range = "the numbers from one to another";

    /// <summary>@( ... ) around something whose items are not written out: an array of whatever it gives, however many.</summary>
    public const string ItemsOf = "an array of what is given";

    /// <summary>
    /// Written at the start of code whose errors are expected: a script that sets <c>$ErrorActionPreference</c> to go on in
    /// silence, everything it runs, and code with a trap of its own.
    /// </summary>
    public const string ErrorsExpected = "errors are expected from here";

    /// <summary>The type a parameter with none written is given when its function goes through it with foreach: an array or a list, whichever.</summary>
    public const string WalkedType = "items";

    /// <summary>What a script block is called, before the line it is written on: it has no name of its own.</summary>
    public const string BlockName = "script block at line";

    /// <summary>What Read-Host gives back: the text someone typed.</summary>
    public const string TypedText = "typed text";

    /// <summary>What code run once for each thing piped to it goes through, and what a pipeline hands ForEach-Object.</summary>
    public const string PipedIn = "what is piped in";

    /// <summary>
    /// The error a call fails with when its function's own words refuse an argument: [Parameter(Mandatory)], [ValidateRange(1, 10)].
    /// The reader writes each as a check at the function's start that throws one, given what the parameter takes in words.
    /// </summary>
    public const string RefusedArgument = "ParameterBindingValidationException";
}
