using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>One part of how critical a function is: what was measured, in words, the points it scored and the most it could.</summary>
public sealed record CriticalityPart(string Measured, int Points, int Most);

/// <summary>
/// How critical one function is: the points its parts scored out of those that could be measured, as a score out of 100,
/// and the band the score is in.
/// </summary>
public sealed record FunctionCriticality(IrFunction Function, int Score, string Band, IReadOnlyList<CriticalityPart> Parts)
{
    /// <summary>
    /// The function's line of the list: "`average` on line 1: 74 of 100, high - called from 4 places (12 of 15), ...".
    /// </summary>
    public string Said =>
        $"{CallGraph.NameOf(Function)} on line {Function.Span.Line}: {Score} of 100, {Band} - " +
        string.Join(", ", Parts.Select(part => $"{part.Measured} ({part.Points} of {part.Most})"));
}

/// <summary>
/// What the V8 plan's heat map shows beside a function's criticality, from a check: its suspicion and its priority, each out
/// of 100, how many of the check's findings are in it, and how sure Axiom is of the surest of them - null when none is.
/// </summary>
public sealed record HeatBeside(int Suspicion, int Priority, int Findings, Checking.Confidence? Surest)
{
    /// <summary>As the map says it: "suspicion 95, priority 57, 2 findings, the surest certain" - "no finding" when none is in it.</summary>
    public string Said =>
        $"suspicion {Suspicion}, priority {Priority}, " +
        (Surest is { } surest ? $"{Findings} {(Findings == 1 ? "finding" : "findings")}, the surest {surest.ToString().ToLowerInvariant()}" : "no finding");

    /// <summary>What the map shows beside a function, from its weighing for the priority and the check's findings in it.</summary>
    public static HeatBeside Of(FunctionPriority weighed, IReadOnlyList<Checking.Finding> findingsInIt) =>
        new(weighed.Suspicion, weighed.Score, findingsInIt.Count, findingsInIt.Count == 0 ? null : findingsInIt.Min(finding => finding.Confidence));
}

/// <summary>
/// One function on the importance map: its name as the report writes it, its line, its criticality score and band, and -
/// on a map made in a check - its suspicion, priority and findings beside them.
/// </summary>
public sealed record HeatOfFunction(string Name, int Line, int Score, string Band)
{
    /// <summary>Its suspicion, priority and findings; null on a map made from the code alone, with no check's findings to weigh.</summary>
    public HeatBeside? Beside { get; init; }

    /// <summary>
    /// As a line of the map says it: "`mean` 52 standard" - and on a map made in a check, with what is beside it: "`mean` 52
    /// standard, suspicion 95, priority 57, 2 findings, the surest certain".
    /// </summary>
    public string Said => Beside is { } beside ? $"{Name} {Score} {Band}, {beside.Said}" : $"{Name} {Score} {Band}";
}

/// <summary>One file on the importance map: its name, its functions in the order the file has them, and how many more were left off.</summary>
public sealed record HeatOfFile(string File, IReadOnlyList<HeatOfFunction> Functions, int LeftOut)
{
    /// <summary>How many more functions the file has than the map shows - "and 4 more" - or nothing when it shows them all.</summary>
    public string LeftOutSaid => LeftOut > 0 ? $"and {LeftOut} more" : "";

    /// <summary>The file's line of the map: "`stats.py`: `mean` 52 standard, `median` 31 low, and 4 more".</summary>
    public string Said => $"`{File}`: {string.Join(", ", Functions.Select(function => function.Said))}" + (LeftOut > 0 ? $", and {LeftOut} more" : "");
}

