using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Parsing;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// Which second build a C or C++ program that crashed without a word is run again in: AddressSanitizer's when there is
/// one, Axiom's crash report when there is not or AddressSanitizer's run named no line - and the crash report not at all for
/// a program a fast fail or abort() ended, which no handler sees.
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
    private static ParsedError Crash(string message, int? line)
    {
        ErrorFrame? frame = line is { } number ? new ErrorFrame { Order = 0, Symbol = "main", File = "app.c", Line = number, RawLine = "" } : null;

        return new ParsedError
        {
            LanguageId = "gcc", Confidence = 90, RawText = message, FirstLineSequence = 0, ExceptionType = "access-violation", Message = message,
            Frames = frame is null ? [] : [frame], CulpritFrame = frame,
        };
    }

    private sealed record Reruns(int Sanitizer, int CrashReport, SessionOutcome Outcome);

    private static async Task<Reruns> AfterAsync(TargetRunResult run, ParsedError? sanitizerSays, bool hasSanitizer, ParsedError? crashReportSays)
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
                return Task.FromResult<TargetRunResult?>(Ended(RunOutcome.Crashed, AccessViolation, crashReportSays));
            });

        return new Reruns(sanitizerRuns, crashReportRuns, outcome);
    }

    [Fact]
    public async Task WithoutAddressSanitizerTheCrashReportSaysWhere()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), null, hasSanitizer: false, Crash("from the report", 20));

        Assert.Equal(1, reruns.CrashReport);
        Assert.Equal("from the report", reruns.Outcome.Error?.Message);
        Assert.Contains(reruns.Outcome.Warnings, warning => warning.Contains("a crash report of its own", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AddressSanitizersLineIsKeptAndTheCrashReportNotBuilt()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), Crash("from AddressSanitizer", 20), hasSanitizer: true, Crash("from the report", 20));

        Assert.Equal((1, 0), (reruns.Sanitizer, reruns.CrashReport));
        Assert.Equal("from AddressSanitizer", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task WhenAddressSanitizerNamedNoLineTheCrashReportsLineIsShown()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), Crash("from AddressSanitizer", null), hasSanitizer: true, Crash("from the report", 7));

        Assert.Equal((1, 1), (reruns.Sanitizer, reruns.CrashReport));
        Assert.Equal("from the report", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task WhenNeitherNamesALineAddressSanitizersErrorIsShown()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, AccessViolation), Crash("from AddressSanitizer", null), hasSanitizer: true, Crash("from the report", null));

        Assert.Equal("from AddressSanitizer", reruns.Outcome.Error?.Message);
    }

    [Fact]
    public async Task AFastFailIsNotBuiltAgainForAReportItCannotPrint()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.Crashed, FastFail), null, hasSanitizer: false, Crash("from the report", 20));

        Assert.Equal(0, reruns.CrashReport);
        Assert.Equal(SessionResult.FailedSilently, reruns.Outcome.Result);
    }

    [Fact]
    public async Task AProgramAbortEndedIsNotBuiltAgainWithTheReport()
    {
        var reruns = await AfterAsync(Ended(RunOutcome.ExitedNonZero, 3), null, hasSanitizer: true, Crash("from the report", 20));

        Assert.Equal((1, 0), (reruns.Sanitizer, reruns.CrashReport));
    }
}
