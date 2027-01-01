namespace FixFinder.Core.Checking;

/// <summary>
/// Why FixFinder is as sure as it says it is, for one finding.
/// </summary>
/// <remarks>
/// The confidence on a finding is a word - certain, likely, possible - and a word is a claim. What makes it worth
/// anything is what stands behind it, and that differs completely from one finding to the next: a compiler refusing to
/// build the file is not the same kind of certainty as a pattern that is usually a mistake, though both could be
/// written "Certain" and left there.
/// <para>
/// Everything said here is read off what actually happened. Where nothing established a finding beyond the rule that
/// noticed it, that is what it says, rather than dressing a pattern match up as proof.
/// </para>
/// </remarks>
public static class Evidence
{
    /// <summary>What stands behind this finding, in one sentence, strongest evidence first.</summary>
    public static string For(Finding finding)
    {
        var parts = new List<string>();

        // Strongest first: something outside FixFinder said so, or the program itself did.
        if (finding.Confirmation is { Length: > 0 })
        {
            parts.Add("the program was run with values that should break this line, and it broke");
        }
        else if (finding.Error is { LanguageId: Parsing.Parsers.SqlErrorParser.Id })
        {
            parts.Add("the script was run in SQLite, which refused this statement");
        }
        else if (finding.Error is { } error && finding.Kind == FindingKind.Syntax)
        {
            parts.Add(error.ErrorCode is { Length: > 0 } code
                ? $"the compiler refused the file, with {code}"
                : "the compiler refused the file");
        }
        else if (finding.Error is not null)
        {
            parts.Add(finding.CarriedOn ? "the program was run and printed this here, and carried on" : "the program was run and stopped here");
        }
        else if (finding.RuleId == "wrong-output")
        {
            parts.Add("the program ran to the end and printed something other than what you said it should");
        }
        else if (finding.RuleId == "stopped-before-expected-output")
        {
            parts.Add("the program was run with what you gave it, and stopped before it printed what you said it should");
        }
        else if (finding.RuleId == "tests-miss-change")
        {
            parts.Add("the tests were run with the line changed in a copy, and every one passed");
        }
        else if (finding.RuleId is "algorithm-sort-wrong" or "algorithm-search-wrong" or "algorithm-extreme-wrong" or "algorithm-prime-wrong" or "algorithm-leap-year-wrong" or "algorithm-factorial-wrong" or "algorithm-reversal-wrong" or "algorithm-gcd-wrong" or "algorithm-fibonacci-wrong" or "algorithm-merge-wrong" or "algorithm-in-order-wrong" or "algorithm-palindrome-wrong" or "algorithm-average-wrong" or "algorithm-parity-wrong" or "algorithm-round-trip-wrong")
        {
            parts.Add("the function was called on lists, numbers or words of Axiom's own, and one came back wrong");
        }
        else if (finding.RuleId == "analysis-same-answer-always")
        {
            parts.Add("every return of the function was read, and each gives back the same answer");
        }
        else if (finding.RuleId == "analysis-duplicate-function")
        {
            parts.Add("the functions' lines were compared one by one, with their own names set aside, and are the same");
        }
        else if (finding.RuleId == Analysis.Recognition.AlgorithmTrial.RepeatedCallsRule)
        {
            parts.Add("the function was called with numbers of Axiom's own and every call counted, as it is and with each answer kept once worked out");
        }
        else if (finding.RuleId == "analysis-class-too-big")
        {
            parts.Add("the class's methods were counted, its constructors and destructor left out");
        }
        else if (finding.RuleId == "analysis-circular-import")
        {
            parts.Add("the program's imports were played out from the file that is run, in the order " +
                      (Path.GetExtension(finding.File).ToLowerInvariant() is ".py" or ".pyw" ? "Python" : "Node") + " runs them");
        }
        else if (finding.FoundBy is { } readTogether && Web.FrontendChecks.IsAFamilysFoundBy(readTogether))
        {
            // A site's or an app's files read together, or the page drawn: said as it is, as no values were followed.
            parts.Add($"{readTogether} showed it");
        }
        else if (finding.FoundBy is { Length: > 0 } technique)
        {
            parts.Add($"following the values through the code - {technique} - showed it");
        }
        else
        {
            parts.Add("the code is written in a way that is usually a mistake");
        }

        // Inputs a run was given in full and went to its end with are said as worked out, never as what makes it fail - the
        // run itself is said against the finding, beside this.
        if (finding.Witness is { Length: > 0 } witness)
            parts.Add(finding.Contested is null ? $"it fails {Analysis.Symbolic.Witness.When(witness)}" : $"it was worked out to fail {Analysis.Symbolic.Witness.When(witness)}");

        if (finding.Slice is { Count: > 1 } slice) parts.Add($"{slice.Count} lines decide the value it goes wrong on");

        if (finding.Verified.IsVerified) parts.Add("and the fix was run and the failure did not come back");
        else if (finding.Verified.ResultOf(VerificationStage.Compiled) == StageResult.Passed) parts.Add(Sql.SqlProgram.IsSql(finding.File) ? "and SQLite ran a copy with the fix" : "and a copy with the fix compiles");

        return Sentence(string.Join("; ", parts));
    }

