using FixFinder.Core.Checking;

namespace FixFinder.Core.Reporting;

/// <summary>One line of the list under "Why FixFinder thinks this": what was seen, marked as it turned out.</summary>
public sealed record Reason(StageResult Mark, string Text);

/// <summary>How sure FixFinder is that a fix is the change to make, and what that rests on.</summary>
public sealed record FixCertainty(Confidence Level, string Because)
{
    public string Labelled => $"{Level}. {char.ToUpperInvariant(Because[0])}{Because[1..]}.";
}

/// <summary>
/// A finding in the order it is read, the same in the window, in a saved report and on the command line: what happened, why
/// it happened in this program, the most likely fix and the exact code to change, what FixFinder saw that makes it say so,
/// and only then what this kind of mistake is in general.
/// </summary>
/// <remarks>
/// This program first, never the language first: someone whose program stopped wants to know which of their lines did it
/// and what to change there, and an explanation of what TypeError means in Python is help with that, not the answer to it.
/// </remarks>
public static class FindingLayout
{
    /// <summary>Where it went wrong and where it showed, in one line under the title - or null when they are not known apart.</summary>
    public static string? Summary(Finding finding) => finding.RootCause?.Summary;

    /// <summary>
    /// How it got there: the way the missing value went, call by call, as a run recorded it - or else the calls the run's own
    /// stack trace listed on the way to the line it stopped on - or empty when no run showed either.
    /// </summary>
    public static IReadOnlyList<PathStep> Path(Finding finding) => finding.RootCause?.Path is { Count: > 0 } followed ? followed : finding.CallPath;

    /// <summary>
    /// One step of the path as a line: "`find_member()`, line 8 - gives back None: `return None`", "The top level, line 5 - ...",
    /// or, for a path through more than one file, "`average()` in stats.py, line 3 - ...".
    /// </summary>
    public static string PathLine(PathStep step)
    {
        var function = step.Function switch
        {
            "<module>" => "The top level",
            "" => "A function with no name",
            var name => $"`{name}()`",
        };

        return $"{function}{(step.File is { } file ? $" in {file}" : "")}, line {step.Line} - {step.Happened}";
    }

    /// <summary>
    /// Why the line it stopped on ran: each if, elif, else and while around it, outermost first, and what its condition read
    /// as the call that stopped reached it - or empty when no run recorded that.
    /// </summary>
    public static IReadOnlyList<string> WhyThisLineRan(Finding finding) => finding.Branches.Select(BranchLine).ToList();

    /// <summary>
    /// One decision as a line: "`if left == 0:` on line 2 was true - `left` was `0`", or, for an else,
    /// "`else:` on line 9 ran, as the conditions above it were false".
    /// </summary>
    public static string BranchLine(BranchTaken branch)
    {
        if (branch.Kind == BranchKind.Else) return $"`{branch.Code}` on line {branch.Line} ran, as the conditions above it were false";

        var held = branch.Values.Count == 0 ? "" : " - " + string.Join(", ", branch.Values.Select(value => $"`{value.Name}` was `{value.Value}`"));
        return $"`{branch.Code}` on line {branch.Line} was {(branch.WasTrue ? "true" : "false")}{held}";
    }

    /// <summary>
    /// Why it happened in this program: what the check that found it said of this code, or what the compiler or the run said
    /// of this line - and the explanation itself only for a finding that has nothing more particular to say.
    /// </summary>
    public static string Cause(Finding finding)
    {
        if (finding.Found is { Length: > 0 } found) return found;
        return ErrorSeen(finding) ?? finding.Explanation;
    }

    /// <summary>
    /// What the compiler or the run said of the finding, where and in the language's own words - "The program stopped on line
    /// 10 with TypeError: ..." - or null when neither said anything readable of it. An error the program printed and carried
    /// on past is said as that: "The program printed this on line 3, and carried on: ...".
    /// </summary>
    public static string? ErrorSeen(Finding finding)
    {
        if (finding.Error is not { } error || Said(error) is not { } said) return null;
        if (error.LanguageId == Parsing.Parsers.SqlErrorParser.Id)
            return $"SQLite {(finding.Kind == FindingKind.Syntax ? "could not read" : "refused")} the statement {WhereItStopped(finding)}: {(error.Message is { } message ? message.TrimEnd('.') + "." : said)}";

        if (finding.Kind == FindingKind.Syntax) return $"The compiler refused the code {Where(finding)}: {said}";

        return finding.CarriedOn
            ? $"The program printed this{(WhereItStopped(finding) is { Length: > 0 } where ? " " + where : "")}, and carried on: {said}"
            : $"The program stopped{(WhereItStopped(finding) is { Length: > 0 } place ? " " + place : "")} with {said}";
    }

