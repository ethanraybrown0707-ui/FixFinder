namespace FixFinder.Core.Analysis.ResourceBudgets;

/// <summary>
/// How many runs of a file's parts may be read at the same time as the reading goes on: as many as were planned when it
/// started, and fewer while the memory free falls short of what one more run needs - the rest of the computer, and other
/// programs, use memory too, and it changes during a reading of an hour. Asked before each run starts; a run already going
/// is never stopped, so fewer at once means the next run waits for one to end.
///
/// So that the number does not go up and down with every small change in what is free, it comes down as soon as one more run
/// would not fit, and goes back up, one run at a time, only once two more would fit: free memory between the two leaves it
/// where it is.
/// </summary>
public sealed class RunsAtOnceGovernor
{
    private readonly int _planned;
    private readonly long _bytesOneRunNeeds;
    private readonly Func<MemoryNow>? _readMemory;
    private readonly object _gate = new();

    /// <param name="planned">The runs at once the plan worked out when the reading started: never more than this.</param>
    /// <param name="bytesOneRunNeeds">The memory one more run was measured to need.</param>
    /// <param name="readMemory">
    /// Reads the memory now: <see cref="MemoryNow.Read"/>, or a test's own; null when the runs at once were chosen in Settings,
    /// with the Custom pace, which it then never changes.
    /// </param>
    public RunsAtOnceGovernor(int planned, long bytesOneRunNeeds, Func<MemoryNow>? readMemory)
    {
        _planned = Math.Max(1, planned);
        _bytesOneRunNeeds = Math.Max(1, bytesOneRunNeeds);
        _readMemory = readMemory;
        Allowed = _planned;
        Fewest = _planned;
    }

    /// <summary>The runs at once allowed after the last time it was asked.</summary>
    public int Allowed { get; private set; }

    /// <summary>The fewest runs at once it allowed during the reading.</summary>
    public int Fewest { get; private set; }

    /// <summary>How many times it allowed fewer runs at once than the time before.</summary>
    public int TimesLowered { get; private set; }

    /// <summary>The least memory it saw free, past what is left for everything else, in bytes; null until it has read the memory.</summary>
    public long? LeastUsableSeen { get; private set; }

    /// <summary>
    /// The runs at once allowed now, with <paramref name="busy"/> runs going: when one more would not fit in what is free past
    /// the room left for everything else, no more than are going - at least one, so the reading always goes on - and when two
    /// more would fit, one more than before, up to the plan. A total of 0 - the memory could not be read - changes nothing,
    /// and so does a pace chosen in Settings.
    /// </summary>
    public int AllowedNow(int busy)
    {
        if (_readMemory is null) return Allowed;
        var memory = _readMemory();
        lock (_gate)
        {
            if (memory.TotalBytes <= 0) return Allowed;
            var usable = memory.FreeBytes - LargeFileBudget.HeadroomBytes(memory.TotalBytes);
            LeastUsableSeen = LeastUsableSeen is { } least ? Math.Min(least, usable) : usable;

            var before = Allowed;
            if (usable < _bytesOneRunNeeds) Allowed = Math.Clamp(busy, 1, Allowed);
            else if (usable >= 2 * _bytesOneRunNeeds && Allowed < _planned) Allowed++;

            if (Allowed < before) TimesLowered++;
            Fewest = Math.Min(Fewest, Allowed);
            return Allowed;
        }
    }

    /// <summary>
    /// What it did, for the report: nothing when it never allowed fewer than the plan; otherwise the fewest runs at once, how
    /// many times it came down and the least memory it saw free past the room left for everything else.
    /// </summary>
    public string Said()
    {
        lock (_gate)
        {
            if (TimesLowered == 0) return "";
            var leastMB = Math.Max(0, LeastUsableSeen ?? 0) / (1024 * 1024);
            return $"fewer runs at once while memory was short - as few as {Fewest} of {_planned}, brought down {TimesLowered} " +
                   $"{(TimesLowered == 1 ? "time" : "times")}, with as little as {leastMB:N0} MB free past the room left for everything else";
        }
    }
}
