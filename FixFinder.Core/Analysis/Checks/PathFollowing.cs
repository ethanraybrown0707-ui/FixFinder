using FixFinder.Core.Analysis.Symbolic;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// The limits on following each function's paths in one check of a program, and what it came to: the solver's work done,
/// counted as each function's search counts it, and the functions left at what abstract interpretation found because a
/// limit came first. Counted, not timed, so a slow or busy computer follows as much of a program as a fast one, only later.
/// </summary>
public sealed class PathFollowing
{
    /// <summary>
    /// The most work following paths may do in checking one program, counted as <see cref="SymbolicExecutor.MostWork"/>
    /// counts one function's: 1,000,000 was about five seconds' work on the computer it was set on, an AMD Ryzen 9 270.
    /// </summary>
    public const long MostWorkPerProgram = 1_000_000;

    /// <summary>The most work following paths may do in this check; functions past it keep what abstract interpretation found.</summary>
    public long MostWork { get; init; } = MostWorkPerProgram;

    /// <summary>
    /// How long following paths may go on, from when the first function's paths are followed, before it stops whatever
    /// the work - only a guard, long enough that the work ends it first.
    /// </summary>
    public TimeSpan MostTime { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Stops the analyses between one function and the next when the check is cancelled; what they found so far is not kept.</summary>
    public CancellationToken Stop { get; init; }

    /// <summary>The functions of the program, the code at the top of each file counted as one.</summary>
    public int Functions { get; internal set; }

    /// <summary>
    /// The functions whose paths could settle or find something - those with a mistake to settle or a step that can fail -
    /// among those not taken from an earlier check; the rest have nothing following their paths could show.
    /// </summary>
    public int CouldSettle { get; private set; }

    /// <summary>The functions whose paths were followed in this check.</summary>
    public int FollowedNow { get; private set; }

    /// <summary>Of <see cref="CouldSettle"/>, those whose paths were followed in this check.</summary>
    public int FollowedOfThoseThatCouldSettle { get; private set; }

    /// <summary>The functions whose findings, paths followed, were taken from an earlier check of the same code.</summary>
    public int FollowedBefore { get; internal set; }

    /// <summary>The solver's work in all the searches so far.</summary>
    public long Work { get; private set; }

    /// <summary>The functions not followed because the program's work ran out before them.</summary>
    public int NotFollowedForWork { get; private set; }

    /// <summary>The functions not followed because the time guard ran out before them.</summary>
    public int NotFollowedForTime { get; private set; }

    /// <summary>The functions followed only part of the way, because their own search's time guard stopped it.</summary>
    public int SearchesStoppedForTime { get; private set; }

    /// <summary>
    /// The functions followed only part of the way because their search stopped at its equal share of the work, and what
    /// was left once every other function had had its share was too little to follow them further.
    /// </summary>
    public int StoppedAtShareForWork { get; internal set; }

    /// <summary>
    /// The functions followed only part of the way because their search stopped at its equal share of the work, and the
    /// time the check may take ran out before they could be followed again.
    /// </summary>
    public int StoppedAtShareForTime { get; internal set; }

    /// <summary>
    /// Whether a limit left anything less than followed: a function not followed, or a search stopped by its time or by
    /// its share of the work.
    /// </summary>
    public bool AnythingLeft => NotFollowedForWork + NotFollowedForTime + SearchesStoppedForTime + StoppedAtShareForWork + StoppedAtShareForTime > 0;

    /// <summary>
    /// The most work the search about to start may do, as <see cref="ShareAmong"/> or <see cref="Rest"/> last worked it
    /// out; null outside <see cref="AbstractChecks.Run"/>, when a search may do what one function's search may.
    /// </summary>
    public long? Share { get; private set; }

    /// <summary>Whether the last search added stopped because it reached its share of the work, before following every path.</summary>
    internal bool LastStoppedForShare { get; private set; }

    /// <summary>All the work left, up to what one function's search may do.</summary>
    internal long WorkLeftForOneSearch => Math.Clamp(MostWork - Work, 0, SymbolicExecutor.MostWorkOfOneFunction);

    /// <summary>
    /// The share of the work left that the next function's search may do, when it and <paramref name="stillToFollow"/> - 1
    /// more functions that could settle something are still to be followed: an equal part of what is left, but no more than
    /// one function's search may do. A search needing less than its share leaves the rest to those after it, so one
    /// function whose paths branch without end cannot take the work every function after it needed.
    /// </summary>
    internal long ShareAmong(int stillToFollow) =>
        (Share = Math.Clamp((MostWork - Work) / Math.Max(1, stillToFollow), 1, SymbolicExecutor.MostWorkOfOneFunction)).Value;

    /// <summary>All the work left, up to what one function's search may do: for a second turn.</summary>
    internal long Rest() => (Share = Math.Max(1, WorkLeftForOneSearch)).Value;

    /// <summary>What one function's search may do, whatever is left: for a function that can settle nothing, which needs little.</summary>
    internal long WholeSearch() => (Share = SymbolicExecutor.MostWorkOfOneFunction).Value;

    /// <summary>Ends sharing out the work, so a search outside <see cref="AbstractChecks.Run"/> may do what one function's search may.</summary>
    internal void EndSharing() => Share = null;

    private System.Diagnostics.Stopwatch? _clock;

    /// <summary>The two steps of following values that are counted function by function, as they are shown.</summary>
    public const string ReadingFunctions = "Working out what each function's values can be";
    public const string FollowingFunctions = "Following every way through each function";

    /// <summary>Told each time a function is read or followed: which of the two steps, how many functions it has done, and of how many.</summary>
    public Action<string, int, int>? Counted { get; init; }

    /// <summary>Starts following paths - and the time guard - with this many functions whose paths could settle something.</summary>
    internal void StartFollowing(int couldSettle)
    {
        CouldSettle = couldSettle;
        _clock = System.Diagnostics.Stopwatch.StartNew();
    }

    private TimeSpan Elapsed => _clock?.Elapsed ?? TimeSpan.Zero;

    /// <summary>Whether another function's paths may be followed.</summary>
    internal bool CanFollow() => Work < MostWork && Elapsed < MostTime;

    /// <summary>A function left at what abstract interpretation found, put down to the work when it ran out, otherwise to the time.</summary>
    internal void NotFollowed()
    {
        if (Work >= MostWork || Elapsed < MostTime) NotFollowedForWork++;
        else NotFollowedForTime++;
    }

    /// <summary>A function whose paths were followed; <paramref name="couldSettle"/> when it was one of <see cref="CouldSettle"/>.</summary>
    internal void Followed(bool couldSettle)
    {
        FollowedNow++;
        if (couldSettle) FollowedOfThoseThatCouldSettle++;
    }

    internal void ThrowIfStopped() => Stop.ThrowIfCancellationRequested();

    internal void Add(SymbolicReport search)
    {
        Work += search.Work;
        if (search.StoppedForTime) SearchesStoppedForTime++;
        LastStoppedForShare = !search.Complete && !search.StoppedForTime && Share is { } share && share < SymbolicExecutor.MostWorkOfOneFunction &&
                              search.Work >= share;
    }
}
