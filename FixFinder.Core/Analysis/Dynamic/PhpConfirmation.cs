using System.Globalization;
using System.Numerics;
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
/// What the analyses predicted of a PHP function, tried for real: the function is called with exactly the values that should
/// break it - <c>average([])</c> - and only if PHP gives the predicted error or warning, on the predicted line, does the
/// finding become certain.
/// </summary>
/// <remarks>
/// The function runs in a copy of its file with nothing left in it but the functions and classes it can come to use, each on its
/// own lines, and only where all of those do no more than work out values and print: see <see cref="PhpReach"/>. So the program's
/// own top-level code never runs, and neither does anything that writes a file, asks a database or sends a page. A method is
/// called on an object made from nothing, or not called. PHP goes on past a warning, so every warning given is read, along with
/// the error that ends the call. A parameter that the failing values say nothing of is left out where the function lets it be,
/// and is otherwise given a plain value of its type.
/// </remarks>
public static partial class PhpConfirmation
{
    /// <summary>The most failing inputs worked out a standard check runs: <see cref="CheckLimits.Standard"/>.</summary>
    public const int MostRuns = 6;
    private const int LongestList = 100;
    private const int LongestWrittenOut = 5;
    private const string CopyFile = "program_copy.php";
    private const string TrialFile = "tries_it.php";
    private const string Said = "FIXFINDER|";
    private const string Calling = "calling", CarriedOn = "carried on past", Stopped = "stopped with", CameBack = "came back";

    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Whether a finding's failing input can be run: an error or a warning of PHP's own, worked out for a function of a PHP file.</summary>
    public static bool Runnable(AnalysisFinding finding) =>
        finding.WitnessValues is { Count: > 0 } && finding.Function is not null && RunsIn(finding.Span.File) &&
        finding.CheckId is "analysis-division-by-zero" or "analysis-null-used" or "analysis-empty-collection";

