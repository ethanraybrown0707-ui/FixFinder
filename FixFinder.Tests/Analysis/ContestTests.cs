using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Reporting;
using FixFinder.Core.Teaching;

namespace FixFinder.Tests;

/// <summary>
/// The prosecutor's pass: a failure worked out for values of the function's own parameters, tried with every one of them,
/// that the run does not show. Each program here goes a way the analysis does not follow - text compared with text, a
/// membership test, Java's int wrapping round, JavaScript's typeof null being "object", a nil pointer in a Go interface
/// not being nil - so the values worked out do not break the line, and the run is said against the finding, which is kept
/// as possible. The words each finding carries are those the runs here gave. A value typed, a parameter the values leave
/// free, a way that turns on an item of a list and a call that ends the program are never held against a finding.
/// </summary>
public class ContestTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<string> WrittenAsync(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return path;
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> TriedInPython(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = await WrittenAsync("share.py", code);
        var findings = AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText());
        return await Confirmation.ConfirmAsync(findings, python, CancellationToken.None);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> TriedInJava(string className, string code)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;

        var path = await WrittenAsync(className + ".java", code);
        var program = await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java);
        return await JavaConfirmation.ConfirmAsync(AbstractChecks.Run(program, new SourceText()), program, tools.Javac, tools.Java, CancellationToken.None);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> TriedInJavaScript(string code)
    {
        if (TargetFactory.FindOnPath("node") is not { } node) return null;

        var path = await WrittenAsync("greet.js", code);
        var program = await JavaScriptFrontend.ReadAsync([path]);
        return await JavaScriptConfirmation.ConfirmAsync(AbstractChecks.Run(program, new SourceText()), program, node, CancellationToken.None);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> TriedInGo(string code)
    {
        var path = await WrittenAsync("main.go", code);
        if (GoFrontend.FindGo(path) is not { } go) return null;

        var program = await GoFrontend.ReadAsync([path], go);
        return await GoConfirmation.ConfirmAsync(AbstractChecks.Run(program, new SourceText()), program, go, CancellationToken.None);
    }

    private const string ComparedText =
        "def share(name):\n    parts = 1\n    if len(name) == 3 and name == \"abc\":\n        parts = 0\n    return 100 / parts\n\n\nprint(share(\"xy\"))\n";

    [Fact]
    public async Task APythonCallGivenEveryValueThatGoesToItsEndIsSaidAgainstTheFinding()
    {
        // The way that fails turns on name == "abc", which the analysis does not follow, so its values say only that name has
        // 3 items - and [0, 0, 0] is not "abc".
        if (await TriedInPython(ComparedText) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.True(division.WitnessIsComplete);
        Assert.Equal(Confidence.Possible, division.Confidence);
        Assert.Null(division.Confirmation);
        Assert.Equal("Running `share(name=[0, 0, 0])`, with every value it was worked out to fail with, went to its end without stopping - line 5 ran, and did not fail.",
            division.Contested);
    }

    [Fact]
    public async Task APythonCallThatNeverReachesTheLineSaysSo()
    {
        const string code = "def share(marks):\n    parts = 1\n    if len(marks) == 3:\n        parts = 0\n    if 0 in marks:\n        return 0\n" +
                            "    return 100 / parts\n\n\nprint(share([4, 5]))\n";
        if (await TriedInPython(code) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.Equal("Running `share(marks=[0, 0, 0])`, with every value it was worked out to fail with, went to its end without stopping - it never reached line 7.",
            division.Contested);
    }

    [Fact]
    public async Task AWayThatTurnsOnAnItemOfAListIsNeverHeldAgainstTheFinding()
    {
        // marks[0] is an item the values cannot give, so they are not every value the way turns on.
        const string code = "def share(marks):\n    parts = 1\n    if len(marks) == 3:\n        parts = 0\n    if marks[0] == 0:\n        return 0\n" +
                            "    return 100 / parts\n\n\nprint(share([4, 5]))\n";
        if (await TriedInPython(code) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.False(division.WitnessIsComplete);
        Assert.Null(division.Contested);
    }

    [Fact]
    public async Task WhatIsTypedIsNeverHeldAgainstTheFinding()
    {
        // The program typing xxx goes to its end - but a value typed, which a loop can read again, is never held against it.
        const string code = "name = input()\nparts = 1\nif len(name) == 3 and name == \"abc\":\n    parts = 0\nprint(100 / parts)\n";
        if (await TriedInPython(code) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.True(division.WitnessIsComplete);
        Assert.Null(division.Contested);
        Assert.Null(division.Confirmation);
    }

    [Fact]
    public async Task AFunctionThatEndsTheProgramIsNeverHeldAgainstTheFinding()
    {
        // Given [0, 0, 0], share stops the program at sys.exit: it did not go to its end.
        const string code = "import sys\n\n\ndef share(name):\n    parts = 1\n    if len(name) == 3 and name == \"abc\":\n        parts = 0\n" +
                            "    if 0 in name:\n        sys.exit(\"no zeros\")\n    return 100 / parts\n\n\nprint(share(\"xy\"))\n";
        if (await TriedInPython(code) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.True(division.WitnessIsComplete);
        Assert.Null(division.Contested);
        Assert.Null(division.Confirmation);
    }

    [Fact]
    public async Task AJavaIntThatWrapsRoundGoesTheOtherWay()
    {
        // 1500000001 + 1500000001 is past the largest int, and Java wraps it round below zero, so the if is not taken.
        const string code = "public class Doubling {\n    static int share(int count) {\n        int parts = 1;\n" +
                            "        if (count > 1500000000 && count + count > 0) {\n            parts = 0;\n        }\n        return 100 / parts;\n    }\n\n" +
                            "    public static void main(String[] args) {\n        System.out.println(share(5));\n    }\n}\n";
        if (await TriedInJava("Doubling", code) is not { } findings) return;

        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.Equal("`count` is 1500000001", division.Witness);
        Assert.Equal(Confidence.Possible, division.Confidence);
        Assert.Equal("Running `share(1500000001)`, with every value it was worked out to fail with, went to its end without stopping.", division.Contested);
    }

    private const string TypeOfNull =
        "function greet(person) {\n    if (person === null) {\n        console.log(\"nobody there\");\n    }\n" +
        "    if (typeof person === \"object\") {\n        return \"someone\";\n    }\n    return \"hello \" + person.name;\n}\n\n" +
        "console.log(greet({ name: \"sam\" }));\n";

    [Fact]
    public async Task JavaScriptsTypeofNullIsObjectSoTheCallReturnsFirst()
    {
        if (await TriedInJavaScript(TypeOfNull) is not { } findings) return;

        var nothing = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used");
        Assert.Equal(8, nothing.Span.Line);
        Assert.Equal(Confidence.Possible, nothing.Confidence);
        Assert.Equal("Running `greet(null)`, with every value it was worked out to fail with, went to its end without stopping.", nothing.Contested);
    }

    [Fact]
    public async Task AJavaScriptParameterTheValuesLeaveFreeIsNeverHeldAgainstTheFinding()
    {
        // greeting is given undefined, a value the run chose, so the call going to its end is not said against the finding.
        const string code = "function greet(person, greeting) {\n    if (person === null) {\n        console.log(\"nobody there\");\n    }\n" +
                            "    if (typeof person === \"object\") {\n        return greeting;\n    }\n    return greeting + person.name;\n}\n\n" +
                            "console.log(greet({ name: \"sam\" }, \"hello \"));\n";
        if (await TriedInJavaScript(code) is not { } findings) return;

        var nothing = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used");
        Assert.Null(nothing.Contested);
        Assert.Null(nothing.Confirmation);
    }

    [Fact]
    public async Task AGoNilPointerInAnInterfaceIsNotANilInterface()
    {
        const string code = "package main\n\nimport \"fmt\"\n\ntype Person struct {\n\tName string\n}\n\nfunc greet(person *Person) string {\n" +
                            "\tif person == nil {\n\t\tfmt.Println(\"nobody there\")\n\t}\n\tvar asked interface{} = person\n\tif asked != nil {\n" +
                            "\t\treturn \"someone\"\n\t}\n\treturn \"hello \" + person.Name\n}\n\nfunc main() {\n\tfmt.Println(greet(&Person{Name: \"sam\"}))\n}\n";
        if (await TriedInGo(code) is not { } findings) return;

        var nothing = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used");
        Assert.Equal(Confidence.Possible, nothing.Confidence);
        Assert.Equal("Running `greet(nil)`, with every value it was worked out to fail with, went to its end without stopping.", nothing.Contested);
    }

    private static Finding Contested() => new()
    {
        Kind = FindingKind.Runtime,
        Severity = Severity.Error,
        Confidence = Confidence.Possible,
        File = @"C:\work\Doubling.java",
        Line = 7,
        Title = "`parts` is 0 here",
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = "analysis-division-by-zero",
        FoundBy = "symbolic execution",
        Witness = "`count` is 1500000001",
        Contested = "Running `share(1500000001)`, with every value it was worked out to fail with, went to its end without stopping.",
    };

    [Fact]
    public void TheValuesAreSaidAsWorkedOutAndTheRunIsSaidAgainstThem()
    {
        var finding = Contested();

        Assert.Equal("Worked out to fail when `count` is 1500000001", FindingText.Witness(finding));
        Assert.Equal("Fails when `count` is 1500000001", FindingText.Witness(finding with { Contested = null }));
        Assert.Equal("Not reproduced: Running `share(1500000001)`, with every value it was worked out to fail with, went to its end without stopping.",
            FindingText.Contested(finding));
        Assert.Equal("Possible (worked-out input did not break it)", Core.Checking.Evidence.Labelled(finding));
        Assert.Equal("Following the values through the code - symbolic execution - showed it; it was worked out to fail when `count` is 1500000001.",
            Core.Checking.Evidence.For(finding));

        var reasons = FindingLayout.WhyItThinksThis(finding);
        Assert.Equal(StageResult.Failed, reasons[^1].Mark);
        Assert.Equal(finding.Contested, reasons[^1].Text);
    }

    [Fact]
    public void ValuesARunWentToItsEndWithAreNoWayToSeeItHappen()
    {
        Assert.Null(Reproduction.For(Contested()));
        Assert.Equal("Worked out from the code, it fails here when `count` is 1500000001: run it with values like those to see it happen.",
            Reproduction.For(Contested() with { Contested = null }));
    }

    [Fact]
    public void AFixForAFailureTheValuesDidNotShowIsNeverMoreThanPossible()
    {
        var fix = new LocalFix
        {
            RuleId = "guard-the-divisor",
            Title = "Divide only when parts is not 0",
            Explanation = "",
            File = @"C:\work\Doubling.java",
            StartLine = 7,
            RemoveCount = 1,
            NewLines = ["return parts == 0 ? 0 : 100 / parts;"],
        };
        var ran = Verification.NotTested.With(VerificationStage.Ran, StageResult.Passed, "The copy ran.");

        var certainty = FindingLayout.FixConfidence(Contested() with { Fix = fix, Verified = ran })!;
        Assert.Equal(Confidence.Possible, certainty.Level);
        Assert.Equal("a copy with the change ran to the end, but the code as it is went to its end too, given the values it was worked out to fail with",
            certainty.Because);
        Assert.Equal(Confidence.Likely, FindingLayout.FixConfidence(Contested() with { Contested = null, Fix = fix, Verified = ran })!.Level);
    }
}
