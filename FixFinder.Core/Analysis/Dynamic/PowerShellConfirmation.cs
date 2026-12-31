using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// What the analyses predicted of a PowerShell function, tried for real: the function is called with exactly the values that
/// should break it - <c>Get-Mean -Marks @()</c> - and only if PowerShell gives the predicted error on the predicted line does
/// the finding become certain.
/// </summary>
/// <remarks>
/// A script can delete files, stop services and change a computer's settings, and a path left out can mean every file there
/// is, so a function is called only when all it does, and all that the functions of the file it calls do, is work out values:
/// <see cref="PowerShellTrialScript"/> reads them with PowerShell's own parser first, and calls nothing where any part of them
/// is not on its lists. The copy it loads keeps the file's functions and the names given a plain value, each on its own line, so
/// the script's own top-level code never runs. An error stops only the statement it happens in, so the function goes on past
/// it: what is read is the errors PowerShell gave, and an error the function catches is not one of them.
/// </remarks>
public static partial class PowerShellConfirmation
{
    /// <summary>The most failing inputs worked out a standard check runs: <see cref="Checking.CheckLimits.Standard"/>.</summary>
    public const int MostRuns = 6;
    private const int LongestList = 100;
    private const string CopyFile = "program_copy.ps1";
    private const string TrialFile = "tries_it.ps1";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Whether a finding's failing input can be run: an error PowerShell gives in words of its own, worked out for a function of a script.</summary>
    public static bool Runnable(AnalysisFinding finding) =>
        finding.WitnessValues is { Count: > 0 } && finding.Function is not null && FindingFactory.PowerShellSays(finding.CheckId) && RunsIn(finding.Span.File);

    /// <summary>Whether a failing input worked out for a function of this file can be run here: a PowerShell script or module.</summary>
    public static bool RunsIn(string file) => Path.GetExtension(file).ToLowerInvariant() is ".ps1" or ".psm1";

    /// <summary>
    /// Runs the failing inputs worked out that can be run, at most <paramref name="mostRuns"/>: a run that fails as worked out
    /// makes its finding certain, and one that goes to its end with no error is held against it.
    /// </summary>
    /// <param name="priorityOf">
    /// How high each finding's function comes in which to look at first before any run: with more failing inputs than
    /// <paramref name="mostRuns"/>, the highest are run. Null runs them in the order they were found.
    /// </param>
    /// <param name="mostRuns">The most to run: <see cref="MostRuns"/>, unless a deep check asks for more.</param>
    public static async Task<IReadOnlyList<AnalysisFinding>> ConfirmAsync(IReadOnlyList<AnalysisFinding> findings, IrProgram program, string powerShell,
        CancellationToken cancellationToken, Func<AnalysisFinding, int>? priorityOf = null, int mostRuns = MostRuns)
    {
        var runs = await RunsAtOnce.EachAsync(RunsChosen.Of(findings, Runnable, priorityOf, mostRuns),
            async item => (item.Index, Called: await CallAsync(item.Finding, program, [], powerShell, cancellationToken)), cancellationToken);

        var confirmed = findings.ToList();
        foreach (var (index, called) in runs)
        {
            if (called is not { WentToItsEnd: var wentToItsEnd }) continue;

            var finding = confirmed[index];
            if (called.Errors.FirstOrDefault(error => error.Line == finding.Span.Line && IsPredicted(error, finding)) is { } predicted)
                confirmed[index] = finding with { Confidence = Confidence.Certain, Confirmation = $"Running {called.Call} gave the error \"{predicted.Message}\" on line {predicted.Line}." };
            else if (wentToItsEnd && !called.MetAnError && Contest.CanBeContested(finding, LongestList) && Contest.GivesEveryParameter(finding, called.Parameters))
                confirmed[index] = Contest.Against(finding, $"Running {called.Call}, with every value it was worked out to fail with, went to its end with no error.");
        }

        return confirmed;
    }

