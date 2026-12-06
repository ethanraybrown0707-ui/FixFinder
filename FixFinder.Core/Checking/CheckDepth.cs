namespace FixFinder.Core.Checking;

/// <summary>How far a check goes: the three ways of analysing a program the window offers.</summary>
public enum CheckDepth
{
    /// <summary>The code is read as it was saved. Nothing is built or run.</summary>
    Quick,

    /// <summary>The program is built and run, and the costly steps are taken as many times as a check has always taken them.</summary>
    Standard,

    /// <summary>As Standard, with each costly step taken four times as often.</summary>
    Deep,
}

/// <summary>
/// How many times one check takes each of its costly steps, every one of which builds, runs or reads the program again:
/// running the failing inputs the analysis works out, and trying, comparing and following the fixes it offers.
/// </summary>
/// <param name="FailingInputsRun">The most failing inputs worked out that are run, those in the functions to look at first.</param>
/// <param name="FixesVerified">The most fixes run in a copy of the program, to see whether each works.</param>
/// <param name="FixesCompared">The most fixes compared with the program as it is, to see what else each changes.</param>
/// <param name="FixesFollowed">The most fixes whose file is read again with the fix made, to see which other findings each removes.</param>
public sealed record CheckLimits(int FailingInputsRun, int FixesVerified, int FixesCompared, int FixesFollowed)
{
    /// <summary>
    /// Whether a Python program is run once more, in a copy, with each function's calls counted, for how much each function
    /// runs - the part of its criticality only a run measures. A deep check does; a standard one does not.
    /// </summary>
    public bool CountsCalls { get; init; }

    /// <summary>What a check has always taken: 6 failing inputs run, 3 fixes verified, 5 compared and 3 followed.</summary>
    public static readonly CheckLimits Standard = new(FailingInputsRun: 6, FixesVerified: 3, FixesCompared: 5, FixesFollowed: 3);

    /// <summary>How many times more often a deep check takes each step than a standard one.</summary>
    public const int DeepMultiple = 4;

    /// <summary>Four times the standard limits - 24 failing inputs run, 12 fixes verified, 20 compared and 12 followed - and calls counted.</summary>
    public static readonly CheckLimits Deep = new(
        Standard.FailingInputsRun * DeepMultiple, Standard.FixesVerified * DeepMultiple,
        Standard.FixesCompared * DeepMultiple, Standard.FixesFollowed * DeepMultiple)
    {
        CountsCalls = true,
    };

    /// <summary>The limits of a check of this depth; a quick check builds and runs nothing, so it takes none of these steps.</summary>
    public static CheckLimits For(CheckDepth depth) => depth == CheckDepth.Deep ? Deep : Standard;

    /// <summary>What a check of this depth does, in a sentence or two, from the limits themselves.</summary>
    public static string Said(CheckDepth depth) => depth switch
    {
        CheckDepth.Quick =>
            "Reads the code as it was saved. Nothing is built or run, so a mistake only a run shows is not looked for.",
        CheckDepth.Deep =>
            $"As Standard, with each step taken {DeepMultiple} times as often: up to {Deep.FailingInputsRun} failing inputs run, " +
            $"{Deep.FixesVerified} fixes run in a copy, {Deep.FixesCompared} compared and {Deep.FixesFollowed} followed. " +
            "A Python program is also run once more, in a copy, with each function's calls counted, for how much each runs. " +
            "Each of those builds, runs or reads the program again, so it takes longer.",
        _ =>
            $"Builds and runs the program. Runs up to {Standard.FailingInputsRun} failing inputs the analysis works out, " +
            $"and runs up to {Standard.FixesVerified} fixes in a copy, compares {Standard.FixesCompared} and follows {Standard.FixesFollowed}.",
    };
}
