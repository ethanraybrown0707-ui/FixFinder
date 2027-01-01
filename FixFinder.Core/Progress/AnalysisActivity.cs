namespace FixFinder.Core.Progress;

/// <summary>Where the analysis last begun stands.</summary>
public enum ActivityState
{
    /// <summary>Nothing has been analysed since Axiom was opened.</summary>
    None,
    Running,
    Finished,
    Stopped,
    Failed,
}

/// <summary>One reading of <see cref="AnalysisActivity"/>: everything a page shows of the analysis, taken at one moment.</summary>
/// <param name="Number">Which analysis since Axiom was opened this is, from 1, so a page can tell one from the next of the same program.</param>
/// <param name="File">The program's file.</param>
/// <param name="Name">What the program is called on screen.</param>
/// <param name="Stage">What is being done, or how it ended.</param>
/// <param name="Took">How long it has been going, or went on for, without the time the computer slept.</param>
/// <param name="Found">How many findings it has so far.</param>
/// <param name="Work">The counted step under way, or null where the step counts nothing.</param>
public sealed record ActivityNow(
    int Number, ActivityState State, string File, string Name, string Stage, TimeSpan Took, int Found, CountedWork? Work, PaceNow Pace)
{
    public static ActivityNow Nothing { get; } = new(0, ActivityState.None, "", "", "", TimeSpan.Zero, 0, null, PaceNow.NotCounted);

    public bool IsRunning => State == ActivityState.Running;
}

/// <summary>
/// The analysis running, or the last one that ran: the one place every page takes it from, so no two can say different things
/// of it and none can go on showing the program before. Each analysis begins with nothing of the one before it, and what
/// reaches it from an analysis that is over is left out.
/// </summary>
/// <remarks>The checker reports from several threads at once and never waits for a page: a page reads <see cref="Now"/> when it is ready to draw.</remarks>
public sealed class AnalysisActivity(TimeProvider? clock = null)
{
    private sealed class Step(CountedWork work, WorkPace pace)
    {
        public CountedWork Work { get; set; } = work;
        public WorkPace Pace { get; } = pace;
    }

    private readonly TimeProvider _clock = clock ?? AwakeClock.Here;
    private readonly object _gate = new();

    /// <summary>The counted steps begun, in the order they began.</summary>
    private readonly List<Step> _steps = [];

    private int _number;
    private ActivityState _state = ActivityState.None;
    private string _file = "", _name = "", _stage = "";
    private long _began;
    private TimeSpan _took;
    private int _found;

    /// <summary>A program's analysis begins.</summary>
    /// <returns>The number of this analysis, which everything said of it later gives back.</returns>
    public int Begin(string file, string name, string stage)
    {
        lock (_gate)
        {
            _steps.Clear();
            (_file, _name, _stage) = (file, name, stage);
            (_state, _found, _took) = (ActivityState.Running, 0, TimeSpan.Zero);
            _began = _clock.GetTimestamp();
            return ++_number;
        }
    }

    /// <summary>What is being done now, in words.</summary>
    public void Say(int analysis, string stage) => While(analysis, () => _stage = stage);

    /// <summary>How many findings there are so far.</summary>
    public void Found(int analysis, int findings) => While(analysis, () => _found = findings);

    /// <summary>How much of a step is done.</summary>
    public void Count(int analysis, CountedWork work) => While(analysis, () =>
    {
        var step = _steps.Find(each => each.Work.Step == work.Step);
        if (step is null) _steps.Add(step = new Step(work, new WorkPace(_clock)));
        step.Work = work;
        step.Pace.Finished(work.Done, work.Total);
    });

    /// <summary>The analysis is over: how, and what is said of it.</summary>
    public void End(int analysis, ActivityState ended, string said) => While(analysis, () =>
    {
        _took = _clock.GetElapsedTime(_began);
        (_state, _stage) = (ended, said);
        _steps.Clear();
    });

    public ActivityNow Now
    {
        get
        {
            lock (_gate)
            {
                if (_state == ActivityState.None) return ActivityNow.Nothing;
                var step = _steps.FindLast(each => !each.Work.IsFinished);
                return new ActivityNow(_number, _state, _file, _name, step?.Work.Step ?? _stage, _state == ActivityState.Running ? _clock.GetElapsedTime(_began) : _took,
                    _found, step?.Work, step?.Pace.Measure() ?? PaceNow.NotCounted);
            }
        }
    }

    private void While(int analysis, Action change)
    {
        lock (_gate)
            if (_state == ActivityState.Running && analysis == _number) change();
    }
}