    /// <summary>
    /// Where the run stopped: the line of the program's own its error names, when that is in the finding's file - a crash joined
    /// with the finding for the line that made the value it stopped on stopped on a later line than that finding is on.
    /// </summary>
    private static string WhereItStopped(Finding finding) =>
        finding is { InNotebook: null, Error: { } error } && LocalFixes.LocalFixContext.OwnFrame(error) is { Line: { } line, File: { } file } &&
        string.Equals(System.IO.Path.GetFileName(file), System.IO.Path.GetFileName(finding.File), StringComparison.OrdinalIgnoreCase)
            ? $"on line {line}"
            : Where(finding);

    /// <summary>
    /// What this kind of mistake is, in general - the explanation without the part <see cref="Cause"/> already said, or
    /// nothing when the explanation is all about this program.
    /// </summary>
    public static string LearnMore(Finding finding)
    {
        var cause = Cause(finding);
        if (ReferenceEquals(cause, finding.Explanation) || cause == finding.Explanation) return "";

        return finding.Explanation.StartsWith(cause, StringComparison.Ordinal) ? finding.Explanation[cause.Length..].Trim() : finding.Explanation;
    }

    /// <summary>
    /// What to do. Where a run traced the value it stopped on and the only change worked out makes the line skip the value,
    /// what to do is what the trace says - the change only stops the failure.
    /// </summary>
    public static string MostLikelyFix(Finding finding) =>
        finding.RootCause is { } cause && (finding.Fix is null || finding.Fix.OnlyStopsTheFailure) ? cause.WhatToDo : finding.SuggestedFix;

    /// <summary>
    /// How sure FixFinder is of the fix - which is not how sure it is of the finding: a crash is certain, and the change that
    /// stops it can still be a guess. Read off how far the change was taken: printing what it should beats running without
    /// the error, which beats building, which beats not being tried. Null when there is no fix.
    /// </summary>
    public static FixCertainty? FixConfidence(Finding finding)
    {
        if (finding.Fix is not { } fix) return null;

        var verified = finding.Verified;
        var certainty = verified.ResultOf(VerificationStage.MatchedExpectedOutput) switch
        {
            StageResult.Passed => new FixCertainty(Confidence.Certain, "a copy with the change printed what you said it should"),
            StageResult.Failed => new FixCertainty(Confidence.Possible, "a copy with the change ran, but did not print what you said it should"),
            _ => verified.ResultOf(VerificationStage.Ran) switch
            {
                StageResult.Passed => new FixCertainty(Confidence.Likely, finding.Error is not null
                    ? "a copy with the change ran without the error"
                    : "a copy with the change ran to the end"),
                StageResult.Failed => new FixCertainty(Confidence.Possible, "a copy with the change was run, and it still failed"),
                _ when verified.LeavesOnlyOtherErrors => new FixCertainty(Confidence.Possible, "a copy with the change no longer has this error, but it was not run, as its other errors keep it from building"),
                _ => verified.ResultOf(VerificationStage.Compiled) switch
                {
                    StageResult.Passed => new FixCertainty(Confidence.Possible, MadeTheBreakingCallAgain(finding)
                        ? "a copy with the change builds, and the call that broke the line ended without the error when it was made again on it, " +
                          "but the program itself was not run"
                        : "a copy with the change builds, but was not run"),
                    StageResult.Failed => new FixCertainty(Confidence.Possible, "a copy with the change did not build"),
                    _ => new FixCertainty(Confidence.Possible, "the change was not tried"),
                },
            },
        };

        // The fix engine running the program's own tests on a copy with the change, every one of them passing, is a run of it
        // too - and more of one than going to the end - where nothing else ran it or built it and failed.
        if (verified.ResultOf(VerificationStage.MatchedExpectedOutput) is null && verified.ResultOf(VerificationStage.Ran) is null &&
            verified.ResultOf(VerificationStage.Compiled) != StageResult.Failed &&
            PreciseFixes.PreciseFixShown.Shown(finding)?.Verification.StatusOf(PreciseFixes.Verification.FixStage.ExistingTests) == PreciseFixes.Verification.VerificationStatus.Passed)
            certainty = new FixCertainty(Confidence.Likely, "a copy with the change ran the program's own tests, and none failed");

        // A change that only stops the failure is never more than possible, however well it ran: what should happen instead
        // is the program writer's to decide. Nor is one for a failure a run given every value it was worked out for did not
        // show: the code as it is went to its end with them too.
        if (fix.OnlyStopsTheFailure && certainty.Level != Confidence.Possible)
            return new FixCertainty(Confidence.Possible, $"{certainty.Because}, but the change only stops the failure: what should happen instead is yours to decide");
        if (finding.Contested is not null && certainty.Level != Confidence.Possible)
            return new FixCertainty(Confidence.Possible, $"{certainty.Because}, but the code as it is went to its end too, given the values it was worked out to fail with");

        // A fix the fix engine's checks rejected - one that makes a passing test fail, say - is never more than possible.
        return PreciseFixes.PreciseFixShown.Shown(finding) is { Status: PreciseFixes.Ranking.FixStatus.Rejected } rejected && certainty.Level != Confidence.Possible
            ? new FixCertainty(Confidence.Possible, $"{certainty.Because}, but {LowerFirst(rejected.StatusBecause)}")
            : certainty;
    }

