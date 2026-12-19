namespace FixFinder.Core.Checking;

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
    /// the program's work ran out, those not followed because the check's time guard did, and those whose own search the
    /// time guard stopped part of the way - the last two being the only ones a faster or less busy computer would change.
    /// </summary>
    public static string PathsNotFollowedSaid(int functions, int notFollowedForWork, int notFollowedForTime, int searchesStoppedForTime, long mostWork)
    {
        var left = new List<string>();
        if (notFollowedForWork > 0)
            left.Add($"{notFollowedForWork} of its {functions} functions and blocks of top-level code were not followed, as the solver's work one check may do - " +
                     $"{mostWork.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} constraints handed to it - ran out before them");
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
        return $"Following the code one path at a time: {string.Join("; ", left)}.{unfollowed}";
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
