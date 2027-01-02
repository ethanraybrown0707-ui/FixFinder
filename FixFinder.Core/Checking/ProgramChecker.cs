using System.Text.RegularExpressions;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Diffing;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Profiling;
using FixFinder.Core.Logic;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;
using FixFinder.Core.Progress;
using FixFinder.Core.Sources;

namespace FixFinder.Core.Checking;

public enum CheckLane
{
    Syntax,
    Logic,
}

/// <summary>The stages a check is timed as, for <see cref="CheckProfile"/>: those of the check itself, and those inside reading the code.</summary>
public static class CheckStages
{
    public const string BuildingAndRunning = "Building and running";
    public const string ReadingTheCode = "Reading the code";
    public const string LogicChecks = "Logic checks, whole files";
    public const string CheckingPatternFixes = "Checking the logic checks' fixes";
    public const string FollowingValues = "Following values, whole files";
    public const string AddingPartsFindings = "Adding the parts' findings";
    public const string DrawingThePage = "Drawing the page";
    public const string TryingFixes = "Trying fixes";
    public const string PreciseFixes = "Precise fixes";
    public const string Measures = "Criticality, priority and history";
}

/// <summary>Everything one check found, and how the program ran.</summary>
public sealed record CheckReport(
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<string> Notes,
    string SyntaxSummary,
    string LogicSummary,
    SessionOutcome? Run)
{
    /// <summary>Inputs that take the program each of its ways, and what it printed with each - for a program that reads what is typed.</summary>
    public IReadOnlyList<Analysis.Dynamic.InputTried> Tried { get; init; } = [];

    /// <summary>The algorithms the program's functions have the shape of - a binary search, a bubble sort - with what makes them look so.</summary>
    public IReadOnlyList<Analysis.Recognition.AlgorithmSeen> Recognised { get; init; } = [];

    /// <summary>
    /// The most complex functions of the file checked, by McCabe's cyclomatic complexity, most complex first, each in words -
    /// `grade` on line 12: 7 - 3 `if`s, 2 loops and 1 `and` or `or`; nothing when no function in it decides anything.
    /// </summary>
    public IReadOnlyList<string> Complexity { get; init; } = [];

    /// <summary>
    /// How the program's own files use each other, a line for each that uses others - `main.py` uses `grades.py` - for a
    /// Python, JavaScript or TypeScript program of more than one file; nothing otherwise.
    /// </summary>
    public IReadOnlyList<string> FileMap { get; init; } = [];

    /// <summary>
    /// Each failing input kept from an earlier check of the program, run again, with what came of it - "`mean(values=[])`,
    /// kept since the check of 3 December 2026, still stops with ZeroDivisionError: division by zero on line 4" - for a
    /// Python program checked by the window while it keeps the history; nothing otherwise.
    /// </summary>
    public IReadOnlyList<string> RanAgain { get; init; } = [];

    /// <summary>
    /// For each of the program's functions whose own code can give back nothing - None, null, undefined or nil - what the
    /// program did when the first of its calls to give back something else gave back that instead, measured by running it so,
    /// for a program run on its own, with no arguments, that ends without an error as it is; nothing otherwise. See
    /// <see cref="Analysis.Dynamic.WhatIfNone"/>, for Python, and <see cref="Analysis.Dynamic.WhatIfMissing"/>.
    /// </summary>
    public IReadOnlyList<string> WhatIf { get; init; } = [];

    /// <summary>
    /// Each property the code states - an assert, or a contract it declares - and what formal verification made of it:
    /// proven, broken by inputs that show it, neither, or outside what Axiom models, each with what it rests on.
    /// </summary>
    public IReadOnlyList<Analysis.Proofs.PropertyProof> Proofs { get; init; } = [];

    /// <summary>What the check looked for, with what came of each part, and what it could not look at, with why.</summary>
    public Coverage Coverage { get; init; } = Coverage.None;

    /// <summary>Where the check's time and memory went, stage by stage, as measured while it ran.</summary>
    public CheckProfile? Profile { get; init; }

    /// <summary>
    /// The functions of the file checked the rest of the program relies on most, most first, each in words - `average` on
    /// line 1: called from 3 places, by `report` and `main`, and through them by 1 more; nothing when none is called much.
    /// </summary>
    public IReadOnlyList<string> ReliedOn { get; init; } = [];

    /// <summary>
    /// How often each of the program's own files has changed, from the git history of the repository it is in, most first
    /// - `grades.py`: changed in 14 of the 50 commits read, last on 2026-11-20; nothing for a program not in a repository.
    /// </summary>
    public IReadOnlyList<string> OftenChanged { get; init; } = [];

    /// <summary>
    /// How critical each function of the file checked is, the most first, each with its score out of 100, its band and each
    /// part's points - `average` on line 1: 74 of 100, high - called from 4 places (12 of 15), ...; nothing when the code
    /// was not read, or no function scored anything.
    /// </summary>
    public IReadOnlyList<string> Criticality { get; init; } = [];

    /// <summary>What the scores are out of, and the parts not measured; null when there are no scores.</summary>
    public string? CriticalityOutOf { get; init; }

    /// <summary>
    /// For a program of more than one file, each file by its most critical function, the most critical first, with how
    /// many of its functions are in each band; nothing for a program of one.
    /// </summary>
    public IReadOnlyList<string> CriticalityByFile { get; init; } = [];

    /// <summary>
    /// The importance map: every function of every file by its score and band, each file's in the order the file has them,
    /// the files the most critical first - for a program the lists do not show whole; nothing otherwise.
    /// </summary>
    public IReadOnlyList<Analysis.Measures.HeatOfFile> CriticalityMap { get; init; } = [];

    /// <summary>
    /// How suspicious each function of the file checked looks, the most first, each with its score out of 100 and the V8
    /// plan's signals it showed - `average` on line 1: 75 of 100 - proof candidate on line 4 (+30), ...; nothing when the
    /// code was not read, or no function showed a signal.
    /// </summary>
    public IReadOnlyList<string> Suspicion { get; init; } = [];

    /// <summary>
    /// Which functions of the file checked to look at first, the V8 plan's priority, the highest first - `average` on line 1:
    /// priority 47 of 100 - criticality 31 (weighed 45), suspicion 75 (weighed 35), ...; nothing when the code was not read,
    /// or no function's priority came to anything.
    /// </summary>
    public IReadOnlyList<string> Priority { get; init; } = [];

    /// <summary>What the priorities are out of: the plan's weights and the parts that could not be measured; null with no list.</summary>
    public string? PriorityOutOf { get; init; }

    /// <summary>
    /// The V8 plan's escalation level of each function of the file checked at the enhanced level or above, or lowered by
    /// verification, the highest first - `average` on line 1: level 4, proof - forced by a potential security issue,
    /// suspicion 55; nothing when the code was not read, or no function came to that.
    /// </summary>
    public IReadOnlyList<string> Escalation { get; init; } = [];

    /// <summary>
    /// How each page drawn changed since its last drawing - what kind of difference it is and how sure Axiom is its files made
    /// it, the changes of style grouped and followed to the declarations that set them, the elements that went, came or
    /// moved, and the pixels no element's change accounts for - then what changed the same way on more than one page;
    /// nothing when no page was drawn before, or none was drawn.
    /// </summary>
    public IReadOnlyList<string> VisualChanges { get; init; } = [];

    /// <summary>How big the program is - its files, lines, classes and functions - as the check read it; null when it read none of it.</summary>
    public ProgramSize? Size { get; init; }

    /// <summary>
    /// How far the analyses reached through the program's functions: how many were read, how many could settle or find
    /// something, and how many of those had their paths followed; null when the values were not followed.
    /// </summary>
    public AnalysisReach? Reach { get; init; }

    /// <summary>
    /// The program's historical risk, from git's history of its file and Axiom's earlier checks of it - Historical risk of
    /// `grades.py`: 46 of 100 - ...; null for a check that only read the code, or a program with neither.
    /// </summary>
    public string? HistoricalRisk { get; init; }
}

/// <summary>Checks a program's syntax and its logic at the same time, and reports every mistake found with how sure it is and how
/// to fix it.</summary>
public sealed partial class ProgramChecker(FixFinderHttpClient http, FixSourceRegistry sources)
{
    private const int MostErrorsFixed = 12;
    private const int MostWarningsFixed = 20;

    private readonly object _gate = new();
    private readonly List<Finding> _findings = [];

    /// <summary>
    /// The rules of the findings the code's own checks made - its logic checks and its analyses, the trials calling its functions
    /// with values of Axiom's own, the checks reading a site's or an app's files together, and drawing its page: the findings the
    /// summary counts as found in the code, whatever their rule's id starts with.
    /// </summary>
    private readonly HashSet<string> _rulesFoundInTheCode = new(StringComparer.Ordinal);

    /// <summary>
    /// Where a missing value came from, waiting for a finding on the line the program stopped on: the second run can end before
    /// the analysis that finds the same mistake there has finished, when the crash itself has been joined with the finding for
    /// the line that made the value - the same change fixes both - so nothing was on that line yet to say it on.
    /// </summary>
    private AwaitedRootCause? _rootCauseAwaited;
    private readonly List<string> _notes = [];

    /// <summary>The fixes being compared with the code as it is - what each changes in what the program does - by the fix it is.</summary>
    private readonly Dictionary<string, FixStepRun<IReadOnlyList<string>>> _comparing = [];

    /// <summary>The fixes being run in a copy of the program, to see whether the failure stops, by the fix it is.</summary>
    private readonly Dictionary<string, FixStepRun<Verification>> _verifying = [];

    /// <summary>
    /// The copies saying why the line a run stopped on ran, each of which builds and runs the program again: run beside the
    /// copies that try the fixes, rather than after them, and waited for before the report is finished.
    /// </summary>
    private readonly List<Task> _runningInCopies = [];

    /// <summary>Each fix's file read again with the fix made, by the fix it is.</summary>
    private readonly Dictionary<string, FixStepRun<FollowedFix>> _following = [];

    /// <summary>The steps started for fixes that a later choice of them did not keep: stopped, and waited for before the report is finished.</summary>
    private readonly List<(Task Done, CancellationTokenSource Stop)> _stoppedSteps = [];

    /// <summary>Lets one choice of the fixes given the costly steps be made at a time.</summary>
    private readonly object _choosing = new();

    /// <summary>Each file a fix is in, read once for every fix in it: null for one that could not be read.</summary>
    private readonly Dictionary<string, SourceFile?> _fixFiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each file read on its own as it is, once, for every fix in it to be compared with.</summary>
    private readonly Dictionary<string, Task<CodeReading?>> _readAsItIs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ends once the values have been followed through the program - or it is known they will not be - so a large file is
    /// read again for a fix only after the check's own reading of it has let go of its memory.
    /// </summary>
    private readonly TaskCompletionSource _valuesFollowed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The mistakes each fix was found to remove, by the fix it is.</summary>
    private readonly Dictionary<string, IReadOnlyList<CodeFindingPlace>> _removedByFix = [];

    /// <summary>What else each fix was measured to do to its file - the problems it brings and the complexity it changes - by the fix it is.</summary>
    private readonly Dictionary<string, FixImpact> _impactOfFix = [];

    /// <summary>One costly step started for one fix: the finding it was started for, what it gives, and how to stop it.</summary>
    private sealed record FixStepRun<T>(Finding For, Task<T?> Result, CancellationTokenSource Stop) where T : class;

    /// <summary>What reading a fix's file again with the fix made found: the other findings it removes, and what else it does.</summary>
    private sealed record FollowedFix(IReadOnlyList<CodeFindingPlace> Removed, FixImpact Impact);

    /// <summary>
    /// How the changes of one file read in parts were shown to compile: in the part each is in, where a part compiles alone, as
    /// Python's do; by compiling only the type each is in against the rest
    /// of the file compiled once, or in a copy of the whole file - counted as its findings are reported, side by side.
    /// </summary>
    internal sealed class PartsFixCompiles
    {
        private int _byItsTypeAlone;
        private int _inAWholeCopy;
        private int _inItsPart;

        public void CountedByItsTypeAlone() => Interlocked.Increment(ref _byItsTypeAlone);

        public void CountedInAWholeCopy() => Interlocked.Increment(ref _inAWholeCopy);

        public void CountedInItsPart() => Interlocked.Increment(ref _inItsPart);

        /// <summary>
        /// "; 75 fixes were compiled, up to 4 at once: 70 by compiling only the type each is in, against the rest of the file
        /// compiled once, and 5 in a copy of the whole file" - nothing when no change was compiled.
        /// </summary>
        public string Said(int mostAtOnce)
        {
            var (byItsTypeAlone, inAWholeCopy) = (Volatile.Read(ref _byItsTypeAlone), Volatile.Read(ref _inAWholeCopy));
            if (Volatile.Read(ref _inItsPart) is > 0 and var inItsPart)
                return $"; {inItsPart:N0} {(inItsPart == 1 ? "fix was" : "fixes were")} compiled, up to {mostAtOnce} at once, each in a copy of the part it is in";

            var compiled = byItsTypeAlone + inAWholeCopy;
            if (compiled == 0) return "";

            const string TypeAlone = "against the rest of the file compiled once";
            var how = byItsTypeAlone == 0 ? ", each in a copy of the whole file"
                : inAWholeCopy == 0 ? $", each by compiling only the type it is in, {TypeAlone}"
                : $": {byItsTypeAlone:N0} by compiling only the type {(byItsTypeAlone == 1 ? "it is" : "each is")} in, {TypeAlone}, and {inAWholeCopy:N0} in a copy of the whole file";
            return $"; {compiled:N0} {(compiled == 1 ? "fix was" : "fixes were")} compiled, up to {mostAtOnce} at once{how}";
        }
    }

    /// <summary>Set for a check of the code alone, which compiles and runs nothing.</summary>
    private bool _codeOnly;

    /// <summary>How many functions the analyses took unchanged from the last check, and how many they looked at afresh.</summary>
    private int _reusedFunctions;
    private int _analysedFunctions;
    private LaunchPlan? _launch;

    /// <summary>The program's own files, in full: the lines of a crash's trace in them are the ones its path shows.</summary>
    private IReadOnlyList<string> _programFiles = [];
    private CancellationToken _cancellation;

    /// <summary>The inputs tried, one for each way through the program that what is typed decides, and what each printed.</summary>
    private IReadOnlyList<Analysis.Dynamic.InputTried> _tried = [];
    private IReadOnlyList<Analysis.Recognition.AlgorithmSeen> _recognised = [];

    /// <summary>The most complex functions of the file checked, in words, worked out from the same reading of the code.</summary>
    private IReadOnlyList<string> _complexity = [];

    /// <summary>How far following paths went in this check, kept for the report; null until the values are followed.</summary>
    private AnalysisReach? _reach;

    /// <summary>How the program's own files use each other, in words, read when its files are found.</summary>
    private IReadOnlyList<string> _fileMap = [];

    /// <summary>What came of running each failing input kept from an earlier check of the program again, in words.</summary>
    private IReadOnlyList<string> _ranAgain = [];
    private IReadOnlyList<string> _whatIf = [];

    /// <summary>What formal verification made of each property the code states.</summary>
    private IReadOnlyList<Analysis.Proofs.PropertyProof> _proofs = [];

    /// <summary>The calls this check made with values worked out to break the code, that failed: the fix engine makes them again with each fix.</summary>
    private IReadOnlyList<KeptFailure> _failedNow = [];

    /// <summary>The findings of a Java, Go or JavaScript program made certain by calling their function with the values that break it.</summary>
    private IReadOnlyList<Analysis.Checks.AnalysisFinding> _confirmedByRunning = [];

    /// <summary>Makes one of those calls again in a copy of its file with a fix's changes, with the tools the check found; null when there are none.</summary>
    private Func<Analysis.Checks.AnalysisFinding, IReadOnlyList<LocalFix>, CancellationToken, Task<Analysis.Dynamic.CalledAgain?>>? _callAgain;

    /// <summary>Whether the program built, once the syntax lane knows: true when it did, false when it did not or was not built.</summary>
    private Task<bool> _built = Task.FromResult(false);

    public CodeLanguage Language { get; init; } = CodeLanguage.Any;

    /// <summary>A file to write each stage's every start and end to as the check runs, for a trace viewer; none when null.</summary>
    public string? TraceFile { get; init; }

    /// <summary>Times the check's stages; started by the check, so nothing is timed before it is.</summary>
    private StageClock _stages = StageClock.None;

    /// <summary>Starts timing, once: a check that hands itself to the quick check is timed as one.</summary>
    private void StartTiming()
    {
        if (!ReferenceEquals(_stages, StageClock.None)) return;
        AxiomsTempFolders.ClearLeftBehindOnce();
        KeptOnDisk.ClearOutOfDateOnce();
        _stages = StageClock.Start(TraceFile);
    }

    /// <summary>Writes a moment the person caused - stopping the check - to the trace, when one is being written.</summary>
    public void MarkInTrace(string what) => _stages.Mark(what);

    /// <summary>
    /// How many times the check takes each of its costly steps - running failing inputs, and running, comparing and following
    /// fixes - each of which builds, runs or reads the program again: the standard limits unless a deep check is asked for.
    /// </summary>
    public CheckLimits Limits { get; init; } = CheckLimits.Standard;

    /// <summary>
    /// What a large file's checks may spend - how many run at once, how long each may take, the memory they may hold and
    /// the work following paths may do - as chosen in Settings; the defaults unless given.
    /// </summary>
    public Analysis.ResourceBudgets.LargeFileBudget LargeFiles { get; init; } = Analysis.ResourceBudgets.LargeFileBudget.Default;

    public ExpectedBehaviour? Expected { get; init; }

    /// <summary>Whether a program with a window runs until its window is closed, rather than for the time a run is given.</summary>
    public bool WindowsRunUntilClosed { get; init; }

    /// <summary>Notes said before the check started - what was done about the project's libraries - put first in the report.</summary>
    public IReadOnlyList<string> NotesFirst { get; init; } = [];

    /// <summary>
    /// Whether a check that runs nothing has the program's own language read it for what stops it starting, as bash -n does: for a
    /// folder's shell scripts, which are not run.
    /// </summary>
    public bool ReadByItsLanguage { get; init; }

    /// <summary>
    /// What earlier checks in this session found in each function, so a check after an edit analyses only what the edit
    /// could have changed. Null analyses everything every time.
    /// </summary>
    public AnalysisCache? Cache { get; init; }

    /// <summary>
    /// Axiom's earlier checks of the program, as the window keeps them, for its historical risk: how often they found
    /// problems, and which findings came back. Empty from the command line, which keeps none.
    /// </summary>
    public IReadOnlyList<CheckRecord> PastChecks { get; init; } = [];

    /// <summary>
    /// The failing inputs kept from earlier checks - the counterexample library - as the window keeps it while it keeps the
    /// history: each kept for the program is run again, each call this check sees fail as worked out is kept, and each that
    /// now runs to its end is no longer kept. Null runs and keeps none, as from the command line.
    /// </summary>
    public FailureLibrary? Failures { get; init; }

    /// <summary>
    /// How each fix rule's fixes did in earlier checks, as the window keeps it while it keeps the history: what this check's
    /// fixes come to is added to it. Null keeps no record, as from the command line.
    /// </summary>
    public PreciseFixes.Ranking.RuleHistory? FixRuleHistory { get; init; }

    /// <summary>Whether what this check's fixes came to is written into <see cref="FixRuleHistory"/>'s file, or kept for the session only.</summary>
    public bool SaveFixRuleHistory { get; init; }

    public event Action<IReadOnlyList<Finding>>? FindingsChanged;
    public event Action<CheckLane, string>? Progress;

    /// <summary>How far reading a file in parts has got, in numbers: lines taken in and lines analysed kept apart.</summary>
    public event Action<Analysis.Partitioning.ReadingProgress>? ReadingProgressed;

    /// <summary>How much of a step that can be counted is done: checks, functions, lines or changes finished, of how many.</summary>
    public event Action<CountedWork>? WorkCounted;
    public event Action<CheckLane, string>? LaneFinished;
    public event Action<CapturedLine>? LineCaptured;
    public event Action<string>? Log;

    public async Task<CheckReport> CheckAsync(LaunchPlan launch, CancellationToken cancellationToken = default)
    {
        if (!launch.Ok || launch.Spec is null) return new CheckReport([], [launch.Problem ?? "That program cannot be run."], "Not checked", "Not checked", null);
        StartTiming();

        // A program that cannot be run here is refused with why, even given the plan that only reads its code - but a SQL script for another
        // database has no compiler to install that would run it, so it is read, and why it was not run is said beside what that found.
        if (launch is { NotRunBecause: { } notRun, OnlyRead: false }) return new CheckReport([], [notRun], "Not checked", "Not checked", null);

        // A web page or a stylesheet has nothing to run: it is read as it was saved, as the quick check reads any program.
        if (launch.OnlyRead) return await CheckCodeAsync(launch, cancellationToken);

        // A Java file larger than Axiom reads whole is more than it can build as one program - a Python one still runs, beside its reading: it is read in parts, from its code.
        if (launch.ChosenFile is { } tooLargeToBuild && TooLargeToBuild(tooLargeToBuild))
        {
            Note($"{Path.GetFileName(tooLargeToBuild)} is {new FileInfo(tooLargeToBuild).Length / 1073741824.0:N1} GB, more than the " +
                 $"{SourceFile.LargestRead / 1048576} MB of code Axiom builds and runs as one program, so it was not built or run: it was read in parts, " +
                 "and checked from its code alone.");
            return await CheckCodeAsync(launch, cancellationToken);
        }

        using var programsJdk = UseTheProgramsJdk(launch);
        using var programsNode = UseTheProgramsNode(launch);
        var found = launch.ChosenFile is { } chosen ? ProgramFiles.Read(chosen) : null;
        var files = found?.Files ?? [];
        _fileMap = found is not null && launch.ChosenFile is { } mapped ? ProgramFiles.UsesSaid(ProgramFiles.Uses(found), mapped) : [];
        _programFiles = files;
        var builds = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _built = builds.Task;
        _launch = launch;
        _cancellation = cancellationToken;
        foreach (var note in NotesFirst) Note(note);
        NoteWhatANotebookIsCheckedAs();
        NoteFilesLeftOut(found, launch);

        var syntax = Task.Run(() => _stages.TimeAsync(CheckStages.BuildingAndRunning, () => SyntaxLaneAsync(launch, files, builds, cancellationToken)), CancellationToken.None);
        var logic = Task.Run(() => _stages.TimeAsync(CheckStages.ReadingTheCode, () => LogicLaneAsync(launch, files, builds.Task, cancellationToken)), CancellationToken.None);

        try
        {
            // A first choice of the fixes to try, from what the lane that finished first found, so they are tried beside the other.
            await Task.WhenAny(syntax, logic);
            ChooseFixSteps();
            await Task.WhenAll(syntax, logic);
        }
        finally
        {
            builds.TrySetResult(false);
            _valuesFollowed.TrySetResult();
        }

        var (syntaxSummary, run) = syntax.Result;
        KeepWhatRunningShowed(launch, syntaxSummary, run);

        // A deep check of a Python program that ran runs a copy of it once more, with each function's calls counted, while
        // the fixes below are still being tried: how much each function runs, for its criticality.
        var countingCalls = Limits.CountsCalls && run is not null && CallCounts.CanCount(launch)
            ? Task.Run(() => CallCounts.CountAsync(launch, cancellationToken), CancellationToken.None)
            : null;

        // These run in the background while the report fills in; the report waits for them so that what it finally says
        // about a fix is what was actually established, not what had been established so far.
        await FinishTryingFixesAsync();
        LinkWhatFixesRemove();
        using (_stages.Time(CheckStages.PreciseFixes)) await FindPreciseFixesAsync(files);
        LinkWhatCallsEachFinding();
        ConfirmCircularRequires(run);
        Progress?.Invoke(CheckLane.Logic, "Working out which findings matter most...");
        var measuring = _stages.Time(CheckStages.Measures);
        var changeHistory = await Analysis.Measures.FileChanges.ReadAsync(files, cancellationToken);
        var started = countingCalls is null ? null : await countingCalls;
        var runtimeNotMeasuredBecause =
            run is null ? Analysis.Measures.Criticality.ProgramNotRun
            : countingCalls is null ? CallCounts.WhyNotCounted(launch, Limits)
            : started is null ? CallCounts.RunNotFinished
            : null;
        var (criticality, criticalityOutOf, criticalityByFile, scored) =
            CriticalityNow(changeHistory, launch.ChosenFile, ran: run is not null, started, runtimeNotMeasuredBecause);
        var (priority, priorityOutOf, criticalityMap) = PriorityAndHeatMapNow(changeHistory, launch.ChosenFile, ran: run is not null, scored);
        measuring.Dispose();

        // Code that needs a later version of its language than the one it ran with: said once, so its errors are not read as mistakes.
        bool hadErrors;
        lock (_gate) hadErrors = _findings.Any(finding => finding.Severity == Severity.Error);
        if (hadErrors && launch.ChosenFile is { } checkedFile && ToolchainVersionErrors.NoteFor(checkedFile) is { } olderThanItsCodeNeeds) Note(olderThanItsCodeNeeds);

        lock (_gate)
        {
            var logicSummary = logic.Result;

            // What was found in the code is counted as it is reported: two findings of one mistake are one, and one in lines
            // FixFinder put in itself is none. What was said of the output stays said.
            if (logicSummary.EndsWith("in the code", StringComparison.Ordinal))
            {
                var fromCode = FoundInTheCode();
                var printedAsExpected = logicSummary.StartsWith("Printed what you expected", StringComparison.Ordinal);

                logicSummary = (printedAsExpected, fromCode) switch
                {
                    (true, 0) => "It printed what you expected",
                    (true, _) => $"Printed what you expected; {Count(fromCode, "possible mistake")} in the code",
                    (false, 0) => "No logic mistakes found in the code",
                    _ => $"{Count(fromCode, "possible mistake")} in the code",
                };
            }

            if (_reusedFunctions > 0)
                logicSummary += $" - {_reusedFunctions} of {_reusedFunctions + _analysedFunctions} functions unchanged since the last check";

            return new CheckReport(Sorted(_findings), [.. _notes], syntaxSummary, logicSummary, AsPrinted(run))
            {
                HistoricalRisk = HistoricalRiskNow(changeHistory, launch.ChosenFile, ran: run is not null),
                Tried = _tried, Recognised = _recognised, FileMap = _fileMap, RanAgain = _ranAgain, WhatIf = _whatIf, Proofs = _proofs, Complexity = _complexity, Coverage = CoverageNow(),
                ReliedOn = _reliedOn, OftenChanged = changeHistory?.Said ?? [], Criticality = criticality, CriticalityOutOf = criticalityOutOf,
                CriticalityByFile = criticalityByFile, CriticalityMap = criticalityMap, Suspicion = SuspicionNow(launch.ChosenFile),
                Escalation = EscalationNow(launch.ChosenFile), Priority = priority, PriorityOutOf = priorityOutOf, Size = SizeOf(files),
                Reach = _reach, Profile = _stages.Finish(),
            };
        }
    }

    /// <summary>The program's size: its files and lines as read, and its classes and functions when its code was read into them.</summary>
    private ProgramSize? SizeOf(IReadOnlyList<string> files)
    {
        lock (_gate) return ProgramSize.Of(files, _callGraph?.Program);
    }

    /// <summary>
    /// How many of the findings reported are mistakes in the code: those of a rule one of the code's own checks found, added by
    /// <see cref="AddFoundInTheCode"/> - so every logic check's are counted, a framework's added later too - and not what building,
    /// running or testing the program showed.
    /// </summary>
    private int FoundInTheCode() => _findings.Count(finding => _rulesFoundInTheCode.Contains(finding.RuleId));

    /// <summary>
    /// A line the program printed, as it is shown: for a notebook's code, with each place in the script its cells were run
    /// as put as a cell and a line, as Jupyter puts them in a traceback. What is read for errors is the line as printed.
    /// </summary>
    private CapturedLine AsPrinted(CapturedLine line) =>
        _launch?.ChosenFile is { } chosen && NotebookScript.Of(chosen) is { } notebook ? line with { Text = notebook.InCellTerms(line.Text) } : line;

    private SessionOutcome? AsPrinted(SessionOutcome? outcome) =>
        outcome?.Run is { } run && _launch?.ChosenFile is { } chosen && NotebookScript.Of(chosen) is not null
            ? outcome with { Run = run with { Lines = [.. run.Lines.Select(AsPrinted)] } }
            : outcome;

