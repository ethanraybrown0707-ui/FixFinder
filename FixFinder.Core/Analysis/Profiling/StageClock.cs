using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace FixFinder.Core.Analysis.Profiling;

/// <summary>
/// One stage of a check and the time it took in all: how many times it ran, the time summed over every one of them - those
/// that ran side by side too, so stages run at once add up to more than the check took - and the longest one.
/// </summary>
/// <param name="Within">The stage it ran inside, whose time holds its own; null for a stage of the check itself.</param>
public sealed record StageTime(string Stage, string? Within, int Times, TimeSpan Summed, TimeSpan Longest);

/// <summary>
/// How long a stage ran with no other stage beside it - leaving out the stages it ran inside, which hold it - so that it
/// alone was what the check waited on then: time no other stage running faster would have taken off the check.
/// </summary>
public sealed record StageAlone(string Stage, TimeSpan Alone);

/// <summary>
/// Where a check's time and memory went, as measured while it ran: each stage's time, and what Axiom's own process used -
/// processor time, memory, garbage collection, disk. The programs Axiom started - a compiler, Java's parser, the program
/// itself - are processes of their own: what they read and wrote is counted beside Axiom's, and their processor time and
/// memory are not.
/// </summary>
public sealed record CheckProfile
{
    /// <summary>From the check's start to its end.</summary>
    public required TimeSpan Took { get; init; }

    /// <summary>Each stage, in the order it first started.</summary>
    public required IReadOnlyList<StageTime> Stages { get; init; }

    /// <summary>The processor time Axiom's own process used over the check, on all its threads together.</summary>
    public required TimeSpan ProcessorTime { get; init; }

    /// <summary>The logical processors the computer has: the processor time a check could use is this many times the time it took.</summary>
    public required int LogicalProcessors { get; init; }

    /// <summary>The most memory Axiom's own process was seen holding - its working set, sampled twice a second while the check ran.</summary>
    public required long MostMemoryBytes { get; init; }

    /// <summary>The most of that memory that was .NET's own heap, sampled with it.</summary>
    public required long MostHeapBytes { get; init; }

    /// <summary>What Axiom's own process allocated over the check, all of it - most let go of again soon after.</summary>
    public required long AllocatedBytes { get; init; }

    /// <summary>Garbage collections of each generation over the check: the youngest first.</summary>
    public required IReadOnlyList<int> Collections { get; init; }

    /// <summary>How long .NET paused Axiom's threads to collect garbage over the check, in all.</summary>
    public required TimeSpan CollectionPauses { get; init; }

    /// <summary>
    /// What Axiom's own process read and wrote over the check - its files, and what passed between it and the programs it
    /// started, which Windows counts together; null where Windows' counters are not there to ask.
    /// </summary>
    public long? BytesRead { get; init; }
    public long? BytesWritten { get; init; }

    /// <summary>What the programs Axiom started and ran in a job of their own read and wrote over the check, counted the same way; null where BytesRead is.</summary>
    public long? BytesReadByPrograms { get; init; }
    public long? BytesWrittenByPrograms { get; init; }

    /// <summary>
    /// The most Axiom's folders in the computer's temp folder were seen holding at once over the check, looked at every few
    /// seconds, and what they held as it began; null when it could not be counted.
    /// </summary>
    public long? MostTemporaryBytes { get; init; }
    public long? TemporaryBytesAtStart { get; init; }

    /// <summary>The file each stage's every start and end was written to, for a trace viewer; null when none was asked for.</summary>
    public string? TraceFile { get; init; }

    /// <summary>The stages that ran with no other beside them, the longest first: what the check waited on, its critical path.</summary>
    public IReadOnlyList<StageAlone> RanAlone { get; init; } = [];

    /// <summary>How many times one of Axiom's threads waited for a lock another of its threads held, over the check.</summary>
    public long LockWaits { get; init; }

    /// <summary>How many compiles of a fix's copy were kept from an earlier check and used rather than compiled, over the check.</summary>
    public long KeptCompilesUsed { get; init; }

    /// <summary>How many compiles of a fix's copy were kept for a later check, over the check.</summary>
    public long KeptCompilesWritten { get; init; }

