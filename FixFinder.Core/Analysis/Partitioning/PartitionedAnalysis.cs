using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Profiling;
using FixFinder.Core.Analysis.Proofs;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.PreciseFixes.Intake;

namespace FixFinder.Core.Analysis.Partitioning;

/// <summary>
/// What reading a file in parts found and covered: every finding at the file's own line, the problems its language's parser found,
/// and what was and was not looked for, said for the whole file.
/// </summary>
public sealed record PartsRead
{
    public required string File { get; init; }

    public required long Bytes { get; init; }

    public required int Lines { get; init; }

    public required int Parts { get; init; }

    /// <summary>How many parts were taken from an earlier check of the same file, unchanged, that was stopped part way.</summary>
    public required int PartsFromBefore { get; init; }

    public required IReadOnlyList<Finding> Findings { get; init; }

    public required IReadOnlyList<PartProblem> Problems { get; init; }

    public required IReadOnlyList<string> LogicChecksSaid { get; init; }

    public required IReadOnlyList<string> ValuesSaid { get; init; }

    public required IReadOnlyList<string> NotFollowedSaid { get; init; }

    public required string ProofsSaid { get; init; }

    public required string FilesSaid { get; init; }

    public required IReadOnlyList<AlgorithmSeen> Recognised { get; init; }

    public required IReadOnlyList<string> MostComplex { get; init; }

    public required TimeSpan Took { get; init; }

    /// <summary>How many parts were read at once and how many lines each, and why: the plan worked out when the reading started.</summary>
    public string PlanSaid { get; init; } = "";

    /// <summary>What <see cref="RunsAtOnceGovernor"/> did while the reading went on: nothing when it never allowed fewer runs at once than the plan.</summary>
    public string GovernorSaid { get; init; } = "";

    /// <summary>How many findings' fixes could be compiled at the same time, each in a copy of the whole file, as the memory free when the reading started allowed.</summary>
    public int FixCompilesAtOnce { get; init; } = 1;

    /// <summary>How many runs of parts could be read at the same time, as the budget allowed.</summary>
    public int RunsAtOnce { get; init; }

    /// <summary>The time from the first run of parts starting to the last ending.</summary>
    public TimeSpan ReadingTook { get; init; }

    /// <summary>The time the runs of parts were busy, summed over them all: at most <see cref="RunsAtOnce"/> times <see cref="ReadingTook"/>.</summary>
    public TimeSpan RunsBusy { get; init; }

    /// <summary>The share of the time the runs of parts could have been busy that they were, 0 to 1.</summary>
    public double RunsBusyShare => ReadingTook > TimeSpan.Zero && RunsAtOnce > 0 ? Math.Min(1, RunsBusy / (ReadingTook * RunsAtOnce)) : 0;

    /// <summary>What was done with the calls from one part to a static method written in another.</summary>
    public CallsAcrossParts AcrossParts { get; init; } = new(0, 0, 0, 0, false, TimeSpan.Zero);
}

/// <summary>
/// The calls from one part of a file read in parts to a function written in another - a static method in Java, a function of
/// the file's own in Python - and the second reading they led to: how many such functions give back more than is known without
/// reading them, how many parts call one of them, how many parts
/// were read again given what those methods give back, and what that found that the first reading had not.
/// </summary>
/// <param name="MethodsGivingMore">The static methods, each the one of its name in its class, whose part worked out that they give back more than their declared type says.</param>
/// <param name="PartsThatCall">The parts read in this check that call a method of the file they do not hold.</param>
/// <param name="PartsReadAgain">The parts read again, as they call one of <paramref name="MethodsGivingMore"/>.</param>
/// <param name="FoundMore">The possible mistakes the second reading found that the first had not.</param>
/// <param name="TooManyToKeep">Whether more calls across parts were made than Axiom keeps track of, so none was followed.</param>
/// <param name="Took">How long the second reading took.</param>
/// <param name="Rounds">
/// How many times parts were read again: once, for calls to a method in another part; more, for a method that calls a method
/// in yet another part, which gives back more once that one is known.
/// </param>
/// <param name="ChainLeftOpen">Whether the readings again stopped at <see cref="PartitionedAnalysis.MostRoundsAcrossParts"/> with more still to pass on.</param>
public sealed record CallsAcrossParts(int MethodsGivingMore, int PartsThatCall, int PartsReadAgain, int FoundMore, bool TooManyToKeep, TimeSpan Took,
    int Rounds = 0, bool ChainLeftOpen = false);

/// <summary>
/// How far reading a file in parts has got, as it goes: the lines taken in from the file and the lines whose analysis has
/// finished are kept apart - a line is taken in well before its part's analysis ends - with the parts, the findings so far
/// and the time so far. How fast the lines go, and how long is left, is <see cref="Progress.WorkPace"/>'s to say.
/// </summary>
public sealed record ReadingProgress(
    string File, long Lines, long LinesTakenIn, long LinesAnalysed, int Parts, int PartsDone, int Findings, TimeSpan Elapsed);

/// <summary>
/// Reads a Java or Python file too large to read whole - ten gigabytes, a billion lines - in parts, from start to end, never
/// holding more of it than the parts being read at the time. The file is read once to plan where it is cut - always between two
/// members of a class or two statements of the file, so no function is split - and to outline its classes and fields; then again,
/// part by part, each part written to a file of its own with what it needs of the rest round it - the file's imports, and its
/// classes and their fields - and read by every logic check and every analysis a small file is read by. Several parts are read at once, as many as the budget allows, and
/// each part's findings are kept as it ends, so a stopped check goes on where it was. Every finding is said at the file's own
/// line. A part that calls a function written in another is read a second time, given what that function gives back;
/// what the parts cannot show - a method a subclass can replace, an overload, the call graph of the whole file - is said as
/// not looked for.
/// </summary>
public static partial class PartitionedAnalysis
{
    /// <summary>The most characters a part holds before it is cut at the next member's end, whatever its lines: 4 MB of code.</summary>
    public const long CharactersPerPart = 4L * 1024 * 1024;

    /// <summary>
    /// The most calls from one part to a method in another - each part's distinct ones, added up - kept for a second reading;
    /// past it, no part is read again, and the report says so.
    /// </summary>
    public const int MostCallsAcrossPartsKept = 2_000_000;

    /// <summary>
    /// The most bytes reading a part writes to the disk at once for each character of it: itself, and its parser's answer, which took
    /// about 19 for Java on 2027-01-02, measured twice a second over a file of 1.5 million lines.
    /// </summary>
    private const int MostWrittenPerCharacter = 25;

    /// <summary>
    /// The most times parts are read again for calls across parts: a method that calls a method in another part is known
    /// once that part has been read, so each round passes what methods give back one call further along a chain of parts.
    /// </summary>
    public const int MostRoundsAcrossParts = 4;

    /// <summary>The most proofs, recognised algorithms and complex functions kept to be shown; all of them are counted.</summary>
    private const int MostKeptToShow = 200;

    /// <summary>
    /// Whether a file of this kind is read in parts once it is too large to read whole: a Java file or a Python one - but not
    /// the script a notebook's cells are joined into, whose every line stands for one of a cell's.
    /// </summary>
    public static bool CanReadInParts(string file) => IsJava(file) || IsPython(file);

    private static bool IsJava(string file) => file.EndsWith(".java", StringComparison.OrdinalIgnoreCase);

