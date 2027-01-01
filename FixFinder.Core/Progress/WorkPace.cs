namespace FixFinder.Core.Progress;

/// <summary>What can be said of a step's speed now.</summary>
public enum PaceState
{
    /// <summary>The step under way counts nothing, so it has no speed to give.</summary>
    NotCounted,

    /// <summary>Too little of the step is finished to say how fast it goes.</summary>
    Calculating,

    /// <summary>The speed, and the time left at it, from the work finished lately.</summary>
    Measured,

    /// <summary>Nothing has finished for much longer than it took before, so what was measured no longer says when it will end.</summary>
    Stalled,
}

/// <summary>A step's speed and the time it has left, as measured up to now.</summary>
/// <param name="ASecond">How many of the step's units were finished each second, lately; null where it is not known.</param>
/// <param name="Left">How long the rest of the step takes at that speed; null where it is not known.</param>
/// <param name="SinceTheLast">How long ago something was last finished.</param>
public sealed record PaceNow(PaceState State, double? ASecond, TimeSpan? Left, TimeSpan SinceTheLast)
{
    public static PaceNow NotCounted { get; } = new(PaceState.NotCounted, null, null, TimeSpan.Zero);
}

/// <summary>
/// How fast one step goes: the work finished over the time it took, from the clock's own readings, over the last half minute or
/// the last few pieces of work where those took longer. Nothing is assumed of it before enough has been finished, and nothing
/// is carried over from another step or another analysis.
/// </summary>
public sealed class WorkPace(TimeProvider clock)
{
    /// <summary>How far back the speed is measured, where that much holds enough pieces of work.</summary>
    public static readonly TimeSpan MeasuredOver = TimeSpan.FromSeconds(30);

    /// <summary>The fewest pieces of work, and the least time over them, a speed is worked out from.</summary>
    public const int FewestPieces = 3;
    public static readonly TimeSpan ShortestMeasure = TimeSpan.FromSeconds(2);

    /// <summary>The least wait that is called a stall: a piece of work may take a few seconds longer than the ones before it.</summary>
    public static readonly TimeSpan ShortestStall = TimeSpan.FromSeconds(20);

    /// <summary>How many times the longest wait lately a wait has to be to be called a stall.</summary>
    private const int TimesTheLongestWait = 4;

    /// <summary>How quickly the speed shown follows the speed measured, so that one large piece of work does not make it jump.</summary>
    private static readonly TimeSpan Follows = TimeSpan.FromSeconds(3);

    /// <summary>Work finished within this time of the last is counted with it, so a step of a million pieces keeps a few hundred readings.</summary>
    private static readonly TimeSpan CountedTogether = TimeSpan.FromMilliseconds(100);

    private sealed record Reading(TimeSpan At, long Done);

    private readonly List<Reading> _readings = [];
    private readonly long _start = clock.GetTimestamp();
    private long _total;
    private double? _shown;
    private TimeSpan _shownAt;

    private TimeSpan Now => clock.GetElapsedTime(_start);

    /// <summary>How much is finished now. A count lower than the last, or of a total that changed, starts the measuring again.</summary>
    public void Finished(long done, long total)
    {
        var now = Now;
        if (_readings.Count == 0 || done < _readings[^1].Done || total != _total)
        {
            _readings.Clear();
            _shown = null;
            _total = total;
            _readings.Add(new Reading(now, done));
            return;
        }

        if (done == _readings[^1].Done) return;
        if (_readings.Count > 2 && now - _readings[^2].At < CountedTogether) _readings[^1] = new Reading(now, done);
        else _readings.Add(new Reading(now, done));

        // Older than the measure and not needed to make up its fewest pieces.
        while (_readings.Count > FewestPieces + 1 && now - _readings[1].At > MeasuredOver) _readings.RemoveAt(0);
    }

    public PaceNow Measure()
    {
        if (_readings.Count == 0) return PaceNow.NotCounted;

        var now = Now;
        var (first, last) = (_readings[0], _readings[^1]);
        var waiting = now - last.At;
        if (_readings.Count <= FewestPieces || last.At - first.At < ShortestMeasure) return new PaceNow(PaceState.Calculating, null, null, waiting);

        var longestWait = TimeSpan.Zero;
        for (var at = 1; at < _readings.Count; at++)
            if (_readings[at].At - _readings[at - 1].At is var wait && wait > longestWait) longestWait = wait;

        if (waiting > ShortestStall && waiting > longestWait * TimesTheLongestWait) return new PaceNow(PaceState.Stalled, null, null, waiting);

        // A wait no longer than one before it is a piece of work going on as the others did; what is past that is time lost.
        var lost = waiting > longestWait ? waiting - longestWait : TimeSpan.Zero;
        var measured = (last.Done - first.Done) / (last.At - first.At + lost).TotalSeconds;
        var shown = _shown is { } before ? before + (measured - before) * (1 - Math.Exp(-(now - _shownAt) / Follows)) : measured;
        (_shown, _shownAt) = (shown, now);

        var left = TimeSpan.FromSeconds((_total - last.Done) / shown) - (waiting - lost);
        return new PaceNow(PaceState.Measured, shown, left > TimeSpan.Zero ? left : TimeSpan.Zero, waiting);
    }
}
