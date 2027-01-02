using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Fingerprinting;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Logic;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;
using FixFinder.Core.Patching;
using FixFinder.Core.Ranking;
using FixFinder.Core.Sources;

namespace FixFinder.Core.Engine;

/// <summary>How a whole run turned out, in the terms a person would use.</summary>
public enum SessionResult
{
    CouldNotRun,

    RanFine,

    FailedSilently,

    NothingFound,

    FoundAdvice,

    FoundFix,
}

/// <summary>Everything one run produced, and everything the window needs to talk about it.</summary>
public sealed record SessionOutcome
{
    public required SessionResult Result { get; init; }

    public required string Headline { get; init; }

    public required string Detail { get; init; }

    public TargetSpec? Spec { get; init; }

    public TargetRunResult? Run { get; init; }
    public ParsedError? Error { get; init; }
    public ErrorFingerprint? Fingerprint { get; init; }

    public IReadOnlyList<FixCandidate> Candidates { get; init; } = [];

    public FixCandidate? Best { get; init; }

    public HarvestResult? Harvest { get; init; }

    public ApplyPlan? Plan { get; init; }

    public string? SourceRoot { get; init; }
    public IReadOnlyList<string> StackTraceFiles { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public InstalledPackage? Dependency { get; init; }

    /// <summary>
    /// How many search results came back about a different error, or another language, and were left out rather than shown
    /// as if they were about this one.
    /// </summary>
    public int LeftOutAsUnrelated { get; init; }

    public bool FailedToCompile { get; init; }

    /// <summary>
    /// Whether the program stopped because it asked for input and there was no more to read - which is said to the person,
    /// as what to type, rather than reported as a mistake in the program.
    /// </summary>
    public bool AskedForInput { get; init; }

    public bool CanApply => Plan is { CanApply: true };
}

/// <summary>Runs the program, reads the crash, searches and ranks answers, and works out whether the best one fits the program.</summary>
public sealed class FixFinderSession(FixFinderHttpClient http, FixSourceRegistry sources)
{
    private const int CandidatesToOpen = 3;

    // abort() ends a C or C++ program with 3 on Windows, and a race with another thread can stop it printing why first.
    private const int WindowsAbortExitCode = 3;

    // A fast fail, 0xC0000409, ends a program at once, without an exception any handler sees: abort() ends one the UCRT gcc
    // builds against that way, after raising SIGABRT, which Axiom's crash report hears.
    private const int FastFailExitCode = unchecked((int)0xC0000409);

    public CodeLanguage Language { get; init; } = CodeLanguage.Any;

    public ExpectedBehaviour? Expected { get; init; }

    public bool SearchOnline { get; init; } = true;

    public bool CheckLogic { get; init; } = true;

    private string? _chosen;

    private ParserRegistry? _registry;

    private ParserRegistry Parsers => _registry ??= Language.Parsers();

    public event Action<string>? Progress;

    public event Action<string>? Log;
    public event Action<CapturedLine>? LineCaptured;

    public async Task<SessionOutcome> RunAsync(
        LaunchPlan launch,
        SearchBudget? budget = null,
        CancellationToken cancellationToken = default)
    {
        _chosen = launch.ChosenFile;

        if (!launch.Ok)
        {
            return new SessionOutcome
            {
                Result = SessionResult.CouldNotRun,
                Headline = "That program could not be run.",
                Detail = launch.Problem ?? "No reason was given.",
            };
        }

        IReadOnlyList<CapturedLine>? buildOutput = null;

        if (launch.Compile is { } compile)
        {
            var (built, build) = await BuildAsync(compile, launch, budget, cancellationToken);
            if (built is not null) return built;

            buildOutput = build?.Lines;
        }

        return await RunAsync(launch.Spec!, budget, cancellationToken, launch.SourceFolder, buildOutput, SanitizerFor(launch), CrashReportFor(launch));
    }

    public Func<CancellationToken, Task<TargetRunResult?>>? SanitizerFor(LaunchPlan launch) =>
        launch is { Compile: not null, ChosenFile: { } chosen, Spec: { } run } ? SanitizerFor(chosen, run) : null;

    private Func<CancellationToken, Task<TargetRunResult?>>? SanitizerFor(string source, TargetSpec run)
    {
        if (CompiledLanguages.PrepareSanitized(source, run) is not { } plan) return null;

        return cancellationToken => BuildAndRunAgainAsync(plan, "The AddressSanitizer build", cancellationToken);
    }

    /// <summary>
    /// For a C or C++ program gcc builds, a second build with Axiom's crash report and a run of it, to find where a program
    /// that crashed without a word crashed - null for any other program. The copy is built only once it is asked for.
    /// </summary>
    public Func<CancellationToken, Task<TargetRunResult?>>? CrashReportFor(LaunchPlan launch)
    {
        if (launch is not { Compile: not null, ChosenFile: { } chosen, Spec: { } run } || CompiledLanguages.CrashReportBuilder(chosen) is null) return null;

        return cancellationToken => CompiledLanguages.PrepareCrashReported(chosen, run) is { } plan
            ? BuildAndRunAgainAsync(plan, "The build with Axiom's crash report", cancellationToken)
            : Task.FromResult<TargetRunResult?>(null);
    }

