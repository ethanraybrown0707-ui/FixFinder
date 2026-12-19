using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Parsing;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// Which second build a C or C++ program that crashed without a word is run again in: AddressSanitizer's when there is
/// one, Axiom's crash report when there is not or AddressSanitizer's run named no line - for a program a fast fail or
/// abort() ended too, as the report hears the SIGABRT abort() raises first - and that only an error the report itself
/// printed is taken from its copy.
/// </summary>
public class SilentCrashRerunTests
{
    private const int AccessViolation = unchecked((int)0xC0000005);
    private const int FastFail = unchecked((int)0xC0000409);

    private static TargetRunResult Ended(RunOutcome outcome, int code, ParsedError? error = null) => new()
    {
        Outcome = outcome,
        ExitCode = code,
        Lines = [],
        Duration = TimeSpan.FromMilliseconds(40),
        Explanation = $"Exited {code}.",
        Error = error,
    };

    /// <summary>A crash as a second build's run named it, at a line of the program when one is given.</summary>
    private static ParsedError Crash(string message, int? line, string? printed = null)
    {
        ErrorFrame? frame = line is { } number ? new ErrorFrame { Order = 0, Symbol = "main", File = "app.c", Line = number, RawLine = "" } : null;

        return new ParsedError
        {
            LanguageId = "gcc", Confidence = 90, RawText = printed ?? message, FirstLineSequence = 0, ExceptionType = "access-violation", Message = message,
            Frames = frame is null ? [] : [frame], CulpritFrame = frame,
        };
    }

    /// <summary>A crash as Axiom's crash report names it: its lines, which start with the report's marker, are in what was read.</summary>
    private static ParsedError Reported(string message, int? line) =>
        Crash(message, line, printed: $"{message}\n{NativeCrashReport.Marker} exception 0xC0000005 reading address 0000000000000004\n{NativeCrashReport.Marker} frame 000000000000177C");

    private sealed record Reruns(int Sanitizer, int CrashReport, SessionOutcome Outcome);

    private static Task<Reruns> AfterAsync(TargetRunResult run, ParsedError? sanitizerSays, bool hasSanitizer, ParsedError? crashReportSays) =>
        AfterAsync(run, sanitizerSays, hasSanitizer, Ended(RunOutcome.Crashed, AccessViolation, crashReportSays));

    private static async Task<Reruns> AfterAsync(TargetRunResult run, ParsedError? sanitizerSays, bool hasSanitizer, TargetRunResult crashReportRun)
    {
        using var folder = new TempFolder();
        using var http = new FixFinderHttpClient(new HttpCache(folder.Path));
        var session = new FixFinderSession(http, new FixSourceRegistry()) { SearchOnline = false, CheckLogic = false };
        var spec = new TargetSpec { ExecutablePath = Path.Combine(folder.Path, "app.exe"), WorkingDirectory = folder.Path };
        var (sanitizerRuns, crashReportRuns) = (0, 0);

        var outcome = await session.ContinueFromAsync(run, spec,
            rerunWithSanitizer: hasSanitizer
                ? _ =>
                {
                    sanitizerRuns++;
                    return Task.FromResult<TargetRunResult?>(Ended(RunOutcome.Crashed, AccessViolation, sanitizerSays));
                }
                : null,
            rerunWithCrashReport: _ =>
            {
                crashReportRuns++;
                return Task.FromResult<TargetRunResult?>(crashReportRun);
            });

        return new Reruns(sanitizerRuns, crashReportRuns, outcome);
    }

    [Fact]
    public async Task WithoutAddressSanitizerTheCrashReportSaysWhere()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), null, hasSanitizer: false, Reported("from the report", 20));

        Assert.Equal(1, reruns.CrashReport);
        Assert.Equal("from the report", reruns.Outcome.Error?.Message);
        Assert.Contains(reruns.Outcome.Warnings, warning => warning.Contains("a crash report of its own", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AddressSanitizersLineIsKeptAndTheCrashReportNotBuilt()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), Crash("from AddressSanitizer", 20), hasSanitizer: true, Reported("from the report", 20));

        Assert.Equal((1, 0), (reruns.Sanitizer, reruns.CrashReport));
        Assert.Equal("from AddressSanitizer", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task WhenAddressSanitizerNamedNoLineTheCrashReportsLineIsShown()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), Crash("from AddressSanitizer", null), hasSanitizer: true, Reported("from the report", 7));

        Assert.Equal((1, 1), (reruns.Sanitizer, reruns.CrashReport));
        Assert.Equal("from the report", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task WhenNeitherNamesALineAddressSanitizersErrorIsShown()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), Crash("from AddressSanitizer", null), hasSanitizer: true, Reported("from the report", null));

        Assert.Equal("from AddressSanitizer", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task AFastFailIsBuiltAgainAsAnAbortsReportSaysWhere()
    {
        var abortReported = Ended(RunOutcome.Crashed, FastFail, Reported("abort() ended the program", 12));

        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, FastFail), null, hasSanitizer: false, abortReported);

        Assert.Equal(1, reruns.CrashReport);
        Assert.Equal("abort() ended the program", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task AFastFailTheReportPrintedNothingForStaysSilent()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, FastFail), null, hasSanitizer: false, Ended(RunOutcome.Crashed, FastFail));

        Assert.Equal(1, reruns.CrashReport);
        Assert.Equal(SessionResult.FailedSilently, reruns.Outcome.Result);
    }

    [Fact]
    public async Task AProgramAbortEndedWithThreeIsBuiltAgainWithTheReportWhenAddressSanitizerNamesNoLine()
    {
        var abortReported = Ended(RunOutcome.Crashed, FastFail, Reported("abort() ended the program", 12));

        var reruns = await AfterAsync(Ended(RunOutcome.ExitedNonZero, 3), null, hasSanitizer: true, abortReported);

        Assert.Equal((1, 1), (reruns.Sanitizer, reruns.CrashReport));
        Assert.Equal("abort() ended the program", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task AnErrorTheCopyPrintedThatIsNotTheReportsIsNotTaken()
    {
        var printedByTheProgram = Ended(RunOutcome.ExitedNonZero, 3, Crash("printed by the program", 20));

        var reruns = await AfterAsync(Ended(RunOutcome.ExitedNonZero, 3), null, hasSanitizer: false, printedByTheProgram);

        Assert.Equal(1, reruns.CrashReport);
        Assert.Equal(SessionResult.FailedSilently, reruns.Outcome.Result);
    }
}