    private async Task<(string Summary, SessionOutcome? Run)> SyntaxLaneAsync(
        LaunchPlan launch, IReadOnlyList<string> files, TaskCompletionSource<bool> builds, CancellationToken cancellationToken)
    {
        try
        {
            var chosen = launch.ChosenFile ?? launch.Spec!.ExecutablePath;

            Progress?.Invoke(CheckLane.Syntax, launch.NeedsCompiling ? "Compiling..." : "Reading the code...");

            var report = files.Count > 0
                ? await CompilerDiagnostics.CollectAsync(launch, files, Language, LineCaptured, Log, cancellationToken)
                : CompilerReport.NotChecked();

            if (report.Problem is { } problem) Note(problem);

            var root = launch.SourceFolder ?? Path.GetDirectoryName(chosen);

            // What javac says of FixFinder's own JUnit launcher is FixFinder's to answer for, never a mistake in the code.
            var fromLauncher = report.Errors.Concat(report.Warnings).Where(FromTestLauncher).ToList();
            if (fromLauncher.Count > 0)
                Note($"Axiom's launcher for JUnit could not be built with the JUnit here, so the tests were not run: {fromLauncher[0].Summary}.");

            // Errors that only say a library is not here are said once, as that, rather than as mistakes in the code.
            var sorted = LibraryErrors.Sort(report.Errors.Where(error => !FromTestLauncher(error)).ToList(), chosen);
            if (sorted.Note is { } missingLibrary) Note(missingLibrary);
            var codeErrors = sorted.CodeErrors;

            // Code newer than the Java it is built for: which Java it needs, and whether a JDK of it is on this computer.
            if (JavaVersionErrors.NoteFor(codeErrors, chosen) is { } needsALaterJava) Note(needsALaterJava);

            // A module that asks for a later Go than any here, or code newer than its go line: which Go, and what to change.
            if (GoVersionErrors.NoteFor(codeErrors, report.Output, chosen) is { } needsALaterGo) Note(needsALaterGo);

            // Code newer than the C# its project is built as, or a project or global.json asking for an SDK that is not here.
            if (CSharpVersionErrors.NoteFor(report.Errors, report.Output, chosen) is { } needsALaterCSharp) Note(needsALaterCSharp);

            if (report.Errors.Count > 0)
            {
                builds.TrySetResult(false);
                if (codeErrors.Count > 0) Progress?.Invoke(CheckLane.Syntax, $"Found {Count(codeErrors.Count, "error")} - working out fixes...");

                await ForEachAsync(codeErrors.Take(MostErrorsFixed), async error =>
                {
                    var fix = await FixAsync(error, report.Errors, report.Output, root, fromBuild: true, cancellationToken);
                    Add(FindingFactory.FromError(error, FindingKind.Syntax, Severity.Error, Confidence.Certain, chosen, fix));
                }, cancellationToken);

                foreach (var error in codeErrors.Skip(MostErrorsFixed))
                    Add(FindingFactory.FromError(error, FindingKind.Syntax, Severity.Error, Confidence.Certain, chosen));
            }

            await ForEachAsync(report.Warnings.Where(warning => !FromTestLauncher(warning)).Take(MostWarningsFixed), async warning =>
            {
                var fix = await FixAsync(warning, [], report.Output, root, fromBuild: false, cancellationToken);
                Add(FindingFactory.FromWarning(warning, WarningRatings.For(warning), chosen, fix));
            }, cancellationToken);

            if (report.Errors.Count > 0 || report.Build is { Outcome: not RunOutcome.ExitedClean } || report.Failed && report.Checked)
            {
                builds.TrySetResult(false);

                return (codeErrors.Count > 0 ? $"{Count(codeErrors.Count, "error")} {(codeErrors.Count == 1 ? "stops" : "stop")} it building"
                    : sorted.FromLibraries > 0 ? sorted.NotBuilt ?? "It needs a library that is not on this computer, so it was not built"
                    : "It did not build", null);
            }

            builds.TrySetResult(true);

            // Building it may have shown it has to be run otherwise - a Scala program found to be Scala 2 code runs as Scala 2.
            if (report.Relaunch is { } relaunch) _launch = launch = relaunch;

            var outcome = await RunAsync(launch, report, cancellationToken);
            return (Summarise(outcome, report, chosen), outcome);
        }
        catch (OperationCanceledException)
        {
            builds.TrySetResult(false);
            throw;
        }
        finally
        {
            LaneFinished?.Invoke(CheckLane.Syntax, "done");
        }
    }

    private async Task<SessionOutcome> RunAsync(LaunchPlan launch, CompilerReport report, CancellationToken cancellationToken)
    {
        var (spec, windowNote) = RunFor(launch, WindowsRunUntilClosed);
        var shown = Path.GetFileName(launch.ShownFile ?? launch.ChosenFile ?? spec.ExecutablePath);

        // The session says it is running the program by what it starts - python.exe, java.exe - so its words are said by the
        // program's own name instead, and for a program with a window, that the run waits for its window to be closed.
        var running = windowNote is null ? $"Running {shown}..." : $"Running {shown} until you close its window...";
        var sessionSaysRunning = $"Running {Path.GetFileName(spec.ExecutablePath)}...";

        if (windowNote is not null) Note(windowNote);
        Progress?.Invoke(CheckLane.Syntax, running);

        var session = new FixFinderSession(http, sources) { Language = Language, SearchOnline = false, CheckLogic = false };

        void Relay(string message) => Log?.Invoke(message);
        void Forward(CapturedLine line) => LineCaptured?.Invoke(AsPrinted(line));
        void Status(string message) => Progress?.Invoke(CheckLane.Syntax, message == sessionSaysRunning ? running : message);

        session.Log += Relay;
        session.LineCaptured += Forward;
        session.Progress += Status;

        try
        {
            var outcome = report.Build is { } build
                ? await session.RunAsync(spec, null, cancellationToken, launch.SourceFolder, build.Lines, session.SanitizerFor(launch), session.CrashReportFor(launch))
                : await session.RunAsync(launch with { Spec = spec }, null, cancellationToken);

            outcome = AsBashLeftIt(outcome, launch);
            foreach (var line in outcome.Run?.Lines.Where(line => line.IsError && line.Text.StartsWith(Sql.SqlRun.NotRun, StringComparison.Ordinal)) ?? []) Note(line.Text);
            if (outcome.Error is { LanguageId: Parsing.Parsers.SqlErrorParser.Id }) await RecordRefusedStatementsAsync(outcome, launch, cancellationToken);
            else RecordRun(outcome, launch);
            RecordTests(outcome, launch);
            await RecordWarningsPrintedAsync(outcome, launch, cancellationToken);
            RecordDoctestFailuresPrinted(outcome, launch);
            await RepairTestsAsync(outcome, launch, cancellationToken);
            await MeasureTestsAsync(outcome, launch, cancellationToken);
            await RepairAssertAsync(outcome, launch, cancellationToken);
            await TraceMissingValueAsync(outcome, launch, cancellationToken);
            lock (_gate)
            {
                _runningInCopies.Add(Task.Run(() => ExplainWhyTheLineRanAsync(outcome, launch, cancellationToken), CancellationToken.None));
                if (windowNote is null) _runningInCopies.Add(Task.Run(() => AskWhatIfAsync(outcome, launch, cancellationToken), CancellationToken.None));
            }

            return outcome;
        }
        finally
        {
            session.Log -= Relay;
            session.LineCaptured -= Forward;
            session.Progress -= Status;
        }
    }

    /// <summary>How many of the changes a program's tests missed are each a finding of their own; the rest are counted in the note.</summary>
    private const int MostMissedChangesReported = 5;

