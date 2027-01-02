using System.Collections.ObjectModel;
using FixFinder.Core;
using FixFinder.Core.Analysis;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Http;
using FixFinder.Core.PreciseFixes.Ranking;
using FixFinder.Core.Progress;
using FixFinder.Core.Reporting;
using FixFinder.Core.Security;
using FixFinder.Core.Sources;
using FixFinder.Core.Teaching;

namespace FixFinder.Presentation;

/// <summary>
/// What Axiom has open and does, whichever page asked for it: the program open, the analyses run and the reports held, the history,
/// and a clone, a fix applied or a search online. Pages read from it and ask it to do things; it knows no page.
/// </summary>
public sealed partial class AnalysisSession : IDisposable
{
    private readonly IDesktop _desktop;
    private readonly FixSourceRegistry _sources = new();

    /// <summary>
    /// What the analyses found in each function during this session, so analysing again after an edit only follows the functions the
    /// edit could have changed.
    /// </summary>
    private readonly AnalysisCache _analysisCache = new();

    /// <summary>The failing inputs kept from earlier analyses, run again by each one while the history is kept.</summary>
    private readonly FailureLibrary _failures = FailureLibrary.Load();

    /// <summary>How each fix rule's fixes did in earlier analyses on this computer, kept beside the history while the history is kept.</summary>
    private readonly RuleHistory _fixRuleHistory = RuleHistory.Load();

    private readonly Dictionary<string, HeldAnalysis> _held = new(StringComparer.OrdinalIgnoreCase);

    private FixFinderLogger? _logger;
    private CancellationTokenSource? _stop;

    public AnalysisSession(IDesktop desktop)
    {
        _desktop = desktop;
        var stored = TokenStore.Load();
        Http.SetGitHubToken(stored.GitHubToken);
        Http.SetStackExchangeKey(stored.StackExchangeKey);

        var gitHub = new GitHubFixSource(Http);
        var stackOverflow = new StackOverflowFixSource(Http);
        var pythonDocumentation = new PythonDocumentationSource(Http);
        var microsoftLearn = new MicrosoftLearnSource(Http);
        var javaDocumentation = new OracleJavaDocumentationSource(Http);
        gitHub.Log += Log;
        stackOverflow.Log += Log;
        pythonDocumentation.Log += Log;
        microsoftLearn.Log += Log;
        javaDocumentation.Log += Log;
        foreach (var source in new IFixSource[] { gitHub, stackOverflow, pythonDocumentation, microsoftLearn, javaDocumentation }) _sources.Add(source);

        _sources.Log += Log;
    }

    public FixFinderHttpClient Http { get; } = new();

    /// <summary>What the person chose, as the Settings page changes it and every analysis follows it: one copy, so no two can differ.</summary>
    public Preferences Preferences { get; } = Preferences.Load();

    public CheckHistory History { get; } = CheckHistory.Load();

    /// <summary>The findings the person said to leave out of the list.</summary>
    public IgnoredFindings Ignored { get; } = IgnoredFindings.Load();

    /// <summary>The analysis running, or the last one that ran: the one place every page takes its progress from.</summary>
    public AnalysisActivity Activity { get; } = new();

    public RunInputs Inputs { get; } = new();

    /// <summary>The last analysis of each program in this session, the most recent first.</summary>
    public IReadOnlyList<HeldAnalysis> Held => [.. _held.Values.OrderByDescending(held => held.AnalysedAt)];

    public HeldAnalysis? HeldOf(string? file) => file is null ? null : _held.GetValueOrDefault(file);

    /// <summary>Every program analysed, by its last analysis, the most recent first.</summary>
    public IReadOnlyList<CheckedProject> Programs => ProjectList.Of(History.All);

    /// <summary>The program open, or null.</summary>
    public string? OpenFile { get; private set; }

    public LaunchPlan? Launch { get; private set; }

    public CodeLanguage Language { get; private set; } = CodeLanguage.Any;

    /// <summary>The language pasted code was analysed as, when it was worked out from the code rather than chosen.</summary>
    public CodeLanguage? WorkedOutLanguage { get; private set; }

    public HeldAnalysis? OpenReport => HeldOf(OpenFile);

    /// <summary>The findings of the program open: those found so far while it is analysed, and its report's otherwise.</summary>
    public IReadOnlyList<Finding> Findings { get; private set; } = [];

