using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// JavaScript's logic checks read TypeScript once Node.js has taken its types out - the Node.js the program runs with, not the
/// one on PATH - and when no Node.js here can take them out, they are never said to have read it: the report says they read
/// none of it, and why, and counts only the checks that did. Each Node.js is a stand-in - a .cmd that answers what it is asked,
/// or hands it to the real Node.js - on a PATH of the test's own, and found as the program's Node.js in the places Node.js
/// installs are looked for in, as a test cannot install or uninstall one. Each file's text is the test's own, as what a
/// Node.js answers is kept for each text.
/// </summary>
public class TypeScriptTypesTakenOutTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A Node.js that does not strip types - 22.12, say: its process.features.typescript is false, and it is asked nothing else.</summary>
    private const string NodeThatCannotStripTypes = """
        @echo off
        if "%~1"=="-p" (
          echo false
          exit /b 0
        )
        echo This Node.js does not strip types, and was asked: %* 1>&2
        exit /b 1
        """;

    /// <summary>
    /// A Node.js that strips types, and answers every file it is given to take them out of as Node.js 24.19 answers a file with an
    /// enum on its second line - one answer for each line it reads, until there is nothing more to read.
    /// </summary>
    private const string NodeThatRefusesEveryFile = """
        @echo off
        if "%~1"=="-p" (
          echo strip
          exit /b 0
        )
        :next
        set "asked="
        set /p asked=
        if not defined asked exit /b 0
        echo {"refused":"TypeScript enum is not supported in strip-only mode","line":2}
        goto next
        """;

    /// <summary>
    /// A Node.js that strips types, and answers every file it is given with a line that is no answer at all - writing, each time it
    /// is started, a line to started.txt beside itself.
    /// </summary>
    private const string NodeThatAnswersNothingReadable = """
        @echo off
        if "%~1"=="-p" (
          echo strip
          exit /b 0
        )
        echo started>> "%~dp0started.txt"
        :next
        set "asked="
        set /p asked=
        if not defined asked exit /b 0
        echo This is not an answer.
        goto next
        """;

    /// <summary>A Node.js that strips types: the real one here, found where the test puts it, which is given whatever it is asked.</summary>
    private static string NodeThatHandsEverythingTo(string realNode) => $"""
        @echo off
        if "%~1"=="-p" (
          echo strip
          exit /b 0
        )
        "{realNode}" %*
        """;

    /// <summary>A loop one past the end of the list, written with its types: logic-off-by-one-length finds it on line 2.</summary>
    private const string OffByOne = "const names: string[] = [\"Ada\", \"Bob\"];\nfor (let i: number = 0; i <= names.length; i++) {\n  console.log(names[i]);\n}\n";

    /// <summary>The same loop in a React component written in TypeScript, on line 3.</summary>
    private const string ComponentWithOffByOne =
        "export function Names({ names }: { names: string[] }) {\n  let shown: number = 0;\n  for (let i: number = 0; i <= names.length; i++) {\n" +
        "    shown += names[i].length;\n  }\n  return <p>{shown}</p>;\n}\n";

    /// <summary>The same loop in a Vue component's script, written in TypeScript: the script's tag is on line 5, the loop on line 8.</summary>
    private static string VueComponentWithOffByOne() =>
        "<template>\n  <p>{{ total }}</p>\n</template>\n\n<script setup lang=\"ts\">\nconst marks: number[] = [70, 80];\nlet total: number = 0;\n" +
        $"for (let i: number = 0; i <= marks.length; i++) {{\n  total += marks[i];\n}}\n// {Guid.NewGuid():N}\n</script>\n";

    /// <summary>How many logic checks are TypeScript's own - Angular's of a component's decorator - which read a TypeScript file as it was written.</summary>
    private static int TypeScriptsOwnChecks =>
        LogicPatterns.All.Where(check => check.Extensions.Contains(".ts") && !check.Extensions.Contains(".js")).Select(check => check.Id).Distinct().Count();

    private const string NoNodeFound = "they read TypeScript once Node.js has taken its types out, and no Node.js was found to take them out.";

    /// <summary>The Node.js on this account's PATH, when it strips types itself; null, said, when there is none.</summary>
    private string? RealNodeThatStripsTypes()
    {
        if (TargetFactory.FindOnPath("node") is { } node && TypeScriptCheck.NodeRunsTypeScript(node)) return node;

        output.WriteLine("Not run on this computer: no Node.js on PATH strips TypeScript's types.");
        return null;
    }

    /// <summary>A program of the test's own, in a folder of its own, with Windows' line endings, as cmd.exe reads a batch file.</summary>
    private string ProgramCalled(string folder, string name, string script)
    {
        var program = Path.Combine(_temp.Path, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, script.ReplaceLineEndings("\r\n"));
        return program;
    }

    /// <summary>A file of the test's own; one whose last line is code is made the test's own by a comment after it that no other test writes.</summary>
    private string Written(string relative, string code)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code.EndsWith("</script>\n", StringComparison.Ordinal) ? code : code + $"// {Guid.NewGuid():N}\n");
        return path;
    }

    /// <summary>Programs are looked for on a PATH of the one folder holding this program, and no other, until disposed.</summary>
    private static IDisposable OnPathAlone(string program) => TargetFactory.LookingOnPath(Path.GetDirectoryName(program)!);

    /// <summary>Programs are looked for on a PATH of one empty folder, where none is found, until disposed.</summary>
    private IDisposable WithNothingOnPath() => TargetFactory.LookingOnPath(Directory.CreateDirectory(Path.Combine(_temp.Path, "empty-path")).FullName);

    /// <summary>The program runs with the Node.js given, of the version given - the Node.js a terminal runs, and no other here - until disposed.</summary>
    private static IDisposable ProgramRunsWith(string node, string version) =>
        Nodes.LookingIn(new Nodes.Places([], null, name => name == "node" ? node : null, _ => version));

    /// <summary>No Node.js anywhere: none on PATH, none installed for all users, and no nvm.</summary>
    private static IDisposable NoNodeAnywhere() => Nodes.LookingIn(new Nodes.Places([], null, _ => null, _ => null));

    private async Task<CheckReport> ReadAsync(LaunchPlan plan)
    {
        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.TypeScript }.CheckCodeAsync(plan);
        Said(report);
        return report;
    }

    private void Said(CheckReport report)
    {
        foreach (var finding in report.Findings) output.WriteLine($"finding: {finding.RuleId} at line {finding.Line}");
        foreach (var looked in report.Coverage.LookedFor) output.WriteLine($"looked for: {looked}");
        foreach (var notLooked in report.Coverage.NotLookedFor) output.WriteLine($"not looked for: {notLooked}");
    }

    /// <summary>
    /// No Node.js on PATH, and the program runs with one that strips types - nvm's, say: a quick check finds the mistake written
    /// with its types, as JavaScript's checks read the JavaScript the program's own Node.js makes of it.
    /// </summary>
    [Fact]
    public async Task AQuickCheckTakesTheTypesOutWithTheNodeTheProgramRunsWith()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        var file = Written(Path.Combine("program", "names.ts"), OffByOne);
        using var nothingOnPath = WithNothingOnPath();
        using var programsNode = ProgramRunsWith(ProgramCalled("node-24.19", "node.cmd", NodeThatHandsEverythingTo(realNode)), "24.19.0");
        var plan = TargetFactory.FromFile(file);
        Assert.True(plan.Ok, plan.Problem);

        var report = await ReadAsync(plan);

        Assert.Equal(2, Assert.Single(report.Findings, finding => finding.RuleId == "logic-off-by-one-length").Line);
        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith("The ", StringComparison.Ordinal) &&
                                                           said.Contains(" logic checks for JavaScript read names.ts: ", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Coverage.NotLookedFor, said => said.StartsWith("JavaScript's logic checks read none of ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The Node.js on PATH does not strip types, and the program runs with another that does - one its project's .nvmrc chose,
    /// say: the program's own Node.js takes the types out, and the mistake is found.
    /// </summary>
    [Fact]
    public async Task TheNodeOnPathIsNotTheOneThatTakesTheProgramsTypesOut()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        var file = Written(Path.Combine("program", "names.ts"), OffByOne);
        using var onPath = OnPathAlone(ProgramCalled("node-on-path", "node.cmd", NodeThatCannotStripTypes));
        using var programsNode = ProgramRunsWith(ProgramCalled("node-24.19", "node.cmd", NodeThatHandsEverythingTo(realNode)), "24.19.0");
        var plan = TargetFactory.FromFile(file);
        Assert.True(plan.Ok, plan.Problem);

        var report = await ReadAsync(plan);

        Assert.Equal(2, Assert.Single(report.Findings, finding => finding.RuleId == "logic-off-by-one-length").Line);
        Assert.DoesNotContain(report.Coverage.NotLookedFor, said => said.StartsWith("JavaScript's logic checks read none of ", StringComparison.Ordinal));
    }

    /// <summary>A check that runs the program reads it with the Node.js it runs with too: JavaScript's checks find the loop.</summary>
    [Fact]
    public async Task AFullCheckTakesTheTypesOutWithTheNodeTheProgramRunsWith()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        var file = Written(Path.Combine("program", "names.ts"), OffByOne);
        using var nothingOnPath = WithNothingOnPath();
        using var programsNode = ProgramRunsWith(ProgramCalled("node-24.19", "node.cmd", NodeThatHandsEverythingTo(realNode)), "24.19.0");
        var plan = TargetFactory.FromFile(file);
        Assert.True(plan.Ok, plan.Problem);

        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.TypeScript }.CheckAsync(plan);
        Said(report);

        Assert.Contains(report.Coverage.LookedFor, said => said.StartsWith("The ", StringComparison.Ordinal) &&
                                                           said.Contains(" logic checks for JavaScript read names.ts: 1 found something", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Coverage.NotLookedFor, said => said.StartsWith("JavaScript's logic checks read none of ", StringComparison.Ordinal));
    }

    /// <summary>
    /// No Node.js here at all: a quick check reads the program all the same, and says JavaScript's checks read none of it, and
    /// why - counting only TypeScript's own checks as reading it - where it said every one of JavaScript's had read it and found
    /// nothing.
    /// </summary>
    [Fact]
    public async Task WithNoNodeHereJavaScriptsChecksAreSaidToHaveReadNoneOfIt()
    {
        var file = Written("names.ts", OffByOne);
        using var nothingOnPath = WithNothingOnPath();
        using var noNode = NoNodeAnywhere();
        var plan = TargetFactory.FromFile(file);
        Assert.False(plan.Ok);

        var report = await ReadAsync(plan);

        Assert.DoesNotContain(report.Findings, finding => finding.RuleId == "logic-off-by-one-length");
        Assert.Contains($"JavaScript's logic checks read none of names.ts: {NoNodeFound}", report.Coverage.NotLookedFor);
        Assert.Contains(Coverage.LogicChecksSaid("TypeScript", TypeScriptsOwnChecks, ["names.ts"], 0, 0), report.Coverage.LookedFor);
        Assert.DoesNotContain(report.Coverage.LookedFor, said => said.Contains(" logic checks for JavaScript read ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The Node.js the program runs with does not strip types: that one is named as why JavaScript's checks read none of it.
    /// Axiom never runs such a program, so the plan is made by hand as Axiom would make it, to run the program with that Node.js.
    /// </summary>
    [Fact]
    public async Task TheNodeTheProgramRunsWithIsSaidToBeWhyWhenItDoesNotStripTypes()
    {
        var file = Written(Path.Combine("program", "names.ts"), OffByOne);
        var node = ProgramCalled("node-22.12", "node.cmd", NodeThatCannotStripTypes);
        using var onPath = OnPathAlone(node);
        using var programsNode = ProgramRunsWith(node, "22.12.0");
        var plan = new LaunchPlan(new TargetSpec { ExecutablePath = node, Arguments = "\"names.ts\"", WorkingDirectory = Path.GetDirectoryName(file)! }, null,
            "Running names.ts with Node.js 22.12.0 (on PATH).") { ChosenFile = file };

        var report = await ReadAsync(plan);

        Assert.Contains("JavaScript's logic checks read none of names.ts: they read TypeScript once Node.js has taken its types out, and the Node.js the " +
                        "program runs with - Node.js 22.12.0 (on PATH) - does not strip TypeScript's types, as its process.features.typescript says.",
                        report.Coverage.NotLookedFor);
        Assert.Contains(Coverage.LogicChecksSaid("TypeScript", TypeScriptsOwnChecks, ["names.ts"], 0, 0), report.Coverage.LookedFor);
    }

    /// <summary>
    /// A Node.js that cannot take the types out of a file - an enum, which it will not run with its types taken out - is quoted,
    /// with the line it names, as why JavaScript's checks read none of it; outside a check, the Node.js on PATH is the one asked.
    /// </summary>
    [Fact]
    public void WhatNodeSaidOfAFileItCouldNotTakeTheTypesOutOfIsSaidWithTheLineItNamed()
    {
        var file = Written("colours.ts", "let total: number = 0;\nenum Colour { Red, Green }\n");
        var node = ProgramCalled("node-24.19", "node.cmd", NodeThatRefusesEveryFile);
        using var onPath = OnPathAlone(node);
        using var versions = ProgramRunsWith(node, "24.19.0");

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        Assert.Equal("JavaScript's logic checks read none of colours.ts: the Node.js on PATH - Node.js 24.19.0 - could not take its types out, and says of " +
                     "line 2 \"TypeScript enum is not supported in strip-only mode\".", scan.NotRead);
        Assert.Equal(TypeScriptsOwnChecks, scan.ChecksRun);
        Assert.Empty(scan.Findings);
    }

    /// <summary>
    /// A Node.js that gives no answer it can be read by is said to have given back none of the lines; and once it has given none,
    /// it is not started again for the rest of the file - the component's second script here - which it would give none to either.
    /// </summary>
    [Fact]
    public void ANodeThatGivesNoAnswerIsSaidToAndIsNotStartedAgainForTheRestOfTheFile()
    {
        var file = Written("Marks.vue", "<script lang=\"ts\">\nexport default { name: \"Marks\" };\n</script>\n\n<script setup lang=\"ts\">\n" +
                                        "const marks: number[] = [70, 80];\n</script>\n");
        var node = ProgramCalled("node-24.19", "node.cmd", NodeThatAnswersNothingReadable);
        using var onPath = OnPathAlone(node);
        using var versions = ProgramRunsWith(node, "24.19.0");

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        const string NoAnswer = "the Node.js on PATH - Node.js 24.19.0 - did not give back its lines with the types taken out.";
        Assert.Equal($"JavaScript's logic checks read none of the script on line 1 of Marks.vue: {NoAnswer} " +
                     $"JavaScript's logic checks read none of the script on line 5 of Marks.vue: {NoAnswer}", scan.NotRead);
        Assert.Single(File.ReadAllLines(Path.Combine(Path.GetDirectoryName(node)!, "started.txt")));
    }

    /// <summary>What the real Node.js here says of an enum is what JavaScript's checks are said to have read none of the file for.</summary>
    [Fact]
    public void TheRealNodeSaysWhatStopsItTakingTheTypesOut()
    {
        if (RealNodeThatStripsTypes() is null) return;
        var file = Written("grades.ts", "let total: number = 0;\nenum Grade { Pass, Fail }\n");

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);
        output.WriteLine(scan.NotRead ?? "(nothing said)");

        Assert.StartsWith("JavaScript's logic checks read none of grades.ts: the Node.js on PATH - ", scan.NotRead, StringComparison.Ordinal);
        Assert.Contains(" could not take its types out, and says ", scan.NotRead, StringComparison.Ordinal);
        Assert.Contains("enum", scan.NotRead, StringComparison.Ordinal);
        Assert.Equal(TypeScriptsOwnChecks, scan.ChecksRun);
    }

    /// <summary>
    /// A .tsx file whose JSX is read, with no Node.js to take the types out of the JavaScript it is written as: neither
    /// JavaScript's checks nor React's - which read that JavaScript too - read any of it, and neither is counted as reading it.
    /// </summary>
    [Fact]
    public void ATsxFileIsReadByNeitherJavaScriptsChecksNorReactsWhenNoNodeCanTakeItsTypesOut()
    {
        var file = Written("Names.tsx", ComponentWithOffByOne);
        using var nothingOnPath = WithNothingOnPath();

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        Assert.Equal($"JavaScript's logic checks and React's read none of Names.tsx: {NoNodeFound}", scan.NotRead);
        Assert.Equal(LogicPatterns.All.Where(check => check.Extensions.Contains(".tsx") && !ReactLogicPatterns.All.Contains(check)).Select(check => check.Id).Distinct().Count(),
                     scan.ChecksRun);
        Assert.DoesNotContain(scan.Findings, finding => finding.PatternId == "logic-off-by-one-length");
    }

    /// <summary>A .tsx file's types are taken out by the Node.js on PATH, as no Node.js runs it: JavaScript's checks find the loop.</summary>
    [Fact]
    public void ATsxFilesTypesAreTakenOutByTheNodeOnPath()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        var file = Written("Names.tsx", ComponentWithOffByOne);
        using var onPath = OnPathAlone(ProgramCalled("node-on-path", "node.cmd", NodeThatHandsEverythingTo(realNode)));

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        Assert.Null(scan.NotRead);
        Assert.Equal(3, Assert.Single(scan.Findings, finding => finding.PatternId == "logic-off-by-one-length").Line);
    }

    /// <summary>A Vue component's script in TypeScript, with no Node.js to take its types out: JavaScript's checks read none of it, and it is said.</summary>
    [Fact]
    public void AVueComponentsTypeScriptIsReadByNoneOfJavaScriptsChecksWhenNoNodeCanTakeItsTypesOut()
    {
        var file = Written("Marks.vue", VueComponentWithOffByOne());
        using var nothingOnPath = WithNothingOnPath();

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        Assert.Equal($"JavaScript's logic checks read none of the script on line 5 of Marks.vue: {NoNodeFound}", scan.NotRead);
        Assert.Equal(LogicPatterns.All.Where(check => check.Extensions.Contains(".vue") || VueLogicPatterns.TemplateChecks.Contains(check.Id))
                         .Select(check => check.Id).Distinct().Count(),
                     scan.ChecksRun);
        Assert.DoesNotContain(scan.Findings, finding => finding.PatternId == "logic-off-by-one-length");
    }

    /// <summary>A Vue component's script in TypeScript has its types taken out by the Node.js on PATH: JavaScript's checks find the loop.</summary>
    [Fact]
    public void AVueComponentsTypeScriptHasItsTypesTakenOutByTheNodeOnPath()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        var file = Written("Marks.vue", VueComponentWithOffByOne());
        using var onPath = OnPathAlone(ProgramCalled("node-on-path", "node.cmd", NodeThatHandsEverythingTo(realNode)));

        var scan = LogicPatterns.ScanCounted(SourceFile.Read(file)!);

        Assert.Null(scan.NotRead);
        Assert.Equal(8, Assert.Single(scan.Findings, finding => finding.PatternId == "logic-off-by-one-length").Line);
    }

    /// <summary>
    /// Code nested 2,000 blocks deep: Node's own type stripper fails on it - "memory access out of bounds", in Node.js 22.24 and
    /// 24.19 - and then on every file after it, for as long as that Node.js runs. Its first line makes it the test's own.
    /// </summary>
    private static string NestedTwoThousandDeep() => $"// {Guid.NewGuid():N}\n" + string.Concat(Enumerable.Repeat("{\n", 2_000));

    /// <summary>
    /// A Node.js that strips types - the real one here - which writes a line to started.txt beside itself each time it is started
    /// to take types out.
    /// </summary>
    private static string NodeThatSaysWhenItStartsAndHandsEverythingTo(string realNode) => $"""
        @echo off
        if "%~1"=="-p" (
          echo strip
          exit /b 0
        )
        if "%~1"=="--no-warnings" echo started>> "%~dp0started.txt"
        "{realNode}" %*
        """;

    /// <summary>
    /// A file Node's type stripper fails on leaves the files after it read: the Node.js it failed in is asked nothing more, and
    /// the next file goes to a Node.js started afresh - where the Node.js it failed in would have refused it, as it refused every
    /// file after the nested one while it ran on.
    /// </summary>
    [Fact]
    public void AFileNodesTypeStripperFailsOnLeavesTheFilesAfterItRead()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        using var onPath = OnPathAlone(ProgramCalled("node-on-path", "node.cmd", NodeThatHandsEverythingTo(realNode)));

        var nested = TypeScriptCheck.TakeTypesOut(NestedTwoThousandDeep().Split('\n'));
        var next = TypeScriptCheck.TakeTypesOut(["let total: number = 0;", $"// {Guid.NewGuid():N}", ""]);
        output.WriteLine($"nested: {nested.WhyNot ?? "(stripped)"}");
        output.WriteLine($"next: {next.WhyNot ?? "(stripped)"}");

        Assert.Null(nested.Lines);
        Assert.Null(next.WhyNot);
        Assert.Equal("let total         = 0;", Assert.IsAssignableFrom<IReadOnlyList<string>>(next.Lines)[0]);
    }

    /// <summary>
    /// JavaScript's checks still read a TypeScript file after one Node's type stripper failed on, and find its mistake; and the
    /// file it failed on is said to be read by none of them - in Node's words, failing again in a Node.js started afresh.
    /// </summary>
    [Fact]
    public void JavaScriptsChecksFindTheMistakeInAFileAfterOneNodesTypeStripperFailedOn()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        var nested = Written("nested.ts", NestedTwoThousandDeep());
        var names = Written("names.ts", OffByOne);
        using var onPath = OnPathAlone(ProgramCalled("node-on-path", "node.cmd", NodeThatHandsEverythingTo(realNode)));

        var nestedScan = LogicPatterns.ScanCounted(SourceFile.Read(nested)!);
        var namesScan = LogicPatterns.ScanCounted(SourceFile.Read(names)!);
        output.WriteLine(nestedScan.NotRead ?? "(nothing said of nested.ts)");
        output.WriteLine(namesScan.NotRead ?? "(nothing said of names.ts)");

        Assert.StartsWith("JavaScript's logic checks read none of nested.ts: the Node.js on PATH - ", nestedScan.NotRead, StringComparison.Ordinal);
        Assert.Contains(" - failed while taking its types out, and again when started afresh, saying \"", nestedScan.NotRead, StringComparison.Ordinal);
        Assert.Equal(TypeScriptsOwnChecks, nestedScan.ChecksRun);
        Assert.Null(namesScan.NotRead);
        Assert.Equal(2, Assert.Single(namesScan.Findings, finding => finding.PatternId == "logic-off-by-one-length").Line);
    }

    /// <summary>
    /// A file Node.js refuses - an enum, which it does not strip - is its refusal, not its stripper failing: the same Node.js
    /// takes the types out of the next file, started once for both.
    /// </summary>
    [Fact]
    public void ANodeThatRefusesAFileIsNotStartedAgainForTheNext()
    {
        if (RealNodeThatStripsTypes() is not { } realNode) return;
        var node = ProgramCalled("node-on-path", "node.cmd", NodeThatSaysWhenItStartsAndHandsEverythingTo(realNode));
        using var onPath = OnPathAlone(node);

        var refused = TypeScriptCheck.TakeTypesOut(["let total: number = 0;", "enum Grade { Pass, Fail }", $"// {Guid.NewGuid():N}", ""]);
        var next = TypeScriptCheck.TakeTypesOut(["let total: number = 0;", $"// {Guid.NewGuid():N}", ""]);
        output.WriteLine($"refused: {refused.WhyNot ?? "(stripped)"}");

        Assert.Contains(" could not take its types out, and says of line 2 \"", refused.WhyNot, StringComparison.Ordinal);
        Assert.NotNull(next.Lines);
        Assert.Single(File.ReadAllLines(Path.Combine(Path.GetDirectoryName(node)!, "started.txt")));
    }

    /// <summary>
    /// A Node.js that strips types, and answers every file it is given as Node's stripper answers once it has failed - in "memory
    /// access out of bounds" - writing, each time it is started, a line to started.txt beside itself.
    /// </summary>
    private const string NodeWhoseStripperHasFailed = """
        @echo off
        if "%~1"=="-p" (
          echo strip
          exit /b 0
        )
        echo started>> "%~dp0started.txt"
        :next
        set "asked="
        set /p asked=
        if not defined asked exit /b 0
        echo {"failed":"memory access out of bounds"}
        goto next
        """;

    /// <summary>
    /// A Node.js whose stripper fails on a file is ended, and the file asked once more of a Node.js started afresh; that one failing
    /// too is said in Node's own words. The next file is asked of a Node.js started afresh, not of the one that failed: two starts
    /// for each file, whatever Node.js it is and whatever file made its stripper fail.
    /// </summary>
    [Fact]
    public void ANodeWhoseStripperFailedIsStartedAfreshForTheFileAndForTheNext()
    {
        var node = ProgramCalled("node-24.19", "node.cmd", NodeWhoseStripperHasFailed);
        using var onPath = OnPathAlone(node);
        using var versions = ProgramRunsWith(node, "24.19.0");

        var first = TypeScriptCheck.TakeTypesOut(["let total: number = 0;", $"// {Guid.NewGuid():N}", ""]);
        var next = TypeScriptCheck.TakeTypesOut(["let count: number = 1;", $"// {Guid.NewGuid():N}", ""]);

        Assert.Null(first.Lines);
        Assert.Equal("the Node.js on PATH - Node.js 24.19.0 - failed while taking its types out, and again when started afresh, saying " +
                     "\"memory access out of bounds\"", first.WhyNot);
        Assert.Null(next.Lines);
        Assert.Equal(4, File.ReadAllLines(Path.Combine(Path.GetDirectoryName(node)!, "started.txt")).Length);
    }
}
