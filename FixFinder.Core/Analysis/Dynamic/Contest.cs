using System.Numerics;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// The other side of a confirmation, a prosecutor's pass over what the analysis claims: a failure predicted for values
/// worked out from the code is tried with those values, and when they are every value the failing way turns on and the
/// run given them goes to its end without stopping, the failure did not happen with the values it was predicted for.
/// </summary>
/// <remarks>
/// The finding is kept - other values may still break the line, and the run says nothing of them - but as possible at
/// most, with what the run did said against it. Only a run that could have shown the failure is held against it: one
/// given a complete witness, every value a parameter's and written exactly, and every parameter given one, so that nothing
/// the run chose for itself - a value typed, a parameter left out, a number rounded - stands between the claim and the run;
/// and that returned, rather than ending the program itself.
/// </remarks>
public static class Contest
{
    /// <summary>The largest whole number JavaScript holds exactly, past which a value written for a run may not be the one worked out.</summary>
    private static readonly BigInteger LargestExactWholeNumber = BigInteger.Pow(2, 53) - 1;

    /// <summary>
    /// Whether a run given this finding's witness can say the failure does not happen with it: the witness is complete,
    /// every value is a parameter's - nothing typed, which a loop can read more than once - and each is written exactly: a
    /// whole number, nothing, true or false, or a list or text of at most <paramref name="longestWritten"/> items.
    /// </summary>
    public static bool CanBeContested(AnalysisFinding finding, int longestWritten) =>
        finding.WitnessIsComplete && finding.WitnessValues is { Count: > 0 } values &&
        values.All(value => value is { Parameter: not null, TypedAt: null } && WrittenExactly(value, longestWritten));

    /// <summary>Whether the witness gives every one of <paramref name="parameters"/> a value, none left to one the run chooses itself.</summary>
    public static bool GivesEveryParameter(AnalysisFinding finding, IEnumerable<string> parameters) =>
        parameters.All(parameter => finding.WitnessValues!.Any(value => value.Parameter == parameter));

    private static bool WrittenExactly(WitnessValue value, int longestWritten) => value.Kind switch
    {
        WitnessKind.Number or WitnessKind.WholeNumber => value.Value.IsInteger && BigInteger.Abs(value.Value.Numerator) <= LargestExactWholeNumber,
        WitnessKind.Items or WitnessKind.Characters or WitnessKind.Text => value.Value.IsInteger && value.Value.Numerator >= 0 && value.Value.Numerator <= longestWritten,
        _ => true,
    };

    /// <summary>
    /// What a run given the whole witness did, said against the finding: "Running `mean(values=[])`, with every value it was
    /// worked out to fail with, went to its end without stopping - line 4 ran, and did not fail."
    /// </summary>
    /// <param name="ran">The call as it was made, in backquotes.</param>
    /// <param name="line">The line the failure was predicted on.</param>
    /// <param name="lineRan">Whether the run went through that line, or null when the run does not say.</param>
    public static string WentToItsEnd(string ran, int line, bool? lineRan) =>
        $"Running {ran}, with every value it was worked out to fail with, went to its end without stopping" + lineRan switch
        {
            true => $" - line {line} ran, and did not fail.",
            false => $" - it never reached line {line}.",
            null => ".",
        };

    /// <summary>The finding with the run said against it, and possible at most, as the values it was predicted for did not break it.</summary>
    public static AnalysisFinding Against(AnalysisFinding finding, string wentToItsEnd) => finding with
    {
        Confidence = Confidence.Possible,
        Contested = wentToItsEnd,
    };
}
