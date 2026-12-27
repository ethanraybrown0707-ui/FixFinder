using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>What a function gave the first time one of its calls gave anything back, as the copy printed it.</summary>
/// <param name="Line">The line of the file it was called from, <see cref="GivingNothing.CalledFromOutside"/> or <see cref="GivingNothing.NotKnown"/>.</param>
/// <param name="Value">What it gave back, as the copy wrote it.</param>
internal sealed record FirstGiven(int Line, string Value);

/// <summary>
/// Counterfactuals for the languages a copy of the program can be written in - what <see cref="WhatIfNone"/> does for Python:
/// what the program would do if a function of its own that can give back nothing did so where it gave something back. Which
/// functions can is read from their own code: a return of null, undefined, nil or None beside a return of a value - or, in
/// Elixir, which has no return, a nil where a clause ends beside a value where one ends.
/// </summary>
/// <remarks>
/// The program is built once, as a copy in which every such function says what it gave first, and run as it is. When that run
/// ends without an error, it is run again for each function that gave something, with that first value made nothing, and what
/// the run did is what is said. A method is tried as a function is. A function whose every return cannot be read is left out,
/// as its first call to give something back could not be told.
/// </remarks>
public static partial class WhatIfMissing
{
    /// <summary>How long the program is given to end as it is - a JVM, or Scala's runner, can take seconds to start on a busy computer.</summary>
    private static readonly TimeSpan FirstRunTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The least a copy is given to end; one is given three times what the program took as it is, when that is longer.</summary>
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    /// <summary>One line the copy prints: the function's number, the line it was called from and what it gave.</summary>
    [GeneratedRegex(@"^(?<id>\d+) (?<line>-?\d+) (?<value>.*)$")]
    private static partial Regex Given();

    /// <summary>An object a JVM program writes as its class and a number that changes from run to run: Member@1b28cdfa.</summary>
    [GeneratedRegex(@"^(?:[\w$]+[.$])*(?<type>[\w$]+)@[0-9a-f]{1,8}$")]
    private static partial Regex ObjectWithoutItsValue();

    /// <summary>An address, all a C program has to show for a struct it points at, which changes from run to run.</summary>
    [GeneratedRegex(@"^0x[0-9A-Fa-f]+$")]
    private static partial Regex AnAddress();

    /// <summary>Whether the program is one this can be asked of: a file in one of the languages a copy is written in.</summary>
    public static bool CanAsk(string program) => GivingNothing.For(program) is not null;

    /// <summary>
    /// What came of each function tried, in words, in the order the functions are written - nothing when no function can give
    /// back nothing, when the copy could not be built, or when the program as it is did not end without an error.
    /// </summary>
    public static async Task<IReadOnlyList<string>> TryAsync(string program, string? typed, CancellationToken cancellationToken, int mostFunctions = WhatIfNone.MostFunctions)
    {
        if (GivingNothing.For(program) is not { } language || SourceFile.Read(program) is not { } source) return [];

        var code = new BraceCode(language.Dialect, source.Lines, language.Dialect.Blanked(source.Lines));
        var functions = language.FunctionsOf(source.Lines, code).Take(mostFunctions).ToList();
        if (functions.Count == 0) return [];

        var tried = await FixRun.WithChangedCopyAsync(source, language.Copy(source.Lines, code, functions), program, cancellationToken,
            language.Dialect.BuildsTheCopyWithACrashReport, async (runner, start) =>
            {
                var asItWasRun = string.IsNullOrEmpty(typed) ? start : start.WithInput(typed);

                var asItIs = await runner.RunAsync(asItWasRun.WithTimeout(FirstRunTimeout), cancellationToken);
                if (asItIs is not { Outcome: RunOutcome.ExitedClean, Error: null }) return [];

                var timeout = asItIs.Duration * 3 > RunTimeout ? TimeSpan.FromSeconds(Math.Ceiling(asItIs.Duration.TotalSeconds * 3)) : RunTimeout;
                asItWasRun = asItWasRun.WithTimeout(timeout);

                var gaveAsItIs = FirstGivenIn(asItIs, code, functions);
                var said = new List<string>();

                foreach (var function in functions)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // One that gave back nothing but nothing has nothing to be changed, so it is not run again.
                    if (!gaveAsItIs.ContainsKey(function.Id))
                    {
                        said.Add(Said(function, code, source.Path, null, null, timeout));
                        continue;
                    }

                    var asked = new Dictionary<string, string> { [GivingNothing.AskedBy] = function.Id.ToString() };
                    var run = await runner.RunAsync(asItWasRun.WithEnvironment(asked), cancellationToken);
                    if (run.Outcome is RunOutcome.LaunchFailed or RunOutcome.Cancelled) continue;

                    said.Add(language.AsWritten(Said(function, code, source.Path, run, FirstGivenIn(run, code, functions).GetValueOrDefault(function.Id), timeout), code));
                }

                return said;
            });

