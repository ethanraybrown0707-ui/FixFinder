using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Reporting;

namespace FixFinder.Core.Teaching;

/// <summary>
/// How to put one finding right, as numbered steps: where to look, what kind of problem it is, how to make the change,
/// and how to see that it worked. Every step is built from the finding itself - its file, its line and the code on it,
/// what kind of finding it is, whether FixFinder has a change for it - so a step never says more than the finding does.
/// The corrected code is not given away here: the steps send the reader to it only once they have tried.
/// </summary>
public static class StepByStep
{
    /// <summary>How long a line of code is shown in a step before it is cut, so a step stays one readable sentence.</summary>
    private const int LongestLineShown = 100;

    /// <param name="filesRead">Where the finding's file is read from, when many findings are explained together; read for this one alone otherwise.</param>
    public static IReadOnlyList<string> For(Finding finding, FilesReadOnce? filesRead = null)
    {
        var language = LanguageName(finding);

        var steps = new List<string> { WhereToLook(finding, filesRead), WhatHappened(finding, language) };

        if (finding.CausedBy is not null)
            steps.Add("This one may follow from another problem in the report: put that one right first - this one may go with it.");

        steps.Add(finding.Fix is not null || finding.ExampleIsFromYourCode
            ? "Work out the change from the most likely fix, and make it yourself. When you have tried, Show the corrected code compares your " +
              "change with Axiom's."
            : "Make the change the most likely fix describes.");

        steps.Add(HowToSeeItWorked(finding, language));

        return steps;
    }

    /// <summary>The language's name, or "the language" for a file FixFinder does not check as one.</summary>
    private static string LanguageName(Finding finding) =>
        CodeLanguage.Of(finding.InNotebook?.Notebook ?? finding.File) is { IsAny: false } language ? language.Name : "the language";

    private static string WhereToLook(Finding finding, FilesReadOnce? filesRead)
    {
        var file = FindingText.FileName(finding);

        if (finding.InNotebook is { } place) return $"Open {file} and go to cell {place.Cell}, line {place.Line}{CodeOn(finding, filesRead)}.";
        if (finding.Line is { } line) return $"Open {file} and go to line {line}{CodeOn(finding, filesRead)}.";

        return $"Open {file}. No single line was named for this, so start from what is wrong above.";
    }

    /// <summary>": it reads `total = total / count`" - the code on the finding's line, when the file can be read.</summary>
    private static string CodeOn(Finding finding, FilesReadOnce? filesRead)
    {
        if (finding.Line is not { } number) return "";
        var source = filesRead is null ? SourceFile.Read(finding.File) : filesRead.Read(finding.File);
        if (source?.Line(number) is not { } line) return "";

        var code = line.Trim();
        if (code.Length == 0 || code.Contains('`')) return "";
        if (code.Length > LongestLineShown) code = code[..LongestLineShown].TrimEnd() + " ...";

        return $": it reads `{code}`";
    }