    /// <summary>
    /// Calls the function again with the values that broke it - the call that confirmed <paramref name="finding"/> - in the same
    /// kind of copy of its file, with <paramref name="changes"/> written in: what a fix does to the failure. Only changes inside a
    /// function, as nothing else of the copy runs as it does in the script. Null for a finding no run could confirm.
    /// </summary>
    public static async Task<CalledAgain?> CallAgainAsync(AnalysisFinding finding, IrProgram program, IReadOnlyList<LocalFix> changes, string powerShell,
        CancellationToken cancellationToken)
    {
        if (!Runnable(finding)) return null;

        if (await CallAsync(finding, program, changes, powerShell, cancellationToken) is not { } called)
            return new CalledAgain(RunAgainOutcome.NotRun, $"the call that broke line {finding.Span.Line} could not be made again in a copy with the change");

        if (called.Errors.FirstOrDefault(error => IsPredicted(error, finding)) is { } still)
            return new CalledAgain(RunAgainOutcome.StillFails, $"{called.Call} still gives the error \"{still.Message}\"");
        if (called.Errors is [var other, ..])
            return new CalledAgain(RunAgainOutcome.FailsOtherwise, $"{called.Call} now gives the error \"{other.Message}\" instead");
        return called.WentToItsEnd
            ? new CalledAgain(RunAgainOutcome.RunsToItsEnd, $"{called.Call} now gives no error")
            : new CalledAgain(RunAgainOutcome.NotRun, $"{called.Call} gave nothing back within {RunTimeout.TotalSeconds:0} seconds");
    }

    private static bool IsPredicted(ErrorGiven error, AnalysisFinding finding) => FindingFactory.PowerShellFamily(error.Message) == finding.CheckId;

    /// <summary>An error PowerShell gave: its message, and the line of the program's file it was given on - 0 where that is not a line of it.</summary>
    private sealed record ErrorGiven(int Line, string Message);

    /// <summary>What a call showed.</summary>
    /// <param name="Call">The call as the report writes it, in backquotes.</param>
    /// <param name="Errors">The errors it gave that the function did not catch, in the order given.</param>
    /// <param name="MetAnError">Whether any error happened on the way, one the function caught or silenced among them.</param>
    /// <param name="WentToItsEnd">Whether the function came back in the time it was given.</param>
    /// <param name="Parameters">The function's parameters, by their names in the reader's form.</param>
    private sealed record Called(string Call, IReadOnlyList<ErrorGiven> Errors, bool MetAnError, bool WentToItsEnd, IReadOnlyList<string> Parameters);