    /// <summary>The share of the computer's processors Axiom's own process kept busy over the check, 0 to 1.</summary>
    public double ProcessorShare => Took > TimeSpan.Zero && LogicalProcessors > 0 ? ProcessorTime / (Took * LogicalProcessors) : 0;

    /// <summary>
    /// The profile said line by line, for a log or the command line: the check's time, then each stage's - one inside another
    /// indented under it - then Axiom's processor time, memory, collections and disk.
    /// </summary>
    public IEnumerable<string> Said()
    {
        yield return $"Took {Seconds(Took)}; Axiom's own process used {Seconds(ProcessorTime)} of processor time, " +
                     $"{ProcessorShare:P0} of what this computer's {LogicalProcessors} logical processors could give in that time.";
        foreach (var stage in Stages)
        {
            var indent = new string(' ', 2 + 4 * DepthOf(stage));
            var times = stage.Times == 1 ? "" : $" over {stage.Times:N0} times, the longest {Seconds(stage.Longest)}";
            yield return $"{indent}{stage.Stage}: {Seconds(stage.Summed)}{times}";
        }

        if (Stages.Count > 0)
            yield return "  Stages that ran side by side are each counted in full, so together they can add up to more than the check took; " +
                         "a stage indented under another is counted in that one's time too.";
        var waitedOn = RanAlone.Where(alone => alone.Alone >= Took * MostlyWaitedOnShare).Take(MostWaitedOnSaid).ToList();
        if (waitedOn.Count > 0)
            yield return "  What the check waited on - each stage's time with no other stage beside it, which no other stage being faster would " +
                         $"have taken off: {string.Join("; ", waitedOn.Select(alone => $"{alone.Stage} {Seconds(alone.Alone)}"))}.";
        if (Took > TimeSpan.Zero)
            yield return $"Locks: one of Axiom's threads waited for a lock another held {LockWaits:N0} {(LockWaits == 1 ? "time" : "times")}.";
        if (KeptCompilesUsed > 0 || KeptCompilesWritten > 0)
            yield return $"Fixes' compiles: {KeptCompilesUsed:N0} kept from an earlier check used rather than compiled again, " +
                         $"{KeptCompilesWritten:N0} kept for a later one.";
        yield return $"Memory: Axiom held at most {Megabytes(MostMemoryBytes)}, {Megabytes(MostHeapBytes)} of it .NET's heap, and allocated " +
                     $"{Megabytes(AllocatedBytes)} over the check; garbage collections {string.Join(" / ", Collections)} (youngest generation first), " +
                     $"pausing it for {Seconds(CollectionPauses)} in all.";
        if (BytesRead is { } read && BytesWritten is { } written)
            yield return $"Read and written, files and what passed between programs together: Axiom read {Megabytes(read)} and wrote {Megabytes(written)}" +
                         (BytesReadByPrograms is { } theirsRead && BytesWrittenByPrograms is { } theirsWritten
                             ? $"; the programs it started - compilers, Java's parser, the program itself - read {Megabytes(theirsRead)} and wrote {Megabytes(theirsWritten)}."
                             : ".");
        if (MostTemporaryBytes is { } mostAtOnce && TemporaryBytesAtStart is { } before)
            yield return $"Temporary files: Axiom's folders in the temp folder held at most {Megabytes(mostAtOnce)} at once, looked at every " +
                         $"{TemporaryLookedAtEvery.TotalSeconds:0} seconds; {Megabytes(before)} of files were there as the check began.";
        else if (Took > TimeSpan.Zero)
            yield return "Temporary files: not measured, as Axiom's folders in the temp folder were not counted before the check ended, or hold more than " +
                         $"{Execution.AxiomsTempFolders.MostFilesCounted:N0} files.";
        yield return "Not counted: the processor time and memory of the programs Axiom started, which are processes of their own. " +
                     "Axiom does no work on a graphics card.";
        if (TraceFile is { } trace) yield return $"Every stage's start and end was written to {trace}.";
    }

    /// <summary>How often Axiom's temporary folders are measured while a check runs.</summary>
    internal static readonly TimeSpan TemporaryLookedAtEvery = TimeSpan.FromSeconds(3);

