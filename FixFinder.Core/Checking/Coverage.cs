namespace FixFinder.Core.Checking;

/// <summary>
/// How far following paths went through a program's functions, as counted - not timed - so the same code gives the same
/// counts on any computer, the work allowed being the same.
/// </summary>
/// <param name="Functions">The functions read, the code at the top of each file counted as one.</param>
/// <param name="CouldSettle">Of those not taken from an earlier check, the ones holding a possible mistake or a step that can fail.</param>
/// <param name="FollowedOfThoseThatCouldSettle">Of <paramref name="CouldSettle"/>, those whose paths were followed.</param>
/// <param name="FollowedNow">Every function whose paths were followed in this check.</param>
/// <param name="FollowedBefore">Functions whose findings, paths followed, were taken from an earlier check of the same code.</param>
/// <param name="Work">The solver's work in all the searches, in constraints handed to it.</param>
/// <param name="FollowedPartWay">Functions followed only part of the way, as their equal share of the work ran out and they could not be followed further.</param>
public sealed record AnalysisReach(int Functions, int CouldSettle, int FollowedOfThoseThatCouldSettle, int FollowedNow, int FollowedBefore, long Work,
    int NotFollowedForWork, int NotFollowedForTime, int FollowedPartWay = 0)
{
    public static AnalysisReach Of(Analysis.Checks.PathFollowing following) =>
        new(following.Functions, following.CouldSettle, following.FollowedOfThoseThatCouldSettle, following.FollowedNow, following.FollowedBefore,
            following.Work, following.NotFollowedForWork, following.NotFollowedForTime, following.StoppedAtShareForWork + following.StoppedAtShareForTime);
}

/// <summary>
/// What a check looked for, from what it ran: each part of the check that looked, with what came of it, and each thing it
/// could not look at, with why. A check that finds nothing has then said where it looked and found nothing, and where it
/// could not look - finding nothing is not the same as there being nothing to find.
/// </summary>
/// <param name="LookedFor">Each part of the check that looked, and what it found: "The 104 logic checks for Python read grades.py: 2 found something, 102 found nothing."</param>
/// <param name="NotLookedFor">Each thing the check could not look at, and why: "Following the values: no Python was found to read the code with."</param>
public sealed record Coverage(IReadOnlyList<string> LookedFor, IReadOnlyList<string> NotLookedFor)
{
    /// <summary>The most files, or functions, named one by one; past it, they are counted.</summary>
    public const int MostNamed = 3;

    public static Coverage None { get; } = new([], []);

    public bool IsEmpty => LookedFor.Count == 0 && NotLookedFor.Count == 0;

    /// <summary>
    /// What the logic checks of one language did with the files they read: how many read them, how many found something,
    /// and how many found nothing - those that gave up reading are said apart, as they looked for nothing.
    /// </summary>
    public static string LogicChecksSaid(string language, int checks, IReadOnlyList<string> files, int foundSomething, int gaveUp)
    {
        var foundNothing = checks - foundSomething - gaveUp;
        var counted = new List<string>();
        if (foundSomething > 0) counted.Add($"{foundSomething} found something");
        if (foundNothing > 0) counted.Add($"{foundNothing} found nothing");
        if (gaveUp > 0) counted.Add($"{gaveUp} gave up reading the code");

        return $"The {Count(checks, "logic check")} for {language} read {FilesSaid(files)}: {Joined(counted)}.";
    }

    /// <summary>
    /// How far following the values through the code went - its functions, and the code at the files' top level - and how
    /// many problems it found there.
    /// </summary>
    public static string ValuesFollowedSaid(int functions, bool topLevelCode, IReadOnlyList<string> files, int found)
    {
        var through = (functions, topLevelCode) switch
        {
            (0, true) => "the code at the top of the file",
            (_, true) => $"{Count(functions, "function")} and the code at the top of the file",
            _ => Count(functions, "function"),
        };
        if (files.Count > 1 && topLevelCode) through = through.Replace("the top of the file", "the top of each file", StringComparison.Ordinal);

        return $"Following every value through {through}, in {FilesSaid(files)}: {(found == 0 ? "nothing found" : $"{Count(found, "problem")} found")}.";
    }

    /// <summary>What calling the functions it recognised showed: how many were called with inputs of its own, and how many gave a wrong answer.</summary>
    public static string TrialsSaid(int called, int wrong) =>
        $"Calling the {Count(called, "function")} it recognised - a sort, a search and the like - with inputs of Axiom's own: " +
        (wrong == 0 ? (called == 1 ? "it gave the right answer each time." : "each gave the right answer each time.")
            : $"{wrong} of them gave a wrong answer{(called > wrong ? $", and the other {called - wrong} the right one each time" : "")}.");

