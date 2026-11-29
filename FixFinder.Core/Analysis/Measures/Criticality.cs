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

/// <summary>One function on the importance map: its name as the report writes it, its line, its score and its band.</summary>
public sealed record HeatOfFunction(string Name, int Line, int Score, string Band)
{
    /// <summary>As a line of the map says it: "`mean` 52 standard".</summary>
    public string Said => $"{Name} {Score} {Band}";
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
/// How critical each function of the file checked is - the V7 plan's criticality score - from what can be measured of it:
/// how many places call it, how many functions it is connected to by calls, how much of the program reaches it, how
/// complex it is, what kinds of sensitive data its names say it handles, what of security it handles - the kinds its
/// names say, and how many places in it text runs as code, a command or SQL - how often its file has changed, and how many
/// problems this check found in it. Each part's points are its share of the score, as the plan gives them - 15, 15, 20,
/// 10, 10, 10, 5 and 5 - added up, never weighted again, and the score is those points out of the most the parts measured
/// could give, as a score out of 100. How much it runs is not measured, and is left out of the most - never guessed - and
/// so is how often its file changed, when the program has no git history; in a language other than Python, Java and C#,
/// its security is read from its names alone, as the places where text runs are not read.
/// </summary>
public static class Criticality
{
    /// <summary>The most functions listed, the most critical first.</summary>
    public const int MostSaid = 5;

    /// <summary>The parts of the plan's score that are never measured, said with every list.</summary>
    public const string NeverMeasured = "how much it runs";

    private const int DependencyMost = 15;
    private const int CentralityMost = 15;
    private const int ImpactMost = 20;
    private const int ComplexityMost = 10;
    private const int SensitivityMost = 10;
    private const int SecurityMost = 10;
    private const int ChangeMost = 5;
    private const int ProblemsMost = 5;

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
    /// The functions of <paramref name="chosenFile"/> - in every file when none is named - the most critical first, at
    /// most <see cref="MostSaid"/>, and none that scored nothing.
    /// </summary>
    /// <param name="commitsByFile">How many of the commits read changed each file, by its full path; null when the program has no git history.</param>
    /// <param name="problemLines">Each problem this check found, by its file's full path and line.</param>
    public static IReadOnlyList<FunctionCriticality> Of(IrProgram program, CallGraph graph, string? chosenFile,
        IReadOnlyDictionary<string, int>? commitsByFile, IReadOnlyList<(string File, int Line)> problemLines) =>
        [.. Measured(program, graph, commitsByFile, problemLines)
            .Where(measured => (chosenFile is null || SameFile(measured.Function.Span.File, chosenFile)) && measured.Score > 0)
            .OrderByDescending(measured => measured.Score).ThenBy(measured => measured.Function.Span.Line)
            .Take(MostSaid)];

    /// <summary>
    /// The program's files by their most critical function, the most critical first - "`stats.py`: most critical `mean` on
    /// line 3, 52 of 100, standard; of its 4 functions 1 standard and 3 low" - at most <see cref="MostSaid"/>; nothing for
    /// a program of one file, or of one file with functions scored.
    /// </summary>
    public static IReadOnlyList<string> ByFile(IrProgram program, CallGraph graph,
        IReadOnlyDictionary<string, int>? commitsByFile, IReadOnlyList<(string File, int Line)> problemLines)
    {
        var files = Measured(program, graph, commitsByFile, problemLines)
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
    public static IReadOnlyList<HeatOfFile> Map(IrProgram program, CallGraph graph,
        IReadOnlyDictionary<string, int>? commitsByFile, IReadOnlyList<(string File, int Line)> problemLines)
    {
        var measured = Measured(program, graph, commitsByFile, problemLines).ToList();
        var files = measured.GroupBy(each => Path.GetFullPath(each.Function.Span.File), StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count < 2 && measured.Count <= MostSaid) return [];

        return [.. files
            .OrderByDescending(file => file.Max(each => each.Score)).ThenBy(file => file.Key, StringComparer.OrdinalIgnoreCase)
            .Take(MostFilesMapped)
            .Select(file =>
            {
                var inOrder = file.OrderBy(each => each.Function.Span.Line).ToList();
                return new HeatOfFile(Path.GetFileName(file.Key),
                    [.. inOrder.Take(MostFunctionsMappedInAFile).Select(each => new HeatOfFunction(CallGraph.NameOf(each.Function), each.Function.Span.Line, each.Score, each.Band))],
                    Math.Max(0, inOrder.Count - MostFunctionsMappedInAFile));
            })];
    }

    /// <summary>Every function of the program that can be scored - not the code at the top of a file, nor a lambda - each scored.</summary>
    private static IEnumerable<FunctionCriticality> Measured(IrProgram program, CallGraph graph,
        IReadOnlyDictionary<string, int>? commitsByFile, IReadOnlyList<(string File, int Line)> problemLines)
    {
        var problemsIn = problemLines
            .Select(problem => CallGraph.FunctionAt(program, problem.File, problem.Line))
            .OfType<IrFunction>()
            .GroupBy(function => function, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>)
            .ToDictionary(group => group.Key, group => group.Count(), ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);

        var callsMadeBy = graph.Calls.ToLookup(call => call.Caller, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
        var whereTextRuns = Taint.KnowsWhereTextRuns(program.Language) ? new Taint(program, new CallTargets(program)) : null;

        return program.AllFunctions
            .Where(function => function.Name != IrFunction.ModuleBody && !function.Name.Contains(' ', StringComparison.Ordinal))
            .Select(function => Measure(function, graph, callsMadeBy, commitsByFile, problemsIn.GetValueOrDefault(function), whereTextRuns?.PlacesWhereTextRuns(function)))
            .ToList();
    }

    /// <param name="placesWhereTextRuns">How many places in it text runs as code, a command or SQL; null in a language where they are not known.</param>
    private static FunctionCriticality Measure(IrFunction function, CallGraph graph, ILookup<IrFunction, CallMade> callsMadeBy,
        IReadOnlyDictionary<string, int>? commitsByFile, int problems, int? placesWhereTextRuns)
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

        if (commitsByFile is not null)
        {
            var commits = commitsByFile.FirstOrDefault(file => SameFile(file.Key, function.Span.File)).Value;
            parts.Add(new($"its file changed in {Count(commits, "commit")} read", Math.Min(ChangeMost, commits), ChangeMost));
        }

        parts.Add(new($"{Count(problems, "problem")} found in it", Math.Min(ProblemsMost, problems), ProblemsMost));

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
    /// <param name="textRunsRead">Whether the program's language is read for the places where text runs as code, a command or SQL.</param>
    public static string OutOfSaid(bool hasGitHistory, bool textRunsRead)
    {
        var mostMeasured = DependencyMost + CentralityMost + ImpactMost + ComplexityMost + SensitivityMost + SecurityMost + ProblemsMost +
                           (hasGitHistory ? ChangeMost : 0);
        var notMeasuredHere = new List<string>();
        if (!hasGitHistory) notMeasuredHere.Add("the program has no git history, so how often its files changed was not measured");
        if (!textRunsRead) notMeasuredHere.Add("the places where text runs as code, a command or SQL are read only in Python, Java and C#, so each function's security was read from its names alone");

        return $"Each score is the points its parts scored out of the {mostMeasured} that could be measured, as a score out of 100" +
               (notMeasuredHere.Count > 0 ? " - " + string.Join(", and ", notMeasuredHere) : "") +
               $"; {NeverMeasured} is not measured.";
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
