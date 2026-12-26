namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// Counterfactuals - what the program would do if a function of its own that can give back None did so where it gave back
/// something. Which functions can is read from their own code: a return of None, or a return alone, beside a return of a
/// value. What would happen is measured, never worked out: the program is run again as it was run, with what was typed in,
/// and the first of that function's calls to give back anything but None is made to give back None instead; what that run
/// did - the line it stopped on and its error, or that it still ran to its end - is what is said.
/// </summary>
/// <remarks>
/// Tried only for a Python program that, run the same way as it is, ends without an error: what a copy does is then said
/// against a program that runs to its end. A function of the file's top level is tried, and a method of a class there, and at
/// most <see cref="MostFunctions"/> of them, in the order they are written. Other languages' programs are asked by
/// <see cref="WhatIfMissing"/>.
/// </remarks>
public static class WhatIfNone
{
    /// <summary>Whether a program read into Axiom's own form as this language is asked here: a Python program, and no other.</summary>
    public static bool CanAsk(Ir.SourceLanguage programLanguage) => programLanguage == Ir.SourceLanguage.Python;

    /// <summary>The most functions tried: as many as the failing inputs a standard check runs.</summary>
    public const int MostFunctions = Confirmation.MostRuns;

    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// What came of each function tried, in words, in the order the functions are written - nothing when no function can give
    /// back None, or the program as it is did not end without an error.
    /// </summary>
    public static async Task<IReadOnlyList<string>> TryAsync(string interpreter, string file, string input, CancellationToken cancellationToken,
        int mostFunctions = MostFunctions)
    {
        var givers = await PythonProbe.GiversOfNoneAsync(interpreter, file, RunTimeout, cancellationToken);
        if (givers is not { Count: > 0 }) return [];

        var asItIs = await PythonProbe.RunAsync(interpreter, file, input, RunTimeout, cancellationToken);
        if (asItIs is not { Error: null }) return [];

        var lines = File.ReadAllLines(file);
        var tried = await RunsAtOnce.EachAsync(givers.Take(mostFunctions).ToList(),
            async giver => Said(giver, await PythonProbe.WhatIfAsync(interpreter, file, giver.Function, input, RunTimeout, cancellationToken), lines, asItIs.Exited),
            cancellationToken);

        return tried;
    }

    /// <summary>What came of one function's run, in words.</summary>
    /// <param name="giver">The function, with the lines it gives back None on.</param>
    /// <param name="run">The copy's run, or null when it did not end in time.</param>
    /// <param name="lines">The file's lines.</param>
    /// <param name="exitsAsItIs">Whether the program as it is ends by calling exit.</param>
    public static string Said(GivesNone giver, Trace? run, IReadOnlyList<string> lines, bool exitsAsItIs)
    {
        var gives = $"{Code(giver.Function)} gives back None {WhereItGivesIt(giver.Lines, line => line <= lines.Count ? lines[line - 1].Trim() : null)}.";

        if (run is null)
        {
            return $"{gives} A copy of the program in which the first of its calls to give back something else gave back None instead " +
                   $"did not end within {RunTimeout.TotalSeconds:0} seconds, so what it would do was not seen.";
        }

        if (run.Forced is not { } forced)
            return $"{gives} None of its calls gave back anything else when the program ran, so None in place of a value was not tried.";

        var call = forced.CalledOn is { } line ? $"its call on line {line}" : "its first call to give back a value, made from outside this file";
        var inCopy = $"{gives} In a copy of the program in which {call}, which gave back {Code(forced.Gave)}, gave back None instead, the program";

        if (run.Error is { } error)
        {
            var where = run.ErrorLine is { } stoppedOn ? $" on line {stoppedOn}" : ", outside this file,";
            var message = string.IsNullOrEmpty(run.Message) ? error : $"{error}: {run.Message}";
            return $"{inCopy} stopped{where} with {message} - as it is, it runs to its end.";
        }

        if (run.Exited)
            return $"{inCopy} ended by calling exit{(exitsAsItIs ? ", as it does as it is" : " - as it is, it runs to its end without calling it")}.";

        return exitsAsItIs
            ? $"{inCopy} ran to its end without an error - as it is, it ends by calling exit."
            : $"{inCopy} still ran to its end without an error.";
    }

    /// <summary>on line 9, `return None` - or on lines 9 and 14.</summary>
    /// <param name="text">A line's code as written, or null when the file has no such line.</param>
    internal static string WhereItGivesIt(IReadOnlyList<int> returns, Func<int, string?> text)
    {
        if (returns.Count == 1) return text(returns[0]) is { } code ? $"on line {returns[0]}, {Code(code)}" : $"on line {returns[0]}";

        return $"on lines {string.Join(", ", returns.Take(returns.Count - 1))} and {returns[^1]}";
    }

    private static string Code(string text) => $"`{text}`";
}
