namespace FixFinder.Core.Analysis.Scheduling;

/// <summary>One piece of work for the scheduler: what it is called, how soon it should run, and the work itself.</summary>
/// <param name="Id">The name the report gives it - a check's id, a function's name.</param>
/// <param name="Priority">How soon it runs: lower first. Work of the same priority runs in the order it was given.</param>
public sealed record WorkUnit<T>(string Id, int Priority, Func<CancellationToken, T> Work);

/// <summary>How a piece of work ended.</summary>
public enum UnitEnd
{
    /// <summary>It finished, and what it gave back is kept.</summary>
    Finished,

    /// <summary>It was still going when its time ran out; nothing it found is kept.</summary>
    RanOutOfTime,

    /// <summary>It threw; nothing it found is kept, and the other work went on.</summary>
    Failed,

    /// <summary>The check was cancelled before it started or while it ran.</summary>
    Cancelled,
}

/// <summary>What one piece of work came to, in the place it was given.</summary>
public sealed record UnitOutcome<T>(string Id, int Place, UnitEnd End, T? Result, string? Why, TimeSpan Took);

/// <summary>
/// Runs pieces of work a few at a time - never one thread per piece - each given a time of its own, soonest first, and gives
/// back what each came to in the order the work was given, whichever finished first: the same work gives the same report
/// on a computer with two processors and one with sixteen. Work that throws is kept apart from the rest; work still going
/// when its time runs out is left to finish on its own and nothing it finds is used. While the program's memory is over the
/// budget, nothing more starts until something running has finished.
/// </summary>
public sealed class UnitScheduler
{
    /// <summary>How many pieces run at once: at least one.</summary>
    public int MostAtOnce { get; init; } = 1;

    /// <summary>How long one piece may take.</summary>
    public TimeSpan MostTimeEach { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>The memory, in bytes, past which no more work starts while some is running.</summary>
    public long MostMemoryBytes { get; init; } = long.MaxValue;

    /// <summary>The size of the stack each piece runs on: deep enough for a check reading a deeply nested file.</summary>
    private const int StackBytes = 16 * 1024 * 1024;

    /// <summary>How often a worker waiting for memory looks again.</summary>
    private static readonly TimeSpan MemoryWait = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Runs every piece of <paramref name="units"/>, telling <paramref name="finished"/> how many have ended out of how many
    /// after each one. Cancelling <paramref name="stop"/> starts nothing more, and asks what is running to stop.
    /// </summary>
    public IReadOnlyList<UnitOutcome<T>> Run<T>(IReadOnlyList<WorkUnit<T>> units, CancellationToken stop = default, Action<int, int>? finished = null)
    {
        var outcomes = new UnitOutcome<T>[units.Count];
        var queue = new Queue<int>(Enumerable.Range(0, units.Count).OrderBy(place => units[place].Priority).ThenBy(place => place));
        var ended = 0;
        var running = 0;
        var gate = new object();

        void Worker()
        {
            while (true)
            {
                int place;
                lock (gate)
                {
                    if (queue.Count == 0) return;
                    place = queue.Dequeue();
                }

                // Over its memory, a worker waits while another runs - that one finishing frees what it held - rather than
                // adding to it; with nothing else running there is nothing to wait for, so the work goes ahead.
                while (!stop.IsCancellationRequested && GC.GetTotalMemory(forceFullCollection: false) > MostMemoryBytes && Volatile.Read(ref running) > 0)
                    Thread.Sleep(MemoryWait);

                Interlocked.Increment(ref running);
                outcomes[place] = RunOne(units[place], place, stop);
                Interlocked.Decrement(ref running);

                int count;
                lock (gate) count = ++ended;
                finished?.Invoke(count, units.Count);
            }
        }

        var workers = Enumerable.Range(0, Math.Clamp(MostAtOnce, 1, Math.Max(1, units.Count)))
            .Select(_ => new Thread(Worker, StackBytes) { IsBackground = true, Name = "Axiom large-file check" })
            .ToList();
        foreach (var worker in workers) worker.Start();
        foreach (var worker in workers) worker.Join();
        return outcomes;
    }

    /// <summary>One piece of work on a thread of its own, waited for until its time is up.</summary>
    private UnitOutcome<T> RunOne<T>(WorkUnit<T> unit, int place, CancellationToken stop)
    {
        if (stop.IsCancellationRequested) return new UnitOutcome<T>(unit.Id, place, UnitEnd.Cancelled, default, "the check was cancelled first", TimeSpan.Zero);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Not disposed while a thread left running may still be reading its token: only once the thread has ended.
        var ownStop = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var token = ownStop.Token;
        T? result = default;
        Exception? thrown = null;
        var thread = new Thread(() =>
        {
            try { result = unit.Work(token); }
            catch (Exception workFailure) { thrown = workFailure; }
        }, StackBytes) { IsBackground = true, Name = $"Axiom check {unit.Id}" };
        thread.Start();

        var inTime = WaitFor(thread, MostTimeEach, stop);
        clock.Stop();
        if (inTime) ownStop.Dispose();
        else
        {
            ownStop.Cancel();
            return stop.IsCancellationRequested
                ? new UnitOutcome<T>(unit.Id, place, UnitEnd.Cancelled, default, "the check was cancelled while it ran", clock.Elapsed)
                : new UnitOutcome<T>(unit.Id, place, UnitEnd.RanOutOfTime, default, $"still going after its {Seconds(MostTimeEach)}", clock.Elapsed);
        }

        return thrown switch
        {
            OperationCanceledException => new UnitOutcome<T>(unit.Id, place, UnitEnd.Cancelled, default, "the check was cancelled while it ran", clock.Elapsed),
            { } failure => new UnitOutcome<T>(unit.Id, place, UnitEnd.Failed, default, failure.Message, clock.Elapsed),
            null => new UnitOutcome<T>(unit.Id, place, UnitEnd.Finished, result, null, clock.Elapsed),
        };
    }

    /// <summary>Waits for the thread to end, its time to run out or the check to be cancelled; true when it ended.</summary>
    private static bool WaitFor(Thread thread, TimeSpan most, CancellationToken stop)
    {
        var deadline = DateTime.UtcNow + most;
        var step = TimeSpan.FromMilliseconds(100);
        while (true)
        {
            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero) return thread.Join(0);
            if (thread.Join(left < step ? left : step)) return true;
            if (stop.IsCancellationRequested) return false;
        }
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds == 1 ? "1 second" : $"{time.TotalSeconds:0} seconds";
}
