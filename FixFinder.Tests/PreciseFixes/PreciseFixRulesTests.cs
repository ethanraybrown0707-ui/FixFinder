using System.Text;
using FixFinder.Core;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using FixFinder.Core.PreciseFixes;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Evidence;
using FixFinder.Core.PreciseFixes.Generation;
using FixFinder.Core.PreciseFixes.Intake;
using FixFinder.Core.PreciseFixes.Patching;
using FixFinder.Core.PreciseFixes.Ranking;
using FixFinder.Core.PreciseFixes.Rules;
using FixFinder.Core.PreciseFixes.Rules.Concurrency;
using FixFinder.Core.PreciseFixes.Rules.Loops;
using FixFinder.Core.PreciseFixes.Rules.Objects;
using FixFinder.Core.PreciseFixes.Rules.Variables;
using FixFinder.Core.PreciseFixes.Transformations;
using FixFinder.Core.PreciseFixes.Verification;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// The fix engine's rules beyond the division guard - a loop one out, a total replaced, a thread run instead of started, a wait
/// with no loop, a value that can be missing - each given the finding the analyses really make and shown to write the exact
/// change, and to leave alone what it does not fit; Roslyn's own C# fixes; the breaking calls of Java, Go and JavaScript made
/// again with a fix; a fix applied in every file with one click; and the larger copy for a program's own tests.
/// </summary>
public class PreciseFixRulesTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_temp.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    /// <summary>
    /// What a rule makes of the analyses' finding of <paramref name="checkId"/> in the program: the change it writes, as the
    /// file's lines read with it, and the candidate - none when the rule does not fit.
    /// </summary>
    private static (RepairCandidate? Candidate, IReadOnlyList<string>? Lines) Answer(IPreciseFixRule rule, string checkId, string path, IrProgram program)
    {
        var analysed = AbstractChecks.Run(program, new SourceText()).FirstOrDefault(finding => finding.CheckId == checkId);
        Assert.True(analysed is not null, $"no {checkId} was found in {Path.GetFileName(path)}");
        var source = SourceFile.Read(path)!;
        var finding = FindingFactory.FromAnalysis(analysed);
        var context = FixContext.Of(FixIntake.From(finding, source, program), finding, source, program);

        Assert.Contains(FixRuleRegistry.RulesFor(context.Request), registered => registered.Id == rule.Id);
        var candidate = rule.IsApplicable(context) ? rule.Generate(context).SingleOrDefault() : null;
        return (candidate, candidate?.Main.ApplyTo(source));
    }

    private static bool NoFinding(string checkId, IrProgram program) =>
        AbstractChecks.Run(program, new SourceText()).All(finding => finding.CheckId != checkId);

    private async Task<(string Path, IrProgram Program)?> Python(string name, string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;
        var path = Write(name, code);
        return (path, await PythonFrontend.ReadAsync([path], python));
    }

    private async Task<(string Path, IrProgram Program)?> Java(string className, string code)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Write(className + ".java", code);
        return (path, await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java));
    }

    private async Task<(string Path, IrProgram Program)> CSharp(string code)
    {
        var path = Write("Sample.cs", code);
        return (path, await CSharpFrontend.ReadAsync([path]));
    }

    private async Task<(string Path, IrProgram Program)> JavaScript(string code)
    {
        var path = Write("sample.js", code);
        return (path, await JavaScriptFrontend.ReadAsync([path]));
    }

    // ---- A loop one out ----

    [Fact]
    public async Task APythonRangeOnePastTheEndIsMadeToStopOneSooner()
    {
        if (await Python("sums.py", "def total_of(values):\n    total = 0\n    for i in range(len(values) + 1):\n        total += values[i]\n    return total\n") is not var (path, program)) return;

        var (candidate, lines) = Answer(new LoopBoundRule(), "analysis-index-out-of-range", path, program);

        Assert.Equal("    for i in range(len(values)):", lines![2]);
        Assert.Equal(3, candidate!.Main.StartLine);
        Assert.False(candidate.OnlyStopsTheFailure);
        Assert.Contains("past the end of `values`", candidate.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACSharpLoopThatGoesUpToTheLengthStopsBeforeIt()
    {
        var (path, program) = await CSharp("class Sums\n{\n    static int Total(int[] values)\n    {\n        int total = 0;\n" +
                                           "        for (int i = 0; i <= values.Length; i++)\n        {\n            total += values[i];\n        }\n        return total;\n    }\n}\n");

        var (_, lines) = Answer(new LoopBoundRule(), "analysis-index-out-of-range", path, program);

        Assert.Equal("        for (int i = 0; i < values.Length; i++)", lines![5]);
    }

    [Fact]
    public async Task ACSharpLoopThatReadsBeforeTheStartStartsOneLater()
    {
        var (path, program) = await CSharp("class Sums\n{\n    static int Total(int[] values)\n    {\n        int total = 0;\n" +
                                           "        for (int i = 0; i < values.Length; i++)\n        {\n            total += values[i - 1];\n        }\n        return total;\n    }\n}\n");

        var (candidate, lines) = Answer(new LoopBoundRule(), "analysis-index-out-of-range", path, program);

        Assert.Equal("        for (int i = 1; i < values.Length; i++)", lines![5]);
        Assert.Contains("before the start of `values`", candidate!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALoopThatStaysInsideItsListIsNotFound()
    {
        var (_, program) = await CSharp("class Sums\n{\n    static int Total(int[] values)\n    {\n        int total = 0;\n" +
                                        "        for (int i = 0; i < values.Length; i++)\n        {\n            total += values[i];\n        }\n        return total;\n    }\n}\n");

        Assert.True(NoFinding("analysis-index-out-of-range", program));
    }

    // ---- A total replaced each time round ----

    [Fact]
    public async Task APythonTotalGivenANewValueEachTimeRoundIsAddedTo()
    {
        if (await Python("prices.py", "def total_of(prices):\n    total = 0\n    for price in prices:\n        total = price\n    return total\n") is not var (path, program)) return;

        var (candidate, lines) = Answer(new TotalAddedRule(), "analysis-total-replaced-each-time", path, program);

        Assert.Equal("        total += price", lines![3]);
        Assert.Equal("Add `price` to `total` on line 4, instead of replacing it", candidate!.Title);
    }

    [Fact]
    public async Task ACSharpTotalGivenANewValueEachTimeRoundIsAddedTo()
    {
        var (path, program) = await CSharp("class Prices\n{\n    static int Total(int[] prices)\n    {\n        int total = 0;\n" +
                                           "        foreach (int price in prices)\n        {\n            total = price;\n        }\n        return total;\n    }\n}\n");

        var (_, lines) = Answer(new TotalAddedRule(), "analysis-total-replaced-each-time", path, program);

        Assert.Equal("            total += price;", lines![7]);
    }

    [Fact]
    public async Task ATotalAddedToIsNotFound()
    {
        if (await Python("prices.py", "def total_of(prices):\n    total = 0\n    for price in prices:\n        total += price\n    return total\n") is not var (_, program)) return;

        Assert.True(NoFinding("analysis-total-replaced-each-time", program));
    }

    // ---- A thread run here instead of started ----

    [Fact]
    public async Task APythonThreadRunHereIsStarted()
    {
        if (await Python("work.py", "import threading\n\ndef work():\n    print('working')\n\nt = threading.Thread(target=work)\nt.run()\n") is not var (path, program)) return;

        var (candidate, lines) = Answer(new ThreadStartRule(), "analysis-run-not-start", path, program);

        Assert.Equal("t.start()", lines![6]);
        Assert.Contains("join", Assert.Single(candidate!.Assumptions), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AJavaThreadRunHereIsStarted()
    {
        if (await Java("Start", "public class Start {\n    static void go() {\n        Thread t = new Thread(() -> System.out.println(\"hi\"));\n        t.run();\n    }\n}\n") is not var (path, program)) return;

        var (_, lines) = Answer(new ThreadStartRule(), "analysis-run-not-start", path, program);

        Assert.Equal("        t.start();", lines![3]);
    }

    // ---- A wait with no loop round it ----

    [Fact]
    public async Task AJavaWaitUnderAnIfWaitsInAWhile()
    {
        if (await Java("Box", "public class Box {\n    private boolean full;\n    synchronized void take() throws InterruptedException {\n        if (!full) wait();\n    }\n}\n") is not var (path, program)) return;

        var (candidate, lines) = Answer(new WaitInLoopRule(), "analysis-wait-not-in-loop", path, program);

        Assert.Equal("        while (!full) wait();", lines![3]);
        Assert.Contains("`!full`", candidate!.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AJavaWaitWithAnElseIsLeftAlone()
    {
        if (await Java("Box", "public class Box {\n    private boolean full;\n    synchronized void take() throws InterruptedException {\n        if (!full) wait(); else notify();\n    }\n}\n") is not var (path, program)) return;

        var (candidate, _) = Answer(new WaitInLoopRule(), "analysis-wait-not-in-loop", path, program);

        Assert.Null(candidate);
    }

    // ---- A value that can be missing ----

    private const string PythonFound =
        "def shout(items, wanted):\n    found = None\n    for item in items:\n        if item == wanted:\n            found = item\n    return found.upper()\n";

    [Fact]
    public async Task APythonValueThatCanBeNoneIsUsedOnlyWhenItIsThere()
    {
        if (await Python("shout.py", PythonFound) is not var (path, program)) return;

        var (candidate, lines) = Answer(new NullGuardRule(), "analysis-null-used", path, program);

        Assert.Equal("    return (found.upper() if found is not None else None)", lines![5]);
        Assert.True(candidate!.OnlyStopsTheFailure);
        Assert.True(candidate.Main.OnlyStopsTheFailure);
    }

    [Fact]
    public async Task APythonCallThatIsTheWholeLineIsMadeOnlyWhenTheValueIsThere()
    {
        if (await Python("close.py", "def close_first(files, wanted):\n    found = None\n    for each in files:\n        if each.name == wanted:\n            found = each\n    found.close()\n") is not var (path, program)) return;

        var (_, lines) = Answer(new NullGuardRule(), "analysis-null-used", path, program);

        Assert.Equal("    if found is not None: found.close()", lines![5]);
    }

    [Fact]
    public async Task AJavaScriptValueThatCanBeNullIsReadWithOptionalChaining()
    {
        var (path, program) = await JavaScript("function shout(items, wanted) {\n    let found = null;\n    for (const item of items) {\n        if (item === wanted) {\n            found = item;\n        }\n    }\n    return found.toUpperCase();\n}\n");

        var (_, lines) = Answer(new NullGuardRule(), "analysis-null-used", path, program);

        Assert.Equal("    return found?.toUpperCase();", lines![7]);
    }

    [Fact]
    public async Task AValueThatIsAlwaysNoneIsNotGuarded()
    {
        if (await Python("always.py", "def shout():\n    found = None\n    return found.upper()\n") is not var (path, program)) return;

        var (candidate, _) = Answer(new NullGuardRule(), "analysis-null-used", path, program);

        Assert.Null(candidate);
    }

    [Fact]
    public void EveryNewRuleIsInTheCatalogue()
    {
        var catalogued = FixRuleRegistry.Catalogue.Select(entry => entry.Metadata.RuleId).ToHashSet();

        Assert.Superset(new HashSet<string>
        {
            "precise-division-guard", "precise-loop-bound", "precise-total-added", "precise-thread-start", "precise-wait-in-loop", "precise-null-guard",
        }, catalogued);
    }

    // ---- Roslyn's own C# fixes ----

    /// <summary>A C# compile error as the build reports it: its code, on its line of the file.</summary>
    private Finding CompileError(string path, int line, string code, string message) => new()
    {
        Kind = FindingKind.Syntax, Severity = Severity.Error, Confidence = Confidence.Certain, File = path, Line = line, RuleId = "csharp-" + code,
        Title = message, Explanation = message, WhyItMatters = "", SuggestedFix = "", CorrectedExample = "",
        Error = new ParsedError { LanguageId = "csharp", Confidence = 100, RawText = message, FirstLineSequence = 0, Frames = [], ErrorCode = code, Message = message },
    };

    private async Task<IReadOnlyList<RepairCandidate>> RoslynFixes(string code, int line, string errorCode)
    {
        var path = Write(Path.Combine("roslyn", "Program.cs"), code);
        var finding = CompileError(path, line, errorCode, "the compiler's error");
        var source = SourceFile.Read(path)!;
        var context = FixContext.Of(FixIntake.From(finding, source), finding, source, null);
        return await RoslynCodeFixes.ForAsync(context, CancellationToken.None);
    }

    [Fact]
    public async Task RoslynChangesAMisspeltNameToTheOneItMeant()
    {
        if (DotnetSdks.Dotnet is null) return;
        var fixes = await RoslynFixes("using System;\n\nclass Program\n{\n    static void Main()\n    {\n        Conosle.WriteLine(1);\n    }\n}\n", 7, "CS0103");

        var spelling = Assert.Single(fixes, fix => fix.RuleId == "roslyn-SpellCheck");
        Assert.Equal("Change 'Conosle' to 'Console'", spelling.Title);
        Assert.Equal(CandidateGenerator.CompilerSuggestion, spelling.Generator);
        Assert.Equal((7, 1), (spelling.Main.StartLine, spelling.Main.RemoveCount));
        Assert.Equal(["        Console.WriteLine(1);"], spelling.Main.NewLines);
        Assert.Equal("Roslyn's own suggestion", spelling.CameFrom!.Describe);
    }

    [Fact]
    public async Task RoslynPutsTheMissingUsingAtTheTop()
    {
        if (DotnetSdks.Dotnet is null) return;
        var fixes = await RoslynFixes("class Program\n{\n    static void Main()\n    {\n        var marks = new List<int>();\n    }\n}\n", 5, "CS0246");

        var import = Assert.Single(fixes, fix => fix.RuleId == "roslyn-AddImport");
        Assert.Equal(1, import.Main.StartLine);
        Assert.Equal("using System.Collections.Generic;", import.Main.NewLines[0]);
    }

    [Fact]
    public async Task RoslynWritesTheCastADoubleGivenToAnIntNeeds()
    {
        if (DotnetSdks.Dotnet is null) return;
        var fixes = await RoslynFixes("class Program\n{\n    static int Half(double mark)\n    {\n        int half = mark / 2;\n        return half;\n    }\n}\n", 5, "CS0266");

        var cast = Assert.Single(fixes, fix => fix.RuleId == "roslyn-AddExplicitCast");
        Assert.Equal(["        int half = (int)(mark / 2);"], cast.Main.NewLines);
    }

    [Fact]
    public async Task RoslynIsNeverAskedToMakeUpCodeForANameThatIsNowhere()
    {
        if (DotnetSdks.Dotnet is null) return;
        var fixes = await RoslynFixes("class Program\n{\n    static void Main()\n    {\n        Frobnicate();\n    }\n}\n", 5, "CS0103");

        Assert.DoesNotContain(fixes, fix => fix.Main.NewLines.Any(written => written.Contains("Frobnicate()\n", StringComparison.Ordinal) ||
                                                                              written.Contains("void Frobnicate", StringComparison.Ordinal) ||
                                                                              written.Contains("NotImplementedException", StringComparison.Ordinal)));
        Assert.All(fixes, fix => Assert.Contains(fix.CameFrom!.Title, RoslynCodeFixes.Precise));
    }

    [Fact]
    public void ALineChangeIsTheLinesBetweenWhatIsAlikeBeforeAndAfter()
    {
        var source = new SourceFile { Path = "Program.cs", Lines = ["a", "b", "c", "d"] };

        var change = RoslynCodeFixes.LinesChanged(source, ["a", "B", "x", "c", "d"])!;

        Assert.Equal((2, 1), (change.StartLine, change.RemoveCount));
        Assert.Equal(["B", "x"], change.NewLines);
        Assert.Null(RoslynCodeFixes.LinesChanged(source, ["a", "b", "c", "d"]));
    }

    // ---- The breaking calls made again with a fix ----

    private const string JavaAverage =
        "public class Average {\n    static int average(int[] marks) {\n        int total = 0;\n        for (int mark : marks) {\n            total += mark;\n        }\n" +
        "        return total / marks.length;\n    }\n\n    public static void main(String[] args) {\n        System.out.println(average(new int[] {40, 60}));\n    }\n}\n";

    /// <summary>The Java division by zero this check made certain, with the program and tools to call it again.</summary>
    private async Task<(AnalysisFinding Division, IrProgram Program, (string Javac, string Java) Tools, string Path)?> ConfirmedJavaDivision()
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Write("Average.java", JavaAverage);
        var program = await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java);
        var findings = await JavaConfirmation.ConfirmAsync(AbstractChecks.Run(program, new SourceText()), program, tools.Javac, tools.Java, CancellationToken.None);
        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.Equal(Confidence.Certain, division.Confidence);
        return (division, program, (tools.Javac, tools.Java), path);
    }

    [Theory]
    [InlineData("        return marks.length == 0 ? 0 : total / marks.length;", RunAgainOutcome.RunsToItsEnd, "`average(new int[0])` now returns without failing")]
    [InlineData("        return total / marks.length;", RunAgainOutcome.StillFails, "`average(new int[0])` still stops with ArithmeticException: / by zero")]
    [InlineData("        return marks[marks.length];", RunAgainOutcome.FailsOtherwise, "`average(new int[0])` now stops with ArrayIndexOutOfBoundsException")]
    public async Task AJavaCallThatBrokeTheCodeIsMadeAgainWithTheChange(string line7, RunAgainOutcome outcome, string saidStart)
    {
        if (await ConfirmedJavaDivision() is not var (division, program, tools, path)) return;
        var change = LocalFix.ReplaceLine("test", "change", "change", path, 7, line7);

        var called = await JavaConfirmation.CallAgainAsync(division, program, [change], tools.Javac, tools.Java, CancellationToken.None);

        Assert.Equal(outcome, called!.Outcome);
        Assert.StartsWith(saidStart, called.Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGoCallThatBrokeTheCodeIsMadeAgainWithACheckPutBeforeIt()
    {
        var path = Write(Path.Combine("gomodule", "marks.go"), "package main\n\nimport \"fmt\"\n\nfunc average(marks []int) int {\n\ttotal := 0\n\tfor _, mark := range marks {\n\t\ttotal += mark\n\t}\n" +
                                                               "\treturn total / len(marks)\n}\n\nfunc main() {\n\tfmt.Println(average([]int{40, 60}))\n}\n");
        if (GoFrontend.FindGo(path) is not { } go) return;
        var program = await GoFrontend.ReadAsync([path], go);
        var findings = await GoConfirmation.ConfirmAsync(AbstractChecks.Run(program, new SourceText()), program, go, CancellationToken.None);
        var division = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.Equal(Confidence.Certain, division.Confidence);
        var guard = new LocalFix
        {
            RuleId = "test", Title = "guard", Explanation = "guard", File = path, StartLine = 10, RemoveCount = 1,
            NewLines = ["\tif len(marks) == 0 {", "\t\treturn 0", "\t}", "\treturn total / len(marks)"],
        };

        var called = await GoConfirmation.CallAgainAsync(division, program, [guard], go, CancellationToken.None);

        Assert.Equal(RunAgainOutcome.RunsToItsEnd, called!.Outcome);
        Assert.Equal("`average([]int{})` now returns without failing", called.Said);
    }

    [Fact]
    public async Task AJavaScriptCallThatBrokeTheCodeIsMadeAgainWithOptionalChaining()
    {
        if (TargetFactory.FindOnPath("node") is not { } node) return;
        var path = Write("people.js", "function greet(person) {\n    if (person === null) {\n        console.log(\"nobody there\");\n    }\n    return \"hello \" + person.name;\n}\n\n" +
                                      "console.log(greet({ name: \"sam\" }));\n");
        var program = await JavaScriptFrontend.ReadAsync([path]);
        var findings = await JavaScriptConfirmation.ConfirmAsync(AbstractChecks.Run(program, new SourceText()), program, node, CancellationToken.None);
        var nothing = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used" && finding.Span.Line == 5);
        Assert.Equal(Confidence.Certain, nothing.Confidence);

        var fixedCall = await JavaScriptConfirmation.CallAgainAsync(nothing, program, [LocalFix.ReplaceLine("test", "c", "c", path, 5, "    return \"hello \" + person?.name;")], node, CancellationToken.None);
        var outsideItsFunction = await JavaScriptConfirmation.CallAgainAsync(nothing, program, [LocalFix.ReplaceLine("test", "c", "c", path, 8, "greet(null);")], node, CancellationToken.None);

        Assert.Equal(RunAgainOutcome.RunsToItsEnd, fixedCall!.Outcome);
        Assert.Equal(RunAgainOutcome.NotRun, outsideItsFunction!.Outcome);
    }

    [Fact]
    public async Task AJavaProgramsGuardHasTheCallThatBrokeItMadeAgainWhenTheWholeProgramIsChecked()
    {
        if (JavaFrontend.FindTools() is null) return;
        var path = Write("Average.java", JavaAverage);
        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path)! }.CheckAsync(launch);

        var division = Assert.Single(report.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        var guard = Assert.Single(division.Precise!.Candidates, candidate => candidate.Candidate.RuleId == "precise-division-guard");
        Assert.Equal(VerificationStatus.Passed, guard.Verification.StatusOf(FixStage.CounterexampleReplayed));
        Assert.Contains("`average(new int[0])` now returns without failing", guard.Verification.OutcomeOf(FixStage.CounterexampleReplayed)!.Detail, StringComparison.Ordinal);
    }

    // ---- One click, every file ----

    /// <summary>
    /// A misspelt helper name in main.py and other.py: the finding's own fix - certain, as a copy with it printed what it should -
    /// and the same change carried to other.py, checked as <paramref name="everywhereStatus"/>.
    /// </summary>
    private (Finding Finding, string Main, string Other) RenameEverywhere(FixStatus everywhereStatus)
    {
        var main = Write(Path.Combine("rename", "main.py"), "import helpers\nprint(helpers.avreage([1, 2]))\n");
        var other = Write(Path.Combine("rename", "other.py"), "import helpers\nvalue = helpers.avreage([3])\n");
        Write(Path.Combine("rename", "helpers.py"), "def average(values):\n    return sum(values) / len(values)\n");

        var source = SourceFile.Read(main)!;
        var finding = new Finding
        {
            Kind = FindingKind.Runtime, Severity = Severity.Error, Confidence = Confidence.Certain, File = main, Line = 2, RuleId = "python-attribute-error",
            Title = "module 'helpers' has no attribute 'avreage'", Explanation = "module 'helpers' has no attribute 'avreage'", WhyItMatters = "", SuggestedFix = "", CorrectedExample = "",
            Error = new ParsedError { LanguageId = "python", Confidence = 100, RawText = "", FirstLineSequence = 0, Frames = [], Message = "module 'helpers' has no attribute 'avreage'" },
            Fix = LocalFix.ReplaceLine("python-attribute-error", "Change avreage to average", "Did you mean average", main, 2, "print(helpers.average([1, 2]))"),
            Verified = new Verification { Steps = [new VerificationStep(VerificationStage.MatchedExpectedOutput, StageResult.Passed, "printed 1.5")] },
        };

        var request = FixIntake.From(finding, source);
        var context = FixContext.Of(request, finding, source, null, [main, other]);
        var own = LanguageFixAdapters.MadeExact(RepairCandidate.Of(finding.Fix, null, []), context);
        var carried = LanguageFixAdapters.MadeExact(MultiFileRename.From(own, context)!, context);
        var passed = FixVerificationRecord.Empty.With(FixStage.PatchApplies, VerificationStatus.Passed, "fits").With(FixStage.FindingGone, VerificationStatus.Passed, "gone");
        var precise = new PreciseFix(request,
            [
                new FixEvidence(own, passed, FixStatus.VerifiedAgainstAvailableRequirements, "it printed what it should", null) { IsTheFindingsOwn = true },
                new FixEvidence(carried, passed, everywhereStatus, "the reason", null),
            ],
            new FixEvidenceRecord(finding.Id, request.StableId, request.Source, "line 2 of main.py", [], 0));
        return (finding with { Precise = precise }, main, other);
    }

    [Fact]
    public void AFixCheckedInEveryFileIsAppliedToAllOfThemAndUndoneTogether()
    {
        var (finding, main, other) = RenameEverywhere(FixStatus.Validated);
        var keepIn = Path.Combine(_temp.Path, "kept");

        Assert.Null(OneClickFix.WhyNotEverywhere(finding));
        var (applied, whyNot) = OneClickFix.ApplyEverywhere(finding, keepIn);

        Assert.Null(whyNot);
        Assert.Equal(2, applied!.Files.Count);
        Assert.Equal("print(helpers.average([1, 2]))", File.ReadAllLines(main)[1]);
        Assert.Equal("value = helpers.average([3])", File.ReadAllLines(other)[1]);

        var (undone, notUndone) = OneClickFix.UndoLast(keepIn);
        Assert.Null(notUndone);
        Assert.Equal(2, undone!.Files.Count);
        Assert.Equal("print(helpers.avreage([1, 2]))", File.ReadAllLines(main)[1]);
        Assert.Equal("value = helpers.avreage([3])", File.ReadAllLines(other)[1]);
    }

    [Theory]
    [InlineData(FixStatus.Inconclusive)]
    [InlineData(FixStatus.Suggested)]
    [InlineData(FixStatus.Rejected)]
    public void AFixInEveryFileThatItsChecksDidNotSettleIsNotOfferedWithOneClick(FixStatus everywhereStatus)
    {
        var (finding, main, other) = RenameEverywhere(everywhereStatus);

        Assert.Equal("Axiom's checks of the change in every file did not settle it: the reason.", OneClickFix.WhyNotEverywhere(finding));
        Assert.Null(OneClickFix.WhyNot(finding));
        Assert.Null(OneClickFix.ApplyEverywhere(finding, Path.Combine(_temp.Path, "kept")).Done);
        Assert.Equal("print(helpers.avreage([1, 2]))", File.ReadAllLines(main)[1]);
        Assert.Equal("value = helpers.avreage([3])", File.ReadAllLines(other)[1]);
    }

    // ---- The copy a program's own tests run in ----

    [Fact]
    public void AProjectWithItsTestsBesideItIsCopiedForItsTestsUpToAThousandFiles()
    {
        var project = Path.Combine(_temp.Path, "project");
        for (var fileNumber = 0; fileNumber <= ProgramCopy.MostFiles; fileNumber++) Write(Path.Combine("project", $"part{fileNumber}.txt"), "x");

        Assert.NotNull(ProgramCopy.TooLargeToCopy(project));
        Assert.Null(ProgramCopy.TooLargeToCopy(project, ProgramCopy.MostFilesForTests));
        Assert.Equal(1000, ProgramCopy.MostFilesForTests);
    }
}