        return tried ?? [];
    }

    /// <summary>What each function gave the first time it gave anything, from what the copy printed, by the function's number.</summary>
    private static Dictionary<int, FirstGiven> FirstGivenIn(TargetRunResult run, BraceCode code, IReadOnlyList<GivesNothing> functions)
    {
        var given = new Dictionary<int, FirstGiven>();

        foreach (var text in run.Lines.Select(line => line.Text.TrimEnd('\r', '\n')))
        {
            var at = text.IndexOf(GivingNothing.Gave, StringComparison.Ordinal);
            if (at < 0 || Given().Match(text[(at + GivingNothing.Gave.Length)..]) is not { Success: true } said) continue;

            var id = int.Parse(said.Groups["id"].Value);
            if (functions.FirstOrDefault(function => function.Id == id) is not { } function) continue;

            // A line that does not name the function is not its call: it was handed to another function, which called it.
            var line = int.Parse(said.Groups["line"].Value);
            if (line > code.Masked.Count || line > 0 && !Regex.IsMatch(code.Masked[line - 1], $@"(?<!\w){Regex.Escape(function.Function.Name)}(?!\w)")) line = GivingNothing.NotKnown;

            given.TryAdd(id, new FirstGiven(line, said.Groups["value"].Value));
        }

        return given;
    }

    /// <summary>What came of one function, in words.</summary>
    /// <param name="run">The run in which it gave back nothing, or null when none of its calls gave back anything else.</param>
    /// <param name="first">What its first call to give something back gave, and where from, in that run.</param>
    /// <param name="timeout">How long the copy was given to end: 10 seconds, or three times what the program took as it is.</param>
    internal static string Said(GivesNothing function, BraceCode code, string file, TargetRunResult? run, FirstGiven? first, TimeSpan timeout)
    {
        var missing = function.Missing;
        var gives = $"{Code(function.Function.Name)} gives back {missing} {WhatIfNone.WhereItGivesIt(function.Lines, code.Text)}.";

        if (run is null || first is null && run.Outcome != RunOutcome.TimedOut)
            return $"{gives} None of its calls gave back anything else when the program ran, so {missing} in place of a value was not tried.";

        if (run.Outcome == RunOutcome.TimedOut)
        {
            return $"{gives} A copy of the program in which the first of its calls to give back something else gave back {missing} instead " +
                   $"did not end within {timeout.TotalSeconds:0} seconds, so what it would do was not seen.";
        }

        var call = first!.Line switch
        {
            GivingNothing.NotKnown => "the first of its calls to give back a value",
            GivingNothing.CalledFromOutside => "its first call to give back a value, made from outside this file",
            var line => $"its call on line {line}",
        };
        var inCopy = $"{gives} In a copy of the program in which {call}, which gave back {Shown(first.Value)}, gave back {missing} instead, the program";

        if (run.Error is { } error)
        {
            // A program that ends with 0 was not stopped by what it printed: a warning of Perl's or PHP's, an error PowerShell goes on past.
            return run.ExitCode == 0
                ? $"{inCopy} printed {CarriedOnPast.WhatItWas(error) ?? "an error"}{WhereItWas(error, file)} and carried on to its end: {Named(error)} - as it is, it prints none."
                : $"{inCopy} stopped{WhereItWas(error, file)} with {Named(error)} - as it is, it runs to its end.";
        }

        return run.Outcome == RunOutcome.ExitedClean
            ? $"{inCopy} still ended without an error."
            : $"{inCopy} ended with exit code {run.ExitCode} and printed no error Axiom could read - as it is, it ends with 0.";
    }

    /// <summary>On a line of the file, of another of the program's files, or nowhere that can be said.</summary>
    private static string WhereItWas(ParsedError error, string file)
    {
        if (LocalFixContext.OwnFrame(error) is not { Line: { } line } frame || frame.Origin is not (FrameOrigin.FirstParty or FrameOrigin.Unknown)) return "";
        var inThisFile = frame.File is null || string.Equals(Path.GetFileName(frame.File), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase);
        return $" on line {line}{(inThisFile ? "" : $" of {Path.GetFileName(frame.File)}")}";
    }

    private static string Named(ParsedError error)
    {
        var type = error.ShortExceptionType ?? error.ErrorCode;
        var message = error.Message?.ReplaceLineEndings(" ").Trim().TrimEnd('.') ?? "";
        if (type is null) return message;
        if (message.Length == 0) return type;

        // Go's message begins with what kind of error it is, and so does Axiom's crash report; a warning has been called one already.
        var alreadySaid = message.StartsWith(type.Replace('-', ' '), StringComparison.OrdinalIgnoreCase) ||
                          CarriedOnPast.WhatItWas(error)?.EndsWith(type, StringComparison.OrdinalIgnoreCase) == true;
        return alreadySaid ? message : $"{type}: {message}";
    }

    /// <summary>What was given, as the copy wrote it - 60 characters of it at most - or only its class, when that is all that can be told.</summary>
    private static string Shown(string value) =>
        value == "an address" || AnAddress().IsMatch(value) ? "an address"
        : ObjectWithoutItsValue().Match(value) is { Success: true } held ? $"an object of {Code(held.Groups["type"].Value)}"
        : Code(value.Length > 60 ? value[..60] : value);

    private static string Code(string text) => $"`{text}`";
}