    /// <summary>
    /// Whether the fix engine made the call that broke the line again on a copy with the fix shown, and the call ended without
    /// the error. It is not a run of the program - its fix is no surer for it - but the change was run, so it is said.
    /// </summary>
    private static bool MadeTheBreakingCallAgain(Finding finding) =>
        PreciseFixes.PreciseFixShown.Shown(finding)?.Verification.StatusOf(PreciseFixes.Verification.FixStage.CounterexampleReplayed) ==
        PreciseFixes.Verification.VerificationStatus.Passed;

    /// <summary>The fix engine's status for the fix the report shows, and what it rests on; null when the engine did not look at it.</summary>
    public static string? FixStatus(Finding finding) =>
        PreciseFixes.PreciseFixShown.Shown(finding) is { } shown ? PreciseFixes.PreciseFixShown.StatusLine(shown) : null;

    /// <summary>How the fix the report shows was checked: each stage, marked, with what was done.</summary>
    public static IReadOnlyList<Reason> HowTheFixWasChecked(Finding finding) =>
        PreciseFixes.PreciseFixShown.Shown(finding) is { } shown
            ? [.. PreciseFixes.PreciseFixShown.StagesSaid(shown).Select(stage => new Reason(MarkOf(stage.Status), stage.Text))]
            : [];

    /// <summary>What has to be true for the fix the report shows to be right that Axiom cannot check.</summary>
    public static IReadOnlyList<string> FixAssumptions(Finding finding) =>
        PreciseFixes.PreciseFixShown.Shown(finding)?.Candidate.Assumptions ?? [];

    /// <summary>The other fixes the fix engine considered, each in a line with its status and why.</summary>
    public static IReadOnlyList<string> OtherFixesConsidered(Finding finding) =>
        finding.Precise is { } precise ? [.. precise.Others.Select(PreciseFixes.PreciseFixShown.OtherSaid)] : [];

    /// <summary>Why each fix was proposed and what checked it, one fact a line.</summary>
    public static IReadOnlyList<string> FixEvidence(Finding finding) =>
        finding.Precise is { } precise ? precise.Evidence.Lines(precise.Candidates) : [];

    /// <summary>A fix engine stage's status as the report's marks show it: passed, failed, inconclusive, or not run as skipped.</summary>
    private static StageResult MarkOf(PreciseFixes.Verification.VerificationStatus status) => status switch
    {
        PreciseFixes.Verification.VerificationStatus.Passed => StageResult.Passed,
        PreciseFixes.Verification.VerificationStatus.Failed => StageResult.Failed,
        PreciseFixes.Verification.VerificationStatus.Inconclusive => StageResult.Inconclusive,
        _ => StageResult.Skipped,
    };

    private static string LowerFirst(string text) => text.Length > 1 && char.IsUpper(text[0]) && !char.IsUpper(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    /// <summary>
    /// What FixFinder saw that makes it say so: what the run that traced the value recorded, or what stands behind the finding;
    /// what goes against it - a run given every value it was worked out to fail with that went to its end; and how each stage
    /// of trying the fix went.
    /// </summary>
    public static IReadOnlyList<Reason> WhyItThinksThis(Finding finding)
    {
        var reasons = finding.RootCause is { Evidence.Count: > 0 } cause
            ? cause.Evidence.Select(seen => new Reason(StageResult.Passed, seen)).ToList()
            : [new Reason(StageResult.Passed, Evidence.For(finding))];

        if (finding.Contested is { } wentToItsEnd) reasons.Add(new Reason(StageResult.Failed, wentToItsEnd));

        if (finding.Fix is not null && finding.Verified.WasTested)
        {
            reasons.AddRange(finding.Verified.Steps
                .Where(step => step.Result != StageResult.Skipped)
                .OrderBy(step => step.Stage)
                .Select(step => new Reason(step.Result, step.Detail)));
        }

        return reasons;
    }

    private static string Where(Finding finding) => finding.Line is null && finding.InNotebook is null ? "" : FindingText.Where(finding);

    /// <summary>The error as the language said it - its type and message on one line - or null when it said nothing readable.</summary>
    private static string? Said(Parsing.ParsedError error)
    {
        var message = (error.Message ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
        var type = error.ShortExceptionType ?? error.ErrorCode;
        if (message.Length == 0) return type is { Length: > 0 } ? $"{type}." : null;

        if (message.Length > 300) message = message[..300].TrimEnd() + "...";
        var said = type is { Length: > 0 } && !message.StartsWith(type, StringComparison.Ordinal) ? $"{type}: {message}" : message;
        return said.EndsWith('.') ? said : said + ".";
    }
}
