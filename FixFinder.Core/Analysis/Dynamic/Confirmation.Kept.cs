using System.Globalization;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// Running a failing input kept from an earlier check again: the same function, given the same values and the same typing,
/// under the same probe - the parameters it leaves free given what the program's own call passes them, as before.
/// </summary>
public static partial class Confirmation
{
    /// <summary>The arguments as the probe takes them: a Python dict of each parameter's name and its value as source.</summary>
    private static string ArgumentsLiteral(IReadOnlyList<KeptArgument> arguments) =>
        "{" + string.Join(", ", arguments.Select(argument => $"'{argument.Parameter}': {argument.Literal}")) + "}";

    /// <summary>The call as it reads in Python: `mean(values=[])`.</summary>
    public static string CallSaid(KeptFailure kept) =>
        $"`{kept.Function}({string.Join(", ", kept.Arguments.Select(argument => $"{argument.Parameter}={argument.Literal}"))})`";

    /// <summary>
    /// Runs a kept failing input again in the program as it is now and says what came of it, beside what it stopped with
    /// when it was kept. It is not run when the function, or a parameter it was given, is no longer in the file.
    /// </summary>
    public static async Task<RanAgain> RunAgainAsync(KeptFailure kept, IrProgram program, string interpreter, CancellationToken cancellationToken)
    {
        var keptSince = $"{CallSaid(kept)}, kept since the check of {kept.Found.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}";
        var before = $"where it stopped with {kept.Error} on line {kept.Line}";

        var function = program.AllFunctions.FirstOrDefault(candidate =>
            candidate.FullName == kept.Function && string.Equals(candidate.Span.File, kept.File, StringComparison.OrdinalIgnoreCase));
        if (function is null)
            return new RanAgain(kept, RunAgainOutcome.NotRun,
                $"{keptSince}, was not run again: there is no function `{kept.Function}` in {Path.GetFileName(kept.File)} now");

        var gone = kept.Arguments.Where(argument => function.Parameters.All(parameter => parameter.Name != argument.Parameter)).ToList();
        if (gone.Count > 0)
            return new RanAgain(kept, RunAgainOutcome.NotRun,
                $"{keptSince}, was not run again: `{kept.Function}` no longer takes " + string.Join(" or ", gone.Select(argument => $"`{argument.Parameter}`")));

        var trace = await PythonProbe.CallAsync(interpreter, kept.File, kept.Function, ArgumentsLiteral(kept.Arguments), kept.Typed, RunTimeout,
            cancellationToken, kept.Line);
        var given = trace is { Filled.Count: > 0 } ? $" - {FilledSaid(trace.Filled)} -" : "";

        return trace switch
        {
            null => new RanAgain(kept, RunAgainOutcome.NotRun,
                $"{keptSince}, was run again but gave nothing back within the {RunTimeout.TotalSeconds:0} seconds a run is given"),
            { Error: { } error } when error == kept.Error => new RanAgain(kept, RunAgainOutcome.StillFails,
                $"{keptSince}{given}, still stops with {Stopped(trace, error)}"),
            { Error: { } error } => new RanAgain(kept, RunAgainOutcome.FailsOtherwise,
                $"{keptSince}{given}, now stops with {Stopped(trace, error)}, {before}"),
            { Exited: true } => new RanAgain(kept, RunAgainOutcome.FailsOtherwise,
                $"{keptSince}{given}, now ends the whole program, {before}"),
            _ => new RanAgain(kept, RunAgainOutcome.RunsToItsEnd,
                $"{keptSince}{given}, now runs to its end without an error, {before} - so it is no longer kept"),
        };
    }

    /// <summary>The error a run stopped with, its message and its line: "ZeroDivisionError: division by zero on line 4".</summary>
    private static string Stopped(Trace trace, string error) =>
        (trace.Message is { Length: > 0 } message ? $"{error}: {message}" : error) + (trace.ErrorLine is { } line ? $" on line {line}" : "");
}