/// <summary>
/// How critical each function of the file checked is - the criticality score, with the V8 plan's weights - from what can be
/// measured of it: how much of the program reaches it, how many places call it, how many functions it is connected to by
/// calls, what of security it handles - the kinds its names say, and how many places in it text runs as code, a command or
/// SQL - what kinds of sensitive data its names say it handles, how complex it is, its file's historical risk and how
/// much it runs. Each part's points are its share of the score, as the plan gives them - 20, 15, 15, 15, 10, 10, 10 and 5 -
/// added up, never weighted again, and the score is those points out of the most the parts measured could give, as a
/// score out of 100. How much it runs is the times it started in a run of a copy of the program with each function's
/// calls counted - see <see cref="Dynamic.CallCounts"/> - which only a deep check of a Python program makes; otherwise it
/// is left out of the most, never guessed, and so is the historical risk, for a file with neither git history nor an
/// earlier check. In a language other than Python, Java and C#, its security is read from its names alone, as the places
/// where text runs are not read.
/// </summary>
public static class Criticality
{
    /// <summary>The most functions listed, the most critical first.</summary>
    public const int MostSaid = 5;

    /// <summary>Why how much each function runs was not measured in a check that is not deep, or not of Python.</summary>
    public const string CountedOnlyInADeepCheck = "only a deep check of a Python program runs a copy of it to count each function's calls";

    /// <summary>Why how much each function runs was not measured in a check that did not run the program.</summary>
    public const string ProgramNotRun = "the program was not run";

    private const int DependencyMost = 15;
    private const int CentralityMost = 15;
    private const int ImpactMost = 20;
    private const int ComplexityMost = 10;
    private const int SensitivityMost = 10;
    private const int SecurityMost = 15;
    private const int HistoricalRiskMost = 5;
    private const int RuntimeMost = 10;

    /// <summary>Points for each place that calls it, each function it is connected to, and each caller that reaches it.</summary>
    private const int PointsPerCallingPlace = 3;
    private const int PointsPerConnectedFunction = 3;
    private const int PointsPerReachingCaller = 4;

    /// <summary>Points for each kind of sensitive data its names say it handles: money, credentials, medical records, permissions, personal details.</summary>
    private const int PointsPerKindOfSensitiveData = 2;

    /// <summary>Points for each kind of security its names say it handles: logins, authorisation, sessions, encryption, tokens.</summary>
    private const int PointsPerKindOfSecurity = 2;

    /// <summary>Points for each place where text runs as code, a shell command or SQL.</summary>
    private const int PointsPerPlaceWhereTextRuns = 5;

    /// <summary>
    /// Points for how much it runs: 2 for starting once in the run counted, and 2 more for each ten times as many - 4 from 10
    /// times, 6 from 100, 8 from 1,000 and the most, 10, from 10,000 - and none for a function that never started: 2 for
    /// each digit of the count, counted as written, so no rounding of a logarithm can put 1,000 below 8.
    /// </summary>
    public static int RuntimePoints(int timesStarted) =>
        timesStarted <= 0 ? 0 : Math.Min(RuntimeMost, 2 * timesStarted.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);

    /// <summary>
    /// The functions of <paramref name="chosenFile"/> - in every file when none is named - the most critical first, at
    /// most <see cref="MostSaid"/>, and none that scored nothing.
    /// </summary>
    /// <param name="historicalRiskOf">Each file's historical risk score out of 100, by its full path; null for a file it could not be measured for.</param>
    public static IReadOnlyList<FunctionCriticality> Of(IrProgram program, CallGraph graph, string? chosenFile, Func<string, int?> historicalRiskOf) =>
        Of(Measured(program, graph, historicalRiskOf), chosenFile);

    /// <summary>
    /// The functions of <paramref name="chosenFile"/>, the most critical first, from the program's functions already scored
    /// by <see cref="Measured"/> - so a check that says them as a list, by file and as a map scores them once.
    /// </summary>
    public static IReadOnlyList<FunctionCriticality> Of(IReadOnlyList<FunctionCriticality> scored, string? chosenFile) =>
        [.. scored
            .Where(measured => (chosenFile is null || SameFile(measured.Function.Span.File, chosenFile)) && measured.Score > 0)
            .OrderByDescending(measured => measured.Score).ThenBy(measured => measured.Function.Span.Line)
            .Take(MostSaid)];