    /// <summary>
    /// Calls the function a finding is in with the finding's values, in a copy of its file with <paramref name="changes"/> written
    /// in. Null where the call cannot be written down, a change is outside every function, or the function does more than work
    /// out values.
    /// </summary>
    private static async Task<Called?> CallAsync(AnalysisFinding finding, IrProgram program, IReadOnlyList<LocalFix> changes, string powerShell, CancellationToken cancellationToken)
    {
        var file = Path.GetFullPath(finding.Span.File);
        var functions = program.Functions.Where(function => function.Name != IrFunction.ModuleBody && function.EnclosedBy == IrFunction.ModuleBody &&
            string.Equals(Path.GetFullPath(function.Span.File), file, StringComparison.OrdinalIgnoreCase)).ToList();

        // Of two functions of one name, the one that runs is the last defined when the call is made.
        if (functions.Where(function => function.FullName == finding.Function).ToList() is not [var function] || !FunctionName().IsMatch(function.Name)) return null;
        if (finding.WitnessValues!.Any(value => value.TypedAt is not null) || ArgumentsOf(function, finding.WitnessValues!) is not { } arguments) return null;
        if (!changes.All(change => functions.Any(each => change.StartLine > each.Span.Line && change.StartLine - 1 + change.RemoveCount < each.Span.EndLine))) return null;

        var call = arguments.Length == 0 ? function.Name : $"{function.Name} {arguments}";
        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-confirm", Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, CopyFile);
            if (changes.Count == 0) File.Copy(file, copy);
            else if (SourceFile.Read(file) is { } source && CalledAgain.WithChanges(source.Lines, changes) is { } changed)
                await File.WriteAllTextAsync(copy, string.Join("\r\n", changed) + "\r\n", new UTF8Encoding(true), cancellationToken);
            else return null;

            var trial = Path.Combine(folder, TrialFile);
            await File.WriteAllTextAsync(trial, PowerShellTrialScript.Source, new UTF8Encoding(true), cancellationToken);

            var ran = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = powerShell,
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{trial}\" \"{copy}\" \"{function.Name}\" \"{Convert.ToBase64String(Encoding.UTF8.GetBytes(call))}\"",
                WorkingDirectory = folder,
                Timeout = RunTimeout,
                StandardInput = "",
            }, cancellationToken);

            var said = ran.Lines.Select(line => line.Text).Where(text => text.StartsWith(PowerShellTrialScript.Said, StringComparison.Ordinal))
                .Select(text => text[PowerShellTrialScript.Said.Length..]).ToList();

            // It says it is calling the function just before it does, so nothing said is a function it does not call.
            if (said is not [PowerShellTrialScript.Calling, .. var given]) return null;
            var errors = given.Select(ErrorOf).OfType<ErrorGiven>().ToList();
            return new Called($"`{call}`", errors, given.Contains(PowerShellTrialScript.MetAnError), given.Contains(PowerShellTrialScript.CameBack), [.. function.Parameters.Select(parameter => parameter.Name)]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static ErrorGiven? ErrorOf(string said) =>
        said.Split('|', 3) is [PowerShellTrialScript.Error, var line, var message] && int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            ? new ErrorGiven(number, message)
            : null;

    /// <summary>
    /// A call's arguments, each by its parameter's name: <c>-Marks @()</c>. A parameter the values say nothing of is left out, as a
    /// call that does not need it leaves it out. Null when one of the values cannot be written.
    /// </summary>
    private static string? ArgumentsOf(IrFunction function, IReadOnlyList<WitnessValue> values)
    {
        var arguments = new List<string>();
        foreach (var parameter in function.Parameters)
        {
            if (values.FirstOrDefault(value => value.Parameter == parameter.Name) is not { } given) continue;

            var name = IrText.AsWritten(parameter.Name).TrimStart('$');
            if (!ParameterName().IsMatch(name) || Written(given, parameter.Type) is not { } value) return null;

            // A switch takes its value only when it is written against its name.
            arguments.Add(given.Kind == WitnessKind.Truth ? $"-{name}:{value}" : $"-{name} {value}");
        }

        return string.Join(" ", arguments);
    }

    /// <summary>A witness's value as PowerShell writes it; null when it cannot be written.</summary>
    private static string? Written(WitnessValue value, IrType type)
    {
        var count = value.Value.IsInteger && value.Value >= 0 && value.Value <= LongestList ? (int)value.Value.Numerator : -1;
        return value.Kind switch
        {
            WitnessKind.Nothing => "$null",
            WitnessKind.Truth => value.Value.IsZero ? "$false" : "$true",
            WitnessKind.WholeNumber or WitnessKind.Number when value.Value.IsInteger => value.Value.Numerator.ToString(CultureInfo.InvariantCulture),
            WitnessKind.WholeNumber or WitnessKind.Number => value.Value.ToDouble().ToString("R", CultureInfo.InvariantCulture),
            WitnessKind.Characters or WitnessKind.Text when count >= 0 => $"'{value.TextOf('a', count)}'",
            WitnessKind.Items when count == 0 && type.Name == "Dictionary" => "@{}",
            WitnessKind.Items when count >= 0 && type.Name != "Dictionary" => "@(" + string.Join(", ", Enumerable.Repeat("0", count)) + ")",
            _ => null,
        };
    }

    /// <summary>A function's name that can stand in a call as it is.</summary>
    [GeneratedRegex(@"^[A-Za-z_][\w-]*$")]
    private static partial Regex FunctionName();

    [GeneratedRegex(@"^[A-Za-z_]\w*$")]
    private static partial Regex ParameterName();
}