    /// <summary>A stage is said among what the check waited on when it ran alone for at least this share of the check.</summary>
    private const double MostlyWaitedOnShare = 0.01;

    /// <summary>How many of the stages the check waited on longest are said.</summary>
    private const int MostWaitedOnSaid = 6;

    /// <summary>How many stages deep a stage ran: 0 for one of the check's own, 1 for one inside it, and so on.</summary>
    public int DepthOf(StageTime stage)
    {
        var depth = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal) { stage.Stage };
        for (var within = stage.Within; within is not null && seen.Add(within); depth++)
            within = Stages.FirstOrDefault(other => other.Stage == within)?.Within;
        return depth;
    }

    private static string Seconds(TimeSpan time) => time.TotalSeconds < 10
        ? time.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture) + " s"
        : time.TotalSeconds.ToString("N0", CultureInfo.InvariantCulture) + " s";

    private static string Megabytes(long bytes) => (bytes / 1048576.0).ToString("N0", CultureInfo.InvariantCulture) + " MB";
}

/// <summary>
/// Times a check's stages as they run, from any thread: each <see cref="Time"/> is ended by disposing what it returns. Keeps
/// one total for each stage, however often it runs, so a check reading a billion-line file in 50,000 parts holds a handful
/// of totals; when a trace file is asked for, every start and end is written to it as it happens, never held, in the
/// trace-event JSON that Perfetto and Chrome's about:tracing read.
/// </summary>
public sealed class StageClock : IDisposable
{
    /// <summary>A clock that times nothing, for code run without one.</summary>
    public static StageClock None { get; } = new(traceFile: null, sampling: false);

    private readonly object _gate = new();
    private readonly List<string> _order = [];
    private readonly Dictionary<string, (string? Within, int Times, long Ticks, long Longest)> _totals = new(StringComparer.Ordinal);

    // What is running now, to find the one stage running alone: how many runs of each stage have started and not ended, the
    // stage each runs inside, the time each has run alone so far, and when what was running last changed.
    private readonly Dictionary<string, int> _runningNow = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _withinOf = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _aloneTicks = new(StringComparer.Ordinal);
    private long _runningLastChangedAt;
    private readonly HashSet<string> _holdingAnother = new(StringComparer.Ordinal);
    private readonly long _lockWaitsAtStart;
    private readonly long _keptCompilesUsedAtStart;
    private readonly long _keptCompilesWrittenAtStart;
    private readonly bool _timing;
    private readonly long _startedAt = Stopwatch.GetTimestamp();
    private readonly TimeSpan _processorAtStart;
    private readonly long _allocatedAtStart;
    private readonly int[] _collectionsAtStart = [];
    private readonly TimeSpan _pausedAtStart;
    private readonly (long Read, long Written)? _diskAtStart;
    private readonly (long Read, long Written) _movedByProgramsAtStart;
    private readonly Timer? _memorySampler;
    private readonly Timer? _temporarySampler;
    private int _measuringTemporary;
    private long _temporaryAtStart = NotMeasured;
    private long _mostTemporary = NotMeasured;
    private const long NotMeasured = -1;
    private long _mostMemory;
    private long _mostHeap;
    private StreamWriter? _trace;
    private readonly string? _traceFile;
    private bool _firstTraced = true;
    private CheckProfile? _finished;