    /// <summary>
    /// What following the code one path at a time left out, when a limit came first: the functions not followed because
    /// the program's work ran out, those not followed because the check's time guard did, those whose own search the
    /// time guard stopped part of the way, and those whose equal share of the work stopped their search part of the way,
    /// put down to the work when too little was left to follow them further and to the time when it ran out before they
    /// could be - the time being all a faster or less busy computer would change.
    /// </summary>
    public static string PathsNotFollowedSaid(int functions, int notFollowedForWork, int notFollowedForTime, int searchesStoppedForTime, long mostWork,
        int stoppedAtShareForWork = 0, int stoppedAtShareForTime = 0)
    {
        var left = new List<string>();
        var work = $"{mostWork.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} constraints handed to it";
        if (notFollowedForWork > 0)
            left.Add($"{notFollowedForWork} of its {functions} functions and blocks of top-level code were not followed, as the solver's work one check may do - " +
                     $"{work} - ran out before them");
        if (stoppedAtShareForWork > 0)
        {
            var one = stoppedAtShareForWork == 1;
            left.Add(notFollowedForWork > 0
                ? $"{stoppedAtShareForWork} more {(one ? "was" : "were")} followed only part of the way, as {(one ? "its" : "their")} equal share of that work ran out"
                : $"{Count(stoppedAtShareForWork, "function")} {(one ? "was" : "were")} followed only part of the way, as {(one ? "its" : "their")} equal share of " +
                  $"the solver's work one check may do - {work} - ran out, and too little was left to follow {(one ? "it" : "them")} further");
        }
        if (notFollowedForTime > 0)
            left.Add($"{notFollowedForTime} {(notFollowedForWork > 0 ? "more" : $"of its {functions} functions and blocks of top-level code")} were not followed, " +
                     "as the time the check may take ran out before them - a faster or less busy computer would follow them");
        if (searchesStoppedForTime > 0)
            left.Add($"{Count(searchesStoppedForTime, "function")} {(searchesStoppedForTime == 1 ? "was" : "were")} followed only part of the way, stopped by the " +
                     "time one function's search may take rather than by its work - a faster or less busy computer would follow " +
                     $"{(searchesStoppedForTime == 1 ? "it" : "them")} further");

        var unfollowed = notFollowedForWork + notFollowedForTime > 0
            ? " What was found in a function not followed has no inputs that make it fail, and a possible mistake no path reaches is not dropped."
            : "";
        if (stoppedAtShareForTime > 0)
        {
            var one = stoppedAtShareForTime == 1;
            left.Add($"{(left.Count > 0 ? $"{stoppedAtShareForTime} more" : Count(stoppedAtShareForTime, "function"))} {(one ? "was" : "were")} followed only part of " +
                     $"the way, as {(one ? "its" : "their")} equal share of the work ran out and the time the check may take ran out before a second turn - " +
                     $"a faster or less busy computer would follow {(one ? "it" : "them")} further");
        }

        var partWay = stoppedAtShareForWork + stoppedAtShareForTime > 0
            ? " A function followed only part of the way keeps every possible mistake in it, as only following every path can show one never happens."
            : "";
        return $"Following the code one path at a time: {string.Join("; ", left)}.{unfollowed}{partWay}";
    }

    /// <summary>
    /// How far following paths went through a large file: of its functions whose paths could settle or find something -
    /// those holding a possible mistake or a step that can fail - how many were followed, as a share. Null unless one of
    /// <paramref name="files"/> is large, where far from every function can be followed in a check's time.
    /// </summary>
    public static string? DeepAnalysisSaid(Analysis.Checks.PathFollowing following, Analysis.Ir.IrProgram program, IReadOnlyList<string> files)
    {
        var large = files.Where(file => File.Exists(file) && new FileInfo(file).Length >= LocalFixes.SourceFile.LargeFrom).ToList();
        if (large.Count == 0 || following.Functions == 0) return null;

        var followedOfThose = following.FollowedOfThoseThatCouldSettle;
        var before = following.FollowedBefore > 0 ? $" {Count(following.FollowedBefore, "more function")} {(following.FollowedBefore == 1 ? "was" : "were")} taken from an earlier check of the same code." : "";
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var read = $"Deep analysis coverage of {FilesSaid(large)}: {following.Functions.ToString("N0", invariant)} functions and blocks of top-level code were read; ";
        if (following.CouldSettle == 0) return read + "none of them holds a possible mistake or a step that can fail, so no paths needed following." + before;

        var share = 100.0 * followedOfThose / following.CouldSettle;
        var partWayCount = following.StoppedAtShareForWork + following.StoppedAtShareForTime;
        var partWay = partWayCount > 0 ? $" - {partWayCount.ToString("N0", invariant)} of them only part of the way, as their equal share of the work ran out" : "";
        return read + $"{following.CouldSettle.ToString("N0", invariant)} of them hold a possible mistake or a step that can fail, and the paths of " +
               $"{followedOfThose.ToString("N0", invariant)} of those ({share.ToString("0.#", invariant)}%) were followed, those with a possible mistake first" +
               $"{partWay}." + before;
    }

    /// <summary>The files, by name - "grades.py", "grades.py and stats.py" - or counted when there are more than <see cref="MostNamed"/>.</summary>
    public static string FilesSaid(IReadOnlyList<string> files)
    {
        var names = files.Select(Path.GetFileName).OfType<string>().ToList();
        return names.Count switch
        {
            0 => "no file",
            > MostNamed => $"{names.Count} files",
            _ => Joined(names),
        };
    }

    private static string Joined(IReadOnlyList<string> parts) => parts.Count switch
    {
        0 => "",
        1 => parts[0],
        _ => $"{string.Join(", ", parts.SkipLast(1))} and {parts[^1]}",
    };

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