    /// <summary>
    /// The program's files by their most critical function, the most critical first - "`stats.py`: most critical `mean` on
    /// line 3, 52 of 100, standard; of its 4 functions 1 standard and 3 low" - at most <see cref="MostSaid"/>; nothing for
    /// a program of one file, or of one file with functions scored.
    /// </summary>
    public static IReadOnlyList<string> ByFile(IrProgram program, CallGraph graph, Func<string, int?> historicalRiskOf) =>
        ByFile(Measured(program, graph, historicalRiskOf));

    /// <summary>The program's files by their most critical function, from its functions already scored by <see cref="Measured"/>.</summary>
    public static IReadOnlyList<string> ByFile(IReadOnlyList<FunctionCriticality> scored)
    {
        var files = scored
            .GroupBy(measured => Path.GetFullPath(measured.Function.Span.File), StringComparer.OrdinalIgnoreCase)
            .Select(file => (File: file.Key, Most: file.OrderByDescending(measured => measured.Score).ThenBy(measured => measured.Function.Span.Line).First(),
                             Bands: file.GroupBy(measured => measured.Band).ToDictionary(band => band.Key, band => band.Count()), Count: file.Count()))
            .ToList();
        if (files.Count < 2) return [];

        return [.. files.OrderByDescending(file => file.Most.Score).ThenBy(file => file.File, StringComparer.OrdinalIgnoreCase).Take(MostSaid)
            .Select(file => $"`{Path.GetFileName(file.File)}`: most critical {CallGraph.NameOf(file.Most.Function)} on line {file.Most.Function.Span.Line}, " +
                            $"{file.Most.Score} of 100, {file.Most.Band}; of its {Count(file.Count, "function")} " +
                            Joined([.. Bands.Where(file.Bands.ContainsKey).Select(band => $"{file.Bands[band]} {band}")]))];
    }

    /// <summary>The plan's bands, the most critical first.</summary>
    private static readonly string[] Bands = ["critical", "high", "standard", "low"];

    /// <summary>The most files the importance map shows, and the most functions of each.</summary>
    public const int MostFilesMapped = 20;
    public const int MostFunctionsMappedInAFile = 40;

    /// <summary>
    /// The importance map - the V7 plan's seventh phase: every function of every file of the program by its score and band,
    /// each file's in the order the file has them, so the map reads as the code does, and the files the most critical first,
    /// at most <see cref="MostFilesMapped"/> files and <see cref="MostFunctionsMappedInAFile"/> functions of each. Only for a
    /// program the lists do not already show whole: of more than one file, or of more than <see cref="MostSaid"/> functions;
    /// nothing otherwise.
    /// </summary>
    public static IReadOnlyList<HeatOfFile> Map(IrProgram program, CallGraph graph, Func<string, int?> historicalRiskOf) =>
        Map(Measured(program, graph, historicalRiskOf));

    /// <summary>
    /// The importance map, from the program's functions already scored by <see cref="Measured"/> - with, beside each
    /// function's criticality, what <paramref name="besideOf"/> gives for it: in a check, the V8 plan's heat map.
    /// </summary>
    /// <param name="besideOf">What to show beside each function's criticality - its suspicion, priority and findings; null for nothing.</param>
    public static IReadOnlyList<HeatOfFile> Map(IReadOnlyList<FunctionCriticality> measured, Func<IrFunction, HeatBeside?>? besideOf = null)
    {
        var files = measured.GroupBy(each => Path.GetFullPath(each.Function.Span.File), StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count < 2 && measured.Count <= MostSaid) return [];

        return [.. files
            .OrderByDescending(file => file.Max(each => each.Score)).ThenBy(file => file.Key, StringComparer.OrdinalIgnoreCase)
            .Take(MostFilesMapped)
            .Select(file =>
            {
                var inOrder = file.OrderBy(each => each.Function.Span.Line).ToList();
                return new HeatOfFile(Path.GetFileName(file.Key),
                    [.. inOrder.Take(MostFunctionsMappedInAFile).Select(each => new HeatOfFunction(CallGraph.NameOf(each.Function), each.Function.Span.Line, each.Score, each.Band)
                    {
                        Beside = besideOf?.Invoke(each.Function),
                    })],
                    Math.Max(0, inOrder.Count - MostFunctionsMappedInAFile));
            })];
    }

