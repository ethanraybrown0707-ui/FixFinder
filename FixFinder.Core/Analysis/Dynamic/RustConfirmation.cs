using System.Globalization;
using System.Numerics;
using System.Text;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// What the analyses predicted of a Rust function, tried for real: the function is called with exactly the values that
/// should break it - <c>average(&amp;[])</c> for a division by its length - from a main written at the end of a copy of its
/// file, whose own main is renamed so the program's never runs, and only if it panics as predicted on the predicted line
/// does the finding become certain.
/// </summary>
/// <remarks>
/// Only a function at the top level of its file - not a method - whose every parameter the witness gives a value that can be
/// written down, and that nothing it can come to run reaches outside the program: see <see cref="RustReach"/>. A parameter the
/// witness leaves free - any value takes the same path - is given 0, "", false, None or an empty list. The copy is built by
/// rustc alone, as a debug build, so one that needs another of the program's files or a crate does not build, which leaves the
/// finding as it was.
/// </remarks>
public static class RustConfirmation
{
    /// <summary>The most failing inputs worked out a standard check runs: <see cref="CheckLimits.Standard"/>.</summary>
    public const int MostRuns = 6;
    private const int LongestList = 100;
    private const int LongestWrittenOut = 5;
    private const string Said = "FIXFINDER|";

    /// <summary>What the main written for the call prints once the function has returned: no panic, line 0, and nothing more.</summary>
    private const string NothingThrown = Said + "|0|";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Whether a finding's failing input can be run: one worked out for a function of a Rust file, by a check whose panic is known.</summary>
    public static bool Runnable(AnalysisFinding finding) =>
        finding.WitnessValues is { Count: > 0 } && finding.Function is not null && RunsIn(finding.Span.File) &&
        finding.CheckId is "analysis-division-by-zero" or Failures.BelowZero or "analysis-index-out-of-range" or "analysis-null-used";

    /// <summary>Whether a failing input worked out for a function of this file can be run here: a Rust file's.</summary>
    public static bool RunsIn(string file) => RustProgram.IsRust(file);

    /// <summary>
    /// Runs the failing inputs worked out that can be run, at most <paramref name="mostRuns"/>: a run that fails as worked out
    /// makes its finding certain, and one that goes to its end is held against it.
    /// </summary>
    /// <param name="priorityOf">
    /// How high each finding's function comes in which to look at first before any run: with more failing inputs than
    /// <paramref name="mostRuns"/>, the highest are run. Null runs them in the order they were found.
    /// </param>
    /// <param name="mostRuns">The most to run: <see cref="MostRuns"/>, unless a deep check asks for more.</param>
    public static async Task<IReadOnlyList<AnalysisFinding>> ConfirmAsync(IReadOnlyList<AnalysisFinding> findings, IrProgram program, RustToolchains.Rustc rustc,
        CancellationToken cancellationToken, Func<AnalysisFinding, int>? priorityOf = null, int mostRuns = MostRuns)
    {
        var runs = await RunsAtOnce.EachAsync(RunsChosen.Of(findings, Runnable, priorityOf, mostRuns),
            async item => (item.Index, Shown: await TryAsync(item.Finding, program, rustc, cancellationToken)), cancellationToken);

        var confirmed = findings.ToList();
        foreach (var (index, shown) in runs)
        {
            if (shown is { Confirmed: { } evidence }) confirmed[index] = confirmed[index] with { Confidence = Confidence.Certain, Confirmation = evidence };
            else if (shown is { WentToItsEnd: { } wentToItsEnd }) confirmed[index] = Contest.Against(confirmed[index], wentToItsEnd);
        }
        return confirmed;
    }