    /// <summary>
    /// What the confidence word means for this finding rather than in general, for the tooltip beside it.
    /// </summary>
    public static string Behind(Finding finding) => $"{finding.Confidence}: {For(finding)}";

    /// <summary>
    /// Where the confidence comes from, in a few words to go beside it - read off what happened, as <see cref="For"/> is,
    /// strongest first: a run that broke as the analysis said it would; the program crashing, or printing the wrong thing,
    /// when it ran; the compiler refusing it; an input that fails, worked out from the code - which can still depend on what
    /// is typed in, so it is not called proof - or one that a run given it in full went to its end with; a Python program's
    /// imports followed from the file that is run; the page drawn and measured, or a site's or an app's files read together,
    /// by one of <see cref="Web.FrontendChecks"/>' families; the values followed through the code; or the way the code is
    /// written alone.
    /// </summary>
    public static string Source(Finding finding) => finding switch
    {
        { Confirmation.Length: > 0 } => "run reproduced it",
        { Error: not null, Kind: FindingKind.Syntax } => "compiler said so",
        { Error: not null } or { RuleId: "wrong-output" or "stopped-before-expected-output" or "algorithm-sort-wrong" or "algorithm-search-wrong" or "algorithm-extreme-wrong" or "algorithm-prime-wrong" or "algorithm-leap-year-wrong" or "algorithm-factorial-wrong" or "algorithm-reversal-wrong" or "algorithm-gcd-wrong" or "algorithm-fibonacci-wrong" or "algorithm-merge-wrong" or "algorithm-in-order-wrong" or "algorithm-palindrome-wrong" or "algorithm-average-wrong" or "algorithm-parity-wrong" or "algorithm-round-trip-wrong" or "tests-miss-change" } => "seen when it ran",
        { Witness.Length: > 0, Contested: null } => "failing input worked out",
        { Contested.Length: > 0 } => "worked-out input did not break it",
        { RuleId: "analysis-circular-import" } => "imports followed from the file that is run",
        { RuleId: "analysis-duplicate-function" } => "functions compared line by line",
        { RuleId: "analysis-class-too-big" } => "methods counted",
        { RuleId: Analysis.Recognition.AlgorithmTrial.RepeatedCallsRule } => "calls counted",
        { RuleId: "analysis-same-answer-always" } => "every return read",
        { FoundBy: Web.Rendering.DrawnPageChecks.FoundByDrawing } => "page drawn and measured",
        { FoundBy: { } readTogether } when Web.FrontendChecks.IsAFamilysFoundBy(readTogether) => "files read together",
        { FoundBy.Length: > 0 } => "values followed through the code",
        _ => "pattern only",
    };

    /// <summary>The confidence word with where it comes from: "Certain (seen when it ran)".</summary>
    public static string Labelled(Finding finding) => $"{finding.Confidence} ({Source(finding)})";

    private static string Sentence(string text) =>
        text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..] + (text.EndsWith('.') ? "" : ".");
}