    private static string WhatHappened(Finding finding, string language) => (finding.RuleId, finding.Kind) switch
    {
        ("timed-out", _) =>
            "The program was still running when its time ran out, so Axiom stopped it: nothing went wrong that it printed, but it did not finish.",
        ("tests-miss-change", _) =>
            "The program and its tests pass as they are; this is about what the tests check - with this line changed, every test still passed.",
        ("wrong-output", _) =>
            "The program ran to the end, but what it printed is not what you said it should print.",
        ("stopped-before-expected-output", _) =>
            "The program stopped before it had printed everything you said it should print.",
        ("algorithm-sort-wrong" or "algorithm-search-wrong" or "algorithm-extreme-wrong" or "algorithm-prime-wrong" or "algorithm-leap-year-wrong" or "algorithm-factorial-wrong" or "algorithm-reversal-wrong" or "algorithm-gcd-wrong" or "algorithm-fibonacci-wrong" or "algorithm-merge-wrong" or "algorithm-in-order-wrong" or "algorithm-palindrome-wrong" or "algorithm-average-wrong" or "algorithm-parity-wrong" or "algorithm-round-trip-wrong", _) =>
            "The program can run without an error, but when Axiom called this function with a list, a number or a word of its own, the answer came back wrong - what it was called with is in what is wrong.",
        (_, FindingKind.Syntax) when finding.Error is { LanguageId: Parsing.Parsers.SqlErrorParser.Id } =>
            "SQLite could not read this statement, so nothing of it was done. It went on with the next one.",
        (_, FindingKind.Runtime) when finding.Error is { LanguageId: Parsing.Parsers.SqlErrorParser.Id } =>
            "SQLite read this statement and refused it, so nothing of it was done. It went on with the next one.",
        (_, FindingKind.Syntax) when finding.Severity == Severity.Error && finding.Error is { LanguageId: "bash" } =>
            "Bash could not make sense of this. It runs a script a command at a time as it reads it, so the commands above this one run, and nothing from here on does.",
        (_, FindingKind.Syntax) when finding.Severity == Severity.Error =>
            $"{Capitalised(language)} could not make sense of this, so the program did not run - none of it, or, for a file another one " +
            "uses, none of this file.",
        (_, FindingKind.Syntax) =>
            $"This is a warning, not an error: the program still runs, and the warning says what about this line may be wrong.",
        (_, FindingKind.Runtime) when finding.Severity != Severity.Error || finding.CarriedOn =>
            "Something went wrong while the program ran, but it was not stopped by it - read what is wrong for what it means here.",
        (_, FindingKind.Runtime) when finding.Line is not null =>
            "The program started and ran until this line, and stopped here - everything after it was never reached.",
        (_, FindingKind.Runtime) =>
            "The program started, and stopped part-way while it was running.",
        (_, FindingKind.Logic) when finding.Confidence == Confidence.Possible =>
            "The program runs, but this line may not do what it looks like it does - read what is wrong, and decide whether it is what you meant.",
        (_, FindingKind.Logic) =>
            "The program runs, but this line does not do what it looks like it does, so the answer can come out wrong without any error.",
        (_, FindingKind.Performance) =>
            "The program is right as it is: this is about doing less work as the data it is given grows.",
        _ =>
            "The program works as it is: this is about making it clearer, or safer to change later.",
    };

    private static string HowToSeeItWorked(Finding finding, string language) => (finding.RuleId, finding.Kind) switch
    {
        ("timed-out", _) =>
            "Check it again: once its loops can end - or the input it waits for is given - the program finishes inside its time.",
        ("tests-miss-change", _) =>
            "Check it again: this suggestion goes when a test fails with the line changed - when some test checks what the line does.",
        ("wrong-output" or "stopped-before-expected-output", _) =>
            "Check it again, with the same expected output: this finding goes when the program prints exactly that.",
        ("algorithm-sort-wrong" or "algorithm-search-wrong" or "algorithm-extreme-wrong" or "algorithm-prime-wrong" or "algorithm-leap-year-wrong" or "algorithm-factorial-wrong" or "algorithm-reversal-wrong" or "algorithm-gcd-wrong" or "algorithm-fibonacci-wrong" or "algorithm-merge-wrong" or "algorithm-in-order-wrong" or "algorithm-palindrome-wrong" or "algorithm-average-wrong" or "algorithm-parity-wrong" or "algorithm-round-trip-wrong", _) =>
            "Check it again: this finding goes when the function gives the right answer for everything Axiom calls it with.",
        (_, FindingKind.Syntax or FindingKind.Runtime) when finding.Error is { LanguageId: Parsing.Parsers.SqlErrorParser.Id } =>
            "Check it again: the script runs again, and this finding goes once SQLite takes the statement.",
        (_, FindingKind.Syntax) when finding.Severity == Severity.Error =>
            $"Check it again. Once this is right, {language} reads on past it, and the next mistake, if there is one, is the one reported.",
        (_, FindingKind.Runtime) when finding.Severity == Severity.Error =>
            "Check it again: the program runs again, and when it gets past this point, this crash is fixed.",
        _ =>
            "Check it again: this finding goes once the code no longer does what it describes.",
    };

    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