    /// <summary>Whether a panic is the one a check predicts, by its words; <c>expect</c> panics with the words the line gives it.</summary>
    private static bool IsPredicted(string panicked, AnalysisFinding finding, string line) => finding.CheckId switch
    {
        "analysis-division-by-zero" => panicked is "attempt to divide by zero" or "attempt to calculate the remainder with a divisor of zero",
        Failures.BelowZero => panicked == "attempt to subtract with overflow",
        "analysis-index-out-of-range" => panicked.StartsWith("index out of bounds", StringComparison.Ordinal) || panicked.Contains("out of range for slice", StringComparison.Ordinal),
        "analysis-null-used" => panicked == "called `Option::unwrap()` on a `None` value" || panicked.Length > 0 && line.Contains($".expect(\"{panicked}\")", StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>
    /// What the call showed: the panic predicted, on the predicted line; or, for a call given a value of the witness for every
    /// parameter, the call going to its end without a panic - see <see cref="Contest"/>.
    /// </summary>
    private static async Task<(string? Confirmed, string? WentToItsEnd)?> TryAsync(AnalysisFinding finding, IrProgram program, RustToolchains.Rustc rustc,
        CancellationToken cancellationToken)
    {
        if (await CallAsync(finding, program, [], rustc, cancellationToken) is not { } called) return null;

        if (called.Outcome == NothingThrown && Contest.CanBeContested(finding, LongestList) && Contest.GivesEveryParameter(finding, called.ParameterNames))
            return (null, Contest.WentToItsEnd(called.Call, finding.Span.Line, lineRan: null));

        if (called.Outcome?[Said.Length..].Split('|', 3) is not [var panicked, var lineText, _] ||
            !int.TryParse(lineText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var line) ||
            line != finding.Span.Line || !IsPredicted(panicked, finding, called.PredictedLine)) return null;

        return ($"Running {called.Call} stopped with a panic - {panicked} - on line {line}.", null);
    }

    /// <summary>
    /// Calls the function again with the values that broke it - the call that confirmed <paramref name="finding"/> - in a copy of
    /// its file with <paramref name="changes"/> written in: what a fix does to the panic. Null when the call cannot be made, as for
    /// a finding no run confirmed.
    /// </summary>
    public static async Task<CalledAgain?> CallAgainAsync(AnalysisFinding finding, IrProgram program, IReadOnlyList<LocalFix> changes, RustToolchains.Rustc rustc,
        CancellationToken cancellationToken)
    {
        if (!Runnable(finding)) return null;
        if (await CallAsync(finding, program, changes, rustc, cancellationToken) is not { } called)
            return new CalledAgain(RunAgainOutcome.NotRun, $"the call that broke line {finding.Span.Line} could not be made again in a copy with the change");

        return CalledAgain.Read(called.Call, called.Outcome, NothingThrown, Said, panicked => IsPredicted(panicked, finding, called.PredictedLine),
            (panicked, _) => $"a panic - {panicked}", RunTimeout);
    }

    /// <summary>One call made: as the report writes it, the line its main printed - null when it printed none - the parameters' names, and the line predicted to fail.</summary>
    private sealed record Called(string Call, string? Outcome, IReadOnlyList<string> ParameterNames, string PredictedLine);

    /// <summary>
    /// Builds and runs a copy of the function's file with a main of its own - and with <paramref name="changes"/> written in, when
    /// there are any. The parameters are read from the file as it is: a change inside the function leaves them as they are. Null
    /// when the call cannot be written down, or the function can reach outside the program.
    /// </summary>
    private static async Task<Called?> CallAsync(AnalysisFinding finding, IrProgram program, IReadOnlyList<LocalFix> changes, RustToolchains.Rustc rustc,
        CancellationToken cancellationToken)
    {
        var file = finding.Span.File;
        var function = program.AllFunctions.FirstOrDefault(each => each.FullName == finding.Function && each.Owner is null &&
                                                                   string.Equals(Path.GetFullPath(each.Span.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase));
        if (function is null || finding.WitnessValues!.Any(value => value.TypedAt is not null)) return null;

        string source;
        try
        {
            source = (await File.ReadAllTextAsync(file, cancellationToken)).Replace("\r\n", "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (RustReach.Of(file, source) is not { } reach || !reach.StaysInTheProgram(function.Name) ||
            reach.TopLevel(function.Name) is not { } declared || CallOf(declared, finding.WitnessValues!) is not { } call) return null;

        var edition = RustBuild.EditionFor(RustProgram.Of(file), rustc);
        if (!rustc.Builds(edition)) return null;

        var lines = source.Split('\n');
        var predictedLine = lines.ElementAtOrDefault(finding.Span.Line - 1) ?? "";
        IReadOnlyList<string>? copied = changes.Count > 0 ? CalledAgain.WithChanges(lines, changes) : lines;
        if (copied is null || RustReach.Of(file, string.Join("\n", copied)) is not { } reachInCopy || !reachInCopy.StaysInTheProgram(function.Name)) return null;

        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-confirm", Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(folder);
            var fileName = Path.GetFileName(file);
            var built = Path.Combine(folder, RustBuild.Program);
            await File.WriteAllTextAsync(Path.Combine(folder, fileName), reachInCopy.WithoutItsMain() + MainThatCalls(call), new UTF8Encoding(false), cancellationToken);

            var compiled = await RunAsync(rustc.Program, $"--edition {edition} -A warnings -o \"{built}\" \"{fileName}\"", folder, cancellationToken);
            var outcome = File.Exists(built) && compiled.ExitCode == 0
                ? (await RunAsync(built, "", folder, cancellationToken)).Lines.Select(line => line.Text).LastOrDefault(text => text.StartsWith(Said, StringComparison.Ordinal))
                : null;
            return new Called($"`{call}`", outcome, [.. function.Parameters.Select(parameter => parameter.Name)], predictedLine);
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

    private static Task<TargetRunResult> RunAsync(string program, string arguments, string folder, CancellationToken cancellationToken) =>
        new TargetRunner().RunAsync(new TargetSpec
        {
            ExecutablePath = program,
            Arguments = arguments,
            WorkingDirectory = folder,
            Timeout = RunTimeout,
            StandardInput = "",
        }, cancellationToken);

    /// <summary>
    /// The main that calls the function: a panic is written out with the line it came from, which for <c>unwrap()</c> is the line
    /// that called it. Every name of the library's is written whole, as the file may have one of its own by the short name.
    /// </summary>
    private static string MainThatCalls(string call) => $$"""


        fn main() {
            ::std::panic::set_hook(::std::boxed::Box::new(|stopped| {
                let said = match stopped.payload().downcast_ref::<&str>() {
                    ::std::option::Option::Some(text) => text.to_string(),
                    ::std::option::Option::None => stopped.payload().downcast_ref::<::std::string::String>().cloned().unwrap_or_default(),
                };
                let line = stopped.location().map(|place| place.line()).unwrap_or(0);
                ::std::println!("{{Said}}{}|{}|", said.replace('|', "/").replace('\n', " "), line);
            }));
            let _ = {{call}};
            ::std::println!("{{NothingThrown}}");
        }
        """;

    /// <summary>The call with each parameter's value in Rust's words; null where one cannot be written.</summary>
    private static string? CallOf(RustFunction function, IReadOnlyList<WitnessValue> witness)
    {
        var arguments = new List<string>();
        foreach (var (pattern, type) in function.Parameters)
        {
            var given = pattern is RustBinding { Within: null } named ? witness.FirstOrDefault(value => value.Parameter == named.Name) : null;
            if (Written(type, given, function.TypeParameters) is not { } value) return null;
            arguments.Add(value);
        }

        // A type left open is given i32, which an empty list alone would not tell rustc.
        var types = function.TypeParameters.Count == 0 ? "" : $"::<{string.Join(", ", function.TypeParameters.Select(_ => "i32"))}>";
        return $"{function.Name}{types}({string.Join(", ", arguments)})";
    }

    /// <summary>A value of a type: the witness's, or where it leaves the parameter free the plainest one; null when it cannot be written.</summary>
    private static string? Written(RustType type, WitnessValue? given, IReadOnlyList<string> openTypes)
    {
        var count = given is { Kind: WitnessKind.Items or WitnessKind.Characters or WitnessKind.Text } counted
            ? counted.Value.IsInteger && counted.Value >= 0 && counted.Value <= LongestList ? (int)counted.Value.Numerator : -1
            : 0;
        if (count < 0) return null;

        switch (type)
        {
            case { Name: "&", Arguments: [{ Name: "str" }] } when IsLeftOr(given, WitnessKind.Characters, WitnessKind.Text):
                return $"\"{given?.TextOf('a', count)}\"";

            case { Name: "&", Arguments: [{ Name: "slice", Arguments: [var item] }] } when IsLeftOr(given, WitnessKind.Items):
                return Listed(item, count, openTypes) is { } items ? (type.Mutable ? "&mut " : "&") + items : null;

            case { Name: "&", Arguments: [var referred] }:
                return Written(referred, given, openTypes) is { } value ? (type.Mutable ? "&mut " : "&") + value : null;

            case { Name: "String" } when IsLeftOr(given, WitnessKind.Characters, WitnessKind.Text):
                return $"String::from(\"{given?.TextOf('a', count)}\")";

            case { Name: "Vec", Arguments: [var item] } when IsLeftOr(given, WitnessKind.Items):
                return Listed(item, count, openTypes) is { } held ? "vec!" + held : null;

            case { Name: "HashMap" or "BTreeMap" or "HashSet" or "BTreeSet" or "VecDeque" } when IsLeftOr(given, WitnessKind.Items) && count == 0:
                return $"std::collections::{type.Name}::new()";

            case { Name: "Option" } when IsLeftOr(given, WitnessKind.Nothing):
                return "None";

            case { Name: "bool" } when IsLeftOr(given, WitnessKind.Truth):
                return given is { Value.IsZero: false } ? "true" : "false";

            case { Name: "char" } when given is null:
                return "'a'";

            case { Name: "f32" or "f64" } when IsLeftOr(given, WitnessKind.Number, WitnessKind.WholeNumber):
                var real = (given?.Value.ToDouble() ?? 0).ToString("R", CultureInfo.InvariantCulture);
                return real.Contains('.') || real.Contains('E') ? real : real + ".0";
        }

        var whole = openTypes.Contains(type.Name) ? "i32" : type.Name;
        if (LimitsOf(whole) is not var (lowest, highest) || !IsLeftOr(given, WitnessKind.WholeNumber, WitnessKind.Number)) return null;
        if (given is null) return "0";
        return given.Value.IsInteger && given.Value.Numerator >= lowest && given.Value.Numerator <= highest ? given.Value.Numerator.ToString(CultureInfo.InvariantCulture) : null;
    }

    private static bool IsLeftOr(WitnessValue? given, params WitnessKind[] kinds) => given is null || kinds.Contains(given.Kind);

    /// <summary><c>[]</c>, <c>[0, 0]</c>, or <c>[0; 40]</c> for a long one.</summary>
    private static string? Listed(RustType item, int count, IReadOnlyList<string> openTypes)
    {
        if (count == 0) return "[]";
        if (Written(item, null, openTypes) is not { } each) return null;
        return count <= LongestWrittenOut ? $"[{string.Join(", ", Enumerable.Repeat(each, count))}]" : $"[{each}; {count}]";
    }

    /// <summary>The numbers a type of whole numbers holds; usize and isize as on a computer of 64 bits.</summary>
    private static (BigInteger Lowest, BigInteger Highest)? LimitsOf(string type)
    {
        if (!RustDeclared.IsWhole(new RustType(SourceSpan.None, type, []))) return null;

        var bits = type[1..] == "size" ? 64 : int.Parse(type.AsSpan(1), CultureInfo.InvariantCulture);
        return type[0] == 'u'
            ? (BigInteger.Zero, BigInteger.Pow(2, bits) - 1)
            : (-BigInteger.Pow(2, bits - 1), BigInteger.Pow(2, bits - 1) - 1);
    }
}