    private StageClock(string? traceFile, bool sampling)
    {
        _timing = sampling;
        if (!sampling) return;

        using (var process = Process.GetCurrentProcess()) _processorAtStart = process.TotalProcessorTime;
        _allocatedAtStart = GC.GetTotalAllocatedBytes();
        _collectionsAtStart = [.. Enumerable.Range(0, GC.MaxGeneration + 1).Select(GC.CollectionCount)];
        _pausedAtStart = GC.GetTotalPauseDuration();
        _lockWaitsAtStart = Monitor.LockContentionCount;
        _keptCompilesUsedAtStart = LocalFixes.KeptCompileChecks.Used;
        _keptCompilesWrittenAtStart = LocalFixes.KeptCompileChecks.Written;
        _runningLastChangedAt = _startedAt;
        _diskAtStart = DiskCounters.OfThisProcess();
        _movedByProgramsAtStart = Execution.ProgramJob.MovedByPrograms();
        _memorySampler = new Timer(_ => SampleMemory(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(500));
        _temporarySampler = new Timer(_ => SampleTemporary(), null, TimeSpan.Zero, CheckProfile.TemporaryLookedAtEvery);

        if (traceFile is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(traceFile))!);
            _trace = new StreamWriter(traceFile, append: false, new UTF8Encoding(false), bufferSize: 1 << 16);
            _trace.Write("{\"displayTimeUnit\":\"ms\",\"traceEvents\":[");
            _traceFile = Path.GetFullPath(traceFile);
        }
        catch (Exception unwritable) when (unwritable is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _trace = null;
        }
    }

    /// <summary>A clock started now, writing every stage's start and end to <paramref name="traceFile"/> when one is given.</summary>
    public static StageClock Start(string? traceFile = null) => new(traceFile, sampling: true);

    /// <summary>Starts timing one run of a stage, ended when what it returns is disposed.</summary>
    /// <param name="within">The stage this one runs inside, whose time holds its own.</param>
    /// <param name="detail">What this run of it was about - a part's number - written only to the trace.</param>
    public Timing Time(string stage, string? within = null, string? detail = null)
    {
        var startedAt = Stopwatch.GetTimestamp();
        if (_timing) Started(stage, within, startedAt);
        return new(_timing ? this : null, stage, within, detail, startedAt, Environment.CurrentManagedThreadId);
    }

    private void Started(string stage, string? within, long startedAt)
    {
        lock (_gate)
        {
            if (_finished is not null) return;
            CreditTheStageRunningAlone(startedAt);
            _withinOf.TryAdd(stage, within);
            _runningNow[stage] = _runningNow.GetValueOrDefault(stage) + 1;
        }
    }

    /// <summary>
    /// Gives the time since what was running last changed to the one stage running then with no other beside it - leaving
    /// out each stage another running stage runs inside - or to none, when two or more ran side by side or none ran.
    /// </summary>
    private void CreditTheStageRunningAlone(long changedAt)
    {
        var sinceLastChange = changedAt - _runningLastChangedAt;
        if (sinceLastChange <= 0) return;
        _runningLastChangedAt = changedAt;

        _holdingAnother.Clear();
        foreach (var running in _runningNow.Keys)
        {
            var within = _withinOf.GetValueOrDefault(running);
            for (var depth = 0; within is not null && depth < MostStagesDeep && _holdingAnother.Add(within); depth++)
                within = _withinOf.GetValueOrDefault(within);
        }

        string? alone = null;
        foreach (var running in _runningNow.Keys)
        {
            if (_holdingAnother.Contains(running)) continue;
            if (alone is not null) return;
            alone = running;
        }

        if (alone is not null) _aloneTicks[alone] = _aloneTicks.GetValueOrDefault(alone) + sinceLastChange;
    }

    /// <summary>Stages run a few inside one another; this only stops a stage said to run inside itself from looping.</summary>
    private const int MostStagesDeep = 32;

    /// <summary>Times one run of a stage that is awaited.</summary>
    public async Task<T> TimeAsync<T>(string stage, Func<Task<T>> run, string? within = null, string? detail = null)
    {
        using var timing = Time(stage, within, detail);
        return await run();
    }

    /// <summary>Times one run of a stage that is awaited.</summary>
    public async Task TimeAsync(string stage, Func<Task> run, string? within = null, string? detail = null)
    {
        using var timing = Time(stage, within, detail);
        await run();
    }

    /// <summary>Writes a moment to the trace - something the person did, like stopping the check - with no time of its own.</summary>
    public void Mark(string what)
    {
        if (_trace is null) return;
        lock (_gate) TraceEvent($"{{\"name\":{Quoted(what)},\"cat\":\"axiom\",\"ph\":\"i\",\"s\":\"g\",\"ts\":{Microseconds(Stopwatch.GetTimestamp() - _startedAt)},\"pid\":1,\"tid\":0}}");
    }

    /// <summary>One run of a stage being timed.</summary>
    public readonly struct Timing : IDisposable
    {
        private readonly StageClock? _clock;
        private readonly string _stage;
        private readonly string? _within;
        private readonly string? _detail;
        private readonly long _startedAt;
        private readonly int _thread;

        internal Timing(StageClock? clock, string stage, string? within, string? detail, long startedAt, int thread)
        {
            _clock = clock;
            _stage = stage;
            _within = within;
            _detail = detail;
            _startedAt = startedAt;
            _thread = thread;
        }

        public void Dispose() => _clock?.Ended(_stage, _within, _detail, _startedAt, Stopwatch.GetTimestamp(), _thread);
    }

    private void Ended(string stage, string? within, string? detail, long startedAt, long endedAt, int thread)
    {
        var ticks = endedAt - startedAt;
        lock (_gate)
        {
            if (_finished is not null) return;
            CreditTheStageRunningAlone(endedAt);
            if (_runningNow.TryGetValue(stage, out var runsGoing))
            {
                if (runsGoing <= 1) _runningNow.Remove(stage);
                else _runningNow[stage] = runsGoing - 1;
            }

            if (_totals.TryGetValue(stage, out var total))
                _totals[stage] = (total.Within, total.Times + 1, total.Ticks + ticks, Math.Max(total.Longest, ticks));
            else
            {
                _order.Add(stage);
                _totals[stage] = (within, 1, ticks, ticks);
            }

            if (_trace is not null)
            {
                var args = detail is null ? "" : $",\"args\":{{\"part\":{Quoted(detail)}}}";
                TraceEvent($"{{\"name\":{Quoted(stage)},\"cat\":\"axiom\",\"ph\":\"X\",\"ts\":{Microseconds(startedAt - _startedAt)}," +
                           $"\"dur\":{Microseconds(ticks)},\"pid\":1,\"tid\":{thread}{args}}}");
            }
        }
    }

    private void TraceEvent(string written)
    {
        try
        {
            if (!_firstTraced) _trace!.Write(',');
            _firstTraced = false;
            _trace!.Write('\n');
            _trace.Write(written);
        }
        catch (Exception unwritable) when (unwritable is IOException or ObjectDisposedException)
        {
            _trace = null;
        }
    }

    private void SampleMemory()
    {
        long workingSet;
        try
        {
            using var process = Process.GetCurrentProcess();
            workingSet = process.WorkingSet64;
        }
        catch (Exception gone) when (gone is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return;
        }

        var heap = GC.GetGCMemoryInfo().HeapSizeBytes;
        InterlockedMax(ref _mostMemory, workingSet);
        InterlockedMax(ref _mostHeap, heap);
    }

    /// <summary>Measures Axiom's temporary folders, unless the last look at them has not finished.</summary>
    private void SampleTemporary()
    {
        if (Interlocked.Exchange(ref _measuringTemporary, 1) == 1) return;
        try
        {
            if (Execution.AxiomsTempFolders.BytesNow() is not { } bytes) return;
            Interlocked.CompareExchange(ref _temporaryAtStart, bytes, NotMeasured);
            InterlockedMax(ref _mostTemporary, bytes);
        }
        finally
        {
            Volatile.Write(ref _measuringTemporary, 0);
        }
    }

    private static long? Measured(long bytes) => bytes == NotMeasured ? null : bytes;

    private static void InterlockedMax(ref long most, long seen)
    {
        var before = Interlocked.Read(ref most);
        while (seen > before)
        {
            var was = Interlocked.CompareExchange(ref most, seen, before);
            if (was == before) return;
            before = was;
        }
    }

    /// <summary>Stops the clock and says what it measured; later calls say the same.</summary>
    public CheckProfile Finish()
    {
        if (!_timing) return Empty;
        SampleMemory();
        _memorySampler?.Dispose();
        SampleTemporary();
        _temporarySampler?.Dispose();

        lock (_gate)
        {
            if (_finished is not null) return _finished;

            TimeSpan processorTime;
            using (var process = Process.GetCurrentProcess()) processorTime = process.TotalProcessorTime - _processorAtStart;
            var disk = DiskCounters.OfThisProcess();
            var movedByPrograms = Execution.ProgramJob.MovedByPrograms();
            _finished = new CheckProfile
            {
                Took = Stopwatch.GetElapsedTime(_startedAt),
                Stages = [.. _order.Select(stage => _totals[stage]).Zip(_order, (total, stage) =>
                    new StageTime(stage, total.Within, total.Times, Stopwatch.GetElapsedTime(0, total.Ticks), Stopwatch.GetElapsedTime(0, total.Longest)))],
                ProcessorTime = processorTime,
                LogicalProcessors = Environment.ProcessorCount,
                MostMemoryBytes = Interlocked.Read(ref _mostMemory),
                MostHeapBytes = Interlocked.Read(ref _mostHeap),
                AllocatedBytes = GC.GetTotalAllocatedBytes() - _allocatedAtStart,
                Collections = [.. Enumerable.Range(0, GC.MaxGeneration + 1).Select(generation => GC.CollectionCount(generation) - _collectionsAtStart[generation])],
                CollectionPauses = GC.GetTotalPauseDuration() - _pausedAtStart,
                BytesRead = disk is { } now && _diskAtStart is { } then ? now.Read - then.Read : null,
                BytesWritten = disk is { } nowWritten && _diskAtStart is { } thenWritten ? nowWritten.Written - thenWritten.Written : null,
                BytesReadByPrograms = disk is null ? null : movedByPrograms.Read - _movedByProgramsAtStart.Read,
                BytesWrittenByPrograms = disk is null ? null : movedByPrograms.Written - _movedByProgramsAtStart.Written,
                MostTemporaryBytes = Measured(Interlocked.Read(ref _mostTemporary)),
                TemporaryBytesAtStart = Measured(Interlocked.Read(ref _temporaryAtStart)),
                TraceFile = _trace is null ? null : _traceFile,
                RanAlone = [.. _aloneTicks.OrderByDescending(alone => alone.Value).Select(alone => new StageAlone(alone.Key, Stopwatch.GetElapsedTime(0, alone.Value)))],
                LockWaits = Monitor.LockContentionCount - _lockWaitsAtStart,
                KeptCompilesUsed = LocalFixes.KeptCompileChecks.Used - _keptCompilesUsedAtStart,
                KeptCompilesWritten = LocalFixes.KeptCompileChecks.Written - _keptCompilesWrittenAtStart,
            };

            if (_trace is not null)
            {
                try
                {
                    _trace.Write("\n]}\n");
                    _trace.Dispose();
                }
                catch (IOException)
                {
                }

                _trace = null;
            }

            return _finished;
        }
    }

    public void Dispose() => Finish();

    private static readonly CheckProfile Empty = new()
    {
        Took = TimeSpan.Zero, Stages = [], ProcessorTime = TimeSpan.Zero, LogicalProcessors = Environment.ProcessorCount, MostMemoryBytes = 0,
        MostHeapBytes = 0, AllocatedBytes = 0, Collections = [], CollectionPauses = TimeSpan.Zero,
    };

    private static string Microseconds(long ticks) =>
        (ticks * 1_000_000 / Stopwatch.Frequency).ToString(CultureInfo.InvariantCulture);

    private static string Quoted(string text)
    {
        var quoted = new StringBuilder("\"", text.Length + 2);
        foreach (var character in text)
        {
            switch (character)
            {
                case '"': quoted.Append("\\\""); break;
                case '\\': quoted.Append("\\\\"); break;
                case < ' ': quoted.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture)); break;
                default: quoted.Append(character); break;
            }
        }

        return quoted.Append('"').ToString();
    }

    /// <summary>What this process has read from and written to disk, from Windows' counters for it.</summary>
    private static class DiskCounters
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WrittenBytes, OtherBytes;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetProcessIoCounters(IntPtr process, out IoCounters counters);

        public static (long Read, long Written)? OfThisProcess()
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                using var process = Process.GetCurrentProcess();
                return GetProcessIoCounters(process.Handle, out var counters) ? ((long)counters.ReadBytes, (long)counters.WrittenBytes) : null;
            }
            catch (Exception unavailable) when (unavailable is EntryPointNotFoundException or DllNotFoundException or InvalidOperationException)
            {
                return null;
            }
        }
    }
}