    /// <summary>
    /// When a file of tests ran and every test passed: how well they check the code they call, measured by small changes
    /// made to it one at a time in a copy. A note says how many they caught, and each change they missed is a suggestion on
    /// the line it was made to.
    /// </summary>
    private async Task MeasureTestsAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is not { } run || launch.ChosenFile is not { } chosen || launch.Spec is not { } spec || run.Outcome == RunOutcome.TimedOut) return;

        var lines = run.Lines.Select(line => line.Text).ToList();
        var results = TestReport.ResultsIn(lines);
        if (results.Count == 0 || results.Any(result => result.Status is not ("SUCCESSFUL" or "SKIPPED"))) return;

        var measuring = new TestRepair();
        measuring.Log += message => Log?.Invoke(message);
        measuring.Progress += message => Progress?.Invoke(CheckLane.Syntax, message);

        TestStrengthResult? measured;
        try
        {
            measured = await measuring.WeakSpotsAsync(chosen, results, TestReport.TestsFound(lines), run.Duration, spec.Timeout, cancellationToken);
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Measuring the tests stopped early: {ex.Message}");
            return;
        }

        if (measured is not { Tried: > 0 }) return;
        foreach (var note in measured.Notes) Note(note);

        var names = string.Join(" and ", measured.CodeUnderTest.Select(Path.GetFileName));
        var judged = measured.Caught + measured.Missed.Count;
        Note($"The tests were measured with {Count(measured.Tried, "small change")} to {names}, each made on its own in a copy, of the kinds a mistake " +
             $"makes: they caught {measured.Caught} of the {judged} that ran" +
             (measured.NotJudged > 0 ? $", and {Count(measured.NotJudged, "change")} did not build or did not finish, which shows nothing either way" : "") +
             (measured.Missed.Count > MostMissedChangesReported ? $". The first {MostMissedChangesReported} they missed are listed." : "."));

        foreach (var missed in measured.Missed.Take(MostMissedChangesReported)) Add(FindingFactory.FromMissedChange(missed, measured.Tests));
    }

    /// <summary>
    /// When a file of tests ran and some failed: the change to the code they call that makes every one of them pass, found
    /// by trying small changes and running the tests with each - put on the first failed test's finding, with what running
    /// the tests showed. When none is found, a note says what was tried.
    /// </summary>
    private async Task RepairTestsAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is not { } run || launch.ChosenFile is not { } chosen || launch.Spec is not { } spec) return;

        var lines = run.Lines.Select(line => line.Text).ToList();
        var results = TestReport.ResultsIn(lines);
        var found = TestReport.TestsFound(lines);
        var stoppedForTime = run.Outcome == RunOutcome.TimedOut && (results.Count > 0 || found > 0);
        if (!results.Any(result => result.Status == "FAILED") && !stoppedForTime) return;

        var repair = new TestRepair();
        repair.Log += message => Log?.Invoke(message);
        repair.Progress += message => Progress?.Invoke(CheckLane.Syntax, message);

        TestRepairResult? result;
        try
        {
            result = await repair.RunAsync(chosen, results, found, stoppedForTime, run.Duration, spec.Timeout, cancellationToken);
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Looking for the change that makes the tests pass stopped early: {ex.Message}");
            return;
        }

        if (result is null) return;
        foreach (var note in result.Notes) Note(note);
        if (result.Fix is not { } fix) return;

        var checkedBy = TestRepair.Describe(result, chosen);
        var verified = (result.Compiled ? Verification.NotTested.With(VerificationStage.Compiled, StageResult.Passed, "The tests and the code they call were built with the change.") : Verification.NotTested)
            .With(VerificationStage.Ran, StageResult.Passed, checkedBy);
        var source = SourceFile.Read(fix.File);

        IReadOnlyList<Finding> snapshot;

        lock (_gate)
        {
            // On the first test that failed - or, when none got as far as failing, on the run that never finished.
            var index = _findings.FindIndex(finding => finding.RuleId == "test-failed");
            if (index < 0) index = _findings.FindIndex(finding => finding.RuleId == "timed-out");
            if (index < 0) return;

            // The one change makes every test pass, so each other failed test says so, rather than seeming to have no fix.
            var fixedFirst = Regex.Match(_findings[index].Title, @"^Test (?<name>\S+)") is { Success: true } named ? $"the test {named.Groups["name"].Value}" : "the first test that failed";
            for (var other = index + 1; other < _findings.Count; other++)
            {
                if (_findings[other].RuleId != "test-failed") continue;
                _findings[other] = _findings[other] with
                {
                    SuggestedFix = $"{_findings[other].SuggestedFix} The change Axiom found for {fixedFirst} makes this test pass too.",
                };
            }

            _findings[index] = _findings[index] with
            {
                SuggestedFix = $"{fix.Title.TrimEnd('.')}. {fix.Explanation}",
                CorrectedExample = CorrectedCode.From(fix, source),
                ExampleIsFromYourCode = true,
                FixCheckedBy = checkedBy,
                Fix = fix,
                Change = CodeChange.From(fix, source),
                CameFrom = FixOrigin.OwnRule(fix.RuleId),
                Verified = verified,
            };

            snapshot = Sorted(_findings);
        }

        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// When the program stopped at an assert of its own - Java's, run with -ea, a Python program's that does other work too,
    /// node:assert's - the change that lets it run past it, put on the finding for where it stopped. Not for a run of tests,
    /// whose own search looks, nor when the output it should print was given, which the search against it uses instead.
    /// </summary>
    private async Task RepairAssertAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is not { } run || outcome.Error is not { } error || launch.ChosenFile is not { } chosen || launch.Spec is not { } spec) return;
        if (Expected is { IsEmpty: false } || TestReport.ResultsIn(run.Lines.Select(line => line.Text)).Count > 0) return;
        if (error.ShortExceptionType != "AssertionError" && error.ExceptionType?.EndsWith("AssertionError", StringComparison.Ordinal) != true &&
            error.ExceptionType != Parsing.Parsers.CAssertParser.AssertionFailed) return;
        if (LocalFixContext.OwnFrame(error) is not { Line: { } assertLine } frame ||
            !string.Equals(Path.GetFileName(frame.File), Path.GetFileName(chosen), StringComparison.OrdinalIgnoreCase)) return;

        var repair = new AssertRepair();
        repair.Log += message => Log?.Invoke(message);
        repair.Progress += message => Progress?.Invoke(CheckLane.Syntax, message);

        AssertRepairResult? result;
        try
        {
            result = await repair.RunAsync(chosen, spec, assertLine, run.Duration, cancellationToken);
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Looking for the change that lets the assert hold stopped early: {ex.Message}");
            return;
        }

        if (result is null) return;
        foreach (var note in result.Notes) Note(note);
        if (result.Fix is not { } fix) return;

        var checkedBy = AssertRepair.Describe(result, chosen);
        var verified = (result.Compiled ? Verification.NotTested.With(VerificationStage.Compiled, StageResult.Passed, "The program was built with the change.") : Verification.NotTested)
            .With(VerificationStage.Ran, StageResult.Passed, checkedBy);
        var source = SourceFile.Read(fix.File);

        IReadOnlyList<Finding> snapshot;

        lock (_gate)
        {
            var index = _findings.FindIndex(finding => finding.Kind == FindingKind.Runtime && finding.Line == assertLine &&
                                                       string.Equals(Path.GetFileName(finding.File), Path.GetFileName(chosen), StringComparison.OrdinalIgnoreCase));
            if (index < 0) return;

            _findings[index] = _findings[index] with
            {
                SuggestedFix = $"{fix.Title.TrimEnd('.')}. {fix.Explanation}",
                CorrectedExample = CorrectedCode.From(fix, source),
                ExampleIsFromYourCode = true,
                FixCheckedBy = checkedBy,
                Fix = fix,
                Change = CodeChange.From(fix, source),
                CameFrom = FixOrigin.OwnRule(fix.RuleId),
                Verified = verified,
            };

            snapshot = Sorted(_findings);
        }

        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>The ids of the parsers whose crashes have a follower in <see cref="TraceMissingValueAsync"/>, one for each.</summary>
    private static readonly IReadOnlySet<string> MissingValueFollowedFor = new HashSet<string>(StringComparer.Ordinal)
    {
        "python", "java", "scala", "node", "csharp", "go", "gcc", "php", "dart", "lua", "ruby", "elixir", "fsharp", "erlang", "ocaml",
        "perl", "rust", "powershell", "kotlin",
    };

    /// <summary>
    /// Whether a crash read by this parser, at a line of this file, has its missing value followed back to where it came from: a
    /// parser with a follower, and gcc's only for a C file, as its follower reads C alone.
    /// </summary>
    public static bool FollowsMissingValueIn(string languageId, string file) =>
        MissingValueFollowedFor.Contains(languageId) &&
        (languageId != "gcc" || Analysis.Dynamic.CNullOrigin.Follows(file));

    /// <summary>
    /// When a program stopped on a missing value - Python's None, Java's and C#'s null, JavaScript's undefined - where it came from, from
    /// a second run that records it: the line that gave it, and why a method or function of the program gave it back. Put first
    /// in the finding for where it stopped, ahead of what the error means in general. Where the finding has no fix of its own,
    /// the line it stopped on is made to run only when the value is there, kept only when a copy with that change runs without
    /// the error. For a Python program that stopped on any error, what each variable held, line by line, goes on the finding too.
    /// </summary>
    private async Task TraceMissingValueAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is not { } run || outcome.Error is not { } error || launch.ChosenFile is not { } chosen || launch.Spec is not { } spec) return;

        // Kotlin's !! stops the program without a message, and what was null is read from the line instead.
        if ((error.Message ?? (error.LanguageId == "kotlin" ? "" : null)) is not { } message) return;
        if (NotebookScript.Of(chosen) is not null || TestReport.ResultsIn(run.Lines.Select(line => line.Text)).Count > 0) return;
        if (LocalFixContext.OwnFrame(error) is not { Line: { } crashLine } frame) return;
        if (!FollowsMissingValueIn(error.LanguageId, frame.File ?? chosen)) return;

        Followed? followed;

        try
        {
            followed = error.LanguageId switch
            {
                "python" => await FollowNoneAsync(launch, run, error, frame, chosen, message, crashLine, cancellationToken),
                "java" => await FollowNullAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "scala" => await FollowScalaNullAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "kotlin" => await FollowKotlinNullAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "node" => await FollowUndefinedAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "csharp" => await FollowCSharpNullAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "go" => await FollowGoNilAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "gcc" => await FollowCNullAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "php" => await FollowPhpNullAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "dart" => await FollowDartNullAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "lua" => await FollowLuaNilAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "ruby" => await FollowRubyNilAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "elixir" => await FollowElixirNilAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "fsharp" => await FollowFSharpNoneAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "erlang" => await FollowErlangUndefinedAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "ocaml" => await FollowOCamlNoneAsync(error, frame, chosen, spec.StandardInput, crashLine, cancellationToken),
                "perl" => await FollowPerlUndefAsync(frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "rust" => await FollowRustNoneAsync(frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                "powershell" => await FollowPowerShellNullAsync(error, frame, chosen, spec.StandardInput, message, crashLine, cancellationToken),
                _ => null,
            };
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Following the missing value back to where it came from stopped early: {ex.Message}");
            return;
        }

        if (followed is not var (cause, source, guard, timeline) || cause is null && timeline.Count == 0) return;
        var branches = followed.Branches;

        Finding? stopped;
        lock (_gate) stopped = StoppedAt(crashLine, source.Path);

        // Kept only when a copy with the check in it ran without the error: a check that moves the crash somewhere else is no fix.
        // With no finding on that line yet there is no run of the program to carry on from, so none is tried.
        Verification? guardRanClean = null;
        if (stopped is not null && cause is not null && stopped.Fix is null && guard is not null)
        {
            var verified = await FixRun.CheckAsync(Verification.NotTested, source, guard, error, Expected, cancellationToken, chosen, spec.StandardInput, stopped.CarriedOn);
            if (verified.ResultOf(VerificationStage.Ran) == StageResult.Passed) guardRanClean = verified;
        }

        Finding Traced(Finding finding)
        {
            var traced = (cause is null ? finding : WithRootCause(finding, cause)) with { Timeline = timeline, Branches = branches };
            if (guardRanClean is null || traced.Fix is not null) return traced;

            return traced with
            {
                SuggestedFix = $"{guard!.Title}. {guard.Explanation}",
                CorrectedExample = CorrectedCode.From(guard, source),
                ExampleIsFromYourCode = true,
                FixCheckedBy = guardRanClean.Summary,
                Fix = guard,
                Change = CodeChange.From(guard, source),
                CameFrom = FixOrigin.OwnRule(guard.RuleId),
                Verified = guardRanClean,
            };
        }

        IReadOnlyList<Finding> snapshot;
        lock (_gate)
        {
            // Found again: an analysis may have found the same mistake while the second run went on, and been joined with it.
            if (StoppedAt(crashLine, source.Path) is not { } now)
            {
                _rootCauseAwaited = new AwaitedRootCause(crashLine, source.Path, Traced);
                return;
            }

            _findings[_findings.IndexOf(now)] = Traced(now);
            snapshot = Sorted(_findings);
        }

        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// Where a missing value came from, kept until a finding arrives on the line the program stopped on, in the file it stopped
    /// in, to be said on - one that holds the run's error, or that is about the run, as <see cref="StoppedAmong"/> finds.
    /// </summary>
    /// <param name="SayOn">Puts where the value came from, what each variable held and the decisions around the line on a finding.</param>
    internal sealed record AwaitedRootCause(int CrashLine, string File, Func<Finding, Finding> SayOn)
    {
        public bool IsFor(Finding finding) => IsWhereItStopped(finding, CrashLine, File);
    }

    /// <summary>
    /// A finding said by where its missing value came from: titled by the variable, the line it stopped on and the line it was
    /// made missing on, with how it got there first in what was found and why, and what to do when it has no change of its own.
    /// </summary>
    internal static Finding WithRootCause(Finding finding, RootCause cause) => finding with
    {
        Title = $"{cause.Name} is {cause.Value} on line {cause.CrashLine}" +
                (cause.IntroducedLine != cause.CrashLine ? $" - it was made {cause.Value} on line {cause.IntroducedLine}" : ""),
        Found = cause.Cause,
        Explanation = string.IsNullOrWhiteSpace(finding.Explanation) ? cause.Cause
            : finding.Explanation.StartsWith(cause.Cause, StringComparison.Ordinal) ? finding.Explanation
            : $"{cause.Cause} {finding.Explanation}",
        SuggestedFix = finding.Fix is null ? cause.WhatToDo : finding.SuggestedFix,
        RootCause = cause,
    };

    /// <summary>
    /// Why the line a Java, Scala, JavaScript, TypeScript, C#, Go, Rust, PHP, Dart, Lua, Ruby, Elixir, Perl or C program stopped on ran, or
    /// the line a PowerShell script printed its error on: the ifs, else ifs, elses and whiles around it and what their
    /// conditions read, from a copy of the program that prints them, put on the finding for that line. A Python program's
    /// come from the run that records its variables.
    /// </summary>
    private async Task ExplainWhyTheLineRanAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is null || outcome.Error is not { } error || launch.ChosenFile is not { } chosen || launch.Spec is not { } spec) return;
        if (NotebookScript.Of(chosen) is not null || LocalFixEngine.IsCompileError(error) || LocalFixEngine.IsSyntaxPhase(error)) return;
        if (LocalFixContext.OwnFrame(error) is not { Line: { } crashLine, File: { } named }) return;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return;
        if (Analysis.Dynamic.BraceBranches.DialectFor(file) is not { } dialect || SourceFile.Read(file) is not { } source) return;

        Finding? stopped;
        lock (_gate) stopped = StoppedAt(crashLine, file);
        if (stopped is null || stopped.Branches.Count > 0) return;

        // A C copy is built with Axiom's crash report, which words a crash as Windows does, not as AddressSanitizer did when it
        // found the program's: the same crash is the same exception, through NULL or not.
        bool StoppedTheSameWay(ParsedError copy) =>
            copy.LanguageId == error.LanguageId && dialect.SameKind(copy, error) &&
            (dialect.BuildsTheCopyWithACrashReport
                ? Analysis.Dynamic.CNullOrigin.ReadsThroughNull(copy) == Analysis.Dynamic.CNullOrigin.ReadsThroughNull(error)
                : copy.Message == error.Message);

        IReadOnlyList<BranchTaken>? branches;
        try
        {
            branches = await Analysis.Dynamic.BraceBranches.TraceAsync(dialect, chosen, source, spec.StandardInput, crashLine,
                StoppedTheSameWay, cancellationToken);
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Finding out why the line it stopped on ran stopped early: {ex.Message}");
            return;
        }

        if (branches is not { Count: > 0 }) return;

        IReadOnlyList<Finding> snapshot;
        lock (_gate)
        {
            // Found again: the finding may have been traced, or joined with another, while the copy ran.
            if (StoppedAt(crashLine, file) is not { Branches.Count: 0 } now) return;
            _findings[_findings.IndexOf(now)] = now with { Branches = branches };
            snapshot = Sorted(_findings);
        }

        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// What a program in a language other than Python does when a function of its own that can give back nothing - null,
    /// undefined, nil, None - does so: asked of one that ran to its end without an error, on its own and with no arguments. A
    /// Python program is asked while the values are followed through its code, which its interpreter is found for.
    /// </summary>
    private async Task AskWhatIfAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is not { Outcome: RunOutcome.ExitedClean, Error: null } run || outcome.Error is not null) return;
        if (launch.ChosenFile is not { } chosen || launch.Spec is not { ProgramArguments.Length: 0 } spec || !Analysis.Dynamic.WhatIfMissing.CanAsk(chosen)) return;
        if (NotebookScript.Of(chosen) is not null || RunsUntilStoppedOf(chosen) is not null || TestReport.ResultsIn(run.Lines.Select(line => line.Text)).Count > 0) return;

        try
        {
            var said = await Analysis.Dynamic.WhatIfMissing.TryAsync(chosen, spec.StandardInput, cancellationToken);
            lock (_gate) _whatIf = said;
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Running the program with nothing in place of what its functions gave back stopped early: {ex.Message}");
        }
    }

    /// <summary>
    /// The finding the run that stopped on that line of that file made, before another the run confirmed on the same line - or
    /// the analysis's finding it was joined with, which holds the run's error as its own: an analysis that finds the same
    /// mistake can finish before or after the run, and either way the error is on the one finding kept.
    /// </summary>
    private Finding? StoppedAt(int crashLine, string file) => StoppedAmong(_findings, crashLine, file);

    /// <inheritdoc cref="StoppedAt"/>
    internal static Finding? StoppedAmong(IEnumerable<Finding> findings, int crashLine, string file) =>
        findings
            .Where(finding => IsWhereItStopped(finding, crashLine, file))
            .OrderBy(finding => finding.Error is null)
            .FirstOrDefault();

    /// <summary>Whether a finding is about the run that stopped on that line of that file, or holds its error.</summary>
    internal static bool IsWhereItStopped(Finding finding, int crashLine, string file) =>
        (finding.Kind == FindingKind.Runtime || finding.Error is not null) && finding.Line == crashLine &&
        string.Equals(Path.GetFileName(finding.File), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What each variable of a Python program held where it stopped, from a second run - and, when it stopped on None, where
    /// the None came from and the change that skips it on the line it stopped on.
    /// </summary>
    private static async Task<Followed?> FollowNoneAsync(LaunchPlan launch, TargetRunResult run,
        ParsedError error, ErrorFrame frame, string chosen, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (error.ShortExceptionType is not { } type || LocalFixEngine.IsSyntaxPhase(error)) return null;
        if (!string.Equals(Path.GetFullPath(frame.File ?? ""), Path.GetFullPath(chosen), StringComparison.OrdinalIgnoreCase)) return null;
        if (PythonInterpreter(launch) is not { } python || SourceFile.Read(chosen) is not { } source) return null;

        // As long again as the run that failed took, and then some: the second run records every line, which is slower.
        var timeout = TimeSpan.FromSeconds(Math.Clamp(run.Duration.TotalSeconds * 4 + 10, 10, 60));
        var traced = await Analysis.Dynamic.PythonNoneOrigin.TraceAsync(python, chosen, launch.Spec?.StandardInput ?? "", type, message, crashLine,
            frame.Symbol ?? "<module>", timeout, cancellationToken);
        if (traced is null) return null;

        var guard = traced.Cause is { } cause && Analysis.Dynamic.PythonNoneOrigin.DoingWith(message, cause.Name) is { } doing
            ? Analysis.Dynamic.PythonNoneOrigin.GuardFor(cause, source, doing)
            : null;
        return new Followed(traced.Cause, source, guard, traced.Timeline) { Branches = traced.Branches };
    }

    /// <summary>
    /// Where a Java program's null came from, and the change that skips it on the line it stopped on. Java's trace names the
    /// file by its name alone, so the program's own file of that name is the one it stopped in.
    /// </summary>
    private static async Task<Followed?> FollowNullAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed,
        string message, int crashLine, CancellationToken cancellationToken)
    {
        if (error.ShortExceptionType != "NullPointerException" || JvmFileStoppedIn(error, frame, chosen) is not var (file, source, calledFrom)) return null;
        if (await Analysis.Dynamic.JavaNullOrigin.TraceAsync(chosen, file, typed, message, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        var doing = string.Format(Analysis.Dynamic.JavaNullOrigin.DoingIn(message), cause.Name);
        return new Followed(cause, source, Analysis.Dynamic.JavaNullOrigin.GuardFor(cause, source, doing), traced.Timeline);
    }

    /// <summary>
    /// Where a Scala program's null came from, and the change that skips it on the line it stopped on. Scala runs on the JVM,
    /// so its trace and message are Java's.
    /// </summary>
    private static async Task<Followed?> FollowScalaNullAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed,
        string message, int crashLine, CancellationToken cancellationToken)
    {
        if (error.ShortExceptionType != "NullPointerException" || JvmFileStoppedIn(error, frame, chosen) is not var (file, source, calledFrom)) return null;
        if (await Analysis.Dynamic.ScalaNullOrigin.TraceAsync(chosen, file, typed, message, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        var doing = string.Format(Analysis.Dynamic.JavaNullOrigin.DoingIn(message), cause.Name);
        return new Followed(cause, source, Analysis.Dynamic.ScalaNullOrigin.GuardFor(cause, source, doing), traced.Timeline);
    }

    /// <summary>Where a Kotlin program's null came from, and the change that skips it on the line it stopped on. What was null is the one thing the line puts !! after.</summary>
    private static async Task<Followed?> FollowKotlinNullAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed, int crashLine, CancellationToken cancellationToken)
    {
        if (error.ShortExceptionType != "NullPointerException" || JvmFileStoppedIn(error, frame, chosen) is not var (file, source, calledFrom)) return null;
        if (await Analysis.Dynamic.KotlinNullOrigin.TraceAsync(chosen, file, typed, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        var doing = string.Format(Analysis.Dynamic.KotlinNullOrigin.Doing, cause.Name);
        return new Followed(cause, source, Analysis.Dynamic.KotlinNullOrigin.GuardFor(cause, source, doing), traced.Timeline);
    }

    /// <summary>
    /// The program's own file a JVM program stopped in - its trace names a file by its name alone, so the program's one file
    /// of that name - and the line of that file the method it stopped in was called from, when the call was made there: what
    /// gave a parameter its null. Null when no one file of the program has that name.
    /// </summary>
    private static (string File, SourceFile Source, int? CalledFrom)? JvmFileStoppedIn(ParsedError error, ErrorFrame frame, string chosen)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } line, File: { } callerFile } && string.Equals(Path.GetFileName(callerFile), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? line
            : (int?)null;
        return (file, source, calledFrom);
    }

    /// <summary>
    /// Where a C# program's null came from, and the change that skips it on the line it stopped on. .NET's message names nothing,
    /// so what was null is the one variable the line reads from that the program sets, or is given.
    /// </summary>
    private static async Task<Followed?> FollowCSharpNullAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, int crashLine, CancellationToken cancellationToken)
    {
        if (error.ShortExceptionType != "NullReferenceException" || frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFullPath(file), Path.GetFullPath(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || Analysis.Dynamic.CSharpNullOrigin.Read(source, crashLine) is not var (_, doing)) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFullPath(callerFile), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.CSharpNullOrigin.TraceAsync(chosen, file, typed, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.CSharpNullOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a Go program's nil came from, and the change that skips it on the line it stopped on. Go's panic names nothing,
    /// so what was nil is the one variable the line reads a field through, or calls a method on, that the program sets or is given.
    /// </summary>
    private static async Task<Followed?> FollowGoNilAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, int crashLine, CancellationToken cancellationToken)
    {
        if (error.Message != Analysis.Dynamic.GoNilOrigin.Message || frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFullPath(file), Path.GetFullPath(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || Analysis.Dynamic.GoNilOrigin.Read(source, crashLine) is not var (_, doing)) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFullPath(callerFile), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.GoNilOrigin.TraceAsync(chosen, file, typed, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.GoNilOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a C or C++ program's NULL came from, and the change that skips it on the line it stopped on - for a crash on an
    /// address in the first page of memory, which AddressSanitizer or Axiom's crash report names, in a C or C++ file of the
    /// program. What was NULL is the one pointer the line reads through that the program sets or is given.
    /// </summary>
    private static async Task<Followed?> FollowCNullAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, int crashLine, CancellationToken cancellationToken)
    {
        if (!Analysis.Dynamic.CNullOrigin.ReadsThroughNull(error) || frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFullPath(file), Path.GetFullPath(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (!Analysis.Dynamic.CNullOrigin.Follows(file)) return null;
        if (SourceFile.Read(file) is not { } source || Analysis.Dynamic.CNullOrigin.Read(source, crashLine) is not var (_, doing)) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFullPath(callerFile), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.CNullOrigin.TraceAsync(chosen, file, typed, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.CNullOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a Rust program's None came from, and the change that skips it on the line it stopped on. Rust's panic gives the
    /// column of the unwrap, so what held None is the name - or the call - just before it.
    /// </summary>
    private static async Task<Followed?> FollowRustNoneAsync(ErrorFrame frame,
        string chosen, string? typed, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (message != Analysis.Dynamic.RustNoneOrigin.Message || frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.RustNoneOrigin.Read(line, frame.Column) is not var (doing, _, _)) return null;

        if (await Analysis.Dynamic.RustNoneOrigin.TraceAsync(chosen, file, typed, crashLine, frame.Column, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.RustNoneOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a Perl program's undef came from, and the change that skips it on the line it stopped on. Perl's message names the
    /// method called on undef, so what held it is the variable the line calls it on; its die gives no calls to follow back.
    /// </summary>
    private static async Task<Followed?> FollowPerlUndefAsync(ErrorFrame frame,
        string chosen, string? typed, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.PerlUndefOrigin.Read(message, CodeText.Mask(line, Syntax.Perl)) is not var (doing, _, _)) return null;

        if (await Analysis.Dynamic.PerlUndefOrigin.TraceAsync(chosen, file, typed, message, crashLine, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.PerlUndefOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where an Elixir program's nil came from, and the change that skips it on the line it stopped on. Elixir's error says
    /// what was done with nil - a map read, a sum, an argument - so what held it is the one name on the line that fits.
    /// </summary>
    private static async Task<Followed?> FollowElixirNilAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed, int crashLine,
        CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.ElixirNilOrigin.Read(error.ExceptionType, error.Message, error.RawText, line) is not var (doing, _, _)) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFileName(callerFile), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.ElixirNilOrigin.TraceAsync(chosen, file, typed, error, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.ElixirNilOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where an F# script's None came from. F# says only that Option.get was given None, or that .Value was read from null, so
    /// what held it is the one name on the line Option.get or .Value is used on - or the one call of the script's own whose
    /// result Option.get is given. No change is worked out: the line that stopped is most often a let, whose name the lines
    /// after it need.
    /// </summary>
    private static async Task<Followed?> FollowFSharpNoneAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed, int crashLine,
        CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFileName(callerFile), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.FSharpNoneOrigin.TraceAsync(chosen, file, typed, error, crashLine, calledFrom, cancellationToken) is not { Cause: { } cause } traced) return null;
        return new Followed(cause, source, null, traced.Timeline);
    }

    /// <summary>
    /// Where an OCaml program's None given to Option.get came from: what held it is the one name on the line Option.get is
    /// given - or the one call of the program's own whose result it is given. No change is worked out: the line that stopped is
    /// most often a let, whose name the lines after it need.
    /// </summary>
    private static async Task<Followed?> FollowOCamlNoneAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed, int crashLine,
        CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFileName(callerFile), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.OCamlNoneOrigin.TraceAsync(chosen, file, typed, error, crashLine, calledFrom, cancellationToken) is not { Cause: { } cause } traced) return null;
        return new Followed(cause, source, null, traced.Timeline);
    }

    /// <summary>
    /// Where an Erlang program's undefined came from - or the false, none or error Erlang/OTP's functions give back for nothing
    /// found. Erlang names the value, not what held it, so the copy prints where each variable the line uses was given its
    /// value, and the one that held it is followed. No change is worked out: Erlang has no one way to skip a value, and the line
    /// that stopped is most often an =, whose variable the lines after it need.
    /// </summary>
    private static async Task<Followed?> FollowErlangUndefinedAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed, int crashLine,
        CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFileName(callerFile), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.ErlangUndefinedOrigin.TraceAsync(chosen, file, typed, error, crashLine, frame.Symbol, calledFrom, cancellationToken) is not { Cause: { } cause } traced) return null;
        return new Followed(cause, source, null, traced.Timeline);
    }

    /// <summary>
    /// Where a Ruby program's nil came from, and the change that skips it on the line it stopped on. Ruby's message names the
    /// method called on nil, so what held nil is the variable the line calls it on.
    /// </summary>
    private static async Task<Followed?> FollowRubyNilAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.RubyNilOrigin.Read(message, line) is not var (doing, _, _)) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFileName(callerFile), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.RubyNilOrigin.TraceAsync(chosen, file, typed, message, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.RubyNilOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a Lua program's nil came from, and the change that skips it on the line it stopped on. Lua's message names the
    /// variable that held nil.
    /// </summary>
    private static async Task<Followed?> FollowLuaNilAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFileName(file), Path.GetFileName(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.LuaNilOrigin.Read(message, CodeText.Mask(line, Syntax.Lua)) is not var (doing, _)) return null;

        // Lua's traceback names again the place its message names - parameter.lua:2: in local 'greeting' - before the call.
        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1)
            .SkipWhile(each => each.Line == frame.Line && string.Equals(Path.GetFileName(each.File), Path.GetFileName(frame.File), StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFileName(callerFile), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.LuaNilOrigin.TraceAsync(chosen, file, typed, message, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.LuaNilOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a Dart program's null came from, and the change that skips it on the line it stopped on. Dart's trace gives the
    /// column of the ! that met null, so what was null is the name - or the call - just before it.
    /// </summary>
    private static async Task<Followed?> FollowDartNullAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (message != Analysis.Dynamic.DartNullOrigin.Message || frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFullPath(file), Path.GetFullPath(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.DartNullOrigin.Read(line, frame.Column) is not var (doing, _, _)) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFullPath(callerFile), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.DartNullOrigin.TraceAsync(chosen, file, typed, crashLine, frame.Column, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.DartNullOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a PHP program's null came from, and the change that skips it on the line it stopped on. PHP's message names the
    /// method called on null, or the property set on it, so what held null is the variable the line uses it on.
    /// </summary>
    /// <summary>
    /// Where a PowerShell script's $null came from, and the change that skips it on the line it printed the error on - for a
    /// line of the script that is run, which is the one the copy changes.
    /// </summary>
    private static async Task<Followed?> FollowPowerShellNullAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (frame.File is not { } named || !string.Equals(Path.GetFullPath(named), Path.GetFullPath(chosen), StringComparison.OrdinalIgnoreCase)) return null;
        if (SourceFile.Read(chosen) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.PowerShellNullOrigin.Read(error.ErrorCode, message, line, CodeText.MaskAll(source.Lines, Syntax.PowerShell)[crashLine - 1]) is not var (doing, _, _)) return null;

        if (await Analysis.Dynamic.PowerShellNullOrigin.TraceAsync(chosen, typed, error.ErrorCode, message, crashLine, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.PowerShellNullOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    private static async Task<Followed?> FollowPhpNullAsync(ParsedError error, ErrorFrame frame,
        string chosen, string? typed, string message, int crashLine, CancellationToken cancellationToken)
    {
        if (frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFullPath(file), Path.GetFullPath(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;
        if (Analysis.Dynamic.PhpNullOrigin.Read(message, CodeText.Mask(line, Syntax.CLike)) is not var (doing, _, _)) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFullPath(callerFile), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.PhpNullOrigin.TraceAsync(chosen, file, typed, message, crashLine, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause) return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.PhpNullOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Where a JavaScript program's undefined or null came from, and the change that skips it on the line it stopped on. The
    /// column Node's trace gives says which part of the line read from it.
    /// </summary>
    private static async Task<Followed?> FollowUndefinedAsync(ParsedError error, ErrorFrame frame, string chosen, string? typed,
        string message, int crashLine, CancellationToken cancellationToken)
    {
        if (error.ShortExceptionType != "TypeError" || frame.File is not { } named) return null;
        if (ProgramFiles.Of(chosen).Where(file => string.Equals(Path.GetFullPath(file), Path.GetFullPath(named), StringComparison.OrdinalIgnoreCase)).ToList() is not [var file]) return null;
        if (SourceFile.Read(file) is not { } source || source.Line(crashLine) is not { } line) return null;

        var below = error.Frames.SkipWhile(each => !ReferenceEquals(each, frame)).Skip(1).FirstOrDefault();
        var calledFrom = below is { Line: { } called, File: { } callerFile } && string.Equals(Path.GetFullPath(callerFile), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)
            ? called
            : (int?)null;

        if (await Analysis.Dynamic.JavaScriptMissingOrigin.TraceAsync(chosen, file, typed, message, crashLine, frame.Column, calledFrom, cancellationToken) is not { } traced) return null;
        if (traced.Cause is not { } cause || Analysis.Dynamic.JavaScriptMissingOrigin.Read(message, line, frame.Column) is not var (doing, _, _, _))
            return new Followed(null, source, null, traced.Timeline);

        return new Followed(cause, source, Analysis.Dynamic.JavaScriptMissingOrigin.GuardFor(cause, source, string.Format(doing, cause.Name)), traced.Timeline);
    }

    /// <summary>
    /// Bash and PowerShell carry on past an error, and PHP and Perl past a warning - an undefined variable, a key that is not there - with nothing in its place, so a
    /// run can print several, each a mistake of its own. Every one the run printed is a finding, with a fix where one is found;
    /// the one already reported as what happened to the run, and one Perl's check already gave before it ran, are not reported again.
    /// </summary>
    private async Task RecordWarningsPrintedAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is not { } run || launch.ChosenFile is not { } chosen) return;

        var printed = Path.GetExtension(chosen).ToLowerInvariant() switch
        {
            ".php" => Parsing.Parsers.PhpParser.RunWarnings(run.Lines),
            ".pl" => Parsing.Parsers.PerlParser.RunWarnings(run.Lines),
            ".ps1" => Parsing.Parsers.PowerShellParser.RunErrors(run.Lines).Where(error => CarriedOnPast.WhatItWas(error) is not null).ToList(),
            ".exs" or ".ex" => Parsing.Parsers.ElixirParser.Warnings(run.Lines),
            ".sh" or ".bash" => BashRunErrors.In(run.Lines, chosen),
            _ => [],
        };

        foreach (var warning in printed)
        {
            if (outcome.Error is { } reported && reported.FirstLineSequence == warning.FirstLineSequence) continue;
            if (FoundAlready(warning)) continue;

            var fix = await FixAsync(warning, printed, run.Lines, launch.SourceFolder, fromBuild: false, cancellationToken);
            Add(FindingFactory.FromError(warning, FindingKind.Runtime, Severity.Warning, Confidence.Certain, chosen, fix) with
            {
                Title = $"It printed {CarriedOnPast.WhatItWas(warning) ?? "a warning"} and carried on: {warning.Message ?? FindingFactory.TitleOf(warning)}",
                CarriedOn = true,
            });
        }
    }

    /// <summary>
    /// SQLite goes on to the next statement after one it refuses, so a run can show several, each a mistake of its own. One that was refused
    /// only because the table it uses was never made - its CREATE TABLE was refused too - is no mistake, and is counted with that one.
    /// </summary>
    private async Task RecordRefusedStatementsAsync(SessionOutcome outcome, LaunchPlan launch, CancellationToken cancellationToken)
    {
        if (outcome.Run is not { } run || launch.ChosenFile is not { } chosen) return;
        var errors = Sql.SqlRefusals.In(run.Lines, chosen);
        var counted = errors.Count(refusal => refusal.Because is null);
        if (counted > MostErrorsFixed) Note($"SQLite refused {counted} statements of their own accord, and a change was worked out for the first {MostErrorsFixed}.");

        var all = errors.Select(refusal => refusal.Error).ToList();
        await ForEachAsync(errors.Where(refusal => refusal.Because is null).Select((refusal, index) => (refusal, index)), async each =>
        {
            var (error, kind) = (each.refusal.Error, LocalFixEngine.IsSyntaxPhase(each.refusal.Error) ? FindingKind.Syntax : FindingKind.Runtime);
            var fix = each.index < MostErrorsFixed ? await FixAsync(error, all, run.Lines, launch.SourceFolder, fromBuild: false, cancellationToken) : null;
            var mayBeRight = each.refusal.KeptElsewhere is not null && fix is null;
            var found = FindingFactory.FromError(error, kind, mayBeRight ? Severity.Warning : Severity.Error, mayBeRight ? Confidence.Possible : Confidence.Certain, chosen, fix);
            if (mayBeRight)
            {
                found = found with
                {
                    Explanation = $"No script here makes a table or a view named `{each.refusal.KeptElsewhere}`, nor one of a name like it. In a new database SQLite refuses the statement, and there its CREATE TABLE is missing. In a database that " +
                                  "has the table already, the statement is right.",
                };
            }

            var others = errors.Where(other => ReferenceEquals(other.Because, error)).Select(other => $"{other.Error.Frames[0].Line}").Distinct().ToList();
            Add(found with
            {
                Title = $"SQLite {(kind == FindingKind.Syntax ? "cannot read it" : "refused it")}: {error.Message}",
                Explanation = others.Count == 0 ? found.Explanation
                    : $"{found.Explanation} Line{(others.Count == 1 ? "" : "s")} {Sql.SqlProgram.Listed(others)} {(others.Count == 1 ? "was" : "were")} refused only because of it.",
                CarriedOn = true,
                RanWith = kind == FindingKind.Runtime && launch.Spec is { } spec ? new RunGiven(Path.GetFileName(launch.ShownFile ?? chosen), spec.ProgramArguments, spec.StandardInput) : null,
            });
        }, cancellationToken);
    }

    /// <summary>
    /// A Python program that runs its own doctests with doctest.testmod() and then does its own work carries on past an
    /// example that failed: doctest only prints it. Each one printed is a finding on that example's own line, as a doctest
    /// run by itself is.
    /// </summary>
    private void RecordDoctestFailuresPrinted(SessionOutcome outcome, LaunchPlan launch)
    {
        if (outcome.Run is not { } run || launch.ChosenFile is not { } chosen || DoctestExamplesFailed(outcome, chosen) == 0) return;

        foreach (var failure in DoctestReport.FailuresIn(run.Lines))
        {
            var what = failure.Exception is { } raised
                ? $"stopped with {raised}"
                : $"did not give what it shows: {failure.Example}: expected {failure.Expected}, got {failure.Got}";

            Add(new Finding
            {
                Kind = FindingKind.Runtime,
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
                File = File.Exists(failure.File) ? failure.File : chosen,
                Line = failure.Line,
                Title = failure.Exception is { } stopped
                    ? $"An example in the docstring of {failure.Name} stopped with {stopped}"
                    : $"An example in the docstring of {failure.Name} failed: {failure.Example}: expected {failure.Expected}, got {failure.Got}",
                Explanation = $"doctest.testmod() ran the examples in the docstring of {failure.Name} as the program ran, and the one on line " +
                              $"{failure.Line} {what}. doctest only prints an example that fails, so the program carried on after it.",
                WhyItMatters = "A doctest that fails is a check the code did not pass: either the code does not do what the example shows, " +
                               "or the example shows the wrong thing.",
                SuggestedFix = "Compare what the example shows with what the code gives back for it, and follow the code to where the two part.",
                CorrectedExample = "",
                RuleId = "doctest-failed",
            });
        }
    }

    /// <summary>Whether a finding already holds this message, at this file and line - one perl -wc gave before the program ran.</summary>
    private bool FoundAlready(ParsedError message)
    {
        lock (_gate)
        {
            return _findings.Any(finding => finding.Error?.Message == message.Message && finding.Line == message.Frames[0].Line &&
                                            string.Equals(Path.GetFileName(finding.File), Path.GetFileName(message.Frames[0].File), StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// What to say of a Java program that stopped for want of a class - or of a database driver - when libraries its build
    /// names are not on this computer: it ran without them, so what it could not find may be theirs rather than missing
    /// from the code, and which cannot be told until they are here. Null for any other failure, or when nothing is missing.
    /// </summary>
    private static string? RanWithoutItsLibraries(ParsedError error, string chosen)
    {
        if (!chosen.EndsWith(".java", StringComparison.OrdinalIgnoreCase)) return null;

        var notFound = ChainOf(error).FirstOrDefault(link =>
            link.ExceptionType is "java.lang.ClassNotFoundException" or "java.lang.NoClassDefFoundError" ||
            link.ExceptionType == "java.sql.SQLException" && (link.Message ?? "").StartsWith("No suitable driver", StringComparison.Ordinal));

        if (notFound is null || JavaLibraries.For(chosen) is not { Missing.Count: > 0, DeclaredIn: { } declared } libraries) return null;

        var missing = libraries.Missing.Select(library => library.Name).Distinct(StringComparer.Ordinal).ToList();
        var one = missing.Count == 1;
        var named = missing.Count <= 6 ? string.Join(", ", missing) : $"{string.Join(", ", missing.Take(6))} and {missing.Count - 6} more";
        var theLibraries = one ? "that library" : "one of those libraries";

        var stopped = notFound.ExceptionType == "java.sql.SQLException"
            ? $"It stopped because no database driver it has could take the address it gave - {notFound.Message}. The driver may be in {theLibraries}"
            : $"It stopped because a class it needed could not be found - {notFound.Message}. That class may be in {theLibraries}";

        return $"{named} {(one ? "is" : "are")} named in {declared} but not on this computer, so the program ran without {(one ? "it" : "them")}. " +
               $"{stopped}, and whether it is cannot be told until {(one ? "it is" : "they are")} on this computer.";
    }

    private static IEnumerable<ParsedError> ChainOf(ParsedError error) => new[] { error }.Concat(error.Causes.SelectMany(ChainOf));

    [GeneratedRegex(@"\bvoid\s+main\s*\(")]
    private static partial Regex DeclaresMain();

    [GeneratedRegex(@"^\s*package\s+(?<name>[A-Za-z_]\w*)")]
    private static partial Regex GoPackageLine();

    /// <summary>
    /// go run's words for a file whose package is not main - one of a package's files of functions, which is not a program
    /// - and nothing that ran at all, let alone crashed.
    /// </summary>
    private static bool NotAMainPackage(ParsedError error, string chosen) =>
        Path.GetExtension(chosen).Equals(".go", StringComparison.OrdinalIgnoreCase) &&
        (error.Message ?? "").Contains("is not a main package", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"(?m)^[ \t]*import\s+(?:static\s+)?(?<name>javafx\.|javax\.swing\.|java\.net\.ServerSocket\b|java\.net\.\*|com\.sun\.net\.httpserver\.|org\.springframework\.boot\.)")]
    private static partial Regex RunsUntilStoppedImport();

    /// <summary>
    /// The web server among a Java program's libraries - Tomcat, Jetty, Undertow or Netty, by the jar Spring Boot's web
    /// starters bring - or null when there is none, and a Spring Boot application is one meant to finish.
    /// </summary>
    private static string? WebServerOf(string chosen) =>
        JavaLibraries.For(chosen).ClassPath.Select(jar => Path.GetFileName(jar)).Select(jar => jar switch
        {
            _ when jar.StartsWith("tomcat-embed-core-", StringComparison.OrdinalIgnoreCase) => "Tomcat",
            _ when jar.StartsWith("jetty-server-", StringComparison.OrdinalIgnoreCase) => "Jetty",
            _ when jar.StartsWith("undertow-core-", StringComparison.OrdinalIgnoreCase) => "Undertow",
            _ when jar.StartsWith("reactor-netty-http-", StringComparison.OrdinalIgnoreCase) => "Netty",
            _ => null,
        }).FirstOrDefault(server => server is not null);

    /// <summary>
    /// A program that runs until it is stopped rather than until it is done - one with a window, or a server: what it is,
    /// until when it runs, and what of it a run that FixFinder ended cannot have checked.
    /// </summary>
    private sealed record RunsUntilStopped(string Is, string Like, string Until, string Unchecked)
    {
        /// <summary>Whether it is a program with a window, which the person can close - rather than a server, which runs on.</summary>
        public bool HasAWindow { get; init; }

        public static RunsUntilStopped Window(string toolkit) =>
            new($"a program with a window - it uses {toolkit}", "a program with a window", "its window is closed", "what it does when someone uses its window")
            {
                HasAWindow = true,
            };

        public static RunsUntilStopped Server(string how) =>
            new($"a server - it waits for connections with {how}", "a server", "it is stopped", "what it does when something connects");
    }

    /// <summary>
    /// The run the program itself is given: as the launch says - or, for a program with a window when windows run until
    /// they are closed, with no time limit, so it can be used before its window is closed and what it did is checked. Only
    /// this run: the copies a change is tried in keep the time a run is given, as nobody is there to close their windows.
    /// </summary>
    internal static (TargetSpec Spec, string? WindowNote) RunFor(LaunchPlan launch, bool windowsRunUntilClosed)
    {
        if (!windowsRunUntilClosed || launch.ChosenFile is not { } chosen || RunsUntilStoppedOf(chosen) is not { HasAWindow: true } window)
            return (launch.Spec!, null);

        var name = Path.GetFileName(launch.ShownFile ?? chosen);
        return (launch.Spec!.WithTimeout(Timeout.InfiniteTimeSpan),
            $"{name} is {window.Is}, so it ran until its window was closed, as chosen, rather than for the time a run is given. What it " +
            "printed and how it ended were checked; the copies Axiom runs to try changes are still given that time, as nobody is " +
            "there to close their windows.");
    }

    /// <summary>What a program is when it runs until it is stopped - a window program, or a server - or null for one meant to finish.</summary>
    private static RunsUntilStopped? RunsUntilStoppedOf(string chosen) => Path.GetExtension(chosen).ToLowerInvariant() switch
    {
        ".java" => JavaRunsUntilStopped(chosen),
        ".py" or ".pyw" => PythonRunsUntilStopped(chosen),
        _ => null,
    };

    [GeneratedRegex(@"(?m)^[ \t]*(?:from[ \t]+(?<module>[\w.]+)[ \t]+import[ \t]+\(?(?<names>[\w \t,]+)|import[ \t]+(?<modules>[\w.]+(?:[ \t]+as[ \t]+\w+)?(?:[ \t]*,[ \t]*[\w.]+(?:[ \t]+as[ \t]+\w+)?)*))")]
    private static partial Regex PythonImport();

    /// <summary>
    /// Python's windowing toolkits and servers, by the module that brings each - with, where importing it is not enough,
    /// the call that makes the program wait: a chart can be drawn to a file, and a socket opened to talk to a server.
    /// </summary>
    private static readonly (string Module, string? WaitsAt, RunsUntilStopped What)[] PythonProgramsThatWait =
    [
        ("tkinter", null, RunsUntilStopped.Window("tkinter")),
        ("turtle", null, RunsUntilStopped.Window("turtle")),
        ("pygame", null, RunsUntilStopped.Window("pygame")),
        ("PyQt5", null, RunsUntilStopped.Window("Qt")),
        ("PyQt6", null, RunsUntilStopped.Window("Qt")),
        ("PySide2", null, RunsUntilStopped.Window("Qt")),
        ("PySide6", null, RunsUntilStopped.Window("Qt")),
        ("wx", null, RunsUntilStopped.Window("wxPython")),
        ("kivy", null, RunsUntilStopped.Window("Kivy")),
        ("matplotlib", ".show(", RunsUntilStopped.Window("matplotlib's plot window")),
        ("http.server", null, RunsUntilStopped.Server("Python's http.server")),
        ("socketserver", null, RunsUntilStopped.Server("socketserver")),
        ("socket", ".listen(", RunsUntilStopped.Server("a listening socket")),
        ("flask", ".run(", RunsUntilStopped.Server("Flask")),
        ("uvicorn", ".run(", RunsUntilStopped.Server("uvicorn")),
        ("aiohttp", "run_app(", RunsUntilStopped.Server("aiohttp")),
        ("asyncio", "start_server(", RunsUntilStopped.Server("asyncio's start_server")),
    ];

    /// <summary>
    /// What a Python program is when it runs until it is stopped, from what its files import - the file it starts from and
    /// the program's own modules it imports, which are all FixFinder takes for its program.
    /// </summary>
    private static RunsUntilStopped? PythonRunsUntilStopped(string chosen)
    {
        // A notebook's plots are made with no window, as Jupyter makes them, so plotting does not make it wait.
        var plotsWithoutAWindow = NotebookScript.IsCodeOfANotebook(chosen);

        foreach (var text in ProgramFiles.Of(chosen).Select(ReadOrNull).OfType<string>())
        {
            var imported = PythonImport().Matches(text).SelectMany(ModulesIn).ToList();

            foreach (var (module, waitsAt, what) in PythonProgramsThatWait)
            {
                if (plotsWithoutAWindow && module == "matplotlib") continue;

                var imports = imported.Any(name => name == module || name.StartsWith(module + ".", StringComparison.Ordinal));
                if (imports && (waitsAt is null || text.Contains(waitsAt, StringComparison.Ordinal))) return what;
            }
        }

        return null;
    }

    /// <summary>The modules one import statement names: import a, b as c names a and b; from a import b names a and a.b.</summary>
    private static IEnumerable<string> ModulesIn(Match import)
    {
        if (import.Groups["module"].Success)
        {
            var from = import.Groups["module"].Value;
            return [from, .. import.Groups["names"].Value.Split(',').Select(name => name.Trim().Split(' ')[0]).Where(name => name.Length > 0).Select(name => $"{from}.{name}")];
        }

        return import.Groups["modules"].Value.Split(',').Select(part => part.Trim().Split(' ', '\t')[0]);
    }

    /// <summary>
    /// What a Java program is when it runs until it is stopped - a window program written with JavaFX or Swing, or a server
    /// on a ServerSocket, Java's HttpServer or Spring Boot with a web server - from what the file it starts from imports,
    /// or a file whose class that file names; or null for a program meant to finish. Only those files count: a folder of
    /// exercises can hold a window program beside one that never ends for want of a loop that stops.
    /// </summary>
    private static RunsUntilStopped? JavaRunsUntilStopped(string chosen)
    {
        if (ReadOrNull(chosen) is not { } starting) return null;

        var webServer = new Lazy<string?>(() => WebServerOf(chosen));

        var named = ProgramFiles.Of(chosen)
            .Where(file => !string.Equals(file, Path.GetFullPath(chosen), StringComparison.OrdinalIgnoreCase))
            .Where(file => Regex.IsMatch(starting, $@"\b{Regex.Escape(Path.GetFileNameWithoutExtension(file))}\b"));

        foreach (var text in new[] { starting }.Concat(named.Select(ReadOrNull).OfType<string>()))
        {
            foreach (Match import in RunsUntilStoppedImport().Matches(text))
            {
                switch (import.Groups["name"].Value)
                {
                    case "javafx.":
                        return RunsUntilStopped.Window("JavaFX");
                    case "javax.swing.":
                        return RunsUntilStopped.Window("Swing");
                    case "com.sun.net.httpserver.":
                        return RunsUntilStopped.Server("Java's HttpServer");
                    case "java.net.ServerSocket":
                    case "java.net.*" when text.Contains("new ServerSocket(", StringComparison.Ordinal):
                        return RunsUntilStopped.Server("a ServerSocket");
                    case "org.springframework.boot." when webServer.Value is { } server:
                        return RunsUntilStopped.Server($"Spring Boot and {server}");
                }
            }
        }

        return null;
    }

    private static string? ReadOrNull(string file)
    {
        try
        {
            return File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// What to say instead of a finding when java would not start a JavaFX application because it had none of JavaFX's
    /// modules to start it with, and none are among the program's libraries: that is what this computer has, not a mistake
    /// in the code.
    /// </summary>
    private static string? NoJavaFxToStartIt(ParsedError error, string chosen)
    {
        if (error.ExceptionType != JavaStackTraceParser.LauncherError ||
            !(error.Message ?? "").StartsWith("JavaFX runtime components are missing", StringComparison.Ordinal) ||
            JavaLibraries.For(chosen).JavaFxModules.Count > 0)
        {
            return null;
        }

        return $"Java would not start {Path.GetFileName(chosen)}: its class extends javafx.application.Application, which this java starts only with " +
               "JavaFX's modules, and none are among the program's libraries - Axiom looks in its pom.xml or build.gradle, its IDE's " +
               "library settings and its lib folder. Naming JavaFX in one of those lets it run. The code was still read for mistakes.";
    }

    /// <summary>
    /// What to say instead of a finding when the file chosen has nothing to run: a Java class that declares no main method
    /// at all - one the program's other classes use, or a class of tests - which is all the launcher's "Main method not
    /// found" means for it. A main of the wrong shape is a mistake, and is still reported with its fix. Scala CLI says
    /// "No main class found" of a Scala file with no main - one that only declares classes for the rest of a program.
    /// </summary>
    private static string? NothingToRun(ParsedError error, string chosen)
    {
        if (NotAMainPackage(error, chosen))
        {
            var package = SourceFile.Read(chosen)?.Lines.Select(line => GoPackageLine().Match(line)).FirstOrDefault(found => found.Success)?.Groups["name"].Value;
            var ownTests = Path.ChangeExtension(chosen, null) + "_test.go";
            var tests = File.Exists(ownTests) ? $" - such as its tests in {Path.GetFileName(ownTests)}, which go test runs and Axiom does not" : "";

            return $"{Path.GetFileName(chosen)} is part of {(package is { Length: > 0 } ? $"the Go package {package}" : "a Go package")}, not a program, so " +
                   $"there is nothing in it to run: Go runs only package main, starting at its func main(). Its functions are there for other code to call{tests}. " +
                   "The code in this file was still read for mistakes.";
        }

        if (error.LanguageId == "kotlin" && (error.Message ?? "").StartsWith("Main method not found", StringComparison.Ordinal))
        {
            return $"{Path.GetFileName(chosen)} has no main, so there is nothing in it to run: a Kotlin program starts at fun main(), outside every class. " +
                   "Choose the file of the program that has one. The code in this file was still read for mistakes.";
        }

        if (error.LanguageId == "swift" && error.Message == SwiftCompileParser.NoStart)
        {
            return $"{Path.GetFileName(chosen)} and the files it uses start nowhere, so there is nothing in them to run: a Swift program of several files starts in main.swift, " +
                   "or at a type marked @main. The code in this file was still read for mistakes.";
        }

        if (error.LanguageId == "scala" && error.Message == "No main class found")
        {
            return $"{Path.GetFileName(chosen)} has no main, so there is nothing in it to run: a Scala program starts at def main(args: Array[String]): Unit " +
                   "in an object, at an object that extends App, or - in Scala 3 - at a method marked @main. Choose the file of the program that has one. " +
                   "The code in this file was still read for mistakes.";
        }

        if (error.ExceptionType != JavaStackTraceParser.LauncherError ||
            !(error.Message ?? "").StartsWith("Main method not found", StringComparison.Ordinal) ||
            SourceFile.Read(chosen) is not { } source)
        {
            return null;
        }

        string? open = null;
        foreach (var line in source.Lines)
        {
            if (DeclaresMain().IsMatch(CodeText.Mask(line, Syntax.CLike, ref open))) return null;
        }

        if (JavaTests.FrameworkOf(chosen) is var framework and not JavaTests.Framework.None)
        {
            var runner = JavaTests.RunnerFor(framework, JavaLibraries.For(chosen).ClassPath, JavaLibraries.CurrentStores);
            return $"{Path.GetFileName(chosen)} is a class of JUnit {(framework == JavaTests.Framework.JUnit4 ? "4" : "5")} tests, which Axiom runs with " +
                   $"JUnit itself - and could not run here: {runner.CannotRun ?? "JUnit did not start"}. The code in this file was still read for mistakes.";
        }

        return $"{Path.GetFileName(chosen)} has no main method, so there is nothing in it to run: Java starts a program at " +
               "public static void main(String[] args) - or, from Java 25, at a main that is not static or takes no arguments, " +
               "such as void main(). Choose the file of the program that has one. The code in this file was still read for mistakes.";
    }

    /// <summary>
    /// The framework a file's tests are run with: for Python, pytest, unittest or doctest, whichever the file is written for;
    /// node:test for JavaScript and TypeScript; JUnit for Java.
    /// </summary>
    private static string TestFrameworkOf(string chosen) =>
        NodeTests.AreItsTests(chosen) ? NodeTests.RunnerName : NodeTests.ChecksWithConsoleAssert(chosen) ? NodeTests.ConsoleAssertName : !IsPython(chosen) ? "JUnit" : PythonTests.FrameworkOf(chosen) switch
    {
        PythonTests.Framework.Pytest => "pytest",
        PythonTests.Framework.Doctest => "doctest",
        PythonTests.Framework.Asserts => "assert",
        _ => "unittest",
    };

    private static bool IsPython(string file) => Path.GetExtension(file).ToLowerInvariant() is ".py" or ".pyw";

    /// <summary>Whether a file's tests are written for pytest, and the Python they were run with has no pytest installed.</summary>
    private static bool PytestWasMissing(IEnumerable<string> lines) => lines.Contains(PythonTests.PytestMissingMarker, StringComparer.Ordinal);

    /// <summary>
    /// What JUnit, unittest or pytest said of each test, when the run was a file of tests run through FixFinder's launcher:
    /// a failed test is an error, found for certain by running it, placed on the test's own line the failure went through.
    /// </summary>
    private void RecordTests(SessionOutcome outcome, LaunchPlan launch)
    {
        if (outcome.Run is not { } run || launch.ChosenFile is not { } chosen) return;

        var framework = TestFrameworkOf(chosen);
        var name = Path.GetFileName(chosen);
        var lines = run.Lines.Select(line => line.Text).ToList();
        var results = TestReport.ResultsIn(lines);

        if (PytestWasMissing(lines))
        {
            Note($"{name}'s tests are written for pytest, which is not part of Python and is not installed for the Python it was run with, " +
                 "so they were not run; the file was run as a program instead, and its code was still read for mistakes. Installing pytest " +
                 "for that Python - python -m pip install pytest - lets them be run. A check never installs anything itself.");
            return;
        }

        foreach (var failed in results.Where(result => result.Status is "FAILED" or "SETUP-FAILED" or "TEARDOWN-FAILED"))
            Add(TestFinding(failed, chosen, framework));

        if (results.FirstOrDefault(result => result.Status == "FILE-SKIPPED") is { } fileSkipped)
        {
            Note($"pytest skipped the whole of {name}{(fileSkipped.Message is { } why ? $" - {why}" : "")} - so none of its tests were run.");
        }
        else if (results.Count == 0 && TestReport.TestsFound(lines) == 0)
        {
            Note(framework switch
            {
                "pytest" => $"pytest found no tests to run in {name}. By default it runs the functions whose names begin with test, and " +
                            "the methods whose names begin with test of the classes whose names begin with Test and that have no __init__.",
                "unittest" => $"unittest found no tests to run in {name}. It runs the methods of a unittest.TestCase class whose names begin with test.",
                "doctest" => $"doctest found no examples to run in {name}. It runs the >>> examples in the docstrings of the module and of the " +
                             "functions and classes defined in it.",
                NodeTests.RunnerName => $"node:test found no tests to run in {name}. It runs what is given to test() or it(), and to those " +
                                        "inside describe().",
                _ => $"JUnit found no tests to run in {name}. JUnit 5 runs methods marked @Test that are not private and return nothing; " +
                     "JUnit 4 needs them public.",
            });
        }

        var skipped = results.Count(result => result.Status is "SKIPPED" or "ABORTED");
        if (skipped > 0)
        {
            Note($"{Count(skipped, "test")} {(skipped == 1 ? "was" : "were")} skipped{(framework == "JUnit" ? ", or stopped by an assumption that did not hold" : "")}, " +
                 $"so {framework} did not say whether {(skipped == 1 ? "it passes" : "they pass")}.");
        }

        switch (framework == "pytest" ? PythonTests.PytestExitCode(lines) : null)
        {
            case PythonTests.PytestUsageError:
                Note($"pytest would not run {name}'s tests, so whether they pass is not known." +
                     (PytestsReason(run) is { } reason ? $" It said: {reason}" : ""));
                break;

            case PythonTests.PytestInternalError:
                Note($"pytest itself failed while it was running {name}'s tests, so whether they pass is not known. Its INTERNALERROR lines say where.");
                break;

            case PytestInterrupted when outcome.Error is null:
                Note($"pytest stopped before it had run all of {name}'s tests" +
                     (PytestsStop(run) is { } stop ? $" - it said \"{stop}\" -" : "") + " so those it had not reached were not run.");
                break;
        }
    }

    /// <summary>pytest's code for having been stopped before it finished: by an error importing the tests, pytest.exit() or Ctrl+C.</summary>
    private const int PytestInterrupted = 2;

    /// <summary>What pytest says stopped it, between the rows of ! it prints either side: _pytest.outcomes.Exit: the marks file is missing.</summary>
    private static string? PytestsStop(TargetRunResult run) =>
        run.Lines.Select(line => Regex.Match(line.Text.Trim(), @"^!{3,} (?<said>.+?) !{3,}$")).FirstOrDefault(said => said.Success)?.Groups["said"].Value;

    /// <summary>Whether pytest was stopped before it had run all the tests, by something other than an error importing them.</summary>
    private static bool PytestStoppedEarly(SessionOutcome outcome, IReadOnlyList<string> lines, string framework) =>
        framework == "pytest" && PythonTests.PytestExitCode(lines) == PytestInterrupted && outcome.Error is null;

    /// <summary>
    /// Why pytest would not run, in its own words: what its usage error names, or the first line it wrote with the error it
    /// gives for it - a conftest.py it could not import, say - and the settings file it read, when it names one.
    /// </summary>
    private static string? PytestsReason(TargetRunResult run)
    {
        var said = run.Lines.Where(line => line.IsError).Select(line => line.Text.Trim()).Where(text => text.Length > 0).ToList();
        if (said.Count == 0) return null;

        const string usageError = ": error: ";
        var reason = said.FirstOrDefault(text => text.Contains(usageError, StringComparison.Ordinal)) is { } usage
            ? usage[(usage.IndexOf(usageError, StringComparison.Ordinal) + usageError.Length)..]
            : said.FirstOrDefault(text => text.StartsWith("E ", StringComparison.Ordinal)) is { } raised
                ? $"{said[0]} {raised[1..].Trim()}"
                : said[0];

        var settings = said.FirstOrDefault(text => text.StartsWith("inifile: ", StringComparison.Ordinal))?["inifile: ".Length..];

        return $"\"{reason}\"{(settings is null ? "" : $" - and it takes options from {settings} as well as from how it is run")}.";
    }

    private static string UpperFirst(string text) => text.Length > 0 && char.IsLower(text[0]) ? char.ToUpperInvariant(text[0]) + text[1..] : text;

    /// <summary>A failed test as a finding: which test, what its framework said, and the lines the failure came through.</summary>
    private static Finding TestFinding(TestReport.TestResult test, string chosen, string framework)
    {
        var python = IsPython(chosen);

        // Python's frames, and Node.js's, name each file in full; JUnit's name the class and the file's name alone.
        var framesNameFilesInFull = python || framework is NodeTests.RunnerName or NodeTests.ConsoleAssertName;

        // Python's frames name the file in full, and unittest's own are left out by its launcher; Java's name the class and file.
        bool InTheTestFile((string Class, string Method, string? File, int Line) frame) => framesNameFilesInFull
            ? frame.File is { } file && string.Equals(Path.GetFullPath(file), Path.GetFullPath(chosen), StringComparison.OrdinalIgnoreCase)
            : test.ClassName.Length > 0 && (frame.Class == test.ClassName || frame.Class.StartsWith(test.ClassName + "$", StringComparison.Ordinal)) &&
              string.Equals(frame.File, Path.GetFileName(chosen), StringComparison.OrdinalIgnoreCase);

        // A doctest is in the file of the code its examples call, and so is a program's own assert: its own line is the
        // outermost of the file's - its example's, or the assert's.
        var doctest = framework == "doctest";
        var checksItself = framework == "assert";
        var checksWithConsoleAssert = framework == NodeTests.ConsoleAssertName;
        var own = doctest || checksItself || checksWithConsoleAssert
            ? test.Frames.LastOrDefault(frame => InTheTestFile(frame) && frame.Line > 0)
            : test.Frames.FirstOrDefault(frame => InTheTestFile(frame) && frame.Line > 0);

        var thrownAt = test.Frames.FirstOrDefault(frame => frame.Line > 0 && (framesNameFilesInFull || (!frame.Class.StartsWith("org.junit", StringComparison.Ordinal) &&
            !frame.Class.StartsWith("org.opentest4j", StringComparison.Ordinal) && !frame.Class.StartsWith("java.", StringComparison.Ordinal) &&
            !frame.Class.StartsWith("jdk.", StringComparison.Ordinal) && !frame.Class.StartsWith("sun.", StringComparison.Ordinal))));

        var exception = test.Exception ?? "";
        var assertion = framesNameFilesInFull
            ? exception == "AssertionError"
            : exception is "java.lang.AssertionError" or "junit.framework.AssertionFailedError" or "org.junit.ComparisonFailure" ||
              exception.StartsWith("org.opentest4j.", StringComparison.Ordinal) || exception.EndsWith(".AssertionFailedError", StringComparison.Ordinal);
        // pytest fails a test itself with Failed - DID NOT RAISE, when pytest.raises saw nothing raised, or pytest.fail().
        var failedByPytest = framework == "pytest" && exception == "Failed";

        // Said in one line, its runs of spaces made one; a title takes only its first line, as a long message is best read whole.
        var message = test.Message is { Length: > 0 } said && said != "null" ? Regex.Replace(said.Trim(), @"\s+", " ") : null;
        // A first line that ends with a colon says what follows it - node:assert's "Expected values to be strictly equal:" - so the
        // title goes on to the next line said: '2:1' !== 'First'.
        var saidLines = test.Message is { Length: > 0 } && message is not null
            ? test.Message.Trim().Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList()
            : [];
        var firstLine = saidLines.Count == 0 ? null : saidLines[0].EndsWith(':') && saidLines.Count > 1 ? $"{saidLines[0]} {saidLines[1]}" : saidLines[0];
        var shown = firstLine is null ? "" : $": {(firstLine.Length <= 120 ? firstLine : firstLine[..117] + "...")}";

        // A Python subtest is named with what it was run with: test_shares (people=4); a pytest test with its parameters: test_shares[4-20].
        var name = python && test.Name.Length > 0 ? test.Name : test.Method.Length > 0 ? test.Method : test.Name;
        var line = own is { Line: > 0 } ? $" on line {own.Line}" : "";
        var thrown = python ? "raised" : "thrown";
        var stoppedWith = $"{(exception.Length > 0 ? exception : "a failure")}{(message is null ? "" : $" ({message})")}" +
                          (thrownAt is { } at && at != own ? $", {thrown} in {at.Class}.{at.Method} on line {at.Line} of {Path.GetFileName(at.File)}" : line);
        var stoppedWithName = exception.Length > 0 ? exception.Split('.')[^1] : null;

        // A doctest is the examples in a docstring, and the first that did not give what it shows is what failed.
        var called = doctest ? $"An example in the docstring of {name}" : $"Test {name}";

        // Setting up for a test is not the test, and nor is cleaning up after it: when setting up fails, the test does not run
        // at all; when cleaning up fails, it has run. unittest names what failed - setUpClass (test_bank.BankTests) - and pytest
        // the test it was for.
        var (title, explanation) = (test.Status, framework) switch
        {
            ("SETUP-FAILED", "pytest") => (
                $"Setting up {name} stopped with {stoppedWithName ?? "a failure"}{shown}",
                $"pytest could not set up the test {name}: setting it up - a fixture it asks for, or a setup function - stopped with " +
                $"{stoppedWith}, so the test did not run."),
            ("SETUP-FAILED", _) => (
                $"{name} {(stoppedWithName is null ? "failed" : $"stopped with {stoppedWithName}")}{shown}",
                $"{framework} could not set up for the tests: {test.Name} stopped with {stoppedWith}, so the tests it sets up for did not run."),
            ("TEARDOWN-FAILED", "pytest") => (
                $"Cleaning up after {name} stopped with {stoppedWithName ?? "a failure"}{shown}",
                $"pytest ran the test {name}, and then cleaning up after it - the rest of a fixture after its yield, or a teardown " +
                $"function - stopped with {stoppedWith}."),
            ("TEARDOWN-FAILED", _) => (
                $"{name} {(stoppedWithName is null ? "failed" : $"stopped with {stoppedWithName}")}{shown}",
                $"{framework} ran the tests, and then cleaning up after them stopped: {test.Name} stopped with {stoppedWith}."),
            _ when checksWithConsoleAssert => (
                $"{UpperFirst(name)} found what it checks false{shown}",
                $"The program checks itself with console.assert, and {name} found what it checks false" +
                (message is null ? "." : $" - it was given to say: {message}.") +
                " console.assert only prints \"Assertion failed\" and carries on, so the program went on past it with the value it says is wrong."),
            _ when checksItself && assertion => (
                $"{UpperFirst(name)} failed{shown}",
                $"The program checks itself with assert, and {name} did not hold{(message is null ? "." : $": {message}.")}"),
            _ when checksItself => (
                $"{UpperFirst(name)} stopped with {stoppedWithName}{shown}",
                $"The program checks itself with assert, and {name} stopped with {exception}{(message is null ? "" : $" ({message})")}" +
                (thrownAt is { } raisedIn && raisedIn != own ? $", raised in {raisedIn.Method} on line {raisedIn.Line} of {Path.GetFileName(raisedIn.File)}." : ".")),
            _ when doctest && exception.Length == 0 => (
                $"{called} failed{shown}",
                $"doctest ran the examples in the docstring of {name}, and the one{line} did not give what it shows{(message is null ? "." : $": {message}.")}"),
            _ when doctest => (
                $"{called} stopped with {stoppedWithName}{shown}",
                $"doctest ran the examples in the docstring of {name}, and the one{line} stopped with {exception}{(message is null ? "" : $" ({message})")}" +
                (thrownAt is { } raisedAt && raisedAt != own ? $", raised in {raisedAt.Class}.{raisedAt.Method} on line {raisedAt.Line} of {Path.GetFileName(raisedAt.File)}." : ".")),
            _ when assertion => (
                $"Test {name} failed{shown}",
                $"{framework} ran the test {test.Name}, and the assertion{line} did not hold{(message is null ? "." : $": {message}.")}"),
            _ when failedByPytest => (
                $"Test {name} failed{shown}",
                $"pytest ran the test {test.Name}, and failed it{line}{(message is null ? "." : $": {message}.")}"),
            _ => (
                stoppedWithName is null ? $"Test {name} failed{shown}" : $"Test {name} stopped with {stoppedWithName}{shown}",
                $"{framework} ran the test {test.Name}, and it stopped with {stoppedWith}."),
        };

        var cleaningUp = test.Status == "TEARDOWN-FAILED";

        return new Finding
        {
            Kind = FindingKind.Runtime,
            Severity = Severity.Error,
            Confidence = Confidence.Certain,
            File = chosen,
            Line = own is { Line: > 0 } ? own.Line : null,
            Title = title,
            Explanation = explanation,
            WhyItMatters = cleaningUp
                ? "What a test leaves behind when cleaning up after it fails - a file still open, a setting still changed - is still there " +
                  "for the tests that come after it."
                : "A test that fails is a check the code did not pass: either the code does not do what the test expects of it, " +
                  "or the test expects the wrong thing.",
            SuggestedFix = cleaningUp
                ? $"Go to the line the exception was {thrown} on, in the code that cleans up after the tests, and put right what failed there."
                : doctest && exception.Length == 0
                    ? "Compare what the example shows with what the code gives back for it, and follow the code to where the two part."
                : assertion || failedByPytest || exception.Length == 0
                    ? "Compare what the test expects with what the code it calls gives back, and follow that code to where the two part."
                    : $"Go to the line the exception was {thrown} on - in the code the test calls, if it came from there - and put right what failed there.",
            CorrectedExample = "",
            RuleId = "test-failed",
        };
    }

    /// <summary>
    /// Whether an error came from FixFinder's own test launcher - JUnit's for Java, unittest's, pytest's or doctest's for Python - rather
    /// than from the program: the launcher is where it was raised, or the nearest place to that of the program's own.
    /// </summary>
    /// <remarks>
    /// Both are looked at because Python shows an error raised while another was being handled with that other one's
    /// places too, and the nearest of the program's own can then be the test file, where the first one began.
    /// </remarks>
    private static bool FromTestLauncher(ParsedError error) =>
        new[] { error.CulpritFrame?.File, error.Frames.FirstOrDefault()?.File }.OfType<string>().Any(file =>
            Path.GetFileName(file).Equals(JavaTests.LauncherClass + ".java", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(file).StartsWith(PythonTests.LauncherPrefix, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(file).StartsWith(PythonTests.PytestLauncherPrefix, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(file).StartsWith(PythonTests.DoctestLauncherPrefix, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(file).StartsWith(PythonTests.AssertLauncherPrefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Why the program's own module was not found: where it is, and where Python looked instead.</summary>
    private static string OwnModuleExplanation(string ownModule, string chosen)
    {
        var module = Path.GetFileNameWithoutExtension(ownModule);
        var folder = Path.GetDirectoryName(ownModule)!;

        return $"{module} is the program's own module - {Path.GetFileName(ownModule)} in {folder} - not a package to install. Python looks " +
               $"for modules beside the file it runs, in {Path.GetDirectoryName(chosen)}, and in the folders it is told to look in, and " +
               $"{folder} is none of them, so the import found nothing. A package published as {module} would be somebody else's code.";
    }

    /// <summary>
    /// How to have Python find the program's own module: where to move it - or, for a program, running it as a module from
    /// the folder the module is in, and for tests pytest runs, pytest's setting that says where to look.
    /// </summary>
    private static string OwnModuleFix(string ownModule, string importing, string chosen)
    {
        var folder = Path.GetDirectoryName(ownModule)!;
        var beside = $"Move {Path.GetFileName(ownModule)} to where Python looks for it: beside {Path.GetFileName(importing)}";
        var framework = PythonTests.FrameworkOf(chosen);

        if (framework == PythonTests.Framework.Doctest) return beside + ".";

        if (framework == PythonTests.Framework.None)
        {
            // python -m scripts.run, started in the folder above scripts, has Python look in the folder it was started in.
            var fromFolder = Path.GetRelativePath(folder, chosen);
            if (fromFolder.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(fromFolder)) return beside + ".";

            var asModule = Path.ChangeExtension(fromFolder, null).Replace(Path.DirectorySeparatorChar, '.');
            return $"{beside}. Or run {Path.GetFileName(chosen)} as a module, started in {folder}, where Python then looks too: python -m {asModule}";
        }

        var moveIt = $"{beside}, or into a folder above it - which Axiom looks in, and so does python -m pytest started there.";
        if (framework != PythonTests.Framework.Pytest) return moveIt;

        var holdingBoth = ProgramCopy.FolderHoldingAll([Path.GetDirectoryName(importing)!, folder]);
        var relative = Path.GetRelativePath(holdingBoth, folder).Replace('\\', '/');

        return $"{moveIt} Or have pytest look in {folder}: a pytest.ini in {holdingBoth} holding [pytest] and, below it, pythonpath = {relative}.";
    }

    /// <summary>Whether an expected-output run is the very run the syntax check made: the same input typed in.</summary>
    private static bool SameRunAsTheCheck(ExpectedRun run, LaunchPlan launch) =>
        string.Equals(run.Input ?? "", launch.Spec?.StandardInput ?? "", StringComparison.Ordinal);

    /// <summary>
    /// What happened to the run, in words that are true of it. A run that finished and reported success, having printed
    /// an exception on the way - one caught and printed with printStackTrace, or one that ended a thread other than
    /// the main one - did not crash; nor did a program that printed an error of its own and ended with a failing code.
    /// PHP's warnings, notices and deprecation notices, and Perl's warnings, are none of these: they were printed, and the program carried on.
    /// </summary>
    private static string RunTitle(ParsedError error, TargetRunResult? run)
    {
        var what = FindingFactory.TitleOf(error);

        if (error.ExceptionType == JavaStackTraceParser.LauncherError) return $"Java could not start it: {error.Message}";
        if (run is { ExitCode: 0 } && CarriedOnPast.WhatItWas(error) is { } carriedOnPast) return $"It printed {carriedOnPast} and carried on: {error.Message ?? what}";
        if (run is { ExitCode: 0 }) return $"It ran to the end, but printed an exception: {what}";

        var crashCode = run?.ExitCode is { } code && RunClassifier.IsKnownCrash(code);
        return error.LanguageId == "generic" && !crashCode ? $"It stopped with an error: {what}" : $"It crashed: {what}";
    }

    /// <summary>
    /// A Bash script's run, with the last error it printed: Bash's own, or one of a program the script started. A script still running
    /// when its time ran out was not stopped by an error Bash goes on past, so there the time running out is what happened to it.
    /// </summary>
    private static SessionOutcome AsBashLeftIt(SessionOutcome outcome, LaunchPlan launch)
    {
        if (outcome.Run is not { } run || launch.ChosenFile is not { } chosen || !BashPrograms.IsBash(chosen) || outcome.Error is { ExceptionType: Parsing.Parsers.BashParser.SyntaxError }) return outcome;

        var last = outcome.Error is { LanguageId: not "bash" } ? null : BashRunErrors.In(run.Lines, chosen).LastOrDefault(error => error.ExceptionType == Parsing.Parsers.BashParser.RuntimeError);
        if (last is null) return outcome;
        if (run.Outcome == RunOutcome.TimedOut && BashRunErrors.GoesOnAfter(last, chosen)) return outcome with { Error = null, Best = null, Result = SessionResult.RanFine };

        // What the session worked out is for the error it read: a program's message after it is another.
        return outcome.Error?.FirstLineSequence == last.FirstLineSequence ? outcome : outcome with { Error = last, Best = null, Result = SessionResult.FoundAdvice };
    }

    /// <summary>Whether a run went on past the error it printed: it ended with success, or it is Bash's, and one Bash goes on past.</summary>
    private static bool WentOnPast(ParsedError error, TargetRunResult? run, string chosen) =>
        run is { ExitCode: 0 } || BashRunErrors.GoesOnAfter(error, chosen);

    private void RecordRun(SessionOutcome outcome, LaunchPlan launch)
    {
        var chosen = launch.ChosenFile ?? launch.Spec!.ExecutablePath;

        foreach (var warning in outcome.Warnings) Note(warning);

        if (outcome.Result == SessionResult.CouldNotRun)
        {
            Note($"{outcome.Headline} {outcome.Detail}");
            return;
        }

        if (outcome.Error is { } error)
        {
            // Input running out - in each language as FixFinderSession.AskedForInput reads it - is said rather than reported.
            if (outcome.AskedForInput)
            {
                Note($"{outcome.Headline} {outcome.Detail}");
                return;
            }

            if (NothingToRun(error, chosen) is { } nothing)
            {
                Note(nothing);
                return;
            }

            if (FromTestLauncher(error))
            {
                // Said in full: what stopped it is the part that explains it, and where in FixFinder's launcher is no help to anyone.
                var said = error.Message is { Length: > 0 } message ? $"{error.ShortExceptionType ?? error.ExceptionType}: {message}" : error.Summary;
                Note($"Axiom's launcher for {TestFrameworkOf(chosen)} could not finish, so whether the tests pass is not known: {said}.");
                return;
            }

            if (NoJavaFxToStartIt(error, chosen) is { } noJavaFx)
            {
                Note(noJavaFx);
                return;
            }

            var kind = LocalFixEngine.IsCompileError(error) || LocalFixEngine.IsSyntaxPhase(error) ? FindingKind.Syntax : FindingKind.Runtime;

            if (kind == FindingKind.Runtime && RanWithoutItsLibraries(error, chosen) is { } withoutLibraries)
            {
                Add(FindingFactory.FromError(error, kind, Severity.Warning, Confidence.Possible, chosen) with
                {
                    Title = RunTitle(error, outcome.Run),
                    Explanation = withoutLibraries,
                    SuggestedFix = "Open the project in its IDE, or build it once with its build tool, so that what it names is downloaded, then check " +
                                   "it again - a check never downloads anything, and Axiom does not restore a Java project's libraries.",
                    CorrectedExample = "",
                });
                return;
            }

            // A module of Python's own library that this Python has not got: no package provides it.
            if (kind == FindingKind.Runtime && error.LanguageId == "python" && MissingLibraryModule.For(error, PythonInterpreter(launch)) is { } notHere)
            {
                Add(FindingFactory.FromError(error, kind, Severity.Error, Confidence.Certain, chosen) with
                {
                    Title = RunTitle(error, outcome.Run),
                    Explanation = notHere.Explanation,
                    SuggestedFix = notHere.SuggestedFix,
                    CorrectedExample = "",
                    RuleId = "python-library-module-missing",
                });
                return;
            }

            // Code written for Google Colab needs Colab's own module, which nothing installs anywhere else.
            if (kind == FindingKind.Runtime && MissingModule.IsColabOnly(error))
            {
                Add(FindingFactory.FromError(error, kind, Severity.Warning, Confidence.Certain, chosen) with
                {
                    Title = RunTitle(error, outcome.Run),
                    Explanation = "google.colab is Google Colab's own module: it is there on Colab's machines and installed nowhere else, so " +
                                  "this code was written to run on Colab. Here it stops at this import, and nothing after it runs.",
                    SuggestedFix = "Run it on Google Colab. To run it here, take out what it uses google.colab for - drive.mount, " +
                                   "files.upload - and open the files it reads by their paths on this computer instead.",
                    CorrectedExample = "",
                    RuleId = "python-colab-only",
                });
                return;
            }

            // The program's own module, in a folder Python was not told to look in: a package published under its name would
            // be somebody else's code, so installing one is never what puts this right.
            if (kind == FindingKind.Runtime && MissingModule.OwnModuleOutOfReach(error) is { } ownModule &&
                LocalFixContext.OwnFrame(error)?.File is { } importing)
            {
                Add(FindingFactory.FromError(error, kind, Severity.Error, Confidence.Certain, chosen) with
                {
                    Title = RunTitle(error, outcome.Run),
                    Explanation = OwnModuleExplanation(ownModule, chosen),
                    SuggestedFix = OwnModuleFix(ownModule, importing, chosen),
                    CorrectedExample = "",
                    RuleId = "python-own-module-out-of-reach",
                });
                return;
            }

            // A connection the program made was refused: what it connects to was not there to answer, which no change to the code alters.
            if (kind == FindingKind.Runtime && RefusedConnection.In(error) is { } refusal)
            {
                Add(FindingFactory.FromError(error, kind, Severity.Warning, refusal.SaidRefused ? Confidence.Certain : Confidence.Likely, chosen) with
                {
                    Title = RefusedConnection.TitleOf(refusal, error),
                    Explanation = RefusedConnection.ExplanationOf(refusal),
                    WhyItMatters = "A program that needs a database or a server cannot do its work while that is not there to answer, and no " +
                                   "change to its code alters that.",
                    SuggestedFix = RefusedConnection.FixOf(refusal),
                    CorrectedExample = "",
                    RuleId = "connection-refused",
                });
                return;
            }

            var local = outcome.Best is { } best && (best.LocalFix is not null || best.Id.EndsWith(":did-you-mean", StringComparison.Ordinal)) ? best : null;

            var finishedNormally = kind == FindingKind.Runtime && outcome.Run is { ExitCode: 0 };
            var wentOn = kind == FindingKind.Runtime && WentOnPast(error, outcome.Run, chosen);

            Add(FindingFactory.FromError(error, kind, finishedNormally ? Severity.Warning : Severity.Error, Confidence.Certain, chosen, local) with
            {
                Title = kind != FindingKind.Runtime ? FindingFactory.TitleOf(error)
                    : wentOn && !finishedNormally ? $"It printed an error, and ended with exit code {outcome.Run?.ExitCode}: {error.Message}"
                    : RunTitle(error, outcome.Run),
                CarriedOn = wentOn && error.ExceptionType != JavaStackTraceParser.LauncherError,
                RanWith = kind == FindingKind.Runtime && launch.Spec is { } spec
                    ? new RunGiven(Path.GetFileName(launch.ShownFile ?? chosen), spec.ProgramArguments, spec.StandardInput)
                    : null,
            });

            return;
        }

        switch (outcome.Result)
        {
            // node --test ends with code 1 when a test failed, which its tests' own findings already say.
            case SessionResult.FailedSilently when outcome.Run is { } testRun && TestReport.ResultsIn(testRun.Lines.Select(line => line.Text)).Count > 0:
                break;

            case SessionResult.FailedSilently when outcome.Run?.Outcome != RunOutcome.Crashed:
                Add(new Finding
                {
                    Kind = FindingKind.Runtime,
                    Severity = Severity.Warning,
                    Confidence = Confidence.Possible,
                    File = chosen,
                    Title = outcome.Headline,
                    Explanation = outcome.Detail,
                    WhyItMatters = "A program that ends with a failing code is saying it did not finish its job. That is right when something " +
                                   "it needs is missing, and a mistake when nothing is.",
                    SuggestedFix = "If it needs arguments, input or a file, give them under the program and check it again. If it should have " +
                                   "finished, find the line that ends it - a System.exit, sys.exit or return from main - and the test that leads there.",
                    CorrectedExample = "",
                    RuleId = "ended-with-failure-code",
                });
                break;

            case SessionResult.FailedSilently:
                Add(new Finding
                {
                    Kind = FindingKind.Runtime,
                    Severity = Severity.Error,
                    Confidence = Confidence.Certain,
                    File = chosen,
                    Title = outcome.Headline,
                    Explanation = outcome.Detail,
                    WhyItMatters = "The program stops partway through, and nothing it was meant to do after that point happens.",
                    SuggestedFix = "Run it with a debugger, or add prints to find the last line that runs. For C and C++, look for a pointer " +
                                   "or index that goes out of bounds.",
                    CorrectedExample = "",
                    RuleId = "failed-silently",
                });
                break;

            case SessionResult.RanFine when outcome.Run?.Outcome == RunOutcome.TimedOut && RunsUntilStoppedOf(chosen) is { } runsOn:
                Note($"{Path.GetFileName(chosen)} is {runsOn.Is} - and such a program keeps running until {runsOn.Until}, so it was still " +
                     $"running when its time ran out, which is not by itself a sign of a mistake. What it did before then was checked; " +
                     $"{runsOn.Unchecked} was not.");
                break;

            case SessionResult.RanFine when outcome.Run?.Outcome == RunOutcome.TimedOut:
                Add(new Finding
                {
                    Kind = FindingKind.Runtime,
                    Severity = Severity.Warning,
                    Confidence = Confidence.Possible,
                    File = chosen,
                    Title = "It was still running when the time ran out",
                    Explanation = outcome.Spec is { } spec
                        ? $"It was still running after {spec.Timeout.TotalSeconds:0.#} seconds, when Axiom stopped it, and had printed no error."
                        : "It was still running when Axiom stopped it, and had printed no error.",
                    WhyItMatters = "A program that is meant to finish but never does has a loop that cannot end, or is waiting for input nobody gave it.",
                    SuggestedFix = "If it asks questions, type the answers into the input box. Otherwise look for a loop whose condition never changes.",
                    CorrectedExample = "",
                    RuleId = "timed-out",
                });
                break;
        }
    }

    private static string Summarise(SessionOutcome outcome, CompilerReport report, string chosen)
    {
        if (Sql.SqlProgram.IsSql(chosen) && outcome.Run is { } ranInSqlite) return (ranInSqlite.Explanation ?? "").TrimEnd('.');

        var warnings = report.Warnings.Count > 0 ? $", with {Count(report.Warnings.Count, "warning")}" : "";
        // Code its language's own check could not read before it ran - a note says why - is never said to build, or to have no
        // syntax error.
        var reads = report is { Checked: false, Problem: not null } ? "Not checked before it ran"
            : Path.GetExtension(chosen).ToLowerInvariant() is ".py" or ".pyw" or ".js" or ".mjs" or ".cjs" ? "No syntax errors" : "It builds";

        var lines = outcome.Run?.Lines.Select(line => line.Text).ToList() ?? [];
        var tests = TestReport.ResultsIn(lines);
        var framework = TestFrameworkOf(chosen);

        if (PytestWasMissing(lines)) return $"{reads}{warnings}; its tests are written for pytest, which is not installed for the Python it ran with";

        switch (framework == "pytest" ? PythonTests.PytestExitCode(lines) : null)
        {
            case PythonTests.PytestUsageError:
                return $"{reads}{warnings}, but pytest would not run its tests";
            case PythonTests.PytestInternalError:
                return $"{reads}{warnings}, but pytest itself failed while running its tests";
        }

        if (tests.Count > 0 || TestReport.TestsFound(lines) is 0)
        {
            // A unittest test is one test however many of its subtests fail, as unittest counts it; each of pytest's - each set
            // of parameters it is given - and each of JUnit's is its own.
            string TestOf(TestReport.TestResult test) => framework == "unittest" ? $"{test.ClassName}.{test.Method}" : $"{test.ClassName}.{test.Method}.{test.Name}";

            var failed = tests.Where(test => test.Status == "FAILED").Select(TestOf).Distinct(StringComparer.Ordinal).Count();
            var ran = tests.Where(test => test.Status is "SUCCESSFUL" or "FAILED").Select(TestOf).Distinct(StringComparer.Ordinal).Count();

            // Tests whose setting up failed never ran, so they are neither passes nor failures; cleaning up after tests that
            // ran is said apart from them.
            var notSetUp = tests.Any(test => test.Status == "SETUP-FAILED");
            var othersNotRun = notSetUp ? ", and setting up for others failed, so those did not run" : "";
            var notCleanedUp = tests.Any(test => test.Status == "TEARDOWN-FAILED") ? $"; cleaning up after {(ran == 1 ? "it" : "them")} failed" : "";

            if (PytestStoppedEarly(outcome, lines, framework))
            {
                var found = TestReport.TestsFound(lines) is { } count && count >= ran ? count : ran;
                return $"{reads}{warnings}; pytest stopped after {ran} of its {Count(found, "test")}{(failed > 0 ? $", {failed} of which failed" : "")}";
            }

            // doctest's tests are the examples in each docstring, which are called its doctests; a program's own checks are its
            // asserts, or - console.assert's - its checks.
            var testNoun = framework is "doctest" or "assert" ? framework : framework == NodeTests.ConsoleAssertName ? "check" : "test";

            return failed > 0 ? $"{reads}{warnings}; {failed} of {Count(ran, testNoun)} failed{othersNotRun}{notCleanedUp}"
                : ran > 0 && notSetUp ? $"{reads}{warnings}; {(ran == 1 ? "the test that ran passes" : $"the {ran} tests that ran pass")}{othersNotRun}{notCleanedUp}"
                : ran > 0 ? $"{reads}{warnings}, and {(ran == 1 ? $"its {testNoun} passes" : $"all {ran} of its {testNoun}s pass")}{notCleanedUp}"
                : notSetUp ? $"{reads}{warnings}, but setting up for its tests failed, so {framework} ran none of them"
                : $"{reads}{warnings}, but {framework} ran none of its tests";
        }

        return outcome.Result switch
        {
            SessionResult.CouldNotRun => "It could not be started",
            _ when outcome.Error is { } error && NotAMainPackage(error, chosen) => $"{reads}{warnings}; it is a package of functions, not a program, so there is nothing to run",
            _ when outcome.Error is { } error && NothingToRun(error, chosen) is not null => $"{reads}{warnings}; it has no main method to run",
            _ when outcome.Error is { } error && NoJavaFxToStartIt(error, chosen) is not null => $"{reads}{warnings}; Java would not start it without JavaFX",
            _ when outcome.Error is { } error && RefusedConnection.In(error) is { } refusal =>
                $"{reads}{warnings}, but it could not connect{(refusal.Address is { } address ? $" to {address}" : "")} when run",
            _ when outcome is { Error: { } error, Run.ExitCode: 0 } && CarriedOnPast.WhatItWas(error) is { } printed => $"{reads}{warnings}, and it runs to the end, but prints {printed} on the way",
            _ when outcome is { Error: { } error, Run: { } run } && WentOnPast(error, run, chosen) && CarriedOnPast.WhatItWas(error) is { } printed =>
                $"{reads}{warnings}, but it prints {printed} when run, and ends with exit code {run.ExitCode}",
            _ when outcome.Error is not null => $"{reads}{warnings}, but it stops with an error when run",
            SessionResult.FailedSilently when outcome.Run?.Outcome != RunOutcome.Crashed => $"{reads}{warnings}, but it stops with a failing exit code",
            SessionResult.FailedSilently => $"{reads}{warnings}, but it crashes when run",
            _ when outcome.Run?.Outcome == RunOutcome.TimedOut && RunsUntilStoppedOf(chosen) is { } runsOn =>
                $"{reads}{warnings}, and it was still running when its time ran out, as {runsOn.Like} does",
            _ when outcome.Run?.Outcome == RunOutcome.TimedOut => $"{reads}{warnings}, but it never finished",
            _ when DoctestExamplesFailed(outcome, chosen) is > 0 and var failedExamples =>
                $"{reads}{warnings}, and it runs to the end, but {(failedExamples == 1 ? "an example of its doctests" : $"{failedExamples} examples of its doctests")} failed",
            _ => $"{reads}{warnings}, and it runs to the end",
        };
    }

    /// <summary>How many examples of a Python program's doctests failed as it ran them itself, with doctest.testmod().</summary>
    private static int DoctestExamplesFailed(SessionOutcome outcome, string chosen) =>
        outcome.Run is { } run && IsPython(chosen) && PythonTests.FrameworkOf(chosen) == PythonTests.Framework.None
            ? DoctestReport.FailuresIn(run.Lines).Count
            : 0;

    private async Task<FixCandidate?> FixAsync(
        ParsedError error, IReadOnlyList<ParsedError> all, IReadOnlyList<CapturedLine> output, string? root, bool fromBuild, CancellationToken cancellationToken)
    {
        var context = new LocalFixContext
        {
            Error = error,
            Others = all.Where(e => !ReferenceEquals(e, error)).ToList(),
            Output = output,
            SourceRoot = root,
            FromBuild = fromBuild,
            Language = Language,
        };

        try
        {
            return (await LocalFixEngine.FindAsync(context, message => Log?.Invoke(message), cancellationToken))?.Candidate;
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Working out a fix for {error.Summary} failed: {ex.Message}");
            return null;
        }
    }

    private async Task<string> LogicLaneAsync(LaunchPlan launch, IReadOnlyList<string> files, Task<bool> builds, CancellationToken cancellationToken)
    {
        try
        {
            Progress?.Invoke(CheckLane.Logic, "Reading the code for logic mistakes...");

            var found = await CodeFindingsAsync(launch, files, cancellationToken);

            if (Expected is not { IsEmpty: false } expected || launch.ChosenFile is not { } chosen)
            {
                NotLookedFor(CoveragePart.Output, "Whether it prints the right answers: no expected output was given, so a wrong answer was looked for only " +
                                                  "in the code itself and in the functions Axiom could call with inputs of its own.");
                return found == 0 ? "No logic mistakes found in the code" : $"{Count(found, "possible mistake")} in the code";
            }

            Progress?.Invoke(CheckLane.Logic, "Waiting for it to build before checking what it prints...");

            if (!await builds)
            {
                Note("What it prints was not checked, because it has to build first. Fix the errors that stop it building, then check it again.");
                NotLookedFor(CoveragePart.Output, "What it prints, against what you said it should print: not compared, as it does not build.");
                return found == 0 ? "Output not checked - it does not build yet" : $"{Count(found, "possible mistake")}; output not checked";
            }

            var repair = new LogicRepair();
            repair.Log += message => Log?.Invoke(message);
            repair.Progress += message => Progress?.Invoke(CheckLane.Logic, message);

            var result = await repair.RunAsync(chosen, expected, launch.Spec!.Timeout, cancellationToken);

            if (result is null)
            {
                LookedFor(CoveragePart.Output, "What it printed, against what you said it should print: the same.");
                return found == 0 ? "It printed what you expected" : $"Printed what you expected; {Count(found, "possible mistake")} in the code";
            }

            foreach (var note in result.Notes) Note(note);

            var stopped = result.Mismatch.Ending != RunEnding.Finished;
            LookedFor(CoveragePart.Output, "What it printed, against what you said it should print: " +
                                           (stopped ? "it stopped before printing it" : "something else") +
                                           (result.Fix is not null ? ", and Axiom found the change that fixes it." : "."));

            if (stopped && result.Fix is null && SameRunAsTheCheck(expected.Runs[result.FailingRun - 1], launch))
            {
                // The run that stopped is the one the syntax check made too, which reports what stopped it; a finding that
                // only says it did not get as far as the expected output would be the same failure twice.
                Note($"What it prints could not be compared with what you expected: {result.Mismatch.Describe()}.");
                return "It stopped before printing what you expected";
            }

            Add(FindingFactory.FromWrongOutput(result, expected.Runs.Count, chosen, SourceFile.Read(chosen)));

            return (stopped, result.Fix is not null) switch
            {
                (true, true) => "It stopped before printing what you expected - Axiom found the change that fixes it",
                (true, false) => "It stopped before printing what you expected",
                (false, true) => "Wrong output - Axiom found the change that fixes it",
                _ => "Wrong output",
            };
        }
        finally
        {
            LaneFinished?.Invoke(CheckLane.Logic, "done");
        }
    }

    /// <summary>
    /// Reads the code for mistakes - its patterns, and what following every value through it shows - without compiling
    /// or running the program: a check that can follow every save without costing the program's time or its side effects.
    /// </summary>
    /// <remarks>
    /// What it skips is said rather than left out quietly: the report says the program was not compiled or run, and code
    /// that does not read as its language at all is noted, since otherwise the report would find no mistakes in it.
    /// </remarks>
    public async Task<CheckReport> CheckCodeAsync(LaunchPlan launch, CancellationToken cancellationToken = default)
    {
        // A notebook is written out again, so what is read is the notebook as it was saved, not as it was when picked.
        if (launch.PickedFile is { } picked && launch.ChosenFile is { } script && NotebookScript.Of(script) is not null)
            launch = TargetFactory.FromFile(picked, launch.Spec?.Timeout);

        // Reading the code runs nothing, so a program that cannot be run here - its compiler or its interpreter was not found, or
        // its Node.js does not run TypeScript - is read all the same.
        launch = launch.ForReadingTheCode;

        if (!launch.Ok || launch.Spec is null) return new CheckReport([], [launch.Problem ?? "That program cannot be read."], "Not checked", "Not checked", null);
        StartTiming();

        using var programsJdk = UseTheProgramsJdk(launch);
        using var programsNode = UseTheProgramsNode(launch);
        var found = launch.ChosenFile is { } chosen ? ProgramFiles.Read(chosen) : null;
        var files = found?.Files ?? [];
        _fileMap = found is not null && launch.ChosenFile is { } mapped ? ProgramFiles.UsesSaid(ProgramFiles.Uses(found), mapped) : [];
        _launch = launch;
        _cancellation = cancellationToken;
        _codeOnly = true;
        foreach (var note in NotesFirst) Note(note);
        if (launch.NotRunBecause is { } notRun)
            SayWhyItWasNotRun(notRun);
        else if (!launch.OnlyRead)
            NotLookedFor(CoveragePart.Running, "Building and running it: it was read as it was saved, not built or run, so a mistake only building or running it shows was not looked for.");
        NoteWhatANotebookIsCheckedAs();
        NoteFilesLeftOut(found, launch);
        string? asItsLanguageReads = null;

        try
        {
            if (ReadByItsLanguage && files.Count > 0)
                using (_stages.Time(CheckStages.BuildingAndRunning)) asItsLanguageReads = await ReadByItsLanguageAsync(launch, files, cancellationToken);
            using (_stages.Time(CheckStages.ReadingTheCode)) await CodeFindingsAsync(launch, files, cancellationToken);
            if (launch.OnlyRead)
                using (_stages.Time(CheckStages.DrawingThePage)) await DrawThePageAsync(launch, cancellationToken);
        }
        finally
        {
            _valuesFollowed.TrySetResult();
            LaneFinished?.Invoke(CheckLane.Logic, "done");
        }

        await FinishTryingFixesAsync();
        LinkWhatFixesRemove();
        using (_stages.Time(CheckStages.PreciseFixes)) await FindPreciseFixesAsync(files);
        LinkWhatCallsEachFinding();
        Progress?.Invoke(CheckLane.Logic, "Working out which findings matter most...");
        var measuring = _stages.Time(CheckStages.Measures);
        var changeHistory = await Analysis.Measures.FileChanges.ReadAsync(files, cancellationToken);
        var (criticality, criticalityOutOf, criticalityByFile, scored) =
            CriticalityNow(changeHistory, launch.ChosenFile, ran: false, started: null, Analysis.Measures.Criticality.ProgramNotRun);
        var (priority, priorityOutOf, criticalityMap) = PriorityAndHeatMapNow(changeHistory, launch.ChosenFile, ran: false, scored);
        measuring.Dispose();

        lock (_gate)
        {
            var fromCode = FoundInTheCode();
            var logicSummary = fromCode == 0 ? "No logic mistakes found in the code" : $"{Count(fromCode, "possible mistake")} in the code";
            if (_reusedFunctions > 0)
                logicSummary += $" - {_reusedFunctions} of {_reusedFunctions + _analysedFunctions} functions unchanged since the last check";

            var readAs = asItsLanguageReads ?? (launch.NotRunBecause is not null ? "Not compiled or run - it could not be run here, so it was read as it was saved"
                : !launch.OnlyRead ? "Not compiled or run - read as it was saved"
                : _pageDrawn ? "Drawn in a browser at four sizes - nothing fetched from the internet"
                : "Not opened in a browser - read as it was saved");
            return new CheckReport(Sorted(_findings), [.. _notes], readAs, logicSummary, null)
            {
                Recognised = _recognised, FileMap = _fileMap, Proofs = _proofs, Complexity = _complexity, Coverage = CoverageNow(), ReliedOn = _reliedOn,
                OftenChanged = changeHistory?.Said ?? [], Criticality = criticality, CriticalityOutOf = criticalityOutOf,
                CriticalityByFile = criticalityByFile, CriticalityMap = criticalityMap, Suspicion = SuspicionNow(launch.ChosenFile),
                Escalation = EscalationNow(launch.ChosenFile), Priority = priority, PriorityOutOf = priorityOutOf, Size = SizeOf(files),
                VisualChanges = _visualChanges, Reach = _reach, Profile = _stages.Finish(),
            };
        }
    }

    /// <summary>
    /// What the program's own language says stops it starting, each with its fix, and what that comes to in a few words. Nothing of
    /// the program is run, nor is a copy a fix is tried in.
    /// </summary>
    private async Task<string?> ReadByItsLanguageAsync(LaunchPlan launch, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        var chosen = launch.ChosenFile!;
        Progress?.Invoke(CheckLane.Syntax, "Reading the code...");
        var report = await CompilerDiagnostics.CollectAsync(launch, files, Language, LineCaptured, Log, cancellationToken);
        if (report.Problem is { } problem) Note(problem);
        if (!report.Checked) return null;

        await ForEachAsync(report.Errors.Take(MostErrorsFixed), async error =>
        {
            var fix = await FixAsync(error, report.Errors, report.Output, launch.SourceFolder ?? Path.GetDirectoryName(chosen), fromBuild: true, cancellationToken);
            Add(FindingFactory.FromError(error, FindingKind.Syntax, Severity.Error, Confidence.Certain, chosen, fix));
        }, cancellationToken);

        var summary = report.Errors.Count == 0 ? "No errors; it was not run" : $"{Count(report.Errors.Count, "error")} {(report.Errors.Count == 1 ? "stops" : "stop")} it starting; it was not run";
        LaneFinished?.Invoke(CheckLane.Syntax, summary);
        return summary;
    }

    /// <summary>
    /// Waits for the fixes being tried - those compared, run in copies and read again - to settle, so the report says what was
    /// established of each, timed as one stage.
    /// </summary>
    private async Task FinishTryingFixesAsync()
    {
        using var trying = _stages.Time(CheckStages.TryingFixes);
        await SettleFixStepsAsync();
        Task[] finishing;
        lock (_gate) finishing = [.. _runningInCopies];
        await Task.WhenAll(finishing);
    }

    /// <summary>Whether a file is a Java file larger than Axiom reads whole, and builds and runs: one it reads in parts.</summary>
    private static bool TooLargeToBuild(string file)
    {
        if (!file.EndsWith(".java", StringComparison.OrdinalIgnoreCase)) return false;
        try { return new FileInfo(file).Length > SourceFile.LargestRead; }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The logic patterns and the analyses, together: everything a check finds from the code alone.</summary>
    private async Task<int> CodeFindingsAsync(LaunchPlan launch, IReadOnlyList<string> allFiles, CancellationToken cancellationToken)
    {
        var found = 0;

        // A Java or Python file too large to read whole on this computer is read in parts, beside the files read whole.
        var inParts = allFiles.Where(file => Analysis.Partitioning.PartitionedAnalysis.ReadsInParts(file, LargeFiles)).ToList();
        IReadOnlyList<string> files = inParts.Count == 0 ? allFiles : [.. allFiles.Except(inParts, StringComparer.OrdinalIgnoreCase)];
        var readingInParts = ReadInPartsAsync(launch, inParts, cancellationToken);

        NoteFilesTooLargeToRead(files);
        var sourcesRead = files.Select(SourceFile.Read).OfType<SourceFile>().ToList();
        List<(SourceFile Source, LogicScan Scan)> scans;
        using (_stages.Time(CheckStages.LogicChecks, CheckStages.ReadingTheCode))
        {
            scans = sourcesRead.Select(source => (Source: source, Scan: LogicPatterns.ScanCounted(source, Log, LargeFiles, cancellationToken,
                (ended, total) =>
                {
                    Progress?.Invoke(CheckLane.Logic, $"Reading {Path.GetFileName(source.Path)} for logic mistakes: {ended} of {total} checks done...");
                    WorkCounted?.Invoke(new CountedWork($"Reading {Path.GetFileName(source.Path)} for logic mistakes", "check", "checks", ended, total));
                }))).ToList();
        }

        KeepLogicScans(scans);
        var patterns = scans.SelectMany(scanned => scanned.Scan.Findings.Select(finding => (Source: scanned.Source, Finding: finding))).ToList();

        var analysed = _stages.TimeAsync(CheckStages.FollowingValues, () => AnalyseAsync(launch, files, cancellationToken), CheckStages.ReadingTheCode);
        var importsInACircle = ImportsInACircleAsync(launch, files, cancellationToken);

        // A site's pages and stylesheets read together: an address naming a file that is not there, a class no page uses.
        foreach (var acrossFiles in Web.SiteChecks.Check(sourcesRead))
        {
            AddFoundInTheCode(FindingFactory.FromAnalysis(acrossFiles));
            Interlocked.Increment(ref found);
        }

        // An app's components read together: React components written twice, files importing each other in a circle, and
        // Angular components given one selector.
        foreach (var acrossComponents in Web.ComponentChecks.Check(sourcesRead))
        {
            AddFoundInTheCode(FindingFactory.FromAnalysis(acrossComponents));
            Interlocked.Increment(ref found);
        }

        // How someone moves through the site the page checked is in, from its pages' links.
        if (launch.ChosenFile is { } chosenPage && Web.WebSources.IsHtml(chosenPage))
        {
            var navigation = Web.SiteNavigation.Check(chosenPage);
            foreach (var navigationFinding in navigation.Findings)
            {
                AddFoundInTheCode(FindingFactory.FromAnalysis(navigationFinding));
                Interlocked.Increment(ref found);
            }

            var siteFolder = string.Equals(navigation.SiteFolder, Path.GetDirectoryName(Path.GetFullPath(chosenPage)), StringComparison.OrdinalIgnoreCase)
                ? "its folder"
                : $"`{Path.GetFileName(navigation.SiteFolder)}`, the folder holding the pages it links to,";
            LookedFor(CoveragePart.LogicChecks, $"How the site is moved through: the links of {navigation.PagesRead} {(navigation.PagesRead == 1 ? "page" : "pages")} in {siteFolder} " +
                                                $"read, from `{Path.GetFileName(navigation.StartPage)}` - pages no link reaches, pages {Web.SiteNavigation.DeepFrom} clicks deep or more, " +
                                                "links to a missing part, links and forms that go nowhere, pages named differently in its navigation, and pages with no link out." +
                                                (navigation.PagesLeftOut ? $" Only the first {Web.SiteNavigation.MostPages} pages were read." : ""));
            NotLookedFor(CoveragePart.LogicChecks, "Links a script makes, or pages a script moves to: only links written in the pages were read.");
        }

        if (Web.SiteChecks.ColoursCounted(sourcesRead) is { } coloursCounted) Note(coloursCounted);
        foreach (var designValuesCounted in Web.SiteChecks.DesignValuesCounted(sourcesRead)) Note(designValuesCounted);

        using (_stages.Time(CheckStages.CheckingPatternFixes, CheckStages.ReadingTheCode))
        {
            const string checkingPatterns = "Checking that the logic checks' changes compile";
            var patternsChecked = 0;
            await ForEachAsync(patterns, async item =>
            {
                var (checkedBy, compiles, verified) = await CheckPatternFixAsync(item.Source, item.Finding.Fix, cancellationToken);
                AddFoundInTheCode(FindingFactory.FromPattern(item.Finding, item.Source, checkedBy, compiles) with { Verified = verified });
                Interlocked.Increment(ref found);
                WorkCounted?.Invoke(new CountedWork(checkingPatterns, "finding", "findings", Interlocked.Increment(ref patternsChecked), patterns.Count));
            }, cancellationToken);
        }

        // A first choice of the fixes to try, while the analyses go on: what it starts is kept only if the last one is the same.
        ChooseFixSteps();
        found += await analysed + await importsInACircle;

        // What the parts showed of the code - its recognised algorithms, its most complex functions - joins what the whole files did.
        foreach (var read in await readingInParts)
        {
            found += read.Findings.Count + read.Problems.Count;
            lock (_gate)
            {
                _recognised = [.. _recognised, .. read.Recognised];
                _complexity = [.. _complexity, .. read.MostComplex];
            }
        }

        return found;
    }

    /// <summary>
    /// Reads each Java or Python file too large to read whole in parts - every line of it, a part at a time, with every logic check and
    /// analysis - and reports what each part found at the file's own lines, with what was and was not looked for.
    /// </summary>
    private async Task<IReadOnlyList<Analysis.Partitioning.PartsRead>> ReadInPartsAsync(LaunchPlan launch, IReadOnlyList<string> inParts, CancellationToken cancellationToken)
    {
        var allRead = new List<Analysis.Partitioning.PartsRead>();
        foreach (var file in inParts)
        {
            var name = Path.GetFileName(file);
            if (Analysis.Partitioning.PartitionedAnalysis.ReaderFor(file, PythonInterpreter(launch)) is not { } reader)
            {
                var needed = file.EndsWith(".java", StringComparison.OrdinalIgnoreCase) ? "Java's own parser, and no JDK" : "Python's own parser, and no Python";
                Note($"{name} is read in parts by {needed} was found on this computer, so it could not be read.");
                NotLookedFor(CoveragePart.Files, $"{name}: read in parts by {needed} was found on this computer, so it was not read.");
                continue;
            }

            try
            {
                Analysis.Partitioning.PartsRead read;
                var fixCompiles = new PartsFixCompiles();
                using (_stages.Time(Analysis.Partitioning.PartitionedAnalysis.Stages.ReadingInParts, CheckStages.ReadingTheCode, name))
                {
                    // The whole file, read once for all of its findings - each is said with its line and the lines round it,
                    // and its change compiled in a copy of the whole file - rather than read again, every byte, for each. Not
                    // read at all where a part compiles alone: its findings are quoted from it, and compiled in it.
                    var wholeFile = new Lazy<SourceFile?>(() => reader.PartsCompileAlone ? null : SourceFile.Read(file), LazyThreadSafetyMode.ExecutionAndPublication);
                    read = await Analysis.Partitioning.PartitionedAnalysis.ReadAsync(file, LargeFiles, reader, Path.Combine(DataFolder.Root, "parts"),
                        (found, token) => ReportPartFindingAsync(found, reader, wholeFile.Value, fixCompiles, token), said => Progress?.Invoke(CheckLane.Logic, said), Log,
                        cancellationToken, _stages, progressed =>
                        {
                            ReadingProgressed?.Invoke(progressed);
                            WorkCounted?.Invoke(new CountedWork($"Reading {Path.GetFileName(progressed.File)} in parts", "line", "lines", progressed.LinesAnalysed, progressed.Lines));
                        });
                }

                using (_stages.Time(CheckStages.AddingPartsFindings, CheckStages.ReadingTheCode))
                {
                    lock (_gate) _rulesFoundInTheCode.UnionWith(read.Findings.Select(partFinding => partFinding.RuleId));
                    AddAll(read.Findings.Concat(read.Problems.Select(problem => ParserProblemFinding(file, reader, problem))));
                }
                LookedFor(CoveragePart.Files, read.FilesSaid);
                foreach (var said in read.LogicChecksSaid) LookedFor(CoveragePart.LogicChecks, said);
                foreach (var said in read.ValuesSaid) LookedFor(CoveragePart.Values, said);
                foreach (var said in read.NotFollowedSaid) NotLookedFor(CoveragePart.Values, said);
                LookedFor(CoveragePart.Proofs, read.ProofsSaid);
                NotLookedFor(CoveragePart.Values, $"What each fix in {name} changes, and which other mistakes it removes: both are worked out by reading the whole " +
                                                  "file with the fix made beside it as it is, which needs the memory reading it in parts saves, so neither was.");
                Note($"{name} was read in {Count(read.Parts, "part")}, every one of its {read.Lines:N0} lines, in {TimeSaid(read.Took)}, {read.PlanSaid}" +
                     (read.PartsFromBefore > 0 ? $", {read.PartsFromBefore:N0} of the parts taken from the check stopped part way before" : "") +
                     (read.ReadingTook > TimeSpan.Zero
                         ? $"; up to {read.RunsAtOnce} runs of parts were read at once, busy {read.RunsBusyShare:P0} of the time they could have been"
                         : "") +
                     (read.GovernorSaid.Length > 0 ? $"; {read.GovernorSaid}" : "") +
                     fixCompiles.Said(read.FixCompilesAtOnce) + ".");
                allRead.Add(read);
            }
            catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
            {
                Log?.Invoke($"Reading {name} in parts stopped early: {ex.Message}");
                NotLookedFor(CoveragePart.Values, $"Reading {name} in parts: it stopped early - {ex.Message.TrimEnd('.')}. What its finished parts found is kept, " +
                                                  "and a check of it again goes on from them.");
            }
        }

        return allRead;
    }

    /// <summary>
    /// A part's finding as the report says it: for a file small enough to read whole, quoted from the file and its change
    /// compiled in a copy of it, as any finding's is; for a larger one, quoted from the part, its change shown but not compiled -
    /// or, in a language whose parts compile alone, compiled in a copy of the part, whatever the file's size.
    /// </summary>
    private async Task<Finding> ReportPartFindingAsync(
        Analysis.Partitioning.PartFinding found, Analysis.Partitioning.PartsReader reader, SourceFile? wholeFile, PartsFixCompiles fixCompiles, CancellationToken cancellationToken)
    {
        if (reader.PartsCompileAlone)
        {
            var (inPart, saidOfPart, verifiedInPart) = await CheckFixInItsPartAsync(found, fixCompiles, cancellationToken);
            var madeInPart = found.Logic is { } logicInPart
                ? FindingFactory.FromPattern(logicInPart, found.Window, inPart, saidOfPart)
                : FindingFactory.FromAnalysis(found.Analysis!, found.Window, inPart, saidOfPart);
            if (found.ComesWithAChange) madeInPart = madeInPart with { Verified = verifiedInPart };
            KeepCodeAround(madeInPart, found.CodeAround);
            return madeInPart;
        }

        if (wholeFile is not { } whole) return await Analysis.Partitioning.PartitionedAnalysis.ReportedUncompiled(found, cancellationToken);

        Finding made;
        if (found.Logic is { } logic)
        {
            var (checkedBy, compiles, verified) = await CheckPatternFixAsync(whole, logic.Fix, cancellationToken, fixCompiles);
            made = FindingFactory.FromPattern(logic, whole, checkedBy, compiles) with { Verified = verified };
        }
        else if (found.Analysis!.Fix is not { } fix)
        {
            made = FindingFactory.FromAnalysis(found.Analysis, whole);
        }
        else
        {
            var (fixCheckedBy, fixIsValidCode, fixVerified) = await CheckPatternFixAsync(whole, fix, cancellationToken, fixCompiles);
            made = FindingFactory.FromAnalysis(found.Analysis, whole, fixCheckedBy, fixIsValidCode) with { Verified = fixVerified };
        }

        KeepCodeAround(made, found.CodeAround);
        return made;
    }

    /// <summary>
    /// Compiles a copy of the part a finding was made in with its change made there - the part's own lines, with the lines of
    /// the file written round them - and says of which lines it was a copy.
    /// </summary>
    private async Task<(string? CheckedBy, bool Compiles, Verification Verified)> CheckFixInItsPartAsync(
        Analysis.Partitioning.PartFinding found, PartsFixCompiles fixCompiles, CancellationToken cancellationToken)
    {
        if ((found.Logic?.Fix ?? found.Analysis?.Fix) is not { } fix) return (null, false, Verification.NotTested);

        var part = found.Part;
        var written = new SourceFile { Path = part.File, Lines = part.Written() };
        var copied = part.OwnLines.Count == written.Count ? Path.GetFileName(part.File) : $"lines {part.FirstLine:N0} to {part.LastLine:N0} of {Path.GetFileName(part.File)}";
        fixCompiles.CountedInItsPart();
        return await CheckPatternFixAsync(written, fix with { StartLine = part.WrittenLineOf(fix.StartLine) }, cancellationToken, copied: copied);
    }

    /// <summary>
    /// The part's reading of the method round each of the findings of files read in parts that the fix engine could come to
    /// first, by their ids: in the report's order - the most serious, then the earliest - as many as a deep check's fix engine
    /// examines, four times over for those it passes by. The rest are let go of, so the memory they take has a limit.
    /// </summary>
    private readonly List<(Finding Finding, IrProgram Code)> _codeAroundFirst = [];

    private int MostCodeAroundKept => CheckLimits.Deep.FixesFollowed * CheckLimits.DeepMultiple;

    private void KeepCodeAround(Finding finding, IrProgram? code)
    {
        if (code is null) return;
        lock (_gate)
        {
            _codeAroundFirst.Add((finding, code));
            if (_codeAroundFirst.Count <= 2 * MostCodeAroundKept) return;

            var first = InFixOrder(_codeAroundFirst.Select(kept => kept.Finding)).Take(MostCodeAroundKept).Select(kept => kept.Id).ToHashSet(StringComparer.Ordinal);
            _codeAroundFirst.RemoveAll(kept => !first.Contains(kept.Finding.Id));
        }
    }

    /// <summary>The kept reading of the method round a finding of a file read in parts; null for any other.</summary>
    private IrProgram? CodeAroundOf(Finding finding)
    {
        lock (_gate)
        {
            foreach (var (keptFinding, code) in _codeAroundFirst)
                if (keptFinding.Id == finding.Id) return code;
            return null;
        }
    }

    /// <summary>
    /// A mistake a language's own parser found in a part of a file, at the file's own line, said as javac or Python says it and
    /// read as the syntax lane reads what they say.
    /// </summary>
    private Finding ParserProblemFinding(string file, Analysis.Partitioning.PartsReader reader, Analysis.Partitioning.PartProblem problem)
    {
        string[] asItsLanguageSaysIt = reader is Analysis.Partitioning.PythonPartsReader
            ? [$"  File \"{file}\", line {problem.Line}", problem.Message]
            : [$"{file}:{problem.Line}: error: {problem.Message}"];
        IReadOnlyList<CapturedLine> said = [.. asItsLanguageSaysIt.Select((line, index) => new CapturedLine(index, StreamKind.StdErr, line, TimeSpan.Zero))];
        if (new ParserRegistry().Parse(said) is { } parsed)
            return FindingFactory.FromError(parsed, FindingKind.Syntax, Severity.Error, Confidence.Certain, file);

        return new Finding
        {
            Kind = FindingKind.Syntax, Severity = Severity.Error, Confidence = Confidence.Certain, File = file, Line = problem.Line,
            Title = problem.Message, Explanation = $"{reader.Parser}: {problem.Message}.", Found = problem.Message,
            WhyItMatters = $"{reader.Language} cannot build a program from code it cannot read.", SuggestedFix = $"Line {problem.Line}: {problem.Message}.",
            CorrectedExample = "", RuleId = $"{reader.Language.ToLowerInvariant()}-parse-error",
        };
    }

    /// <summary>
    /// For a Python program run as a script, its imports played out from the file that is run, as Python runs them: the
    /// import where they go round in a circle and stop the program, said with each import on the way to it.
    /// </summary>
    private async Task<int> ImportsInACircleAsync(LaunchPlan launch, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        if (launch.ChosenFile is not { } runFile || NotebookScript.Of(runFile) is not null) return 0;

        try
        {
            AnalysisFinding? inACircle = null;

            // A file of tests is imported by its runner rather than run, and a notebook's cells are run as one script of FixFinder's.
            if (runFile.EndsWith(".py", StringComparison.OrdinalIgnoreCase) && PythonTests.FrameworkOf(runFile) == PythonTests.Framework.None &&
                PythonInterpreter(launch) is { } python)
                inACircle = await PythonImportOrder.CheckAsync(runFile, files, python, cancellationToken);

            // A CommonJS program's requires, which Node runs in the same way but never starts the file that is run again.
            if (Path.GetExtension(runFile).ToLowerInvariant() is ".js" or ".cjs" && !NodeTests.AreItsTests(runFile))
                inACircle = await JavaScriptRequireOrder.CheckAsync(runFile, files, cancellationToken);

            if (inACircle is null) return 0;
            AddFoundInTheCode(FindingFactory.FromAnalysis(inACircle));
            return 1;
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            Log?.Invoke($"Playing out the program's imports stopped early: {ex.Message}");
            return 0;
        }
    }

    /// <summary>
    /// When the run printed Node's own warning about a name a circle of requires left out - Accessing non-existent property
    /// 'TAX_RATE' of module exports inside circular dependency - the finding that worked out that name is confirmed by it.
    /// </summary>
    private void ConfirmCircularRequires(SessionOutcome? outcome)
    {
        if (outcome?.Run is not { } run) return;
        var warned = run.Lines.Select(line => NodeCircularWarning().Match(line.Text)).Where(match => match.Success)
            .Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        if (warned.Count == 0) return;

        lock (_gate)
        {
            for (var index = 0; index < _findings.Count; index++)
            {
                if (_findings[index] is not { RuleId: PythonImportOrder.CheckId, Confirmation: null, Found: { } found } circle ||
                    Path.GetExtension(circle.File).ToLowerInvariant() is not (".js" or ".cjs")) continue;
                if (warned.FirstOrDefault(name => found.Contains($" {name} ", StringComparison.Ordinal) || found.Contains($".{name} ", StringComparison.Ordinal)) is not { } name) continue;

                _findings[index] = circle with
                {
                    Confidence = Confidence.Certain,
                    Confirmation = $"run as it is, Node warned: Accessing non-existent property '{name}' of module exports inside circular dependency",
                };
            }
        }
    }

    [GeneratedRegex(@"Warning: Accessing non-existent property '(?<name>[^']+)' of module exports inside circular dependency")]
    private static partial Regex NodeCircularWarning();

    /// <summary>
    /// Says which of the program's files are too large for their code to be read - generated, minified or data, as a rule -
    /// so that a report with no logic mistake in them is not taken to mean they were looked through.
    /// </summary>
    private void NoteFilesTooLargeToRead(IReadOnlyList<string> files)
    {
        foreach (var file in files)
        {
            long size;
            try
            {
                size = new FileInfo(file).Length;
            }
            catch (Exception reading) when (reading is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (size <= SourceFile.LargestRead) continue;
            Note($"{Path.GetFileName(file)} is {size / 1048576.0:0.0} MB, more than the {SourceFile.LargestRead / 1048576} MB of code Axiom reads in one " +
                 "file, so the logic checks did not read it and no fix can be worked out in it.");
            NotLookedFor(CoveragePart.Files, $"{Path.GetFileName(file)}: {size / 1048576.0:0.0} MB, more than the {SourceFile.LargestRead / 1048576} MB of code " +
                                             "Axiom reads in one file, so no logic check read it.");
        }
    }

    /// <summary>Follows every value through the program, and then lets a large file's readings for its fixes begin.</summary>
    private async Task<int> AnalyseAsync(LaunchPlan launch, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        try
        {
            return await FollowEveryValueAsync(launch, files, cancellationToken);
        }
        finally
        {
            _valuesFollowed.TrySetResult();
        }
    }

    /// <summary>Follows every value through the program - abstract interpretation - for the languages it can read so far.</summary>
    private async Task<int> FollowEveryValueAsync(LaunchPlan launch, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        if (files.Count == 0) return 0;

        // The step being counted, so that one an error ends is not shown as still going.
        CountedWork? counting = null;
        try
        {
            var reading = ReadProgramAsync(launch, files, cancellationToken);
            if (reading is null)
            {
                NotLookedFor(CoveragePart.Values, NoValueReaderFor(files));
                return 0;
            }

            Progress?.Invoke(CheckLane.Logic, "Following every value through the code...");
            var program = await reading;

            // A reader that could not run read nothing, so finding no mistake there says nothing about the code.
            if (program.NotRead is { } notRead)
            {
                Note($"Axiom could not follow the values through the code, so it was checked against the logic patterns alone: {notRead.TrimEnd('.')}.");
                NotLookedFor(CoveragePart.Values, $"Following every value through the code: it could not be read - {notRead.TrimEnd('.')}.");
                return 0;
            }

            foreach (var problem in program.Problems) Log?.Invoke($"Following the values skipped {problem}");
            KeepCallGraph(program, launch.ChosenFile);
            if (program.Problems.Count > 0)
                NotLookedFor(CoveragePart.Values, $"Following every value through the code: {(program.Problems.Count == 1 ? "a part of it" : $"{program.Problems.Count} parts of it")} " +
                                                  $"could not be read, so {(program.Problems.Count == 1 ? "was" : "were")} not followed - {program.Problems[0].TrimEnd('.')}.");

            // A full check compiles or runs the program and reports such a problem with its fix; reading the code alone
            // would otherwise just find nothing in the part it could not read.
            if (_codeOnly && program.Problems.Count > 0)
            {
                Note($"Part of the code could not be read, so it was not checked: {program.Problems[0]}. " +
                     "Check it with its language to compile or run it, which reports the mistake with a fix.");
            }

            // The contracts the program declares explicitly - icontract, deal, JML, Code Contracts - read once: every call is
            // checked against their requirements, and every property they state is proven or broken below.
            var programText = new SourceText();
            var declared = Analysis.Proofs.ExplicitContracts.Read(program, programText);
            var following = new PathFollowing
            {
                MostWork = LargeFiles.MaxSolverWork, Stop = cancellationToken,
                Counted = (step, done, total) => WorkCounted?.Invoke(counting = new CountedWork(step, "function", "functions", done, total)),
            };
            var findings = AbstractChecks.Run(program, programText, Cache, following, declared);
            if (following.AnythingLeft)
                NotLookedFor(CoveragePart.Values, Coverage.PathsNotFollowedSaid(following.Functions, following.NotFollowedForWork, following.NotFollowedForTime,
                    following.SearchesStoppedForTime, following.MostWork, following.StoppedAtShareForWork, following.StoppedAtShareForTime));
            if (Coverage.DeepAnalysisSaid(following, program, files) is { } deep) LookedFor(CoveragePart.Values, deep);
            lock (_gate) _reach = AnalysisReach.Of(following);
            if (Analysis.Proofs.OutsideCalls.Said(Analysis.Proofs.OutsideCalls.Of(program)) is { } outside) NotLookedFor(CoveragePart.Values, outside);

            // Formal verification: each assert, and each property a declared contract states, proven, broken with inputs that
            // show it, or said to be neither - with what it rests on, and every question the solver was asked.
            Progress?.Invoke(CheckLane.Logic, "Checking the properties the code states...");
            var proven = Analysis.Proofs.PropertyProver.Prove(program, programText, declared, Analysis.Proofs.ExternalSolver.OnThisComputer,
                Analysis.Measures.Escalation.FunctionsAtProofBeforeAnyRun(program, findings));
            lock (_gate) _proofs = proven.Proofs;
            findings = [.. findings, .. proven.Findings];
            LookedFor(CoveragePart.Proofs, Analysis.Proofs.PropertyProver.CoverageSaid(proven));

            // Functions written twice - the same lines but for their own names - with one in the file that was chosen; and
            // classes of 250 methods or more in it.
            findings = [.. findings, .. DuplicateFunctions.Find(program, launch.ChosenFile), .. ClassTooBig.Find(program, launch.ChosenFile)];

            // What the code looks like it is meant to do, read from the same code: a binary search, a bubble sort.
            _recognised = Analysis.Recognition.AlgorithmRecognition.Of(program);

            // How complex each function of the file checked is, from the same reading: its ifs, loops, cases and the rest.
            _complexity = Analysis.Measures.Complexity.MostComplex(program, launch.ChosenFile);
            if (Cache is { LastRun: { Reused: > 0 } run })
            {
                Log?.Invoke($"{Count(run.Reused, "function")} had not changed since the last check, so what was found in them then was used again; " +
                            $"{Count(run.Analysed, "function")} analysed afresh.");
                _reusedFunctions = run.Reused;
                _analysedFunctions = run.Analysed;
            }

            // One input for each way through the program that what is typed decides, run to show what each way does, and one at
            // each edge between two ways - one below or above an answer, where the way changes - for a program run on its own,
            // not one with a window or a server, which a run that waits for nobody would not show. A Java, Kotlin or C# program is tried
            // once it has built - the syntax lane builds it while this one reads it.
            if (!_codeOnly && program.Language is SourceLanguage.Python or SourceLanguage.Java or SourceLanguage.Kotlin or SourceLanguage.CSharp && launch.ChosenFile is { } chosen && launch.Spec is { } spec &&
                NotebookScript.Of(chosen) is null && RunsUntilStoppedOf(chosen) is null &&
                Analysis.Dynamic.InputsToTry.WaysAndEdgesFor(program, chosen) is { Ways.Count: > 0 } waysAndEdges &&
                (program.Language == SourceLanguage.Python || await _built))
            {
                Progress?.Invoke(CheckLane.Logic, "Trying an input for each way through the program...");
                _tried = await Analysis.Dynamic.InputsToTry.TryAsync(spec, waysAndEdges.Ways, cancellationToken, waysAndEdges.Edges);
            }

            // The failing inputs kept from earlier checks of the program are run again, each to see whether the mistake a run
            // once showed is still there, before this check's own runs add to them.
            var ranAgain = Array.Empty<RanAgain>();
            if (!_codeOnly && program.Language == SourceLanguage.Python && Failures is { } library && launch.ChosenFile is { } keptFor &&
                PythonInterpreter(launch) is { } keptRunner && library.Of(keptFor) is { Count: > 0 } keptBefore)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the failing inputs kept from earlier checks again...");
                ranAgain = await RunsAtOnce.EachAsync(keptBefore, kept => Confirmation.RunAgainAsync(kept, program, keptRunner, cancellationToken), cancellationToken);
                _ranAgain = [.. ranAgain.Select(again => again.Said)];
            }

            // Confirming runs the program's own functions, which a check of the code alone never does.
            var failedNow = new List<KeptFailure>();
            if (!_codeOnly && program.Language == SourceLanguage.Python && PythonInterpreter(launch) is { } python && findings.Any(f => f.WitnessValues is { Count: > 0 }))
            {
                Progress?.Invoke(CheckLane.Logic, "Running the code with the inputs that should break it...");
                var (runFirst, mostRuns) = RunsFor(program, findings, Confirmation.Runnable);
                findings = await Confirmation.ConfirmAsync(findings, python, cancellationToken, runFirst, mostRuns,
                    keep: failed => failedNow.Add(failed with { Program = launch.ChosenFile ?? failed.File }));
            }

            // What if a function that can give back None did: the program is run again with one of its values made None, for a
            // program run on its own, not one with a window or a server, nor one given arguments, which the run would not have.
            if (!_codeOnly && WhatIfNone.CanAsk(program.Language) && launch.ChosenFile is { } triedFile && launch.Spec is { ProgramArguments.Length: 0 } triedSpec &&
                NotebookScript.Of(triedFile) is null && RunsUntilStoppedOf(triedFile) is null && PythonInterpreter(launch) is { } triedPython)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the program with None in place of what its functions gave back...");
                _whatIf = await WhatIfNone.TryAsync(triedPython, triedFile, triedSpec.StandardInput ?? "", cancellationToken);
            }

            lock (_gate) _failedNow = [.. failedNow];
            var nowRunToTheirEnd = ranAgain.Where(again => again.Outcome == RunAgainOutcome.RunsToItsEnd).Select(again => again.Kept).ToList();
            if (Failures is { } keeping && (failedNow.Count > 0 || nowRunToTheirEnd.Count > 0)) keeping.Update(failedNow, nowRunToTheirEnd);

            // A Java method is called the same way, from a small class compiled beside a copy of its file.
            if (!_codeOnly && program.Language == SourceLanguage.Java && findings.Any(f => f.WitnessValues is { Count: > 0 }) &&
                Analysis.Frontends.JavaFrontend.FindTools(launch.ChosenFile) is { } javaTools)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the code with the inputs that should break it...");
                var (runFirst, mostRuns) = RunsFor(program, findings, Analysis.Dynamic.JavaConfirmation.Runnable);
                findings = await Analysis.Dynamic.JavaConfirmation.ConfirmAsync(findings, program, javaTools.Javac, javaTools.Java, cancellationToken,
                    runFirst, mostRuns);
                var confirmedIn = program;
                lock (_gate) _callAgain = (confirmed, changes, stop) => Analysis.Dynamic.JavaConfirmation.CallAgainAsync(confirmed, confirmedIn, changes, javaTools.Javac, javaTools.Java, stop);
            }

            // A Go function is called from a small file built beside a copy of its own, its panic recovered.
            if (!_codeOnly && program.Language == SourceLanguage.Go && findings.Any(f => f.WitnessValues is { Count: > 0 }) &&
                launch.ChosenFile is { } goFile && Analysis.Frontends.GoFrontend.FindGo(goFile) is { } go)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the code with the inputs that should break it...");
                var (runFirst, mostRuns) = RunsFor(program, findings, Analysis.Dynamic.GoConfirmation.Runnable);
                findings = await Analysis.Dynamic.GoConfirmation.ConfirmAsync(findings, program, go, cancellationToken, runFirst, mostRuns);
                var confirmedIn = program;
                lock (_gate) _callAgain = (confirmed, changes, stop) => Analysis.Dynamic.GoConfirmation.CallAgainAsync(confirmed, confirmedIn, changes, go, stop);
            }

            // A JavaScript function is called from the end of a copy of its file that keeps only the file's definitions.
            if (!_codeOnly && program.Language == SourceLanguage.JavaScript && findings.Any(f => f.WitnessValues is { Count: > 0 }) && NodeOf(launch) is { } node)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the code with the inputs that should break it...");
                var (runFirst, mostRuns) = RunsFor(program, findings, Analysis.Dynamic.JavaScriptConfirmation.Runnable);
                findings = await Analysis.Dynamic.JavaScriptConfirmation.ConfirmAsync(findings, program, node, cancellationToken, runFirst,
                    mostRuns);
                var confirmedIn = program;
                lock (_gate) _callAgain = (confirmed, changes, stop) => Analysis.Dynamic.JavaScriptConfirmation.CallAgainAsync(confirmed, confirmedIn, changes, node, stop);
            }

            // A PowerShell function is called in a copy of its file that keeps only the file's functions, where all it does is work out values.
            if (!_codeOnly && program.Language == SourceLanguage.PowerShell && findings.Any(f => f.WitnessValues is { Count: > 0 }) &&
                PowerShellFrontend.FindPowerShell() is { } powerShell)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the code with the inputs that should break it...");
                var (runFirst, mostRuns) = RunsFor(program, findings, Analysis.Dynamic.PowerShellConfirmation.Runnable);
                findings = await Analysis.Dynamic.PowerShellConfirmation.ConfirmAsync(findings, program, powerShell, cancellationToken, runFirst, mostRuns);
                var confirmedIn = program;
                lock (_gate) _callAgain = (confirmed, changes, stop) => Analysis.Dynamic.PowerShellConfirmation.CallAgainAsync(confirmed, confirmedIn, changes, powerShell, stop);
            }

            // A Rust function is called from a main written at the end of a copy of its file, where all it can come to run stays in the program.
            if (!_codeOnly && program.Language == SourceLanguage.Rust && findings.Any(Analysis.Dynamic.RustConfirmation.Runnable) && RustToolchains.Usual is { } rustc)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the code with the inputs that should break it...");
                var (runFirst, mostRuns) = RunsFor(program, findings, Analysis.Dynamic.RustConfirmation.Runnable);
                findings = await Analysis.Dynamic.RustConfirmation.ConfirmAsync(findings, program, rustc, cancellationToken, runFirst, mostRuns);
                var confirmedIn = program;
                lock (_gate) _callAgain = (confirmed, changes, stop) => Analysis.Dynamic.RustConfirmation.CallAgainAsync(confirmed, confirmedIn, changes, rustc, stop);
            }

            // A PHP function is called in a copy of its file that keeps only what it can come to use, where all of that only works out values.
            if (!_codeOnly && program.Language == SourceLanguage.Php && findings.Any(Analysis.Dynamic.PhpConfirmation.Runnable) && TargetFactory.FindOnPath("php") is { } php)
            {
                Progress?.Invoke(CheckLane.Logic, "Running the code with the inputs that should break it...");
                var (runFirst, mostRuns) = RunsFor(program, findings, Analysis.Dynamic.PhpConfirmation.Runnable);
                findings = await Analysis.Dynamic.PhpConfirmation.ConfirmAsync(findings, program, php, cancellationToken, runFirst, mostRuns);
                var confirmedIn = program;
                lock (_gate) _callAgain = (confirmed, changes, stop) => Analysis.Dynamic.PhpConfirmation.CallAgainAsync(confirmed, confirmedIn, changes, php, stop);
            }

            // What those runs made certain, kept for the fix engine to make the same calls again with each fix.
            if (program.Language is SourceLanguage.Java or SourceLanguage.Go or SourceLanguage.JavaScript or SourceLanguage.PowerShell or SourceLanguage.Rust or SourceLanguage.Php)
            {
                var certainByRunning = findings.Where(found => found.Confidence == Confidence.Certain && found.Confirmation?.StartsWith("Running ", StringComparison.Ordinal) == true).ToList();
                lock (_gate) _confirmedByRunning = certainByRunning;
            }

            // A sort or a search recognised in a Python, JavaScript or Java program is called on lists of FixFinder's own, to see it do what it should.
            var triedWrong = 0;
            var trialJdk = program.Language == SourceLanguage.Java ? Analysis.Frontends.JavaFrontend.FindTools(launch.ChosenFile) : null;
            var trialRuntime = program.Language switch
            {
                SourceLanguage.Python => PythonInterpreter(launch),
                SourceLanguage.JavaScript => NodeOf(launch),
                SourceLanguage.Java => trialJdk?.Javac,
                _ => null,
            };
            if (!_codeOnly && _recognised.Count > 0 && trialRuntime is { } runtime)
            {
                const string callingThem = "Calling the sorts and searches it recognised";
                Progress?.Invoke(CheckLane.Logic, callingThem + "...");
                var tried = await Analysis.Recognition.AlgorithmTrial.TryAsync(_recognised, program, runtime, cancellationToken, trialJdk?.Java,
                    (done, total) => WorkCounted?.Invoke(counting = new CountedWork(callingThem, "function", "functions", done, total)));

                // A Python sort the trials found right is called again, its comparisons counted, to say how its work grows.
                _recognised = program.Language == SourceLanguage.Python
                    ? await Analysis.Recognition.AlgorithmTrial.CountComparisonsAsync(tried, program, runtime, cancellationToken)
                    : tried.Seen;
                foreach (var wrong in tried.Findings) AddFoundInTheCode(wrong);
                triedWrong = tried.Findings.Count;
                KeepTrials(tried.Seen, tried.Findings.Count);
            }
            else if (_recognised.Count > 0)
            {
                KeepTrials(_recognised, 0);
            }

            // A Python or JavaScript function that may work out the same answers again and again is called with numbers of
            // FixFinder's own, each call counted, as it is and with each answer kept once it is worked out.
            if (!_codeOnly && Analysis.Recognition.AlgorithmTrial.RepeatedCallCandidates(program, launch.ChosenFile).Count > 0 &&
                (program.Language == SourceLanguage.JavaScript ? NodeOf(launch) : PythonInterpreter(launch)) is { } repeatedCallsRuntime)
            {
                Progress?.Invoke(CheckLane.Logic, "Counting the calls of functions that call themselves...");
                var repeatedCalls = await Analysis.Recognition.AlgorithmTrial.TryRepeatedCallsAsync(program, launch.ChosenFile, repeatedCallsRuntime, cancellationToken);
                foreach (var repeated in repeatedCalls) AddFoundInTheCode(repeated);
                KeepRepeatedCalls(Analysis.Recognition.AlgorithmTrial.RepeatedCallCandidates(program, launch.ChosenFile).Count, repeatedCalls.Count);
            }

            // Each change is compiled in a copy of the file, one after another, which for a long file takes longer than finding them did.
            const string checkingChanges = "Checking that the changes it would suggest compile";
            var changes = findings.Count(finding => finding.Fix is not null);
            var changesChecked = 0;
            if (changes > 0)
            {
                Progress?.Invoke(CheckLane.Logic, checkingChanges + "...");
                WorkCounted?.Invoke(counting = new CountedWork(checkingChanges, "change", "changes", 0, changes));
            }

            foreach (var finding in findings)
            {
                // A change an analysis worked out is checked the way a pattern's is: a copy of the file with it has to compile.
                if (finding.Fix is { } fix && SourceFile.Read(fix.File) is { } source)
                {
                    var (checkedBy, compiles, verified) = await CheckPatternFixAsync(source, fix, cancellationToken);
                    AddFoundInTheCode(FindingFactory.FromAnalysis(finding, source, checkedBy, compiles) with { Verified = verified });
                }
                else
                {
                    AddFoundInTheCode(FindingFactory.FromAnalysis(finding));
                }

                if (finding.Fix is not null) WorkCounted?.Invoke(counting = new CountedWork(checkingChanges, "change", "changes", ++changesChecked, changes));
            }

            KeepValuesFollowed(program, findings.Count);
            return findings.Count + triedWrong;
        }
        catch (Exception ex) when (!StoppedBy(cancellationToken, ex))
        {
            if (counting is { IsFinished: false }) WorkCounted?.Invoke(counting with { EndedEarly = true });
            Log?.Invoke($"Following the values through the code stopped early: {ex.Message}");
            NotLookedFor(CoveragePart.Values, $"Following every value through the code: it stopped early - {ex.Message.TrimEnd('.')}.");
            return 0;
        }
    }

    /// <summary>
    /// The Node the program runs with, or the one on the PATH. A plan that runs nothing names the file itself - node.js, say -
    /// so it never names the Node.
    /// </summary>
    private static string? NodeOf(LaunchPlan launch) =>
        launch is { ReadsWithoutRunning: false, Spec: { } spec } && Path.GetFileNameWithoutExtension(spec.ExecutablePath).Equals("node", StringComparison.OrdinalIgnoreCase)
            ? spec.ExecutablePath
            : TargetFactory.FindOnPath("node");

    /// <summary>
    /// The Python the program runs with, or any Python on this computer. A plan that runs nothing names the file itself -
    /// pyramid.py, say - so it never names the Python.
    /// </summary>
    private static string? PythonInterpreter(LaunchPlan launch) =>
        launch is { ReadsWithoutRunning: false, Spec: { } spec } && Path.GetFileNameWithoutExtension(spec.ExecutablePath).StartsWith("py", StringComparison.OrdinalIgnoreCase)
            ? spec.ExecutablePath
            : PythonFrontend.FindInterpreter();

    /// <summary>
    /// For a Java program, the JDK it is built with is the one everything in the check uses - reading its code, checking a
    /// fix compiles, asking javap about a class - until the check ends; nothing for any other program.
    /// </summary>
    private static IDisposable? UseTheProgramsJdk(LaunchPlan launch) =>
        launch.ChosenFile is { } chosen && chosen.EndsWith(".java", StringComparison.OrdinalIgnoreCase) && JavaSetup.For(chosen).Setup is { } setup
            ? Jdks.Using(setup.Jdk)
            : null;

    /// <summary>
    /// For a program Node.js runs - JavaScript or TypeScript - the Node.js it runs with is the one that takes the types out of its
    /// TypeScript for the logic checks, until the check ends, so they read the JavaScript it runs; nothing for any other file -
    /// a JSX file, a Vue component - whose TypeScript the Node.js on PATH takes the types out of, as no Node.js runs it.
    /// </summary>
    private static IDisposable? UseTheProgramsNode(LaunchPlan launch) =>
        launch is { OnlyRead: false, ChosenFile: { } chosen } &&
        (Path.GetExtension(chosen).ToLowerInvariant() is ".js" or ".mjs" or ".cjs" || TypeScriptCheck.IsTypeScript(chosen)) && NodeSetup.For(chosen) is { } setup
            ? TypeScriptCheck.TakingTypesOutWith(setup)
            : null;

    /// <summary>
    /// The language whose parser reads a file of this kind into Axiom's own form - where values are followed, paths searched and
    /// proofs made - or null for a kind none reads. <see cref="ReadProgramAsync"/> reads a program only when this gives every one of
    /// its files the same language, or C and C++ alone, which one parser reads. TypeScript is read as the JavaScript that runs.
    /// </summary>
    public static SourceLanguage? ReadIntoAxiomsFormAs(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".py" or ".pyw" => SourceLanguage.Python,
        ".java" => SourceLanguage.Java,
        ".cs" => SourceLanguage.CSharp,
        ".go" => SourceLanguage.Go,
        ".js" or ".mjs" or ".cjs" or ".ts" or ".mts" or ".cts" => SourceLanguage.JavaScript,
        ".c" or ".h" => SourceLanguage.C,
        ".cpp" or ".cc" or ".cxx" or ".hpp" or ".hh" => SourceLanguage.Cpp,
        ".ps1" or ".psm1" => SourceLanguage.PowerShell,
        ".rs" => SourceLanguage.Rust,
        ".php" => SourceLanguage.Php,
        ".sh" or ".bash" => SourceLanguage.Bash,
        ".kt" => SourceLanguage.Kotlin,
        ".swift" => SourceLanguage.Swift,
        _ => null,
    };

    /// <summary>Reads the program with its own language's parser, or returns null when that language cannot be read yet.</summary>
    private static Task<IrProgram>? ReadProgramAsync(LaunchPlan launch, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        bool AllReadAs(params SourceLanguage[] languages) =>
            files.All(file => ReadIntoAxiomsFormAs(file) is { } language && languages.Contains(language));

        if (AllReadAs(SourceLanguage.Python))
            return PythonInterpreter(launch) is { } interpreter ? PythonFrontend.ReadAsync(files, interpreter, cancellationToken) : null;

        if (AllReadAs(SourceLanguage.Java))
        {
            if (launch.ChosenFile is { } chosen && JavaSetup.For(chosen).Setup is { } setup) return JavaFrontend.ReadAsync(files, setup, cancellationToken);
            return JavaFrontend.FindTools() is { } tools ? JavaFrontend.ReadAsync(files, tools.Javac, tools.Java, cancellationToken) : null;
        }

        if (AllReadAs(SourceLanguage.CSharp)) return CSharpFrontend.ReadAsync(files, cancellationToken);

        if (AllReadAs(SourceLanguage.Go))
            return GoFrontend.FindGo(launch.ChosenFile ?? files[0]) is { } go ? GoFrontend.ReadAsync(files, go, cancellationToken) : null;

        // JavaScript with JSX in it is not read - JSX is no JavaScript until a build tool has turned it into some.
        if (AllReadAs(SourceLanguage.JavaScript))
            return files.Any(Analysis.Frontends.JsxReader.HoldsJsx) ? null : JavaScriptFrontend.ReadAsync(files, cancellationToken);

        if (AllReadAs(SourceLanguage.C, SourceLanguage.Cpp)) return CFrontend.ReadAsync(files, cancellationToken);

        if (AllReadAs(SourceLanguage.PowerShell)) return PowerShellFrontend.FindPowerShell() is { } powerShell ? PowerShellFrontend.ReadAsync(files, powerShell, cancellationToken) : null;

        if (AllReadAs(SourceLanguage.Rust)) return RustFrontend.ReadAsync(files, cancellationToken);

        if (AllReadAs(SourceLanguage.Php)) return PhpFrontend.ReadAsync(files, cancellationToken);

        if (AllReadAs(SourceLanguage.Bash)) return BashFrontend.ReadAsync(files, cancellationToken);

        if (AllReadAs(SourceLanguage.Kotlin)) return KotlinFrontend.ReadAsync(files, cancellationToken);

        if (AllReadAs(SourceLanguage.Swift)) return SwiftFrontend.ReadAsync(files, cancellationToken);

        return null;
    }

    /// <summary>
    /// Compiles a copy of the file with the change in it, and says what that showed.
    /// </summary>
    /// <remarks>
    /// The copy is the point: the person's own file is never written to in order to find out whether a fix is any
    /// good. What comes back is deliberately modest - compiling shows the change is valid code, not that it works -
    /// so the stage recorded is Compiled and nothing further is claimed from it. For a Java file read in parts
    /// (<paramref name="readInParts"/>), that the copy compiles may be shown by compiling only the type the change is
    /// in against the rest of the file compiled once - <see cref="OneTypeCompile"/> says when that stands for the whole -
    /// and which way each change was compiled is counted, for the note the file is read in parts with. What the copy is of is
    /// said as <paramref name="copied"/> - some of the file's lines - rather than by the file's name, when that is given.
    /// </remarks>
    private async Task<(string? CheckedBy, bool Compiles, Verification Verified)> CheckPatternFixAsync(
        SourceFile source, LocalFix? fix, CancellationToken cancellationToken, PartsFixCompiles? readInParts = null, string? copied = null,
        ParsedError? mended = null)
    {
        if (fix is null || fix.ApplyTo(source) is not { } changed) return (null, false, Verification.NotTested);

        if (!CompileCheck.CanCheck(source.Path))
        {
            return (null, true, Verification.NotTested.With(
                VerificationStage.Compiled, StageResult.Skipped, Analysis.Frontends.JsxReader.HoldsJsx(source.Path)
                    ? "JSX is turned into JavaScript by a build tool before it runs, and Axiom builds none, so the change was not compiled."
                    : "This language is not compiled before it runs."));
        }

        if (readInParts is not null && await OneTypeCompile.CompilesAsync(source, changed, cancellationToken))
        {
            readInParts.CountedByItsTypeAlone();
            var compiledName = Path.GetFileName(source.Path);
            return ($"A copy of {compiledName} with this change compiles.", true, Verification.NotTested.With(
                VerificationStage.Compiled, StageResult.Passed, $"A copy of {compiledName} with this change compiles."));
        }

        var after = await CompileCheck.RunAsync(source, changed, null, cancellationToken);
        if (after.Ran) readInParts?.CountedInAWholeCopy();
        if (Sql.SqlProgram.IsSql(source.Path)) return await CheckSqlFixAsync(source, after, cancellationToken);

        if (!after.Ran)
        {
            return ("Not checked - there was nothing to compile it with.", true, Verification.NotTested.With(
                VerificationStage.Compiled, StageResult.Skipped, "There was nothing on this machine to compile it with."));
        }

        var name = copied ?? Path.GetFileName(source.Path);

        if (after.Clean)
        {
            return ($"A copy of {name} with this change compiles.", true, Verification.NotTested.With(
                VerificationStage.Compiled, StageResult.Passed, $"A copy of {name} with this change compiles."));
        }

        var before = await CompileCheck.RunAsync(source, source.Lines, null, cancellationToken);
        var editedTo = fix.StartLine + Math.Max(fix.NewLines.Count, 1) - 1;
        var edited = ErrorsLeft.Changed.By(fix);
        var inEdit = after.Errors.Any(e => LocalFixContext.OwnFrame(e)?.Line is { } line && line >= fix.StartLine - 1 && line <= editedTo + 1 &&
                                           (edited.HoldsInTheCopy(line) || !ErrorsLeft.WasThere(e, before.Errors, Path.GetFileName(source.Path), edited)));

        if (mended is not null && before.Ran && ErrorsLeft.OthersThan(mended, before.Errors, after.Errors, Path.GetFileName(source.Path), edited) is { } others)
        {
            return ($"A copy of {name} with this change no longer has this error.", true, Verification.NotTested.With(
                VerificationStage.Compiled, StageResult.Inconclusive,
                $"A copy of {name} with this change no longer has this error, but it has {ErrorsLeft.Said(others)}, so it does not build yet."));
        }

        if (before.Ran && after.Errors.Count <= before.Errors.Count && !inEdit)
        {
            // The file did not compile before the change either, and the change did not make that worse or add an
            // error of its own - which is as much as compiling can show about a file that was already broken.
            return ($"A copy of {name} with this change adds no new errors.", true, Verification.NotTested.With(
                VerificationStage.Compiled, StageResult.Inconclusive,
                $"A copy of {name} with this change adds no new errors, but {(copied is null ? "the file" : "that part of the file")} did not compile before it either."));
        }

        return (null, false, Verification.NotTested.With(
            VerificationStage.Compiled, StageResult.Failed, $"A copy of {name} with this change does not compile."));
    }

    /// <summary>What running a copy of a script with a change in it shows: that SQLite still takes what it took before.</summary>
    private static async Task<(string? CheckedBy, bool Compiles, Verification Verified)> CheckSqlFixAsync(SourceFile source, CheckResult after, CancellationToken cancellationToken)
    {
        if (!after.Ran)
        {
            var why = Sql.SqlProgram.Of(source.Path)?.NotRunBecause ?? "SQLite did not get to the end of the script in time.";
            return ("Not run - the script does not run in SQLite as it is.", true, Verification.NotTested.With(VerificationStage.Compiled, StageResult.Skipped, why));
        }

        var name = Path.GetFileName(source.Path);
        if (after.Clean)
        {
            var all = !after.Lines.Any(line => line.Text.StartsWith(Sql.SqlRun.NotRun, StringComparison.Ordinal));
            var ran = $"SQLite ran a copy of {name} with this change and refused nothing in it{(all ? "" : ", though some of it could not be run here")}.";
            return (ran, true, Verification.NotTested.With(VerificationStage.Compiled, StageResult.Passed, ran));
        }

        var refusedBefore = (await CompileCheck.RunAsync(source, source.Lines, null, cancellationToken)).Errors.Select(error => error.Message).ToList();
        var refusedNow = after.Errors.Select(error => error.Message).ToList();
        foreach (var message in refusedBefore) refusedNow.Remove(message);
        var said = refusedNow.Count == 0 ? $"SQLite ran a copy of {name} with this change, and refused nothing that it took before." : $"SQLite ran a copy of {name} with this change, and refused this that it took before: {refusedNow[0]}.";
        return refusedNow.Count == 0
            ? (said, true, Verification.NotTested.With(VerificationStage.Compiled, StageResult.Passed, said))
            : (null, false, Verification.NotTested.With(VerificationStage.Compiled, StageResult.Failed, said));
    }

    /// <summary>
    /// Checks on an expression whose value is not used - which, as the last statement of a notebook cell, Jupyter shows
    /// under the cell rather than throwing away.
    /// </summary>
    private static readonly HashSet<string> ValueNotUsed = new(StringComparer.Ordinal)
    {
        "logic-python-statement-has-no-effect", "logic-python-result-discarded", "logic-python-comparison-statement",
    };

    /// <summary>
    /// Adds a finding one of the code's own checks made - a logic check, an analysis, a trial calling its functions, a check of a
    /// site's or an app's files together, or drawing its page - and keeps its rule as one <see cref="FoundInTheCode"/> counts.
    /// </summary>
    private void AddFoundInTheCode(Finding finding)
    {
        lock (_gate) _rulesFoundInTheCode.Add(finding.RuleId);
        Add(finding);
    }

    private void Add(Finding arriving)
    {
        if (AsReported(arriving) is not { } finding) return;
        IReadOnlyList<Finding> snapshot;

        lock (_gate)
        {
            var twin = _findings.FirstOrDefault(kept => IsTwin(kept, finding));
            while (twin is not null)
            {
                _findings.Remove(twin);
                finding = JoinedWithTwin(finding, twin);
                twin = _findings.FirstOrDefault(kept => IsTwinOfJoined(kept, finding));
            }

            _findings.Add(SaidWithAwaitedRootCause(finding));
            snapshot = Sorted(_findings);
        }

        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// Many findings added at once - a file read in parts can find tens of thousands - each joined with its twin as
    /// <see cref="Add"/> joins one, in the same order, but with the twin found among the findings on its lines rather than
    /// among every finding kept, and the findings sorted and said once at the end rather than after each.
    /// </summary>
    private void AddAll(IEnumerable<Finding> arrivingTogether)
    {
        var findings = arrivingTogether.Select(AsReported).OfType<Finding>().ToList();
        if (findings.Count == 0) return;
        IReadOnlyList<Finding> snapshot;

        lock (_gate)
        {
            var kept = new FindingsByLine(_findings);
            foreach (var arrived in findings)
            {
                var finding = arrived;
                var twin = kept.FirstTwinOf(finding, IsTwin);
                while (twin is not null)
                {
                    kept.Remove(twin);
                    finding = JoinedWithTwin(finding, twin);
                    twin = kept.FirstTwinOf(finding, IsTwinOfJoined);
                }

                kept.Add(SaidWithAwaitedRootCause(finding));
            }

            _findings.Clear();
            _findings.AddRange(kept.InOrder());
            snapshot = Sorted(_findings);
        }

        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// A finding as the report says it: one found in the script a notebook's code was checked as is said of the notebook's
    /// cell, or not at all - null - when it is in FixFinder's own lines, or an expression Jupyter would show as a cell's last
    /// statement; and a run's crash says how the run got to the line it stopped on.
    /// </summary>
    private Finding? AsReported(Finding finding)
    {
        if (NotebookScript.Of(finding.File) is { } notebook)
        {
            if (finding.Line is not { } scriptLine || notebook.PlaceOf(scriptLine) is not { } place) return null;
            if (ValueNotUsed.Contains(finding.RuleId) && notebook.InACellsLastStatement(scriptLine)) return null;

            finding = finding with { InNotebook = place };
        }

        // How the run got to the line it stopped on, from its own trace - said of a script's lines, so not of a notebook's cells.
        if (finding is { Kind: FindingKind.Runtime, Error: { } stoppedWith, InNotebook: null, CallPath.Count: 0 })
            finding = finding with { CallPath = CallPath.From(stoppedWith, OwnFiles(finding.File)) };

        return finding;
    }

    /// <summary>
    /// Whether a finding already kept and one arriving are the same mistake: in one file, and of one family on one line, or
    /// with the same change, or one the language's parser refused twice, or a crash and the call or the line it went through. Each of these needs a line the two share -
    /// <see cref="FindingsByLine"/> looks for twins by them.
    /// </summary>
    internal static bool IsTwin(Finding kept, Finding arriving) =>
        string.Equals(kept.File, arriving.File, StringComparison.OrdinalIgnoreCase) &&
        (SameFamily(kept, arriving) || SameFix(kept, arriving) || SameRefusal(kept, arriving) || RefusedBy(kept, arriving) || RefusedBy(arriving, kept) ||
         CrashedThrough(kept, arriving) || CrashedThrough(arriving, kept));

    /// <summary>
    /// Whether a finding kept is the same mistake as two just joined, which can link two that were apart: a loop one step too long
    /// is found on its own line, and the read past the end on the next, until the crash of that read brings the loop's change. Only
    /// the line or the change is looked at, as each call a crash went through can be a mistake of its own.
    /// </summary>
    internal static bool IsTwinOfJoined(Finding kept, Finding joined) =>
        string.Equals(kept.File, joined.File, StringComparison.OrdinalIgnoreCase) && (SameFamily(kept, joined) || SameFix(kept, joined));

    /// <summary>One finding of a mistake found twice: the better of the two, with what only the other knows, and the surer certainty.</summary>
    private static Finding JoinedWithTwin(Finding arriving, Finding twin)
    {
        // A call that breaks a contract is where the mistake is, so it is kept, with the crash its check raised.
        var better = RefusedBy(arriving, twin) || Explains(arriving, twin) ? arriving
            : RefusedBy(twin, arriving) || Explains(twin, arriving) ? twin
            : IsRefusedByTheCompiler(arriving) != IsRefusedByTheCompiler(twin) ? (IsRefusedByTheCompiler(arriving) ? arriving : twin)
            : Outranks(arriving, twin) ? arriving : twin;
        var other = ReferenceEquals(better, arriving) ? twin : arriving;
        var surest = (Confidence)Math.Min((int)arriving.Confidence, (int)twin.Confidence);
        return Joined(better, other) with { Confidence = surest };
    }

    /// <summary>
    /// Whether a finding is what rustc said as it was asked to build the program. It refuses a division it works out to be by zero, and
    /// that nothing was built is what comes first of a mistake an analysis found too. Another language's compiler or checker may
    /// only have warned, as perl -wc does of length(@marks), and then the check that says what the line does is kept.
    /// </summary>
    private static bool IsRefusedByTheCompiler(Finding finding) => finding is { Kind: FindingKind.Syntax, Error.LanguageId: "rust" };

    /// <summary>The finding said with the root cause waiting for it, when it is the one that was awaited. Called holding the gate.</summary>
    private Finding SaidWithAwaitedRootCause(Finding finding)
    {
        if (_rootCauseAwaited is not { } awaited || !awaited.IsFor(finding)) return finding;
        _rootCauseAwaited = null;
        return awaited.SayOn(finding);
    }

    /// <summary>
    /// Gives the first fixes, in <see cref="InFixOrder"/> among the findings in so far, the costly steps a fix is given -
    /// comparing it with the code as it is, running it in a copy, and reading its file again with it made - up to each step's
    /// limit, and stops each step started for a fix that is no longer among them. Made while the checks that find the
    /// mistakes are still going, it is a first choice, so that the steps run beside them; <see cref="SettleFixStepsAsync"/>
    /// makes it once more when every finding is in, and only what that last choice keeps is reported. The checks run side by
    /// side and finish in any order, so a fix given a step as its finding came in was one the order of finishing chose, and the
    /// same code could have a different fix followed from one check to the next.
    /// </summary>
    private void ChooseFixSteps()
    {
        lock (_choosing)
        {
            List<Finding> inOrder;
            lock (_gate) inOrder = InFixOrder(_findings);

            List<(string Key, Finding For)> compare = [], verify = [], follow = [];
            foreach (var finding in inOrder)
            {
                if (compare.Count >= Limits.FixesCompared && verify.Count >= Limits.FixesVerified && follow.Count >= Limits.FixesFollowed) break;
                if (finding.Fix is not { } fix) continue;

                var key = FixKey(fix);
                if (compare.Count < Limits.FixesCompared && compare.All(chosen => chosen.Key != key) && CanCompare(fix)) compare.Add((key, finding));
                if (verify.Count < Limits.FixesVerified && verify.All(chosen => chosen.Key != key) && CanVerify(finding, fix)) verify.Add((key, finding));
                if (follow.Count < Limits.FixesFollowed && follow.All(chosen => chosen.Key != key) && CanFollow(fix)) follow.Add((key, finding));
            }

            List<CancellationTokenSource> stopping = [];
            lock (_gate)
            {
                Keep(_comparing, compare, CompareFixAsync, (_, _) => true, stopping);
                // A copy is run to see whether the failure its finding says stops, so a finding joined with its twin since,
                // with another failure, is run again.
                Keep(_verifying, verify, VerifyFixAsync, (was, now) => ReferenceEquals(was.Error, now.Error) && was.Verified == now.Verified, stopping);
                Keep(_following, follow, FollowFixAsync, (_, _) => true, stopping);
            }

            // Stopped once the gate is let go: what a stopped step does next can run at once, on this thread.
            foreach (var stop in stopping) stop.Cancel();
            Log?.Invoke($"Fixes chosen to try, with {Count(inOrder.Count, "finding")} in so far: {compare.Count} to compare, {verify.Count} to run in a copy, " +
                        $"{follow.Count} to read again" + (stopping.Count > 0 ? $"; {stopping.Count} started before stopped, as no longer among the first." : "."));
        }
    }

    /// <summary>
    /// Starts <paramref name="step"/> for each fix chosen for it that it is not running for already - or is running for a
    /// finding that has changed since in a way that matters to it, by <paramref name="same"/> - and stops it for each fix no
    /// longer chosen, adding what stops it to <paramref name="stopping"/>.
    /// </summary>
    private void Keep<T>(Dictionary<string, FixStepRun<T>> running, List<(string Key, Finding For)> chosen,
        Func<Finding, CancellationToken, Task<T?>> step, Func<Finding, Finding, bool> same, List<CancellationTokenSource> stopping) where T : class
    {
        foreach (var key in running.Keys.Where(key => chosen.All(kept => kept.Key != key)).ToList())
        {
            Stopped(running[key]);
            running.Remove(key);
        }

        foreach (var (key, finding) in chosen)
        {
            if (running.TryGetValue(key, out var run))
            {
                if (same(run.For, finding)) continue;
                Stopped(run);
            }

            var stop = CancellationTokenSource.CreateLinkedTokenSource(_cancellation);
            running[key] = new FixStepRun<T>(finding, Task.Run(() => step(finding, stop.Token), CancellationToken.None), stop);
        }

        void Stopped(FixStepRun<T> run)
        {
            stopping.Add(run.Stop);
            _stoppedSteps.Add((run.Result, run.Stop));
        }
    }

    /// <summary>
    /// Once every finding is in, makes the last choice of the fixes given each step (<see cref="ChooseFixSteps"/>), waits for
    /// those steps - and for each a first choice started and this one stopped - and gives every finding what its fix's
    /// comparison and run in a copy found; what reading its file again found is given out by <see cref="LinkWhatFixesRemove"/>.
    /// </summary>
    private async Task SettleFixStepsAsync()
    {
        ChooseFixSteps();

        Task[] kept, leftOver;
        lock (_gate)
        {
            kept = [.. _comparing.Values.Select(run => run.Result), .. _verifying.Values.Select(run => run.Result), .. _following.Values.Select(run => run.Result)];
            leftOver = [.. _stoppedSteps.Select(run => run.Done), .. _readAsItIs.Values];
        }

        const string tryingFixes = "Trying the fixes: what each changes, whether it holds in a copy, and what it leaves in the code";
        if (kept.Length > 0) Progress?.Invoke(CheckLane.Logic, tryingFixes + "...");
        var stepsDone = 0;
        void SayHowMany(int done) => WorkCounted?.Invoke(new CountedWork(tryingFixes, "step", "steps", done, kept.Length));
        if (kept.Length > 0) SayHowMany(0);
        async Task CountedAsync(Task step)
        {
            await step;
            SayHowMany(Interlocked.Increment(ref stepsDone));
        }

        try
        {
            await Task.WhenAll(kept.Select(CountedAsync));
        }
        finally
        {
            // A stopped step, and a file's reading that only stopped steps wanted, end as they will: nothing they found is used.
            await Task.WhenAll(leftOver.Select(async task =>
            {
                try
                {
                    await task;
                }
                catch (Exception)
                {
                    // Stopped, or failed on the way: either way it is not reported.
                }
            }));

            lock (_gate)
            {
                foreach (var run in _stoppedSteps) run.Stop.Dispose();
                foreach (var run in _comparing.Values) run.Stop.Dispose();
                foreach (var run in _verifying.Values) run.Stop.Dispose();
                foreach (var run in _following.Values) run.Stop.Dispose();
            }
        }

        IReadOnlyList<Finding> snapshot;

        lock (_gate)
        {
            foreach (var (key, run) in _following)
            {
                if (run.Result.Result is not { } followed) continue;
                _removedByFix[key] = followed.Removed;
                _impactOfFix[key] = followed.Impact;
            }

            for (var index = 0; index < _findings.Count; index++)
            {
                if (_findings[index].Fix is not { } fix) continue;
                var key = FixKey(fix);
                if (_comparing.TryGetValue(key, out var compared) && compared.Result.Result is { } changes) _findings[index] = _findings[index] with { FixChanges = changes };
                if (_verifying.TryGetValue(key, out var tried) && tried.Result.Result is { } verified) _findings[index] = _findings[index] with { Verified = verified };
            }

            snapshot = Sorted(_findings);
        }

        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// Whether a file is read in parts on this computer. Comparing a fix with the code as it is, and reading the file again
    /// with a fix made, each read the whole file, which would need the memory reading it in parts saves: neither is done.
    /// </summary>
    private bool ReadInParts(string file) => Analysis.Partitioning.PartitionedAnalysis.ReadsInParts(file, LargeFiles);

    private bool CanCompare(LocalFix fix) => FixDiffs.Supports(fix.File) && _launch is not null && !ReadInParts(fix.File);

    /// <summary>
    /// A copy is only worth running when there is something for it to settle: a failure that might stop, or output the
    /// person said the program should print - and not for a fix a copy already showed does not compile.
    /// </summary>
    private bool CanVerify(Finding finding, LocalFix fix) =>
        finding.Verified.ResultOf(VerificationStage.Compiled) != StageResult.Failed && (finding.Error is not null || Expected is { IsEmpty: false }) &&
        FixFile(fix.File) is not null;

    private bool CanFollow(LocalFix fix) =>
        _launch is not null && NotebookScript.Of(fix.File) is null && !ReadInParts(fix.File) && FixFile(fix.File) is { } source && fix.ApplyTo(source) is not null;

    /// <summary>The file a fix is in, read once for every fix in it: null when it cannot be read.</summary>
    private SourceFile? FixFile(string path)
    {
        lock (_fixFiles)
        {
            if (!_fixFiles.TryGetValue(path, out var source)) _fixFiles[path] = source = SourceFile.Read(path);
            return source;
        }
    }

    /// <summary>
    /// The order findings' fixes are given the costly steps in: the order the report lists the findings - the most severe
    /// first, then by file and line - and then by rule and by the fix itself, so that no two findings are left in the order
    /// they came in.
    /// </summary>
    internal static List<Finding> InFixOrder(IEnumerable<Finding> findings) =>
    [
        .. findings
            .OrderBy(f => f.Severity)
            .ThenBy(f => f.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Line ?? 0)
            .ThenBy(f => f.RuleId, StringComparer.Ordinal)
            .ThenBy(f => f.Fix is { } fix ? FixKey(fix) : "", StringComparer.Ordinal)
            .ThenBy(f => f.Title, StringComparer.Ordinal),
    ];

    /// <summary>
    /// Reads the fix's file again with the fix made, beside the file as it is, to find which of the other mistakes in it the
    /// fix removes as well, and what else it does - for the first few fixes in <see cref="InFixOrder"/>, since each reading
    /// runs the language's parser again.
    /// </summary>
    private async Task<FollowedFix?> FollowFixAsync(Finding finding, CancellationToken stop)
    {
        var fix = finding.Fix!;
        var launch = _launch!;
        var source = FixFile(fix.File)!;
        var withTheFix = fix.ApplyTo(source)!;
        Task<CodeReading?> asItIs;

        // Read once for every fix in the file, so not stopped with any one of them.
        lock (_gate)
        {
            if (!_readAsItIs.TryGetValue(source.Path, out var read))
            {
                _readAsItIs[source.Path] = read = Task.Run(
                    () => FixEffects.ReadAsync(source, source.Lines, files => ReadProgramAsync(launch, files, _cancellation), _cancellation, _valuesFollowed.Task),
                    CancellationToken.None);
            }

            asItIs = read;
        }

        try
        {
            // Read again even when nothing was found as it is: a fix can bring a problem of its own, or change how complex
            // its function is, whatever it removes.
            if (await asItIs is not { } before) return null;
            if (await FixEffects.ReadAsync(source, withTheFix, files => ReadProgramAsync(launch, files, stop), stop, _valuesFollowed.Task) is not { } after) return null;
            return new FollowedFix(FixEffects.RemovedBy(fix, source, before, after), FixEffects.ImpactOf(fix, source, before, after));
        }
        catch (Exception ex) when (!StoppedBy(stop, ex))
        {
            Log?.Invoke($"Reading the code again with a fix made stopped early: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Each finding a fix was found to remove - no longer found when its file was read again with the fix made - is said to
    /// follow from the finding whose fix it is. Only a finding that follows from nothing yet, and that nothing yet follows
    /// from, so every link is one step from a root; another finding with the same fix is the same mistake, not one it removes.
    /// A fix that a copy showed does not work - it did not build, or the copy still failed - is not a fix to follow. A link
    /// RootCauses makes of its own - one name missing in several places, a value a run showed was made on another finding's
    /// line - says more than this one, so a finding it links, either way, is left for it. Every finding whose fix was read
    /// again is given what else that fix was measured to do (<see cref="FixImpact"/>).
    /// </summary>
    private void LinkWhatFixesRemove()
    {
        lock (_gate)
        {
            var linkedByRootCauses = RootCauses.Link([.. _findings]).Where(finding => finding.CausedBy is not null).ToList();
            var placedByRootCauses = linkedByRootCauses.Select(finding => finding.Id)
                .Concat(linkedByRootCauses.Select(finding => finding.CausedBy!.RootId)).ToHashSet(StringComparer.Ordinal);

            foreach (var (key, removed) in _removedByFix)
            {
                if (removed.Count == 0) continue;

                var rootIndex = _findings.FindIndex(finding => finding.Fix is { } fix && FixKey(fix) == key && finding.CausedBy is null);
                if (rootIndex < 0 || _findings[rootIndex].Verified.SomethingFailed || placedByRootCauses.Contains(_findings[rootIndex].Id)) continue;
                var root = _findings[rootIndex];

                for (var index = 0; index < _findings.Count; index++)
                {
                    var other = _findings[index];
                    if (index == rootIndex || other.CausedBy is not null || other.Line is not { } line) continue;
                    if (!string.Equals(Path.GetFullPath(other.File), Path.GetFullPath(root.Fix!.File), StringComparison.OrdinalIgnoreCase)) continue;
                    if (other.Fix is { } ownFix && FixKey(ownFix) == key) continue;
                    if (!removed.Contains(new CodeFindingPlace(other.RuleId, line))) continue;
                    if (_findings.Any(finding => finding.CausedBy?.RootId == other.Id) || placedByRootCauses.Contains(other.Id)) continue;

                    _findings[index] = other with { CausedBy = new Relation(root.Id, RelationKind.RemovedByItsFix, Confidence.Certain) };
                }
            }

            // What else each fix was measured to do goes with every finding it is the fix of.
            for (var index = 0; index < _findings.Count; index++)
            {
                if (_findings[index].Fix is { } fix && _impactOfFix.TryGetValue(FixKey(fix), out var impact))
                    _findings[index] = _findings[index] with { FixImpact = impact };
            }
        }
    }

    /// <summary>
    /// The fix engine, once every fix step is settled: for the first findings in the report's order it works out every
    /// candidate fix that applies, makes each exact, takes each through every check that applies - using what the steps above
    /// already found of a finding's own fix - and gives each finding what it found. A finding with no fix of its own whose best
    /// candidate no check rejected, and whose change reads - and builds, where it is built - is given that change as its fix,
    /// said as the fix engine's and checked as the report says.
    /// </summary>
    private async Task FindPreciseFixesAsync(IReadOnlyList<string> programFiles)
    {
        if (_launch is not { } launch) return;

        List<Finding> inOrder;
        IrProgram? program;
        lock (_gate)
        {
            inOrder = InFixOrder(_findings);
            program = _callGraph?.Program;
        }

        var language = program?.Language;
        var inputs = new PreciseFixes.PreciseFixInputs
        {
            Findings = inOrder,
            Program = program,
            CodeAround = CodeAroundOf,
            ProgramFiles = programFiles,
            RunFrom = launch.ChosenFile,
            Typed = launch.Spec?.StandardInput,
            Expected = Expected,
            CodeOnly = _codeOnly,
            ReadProgram = (files, stop) => ReadProgramAsync(launch, files, stop),
            ReadAsItIs = source =>
            {
                if (ReadInParts(source.Path)) return Task.FromResult<CodeReading?>(null);

                lock (_gate)
                {
                    if (!_readAsItIs.TryGetValue(source.Path, out var read))
                        _readAsItIs[source.Path] = read = Task.Run(
                            () => FixEffects.ReadAsync(source, source.Lines, files => ReadProgramAsync(launch, files, _cancellation), _cancellation, _valuesFollowed.Task),
                            CancellationToken.None);
                    return read;
                }
            },
            LargeReadingsWaitFor = _valuesFollowed.Task,
            Compile = async (source, fix, mended, stop) => (await CheckPatternFixAsync(source, fix, stop, mended: mended)).Verified,
            FileOf = FixFile,
            PythonInterpreter = PythonInterpreter(launch),
            FailedNow = _failedNow,
            ConfirmedByRunning = _confirmedByRunning,
            CallAgain = _codeOnly ? null : _callAgain,
            Proofs = _proofs,
            AlgorithmRuntime = language switch
            {
                SourceLanguage.Python => PythonInterpreter(launch),
                SourceLanguage.JavaScript => NodeOf(launch),
                SourceLanguage.Java => Analysis.Frontends.JavaFrontend.FindTools(launch.ChosenFile)?.Javac,
                _ => null,
            },
            Java = language == SourceLanguage.Java ? Analysis.Frontends.JavaFrontend.FindTools(launch.ChosenFile)?.Java : null,
            MostFindings = Limits.FixesFollowed,
            MostRuns = Limits.FixesVerified,
            History = FixRuleHistory,
            SaveHistory = SaveFixRuleHistory,
            Log = Log,
        };

        IReadOnlyDictionary<string, PreciseFixes.PreciseFix> found;
        try
        {
            Progress?.Invoke(CheckLane.Logic, "Checking the fixes...");
            found = await PreciseFixes.PreciseFixEngine.RunAsync(inputs, _cancellation);
        }
        catch (Exception ex) when (!StoppedBy(_cancellation, ex))
        {
            Log?.Invoke($"Checking the fixes stopped early: {ex.Message}");
            return;
        }

        if (found.Count == 0) return;
        IReadOnlyList<Finding> snapshot;
        lock (_gate)
        {
            for (var index = 0; index < _findings.Count; index++)
            {
                if (!found.TryGetValue(_findings[index].Id, out var precise)) continue;
                _findings[index] = PreciseFixes.PreciseFixShown.WithFixFound(_findings[index] with { Precise = precise }, FixFile(_findings[index].File));
            }

            snapshot = Sorted(_findings);
        }

        Log?.Invoke($"The fix engine checked fixes for {Count(found.Count, "finding")}.");
        FindingsChanged?.Invoke(snapshot);
    }

    /// <summary>
    /// Whether an exception is this check, or this step of it, being stopped. A cancel that nobody asked for is a part of the check
    /// failing, as any other exception is, and ends that part alone - never the whole check, with everything else it found.
    /// </summary>
    private static bool StoppedBy(CancellationToken stop, Exception ex) => ex is OperationCanceledException && stop.IsCancellationRequested;

    /// <summary>
    /// Runs a copy of the program with the fix in it, to find out whether the failure stops happening.
    /// </summary>
    /// <remarks>
    /// Only worth the run when there is something for it to settle (<see cref="CanVerify"/>). Bounded the same way the fix
    /// comparison is, because each one of these runs the program again and a report full of fixes would otherwise run it a
    /// dozen times.
    /// </remarks>
    private async Task<Verification?> VerifyFixAsync(Finding finding, CancellationToken stop)
    {
        try
        {
            // The copy runs from the file the program was run from, whichever of its files the fix is in.
            var verified = await FixRun.CheckAsync(finding.Verified, FixFile(finding.Fix!.File)!, finding.Fix, finding.Error, Expected, stop,
                _launch?.ChosenFile, _launch?.Spec?.StandardInput, finding.CarriedOn);
            return verified.WasTested ? verified : null;
        }
        catch (Exception ex) when (!StoppedBy(stop, ex))
        {
            Log?.Invoke($"Trying a fix out stopped early: {ex.Message}");
            return null;
        }
    }

    /// <summary>Works out what a finding's fix changes in what the program does - semantic diffing of the fix.</summary>
    private async Task<IReadOnlyList<string>?> CompareFixAsync(Finding finding, CancellationToken stop)
    {
        var fix = finding.Fix!;

        try
        {
            var python = Path.GetExtension(fix.File).Equals(".py", StringComparison.OrdinalIgnoreCase) ? PythonInterpreter(_launch!) : null;
            return await FixDiffs.DescribeAsync(fix, python, stop, _valuesFollowed.Task) is { Count: > 0 } changes ? changes : null;
        }
        catch (Exception ex) when (!StoppedBy(stop, ex))
        {
            Log?.Invoke($"Comparing a fix with the original stopped early: {ex.Message}");
            return null;
        }
    }

    private static string FixKey(LocalFix fix) =>
        $"{Path.GetFullPath(fix.File).ToUpperInvariant()}|{fix.StartLine}|{fix.RemoveCount}|{string.Join("\n", fix.NewLines)}";

    private static bool SameFamily(Finding a, Finding b) => a.Family is { } family && family == b.Family && a.Line == b.Line;

    /// <summary>
    /// Whether an analysis's finding says why a crash happened - the same mistake - and so is the one kept, with the crash's
    /// own error and the certainty its run gave: the crash says what stopped, the analysis which functions call each other,
    /// or which input empties the list. A crash with a change the analysis lacks is kept instead, as the change ranks first. So is
    /// one at a test the analysis found never true: that says less than the error, which says why.
    /// </summary>
    private static bool Explains(Finding found, Finding crash) =>
        found.Error is null && crash is { Error: not null, Kind: not FindingKind.Syntax } && found.RuleId.StartsWith("analysis-", StringComparison.Ordinal) &&
        found.RuleId is not ("analysis-never-true" or "analysis-always-true") &&
        (found.Fix is not null || crash.Fix is null) && (SameFamily(found, crash) || CrashedThrough(found, crash));

    /// <summary>
    /// Whether a crash is the mistake an analysis found, though it stopped at another of its calls: one of the same family,
    /// and the analysis's line one of the calls the crash went through. Recursion that never ends stops wherever the room runs
    /// out - in is_odd, though the analysis found it in is_even, whose call is on the way.
    /// </summary>
    private static bool CrashedThrough(Finding found, Finding crash) =>
        found.Error is null && found.Family is { } family && family == crash.Family && found.Line is { } line &&
        crash.Error is { } error && error.Frames.Any(frame => frame.Line == line && frame.File is { } file &&
                                                               string.Equals(Path.GetFileName(file), Path.GetFileName(found.File), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether a crash is the one a broken contract's own check raised: the call the analysis found breaking it - divide(10, 0),
    /// when divide refuses a count of 0 by raising ValueError - is one of the calls the crash was made through, and the crash
    /// is the very error the contract says the check raises. The run proves the call, and the call says where to fix it.
    /// </summary>
    private static bool RefusedBy(Finding call, Finding crash) =>
        call.RuleId == "analysis-contract-broken" && call.Line is { } line &&
        crash.Error is { ShortExceptionType: { Length: > 0 } raised } error &&
        SaysItIsRefused(call.Found ?? "", raised, crash.Line) &&
        error.Frames.Any(frame => frame.Line == line && frame.File is { } file &&
                                  string.Equals(Path.GetFileName(file), Path.GetFileName(call.File), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether what a broken contract says is that its check raises this error. Every error of a Rust program's is a panic, so one
    /// there is the check's only when it came from the line the check is on.
    /// </summary>
    private static bool SaysItIsRefused(string said, string raised, int? crashedOn) => raised == RustForms.Panic
        ? said.Contains($"it panics (line {crashedOn})", StringComparison.Ordinal) || said.Contains($"it panics (line {crashedOn} of ", StringComparison.Ordinal)
        : said.Contains($"it raises {raised}", StringComparison.Ordinal);

    /// <summary>
    /// Whether two findings are one line the language's own parser refused, in the same words: reading a file in parts, it says
    /// of a part what it says of the whole file as the program is built or run.
    /// </summary>
    private static bool SameRefusal(Finding a, Finding b) =>
        a.Kind == FindingKind.Syntax && b.Kind == FindingKind.Syntax && a.Line is not null && a.Line == b.Line &&
        a.Error?.Message is { Length: > 0 } said && said == b.Error?.Message;

    private static bool SameFix(Finding a, Finding b) =>
        a.Fix is { } x && b.Fix is { } y && x.StartLine == y.StartLine && x.RemoveCount == y.RemoveCount && x.NewLines.SequenceEqual(y.NewLines);

    /// <summary>
    /// How a finding ranks against another of the same mistake: a change first, then how serious it is, a corrected example
    /// from the code itself, the inputs that make it fail - which turn "this can fail" into "this fails, and here is how" -
    /// and how sure it is.
    /// </summary>
    private static int Rank(Finding finding) =>
        (finding.Fix is not null ? 1000 : 0) + (2 - (int)finding.Severity) * 100 + (finding.ExampleIsFromYourCode ? 10 : 0) +
        (finding.Witness is not null ? 5 : 0) + (2 - (int)finding.Confidence);

    /// <summary>
    /// One finding of a mistake two ways of looking found: the better of the two, with what only the other knows - the inputs
    /// that make it fail, the lines that decide it, the run that confirmed it and how it was found, from an analysis; and
    /// what the language itself said, from the run that crashed. When only the other knew where a missing value came from, the
    /// one kept is said by it too, so an analysis that finishes after the second run, and is kept for saying why, does not take
    /// the way the value went out of its title.
    /// </summary>
    internal static Finding Joined(Finding better, Finding other)
    {
        var joined = better with
        {
            Error = better.Error ?? other.Error,
            CarriedOn = better.Error is not null ? better.CarriedOn : other.CarriedOn,
            RanWith = better.RanWith ?? other.RanWith,
            FoundBy = better.FoundBy ?? other.FoundBy,
            Witness = better.Witness ?? other.Witness,
            Slice = better.Slice ?? other.Slice,
            Confirmation = better.Confirmation ?? other.Confirmation,
            // A run held against inputs goes with the inputs it was given, from whichever of the two they are kept from.
            Contested = better.Witness is not null ? better.Contested : other.Contested,
            State = better.State ?? other.State,
            RootCause = better.RootCause ?? other.RootCause,
            Timeline = better.Timeline.Count > 0 ? better.Timeline : other.Timeline,
            CallPath = better.CallPath.Count > 0 ? better.CallPath : other.CallPath,
            Branches = better.Branches.Count > 0 ? better.Branches : other.Branches,
        };

        return better.RootCause is null && other.RootCause is { } cause ? WithRootCause(joined, cause) : joined;
    }

    /// <summary>
    /// What following a missing value back found: where it came from, the file it is in, the change that skips it on the line it
    /// stopped on, what each variable held - and, where the run recorded them, the decisions around that line.
    /// </summary>
    private sealed record Followed(RootCause? Cause, SourceFile Source, LocalFix? Guard, IReadOnlyList<VariableHistory> Timeline)
    {
        public IReadOnlyList<BranchTaken> Branches { get; init; } = [];
    }

    /// <summary>The program's own files, or - for a check that read none, as a single file passed straight to a run - the file the finding is in.</summary>
    private IReadOnlyList<string> OwnFiles(string findingFile) =>
        _programFiles.Count > 0 ? _programFiles : [Path.GetFullPath(findingFile)];

    /// <summary>
    /// Whether a finding is the better of two of one mistake: ranked higher - or, ranked the same, made by a logic check when
    /// the other is not, as a warning Perl printed and the check on length(@marks) both offer scalar(@marks). A run's warning
    /// and a logic check's answer can arrive in either order, so without this the one kept would depend on which came first.
    /// Alike in both, the one on the earlier line is kept: javac's two errors for one int total; - used at line 5 and line 7
    /// before it has a value - are fixed side by side, and the same int total = 0; for both was said at line 5 or at line 7
    /// by which fix finished first.
    /// </summary>
    private static bool Outranks(Finding finding, Finding twin) =>
        Rank(finding) != Rank(twin) ? Rank(finding) > Rank(twin)
        : (finding.Kind == FindingKind.Logic) != (twin.Kind == FindingKind.Logic) ? finding.Kind == FindingKind.Logic
        : (finding.Line ?? int.MaxValue) < (twin.Line ?? int.MaxValue);

    /// <summary>
    /// Says how many of a program's files its code was not read from for logic mistakes, when it has more than are read - so
    /// that finding no logic mistakes is never taken to cover files that were not looked at.
    /// </summary>
    private void NoteFilesLeftOut(ProgramFiles.Found? found, LaunchPlan launch)
    {
        if (found is not { LeftOut: > 0 } || launch.ShownFile is not { } shown) return;

        var atLeast = found.LeftOutAtLeast ? "at least " : "";
        Note($"The program has {atLeast}{found.Files.Count + found.LeftOut} source files, more than the {ProgramFiles.MostFiles} Axiom reads its " +
             $"code from for logic mistakes: it read {Path.GetFileName(shown)} and the files its code uses first, and left out " +
             $"{(found.LeftOutAtLeast ? $"at least {found.LeftOut} others" : $"the other {found.LeftOut}")}, so a mistake only in those was not looked for.");
        NotLookedFor(CoveragePart.Files, $"{(found.LeftOutAtLeast ? "At least " : "")}{found.LeftOut} of its source files: more than the {ProgramFiles.MostFiles} " +
                                         "Axiom reads the code of, so a mistake only in those was not looked for.");
    }

    /// <summary>
    /// Says, for a notebook, how its places are counted - the cell from the notebook's top and the line within it, which is
    /// not the number Jupyter shows beside a cell that has run - and which of its IPython commands were not carried out.
    /// </summary>
    private void NoteWhatANotebookIsCheckedAs()
    {
        if (_launch?.ChosenFile is not { } chosen || NotebookScript.Of(chosen) is not { } notebook) return;

        var name = Path.GetFileName(notebook.Notebook);

        Note($"{name}'s cells are counted from its top, Markdown cells included, and each line within its cell. " +
             "The number Jupyter shows beside a cell that has run - [3], or In [3] - is a different count: the order the cells were run in.");

        if (notebook.CommandsNotCarriedOut is not { Count: > 0 } notCarriedOut) return;

        const int mostNamed = 3;
        var named = notCarriedOut.Take(mostNamed).Select(command => $"\"{command.Command}\" (cell {command.Cell}, line {command.Line})");
        var more = notCarriedOut.Count > mostNamed ? $", and {notCarriedOut.Count - mostNamed} more" : "";

        Note($"{name} has IPython commands Axiom does not carry out: {string.Join(", ", named)}{more}. Whatever they would have " +
             "done - fetched or written a file, defined a name - is missing when the cells after them run, and a failure that follows " +
             "from that is not a mistake in the notebook's code.");
    }

    private void Note(string note)
    {
        // A note about a notebook's code names the notebook, not the script FixFinder checked it as.
        if (_launch?.ChosenFile is { } chosen && NotebookScript.Of(chosen) is { } notebook)
            note = note.Replace(Path.GetFileName(chosen), Path.GetFileName(notebook.Notebook), StringComparison.Ordinal);

        lock (_gate)
        {
            if (!_notes.Contains(note)) _notes.Add(note);
        }
    }

    /// <summary>
    /// The report's order: worst first, then by where it is - and then the findings that follow from another are put
    /// behind the one they follow from, so a reader meets the cause before the four reports of its consequences. What was
    /// found in a notebook's code is worded as the notebook is read, in cells, on its way out.
    /// </summary>
    private List<Finding> Sorted(IEnumerable<Finding> findings)
    {
        var notebook = _launch?.ChosenFile is { } chosen ? NotebookScript.Of(chosen) : null;
        var worded = notebook is null ? findings : findings.Select(finding => NotebookWording.AsInTheNotebook(finding, notebook));

        return [.. RootCauses.Link([.. worded
            .OrderBy(f => f.Severity)
            .ThenBy(f => f.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.Line ?? 0)])];
    }

    private static async Task ForEachAsync<T>(IEnumerable<T> items, Func<T, Task> body, CancellationToken cancellationToken)
    {
        using var slots = new SemaphoreSlim(2);

        var tasks = items.Select(async item =>
        {
            await slots.WaitAsync(cancellationToken);

            try
            {
                await body(item);
            }
            finally
            {
                slots.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);
    }

    /// <summary>How long something took, in whole seconds under two minutes and in whole minutes past them.</summary>
    private static string TimeSaid(TimeSpan took) =>
        took.TotalMinutes < 2 ? Count(Math.Max(1, (int)Math.Round(took.TotalSeconds)), "second") : Count((int)Math.Round(took.TotalMinutes), "minute");

    private static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
}
