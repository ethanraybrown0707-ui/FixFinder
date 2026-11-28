using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// Which of a program's own functions call which, from the calls its code makes plainly, in each language's own reading
/// of it: what calls a function, nearest first, out to the code at the top of the file; a function calling itself and a
/// call that names no one function are left out; a finding in a function says what calls it; and the functions the rest
/// relies on most are listed, most first.
/// </summary>
public class CallGraphTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The program read by its own language's reader; null when this computer has no Python to read it with.</summary>
    private async Task<(IrProgram Program, string Path)?> ReadAsync(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));

        IrProgram? program = Path.GetExtension(fileName) switch
        {
            ".py" => PythonFrontend.FindInterpreter() is { } python ? await PythonFrontend.ReadAsync([path], python) : null,
            ".js" => await JavaScriptFrontend.ReadAsync([path]),
            _ => await CSharpFrontend.ReadAsync([path]),
        };
        return program is null ? null : (program, path);
    }

    private static IrFunction Named(IrProgram program, string fullName) => program.AllFunctions.Single(function => function.FullName == fullName);

    [Fact]
    public async Task WhatCallsAHelperIsSaidNearestFirstOutToTheTopOfTheFile()
    {
        var read = await ReadAsync("marks.js", """
            function average(marks) {
                return marks.reduce((a, b) => a + b, 0) / marks.length;
            }

            function report(marks) {
                console.log(average(marks));
            }

            function main() {
                report([]);
                report([70, 80]);
            }

            main();
            """);
        var (program, path) = read!.Value;
        var graph = CallGraph.Of(program);

        var callers = graph.CallersOf(Named(program, "average"));

        Assert.Equal([("report", 6, null), ("main", 10, "report"), (IrFunction.ModuleBody, 14, "main")],
                     callers.Select(caller => (caller.Caller.Name, caller.At.Line, caller.Through?.Name)));
        Assert.Equal(["`report`, on line 6", "`main`, on line 10, through `report`", "the code at the top of marks.js, on line 14, through `main`"],
                     graph.CallersSaid(program, path, 2));
    }

    /// <summary>A method called on this is called by the method that calls it, named with its class.</summary>
    [Fact]
    public async Task AMethodCalledOnThisIsNamedWithItsClass()
    {
        var read = await ReadAsync("Marks.cs", """
            using System;
            using System.Linq;

            class Marks
            {
                private readonly int[] _all = [];

                private double Mean() => _all.Sum() / (double)_all.Length;

                public void Report() => Console.WriteLine(this.Mean());

                static void Main() => new Marks().Report();
            }
            """);
        var (program, path) = read!.Value;

        Assert.Equal(["`Marks.Report`, on line 10"], CallGraph.Of(program).CallersSaid(program, path, 8));
    }

    /// <summary>A function that calls itself reaches nothing beyond it, so it is not among its own callers; nor is a call through a value.</summary>
    [Fact]
    public async Task CallingItselfAndCallingAValueAreNotInTheGraph()
    {
        var read = await ReadAsync("count.js", """
            function factorial(n) {
                return n <= 1 ? 1 : n * factorial(n - 1);
            }

            function twice(step, value) {
                return step(step(value));
            }

            console.log(twice(factorial, 3));
            """);
        var (program, _) = read!.Value;
        var graph = CallGraph.Of(program);

        Assert.Empty(graph.CallersOf(Named(program, "factorial")));
        Assert.Equal([IrFunction.ModuleBody], graph.CallersOf(Named(program, "twice")).Select(caller => caller.Caller.Name));
    }

    [Fact]
    public async Task ALineAtTheTopOfTheFileOrInAFunctionNothingCallsHasNoCallers()
    {
        var read = await ReadAsync("alone.js", """
            function unused(marks) {
                return marks.length;
            }

            console.log("done");
            """);
        var (program, path) = read!.Value;
        var graph = CallGraph.Of(program);

        Assert.Empty(graph.CallersSaid(program, path, 2));
        Assert.Empty(graph.CallersSaid(program, path, 5));
        Assert.Equal("unused", CallGraph.FunctionAt(program, path, 2)!.Name);
        Assert.Equal(IrFunction.ModuleBody, CallGraph.FunctionAt(program, path, 5)!.Name);
    }

    /// <summary>Past six callers, the rest are counted.</summary>
    [Fact]
    public async Task PastSixCallersTheRestAreCounted()
    {
        var callers = string.Join("\n", Enumerable.Range(1, 8).Select(number => $"function caller{number}() {{ return shared(); }}"));
        var read = await ReadAsync("many.js", $"function shared() {{\n    return 1;\n}}\n{callers}\n");
        var (program, path) = read!.Value;

        var said = CallGraph.Of(program).CallersSaid(program, path, 2);

        Assert.Equal(CallGraph.MostCallersSaid + 1, said.Count);
        Assert.Equal("`caller1`, on line 4", said[0]);
        Assert.Equal("and 2 more", said[^1]);
    }

    /// <summary>
    /// The functions the rest relies on most come first by how much of the program reaches them, and one called from one
    /// place by one caller is not listed.
    /// </summary>
    [Fact]
    public async Task TheFunctionsTheRestReliesOnMostAreListedMostFirst()
    {
        var read = await ReadAsync("marks.js", """
            function average(marks) {
                return marks.reduce((a, b) => a + b, 0) / marks.length;
            }

            function report(marks) {
                console.log(average(marks));
            }

            function main() {
                report([]);
                report([70, 80]);
            }

            main();
            """);
        var (program, path) = read!.Value;

        Assert.Equal(["`average` on line 1: called from 1 place, by `report`, and through it by 2 more",
                      "`report` on line 5: called from 2 places, by `main`, and through it by 1 more"],
                     CallGraph.Of(program).MostReliedOn(program, path));
    }

    [Fact]
    public async Task ManyCallersAreNamedUpToThreeAndCounted()
    {
        var callers = string.Join("\n", Enumerable.Range(1, 5).Select(number => $"function caller{number}() {{ return shared(); }}"));
        var read = await ReadAsync("many.js", $"function shared() {{\n    return 1;\n}}\n{callers}\n");
        var (program, path) = read!.Value;

        Assert.Equal(["`shared` on line 1: called from 5 places, by `caller1`, `caller2`, `caller3` and 2 more"],
                     CallGraph.Of(program).MostReliedOn(program, path));
    }

    /// <summary>A finding the check makes in a function is given what calls it, in the report and on the saved page.</summary>
    [Fact]
    public async Task AFindingInAFunctionSaysWhatCallsIt()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var path = Path.Combine(_temp.Path, "average.py");
        await File.WriteAllTextAsync(path, "def average(values):\n    count = 0\n    for value in values:\n        count += 1\n    return sum(values) / count\n\n\n" +
                                           "def report(values):\n    print(average(values))\n\n\nreport([])\n");
        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);

        var report = await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path)! }.CheckCodeAsync(launch);

        var divided = Assert.Single(report.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(["`report`, on line 9", "the code at the top of average.py, on line 12, through `report`"], divided.CalledBy);

        var page = new ReportPage
        {
            Program = "average.py", Language = "Python", CheckedAt = DateTimeOffset.Now, SyntaxSummary = report.SyntaxSummary, LogicSummary = report.LogicSummary,
            Findings = [divided],
        }.ToHtml();
        Assert.Contains("<h4>What calls it</h4>\n<ul>\n<li><code>report</code>, on line 9</li>\n", page, StringComparison.Ordinal);

        Assert.Equal(["`average` on line 1: called from 1 place, by `report`, and through it by 1 more"], report.ReliedOn);
        var reliedPage = new ReportPage
        {
            Program = "average.py", Language = "Python", CheckedAt = DateTimeOffset.Now, SyntaxSummary = report.SyntaxSummary, LogicSummary = report.LogicSummary,
            Findings = [], ReliedOn = report.ReliedOn,
        }.ToHtml();
        Assert.Contains("<h2>What the rest relies on most</h2>", reliedPage, StringComparison.Ordinal);
        Assert.Contains("<li><code>average</code> on line 1: called from 1 place, by <code>report</code>, and through it by 1 more</li>", reliedPage, StringComparison.Ordinal);
    }
}
