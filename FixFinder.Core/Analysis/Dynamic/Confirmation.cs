using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// Hybrid static and dynamic analysis: what the static checks predicted - this line fails when `values` is empty - is
/// tried for real. The function, or for top-level code the whole program, is run under the probe with exactly those
/// inputs - and a parameter of the function they leave free, one the failing way does not turn on, given what the
/// program's own call passes it, or 0. Only if it stops with the predicted error on the predicted line does the finding
/// become certain, and the report then says what ran, each value it chose, the values at that moment and the lines it went
/// through. A function called with every value the failing way turns on, and nothing chosen, that goes to its end without
/// stopping is held against the finding instead - see <see cref="Contest"/>.
/// </summary>
public static partial class Confirmation
{
    /// <summary>The most failing inputs worked out a standard check runs: <see cref="Checking.CheckLimits.Standard"/>.</summary>
    public const int MostRuns = 6;
    private const int LongestList = 100;

    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    [GeneratedRegex(@"[A-Za-z_]\w*")]
    private static partial Regex Identifier();

    /// <summary>Whether a finding's failing input can be run: one worked out for a function of a Python file, by a check whose error is known.</summary>
    public static bool Runnable(AnalysisFinding finding) =>
        finding.WitnessValues is { Count: > 0 } && Expected(finding.CheckId).Length > 0 && finding.Function is not null && RunsIn(finding.Span.File);