    /// <summary>Every function of the program that can be scored - not the code at the top of a file, nor a lambda - each scored.</summary>
    /// <param name="counted">How many times each function started in a run of a copy of the program, for how much it runs; null when no run was counted.</param>
    public static IReadOnlyList<FunctionCriticality> Measured(IrProgram program, CallGraph graph, Func<string, int?> historicalRiskOf,
        Dynamic.CountedRun? counted = null)
    {
        var historicalRiskByFile = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        int? HistoricalRiskOfFile(string file) =>
            historicalRiskByFile.TryGetValue(Path.GetFullPath(file), out var known) ? known : historicalRiskByFile[Path.GetFullPath(file)] = historicalRiskOf(Path.GetFullPath(file));

        var callsMadeBy = graph.Calls.ToLookup(call => call.Caller, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
        var whereTextRuns = Taint.KnowsWhereTextRuns(program.Language) ? new Taint(program, new CallTargets(program)) : null;

        return program.AllFunctions
            .Where(function => function.Name != IrFunction.ModuleBody && !function.Name.Contains(' ', StringComparison.Ordinal))
            .Select(function => Measure(function, graph, callsMadeBy, HistoricalRiskOfFile(function.Span.File), whereTextRuns?.PlacesWhereTextRuns(function),
                counted?.CallsOf(function)))
            .ToList();
    }

    /// <param name="historicalRisk">Its file's historical risk score out of 100; null when it could not be measured.</param>
    /// <param name="placesWhereTextRuns">How many places in it text runs as code, a command or SQL; null in a language where they are not known.</param>
    /// <param name="timesStarted">How many times it started in the run counted; null when no run was counted.</param>
    private static FunctionCriticality Measure(IrFunction function, CallGraph graph, ILookup<IrFunction, CallMade> callsMadeBy,
        int? historicalRisk, int? placesWhereTextRuns, int? timesStarted)
    {
        var callsInto = graph.CallsInto(function);
        var connected = callsInto.Select(call => call.Caller).Concat(callsMadeBy[function].Select(call => call.Callee))
            .Where(other => !ReferenceEquals(other, function)).Distinct(ReferenceEqualityComparer.Instance).Count();
        var reached = graph.CallersOf(function).Count;
        var complexity = Complexity.Of(function).Value;
        var sensitive = Sensitivity.NamedIn(function);
        var security = Sensitivity.SecurityNamedIn(function);

        var parts = new List<CriticalityPart>
        {
            new($"called from {Count(callsInto.Count, "place")}", Math.Min(DependencyMost, PointsPerCallingPlace * callsInto.Count), DependencyMost),
            new($"connected by calls to {Count(connected, "function")}", Math.Min(CentralityMost, PointsPerConnectedFunction * connected), CentralityMost),
            new($"reached by {Count(reached, "caller")} out to {CallGraph.FarthestCaller} calls away", Math.Min(ImpactMost, PointsPerReachingCaller * reached), ImpactMost),
            new($"complexity {complexity}", Math.Min(ComplexityMost, complexity - 1), ComplexityMost),
            new(sensitive.Count == 0 ? $"no names that say it handles {Sensitivity.EveryKind}" : $"names that say it handles {Sensitivity.Said(sensitive)}",
                Math.Min(SensitivityMost, PointsPerKindOfSensitiveData * sensitive.Count), SensitivityMost),
        };

        // What of security it handles: the kinds its names say and, where they are read, the places in it where text runs.
        var securityNamed = security.Count == 0 ? $"no names that say it handles {Sensitivity.EverySecurityKind}" : $"names that say it handles {Sensitivity.Said(security)}";
        var securityPoints = PointsPerKindOfSecurity * security.Count + PointsPerPlaceWhereTextRuns * (placesWhereTextRuns ?? 0);
        parts.Add(new(placesWhereTextRuns is { } places ? $"{Count(places, "place")} where text runs as code, a command or SQL, and {securityNamed}" : securityNamed,
            Math.Min(SecurityMost, securityPoints), SecurityMost));

        // Its file's historical risk, in fifths of a point: 48 of 100 is 2 of 5.
        if (historicalRisk is { } risk)
            parts.Add(new($"its file's historical risk {risk} of 100", (int)Math.Round(risk * HistoricalRiskMost / 100.0, MidpointRounding.AwayFromZero), HistoricalRiskMost));

        // How much it runs: the times it started in the run counted.
        if (timesStarted is { } started)
            parts.Add(new(started == 0 ? "never started in the run counted" : $"started {Count(started, "time")} in the run counted", RuntimePoints(started), RuntimeMost));

        var score = (int)Math.Round(100.0 * parts.Sum(part => part.Points) / parts.Sum(part => part.Most), MidpointRounding.AwayFromZero);
        return new FunctionCriticality(function, score, BandOf(score), parts);
    }

    /// <summary>The plan's bands: 90 or more critical, 70 to 89 high, 40 to 69 standard, and below that low.</summary>
    public static string BandOf(int score) => score switch
    {
        >= 90 => "critical",
        >= 70 => "high",
        >= 40 => "standard",
        _ => "low",
    };

    /// <summary>Whether a language's code is read for the places where text runs as code, a command or SQL: Python's, Java's and C#'s.</summary>
    public static bool ReadsWhereTextRunsIn(SourceLanguage language) => Taint.KnowsWhereTextRuns(language);

    /// <summary>What the list is out of: the most the parts measured could give, and the parts not measured.</summary>
    /// <param name="historicalRiskMeasured">Whether the historical risk of the file checked could be measured.</param>
    /// <param name="textRunsRead">Whether the program's language is read for the places where text runs as code, a command or SQL.</param>
    /// <param name="runtimeNotMeasuredBecause">
    /// Why how much each function runs was not measured - <see cref="CountedOnlyInADeepCheck"/> unless said - or null when
    /// a run of the program counted each function's calls.
    /// </param>
    public static string OutOfSaid(bool historicalRiskMeasured, bool textRunsRead, string? runtimeNotMeasuredBecause = CountedOnlyInADeepCheck)
    {
        var mostMeasured = DependencyMost + CentralityMost + ImpactMost + ComplexityMost + SensitivityMost + SecurityMost +
                           (historicalRiskMeasured ? HistoricalRiskMost : 0) + (runtimeNotMeasuredBecause is null ? RuntimeMost : 0);
        var notMeasuredHere = new List<string>();
        if (!historicalRiskMeasured) notMeasuredHere.Add("its historical risk was not measured, as the program has neither git history nor an earlier check");
        if (!textRunsRead) notMeasuredHere.Add("the places where text runs as code, a command or SQL are read only in Python, Java and C#, so each function's security was read from its names alone");

        return $"Each score is the points its parts scored out of the {mostMeasured} that could be measured, as a score out of 100" +
               (notMeasuredHere.Count > 0 ? " - " + string.Join(", and ", notMeasuredHere) : "") +
               (runtimeNotMeasuredBecause is { } because
                   ? $"; how much it runs is not measured, as {because}."
                   : "; how much it runs is the times it started in a run of a copy of the program with each function's calls counted.");
    }

    private static bool SameFile(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";

    private static string Joined(IReadOnlyList<string> parts) => parts.Count switch
    {
        0 => "",
        1 => parts[0],
        _ => $"{string.Join(", ", parts.SkipLast(1))} and {parts[^1]}",
    };
}