    /// <summary>What the program open printed when it was run.</summary>
    public ObservableCollection<OutputRow> Output { get; } = [];

    /// <summary>What is said before the report's own notes: what applying or undoing a fix did, or why it did not.</summary>
    public IReadOnlyList<string> SaidOfTheFix { get; private set; } = [];

    /// <summary>What is said where the program open could not be analysed: what went wrong, and why.</summary>
    public (string Title, string Why)? Problem { get; private set; }

    /// <summary>Whether an analysis, a folder's or a clone is running, so another cannot be started.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>What is being done, or that nothing is.</summary>
    public string Doing { get; private set; } = "Ready";

    /// <summary>Whether a program of its own, rather than one of a folder's, is being analysed now.</summary>
    public bool IsAnalysingTheOpenProgram { get; private set; }

    /// <summary>How far a file read in parts has got; null for one read whole.</summary>
    public ReadingProgress? Reading { get; private set; }

    /// <summary>Where the time and memory of the last analysis went, as measured, a stage to a line.</summary>
    public IReadOnlyList<string> Stages { get; private set; } = [];

    public string? LogPath => _logger?.FilePath;

    /// <summary>The program open, its report or its findings are others than before.</summary>
    public event Action? ReportChanged;

    /// <summary>Something started, stopped, or says something else of itself.</summary>
    public event Action? DoingChanged;

    /// <summary>A program's analysis began, in which the one watching wants to follow it.</summary>
    public event Action? AnalysisBegan;

    /// <summary>The analysis of the program open ended with a report.</summary>
    public event Action? AnalysisReported;

    private CheckDepth Depth => Preferences.Depth;

    private void Log(string message) => _logger?.Write(message);

    private void Say(bool busy, string doing)
    {
        IsBusy = busy;
        Doing = doing;
        DoingChanged?.Invoke();
    }

