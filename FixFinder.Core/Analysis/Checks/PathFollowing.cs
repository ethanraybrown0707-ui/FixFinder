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

    /// <summary>Whether a limit left anything less than followed: a function not followed, or a search stopped by its time.</summary>
    public bool AnythingLeft => NotFollowedForWork + NotFollowedForTime + SearchesStoppedForTime > 0;

    private System.Diagnostics.Stopwatch? _clock;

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
    }
}