    /// <summary>Whether a failing input worked out for a function of this file can be run here: a PHP file's.</summary>
    public static bool RunsIn(string file) => Path.GetExtension(file).Equals(".php", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Runs the failing inputs worked out that can be run, at most <paramref name="mostRuns"/>: a run that fails as worked out
    /// makes its finding certain, and one that goes to its end with no error or warning is held against it.
    /// </summary>
    /// <param name="priorityOf">
    /// How high each finding's function comes in which to look at first before any run: with more failing inputs than
    /// <paramref name="mostRuns"/>, the highest are run. Null runs them in the order they were found.
    /// </param>
    /// <param name="mostRuns">The most to run: <see cref="MostRuns"/>, unless a deep check asks for more.</param>
    public static async Task<IReadOnlyList<AnalysisFinding>> ConfirmAsync(IReadOnlyList<AnalysisFinding> findings, IrProgram program, string php,
        CancellationToken cancellationToken, Func<AnalysisFinding, int>? priorityOf = null, int mostRuns = MostRuns)
    {
        var runs = await RunsAtOnce.EachAsync(RunsChosen.Of(findings, Runnable, priorityOf, mostRuns),
            async item => (item.Index, Called: await CallAsync(item.Finding, program, [], php, cancellationToken)), cancellationToken);

        var confirmed = findings.ToList();
        foreach (var (index, called) in runs)
        {
            if (called is null) continue;

            var finding = confirmed[index];
            if (called.Given.FirstOrDefault(given => given.Line >= finding.Span.Line && given.Line <= finding.Span.EndLine && IsPredicted(given, finding)) is { } predicted)
                confirmed[index] = finding with { Confidence = Confidence.Certain, Confirmation = $"Running {called.Call} {predicted.InWords} on line {predicted.Line}." };
            else if (called is { WentToItsEnd: true, Given.Count: 0, GivesEveryValue: true } && Contest.CanBeContested(finding, LongestList))
                confirmed[index] = Contest.Against(finding, $"Running {called.Call}, with every value it was worked out to fail with, went to its end with no error or warning.");
        }

        return confirmed;
    }

    /// <summary>
    /// Calls the function again with the values that broke it - the call that confirmed <paramref name="finding"/> - in the same
    /// kind of copy of its file, with <paramref name="changes"/> written in: what a fix does to the failure. Null for a finding no
    /// run could confirm.
    /// </summary>
    public static async Task<CalledAgain?> CallAgainAsync(AnalysisFinding finding, IrProgram program, IReadOnlyList<LocalFix> changes, string php,
        CancellationToken cancellationToken)
    {
        if (!Runnable(finding)) return null;

        if (await CallAsync(finding, program, changes, php, cancellationToken) is not { } called)
            return new CalledAgain(RunAgainOutcome.NotRun, $"the call that broke line {finding.Span.Line} could not be made again in a copy with the change");

        if (called.Given.FirstOrDefault(given => IsPredicted(given, finding)) is { } still)
            return new CalledAgain(RunAgainOutcome.StillFails, $"{called.Call} still {still.InWords}");
        if (called.Given is [.., var other])
            return new CalledAgain(RunAgainOutcome.FailsOtherwise, $"{called.Call} now {other.InWords} instead");
        return called.WentToItsEnd
            ? new CalledAgain(RunAgainOutcome.RunsToItsEnd, $"{called.Call} now returns with no error or warning")
            : new CalledAgain(RunAgainOutcome.NotRun, $"{called.Call} gave nothing back within {RunTimeout.TotalSeconds:0} seconds");
    }

    /// <summary>
    /// Whether what PHP gave is what the finding says it gives: the same kind of mistake, and - where PHP's words name the method or
    /// the property, or say what null was used for - the very words the finding quotes. Before 8.3 PHP wrote "on value of type null".
    /// </summary>
    private static bool IsPredicted(Given given, AnalysisFinding finding) =>
        FindingFactory.PhpFamily(given.Kind, given.Message) == finding.CheckId &&
        (finding.CheckId != "analysis-null-used" || finding.Message.Contains(given.Message.Replace("on value of type null", "on null", StringComparison.Ordinal), StringComparison.Ordinal) ||
         finding.Message.Contains("with an Error", StringComparison.Ordinal));

    /// <summary>What PHP gave: a warning it went on past, or the error that ended the call.</summary>
    /// <param name="Kind">The error's class, or "Warning", "Notice" or "Deprecated".</param>
    /// <param name="Line">The line of the program's file, or 0 for one that is not there.</param>
    private sealed record Given(string Kind, int Line, string Message, bool EndedTheCall)
    {
        /// <summary>What it did, to follow the call: <c>stopped with DivisionByZeroError: Division by zero</c>.</summary>
        public string InWords => EndedTheCall ? $"stopped with {Kind}: {Message}" : $"gave the {(Kind == "Deprecated" ? "deprecation notice" : Kind.ToLowerInvariant())} \"{Message}\"";
    }

    /// <summary>What a call showed.</summary>
    /// <param name="Call">The call as the report writes it, in backquotes.</param>
    /// <param name="Given">What PHP gave on the way, in order.</param>
    /// <param name="WentToItsEnd">Whether the function came back in the time it was given.</param>
    /// <param name="GivesEveryValue">Whether the finding gives a value for all that the function works from: each parameter, and no object it is a method of.</param>
    private sealed record Called(string Call, IReadOnlyList<Given> Given, bool WentToItsEnd, bool GivesEveryValue);

    /// <summary>
    /// Calls the function a finding is in with the finding's values, in a copy of its file with <paramref name="changes"/> written
    /// in. Null where the call cannot be written down, a change is outside every function and class, or the function can come to do
    /// more than work out values.
    /// </summary>
    private static async Task<Called?> CallAsync(AnalysisFinding finding, IrProgram program, IReadOnlyList<LocalFix> changes, string php, CancellationToken cancellationToken)
    {
        var file = Path.GetFullPath(finding.Span.File);
        var functions = program.AllFunctions.Where(function => string.Equals(Path.GetFullPath(function.Span.File), file, StringComparison.OrdinalIgnoreCase)).ToList();
        if (functions.Where(function => function.FullName == finding.Function).ToList() is not [{ IsGenerator: false } function]) return null;
        if (finding.WitnessValues!.Any(value => value.TypedAt is not null) || SourceFile.Read(file) is not { } source) return null;
        if (!changes.All(change => functions.Any(each => each.Name != IrFunction.ModuleBody && change.StartLine > each.Span.Line && change.StartLine - 1 + change.RemoveCount < each.Span.EndLine))) return null;

        IReadOnlyList<string>? copied = changes.Count == 0 ? source.Lines : CalledAgain.WithChanges(source.Lines, changes);
        if (copied is null || PhpReach.Of(file, string.Join("\n", copied) + "\n") is not { } reach || reach.Called(function.FullName) is not { } target ||
            ArgumentsOf(target.Function, finding.WitnessValues!) is not { } arguments || reach.OnlyWhatRuns(target) is not { } copy) return null;

        var written = string.Join(", ", arguments.Select(argument => argument.Name is { } name ? $"{name}: {argument.Value}" : argument.Value));
        string CallOf(string space) => target switch
        {
            { Class: null } => $"{space}{target.Function.Name}",
            { Class: { } type, Function.IsStatic: true } => $"{space}{type.Name}::{target.Function.Name}",
            { Class: { } type } => $"(new {space}{type.Name}())->{target.Function.Name}",
        };

        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-confirm", Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(folder);
            var plain = new UTF8Encoding(false);
            await File.WriteAllTextAsync(Path.Combine(folder, CopyFile), copy, plain, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, TrialFile), Trial(CallOf(reach.Namespace.Length > 0 ? $@"\{reach.Namespace}\" : @"\"), arguments), plain, cancellationToken);

            var ran = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = php,
                Arguments = $"-d auto_prepend_file= -d auto_append_file= -d memory_limit=128M \"{Path.Combine(folder, TrialFile)}\"",
                WorkingDirectory = folder,
                Timeout = RunTimeout,
                StandardInput = "",
            }, cancellationToken);

            var said = ran.Lines.Select(line => line.Text).Where(text => text.StartsWith(Said, StringComparison.Ordinal)).Select(text => text[Said.Length..]).ToList();

            // It says it is calling the function just before it does, so nothing said is a function that was not called.
            if (said is not [Calling, .. var after]) return null;
            return new Called($"`{CallOf("")}({written})`", [.. after.Select(GivenIn).OfType<Given>()], after.Contains(CameBack),
                (target.Class is null || target.Function.IsStatic) && Contest.GivesEveryParameter(finding, function.Parameters.Select(parameter => parameter.Name)));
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

    private static Given? GivenIn(string said) =>
        said.Split('|', 4) is [CarriedOn or Stopped, var kind, var lineText, var message] && int.TryParse(lineText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var line)
            ? new Given(kind, line, message, said.StartsWith(Stopped, StringComparison.Ordinal))
            : null;

    /// <summary>
    /// The file that is run: it takes in the copy, calls the function, and says each warning PHP gives on the way and the error
    /// that ends the call, each with its line in the copy. The values are given from an array, as a parameter taken by reference
    /// has to be given something that can change. Before PHP 8 a text could be run as code, so nothing is called there.
    /// </summary>
    private static string Trial(string function, IReadOnlyList<(string? Name, string Value)> arguments)
    {
        var given = string.Join(", ", arguments.Select(argument => argument.Value));
        var passed = string.Join(", ", arguments.Select((argument, place) => $"{(argument.Name is { } name ? name + ": " : "")}$given[{place}]"));
        return $$"""
            <?php
            (static function (): void {
                if (PHP_VERSION_ID < 80000) return;
                $copy = __DIR__ . DIRECTORY_SEPARATOR . '{{CopyFile}}';
                $say = static function (string ...$words): void {
                    echo "\n{{Said}}", implode('|', str_replace(["\r", "\n"], ' ', $words)), "\n";
                };
                $lineIn = static fn (string $file, int $line): string => basename($file) === '{{CopyFile}}' ? (string) $line : '0';
                set_error_handler(static function (int $kind, string $message, string $file, int $line) use ($say, $lineIn): bool {
                    $name = match ($kind) { E_WARNING, E_USER_WARNING => 'Warning', E_NOTICE, E_USER_NOTICE => 'Notice', E_DEPRECATED, E_USER_DEPRECATED => 'Deprecated', default => 'Error' };
                    if (error_reporting() & $kind) $say('{{CarriedOn}}', $name, $lineIn($file, $line), $message);
                    return true;
                });
                ob_start();
                require $copy;
                ob_end_clean();
                $given = [{{given}}];
                $say('{{Calling}}');
                try {
                    {{function}}({{passed}});
                    $say('{{CameBack}}');
                } catch (\Throwable $error) {
                    $say('{{Stopped}}', $error::class, $lineIn($error->getFile(), $error->getLine()), $error->getMessage());
                }
            })();
            """;
    }

    /// <summary>
    /// A call's arguments in PHP's words, each by its parameter's name where one before it is left out; null where one cannot be
    /// written. A parameter the values say nothing of is left out where it can be, and is otherwise given a plain value of its type.
    /// </summary>
    private static IReadOnlyList<(string? Name, string Value)>? ArgumentsOf(PhpFunction function, IReadOnlyList<WitnessValue> values)
    {
        var arguments = new List<(string? Name, string Value)>();
        var leftOneOut = false;
        foreach (var parameter in function.Parameters)
        {
            var given = values.FirstOrDefault(value => value.Parameter == "$" + parameter.Name);
            if (parameter.TakesTheRest && given is not null || !Name().IsMatch(parameter.Name)) return null;
            if (given is null && (parameter.Default is not null || parameter.TakesTheRest))
            {
                leftOneOut = true;
                continue;
            }

            if ((given is null ? PlainValue(parameter.Type) : Written(given)) is not { } value) return null;
            arguments.Add((leftOneOut ? parameter.Name : null, value));
        }

        return arguments;
    }

    /// <summary>A value of a type that makes nothing go wrong on its own - not nothing, not 0, not empty - or null for an object, which cannot be made up.</summary>
    private static string? PlainValue(PhpType? type)
    {
        if (type is null) return "1";
        foreach (var name in type.Names)
        {
            var value = name switch { "int" or "mixed" => "1", "float" => "1.0", "string" => "'a'", "bool" or "true" => "true", "false" => "false", "array" or "iterable" => "[1]", _ => null };
            if (value is not null) return value;
        }

        return type.MayBeNull ? "null" : null;
    }

    /// <summary>A witness's value as PHP writes it; null when it cannot be written.</summary>
    private static string? Written(WitnessValue value)
    {
        var count = value.Value.IsInteger && value.Value >= 0 && value.Value <= LongestList ? (int)value.Value.Numerator : -1;
        return value.Kind switch
        {
            WitnessKind.Nothing => "null",
            WitnessKind.Truth => value.Value.IsZero ? "false" : "true",
            WitnessKind.WholeNumber or WitnessKind.Number when value.Value.IsInteger =>
                BigInteger.Abs(value.Value.Numerator) <= long.MaxValue ? value.Value.Numerator.ToString(CultureInfo.InvariantCulture) : null,
            WitnessKind.WholeNumber or WitnessKind.Number => value.Value.ToDouble().ToString("R", CultureInfo.InvariantCulture),
            WitnessKind.Characters or WitnessKind.Text when count >= 0 => $"'{value.TextOf('a', count)}'",
            WitnessKind.Items when count > LongestWrittenOut => $"array_fill(0, {count}, 1)",
            WitnessKind.Items when count >= 0 => "[" + string.Join(", ", Enumerable.Repeat("1", count)) + "]",
            _ => null,
        };
    }

    [GeneratedRegex(@"^[A-Za-z_]\w*$")]
    private static partial Regex Name();
}