    private static bool IsPython(string file) =>
        file.EndsWith(".py", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(NotebookScript.ScriptEnding, StringComparison.OrdinalIgnoreCase);

    /// <summary>What reads the file's parts: the JDK its project asks for, or the Python given - none when this computer has none.</summary>
    public static PartsReader? ReaderFor(string file, string? pythonInterpreter) =>
        IsJava(file) ? JavaFrontend.FindTools(file) is { } jdk ? new JavaPartsReader(jdk.Javac, jdk.Java) : null
        : IsPython(file) && pythonInterpreter is not null ? new PythonPartsReader(pythonInterpreter)
        : null;

    /// <summary>Whether the file is one Axiom reads in parts: of a language it reads so, and of the size the budget reads that language's in parts from, or more.</summary>
    public static bool ReadsInParts(string file, LargeFileBudget budget)
    {
        if (!CanReadInParts(file)) return false;
        try { return new FileInfo(file).Length >= (IsPython(file) ? budget.ReadPythonInPartsFromBytes : budget.ReadInPartsFromBytes); }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The stage reading a file in parts is timed as, and the stages inside it, for <see cref="StageClock"/>.</summary>
    public static class Stages
    {
        public const string ReadingInParts = "Reading in parts";
        public const string Planning = "Planning the parts";
        public const string ReadingLines = "Reading the file's lines";
        public const string WaitingForATurn = "Waiting for a turn to read parts";
        public const string WritingParts = "Writing the parts out";
        public const string JavasParser = "Java's parser";
        public const string PythonsParser = "Python's parser";
        public const string IntoAxiomsForm = "Trees into Axiom's form";
        public const string LogicChecks = "Logic checks, parts";
        public const string FollowingValues = "Following values, parts";
        public const string Proofs = "Proofs, parts";
        public const string AlgorithmsAndComplexity = "Algorithms and complexity, parts";
        public const string ReportingFindings = "Reporting findings, parts";
        public const string LookingInOtherParts = "Looking for names in other parts";
        public const string KeepingFinishedParts = "Keeping finished parts";
    }

    /// <summary>
    /// Reads the file in parts as the budget says, with its language's reader, keeping each part's findings in
    /// <paramref name="checkpointFolder"/> as it ends; <paramref name="report"/> turns each finding into the report's,
    /// <paramref name="progress"/> hears how far it has got, and <paramref name="stages"/> times each stage of it.
    /// </summary>
    public static async Task<PartsRead> ReadAsync(string file, LargeFileBudget budget, PartsReader reading, string? checkpointFolder,
        Func<PartFinding, CancellationToken, Task<Finding>> report, Action<string>? progress, Action<string>? log, CancellationToken stop,
        StageClock? stages = null, Action<ReadingProgress>? progressed = null)
    {
        stages ??= StageClock.None;
        var clock = Stopwatch.StartNew();
        var name = Path.GetFileName(file);
        var invariant = CultureInfo.InvariantCulture;

        // How many parts at once, and how many lines each, worked out from the memory free now.
        var plan = budget.PlanNow(reading.Cost);
        log?.Invoke($"{name}: read {plan.Why}.");

        progress?.Invoke($"Reading {name} to plan its parts...");
        FileOutline outline;
        using (stages.Time(Stages.Planning, Stages.ReadingInParts))
        {
            outline = await reading.OutlineAsync(file, plan.LinesPerPart, CharactersPerPart, stop,
                (read, total) => progress?.Invoke($"Reading {name} to plan its parts: {100.0 * read / Math.Max(total, 1):0}% read..."));
        }
        log?.Invoke($"{name}: {outline.Lines:N0} lines, {outline.ClassesDeclared.Count:N0} classes, cut into {outline.Parts.Count:N0} parts in {clock.Elapsed.TotalSeconds:0} s.");

        using var checkpoint = checkpointFolder is null ? PartCheckpoint.None : PartCheckpoint.Open(checkpointFolder, outline);
        var outcomes = new List<PartOutcome>(checkpoint.Finished.Values);
        var partsFromBefore = outcomes.Count;
        var workFolder = Path.Combine(Path.GetTempPath(), "FixFinder-analysis", $"parts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(workFolder);

        // Never more parts at once than the budget allows: parts are read a few to each run of the parser, so as many runs at
        // once as hold that many parts between them - 12 parts at once are 3 runs of 4.
        var partsAtOnce = Math.Max(1, plan.PartsAtOnce);
        var partsPerRun = Math.Min(reading.Cost.PartsPerRun, partsAtOnce);
        var runsAtOnce = Math.Max(1, partsAtOnce / partsPerRun);
        var slots = new SemaphoreSlim(runsAtOnce, runsAtOnce);
        var governor = new RunsAtOnceGovernor(runsAtOnce, reading.Cost.BytesOneRunNeeds(partsPerRun),
            budget.Profile == ResourceProfile.Custom ? null : budget.ReadMemory);
        var disk = new DiskRoomGovernor(budget.ReadDisk);

        // A finding's change is compiled - in a copy of the whole file, where a part does not compile alone - and every part
        // that ends reports its findings at once: so the whole reading shares as many turns as the memory free now holds such
        // compiles, and each report of a finding with a change waits for one. A finding without one compiles nothing, and is
        // said without waiting.
        var fixCompilesAtOnce = reading.ChangesCompiledAtOnce(budget, new FileInfo(file).Length);
        using var fixCompileTurns = new SemaphoreSlim(fixCompilesAtOnce, fixCompilesAtOnce);
        async Task<Finding> ReportInTurnAsync(PartFinding found, CancellationToken token)
        {
            if (found.ComesWithAChange) await fixCompileTurns.WaitAsync(token);
            try
            {
                using (stages.Time(Stages.ReportingFindings, Stages.ReadingInParts, found.Part.Number.ToString(invariant)))
                    return await report(found, token);
            }
            finally
            {
                if (found.ComesWithAChange) fixCompileTurns.Release();
            }
        }
        var running = new List<Task>();
        // Each run's reading of its parts, which ends - and gives its turn back - before its findings are reported.
        var readings = new List<Task>();
        var gate = new object();
        long linesDone = outcomes.Sum(outcome => (long)(outcome.LastLine - outcome.FirstLine + 1));
        var findingsSoFar = outcomes.Sum(outcome => outcome.Findings.Count);
        long linesTakenIn = 0;
        long runsBusyTicks = 0;
        var readingClock = Stopwatch.StartNew();

        // The lines whose analysis has finished: as each part's does, and not only once the run it is in has reported them all.
        var linesAnalysed = linesDone;
        var pace = new Progress.WorkPace(Progress.AwakeClock.Here);
        pace.Finished(linesAnalysed, outline.Lines);

        void SayHowFar() => progressed?.Invoke(new ReadingProgress(file, outline.Lines, Interlocked.Read(ref linesTakenIn), linesAnalysed, outline.Parts.Count, outcomes.Count,
            findingsSoFar, clock.Elapsed));

        void CountPart(FilePart part)
        {
            lock (gate)
            {
                linesAnalysed += part.LastLine - part.FirstLine + 1;
                pace.Finished(linesAnalysed, outline.Lines);
                SayHowFar();
            }
        }

        SayHowFar();

        // Calls across parts. Each part's first reading offers what its static methods give back - null where two offered one
        // key - and the keys of the calls it makes to methods it does not hold; no part is given another's while the first
        // reading goes on, as which parts end first changes with the pace. Then the parts that call a method another part
        // offered are read again, given every part's.
        var offered = new ConcurrentDictionary<string, AbstractValue?>(StringComparer.Ordinal);
        var offeredByPart = new ConcurrentDictionary<int, ConcurrentQueue<OfferedValue>>();
        var askedByPart = new ConcurrentDictionary<int, ConcurrentDictionary<string, byte>>();
        var foundByPart = new ConcurrentDictionary<int, HashSet<string>>();
        long callsAcrossKept = 0;
        void Offer(int partNumber, string key, AbstractValue? gives)
        {
            offered.AddOrUpdate(key, gives, (_, _) => null);
            offeredByPart.GetOrAdd(partNumber, _ => new ConcurrentQueue<OfferedValue>()).Enqueue(new OfferedValue(key, gives));
        }

        void Ask(int partNumber, string key)
        {
            if (!outline.MayWrite(key)) return;
            if (Interlocked.Read(ref callsAcrossKept) > MostCallsAcrossPartsKept) return;
            if (askedByPart.GetOrAdd(partNumber, _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal)).TryAdd(key, 0))
                Interlocked.Increment(ref callsAcrossKept);
        }

        MethodsElsewhere FirstReadingOf(FilePart part) => new()
        {
            Offered = (key, gives) => Offer(part.Number, key, gives),
            Asked = key => Ask(part.Number, key),
        };

        // The parts a stopped check finished are not read again: what their first reading told the others is put back as it
        // was told, so the readings again are the same as a check never stopped would make.
        foreach (var finished in outcomes)
        {
            if (finished.Across is not { } told) continue;
            foreach (var offer in told.Offered) Offer(finished.Number, offer.Key, offer.Gives);
            foreach (var key in told.Asked) Ask(finished.Number, key);
            if (askedByPart.ContainsKey(finished.Number)) foundByPart[finished.Number] = told.Found.ToHashSet(StringComparer.Ordinal);
        }

        // Kept in the checkpoint, and put back: no longer needed in memory.
        for (var index = 0; index < outcomes.Count; index++) outcomes[index] = outcomes[index] with { Across = null };

        // Findings that are true only if no other line of the file names something are held until the first reading of every
        // part has ended, and the parts they were made in are finished only then: a check stopped before reads those again.
        var held = new ConcurrentQueue<HeldFinding>();
        var finishedOnceSaid = new ConcurrentDictionary<int, PartOutcome>();

        void Ended(IReadOnlyList<PartOutcome> ended)
        {
            using (stages.Time(Stages.KeepingFinishedParts, Stages.ReadingInParts))
                foreach (var outcome in ended.Where(outcome => !finishedOnceSaid.ContainsKey(outcome.Number))) checkpoint.Keep(outcome);
            lock (gate)
            {
                // What each part told the others is kept in the checkpoint, for a check that goes on from it, not in memory.
                outcomes.AddRange(ended.Select(outcome => outcome with { Across = null }));
                linesDone += ended.Sum(outcome => (long)(outcome.LastLine - outcome.FirstLine + 1));
                findingsSoFar += ended.Sum(outcome => outcome.Findings.Count);
                var takenIn = Interlocked.Read(ref linesTakenIn);
                progress?.Invoke($"Reading {name} in parts: {outcomes.Count:N0} of {outline.Parts.Count:N0} parts, {linesDone:N0} of {outline.Lines:N0} lines analysed " +
                                 $"({takenIn:N0} taken in), {findingsSoFar:N0} possible mistakes so far" +
                                 (pace.Measure().Left is { } estimate ? $" - about {Said(estimate)} left at the speed so far..." : "..."));
                SayHowFar();
            }
        }

        // What a part's readings found by the analyses, by check and line, for a part that calls a method it does not hold -
        // so each reading of it again adds only what none before found.
        static string FoundKey(PartFinding found) => $"{found.Analysis!.CheckId}@{found.Analysis.Span.Line}";

        async Task FirstReadingEndedAsync(IReadOnlyList<PartAnalysed> analysed)
        {
            foreach (var part in analysed)
                if (askedByPart.ContainsKey(part.Outcome.Number))
                    foundByPart[part.Outcome.Number] = part.ToReport.Where(found => found.Analysis is not null).Select(FoundKey).ToHashSet(StringComparer.Ordinal);

            Ended(await Task.WhenAll(analysed.Select(async part =>
            {
                var reported = await RunsAtOnce.EachAsync(part.ToReport, found => ReportInTurnAsync(found, stop), stop);
                var saidNow = new List<Finding>(reported.Length);
                for (var index = 0; index < reported.Length; index++)
                {
                    var found = part.ToReport[index];
                    if (outline.Parts.Count > 1 && found.Logic is { NamedOnNoOtherLine: { Count: > 0 } names })
                        held.Enqueue(new HeldFinding(found.Part.Number, names, found.Part.DeclaringLines(names), reported[index]));
                    else saidNow.Add(reported[index]);
                }

                var outcome = part.Outcome with
                {
                    Findings = saidNow,
                    Across = new PartAcross(
                        offeredByPart.TryGetValue(part.Outcome.Number, out var offers) ? [.. offers] : [],
                        askedByPart.TryGetValue(part.Outcome.Number, out var asks) ? [.. asks.Keys.Order(StringComparer.Ordinal)] : [],
                        foundByPart.TryGetValue(part.Outcome.Number, out var foundBefore) ? [.. foundBefore.Order(StringComparer.Ordinal)] : []),
                };
                if (saidNow.Count < reported.Length) finishedOnceSaid[outcome.Number] = outcome;
                return outcome;
            })));
        }

        // Each finding held is said now that every line can be looked through, unless a line of another part names what it
        // says none does; and the parts they were made in are finished.
        async Task SayWhatOtherLinesLeaveTrueAsync()
        {
            if (held.IsEmpty) return;
            progress?.Invoke($"Looking through the rest of {name} for the names {held.Count:N0} possible mistakes turn on...");
            using var looking = stages.Time(Stages.LookingInOtherParts, Stages.ReadingInParts);
            IReadOnlyList<HeldFinding> waiting = [.. held];
            var namedElsewhere = await OtherLines.NameWhatEachRestsOnAsync(outline, reading.CommentMark, waiting, stop);

            foreach (var ofOnePart in waiting.Zip(namedElsewhere, (finding, named) => (Finding: finding, Named: named)).GroupBy(each => each.Finding.PartNumber))
            {
                var finished = finishedOnceSaid[ofOnePart.Key];
                List<Finding> said = [.. finished.Findings, .. ofOnePart.Where(each => !each.Named).Select(each => each.Finding.Reported)];
                var tally = finished.Tally with { LeftOutForOtherLines = ofOnePart.Count(each => each.Named) };
                checkpoint.Keep(finished with { Findings = said, Tally = tally });
                lock (gate)
                {
                    findingsSoFar += said.Count - finished.Findings.Count;
                    var index = outcomes.FindIndex(outcome => outcome.Number == ofOnePart.Key);
                    outcomes[index] = outcomes[index] with { Findings = said, Tally = tally };
                }
            }
        }

        var foundAcross = 0;
        async Task SecondReadingEndedAsync(IReadOnlyList<PartAnalysed> analysed)
        {
            foreach (var part in analysed)
            {
                var before = foundByPart.GetOrAdd(part.Outcome.Number, _ => new HashSet<string>(StringComparer.Ordinal));
                var more = part.ToReport.Where(found => found.Analysis is not null && !before.Contains(FoundKey(found))).ToList();
                foreach (var found in more) before.Add(FoundKey(found));
                var reported = await RunsAtOnce.EachAsync(more, found => ReportInTurnAsync(found, stop), stop);
                lock (gate)
                {
                    var index = outcomes.FindIndex(outcome => outcome.Number == part.Outcome.Number);
                    outcomes[index] = outcomes[index] with { Findings = [.. outcomes[index].Findings, .. reported] };
                    foundAcross += reported.Length;
                }
            }
        }

        // A run starts once there is a turn for it and fewer runs are going than the governor allows with the memory free now;
        // while memory is short, that is when one of those going has ended. The disk needs room for what a run writes as well: with
        // none, and nothing going that would free some, the reading waits until there is.
        async Task StartRunAsync(List<FilePart> taken, Func<FilePart, MethodsElsewhere?> elsewhereOf, Func<IReadOnlyList<PartAnalysed>, Task> afterReading, Action<FilePart>? partAnalysed = null)
        {
            using (stages.Time(Stages.WaitingForATurn, Stages.ReadingInParts))
            {
                await slots.WaitAsync(stop);
                var writes = taken.Sum(part => part.Written().Sum(line => line.Length + 1L)) * MostWrittenPerCharacter;
                while (true)
                {
                    // The runs still reading their parts, taken once: a run gives its turn back just before its reading ends, so
                    // one counted here may have ended by the time it is waited for - which a list taken once still holds, and is
                    // waited for at once. A run reporting its findings is reading nothing, and is not counted.
                    var going = readings.Where(reading => !reading.IsCompleted).ToList();
                    var allowed = Math.Min(governor.AllowedNow(going.Count), disk.AllowedNow(writes));
                    if (going.Count == 0)
                    {
                        await disk.WaitForRoomAsync(writes, progress, stop);
                        break;
                    }

                    if (going.Count < allowed) break;
                    await Task.WhenAny(going).WaitAsync(stop);
                }
            }

            // The run reads and analyses its parts, gives its turn back, and only then reports what they found - compiling
            // each finding's change in a copy of the whole file, in a turn of its own - so the next run starts meanwhile.
            var readingEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            readings.Add(readingEnded.Task);
            running.Add(Task.Run(async () =>
            {
                var runStarted = Stopwatch.GetTimestamp();
                IReadOnlyList<PartAnalysed> analysed;
                try { analysed = await ReadBatchAsync(taken, outline, budget, reading, workFolder, elsewhereOf, log, stages, stop, partAnalysed); }
                finally
                {
                    Interlocked.Add(ref runsBusyTicks, Stopwatch.GetTimestamp() - runStarted);
                    slots.Release();
                    readingEnded.TrySetResult();
                }

                await afterReading(analysed);
            }, CancellationToken.None));
        }

        // Lets go of the runs that ended; a part that failed stops the reading here rather than at the end.
        async Task LetGoOfEndedRunsAsync()
        {
            readings.RemoveAll(reading => reading.IsCompleted);
            foreach (var ended in running.Where(task => task.IsCompleted).ToList())
            {
                running.Remove(ended);
                await ended;
            }
        }

        var across = new CallsAcrossParts(0, 0, 0, 0, false, TimeSpan.Zero);

        try
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 20);
            var batch = new List<FilePart>(partsPerRun);

            foreach (var partPlan in outline.Parts)
            {
                stop.ThrowIfCancellationRequested();
                var alreadyRead = checkpoint.Finished.ContainsKey(partPlan.Number);
                var own = alreadyRead ? null : new List<string>(partPlan.LineCount);
                using (stages.Time(Stages.ReadingLines, Stages.ReadingInParts))
                {
                    for (var line = partPlan.FirstLine; line <= partPlan.LastLine; line++)
                    {
                        var text = await reader.ReadLineAsync(stop) ?? "";
                        own?.Add(text);
                    }
                }

                Interlocked.Add(ref linesTakenIn, partPlan.LastLine - partPlan.FirstLine + 1);

                if (own is null) continue;
                batch.Add(outline.PartOf(partPlan, own));
                if (batch.Count < partsPerRun && partPlan.Number < outline.Parts.Count) continue;

                var taken = batch;
                batch = new List<FilePart>(partsPerRun);
                await StartRunAsync(taken, FirstReadingOf, FirstReadingEndedAsync, CountPart);
                await LetGoOfEndedRunsAsync();
            }

            // Parts left over when the file's last part was read before - taken from a check stopped part way - take a turn as every run does.
            if (batch.Count > 0) await StartRunAsync(batch, FirstReadingOf, FirstReadingEndedAsync, CountPart);

            await Task.WhenAll(running);
            await SayWhatOtherLinesLeaveTrueAsync();

            // The readings again: each part that calls a function another part offered - a static method the only one of its
            // name in its class, a Python function the only thing of its name, so the call runs it - read again, given what every such method gives back. Only what the analyses find
            // that no reading before found is added. A part read again offers what its own methods give back once more, now
            // knowing what the methods it calls give back; where that says more than before, the parts that call those are
            // read again in the next round - so a method that calls a method in a third part is known where it is called.
            // Each round is given only what the rounds before it worked out, whichever parts end first.
            var againClock = Stopwatch.StartNew();
            var tooManyToKeep = Interlocked.Read(ref callsAcrossKept) > MostCallsAcrossPartsKept;
            var givingMore = offered.Where(entry => entry.Value is not null && outline.MethodWrittenOnce(entry.Key))
                .ToDictionary(entry => entry.Key, entry => entry.Value!, StringComparer.Ordinal);
            var knownSoFar = new Dictionary<string, AbstractValue>(givingMore, StringComparer.Ordinal);
            var givingMoreThanBefore = givingMore.Keys.ToHashSet(StringComparer.Ordinal);
            var partsReadAgain = new HashSet<int>();
            var rounds = 0;
            HashSet<int> CallingAny(HashSet<string> keys) => [.. askedByPart.Where(asked => asked.Value.Keys.Any(keys.Contains)).Select(asked => asked.Key)];

            while (!tooManyToKeep && rounds < MostRoundsAcrossParts && CallingAny(givingMoreThanBefore) is { Count: > 0 } toReadAgain)
            {
                rounds++;
                var givenThisRound = new Dictionary<string, AbstractValue>(knownSoFar, StringComparer.Ordinal);
                var offeredThisRound = new ConcurrentDictionary<string, AbstractValue?>(StringComparer.Ordinal);
                MethodsElsewhere ReadingAgainOf(FilePart part) => new()
                {
                    Gives = key => givenThisRound.GetValueOrDefault(key),
                    Offered = (key, gives) => offeredThisRound.AddOrUpdate(key, gives, (_, _) => null),
                };

                await ReadPartsAgainAsync(toReadAgain, ReadingAgainOf);
                partsReadAgain.UnionWith(toReadAgain);

                givingMoreThanBefore = offeredThisRound
                    .Where(entry => entry.Value is { } gives && outline.MethodWrittenOnce(entry.Key) && !(knownSoFar.TryGetValue(entry.Key, out var before) && before == gives))
                    .Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
                foreach (var key in givingMoreThanBefore) knownSoFar[key] = offeredThisRound[key]!;
            }

            var chainLeftOpen = rounds == MostRoundsAcrossParts && CallingAny(givingMoreThanBefore).Count > 0;
            across = new CallsAcrossParts(givingMore.Count, askedByPart.Count, partsReadAgain.Count, foundAcross, tooManyToKeep, againClock.Elapsed, rounds, chainLeftOpen);

            // The parts of a round read again, a few to each run of the parser as the first reading reads them, from the file afresh.
            async Task ReadPartsAgainAsync(HashSet<int> toReadAgain, Func<FilePart, MethodsElsewhere?> readingAgainOf)
            {
                progress?.Invoke($"Reading {toReadAgain.Count:N0} parts of {name} again, given what the methods of other parts give back...");
                var lastToReadAgain = toReadAgain.Max();
                await using var againStream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
                using var againReader = new StreamReader(againStream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 20);
                var againBatch = new List<FilePart>(partsPerRun);

                foreach (var partPlan in outline.Parts)
                {
                    stop.ThrowIfCancellationRequested();
                    if (partPlan.Number > lastToReadAgain) break;
                    var own = toReadAgain.Contains(partPlan.Number) ? new List<string>(partPlan.LineCount) : null;
                    using (stages.Time(Stages.ReadingLines, Stages.ReadingInParts))
                    {
                        for (var line = partPlan.FirstLine; line <= partPlan.LastLine; line++)
                        {
                            var lineText = await againReader.ReadLineAsync(stop) ?? "";
                            own?.Add(lineText);
                        }
                    }

                    if (own is null) continue;
                    againBatch.Add(outline.PartOf(partPlan, own));
                    if (againBatch.Count < partsPerRun && partPlan.Number < lastToReadAgain) continue;

                    var taken = againBatch;
                    againBatch = new List<FilePart>(partsPerRun);
                    await StartRunAsync(taken, readingAgainOf, SecondReadingEndedAsync);
                    await LetGoOfEndedRunsAsync();
                }

                await Task.WhenAll(running);
            }
        }
        finally
        {
            try { await Task.WhenAll(running); } catch (Exception) when (stop.IsCancellationRequested) { }
            try { Directory.Delete(workFolder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        checkpoint.Finish();
        return Summed(outline, reading, outcomes.OrderBy(outcome => outcome.Number).ToList(), partsFromBefore, budget, clock.Elapsed, across) with
        {
            AcrossParts = across,
            PlanSaid = plan.Why, GovernorSaid = string.Join("; ", new[] { governor.Said(), disk.Said() }.Where(said => said.Length > 0)), FixCompilesAtOnce = fixCompilesAtOnce, RunsAtOnce = runsAtOnce, ReadingTook = readingClock.Elapsed, RunsBusy = Stopwatch.GetElapsedTime(0, Interlocked.Read(ref runsBusyTicks)),
        };
    }

    /// <summary>
    /// Reads a few parts: each written to a file of its own, all of them parsed by one run of the parser while the logic checks read
    /// them, then each part's program analysed as a small program is.
    /// </summary>
    private static async Task<IReadOnlyList<PartAnalysed>> ReadBatchAsync(IReadOnlyList<FilePart> parts, FileOutline outline, LargeFileBudget budget,
        PartsReader reading, string workFolder, Func<FilePart, MethodsElsewhere?> elsewhereOf, Action<string>? log, StageClock stages, CancellationToken stop,
        Action<FilePart>? partAnalysed = null)
    {
        var partFiles = new Dictionary<string, FilePart>(StringComparer.OrdinalIgnoreCase);
        var partNumbers = $"{parts[0].Number}-{parts[^1].Number}";
        using (stages.Time(Stages.WritingParts, Stages.ReadingInParts, partNumbers))
        {
            foreach (var part in parts)
            {
                var folder = Path.Combine(workFolder, $"part-{part.Number:D7}");
                Directory.CreateDirectory(folder);
                var partFile = Path.GetFullPath(Path.Combine(folder, Path.GetFileName(outline.File)));
                await File.WriteAllTextAsync(partFile, string.Join('\n', part.Written()) + "\n", new UTF8Encoding(false), stop);
                partFiles[partFile] = part;
            }
        }

        try
        {
            var parsing = reading.ParseAsync(outline.File, partFiles, stages, partNumbers, stop);

            // The logic checks read the parts side by side while the parser reads them all; then each part's program is analysed
            // beside the others. The parts' programs are held together either way, so side by side they take little more.
            var logicReading = partFiles.Select(entry => Task.Run(() =>
            {
                using (stages.Time(Stages.LogicChecks, Stages.ReadingInParts, entry.Value.Number.ToString(CultureInfo.InvariantCulture)))
                    return LogicOf(entry.Value, entry.Key, log, budget, stop);
            }, stop)).ToList();
            var programs = await parsing;
            var logicFound = await Task.WhenAll(logicReading);

            var analysing = partFiles.Select((entry, index) => Task.Run(() =>
            {
                var program = programs.TryGetValue(entry.Key, out var read) ? read : null;
                var analysed = AnalysedOf(entry.Value, program, logicFound[index], outline, reading, budget, elsewhereOf(entry.Value), stages, stop);
                partAnalysed?.Invoke(entry.Value);
                return analysed;
            }, stop)).ToList();

            return await Task.WhenAll(analysing);
        }
        finally
        {
            foreach (var partFile in partFiles.Keys)
            {
                try { Directory.Delete(Path.GetDirectoryName(partFile)!, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>What the logic checks found in a part, at the file's own lines, and how many of them read it.</summary>
    private sealed record LogicRead(IReadOnlyList<LogicFinding> Findings, int ChecksRun, IReadOnlyList<string> GaveUp, int LeftOut);

    private static LogicRead LogicOf(FilePart part, string partFile, Action<string>? log, LargeFileBudget budget, CancellationToken stop)
    {
        // Read once and let go of with the part, never kept among the files read lately.
        if (SourceFile.ReadOnce(partFile) is not { } source) return new LogicRead([], 0, [], 0);
        var scan = LogicPatterns.ScanCounted(source, log, budget, stop);
        var kept = new List<LogicFinding>();
        var leftOut = 0;

        foreach (var found in scan.Findings)
        {
            var fileLine = part.FileLineOf(found.Line);
            if (!part.Holds(fileLine)) continue;
            if (part.Renumbered(found.Message) is not { } message)
            {
                leftOut++;
                continue;
            }

            kept.Add(found with { Line = fileLine, Message = message, Fix = InTheFile(found.Fix, part) });
        }

        return new LogicRead(kept, scan.ChecksRun, scan.GaveUp, leftOut);
    }

    /// <summary>
    /// A part's change, put at the file's own lines - or null when it reaches a line Axiom wrote for the part, or names one,
    /// which has no number of its own in the file.
    /// </summary>
    private static LocalFix? InTheFile(LocalFix? fix, FilePart part)
    {
        if (fix is null) return null;
        var first = part.FileLineOf(fix.StartLine);
        var last = part.FileLineOf(fix.StartLine + Math.Max(fix.RemoveCount, 1) - 1);
        if (!part.Holds(first) || !part.Holds(last) || last - first != Math.Max(fix.RemoveCount, 1) - 1) return null;
        if (part.Renumbered(fix.Title) is not { } title || part.Renumbered(fix.Explanation) is not { } explanation) return null;
        return fix with { File = part.File, StartLine = first, Title = title, Explanation = explanation };
    }

    /// <summary>Everything found in one part - its logic checks', its analyses', its proofs' - turned into the report's findings.</summary>
    private static PartAnalysed AnalysedOf(FilePart part, IrProgram? program, LogicRead logic, FileOutline outline, PartsReader reading, LargeFileBudget budget,
        MethodsElsewhere? elsewhere, StageClock stages, CancellationToken stop)
    {
        var window = new SourceFile { Path = part.File, Lines = part.Window() };
        var partNumber = part.Number.ToString(CultureInfo.InvariantCulture);

        // A part holds some of its classes' methods, and some of the file's functions: a call the file writes more than one
        // function for is not taken to run the one the part holds, as another part may hold the one it runs.
        // One that calls a function another part holds, and that always raises, does not go on past the call.
        if (program is not null)
            program = MayNotComeBack.Mark(NeverReturning.Mark(program, outline.NeverComesBack), outline.MayHold) with { MayRunAMethodNotHeld = outline.MayRunAnotherMethod, EnumsElsewhere = outline.EnumCases, LinesHeld = (part.FirstLine, part.LastLine) };

        // What the part found, in the order found, to be reported once its run has given its turn back. A class too big is
        // counted over the whole file, by its outline - no part holds all its methods - and said in the part that holds the
        // line it is declared on.
        var toReport = new List<PartFinding>(logic.Findings.Select(found => new PartFinding(part, window, found, null)));
        toReport.AddRange(outline.ClassesDeclared.Where(declared => part.Holds(declared.DeclaredOn) && declared.Methods >= ClassTooBig.MostMethods)
            .Select(tooBig => new PartFinding(part, window, null, ClassTooBig.Of(part.File, tooBig.DeclaredOn, tooBig.Name, tooBig.Methods))));

        var problems = new List<PartProblem>();
        var leftOut = logic.LeftOut;
        var turningOnValuesElsewhere = 0;
        string? notRead = null;
        var tally = new PartTally { LogicChecksRun = logic.ChecksRun, LogicGaveUp = logic.GaveUp };
        IReadOnlyList<AlgorithmSeen> recognised = [];
        IReadOnlyList<ComplexityKept> mostComplex = [];

        if (program is null || program.NotRead is not null)
        {
            notRead = program?.NotRead ?? $"{reading.Parser} wrote nothing for it.";
        }
        else
        {
            foreach (var problem in program.Problems)
            {
                var saidAtALine = false;
                foreach (var said in ParserProblems(problem))
                {
                    saidAtALine = true;
                    var fileLine = part.FileLineOf(said.PartLine);
                    if (part.Holds(fileLine)) problems.Add(new PartProblem(fileLine, said.Message));
                    else leftOut++;
                }

                if (!saidAtALine) notRead = problem;
            }

            if (program.Problems.Count == 0)
            {
                var text = new SourceText();
                text.Hold(part.File, part.Window());
                var following = new PathFollowing { MostWork = budget.MaxSolverWork, Stop = stop };
                IReadOnlyList<AnalysisFinding> analysed;
                ExplicitContracts declared;
                using (stages.Time(Stages.FollowingValues, Stages.ReadingInParts, partNumber))
                {
                    declared = ExplicitContracts.Read(program, text);
                    analysed = AbstractChecks.Run(program, text, null, following, declared, elsewhere);
                }

                ProofResults proven;
                using (stages.Time(Stages.Proofs, Stages.ReadingInParts, partNumber))
                {
                    proven = PropertyProver.Prove(program, text, declared, ExternalSolver.OnThisComputer,
                        Measures.Escalation.FunctionsAtProofBeforeAnyRun(program, analysed));
                }

                foreach (var found in analysed.Concat(proven.Findings))
                {
                    if (!part.Holds(found.Span.Line) || !string.Equals(found.Span.File, part.File, StringComparison.OrdinalIgnoreCase)) continue;
                    if (found.GivenNoValueHere.Any(outline.GivesAValueTo))
                    {
                        turningOnValuesElsewhere++;
                        continue;
                    }

                    // A change reaching past the part's own lines would be worked out from lines it does not hold.
                    var ownChange = found.Fix is { } change && part.Holds(change.StartLine) && part.Holds(change.StartLine + Math.Max(change.RemoveCount, 1) - 1);
                    toReport.Add(new PartFinding(part, window, null, ownChange ? found : found with { Fix = null }));
                }

                int Counted(ProofOutcome outcome) => proven.Proofs.Count(proof => proof.Outcome == outcome && part.Holds(proof.Span.Line));
                tally = tally with
                {
                    Functions = following.Functions, CouldSettle = following.CouldSettle, Followed = following.FollowedOfThoseThatCouldSettle,
                    NotFollowedForWork = following.NotFollowedForWork, NotFollowedForTime = following.NotFollowedForTime,
                    SearchesStoppedForTime = following.SearchesStoppedForTime, StoppedAtShareForWork = following.StoppedAtShareForWork,
                    StoppedAtShareForTime = following.StoppedAtShareForTime,
                    PropertiesProven = Counted(ProofOutcome.Proven), PropertiesBroken = Counted(ProofOutcome.Counterexample),
                    PropertiesNeither = Counted(ProofOutcome.Inconclusive), PropertiesOutsideTheModel = Counted(ProofOutcome.Unsupported),
                };

                using var measuring = stages.Time(Stages.AlgorithmsAndComplexity, Stages.ReadingInParts, partNumber);
                recognised = [.. AlgorithmRecognition.Of(program).Where(seen => part.Holds(seen.Line)).Take(MostKeptToShow)];
                mostComplex = [.. program.AllFunctions
                    .Where(function => part.Holds(function.Span.Line))
                    .Select(Measures.Complexity.Of)
                    .Where(measured => measured.Value > 1)
                    .OrderByDescending(measured => measured.Value).ThenBy(measured => measured.Function.Span.Line)
                    .Take(Measures.Complexity.MostSaid)
                    .Select(measured => new ComplexityKept(measured.Value, measured.Function.Span.Line, measured.Said))];
            }
            else
            {
                notRead ??= $"{reading.Parser} found a mistake in how its code is written, said as a syntax error.";
            }
        }

        // The method round each finding is kept with it while the part's reading is at hand, for the fix engine; the rest of
        // the reading is let go of with the part.
        if (program is { NotRead: null })
        {
            var methods = MethodsOf(program, part.File);
            var codeOfEachMethod = new Dictionary<IrFunction, IrProgram>(ReferenceEqualityComparer.Instance);
            for (var index = 0; index < toReport.Count; index++)
            {
                var line = toReport[index].Logic?.Line ?? toReport[index].Analysis!.Span.Line;
                toReport[index] = toReport[index] with { CodeAround = CodeAround(program, methods, line, codeOfEachMethod) };
            }
        }

        return new PartAnalysed(new PartOutcome
        {
            Number = part.Number, FirstLine = part.FirstLine, LastLine = part.LastLine, Findings = [], Problems = problems,
            Recognised = recognised, MostComplex = mostComplex,
            Tally = tally with { LeftOutForWrittenLines = leftOut, LeftOutForValuesElsewhere = turningOnValuesElsewhere, NotRead = notRead },
        }, toReport);
    }

    /// <summary>A method of a part's reading, with the file's lines it starts and ends on.</summary>
    private sealed record MethodLines(IrFunction Method, int FirstLine, int LastLine);

    /// <summary>Every method and function of the part's reading written in the file, with its lines, worked out once for the part.</summary>
    private static IReadOnlyList<MethodLines> MethodsOf(IrProgram program, string file) =>
    [
        .. program.AllFunctions
            .Where(function => function.Name != IrFunction.ModuleBody && string.Equals(function.Span.File, file, StringComparison.OrdinalIgnoreCase))
            .Select(function => new MethodLines(function, function.Span.Line, IrFunctions.LastLine(function))),
    ];

    /// <summary>
    /// The outermost method round a line, with every function written inside it, in its class - a program of that method
    /// alone, made once for each method - or null when no method of the part is round the line.
    /// </summary>
    private static IrProgram? CodeAround(IrProgram program, IReadOnlyList<MethodLines> methods, int line, Dictionary<IrFunction, IrProgram> codeOfEachMethod)
    {
        var outermost = methods.Where(method => method.FirstLine <= line && method.LastLine >= line)
            .OrderBy(method => method.FirstLine).ThenByDescending(method => method.LastLine).FirstOrDefault();
        if (outermost is null) return null;
        if (codeOfEachMethod.TryGetValue(outermost.Method, out var made)) return made;

        var inside = methods.Where(method => method.FirstLine >= outermost.FirstLine && method.LastLine <= outermost.LastLine)
            .Select(method => method.Method).ToHashSet(ReferenceEqualityComparer.Instance);
        var classes = program.Classes
            .Where(owner => owner.Methods.Any(inside.Contains))
            .Select(owner => owner with { Methods = [.. owner.Methods.Where(inside.Contains)] })
            .ToList();
        return codeOfEachMethod[outermost.Method] = new IrProgram(program.Language, program.Files, classes, [.. program.Functions.Where(inside.Contains)], [])
        {
            MayRunAMethodNotHeld = program.MayRunAMethodNotHeld,
        };
    }

    /// <summary>Each problem a language's parser said of a part - "line 12: ';' expected; line 40: ..." - with its line in the part.</summary>
    private static IEnumerable<(int PartLine, string Message)> ParserProblems(string problem)
    {
        foreach (Match said in ParserProblem().Matches(problem))
            yield return (int.Parse(said.Groups["line"].Value, CultureInfo.InvariantCulture), said.Groups["message"].Value.Trim());
    }

    [GeneratedRegex(@"line (?<line>\d+): (?<message>.*?)(?=; line \d+: |$)", RegexOptions.Singleline)]
    private static partial Regex ParserProblem();

    /// <summary>
    /// What was done with the calls from one part of a file to a function in another, said for the report: what the
    /// second reading covered, or null when it read no part; and what was not followed from one part to another.
    /// </summary>
    private static (string? Covered, string NotFollowed) CallsAcrossPartsSaid(string name, PartsReader reading, CallsAcrossParts across, int partsFromBefore)
    {
        var invariant = CultureInfo.InvariantCulture;
        string Number(long value) => value.ToString("N0", invariant);
        string Counted(long count, string one, string many) => count == 1 ? $"1 {one}" : $"{Number(count)} {many}";
        var called = reading.CalledAcrossParts;
        var calledShortly = called.Split(' ')[^1];
        var fromBefore = partsFromBefore > 0
            ? $" {Counted(partsFromBefore, "part was", "parts were")} taken from an earlier check, so what their methods give back, and what they call, was not known to the second reading."
            : "";

        if (across.TooManyToKeep)
            return (null, $"Calls from one part of {name} to a {called} in another: more than {Number(MostCallsAcrossPartsKept)} were made, more than Axiom keeps " +
                          "track of, so no part was read again given what the other parts' methods give back." + fromBefore);

        var notFollowed = $"Calls from one part of {name} to another not followed: {reading.CallsNotFollowed}" +
                          (across.ChainLeftOpen
                              ? $"; nor what a {calledShortly} gives back because of others in further parts, past {MostRoundsAcrossParts} rounds of reading again the parts that call them"
                              : "") + "." + fromBefore;

        if (across.PartsReadAgain == 0)
            return ($"Calls from one part of {name} to a {called} in another: " +
                    (across.PartsThatCall == 0
                        ? "none were made"
                        : $"made in {Counted(across.PartsThatCall, "part", "parts")}, to no {calledShortly} that gives back more than {reading.GivesMoreThan.OfOne}") +
                    ", so no part needed reading again.", notFollowed);

        var shownAlways = reading.Language == "Python" ? "always 0, never None" : "always 0, never null";
        return ($"Calls from one part of {name} to a {called} in another: " +
                Counted(across.MethodsGivingMore, $"{calledShortly} gives back more than {reading.GivesMoreThan.OfOne}", $"{calledShortly}s give back more than {reading.GivesMoreThan.OfMany}") +
                $" - {shownAlways} and so on, as the part each is written in worked out - and the " +
                $"{Counted(across.PartsReadAgain, "part that calls one was", "parts that call one were")} read again, given what those {calledShortly}s give back, " +
                $"in {Said(across.Took)}: {Counted(across.FoundMore, "more possible mistake", "more possible mistakes")} found." +
                (across.Rounds > 1
                    ? $" That took {Number(across.Rounds)} rounds, as a {calledShortly} that calls one in another part gives back more once that one is known."
                    : ""), notFollowed);
    }

    /// <summary>What every part found and covered, added up and said for the whole file.</summary>
    private static PartsRead Summed(FileOutline outline, PartsReader reading, IReadOnlyList<PartOutcome> outcomes, int partsFromBefore, LargeFileBudget budget, TimeSpan took,
        CallsAcrossParts across)
    {
        var invariant = CultureInfo.InvariantCulture;
        var name = Path.GetFileName(outline.File);
        string Number(long value) => value.ToString("N0", invariant);
        string Counted(long count, string what) => $"{Number(count)} {what}{(count == 1 ? "" : "s")}";

        var linesRead = outcomes.Sum(outcome => (long)(outcome.LastLine - outcome.FirstLine + 1));
        var tallies = outcomes.Select(outcome => outcome.Tally).ToList();
        var notRead = tallies.Count(tally => tally.NotRead is not null);
        var leftOut = tallies.Sum(tally => tally.LeftOutForWrittenLines);
        var logicFound = outcomes.Sum(outcome => outcome.Findings.Count(finding => finding.RuleId.StartsWith("logic-", StringComparison.Ordinal)));
        var checksRun = tallies.Count == 0 ? 0 : tallies.Max(tally => tally.LogicChecksRun);
        var gaveUp = tallies.SelectMany(tally => tally.LogicGaveUp).GroupBy(id => id).Select(group => $"{group.Key} in {Counted(group.Count(), "part")}").ToList();

        var filesSaid = $"{name}: {outline.Bytes / 1048576.0:N1} MB, {Number(outline.Lines)} lines - more than the {(IsPython(outline.File) ? budget.ReadPythonInPartsFromMB : budget.ReadInPartsFromMB)} MB of {reading.Language} Axiom reads whole on " +
                        $"this computer, so it was read in {Counted(outline.Parts.Count, "part")} of {Number(outline.Parts.Count == 0 ? 0 : outline.Lines / outline.Parts.Count)} lines on average, each cut between " +
                        $"{reading.CutsSaid}: {Number(linesRead)} of its {Number(outline.Lines)} lines were read." +
                        (partsFromBefore > 0 ? $" {Number(partsFromBefore)} of the parts were taken from an earlier check of the same file, unchanged, that was stopped part way." : "") +
                        (outline.EndedOpen ? $" The file ends with {reading.LeftOpenSaid} still open, which {reading.Parser} said in its last part." : "");

        var logicSaid = new List<string>
        {
            $"The {checksRun} logic checks for {reading.Language} read {(outline.Parts.Count == 1 ? "the 1 part" : $"each of the {Number(outline.Parts.Count)} parts")} of {name}: {Counted(logicFound, "possible mistake")} found.",
        };
        if (gaveUp.Count > 0) logicSaid.Add($"Logic checks that gave up reading a part of {name}, so looked for nothing there: {string.Join(", ", gaveUp)}.");

        var functions = tallies.Sum(tally => (long)tally.Functions);
        var couldSettle = tallies.Sum(tally => (long)tally.CouldSettle);
        var followed = tallies.Sum(tally => (long)tally.Followed);
        var valuesSaid = new List<string>
        {
            couldSettle == 0
                ? $"Deep analysis coverage of {name}, part by part: {Number(functions)} functions and blocks of code were read; none of them holds a possible mistake or a step that can fail, so no paths needed following."
                : $"Deep analysis coverage of {name}, part by part: {Number(functions)} functions and blocks of code were read; {Number(couldSettle)} of them hold a possible " +
                  $"mistake or a step that can fail, and the paths of {Number(followed)} of those ({(100.0 * followed / couldSettle).ToString("0.#", invariant)}%) were followed, those with a possible mistake first.",
        };

        var (acrossCovered, acrossNotFollowed) = CallsAcrossPartsSaid(name, reading, across, partsFromBefore);
        if (acrossCovered is not null) valuesSaid.Add(acrossCovered);
        var notFollowed = new List<string>
        {
            acrossNotFollowed,
            $"The call graph, criticality, the most relied-on functions and functions written twice, across the whole of {name}: not worked out for a file read in parts. " +
            "Each class's methods are counted over the whole file, by the reading that plans its parts, for a class too big.",
        };
        var forWork = tallies.Sum(tally => (long)tally.NotFollowedForWork + tally.StoppedAtShareForWork);
        var forTime = tallies.Sum(tally => (long)tally.NotFollowedForTime + tally.SearchesStoppedForTime + tally.StoppedAtShareForTime);
        if (forWork + forTime > 0)
            notFollowed.Add($"Paths in {name} not followed to their end: {Counted(forWork, "function")} for the work each part may do, {Number(forTime)} for the time it may take.");
        if (notRead > 0)
        {
            var why = tallies.First(tally => tally.NotRead is not null).NotRead!.TrimEnd('.');
            notFollowed.Add($"Following every value through {Counted(notRead, "part")} of {name}: {(notRead == 1 ? "it" : "they")} could not be read - {why}.");
        }

        if (leftOut > 0)
            notFollowed.Add($"{Number(leftOut)} findings in {name} named a line Axiom wrote before or after a part - its classes' declarations, or a closing brace - " +
                            "which has no number in the file, so they were left out rather than said at a line they are not on.");

        var namedInOthers = tallies.Sum(tally => (long)tally.LeftOutForOtherLines);
        if (namedInOthers > 0)
            notFollowed.Add((namedInOthers == 1 ? $"1 possible mistake in {name} was" : $"{Number(namedInOthers)} possible mistakes in {name} were") +
                            " left out: each would say no line of the file ever puts anything into a collection, as no line of the part it was found in does, " +
                            "but a line of another part has the name of that collection, or of a function handed it, and may be the one that does.");

        var turningOnOthers = tallies.Sum(tally => (long)tally.LeftOutForValuesElsewhere);
        if (turningOnOthers > 0)
            notFollowed.Add((turningOnOthers == 1 ? $"1 possible slow search in {name} was" : $"{Number(turningOnOthers)} possible slow searches in {name} were") +
                            " left out: each looks through something another part gives its value, and a search is slow in a list but not in a set - " +
                            "which of them it is cannot be told from the part the search is in.");

        var proven = tallies.Sum(tally => (long)tally.PropertiesProven);
        var broken = tallies.Sum(tally => (long)tally.PropertiesBroken);
        var neither = tallies.Sum(tally => (long)tally.PropertiesNeither);
        var outside = tallies.Sum(tally => (long)tally.PropertiesOutsideTheModel);
        const string looked = "Formal verification of the properties the code states - its asserts, and the contracts it declares with icontract, deal, JML or Code Contracts";
        var proofsSaid = proven + broken + neither + outside == 0
            ? $"{looked}, part by part: {name} states none, so there was nothing to prove."
            : $"{looked}, part by part: {Number(proven + broken + neither + outside)} checked in {name} - {Number(proven)} proven, {Number(broken)} broken with inputs that show it, " +
              $"{Number(neither)} neither shown nor broken, {Number(outside)} outside what Axiom models.";

        // A parser that stops at the first mistake says nothing of the code after it: what it said of a later part may only be
        // that part cut where the mistake put the cut.
        IReadOnlyList<PartProblem> problems = [.. outcomes.SelectMany(outcome => outcome.Problems)];
        if (reading.StopsAtTheFirstMistake) problems = [.. problems.OrderBy(problem => problem.Line).Take(1)];

        return new PartsRead
        {
            File = outline.File, Bytes = outline.Bytes, Lines = outline.Lines, Parts = outline.Parts.Count, PartsFromBefore = partsFromBefore,
            Findings = [.. outcomes.SelectMany(outcome => outcome.Findings)],
            Problems = problems,
            LogicChecksSaid = logicSaid, ValuesSaid = valuesSaid, NotFollowedSaid = notFollowed, ProofsSaid = proofsSaid, FilesSaid = filesSaid,
            Recognised = [.. outcomes.SelectMany(outcome => outcome.Recognised).Take(MostKeptToShow)],
            MostComplex = [.. outcomes.SelectMany(outcome => outcome.MostComplex).OrderByDescending(kept => kept.Value).ThenBy(kept => kept.Line)
                .Take(Measures.Complexity.MostSaid).Select(kept => kept.Said)],
            Took = took,
        };
    }

    /// <summary>
    /// A part's finding as the report says it when its change was not compiled: a Java part does not compile on its own, as it
    /// calls methods in other parts, and the whole of the file may be too large to.
    /// </summary>
    public static Task<Finding> ReportedUncompiled(PartFinding found, CancellationToken stop)
    {
        var name = Path.GetFileName(found.Part.File);
        var notCompiled = IsJava(name)
            ? $"Not compiled: {name} is read in parts, and a part does not compile on its own, as it calls methods in other parts."
            : $"Not compiled: {name} is read in parts, and the change was made in none of them.";
        var verified = Verification.NotTested.With(VerificationStage.Compiled, StageResult.Skipped, notCompiled);

        if (found.Logic is { } logic)
            return Task.FromResult(FindingFactory.FromPattern(logic, found.Window, logic.Fix is null ? null : notCompiled, logic.Fix is not null) with { Verified = verified });

        var analysis = found.Analysis!;
        return Task.FromResult(FindingFactory.FromAnalysis(analysis, found.Window, analysis.Fix is null ? null : notCompiled, analysis.Fix is not null) with { Verified = verified });
    }

    /// <summary>A time left, in words: "about 3 hours 20 minutes", "12 minutes", "40 seconds".</summary>
    private static string Said(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min"
        : time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes} min"
        : $"{Math.Max(1, (int)time.TotalSeconds)} s";
}