    public static bool SameFile(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    /// <summary>What a program is called: its file's name, or that it was pasted.</summary>
    public string NameOf(string? file) => IsPasted(file) ? "Pasted code" : Path.GetFileName(file ?? "");

    /// <summary>Ends whatever is running: one program's analysis, a folder's, or a clone.</summary>
    public void Stop()
    {
        if (_stop is null) return;
        Say(true, "Stopping…");
        _stop.Cancel();
    }

    /// <summary>
    /// Opens a program: its report of this session in full where one is held, and otherwise what the history keeps of it. False while
    /// another is being analysed, as the report shown is that one's until it ends.
    /// </summary>
    public bool Open(string file)
    {
        if (IsAnalysingTheOpenProgram) return SameFile(file, OpenFile);

        var held = HeldOf(file);
        StopFollowingSaves();
        OpenFile = file;
        Problem = null;
        Launch = TargetFactory.FromFile(file);
        Language = held?.Language ?? CodeLanguage.Of(file) ?? CodeLanguage.Any;
        WorkedOutLanguage = held?.WorkedOutLanguage;
        Stages = [];
        ShowReportOf(held);

        // Saves are followed for a program analysed on its own; a folder's programs were each analysed once, as they were.
        if (held is { CheckedAlone: true, Pasted: false } && Launch.ForReadingTheCode is { Ok: true }) FollowSaves(file);
        return true;
    }

    private void ShowReportOf(HeldAnalysis? held)
    {
        Output.Clear();
        foreach (var line in held?.Output ?? []) Output.Add(line);
        Findings = held?.Findings ?? [];
        SaidOfTheFix = [];
        ReportChanged?.Invoke();
    }

    /// <summary>Takes a program to analyse, in the language its file's name says, and analyses it straight away.</summary>
    public Task AnalyseFileAsync(string file)
    {
        if (IsBusy) return Task.CompletedTask;
        StopFollowingSaves();
        OpenFile = file;
        Language = CodeLanguage.Of(file) ?? CodeLanguage.Any;
        WorkedOutLanguage = null;
        Launch = TargetFactory.FromFile(file);
        return AnalyseAgainAsync();
    }

    /// <summary>Analyses the program open again - after it was changed, or given input and what it should print.</summary>
    public async Task AnalyseAgainAsync()
    {
        if (IsBusy || OpenFile is not { } file) return;

        // A full analysis reads the code as well, and does more besides.
        _readingAgain?.Cancel();
        IsAnalysingTheOpenProgram = true;
        Problem = null;
        Findings = [];
        Output.Clear();
        SaidOfTheFix = [];
        Reading = null;
        Stages = [];
        var depth = Depth;
        var name = NameOf(file);

        // Begun before anything is waited for, so from the press on every page shows this program and not the one before, and ended
        // whatever happens on the way.
        var analysis = Activity.Begin(file, name, depth == CheckDepth.Quick ? "Reading the code…" : "Looking at the project's libraries…");
        Say(true, $"Analysing {name}…");
        ReportChanged?.Invoke();
        AnalysisBegan?.Invoke();

        using var stop = new CancellationTokenSource();
        _stop = stop;
        (ActivityState State, string Said, CheckReport? Report) ended;
        try
        {
            ended = await AnalyseOpenProgramAsync(file, analysis, depth, stop.Token);
        }
        catch (OperationCanceledException)
        {
            ended = (ActivityState.Stopped, "Stopped. A file read in parts keeps the parts it finished, and analysing it again goes on from them.", null);
        }
        catch (Exception ex)
        {
            Log($"Axiom itself failed: {ex}");
            ended = (ActivityState.Failed, $"Axiom itself failed: {ex.Message}", null);
            Problem = ("Axiom itself failed.", ex.Message);
        }

        _stop = null;
        IsAnalysingTheOpenProgram = false;
        Activity.End(analysis, ended.State, ended.Said);
        Stages = [.. ended.Report?.Profile?.Said() ?? []];
        if (ended is { Report: null, State: ActivityState.Stopped }) Problem = ("Stopped", "The analysis was stopped before it finished, so it has no report.");
        Say(false, "Ready");
        ReportChanged?.Invoke();
        if (ended.Report is not null) AnalysisReported?.Invoke();
    }

    /// <summary>Sets the program open up to run, analyses it, and gives back how that ended, what is said of it, and its report where it has one.</summary>
    private async Task<(ActivityState State, string Said, CheckReport? Report)> AnalyseOpenProgramAsync(
        string file, int analysis, CheckDepth depth, CancellationToken stop)
    {
        // Before the program is set up to run, as a restore can make the environment it runs in. A quick analysis builds and runs
        // nothing, so the libraries it would need are left as they are.
        var startedAt = DateTime.UtcNow;
        var quick = depth == CheckDepth.Quick;
        var libraries = quick ? null : await LibrariesAsync(file, stop);

        // A quick analysis reads a program that cannot be run here - its compiler or its interpreter was not found - all the same.
        var planned = TargetFactory.FromFile(file);
        var launch = quick ? planned.ForReadingTheCode : planned;
        Launch = launch;
        if (!launch.Ok || launch.Spec is null)
        {
            Problem = ("That program cannot be run.", launch.Problem ?? "");
            return (ActivityState.Failed, $"That program cannot be run. {launch.Problem}".TrimEnd(), null);
        }

        launch = launch with { Spec = launch.Spec.WithArguments(Inputs.Arguments).WithInput(Inputs.TypedOrNothing) };
        Launch = launch;
        StartLog(launch);

        var expected = Inputs.Behaviour;
        var checker = new ProgramChecker(Http, _sources)
        {
            Language = Language,
            Expected = expected.IsEmpty ? null : expected,
            Cache = _analysisCache,
            PastChecks = History.ChecksOf(file),
            Failures = Preferences.KeepHistory ? _failures : null,
            FixRuleHistory = Preferences.KeepHistory ? _fixRuleHistory : null,
            SaveFixRuleHistory = Preferences.KeepHistory,
            WindowsRunUntilClosed = Preferences.WindowsRunUntilClosed,
            NotesFirst = libraries is null ? [] : [libraries],
            Limits = CheckLimits.For(depth),
            LargeFiles = Preferences.LargeFiles,
        };
        checker.FindingsChanged += FoundSoFar;
        checker.LineCaptured += Printed;
        checker.Log += Log;
        checker.ReadingProgressed += ReadSoFar;
        Follow(analysis, checker);
        Activity.Say(analysis, launch.NeedsCompiling && !quick ? "Compiling…" : "Reading the code…");

        try
        {
            var report = quick ? await checker.CheckCodeAsync(launch, stop) : await checker.CheckAsync(launch, stop);
            KeepReport(file, report, depth, startedAt);
            Activity.Found(analysis, report.Findings.Count);

            // Stop pressed while the program itself runs ends the program, and what was found is still reported.
            var how = stop.IsCancellationRequested ? "Stopped after" : "Finished in";
            return (ActivityState.Finished, $"{how} {Shown.TookExactly(Activity.Now.Took)}: {Shown.Counted(report.Findings.Count, "finding", "findings")}.", report);
        }
        finally
        {
            checker.FindingsChanged -= FoundSoFar;
            checker.LineCaptured -= Printed;
            checker.Log -= Log;
            checker.ReadingProgressed -= ReadSoFar;
        }
    }

    private void StartLog(LaunchPlan launch)
    {
        _logger?.Dispose();
        _logger = new FixFinderLogger(logDirectory: Path.Combine(DataFolder.Root, "Logs"));
        _logger.WriteSection("Check");
        _logger.Write($"language: {Language.Name}");
        if (launch.Compile is { } compile) _logger.Write($"build: {compile.DisplayCommandLine}");
        _logger.Write(launch.ReadsWithoutRunning ? $"read: {launch.ChosenFile}" : $"run: {launch.Spec!.DisplayCommandLine}");
    }

    /// <summary>Has what a checker says of its analysis kept in the one state the pages read.</summary>
    private void Follow(int analysis, ProgramChecker checker)
    {
        checker.Progress += (_, message) => Activity.Say(analysis, message);
        checker.WorkCounted += work => Activity.Count(analysis, work);
        checker.FindingsChanged += findings => Activity.Found(analysis, findings.Count);
    }

    /// <summary>The findings the analysis last said it had, while they have not been shown yet; null once they have.</summary>
    private IReadOnlyList<Finding>? _findingsToShow;

    /// <summary>
    /// Shows the findings so far once the window is free. Each time the analysis says them it says every one, and a big program's come
    /// one at a time, so the window shows the latest it was given rather than each list in turn.
    /// </summary>
    private void FoundSoFar(IReadOnlyList<Finding> findings)
    {
        if (Interlocked.Exchange(ref _findingsToShow, findings) is not null) return;
        _desktop.OnTheWindow(() =>
        {
            var latest = Interlocked.Exchange(ref _findingsToShow, null);
            if (latest is null || !IsAnalysingTheOpenProgram) return;
            Findings = latest;
            ReportChanged?.Invoke();
        });
    }

    private void Printed(CapturedLine line) =>
        _desktop.OnTheWindow(() =>
        {
            if (IsAnalysingTheOpenProgram) Output.Add(new OutputRow { DisplayLine = line.DisplayLine, IsError = line.IsError });
        });

    private ReadingProgress? _readingToShow;

    /// <summary>The same for how far a file read in parts has got: the latest, not each of the 50,000 a big one sends.</summary>
    private void ReadSoFar(ReadingProgress progress)
    {
        if (Interlocked.Exchange(ref _readingToShow, progress) is not null) return;
        _desktop.OnTheWindow(() =>
        {
            Reading = Interlocked.Exchange(ref _readingToShow, null);
            DoingChanged?.Invoke();
        });
    }

    /// <summary>
    /// What is done about the libraries the program's project names that are not on this computer, as Settings says: named, asked about,
    /// or restored. The note for the report, or null.
    /// </summary>
    private async Task<string?> LibrariesAsync(string file, CancellationToken stop, HashSet<string>? askedAbout = null)
    {
        // Finding out what is missing can start Python, or go: away from the window, so it does not stop.
        if (await Task.Run(() => LibraryRestore.PlanForAsync(file, stop), stop) is not { } plan) return null;
        if (askedAbout?.Add(plan.Manifest) == false) return plan.StillMissingNote;
        return await LibraryRestore.DecideAsync(plan, Preferences.RestoreLibraries, AskToRestoreAsync, ShowRestoring, stop);
    }

    /// <summary>Asks before anything is downloaded, saying what is missing, what would download it from where, into where - and the risk.</summary>
    private Task<bool> AskToRestoreAsync(RestorePlan plan) => _desktop.AskAsync(plan.Question, "Restore the libraries", "Leave them");

    private void ShowRestoring(RestorePlan plan) => Say(true, $"Restoring the libraries {plan.ManifestName} names, with {plan.Tool}…");

    /// <summary>Writes the finished analysis down and holds it, its notes first - pasted code, a Quick analysis, a fix applied - then what it found.</summary>
    private void KeepReport(string file, CheckReport report, CheckDepth depth, DateTime startedAt)
    {
        var notes = new List<string>();

        // Said first, as it bears on everything else: the code was analysed with nothing of its program beside it.
        if (IsPasted(file))
        {
            notes.Add($"This code was pasted in, so it was checked on its own, saved as {Path.GetFileName(file)}: anything else of its " +
                      "program - another file it imports, a file it reads - was not there with it.");
        }

        if (depth == CheckDepth.Quick) notes.Add(HeldAnalysis.QuickNote);

        // A fix applied with one press started this analysis, and it is said where the file as it was is kept.
        if (_afterApplying is { } applied) notes.Add(applied);
        _afterApplying = null;
        notes.AddRange(report.Notes);

        if (report.Run?.Run is { } run)
        {
            Output.Clear();
            foreach (var line in run.Lines) Output.Add(new OutputRow { DisplayLine = line.DisplayLine, IsError = line.IsError });
        }

        var subtitle = $"{NameOf(file)}  ·  {LanguageSaid}  ·  {Shown.DepthOf(depth)}  ·  analysed at {DateTime.Now:HH:mm}";
        var held = Remember(file, report, depth, checkedAlone: true, notes, [.. Output], subtitle, startedAt, Language, WorkedOutLanguage);
        Findings = held.Findings;

        _logger?.WriteSection("Findings");
        foreach (var finding in held.Findings) _logger?.Write(new FindingRow(finding) { Program = file }.AsText() + Environment.NewLine);

        // From now on every save of a program chosen as a file is read again at once.
        if (!IsPasted(file) && Launch is { Ok: true }) FollowSaves(file);
    }

    /// <summary>What a report calls the language: the one the file's name or the person gave, or the one worked out, and how.</summary>
    public string LanguageSaid => !Language.IsAny ? Language.Name
        : WorkedOutLanguage is { } workedOut ? $"{workedOut.Name}, worked out from the code" : "Language worked out";

    /// <summary>
    /// Writes an analysis to the history - or keeps it for this session only, when the history is not being saved - with how it compares
    /// with the last analysis of the same program, and holds its findings for the pages.
    /// </summary>
    /// <remarks>Five problems is good news or bad news depending on what there were before, and only the history knows which. Counts and times are kept, never code.</remarks>
    private HeldAnalysis Remember(
        string file, CheckReport report, CheckDepth depth, bool checkedAlone, IReadOnlyList<string> notes, IReadOnlyList<OutputRow> output,
        string subtitle, DateTime startedAt, CodeLanguage language, CodeLanguage? workedOutLanguage)
    {
        var ran = report.Run is not null;
        var now = CheckRecord.Of(file, report.Findings, ran: ran, size: report.Size, depth: depth);
        var last = History.LastTime(file);
        var before = History.ChecksOf(file);

        // The last analysis's findings themselves are to hand only when it was made in this session, and only then is a fixed one named.
        var lastFindings = last is not null && HeldOf(file) is { } heldBefore && heldBefore.Record.When == last.When ? heldBefore.RecordedFindings : null;

        var comparison = CheckComparison.Of(last, report.Findings, ran, lastFindings, [.. before.Skip(1)]) is { } compared
            ? compared with { Trend = CheckHistory.Trend(before, now) }
            : null;
        var sinceLastSaid = comparison?.Summary(now.When) ?? CheckHistory.Since(last, now);
        if (sinceLastSaid is not null && comparison?.Trend is { } trend) sinceLastSaid += " " + trend;

        // The kinds of mistake that turned up in other programs lately, read before this analysis is added to the history.
        IReadOnlyList<string> recurring = [.. RecurringMistakes.Of(History.All, now).Select(RecurringMistakes.Said)];

        // Recorded after the comparison, so this analysis is not compared with itself.
        History.Record(now, save: Preferences.KeepHistory);

        return _held[file] = new HeldAnalysis(
            now, report.Findings, report, depth == CheckDepth.Quick ? AnalysisKind.Quick : AnalysisKind.BuiltAndRun, now.When, comparison,
            sinceLastSaid, recurring, notes, output, subtitle, checkedAlone, IsPasted(file), startedAt, language, workedOutLanguage);
    }

    public void Dispose()
    {
        StopFollowingSaves();
        _readingAgain?.Cancel();
        _stop?.Cancel();
        _logger?.Dispose();
        Http.Dispose();
        DeletePastedCode();
    }
}