    /// <summary>Whether a failing input worked out for a function of this file can be run here: a Python file's.</summary>
    public static bool RunsIn(string file) => Path.GetExtension(file).Equals(".py", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Runs the failing inputs worked out that can be run, at most <paramref name="mostRuns"/>: a run that fails as worked out
    /// makes its finding certain, and one that goes to its end is held against it.
    /// </summary>
    /// <param name="priorityOf">
    /// How high each finding's function comes in which to look at first before any run: with more failing inputs than
    /// <paramref name="mostRuns"/>, the highest are run. Null runs them in the order they were found.
    /// </param>
    /// <param name="mostRuns">The most to run: <see cref="MostRuns"/>, unless a deep check asks for more.</param>
    /// <param name="keep">Told of each call to a function that failed as worked out, to keep for later checks to run again.</param>
    public static async Task<IReadOnlyList<AnalysisFinding>> ConfirmAsync(IReadOnlyList<AnalysisFinding> findings, string interpreter,
        CancellationToken cancellationToken, Func<AnalysisFinding, int>? priorityOf = null, int mostRuns = MostRuns, Action<KeptFailure>? keep = null)
    {
        var runs = await RunsAtOnce.EachAsync(RunsChosen.Of(findings, Runnable, priorityOf, mostRuns),
            async item => (item.Index, Shown: await TryAsync(item.Finding, interpreter, cancellationToken)), cancellationToken);

        var confirmed = findings.ToList();
        foreach (var (index, shown) in runs)
        {
            if (shown is not { } seen) continue;
            if (seen.Kept is { } failed) keep?.Invoke(failed);

            confirmed[index] = seen.WentToItsEnd is { } wentToItsEnd
                ? Contest.Against(confirmed[index], wentToItsEnd)
                : confirmed[index] with
                {
                    Confidence = Confidence.Certain,
                    Confirmation = seen.Evidence,
                    State = seen.State,
                };
        }

        return confirmed;
    }

    /// <summary>
    /// What one run given a finding's witness showed: the failure as predicted, with what the variables held at the line, and
    /// for a call to a function the call itself, to keep; or, for a run that could have shown it, the run going to its end
    /// without it.
    /// </summary>
    private sealed record Tried(string? Evidence, StateTrace? State, string? WentToItsEnd, KeptFailure? Kept = null);

    private static string[] Expected(string check) => check switch
    {
        "analysis-division-by-zero" => ["ZeroDivisionError"],
        "analysis-null-used" => ["AttributeError", "TypeError"],
        "analysis-index-out-of-range" or "analysis-empty-collection" => ["IndexError"],
        "analysis-property-broken" => ["AssertionError"],
        _ => [],
    };

    private static async Task<Tried?> TryAsync(AnalysisFinding finding, string interpreter, CancellationToken cancellationToken)
    {
        var values = finding.WitnessValues!;
        var file = finding.Span.File;
        var typed = values.Where(v => v.TypedAt is not null).OrderBy(v => v.TypedAt).ToList();
        var input = string.Concat(typed.Select(v => Typed(v) + "\n"));

        Trace? trace;
        string ran;
        List<KeptArgument>? keptArguments = null;

        if (finding.Function == IrFunction.ModuleBody)
        {
            if (typed.Count != values.Count) return null;

            trace = await PythonProbe.RunAsync(interpreter, file, input, RunTimeout, cancellationToken, finding.Span.Line);
            ran = "the program, typing " + string.Join(" then ", typed.Select(v => $"`{Typed(v)}`"));
        }
        else
        {
            var arguments = values.Where(v => v.Parameter is not null).ToList();
            if (finding.Function!.Contains('.') || arguments.Any(v => Literal(v) is null)) return null;

            keptArguments = [.. arguments.Select(v => new KeptArgument(v.Parameter!, Literal(v)!))];
            var literal = ArgumentsLiteral(keptArguments);
            trace = await PythonProbe.CallAsync(interpreter, file, finding.Function, literal, input, RunTimeout, cancellationToken, finding.Span.Line);
            ran = $"`{finding.Function}({string.Join(", ", arguments.Select(v => $"{IrText.AsWritten(v.Parameter!)}={Literal(v)}"))})`" +
                  (trace is { Filled.Count: > 0 } ? $" - {FilledSaid(trace.Filled)} -" : "");
        }

        // A function called with every value the failing way turns on, that raised nothing and did not end the program: the line
        // was run, or never reached, with the values it was predicted to fail for. The lines a run recorded say which, unless
        // they were cut short. A run that gave a parameter a value of its own choosing is not held against the finding: only
        // a failure as predicted counts from it.
        if (trace is { Error: null, Exited: false, Filled.Count: 0 } && finding.Function != IrFunction.ModuleBody && Contest.CanBeContested(finding, LongestList))
        {
            bool? lineRan = trace.Lines.Contains(finding.Span.Line) ? true : trace.Cut ? null : false;
            return new Tried(null, null, Contest.WentToItsEnd(ran, finding.Span.Line, lineRan));
        }

        if (trace is not { Error: { } error } || trace.ErrorLine != finding.Span.Line || !Expected(finding.CheckId).Contains(error)) return null;

        var said = trace.Message is { Length: > 0 } message ? $"{error}: {message}" : error;
        var ranThrough = NotebookScript.Of(file) is { } notebook ? CellByCell(trace.Lines, notebook) : TraceCompression.Compress(trace.Lines);

        var evidence = $"Running {ran} stopped with {said} on line {trace.ErrorLine}{At(trace, file)}. Lines it ran: {ranThrough}" +
                       (trace.Cut ? " …" : "") + ".";

        // The same run recorded what the variables held each time it reached the line, so the table costs nothing
        // extra and every value in it is one the program really held.
        var state = StateTrace.From(finding.Span.Line, trace.Watched, Mentioned(file, finding.Span.Line), failedOnLastPass: true, trace.WatchedCut);

        var kept = keptArguments is null
            ? null
            : new KeptFailure(file, file, finding.Function!, keptArguments, input, error, finding.Span.Line, DateTimeOffset.Now);
        return new Tried(evidence, state, null, kept);
    }

    /// <summary>
    /// The parameters the failing input left free, as the run said what it gave them, those from the same call together:
    /// "`total` given 10 and `factor` given 2, as the call on line 6 gives them; `offset` given 0, as no call in the file
    /// passes it a value written out".
    /// </summary>
    private static string FilledSaid(IReadOnlyList<FilledParameter> filled) =>
        string.Join("; ", filled.GroupBy(parameter => parameter.CalledOn).Select(fromOneCall =>
        {
            var given = fromOneCall.Select(parameter => $"`{parameter.Name}` given {parameter.Value}").ToList();
            var listed = given.Count == 1 ? given[0] : string.Join(", ", given.SkipLast(1)) + " and " + given[^1];
            var itOrThem = given.Count == 1 ? "it" : "them";

            return fromOneCall.Key is { } line
                ? $"{listed}, as the call on line {line} gives {itOrThem}"
                : $"{listed}, as no call in the file passes {itOrThem} {(given.Count == 1 ? "a value" : "values")} written out";
        }));

    /// <summary>
    /// The lines a run of a notebook's code went through, cell by cell and counted in each cell as Jupyter counts them -
    /// "cell 2: 1-4; cell 3: (2-3)×4, 5" - leaving out any line FixFinder put in itself to run the notebook.
    /// </summary>
    private static string CellByCell(IReadOnlyList<int> lines, NotebookScript notebook)
    {
        const int longestText = 240;
        var stretches = new List<(int Cell, List<int> Lines)>();

        foreach (var line in lines)
        {
            if (notebook.PlaceOf(line) is not { } place) continue;

            if (stretches.Count == 0 || stretches[^1].Cell != place.Cell) stretches.Add((place.Cell, []));
            stretches[^1].Lines.Add(place.Line);
        }

        var text = string.Join("; ", stretches.Select(stretch => $"cell {stretch.Cell}: {TraceCompression.Compress(stretch.Lines)}"));
        return text.Length <= longestText ? text : text[..longestText].TrimEnd(',', ';', ' ') + " …";
    }

    /// <summary>The names written on one line of the file, which are the variables that line's behaviour turns on.</summary>
    private static IReadOnlyCollection<string> Mentioned(string file, int number)
    {
        try
        {
            var line = File.ReadLines(file).Skip(number - 1).FirstOrDefault() ?? "";
            return [.. Identifier().Matches(line).Select(m => m.Value).Distinct(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The values, at the moment it failed, of the variables the failing line uses.</summary>
    private static string At(Trace trace, string file)
    {
        string line;
        try
        {
            line = File.ReadLines(file).Skip(trace.ErrorLine!.Value - 1).FirstOrDefault() ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }

        var used = Identifier().Matches(line).Select(m => m.Value).Distinct()
            .Where(trace.Values.ContainsKey).Take(4)
            .Select(name => $"`{name}` was {trace.Values[name]}")
            .ToList();

        return used.Count == 0 ? "" : ", where " + string.Join(" and ", used);
    }

    private static string Typed(WitnessValue value) => value.Kind switch
    {
        WitnessKind.Characters => new string('x', (int)Math.Min(value.Value.ToDouble(), LongestList)),
        WitnessKind.WholeNumber => value.Value.Numerator.ToString(CultureInfo.InvariantCulture),
        _ => value.Value.ToDouble().ToString("R", CultureInfo.InvariantCulture),
    };

    /// <summary>The value as Python source, or null when it cannot be written down exactly.</summary>
    private static string? Literal(WitnessValue value) => value.Kind switch
    {
        WitnessKind.Nothing => "None",
        WitnessKind.Truth => value.Value.IsZero ? "False" : "True",
        WitnessKind.WholeNumber when value.Value.IsInteger => value.Value.Numerator.ToString(CultureInfo.InvariantCulture),
        WitnessKind.Number => value.Value.IsInteger ? value.Value.Numerator.ToString(CultureInfo.InvariantCulture) : value.Value.ToDouble().ToString("R", CultureInfo.InvariantCulture),
        WitnessKind.Items when value.Value.IsInteger && value.Value <= LongestList => "[" + string.Join(", ", Enumerable.Repeat("0", (int)value.Value.Numerator)) + "]",
        WitnessKind.Characters when value.Value.IsInteger && value.Value <= LongestList => "'" + new string('a', (int)value.Value.Numerator) + "'",
        _ => null,
    };
}
