using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Logic;
using FixFinder.Core.Sources;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// A quick check of a TypeScript program whose Node.js does not run TypeScript itself - 22.12, say, whose
/// process.features.typescript is false - which is never run, as Axiom never downloads tsx to run it: a quick check runs
/// nothing, so it reads the code all the same - TypeScript's own checks find what they find, JavaScript's are said to have
/// read none of it and why, and the report says the program was not run, and why - while a check that runs it is refused,
/// as it always was. The Node.js is a stand-in - a .cmd that answers false when asked what its process.features.typescript
/// is - found as the program's Node.js and as the only program on a PATH of the test's own, as a test cannot install an
/// older Node.js.
/// </summary>
public class QuickCheckWithoutANodeThatRunsTypeScriptTests(ITestOutputHelper output) : IDisposable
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

    /// <summary>A loop one past the end of the list, written with its types.</summary>
    private const string OffByOne = "const names: string[] = [\"Ada\", \"Bob\"];\nfor (let i: number = 0; i <= names.length; i++) {\n  console.log(names[i]);\n}\n";

    /// <summary>
    /// An Angular component whose decorator names a template that is not there, on line 5: Angular's check finds it in the
    /// TypeScript as it was written, with no Node.js to take the types out.
    /// </summary>
    private const string ComponentWithoutItsTemplate =
        "import { Component } from '@angular/core';\n\n@Component({\n  selector: 'app-list',\n  templateUrl: './list.component.html',\n})\n" +
        "export class ListComponent {\n  tasks: string[] = [];\n}\n";

    private const string NewerNodeAdvice = "\n\nA newer Node.js runs TypeScript itself.";

    private const string NotRunSummary = "Not compiled or run - it could not be run here, so it was read as it was saved";

    private static string NotRunSaid(string whatStopsIt) =>
        $"Building and running it: {whatStopsIt} So it was not built or run: it was read as it was saved, and a mistake only building or running it shows was not looked for.";

    /// <summary>The stand-in for a Node.js that does not strip types, in a folder of its own.</summary>
    private string OldNode => Path.Combine(_temp.Path, "node-22.12", "node.cmd");

    /// <summary>What stops the file given being run: the first paragraph of the problem a check that runs it is refused with.</summary>
    private string OldNodeDoesNotRun(string name) =>
        $"{name} is TypeScript, which Axiom runs with Node.js itself, and the Node.js that would run it - {OldNode} - does not run TypeScript: " +
        "its process.features.typescript says it cannot strip types. Axiom never downloads a package such as tsx to run it.";

    /// <summary>How many logic checks are TypeScript's own - Angular's of a component's decorator - which read a TypeScript file as it was written.</summary>
    private static int TypeScriptsOwnChecks =>
        LogicPatterns.All.Where(check => check.Extensions.Contains(".ts") && !check.Extensions.Contains(".js")).Select(check => check.Id).Distinct().Count();

    private string Written(string relative, string code)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, code);
        return path;
    }

    /// <summary>
    /// The program runs with the stand-in, of version 22.12.0 - the Node.js a terminal runs, and no other here - which is the
    /// only program on PATH, until disposed.
    /// </summary>
    private IDisposable WithAnOldNode()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OldNode)!);
        File.WriteAllText(OldNode, NodeThatCannotStripTypes.ReplaceLineEndings("\r\n"));
        var node = OldNode;

        return new AllUndone(
            TargetFactory.LookingOnPath(Path.GetDirectoryName(node)!),
            Nodes.LookingIn(new Nodes.Places([], null, name => name == "node" ? node : null, _ => "22.12.0")));
    }

    /// <summary>Several places looked in for a test, each put back as it was, the last first.</summary>
    private sealed class AllUndone(params IDisposable[] lookingIn) : IDisposable
    {
        public void Dispose()
        {
            foreach (var looking in lookingIn.Reverse()) looking.Dispose();
        }
    }

    private async Task<CheckReport> ReadAsync(LaunchPlan plan)
    {
        using var http = new FixFinderHttpClient();
        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.TypeScript }.CheckCodeAsync(plan);

        foreach (var finding in report.Findings) output.WriteLine($"finding: {finding.RuleId} at line {finding.Line}");
        foreach (var note in report.Notes) output.WriteLine($"note: {note}");
        foreach (var looked in report.Coverage.LookedFor) output.WriteLine($"looked for: {looked}");
        foreach (var notLooked in report.Coverage.NotLookedFor) output.WriteLine($"not looked for: {notLooked}");
        return report;
    }

    [Theory]
    [InlineData("names.ts")]
    [InlineData("names.mts")]
    [InlineData("names.cts")]
    public void TypeScriptWhoseNodeDoesNotRunItCannotBeRunButItsCodeCanBeRead(string name)
    {
        var file = Written(name, OffByOne);
        using var oldNode = WithAnOldNode();

        var plan = TargetFactory.FromFile(file);

        Assert.False(plan.Ok);
        Assert.Equal(OldNodeDoesNotRun(name) + NewerNodeAdvice, plan.Problem);
        Assert.False(plan.ReadsWithoutRunning);

        var reading = plan.ReadWithoutRunning;
        Assert.NotNull(reading);
        Assert.Same(reading, plan.ForReadingTheCode);
        Assert.True(reading.Ok);
        Assert.True(reading.ReadsWithoutRunning);
        Assert.False(reading.OnlyRead);
        Assert.Equal(file, reading.ChosenFile);
        Assert.Equal(file, reading.Spec!.ExecutablePath);
        Assert.Equal(plan.Problem, reading.NotRunBecause);
        Assert.Equal($"Reading {name} as it was saved, without building or running it.", reading.Explanation);
    }

    /// <summary>A check that runs the program is refused with why, given either plan - the one that only reads the code too.</summary>
    [Fact]
    public async Task AFullCheckIsRefusedWithWhyItCannotBeRun()
    {
        var file = Written("names.ts", OffByOne);
        using var oldNode = WithAnOldNode();
        var plan = TargetFactory.FromFile(file);
        var reading = plan.ReadWithoutRunning;
        Assert.NotNull(reading);

        using var http = new FixFinderHttpClient();
        foreach (var given in new[] { plan, reading })
        {
            var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.TypeScript }.CheckAsync(given);

            Assert.Empty(report.Findings);
            Assert.Equal(new[] { plan.Problem! }, report.Notes);
            Assert.Equal(("Not checked", "Not checked"), (report.SyntaxSummary, report.LogicSummary));
            Assert.Null(report.Run);
        }
    }

    /// <summary>
    /// The quick check reads the code: Angular's check finds the template the component's decorator names that is not there,
    /// JavaScript's checks are said to have read none of it, as the Node.js the program runs with does not take its types out,
    /// and the report says the component was not run, and why.
    /// </summary>
    [Fact]
    public async Task AQuickCheckReadsTheCodeAndSaysWhyItWasNotRun()
    {
        var file = Written(Path.Combine("app", "list.component.ts"), ComponentWithoutItsTemplate);
        using var oldNode = WithAnOldNode();
        var plan = TargetFactory.FromFile(file);

        var report = await ReadAsync(plan);

        Assert.Equal(5, Assert.Single(report.Findings, finding => finding.RuleId == "angular-file-not-there").Line);

        Assert.Equal(plan.Problem, report.Notes[0]);
        Assert.Equal(NotRunSaid(OldNodeDoesNotRun("list.component.ts")), report.Coverage.NotLookedFor[0]);
        Assert.DoesNotContain(report.Coverage.NotLookedFor, said => said.StartsWith("Building and running it: it was read as it was saved", StringComparison.Ordinal));
        Assert.Contains("JavaScript's logic checks read none of list.component.ts: they read TypeScript once Node.js has taken its types out, and the " +
                        "Node.js the program runs with - Node.js 22.12.0 (on PATH) - does not strip TypeScript's types, as its process.features.typescript says.",
                        report.Coverage.NotLookedFor);
        Assert.Contains(Coverage.LogicChecksSaid("TypeScript", TypeScriptsOwnChecks, ["list.component.ts"], 1, 0), report.Coverage.LookedFor);
        Assert.Equal(NotRunSummary, report.SyntaxSummary);
        Assert.Null(report.Run);
    }

    /// <summary>From the command line: quick reads the component and prints what it found; standard is refused with why, as before.</summary>
    [Fact]
    public async Task TheCommandLineReadsItAtQuickAndRefusesItAtStandard()
    {
        var file = Written(Path.Combine("app", "list.component.ts"), ComponentWithoutItsTemplate);
        using var oldNode = WithAnOldNode();

        var quickFindings = new StringWriter();
        var quickErrors = new StringWriter();
        var quickExit = await CommandLine.RunAsync([file, "--depth", "quick"], quickFindings, quickErrors);
        output.WriteLine(quickErrors.ToString());

        Assert.Equal(CommandLine.FoundErrors, quickExit);
        var quickLines = quickErrors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        Assert.Contains($"not looked for: {NotRunSaid(OldNodeDoesNotRun("list.component.ts"))}", quickLines);
        Assert.Contains($"syntax: {NotRunSummary}", quickLines);
        Assert.Contains(quickFindings.ToString().Split('\n'), line => line.StartsWith($"{file}(5): error ", StringComparison.Ordinal) &&
                                                                       line.TrimEnd('\r').EndsWith("[angular-file-not-there]", StringComparison.Ordinal));

        var standardFindings = new StringWriter();
        var standardErrors = new StringWriter();
        var standardExit = await CommandLine.RunAsync([file, "--depth", "standard", "--restore", "never"], standardFindings, standardErrors);

        Assert.Equal(CommandLine.CouldNotCheck, standardExit);
        Assert.StartsWith($"axiom: {OldNodeDoesNotRun("list.component.ts")}", standardErrors.ToString(), StringComparison.Ordinal);
        Assert.Empty(standardFindings.ToString());
    }
}