    /// <summary>A second build of the program and a run of what it built - null when the build did not work.</summary>
    private async Task<TargetRunResult?> BuildAndRunAgainAsync(BuildAndRun plan, string whichBuild, CancellationToken cancellationToken)
    {
        var runner = new TargetRunner(Parsers);

        void ForwardLog(string message) => Log?.Invoke(message);
        runner.Log += ForwardLog;

        try
        {
            Log?.Invoke(plan.Explanation);

            var build = await runner.RunAsync(plan.Compile, cancellationToken);

            if (build.Outcome != RunOutcome.ExitedClean)
            {
                Log?.Invoke($"{whichBuild} did not work, so the crash stays unlocated: {build.Explanation}");
                return null;
            }

            return await runner.RunAsync(plan.Run, cancellationToken);
        }
        finally
        {
            runner.Log -= ForwardLog;
            if (plan.UsedOnce is { } usedOnce)
            {
                try { Directory.Delete(usedOnce, recursive: true); }
                catch (Exception held) when (held is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private async Task<(SessionOutcome? Outcome, TargetRunResult? Build)> BuildAsync(
        TargetSpec compile, LaunchPlan launch, SearchBudget? budget, CancellationToken cancellationToken)
    {
        Progress?.Invoke("Compiling...");

        var runner = new TargetRunner(Parsers);

        void ForwardLog(string message) => Log?.Invoke(message);
        void ForwardLine(CapturedLine line) => LineCaptured?.Invoke(line);

        runner.Log += ForwardLog;
        runner.LineCaptured += ForwardLine;

        TargetRunResult build;

        try
        {
            build = await runner.RunAsync(compile, cancellationToken);
        }
        finally
        {
            runner.Log -= ForwardLog;
            runner.LineCaptured -= ForwardLine;
        }

        if (build.Outcome == RunOutcome.LaunchFailed)
        {
            return (new SessionOutcome
            {
                Result = SessionResult.CouldNotRun,
                Headline = "The compiler could not be started.",
                Detail = build.LaunchError ?? "Windows refused to start it, and did not say why.",
                Spec = compile, Run = build,
            }, build);
        }

        if (build.Outcome == RunOutcome.ExitedClean)
        {
            Log?.Invoke("Build succeeded.");
            return (null, build);
        }

        Log?.Invoke($"Build failed: {build.Explanation}");

        if (DiskFull.Stopped(build.ExitCode, build.Lines))
        {
            return (new SessionOutcome
            {
                Result = SessionResult.CouldNotRun,
                Headline = "The disk is full.",
                Detail = "The compiler stopped because there is no room left on the disk, which says nothing of the code. Free some space, then analyse it again.",
                Spec = compile, Run = build, SourceRoot = launch.SourceFolder,
            }, build);
        }

        if (build.Error is null)
        {
            return (new SessionOutcome
            {
                Result = SessionResult.NothingFound,
                Headline = "It did not compile.",
                Detail =
                    $"The compiler exited {build.ExitCode}, but nothing in its output parsed as a " +
                    "diagnostic, so there is no reliable text to look up. The full output is below.",
                Spec = compile, Run = build, FailedToCompile = true,
                SourceRoot = launch.SourceFolder,
            }, build);
        }

        return (await SearchForAsync(
            build, build.Error, compile, budget, launch.SourceFolder, failedToCompile: true,
            cancellationToken: cancellationToken), build);
    }

    public async Task<SessionOutcome> RunAsync(
        TargetSpec spec,
        SearchBudget? budget = null,
        CancellationToken cancellationToken = default,
        string? sourceFolder = null,
        IReadOnlyList<CapturedLine>? buildOutput = null,
        Func<CancellationToken, Task<TargetRunResult?>>? rerunWithSanitizer = null,
        Func<CancellationToken, Task<TargetRunResult?>>? rerunWithCrashReport = null)
    {
        var warnings = new List<string>();

        Progress?.Invoke($"Running {Path.GetFileName(spec.ExecutablePath)}...");

        var runner = new TargetRunner(Parsers);

        void ForwardLog(string message) => Log?.Invoke(message);
        void ForwardLine(CapturedLine line) => LineCaptured?.Invoke(line);

        runner.Log += ForwardLog;
        runner.LineCaptured += ForwardLine;

        TargetRunResult run;

        try
        {
            run = await runner.RunAsync(spec, cancellationToken);
        }
        finally
        {
            runner.Log -= ForwardLog;
            runner.LineCaptured -= ForwardLine;
        }

        if (run.Outcome == RunOutcome.LaunchFailed)
        {
            return new SessionOutcome
            {
                Result = SessionResult.CouldNotRun,
                Headline = "That program could not be started.",
                Detail = run.LaunchError ?? "Windows refused to start it, and did not say why.",
                Spec = spec, Run = run,
            };
        }

        return await ContinueFromAsync(
            run, spec, budget, sourceFolder, failedToCompile: false,
            warnings: warnings, cancellationToken: cancellationToken,
            buildOutput: buildOutput, rerunWithSanitizer: rerunWithSanitizer, rerunWithCrashReport: rerunWithCrashReport);
    }

    public async Task<SessionOutcome> ContinueFromAsync(
        TargetRunResult run,
        TargetSpec spec,
        SearchBudget? budget = null,
        string? sourceFolder = null,
        bool failedToCompile = false,
        List<string>? warnings = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<CapturedLine>? buildOutput = null,
        Func<CancellationToken, Task<TargetRunResult?>>? rerunWithSanitizer = null,
        Func<CancellationToken, Task<TargetRunResult?>>? rerunWithCrashReport = null)
    {
        if (WindowsRefused(run) is { } refusal)
        {
            return new SessionOutcome
            {
                Result = SessionResult.CouldNotRun,
                Headline = "Windows would not start the program.",
                Detail = $"It was built, but when it was started Windows refused it: \"{refusal}\" Smart App Control, or another " +
                         "Application Control policy, does that to a program it has not seen before however correct the program is, " +
                         "so this run says nothing about the code. The findings from reading the code do not depend on running it.",
                Spec = spec, Run = run, Warnings = warnings ?? [],
            };
        }

        var error = ReportedFailure(run);

        // A check of the C++ library's that failed names the line of the library's header it is on, not the line of the
        // program that called the library; a copy built with Axiom's crash report says which line that was.
        if (error is { ExceptionType: CppLibraryCheckParser.LibraryCheck } && rerunWithCrashReport is not null)
        {
            Progress?.Invoke("It stopped at a check of the C++ library's - building it again with a crash report to find the line that called it...");

            var reported = await rerunWithCrashReport(cancellationToken);
            NoteRefused(reported, CrashReportRefused, ref warnings);

            // The report's calls run from the library's function to the program's, and the program's is the one chosen.
            if (reported is { Error: { ExceptionType: CppLibraryCheckParser.LibraryCheck, CulpritFrame: { Line: not null } called } located } &&
                called.Origin is not (FrameOrigin.Runtime or FrameOrigin.ThirdParty))
            {
                (warnings ??= []).Add(
                    "It stopped at a check of the C++ library's own, whose message names the line of the library's header the " +
                    "check is on, not the line of the program that called it. So Axiom built it again with a crash report of its " +
                    "own, which says where each call on the stack was - addr2line reads those back to lines - and ran it once " +
                    "more. The error shown is from that second run.");

                return await SearchForAsync(
                    reported, located, spec, budget, sourceFolder, failedToCompile: false,
                    warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput);
            }
        }

        // Linux's and macOS's own libraries stop a program that misuses its memory with a line of their own - free(): invalid
        // pointer - that names no line of it. AddressSanitizer's report of the same mistake does.
        if (error is { LanguageId: "gcc", Frames.Count: 0 } && run.Outcome == RunOutcome.Crashed && rerunWithSanitizer is not null)
        {
            Progress?.Invoke("What it printed as it crashed names no line of it - building it again with AddressSanitizer to find where and why...");

            var checkedRun = await rerunWithSanitizer(cancellationToken);
            NoteRefused(checkedRun, SanitizerRefused, ref warnings);

            if (checkedRun is { Error: { CulpritFrame.Line: not null } placed })
            {
                (warnings ??= []).Add(
                    $"It crashed saying only \"{error.Message}\", which names no line of the program, so Axiom rebuilt it with " +
                    "AddressSanitizer, which checks every memory access, and ran it once more. The error shown is from that second run.");

                return await SearchForAsync(
                    checkedRun, placed, spec, budget, sourceFolder, failedToCompile: false,
                    warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput);
            }
        }

        if (error is null)
        {
            var wentWrong = run.Outcome is RunOutcome.Crashed or RunOutcome.ExitedNonZero;
            var abortedSilently = run.Outcome == RunOutcome.ExitedNonZero && run.ExitCode == WindowsAbortExitCode;

            if (run.Outcome == RunOutcome.Crashed || abortedSilently)
            {
                TargetRunResult? sanitized = null;

                if (rerunWithSanitizer is not null)
                {
                    Progress?.Invoke("It crashed without a word - rebuilding it to find where and why...");

                    sanitized = await rerunWithSanitizer(cancellationToken);
                    NoteRefused(sanitized, SanitizerRefused, ref warnings);
                }

                // Without AddressSanitizer, or when its run named no line, a program gcc built is built again with a crash
                // report of Axiom's - for an abort too, which the report hears before abort() ends the program, whether with
                // 3 or with a fast fail. A fast fail that is not an abort's leaves the report nothing to print.
                TargetRunResult? reported = null;

                if (sanitized is not { Error.CulpritFrame.Line: not null } && rerunWithCrashReport is not null)
                {
                    Progress?.Invoke("It crashed without a word - building it again with a crash report to find where...");

                    reported = await rerunWithCrashReport(cancellationToken);
                    NoteRefused(reported, CrashReportRefused, ref warnings);
                }

                // The crash report's error is shown when it is the only one, or names a line AddressSanitizer's did not.
                if (reported is { Outcome: RunOutcome.Crashed or RunOutcome.ExitedNonZero, Error: { } reportedError } &&
                    reportedError.RawText.Contains(NativeCrashReport.Marker, StringComparison.Ordinal) &&
                    (sanitized?.Error is null || reportedError.CulpritFrame?.Line is not null))
                {
                    (warnings ??= []).Add(
                        "It crashed without printing anything, so Axiom built it again with a crash report of its own, which " +
                        "says what stopped the program - an exception, or abort() - and where each call on the stack was - " +
                        "addr2line reads those back to lines - and ran it once more. The error shown is from that second run.");

                    // With no line, the user is told when it is Windows, not the report, that kept the line from being known.
                    if (reportedError.CulpritFrame?.Line is null && NativeCrashReport.Addr2Line() is { } addr2line &&
                        ProgramAddresses.WhyWindowsRefuses(addr2line) is { } refused)
                    {
                        warnings.Add(
                            $"{refused} addr2line is what reads the places the crash report gave back to lines, so which line it " +
                            "crashed on is not known.");
                    }

                    return await SearchForAsync(
                        reported, reportedError, spec, budget, sourceFolder, failedToCompile: false,
                        warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput);
                }

                // gcc gives a function that hands back its own local's address a null pointer to hand back, and the crash is wherever that
                // is read first: the function the compiler warned of is where the mistake is.
                if (sanitized is { Error.ExceptionType: "SEGV" } && buildOutput is { Count: > 0 } && CrashingWarning(buildOutput) is { } handedBack && IsOfALocalHandedBack(handedBack))
                {
                    (warnings ??= []).Add(
                        "It crashed without printing anything, so Axiom rebuilt it with AddressSanitizer and ran it once more: it read memory it may not. " +
                        "The compiler had warned of a function that gives back the address of one of its own variables, which is gone once it ends: that is the error shown.");

                    return await SearchForAsync(
                        sanitized, handedBack, spec, budget, sourceFolder, failedToCompile: false,
                        warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput);
                }

                if (sanitized is { Error: { } located })
                {
                    (warnings ??= []).Add(
                        "It crashed without printing anything, so Axiom rebuilt it to find where and why - with " +
                        "AddressSanitizer, and for C++ a handler that names an exception nothing caught - and ran it once " +
                        "more. The error shown is from that second run.");

                    return await SearchForAsync(
                        sanitized, located, spec, budget, sourceFolder, failedToCompile: false,
                        warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput);
                }
            }

            if (wentWrong && buildOutput is { Count: > 0 } && CrashingWarning(buildOutput) is { } warned)
            {
                return await SearchForAsync(
                    run, warned, spec, budget, sourceFolder, failedToCompile: false,
                    warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput);
            }

            if (run.Outcome == RunOutcome.ExitedClean && (buildOutput is { Count: > 0 } || rerunWithSanitizer is not null))
            {
                if (buildOutput is { Count: > 0 } && SilentBugWarning(buildOutput) is { } bug)
                {
                    (warnings ??= []).Add(
                        "It ran without failing, but the compiler warned about a mistake that does not always show when " +
                        "the program runs - it depends on what happens to be in memory - so it is treated as the error.");

                    return await SearchForAsync(
                        run, bug, spec, budget, sourceFolder, failedToCompile: false,
                        warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput, ranWithoutFailing: true);
                }

                if (rerunWithSanitizer is not null)
                {
                    Progress?.Invoke("It ran without failing - checking it once more under AddressSanitizer...");

                    var checkedRun = await rerunWithSanitizer(cancellationToken);
                    NoteRefused(checkedRun, SanitizerRefused, ref warnings);

                    if (checkedRun is { Error: { } found })
                    {
                        (warnings ??= []).Add(
                            "It ran without failing, so Axiom rebuilt it with AddressSanitizer, which checks every memory " +
                            "access, and ran it once more. That run found a mistake the first one happened to survive. The " +
                            "error shown is from that second run.");

                        return await SearchForAsync(
                            checkedRun, found, spec, budget, sourceFolder, failedToCompile: false,
                            warnings: warnings, cancellationToken: cancellationToken, buildOutput: buildOutput, ranWithoutFailing: true);
                    }
                }
            }

            if (CheckLogic && _chosen is { } chosen && run.Outcome is RunOutcome.ExitedClean or RunOutcome.TimedOut or RunOutcome.Crashed)
            {
                if (run.Outcome == RunOutcome.ExitedClean && Expected is { IsEmpty: false } expected)
                    return await LogicAsync(run, spec, chosen, expected, budget, sourceFolder, warnings, cancellationToken);

                if (StaticLogicError(chosen, run.Outcome) is { } logic)
                {
                    (warnings ??= []).Add(run.Outcome switch
                    {
                        RunOutcome.TimedOut => "It never finished, and the code has a loop that cannot end - nothing inside it moves it on.",
                        RunOutcome.Crashed => "It crashed without a word, and the code does something that crashes on some systems and not others.",
                        _ => "It ran without failing, but the code has a logic mistake that makes it do something other than what it sets out to.",
                    });

                    return await SearchForAsync(
                        run, logic, spec, budget, sourceFolder, failedToCompile: false,
                        warnings: warnings, cancellationToken: cancellationToken, ranWithoutFailing: true);
                }
            }

            return new SessionOutcome
            {
                Result = wentWrong ? SessionResult.FailedSilently : SessionResult.RanFine,
                Headline = NoErrorHeadline(run),
                Detail = NoErrorDetail(run),
                Spec = spec, Run = run, Warnings = warnings ?? [],
                SourceRoot = Directory.Exists(sourceFolder ?? "") ? sourceFolder : null,
            };
        }

        if (AskedForInput(error, run.Lines, sourceFolder, nothingTyped: string.IsNullOrEmpty(spec.StandardInput)))
            return NeedsInput(run, error, spec, sourceFolder);

        return await SearchForAsync(
            run, error, spec, budget, sourceFolder, failedToCompile,
            warnings: warnings, cancellationToken: cancellationToken, ranWithoutFailing: run.ExitCode == 0);
    }

    /// <summary>
    /// The failure the run reported, or null when it reported none. A program that finished and told Windows it
    /// succeeded did not crash, whatever it printed: text only the last-resort reading picked out - "error at 4:
    /// expected a name", from an interpreter reporting a mistake in the script it was given, or "Error: choose 1 to 4"
    /// from a menu - is the program's own output, not a runtime's report of it failing.
    /// </summary>
    /// <remarks>
    /// The same holds of a program in one of the languages FixFinder checks that ended with an ordinary failing code:
    /// each of those runtimes has a parser for the way it reports a failure, so "Error: the file of marks is empty"
    /// printed before sys.exit(1) is the program's message on its way out. An abort, or a code only a crash gives, is
    /// still the runtime's - a C assert prints "Assertion failed" and aborts.
    /// </remarks>
    private ParsedError? ReportedFailure(TargetRunResult run)
    {
        if (run is not { Error.LanguageId: GenericParserId, ExitCode: { } code }) return run.Error;
        if (code == 0) return null;

        var checkedLanguage = _chosen is { } chosen && CodeLanguage.Of(chosen) is not null;
        return checkedLanguage && code != WindowsAbortExitCode && !RunClassifier.IsKnownCrash(code) ? null : run.Error;
    }

    private const string GenericParserId = "generic";

    /// <summary>
    /// The words Windows gives when it will not start a program - the messages for errors 4551 and 1260 - which a
    /// launcher such as go run or dotnet run prints and then fails with, having built the program and been refused it.
    /// </summary>
    private static readonly string[] RefusalMessages =
    [
        "An Application Control policy has blocked this file.",
        "This program is blocked by group policy.",
    ];

    /// <summary>Windows' own sentence refusing to start the program, when a failed run printed one.</summary>
    internal static string? WindowsRefused(TargetRunResult run) =>
        run.ExitCode is 0 ? null : RefusalMessages.FirstOrDefault(message =>
            run.Lines.Any(line => line.Text.Contains(message, StringComparison.Ordinal)));

    /// <summary>
    /// Whether the program stopped because it asked for input and there was no more to read - by what each language does when
    /// a read finds the input at its end, each seen in a real run with nothing typed. Where the same sign has another cause -
    /// Lua's io.read("n") gives nil for text that is not a number too, and Rust's ParseIntError { kind: Empty } is a blank line
    /// as much as no line - it is taken as asking for input only when nothing at all was typed.
    /// </summary>
    /// <param name="printed">What the run printed: Elixir names the :eof a read gave back there, not in its message.</param>
    /// <param name="sourceFolder">Where the program is, for a file the error names by its name alone.</param>
    internal static bool AskedForInput(ParsedError error, IReadOnlyList<CapturedLine> printed, string? sourceFolder, bool nothingTyped)
    {
        var message = error.Message ?? "";

        return error.LanguageId switch
        {
            "python" => error.ExceptionType == "EOFError" && message.Contains("EOF when reading a line", StringComparison.Ordinal),
            "java" => error.ExceptionType == "java.util.NoSuchElementException" &&
                      error.Frames.Any(frame => frame.Symbol?.Contains("Scanner", StringComparison.Ordinal) == true),
            // kotlin.io.ReadAfterEOFException: EOF has already been reached, from readln() - or Java's own, from a Scanner.
            "kotlin" => error.ShortExceptionType == "ReadAfterEOFException" ||
                        error.ExceptionType == "java.util.NoSuchElementException" && error.Frames.Any(frame => frame.Symbol?.Contains("Scanner", StringComparison.Ordinal) == true),
            // readLine() gives nil at the end of the input, and the ! on its line stops the program there.
            "swift" => message == "Unexpectedly found nil while unwrapping an Optional value" && LineStoppedAt(error, sourceFolder) is { } swiftLine &&
                       Regex.IsMatch(swiftLine.Line, @"\breadLine\s*\(\s*\)"),
            // java.io.EOFException: Console has reached end of input, at scala.io.StdIn.readInt.
            "scala" => error.ExceptionType == "java.io.EOFException" &&
                       error.Frames.Any(frame => frame.Symbol?.StartsWith("scala.io.StdIn", StringComparison.Ordinal) == true),
            // At line 4 of file main.f90 (unit = 5, file = 'stdin') / Fortran runtime error: End of file.
            "fortran" => error.ExceptionType == Parsing.Parsers.FortranParser.RuntimeError && message == "End of file" &&
                         error.RawText.Contains("file = 'stdin'", StringComparison.Ordinal),
            // The arguments String.trim/1 was given: # 1 :eof - what IO.gets gives back at the end of the input.
            "elixir" => error.ExceptionType == "FunctionClauseError" && printed.Any(line => line.Text.Trim() == ":eof"),
            // undefined method `chomp' for nil, on a line that reads with gets - which gives nil at the end of the input.
            "ruby" => error.ExceptionType == "NoMethodError" && message.Contains("for nil", StringComparison.Ordinal) &&
                      LineStoppedAt(error, sourceFolder) is { } rubyLine && Regex.IsMatch(rubyLine.Line, @"\bgets\b"),
            "rust" => nothingTyped && message.Contains("kind: Empty", StringComparison.Ordinal) &&
                      LineStoppedAt(error, sourceFolder) is { } rustLine && rustLine.Program.Contains("read_line(", StringComparison.Ordinal),
            // Console.ReadLine() gives null at the end of the input, and int.Parse(null) or typed.Length is where it shows.
            "csharp" => error.ExceptionType is "System.ArgumentNullException" or "System.NullReferenceException" &&
                        UsesWhatWasRead(error, sourceFolder, @"(?:System\.)?Console\.ReadLine\(\)"),
            "fsharp" => error.ExceptionType == "System.NullReferenceException" &&
                        UsesWhatWasRead(error, sourceFolder, @"(?:(?:System\.)?Console|stdin)\.ReadLine\(\)"),
            "dart" => message.StartsWith("Null check operator used on a null value", StringComparison.Ordinal) &&
                      UsesWhatWasRead(error, sourceFolder, @"stdin\.readLineSync\("),
            "lua" => nothingTyped && Regex.Match(message, @"a nil value \((?:local|global) '(?<name>[A-Za-z_]\w*)'\)") is { Success: true } nil &&
                     LineStoppedAt(error, sourceFolder) is { } luaLine &&
                     Regex.IsMatch(luaLine.Program, $@"\b{Regex.Escape(nil.Groups["name"].Value)}\s*=\s*io\.read\("),
            _ => false,
        };
    }

    /// <summary>
    /// Whether the line the program stopped at uses what a read gave it: the read itself, or a name a read was put into -
    /// <c>string? typed = Console.ReadLine();</c> and then <c>int.Parse(typed!)</c>.
    /// </summary>
    private static bool UsesWhatWasRead(ParsedError error, string? sourceFolder, string read)
    {
        if (LineStoppedAt(error, sourceFolder) is not { } stopped) return false;
        if (Regex.IsMatch(stopped.Line, read)) return true;

        return Regex.Matches(stopped.Program, $@"\b(?<name>[A-Za-z_]\w*)\s*=\s*{read}")
            .Any(assigned => Regex.IsMatch(stopped.Line, $@"\b{Regex.Escape(assigned.Groups["name"].Value)}\b"));
    }

    /// <summary>
    /// The line of the program the error stopped at, and the whole program - from the program's folder when the error names
    /// its file by name alone, as Lua's and Java's do.
    /// </summary>
    private static (string Line, string Program)? LineStoppedAt(ParsedError error, string? sourceFolder)
    {
        if ((error.CulpritFrame ?? error.Frames.FirstOrDefault()) is not { File: { } file, Line: { } number }) return null;

        var path = Path.IsPathRooted(file) && File.Exists(file)
            ? file
            : sourceFolder is null ? null : Path.Combine(sourceFolder, Path.GetFileName(file));

        try
        {
            if (path is null || !File.Exists(path)) return null;
            var lines = File.ReadAllLines(path);
            return number >= 1 && number <= lines.Length ? (lines[number - 1], string.Join("\n", lines)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static SessionOutcome NeedsInput(TargetRunResult run, ParsedError error, TargetSpec spec, string? sourceFolder)
    {
        var typed = spec.StandardInput is { Length: > 0 } input
            ? input.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').Length
            : 0;

        return new SessionOutcome
        {
            Result = SessionResult.NothingFound,
            AskedForInput = true,
            Headline = typed == 0
                ? "It stopped to ask for input, and there was nobody to type it."
                : $"It asked for more input than the {typed} line{(typed == 1 ? "" : "s")} you gave it.",
            Detail = typed == 0
                ? "Axiom runs the program without a keyboard, so the moment it asked for input it got none and " +
                  "stopped - before it could reach anything else that might be wrong. Type the answers it should read " +
                  "into the input box, one per line, and run it again."
                : "Every line in the input box was read, and then it asked for another. Add the rest of the answers, " +
                  "one per line, and run it again.",
            Spec = spec,
            Run = run,
            Error = error,
            SourceRoot = Directory.Exists(sourceFolder ?? "") ? sourceFolder : null,
        };
    }

    private async Task<SessionOutcome> SearchForAsync(
        TargetRunResult run,
        ParsedError error,
        TargetSpec spec,
        SearchBudget? budget,
        string? sourceFolder,
        bool failedToCompile,
        List<string>? warnings = null,
        IReadOnlyList<ParsedError>? remaining = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<CapturedLine>? buildOutput = null,
        bool ranWithoutFailing = false,
        LocalFixFound? decided = null)
    {
        warnings ??= [];

        var searchWeb = SearchOnline && error.LanguageId != "logic";

        var fingerprint = FingerprintBuilder.Build(error);
        var stackFiles = FilesIn(error);

        var others = remaining ?? Parsers.Others(error, run.Lines);
        var dependency = InstalledPackages.From(stackFiles);

        if (dependency is { } package)
            Log?.Invoke($"The crash went through {package.Name}, installed at {package.Root}");

        Log?.Invoke($"Detected: {error.Summary} (confidence {error.Confidence})");

        var rootResult = SourceRootResolver.Resolve(userSpecified: null, error, spec);

        var sourceRoot = rootResult.Path ?? (Directory.Exists(sourceFolder ?? "") ? sourceFolder : null);

        if (sourceRoot is null)
        {
            warnings.Add(
                "Axiom could not work out where this program's source code is, so it can " +
                "show you a fix but cannot apply one.");
        }
        else
        {
            Log?.Invoke($"Source root: {sourceRoot} ({rootResult.Explanation})");
        }

        var suggestion = decided is null ? RuntimeSuggestion.For(error, sourceRoot) : null;

        using var stopLocal = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var localFix = decided is not null
            ? Task.FromResult<LocalFixFound?>(decided)
            : suggestion is null
            ? Task.Run(
                () => LocalFixAsync(run, error, others, spec, sourceRoot, failedToCompile, buildOutput, stopLocal.Token),
                CancellationToken.None)
            : Task.FromResult<LocalFixFound?>(null);

        Progress?.Invoke(!searchWeb
            ? "Working out the fix from your code..."
            : suggestion is null
            ? "Looking for a published fix, and working one out from your code..."
            : "Looking for a published fix...");

        AggregateSearchResult search;

        try
        {
            search = searchWeb
                ? await sources.SearchAsync(fingerprint, budget ?? SearchBudget.Default, enabled: null, cancellationToken)
                : new AggregateSearchResult([], [], 0);
        }
        catch
        {
            stopLocal.Cancel();
            await Task.WhenAny(localFix);
            throw;
        }

        foreach (var failure in search.Failures) warnings.Add(failure);

        // Only what is about this very error is shown: a result about another error, or another language, would be
        // somebody else's fix, and offered as this one it makes the real problem harder to understand.
        var judged = CandidateRanker.Rank(search.Candidates, fingerprint);
        foreach (var candidate in judged) candidate.Relevance = RelevanceCheck.Of(candidate, fingerprint);

        IReadOnlyList<FixCandidate> ranked = [.. judged.Where(candidate => candidate.Relevance!.IsAboutThisProblem)];
        var leftOut = judged.Count - ranked.Count;
        if (leftOut > 0) Log?.Invoke($"Left out {leftOut} of {judged.Count} results as about a different error or another language.");

        // FixFinder's own fixes are worked out from this program, so they are about it, and they come first.
        FixCandidate Own(FixCandidate candidate)
        {
            candidate.Relevance = RelevanceCheck.Of(candidate, fingerprint);
            return candidate;
        }

        if (suggestion is not null)
        {
            Log?.Invoke($"{error.LanguageId} suggested a correction itself: {suggestion.Title}");

            ranked = [Own(suggestion), .. ranked];
        }

        else if (await localFix is { } local)
        {
            Log?.Invoke($"Worked out a fix from the code itself: {local.Candidate.Title}");

            ranked = [Own(local.Candidate), .. ranked];

            if (!stackFiles.Contains(local.File, StringComparer.OrdinalIgnoreCase)) stackFiles = [.. stackFiles, local.File];
        }

        if (MissingModule.For(error, spec) is { } install)
        {
            Log?.Invoke($"The interpreter is missing a package: {install.Command}");

            ranked = [Own(install), .. ranked];
        }

        else if (MissingDependency.For(error, spec) is { } dependencyInstall)
        {
            Log?.Invoke($"A dependency is missing: {dependencyInstall.Title}");

            ranked = [Own(dependencyInstall), .. ranked];
        }

        if (ranked.Count == 0)
        {
            return new SessionOutcome
            {
                Result = SessionResult.NothingFound,
                Headline = failedToCompile ? $"It did not compile: {error.Summary}"
                    : error.ExceptionType == JavaStackTraceParser.LauncherError ? $"Java could not start it: {error.Message}"
                    : ranWithoutFailing ? $"It ran, but: {error.Summary}"
                    : $"It crashed: {error.Summary}",
                Detail = searchWeb
                    ? NothingFoundDetail(fingerprint, search.Failures, (budget ?? SearchBudget.Default).Cache, leftOut)
                    : $"Axiom found this in the code but could not work out a change it could check: {error.Message}.",
                Spec = spec, Run = run, Error = error, Fingerprint = fingerprint, FailedToCompile = failedToCompile,
                SourceRoot = sourceRoot, StackTraceFiles = stackFiles, Warnings = warnings, Dependency = dependency,
                LeftOutAsUnrelated = leftOut,
            };
        }

        Progress?.Invoke($"Checking the best of {ranked.Count} results...");

        var harvester = new PatchHarvester(http);
        harvester.Log += message => Log?.Invoke(message);

        HarvestResult? bestHarvest = null;
        ApplyPlan? bestPlan = null;
        var best = ranked[0];

        foreach (var candidate in ranked.Take(CandidatesToOpen))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var harvest = await harvester.HarvestAsync(candidate, budget?.Cache, cancellationToken);
            bestHarvest ??= harvest;

            if (!harvest.HasAppliablePatch || sourceRoot is null) continue;

            var plan = new PatchPlanner().Plan(
                harvest.Patches[0], new SourcePathMapper(sourceRoot, stackFiles), stackFiles);

            if (!plan.CanApply)
            {
                Log?.Invoke($"{candidate.Id}: has a patch, but it will not apply here - {plan.Explanation}");
                continue;
            }

            if (candidate.Score < CandidateRanker.AutoAppliableFloor)
            {
                Log?.Invoke(
                    $"{candidate.Id}: its patch applies, but it only scored {candidate.Score:0} - " +
                    $"below the {CandidateRanker.AutoAppliableFloor:0} needed to offer a change. Advisory only.");

                continue;
            }

            best = candidate;
            bestHarvest = harvest;
            bestPlan = plan;
            break;
        }

        var common = new
        {
            Run = run,
            Error = error,
            Fingerprint = fingerprint,
            SourceRoot = sourceRoot,
            StackFiles = stackFiles,
        };

        if (bestPlan is not null)
        {
            var files = bestPlan.Files.Count;

            return new SessionOutcome
            {
                Result = SessionResult.FoundFix,
                Headline = error.ExceptionType == "wrong output"
                    ? "Found the change that makes it print what you expected."
                    : error.LanguageId == "logic"
                        ? "Found a logic mistake in the code, and a fix for it."
                        : "Found a fix that fits your code.",
                Detail =
                    $"It changes {files} file{(files == 1 ? "" : "s")} " +
                    $"(+{bestPlan.Files.Sum(f => f.Patch.AddedCount)} " +
                    $"-{bestPlan.Files.Sum(f => f.Patch.RemovedCount)} lines). " +
                    "Copy it and paste it in - Axiom does not make this change for you.",
                Spec = spec, Run = common.Run, Error = common.Error, Fingerprint = common.Fingerprint,
                FailedToCompile = failedToCompile,
                Candidates = ranked, Best = best, Harvest = bestHarvest, Plan = bestPlan,
                SourceRoot = common.SourceRoot, StackTraceFiles = common.StackFiles, Warnings = warnings, Dependency = dependency,
                LeftOutAsUnrelated = leftOut,
            };
        }

        if (best is { Tier: FixTier.Dependency, Command: { Length: > 0 } command })
        {
            return new SessionOutcome
            {
                Result = SessionResult.FoundFix,
                Headline = best.CommandGoesIn is { } buildFile
                    ? $"It needs a library its {buildFile} does not name."
                    : "A package is missing, and Axiom can install it.",
                Detail = best.CommandGoesIn is not null
                    ? $"The code needs a library the program does not have. This is {best.CommandDescription}:\n\n" +
                      $"    {command.Replace("\n", "\n    ")}\n\n" +
                      $"{(command.Contains("VERSION", StringComparison.Ordinal) ? "Put the current version in place of VERSION, and copy" : "Copy")} it in - Axiom does not make this change for you."
                    : $"Nothing in your code is wrong - the interpreter that ran it does not have this " +
                      $"package. Installing it changes no files:\n\n    {command}\n\n" +
                      "Copy it and run it in a terminal - Axiom does not run anything for you.",
                Spec = spec, Run = common.Run, Error = common.Error, Fingerprint = common.Fingerprint,
                FailedToCompile = failedToCompile,
                Candidates = ranked, Best = best, Harvest = bestHarvest,
                SourceRoot = common.SourceRoot, StackTraceFiles = common.StackFiles, Warnings = warnings, Dependency = dependency,
                LeftOutAsUnrelated = leftOut,
            };
        }

        var yours = fingerprint.CulpritIsFirstParty && !IsEnvironmental(fingerprint);

        var convincing = !yours && best.Score >= CandidateRanker.AutoAppliableFloor;

        return new SessionOutcome
        {
            Result = SessionResult.FoundAdvice,
            Headline = yours
                ? "This one is in your own code."
                : convincing
                    ? "Found something that looks relevant."
                    : "Nothing matched this well.",
            Detail = yours
                ? FirstPartyDetail(fingerprint, ranked.Count)
                : convincing
                    ? AdviceDetail(best, fingerprint, sourceRoot)
                    : WeakMatchDetail(best, fingerprint, ranked.Count),
            Spec = spec, Run = common.Run, Error = common.Error, Fingerprint = common.Fingerprint,
                FailedToCompile = failedToCompile,
            Candidates = ranked, Best = best, Harvest = bestHarvest,
            SourceRoot = common.SourceRoot, StackTraceFiles = common.StackFiles, Warnings = warnings, Dependency = dependency,
            LeftOutAsUnrelated = leftOut,
        };
    }

    private static ParsedError? CrashingWarning(IReadOnlyList<CapturedLine> buildOutput) =>
        MsvcParser.ParseWarnings(buildOutput).FirstOrDefault(w =>
            (w.ErrorCode == "C4013" && CStandardLibrary.ReturnsPointer.Any(name =>
                (w.Message ?? "").StartsWith($"'{name}' undefined", StringComparison.Ordinal))) ||
            (w.ErrorCode == "C4477" && ((w.Message ?? "").Contains("format string '%s'", StringComparison.Ordinal) || AddressExpected(w.Message))) ||
            w.ErrorCode == "C4172")
        ?? GccClangParser.ParseWarnings(buildOutput).FirstOrDefault(w =>
            w.KnownBy.StartsWith("format '%s' expects", StringComparison.Ordinal) ||
            w.KnownBy.StartsWith("format '", StringComparison.Ordinal) && AddressExpected(w.KnownBy) ||
            IsOfALocalHandedBack(w));

    /// <summary>gcc's warning of a function that gives back the address of one of its own variables, or a reference to one.</summary>
    private static bool IsOfALocalHandedBack(ParsedError warning) =>
        warning.KnownBy.StartsWith("function returns address of local variable", StringComparison.Ordinal) ||
        warning.KnownBy.StartsWith("reference to local variable '", StringComparison.Ordinal);

    private static ParsedError? SilentBugWarning(IReadOnlyList<CapturedLine> buildOutput)
    {
        static bool Gcc(string message) =>
            message.StartsWith("call to 'gets' declared with attribute warning", StringComparison.Ordinal) ||
            message.StartsWith("implicit declaration of function 'gets'", StringComparison.Ordinal) ||
            message.StartsWith("initializer-string for array of 'char' is too long", StringComparison.Ordinal) ||
            message.StartsWith("function returns address of local variable", StringComparison.Ordinal) ||
            message.StartsWith("reference to local variable '", StringComparison.Ordinal) ||
            message.Contains("called on pointer returned from a mismatched allocation function", StringComparison.Ordinal) ||
            message.StartsWith("format '%s' expects", StringComparison.Ordinal) ||
            message.StartsWith("format '", StringComparison.Ordinal) && AddressExpected(message) ||
            message.StartsWith("format '", StringComparison.Ordinal) && message.Contains("has type 'char (*)[", StringComparison.Ordinal) ||
            message.StartsWith("comparison with string literal results in unspecified behavio", StringComparison.Ordinal) ||
            message.StartsWith("passing argument 3 of 'pthread_create' from incompatible pointer type", StringComparison.Ordinal) ||
            message.StartsWith("passing argument 4 of 'qsort' from incompatible pointer type", StringComparison.Ordinal) ||
            message.Contains("which has non-virtual destructor", StringComparison.Ordinal) ||
            message.StartsWith("catching polymorphic type", StringComparison.Ordinal);

        return GccClangParser.ParseWarnings(buildOutput).FirstOrDefault(w => Gcc(w.KnownBy))
            ?? MsvcParser.ParseWarnings(buildOutput).FirstOrDefault(w =>
                w.ErrorCode is "C4172" or "C4045" or "C4700" ||
                (w.ErrorCode == "C4477" && ((w.Message ?? "").Contains("format string '%s'", StringComparison.Ordinal) || AddressExpected(w.Message))));
    }

    private static bool AddressExpected(string? message) =>
        message is not null &&
        System.Text.RegularExpressions.Regex.IsMatch(message, @"type '(?<want>[^']+?) ?\*', but (?:variadic )?argument \d+ has type '\k<want>'");

    private async Task<LocalFixFound?> LocalFixAsync(
        TargetRunResult run, ParsedError error, IReadOnlyList<ParsedError> others, TargetSpec spec,
        string? sourceRoot, bool failedToCompile, IReadOnlyList<CapturedLine>? buildOutput,
        CancellationToken cancellationToken)
    {
        var context = new LocalFixContext
        {
            Error = error,
            Others = others,
            Output = error.ExceptionType == "compile warning" && buildOutput is not null ? buildOutput : run.Lines,
            SourceRoot = sourceRoot,
            FromBuild = failedToCompile,
            PythonInterpreter = error.LanguageId == "python" ? spec.ExecutablePath : null,
            Language = Language,
        };

        void Relay(string message) => Log?.Invoke(message);

        if (await LocalFixEngine.FindAsync(context, Relay, cancellationToken) is { } found) return found;

        return buildOutput is { Count: > 0 } && !failedToCompile && error.ExceptionType != "compile warning"
            ? await LocalFixEngine.ForBuildWarningsAsync(buildOutput, sourceRoot, Relay, cancellationToken, Language)
            : null;
    }

    public Task<SessionOutcome> LookUpAsync(
        TargetRunResult run, ParsedError error, TargetSpec spec, string? sourceFolder, bool failedToCompile,
        SearchBudget? budget = null, CancellationToken cancellationToken = default) =>
        SearchForAsync(run, error, spec, budget, sourceFolder, failedToCompile, cancellationToken: cancellationToken);

    private static string NoErrorHeadline(TargetRunResult run) => run.Outcome switch
    {
        RunOutcome.Crashed => "It crashed, and printed nothing about why.",
        RunOutcome.ExitedClean => "It ran without a problem.",
        RunOutcome.TimedOut => "It was still running, so it was stopped.",
        RunOutcome.Cancelled => "Stopped before it finished.",
        _ => $"It stopped with exit code {run.ExitCode}, which says it did not succeed.",
    };

    private static string NoErrorDetail(TargetRunResult run) => run.Outcome switch
    {
        RunOutcome.ExitedClean when run.Error is not null =>
            "The program finished and told Windows it succeeded. Something it printed mentions an error, but no " +
            "runtime reported one: that is the program's own output - a message about input it refused, say - " +
            "not a crash.",

        RunOutcome.ExitedClean =>
            "The program finished and printed nothing that looks like an error, so there is " +
            "nothing to look up.",

        RunOutcome.TimedOut =>
            "It was still going when the time ran out, and it had not printed an error. For " +
            "something meant to keep running - an app or a server - that is normal. Reproduce " +
            "the crash while it runs, then try again.",

        RunOutcome.Cancelled =>
            "Nothing in what it printed before you stopped it looks like an error.",

        RunOutcome.Crashed =>
            $"It was killed with code {run.ExitCode} and printed nothing that parsed as an error. " +
            "A native crash on Windows - an access violation, say - prints nothing at all, so " +
            "there is genuinely no text to look up. Running it under a debugger is the next step.",

        _ =>
            $"Nothing it printed is a runtime's report of a crash. A program ends with a code like {run.ExitCode} when it " +
            "stops itself - with System.exit(1) or sys.exit(1), or by returning it from main - usually because " +
            $"something it needs is missing or wrong: an argument, some input, a file.{LastPrinted(run)}",
    };

    /// <summary>The last line the program printed, which is usually why it stopped, quoted as it was.</summary>
    private static string LastPrinted(TargetRunResult run)
    {
        if (run.Lines.LastOrDefault(line => line.Text.Trim().Length > 0) is not { } last) return " It printed nothing before it stopped.";

        var text = last.Text.Trim();
        return $" The last thing it printed was: \"{(text.Length <= 160 ? text : text[..157] + "...")}\"";
    }

    private static readonly string[] EnvironmentalTypes =
    [
        "ModuleNotFoundError", "ImportError", "FileNotFoundException", "DllNotFoundException",
        "TypeLoadException", "BadImageFormatException", "MissingMethodException",
        "FileLoadException", "LoadError", "PackageNotFoundError",
    ];

    private static bool IsEnvironmental(ErrorFingerprint fingerprint) =>
        fingerprint.ShortExceptionType is { Length: > 0 } type &&
        EnvironmentalTypes.Contains(type, StringComparer.OrdinalIgnoreCase);

    /// <summary>What was built again, and what is not known because Windows would not start it.</summary>
    private sealed record RebuildRefused(string Built, string NotKnown);

    private static readonly RebuildRefused SanitizerRefused = new(
        "Axiom rebuilt it with AddressSanitizer to check every memory access", "So this run has not been checked that way.");

    private static readonly RebuildRefused CrashReportRefused = new(
        "Axiom built it again with a crash report of its own to find where it crashed", "So where it crashed is not known.");

    private static void NoteRefused(TargetRunResult? rerun, RebuildRefused rebuild, ref List<string>? warnings)
    {
        if (rerun is not { Outcome: RunOutcome.LaunchFailed }) return;

        (warnings ??= []).Add(
            $"{rebuild.Built}, but Windows would not start that build" +
            (rerun.LaunchError is { Length: > 0 } reason ? $": {reason}" : ".") + $" {rebuild.NotKnown}");
    }

    private ParsedError? StaticLogicError(string file, RunOutcome outcome)
    {
        if (LocalFixes.SourceFile.Read(file) is not { } source || !Language.Reads(new LogicPatternRule())) return null;

        var findings = LogicPatterns.Scan(source, message => Log?.Invoke(message))
            .Where(f => f.Fix is not null && f.Kind == Checking.FindingKind.Logic && f.Severity != Checking.Severity.Suggestion)
            .Where(f => outcome switch
            {
                RunOutcome.TimedOut => f.PatternId.EndsWith("loop-never-advances", StringComparison.Ordinal),
                RunOutcome.Crashed => f.PatternId == "logic-string-literal-modified",
                _ => true,
            })
            .ToList();

        if (findings is not [var first, ..]) return null;

        Log?.Invoke($"Logic mistake in the code: {first.PatternId} at line {first.Line} - {first.Message}");
        return LogicPatterns.ToError(first, source);
    }

    private async Task<SessionOutcome> LogicAsync(
        TargetRunResult run, TargetSpec spec, string chosen, ExpectedBehaviour expected, SearchBudget? budget,
        string? sourceFolder, List<string>? warnings, CancellationToken cancellationToken)
    {
        warnings ??= [];

        var repair = new LogicRepair();
        repair.Log += message => Log?.Invoke(message);
        repair.Progress += message => Progress?.Invoke(message);

        var result = await repair.RunAsync(chosen, expected, spec.Timeout, cancellationToken);

        if (result is null)
        {
            if (StaticLogicError(chosen, RunOutcome.ExitedClean) is { } logic)
            {
                warnings.Add("Every run printed what you expected, but the code has a logic mistake that other input could show.");
                return await SearchForAsync(run, logic, spec, budget, sourceFolder, failedToCompile: false, warnings: warnings, cancellationToken: cancellationToken, ranWithoutFailing: true);
            }

            return new SessionOutcome
            {
                Result = SessionResult.RanFine,
                Headline = expected.Runs.Count == 1 ? "It ran, and printed what you expected." : $"It ran, and all {expected.Runs.Count} runs printed what you expected.",
                Detail = "The output matched line for line. Nothing to fix.",
                Spec = spec, Run = run,
                SourceRoot = Directory.Exists(sourceFolder ?? "") ? sourceFolder : null,
            };
        }

        foreach (var note in result.Notes) warnings.Add(note);

        var at = result.Fix?.StartLine ?? result.Suspicious.FirstOrDefault()?.Line;
        var error = LogicPatterns.WrongOutput(result.Mismatch, chosen, at);
        var runName = expected.Runs.Count == 1 ? "It" : $"Run {result.FailingRun} of {expected.Runs.Count}";

        Log?.Invoke($"Wrong output: {runName} - {result.Mismatch.Describe()}");

        if (result.Fix is { } fix && LocalFixes.SourceFile.Read(chosen) is { } source)
        {
            var widened = fix.Unambiguous(source);
            var root = Directory.Exists(sourceFolder ?? "") ? sourceFolder : Path.GetDirectoryName(chosen);

            if (LocalFixDiff.Render(source, widened, RuntimeSuggestion.RelativePath(source.Path, root)) is { } diff)
            {
                var candidate = LocalFixEngine.CandidateFor(
                    widened, source, diff, LogicRepair.Describe(result),
                    result.FromPattern ? fix.Explanation : $"{runName} printed the wrong thing: {result.Mismatch.Describe()}. {fix.Explanation}");

                return await SearchForAsync(
                    run, error, spec, budget, sourceFolder, failedToCompile: false, warnings: warnings, cancellationToken: cancellationToken,
                    ranWithoutFailing: true, decided: new LocalFixFound(candidate, chosen));
            }
        }

        var lines = result.Suspicious.Take(5).Select(s => $"line {s.Line} (Ochiai {s.Ochiai:0.00})").ToList();

        return new SessionOutcome
        {
            Result = SessionResult.NothingFound,
            Headline = $"{runName} printed the wrong thing: {result.Mismatch.Describe()}.",
            Detail =
                $"Axiom tried {result.Tried} small change{(result.Tried == 1 ? "" : "s")} and none of them made every run print what you expected. " +
                (lines.Count > 0
                    ? $"The lines most likely to hold the mistake - the ones the wrong runs went through more than the right ones - are {string.Join(", ", lines)}."
                    : "The mistake may need more than one change, or a change bigger than one word or number."),
            Spec = spec, Run = run, Error = error, Warnings = warnings,
            SourceRoot = Directory.Exists(sourceFolder ?? "") ? sourceFolder : null,
        };
    }

    private static string NothingFoundDetail(
        ErrorFingerprint fingerprint, IReadOnlyList<string> failures, CacheMode cache, int leftOut)
    {
        if (leftOut > 0)
        {
            return
                $"{(leftOut == 1 ? "One result" : $"{leftOut} results")} came back, but {(leftOut == 1 ? "it was" : "each was")} about a " +
                "different error, or another language, rather than this one - so nothing is shown: somebody else's fix for " +
                "another problem would only make this one harder to follow. The explanation and the fix in Axiom's " +
                "report are about your own code.";
        }

        if (cache == CacheMode.CacheOnly && failures.Count > 0)
        {
            return
                "Offline is on, so nothing was searched for - this error has no answer stored on " +
                "this machine yet. Untick Offline and run it again to look properly.";
        }

        if (fingerprint.CulpritIsFirstParty && !IsEnvironmental(fingerprint))
        {
            return
                "Nothing published matches it, which is the expected answer here: the crash is " +
                "inside your own code, and no issue or answer exists anywhere for a bug that " +
                "only your program has. This one is yours to fix.";
        }

        return failures.Count > 0
            ? "Nothing usable came back. One of the search services could not be reached, so it " +
              "is worth trying again in a moment."
            : "Nothing on GitHub or Stack Overflow matches this error closely enough to be worth " +
              "showing you.";
    }

    private static string FirstPartyDetail(ErrorFingerprint fingerprint, int count)
    {
        var where = fingerprint.CulpritFile is { Length: > 0 } file ? $" in {file}" : "";

        return
            $"The error is{where}, in code you wrote, so nothing published anywhere is about it - " +
            "and none of it is going to be the fix, because nothing was ever written about your " +
            "file.\n\n" +
            $"The {count} result{(count == 1 ? "" : "s")} below are other people's versions of the " +
            "same kind of mistake. Read them if the kind is unfamiliar; the fix itself is yours.";
    }

    private static string WeakMatchDetail(FixCandidate best, ErrorFingerprint fingerprint, int count)
    {
        var yours = fingerprint.CulpritIsFirstParty && !IsEnvironmental(fingerprint)
            ? " That is the expected answer here: the error is in your own code, and nothing is " +
              "published anywhere about a mistake only your file has. This one is yours to fix."
            : "";

        return
            $"The closest of {count} result{(count == 1 ? "" : "s")} scored {best.Score:0} out of 100, " +
            $"below the {CandidateRanker.AutoAppliableFloor:0} Axiom wants before treating " +
            $"something as an answer.{yours}\n\n" +
            "It is shown below as the best of a weak set, not as a match. Read it if you like - " +
            "just do not expect it to be about your program.";
    }

    private static string AdviceDetail(FixCandidate best, ErrorFingerprint fingerprint, string? sourceRoot)
    {
        var why =
            best.SourceName == "Stack Overflow"
                ? "It is an answer written as prose, so Axiom cannot apply it for you - " +
                  "turning an explanation into a patch needs a language model, and there is " +
                  "deliberately not one in this tool."
                : sourceRoot is null
                    ? "Axiom could not find your source code, so it has nothing to apply a patch to."
                    : "Nothing attached to it is a patch that fits your copy of the code.";

        var extra = fingerprint.CulpritIsFirstParty && !IsEnvironmental(fingerprint)
            ? "\n\nWorth knowing: the crash is in your own code rather than in a library, so " +
              "even a close match is describing someone else's version of the problem."
            : "";

        return $"{why} You can read it and make the change yourself.{extra}";
    }

    private static IReadOnlyList<string> FilesIn(ParsedError error)
    {
        var files = new List<string>();

        void Walk(ParsedError node)
        {
            foreach (var frame in node.Frames)
                if (frame.File is { Length: > 0 } file) files.Add(file);

            foreach (var cause in node.Causes) Walk(cause);
        }

        Walk(error);

        return [.. files.Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
