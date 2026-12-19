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

    /// <summary>
    /// A call written inside a list comprehension is one the function it is in makes: mark, called only from report's
    /// comprehension - twelve times when the program runs - was found called from nowhere, as the reader kept only the
    /// list the comprehension goes through.
    /// </summary>
    [Fact]
    public async Task ACallInsideAComprehensionIsMadeByTheFunctionItIsWrittenIn()
    {
        var read = await ReadAsync("report.py", """
            def mark(value):
                return value * 2

            def report(values):
                return [mark(value) for value in values]

            print(report(list(range(12))))
            """);
        if (read is null) return;
        var (program, path) = read.Value;
        var graph = CallGraph.Of(program);

        var call = Assert.Single(graph.CallsInto(Named(program, "mark")));
        Assert.Equal(("report", 5), (call.Caller.Name, call.At.Line));
        Assert.Equal([("report", 5, null), (IrFunction.ModuleBody, 7, "report")],
                     graph.CallersOf(Named(program, "mark")).Select(caller => (caller.Caller.Name, caller.At.Line, caller.Through?.Name)));
        Assert.Equal(["`report`, on line 5", "the code at the top of report.py, on line 7, through `report`"], graph.CallersSaid(program, path, 2));
        Assert.Equal(["`mark` on line 1: called from 1 place, by `report`, and through it by 1 more"], graph.MostReliedOn(program, path));
    }

    /// <summary>
    /// Every kind of comprehension and each of its parts makes its calls: a generator's element, a dictionary
    /// comprehension's value and its condition, a comprehension inside another's element and its list, a later for's list,
    /// and a comprehension inside the list another goes through - in the order they are written.
    /// </summary>
    [Fact]
    public async Task EveryKindOfComprehensionAndEachOfItsPartsMakesItsCalls()
    {
        var read = await ReadAsync("comprehensions.py", """
            def mark(value):
                return value * 2

            def keep(value):
                return value > 3

            def cells(value):
                return range(value)

            def total(values):
                return sum(mark(value) for value in values)

            def chosen(values):
                return {value: mark(value) for value in values if keep(value)}

            def table(values):
                return [[mark(cell) for cell in cells(value)] for value in values]

            def flat(values):
                return {cell for value in values for cell in cells(value)}

            def doubled(values):
                return [cell for cell in [mark(value) for value in values]]
            """);
        if (read is null) return;
        var (program, _) = read.Value;

        Assert.Equal([("total", "mark", 11), ("chosen", "mark", 14), ("chosen", "keep", 14), ("table", "mark", 17), ("table", "cells", 17),
                      ("flat", "cells", 20), ("doubled", "mark", 23)],
                     CallGraph.Of(program).Calls.Select(call => (call.Caller.Name, call.Callee.Name, call.At.Line)));
    }

    /// <summary>
    /// A call in a comprehension through one of its own variables runs whatever that variable holds, not the function of
    /// that name - inside a function, with two fors, and at the top of the file, where the function's own names are not asked.
    /// </summary>
    [Fact]
    public async Task ACallThroughAComprehensionsOwnVariableIsNotInTheGraph()
    {
        var read = await ReadAsync("steps.py", """
            def step(value):
                return value + 1

            def run(steps, values):
                return [step(value) for step in steps for value in values]

            print([step(1) for step in [step]])
            print(run([step], [1, 2]))
            """);
        if (read is null) return;
        var (program, _) = read.Value;
        var graph = CallGraph.Of(program);

        Assert.Empty(graph.CallsInto(Named(program, "step")));
        Assert.Equal([(IrFunction.ModuleBody, 8)], graph.CallsInto(Named(program, "run")).Select(call => (call.Caller.Name, call.At.Line)));
    }

    /// <summary>
    /// A call written inside a lambda is one the function it is written in makes: mark, called only from the key report
    /// sorts by, was found called from nowhere, as the reader kept nothing of a lambda.
    /// </summary>
    [Fact]
    public async Task ACallInsideALambdaIsMadeByTheFunctionItIsWrittenIn()
    {
        var read = await ReadAsync("sorting.py", """
            def mark(value):
                return value * 2

            def report(values):
                return sorted(values, key=lambda value: mark(value))

            print(report(list(range(12))))
            """);
        if (read is null) return;
        var (program, path) = read.Value;
        var graph = CallGraph.Of(program);

        var call = Assert.Single(graph.CallsInto(Named(program, "mark")));
        Assert.Equal(("report", 5), (call.Caller.Name, call.At.Line));
        Assert.Equal(["`mark` on line 1: called from 1 place, by `report`, and through it by 1 more"], graph.MostReliedOn(program, path));
    }

    /// <summary>
    /// A comprehension inside a lambda and a lambda inside a comprehension make their calls; one through a lambda's own
    /// parameter - named, *args or **options, or a name a comprehension around it binds - does not call the function of
    /// that name, while one through a name only the function holds still does.
    /// </summary>
    [Fact]
    public async Task LambdasAndComprehensionsInsideEachOtherMakeTheirCalls()
    {
        var read = await ReadAsync("lambdas.py", """
            def mark(value):
                return value * 2

            def step(value):
                return value + 1

            def apply(steps, values):
                return [list(map(lambda step: step(value), steps)) for value in values]

            def each(values):
                return list(map(lambda value: [mark(cell) for cell in range(value)], values))

            def later(values):
                return [lambda: step(value) for value in values]

            def collect(handler):
                return handler(lambda *step, **mark: mark(step))

            def counted(handler):
                return handler(lambda *args, **options: mark(len(args) + len(options)))

            print(apply([step], [1]), each([2]), later([3]), collect(lambda callback: callback()), counted(lambda callback: callback()))
            """);
        if (read is null) return;
        var (program, _) = read.Value;

        Assert.Equal([(IrFunction.ModuleBody, "apply", 22), (IrFunction.ModuleBody, "each", 22), (IrFunction.ModuleBody, "later", 22),
                      (IrFunction.ModuleBody, "collect", 22), (IrFunction.ModuleBody, "counted", 22),
                      ("each", "mark", 11), ("later", "step", 14), ("counted", "mark", 20)],
                     CallGraph.Of(program).Calls.Select(call => (call.Caller.Name, call.Callee.Name, call.At.Line)));
    }

    /// <summary>
    /// Python works a def's defaults out once, as the def runs, so a call in one is made by the code the def is written in,
    /// not by the function: limit_of, called only in report's default and in a method's, was found called from nowhere.
    /// A method's default is worked out as its class's body runs, a nested def's as the function around it runs, and a
    /// lambda's where the lambda is written - before its parameters are bound, so a default naming the function a
    /// parameter is also named for, scale_of=scale_of(), calls that function.
    /// </summary>
    [Fact]
    public async Task ACallInAPythonDefaultIsMadeWhereTheDefIsWritten()
    {
        var read = await ReadAsync("defaults.py", """
            def limit_of():
                return 10

            def scale_of():
                return 2

            def report(values, limit=limit_of()):
                def scaled(value, scale=scale_of()):
                    return value * scale
                return [scaled(value) for value in values[:limit]]

            class Marks:
                def top(self, count=limit_of()):
                    return count

            def sort(values):
                return sorted(values, key=lambda value, scale_of=scale_of(): value * scale_of)

            print(report([1, 2]), Marks().top(), sort([3, 1]))
            """);
        if (read is null) return;
        var (program, _) = read.Value;
        var graph = CallGraph.Of(program);

        Assert.Equal([(IrFunction.ModuleBody, 7), (IrFunction.ModuleBody, 13)], graph.CallsInto(Named(program, "limit_of")).Select(call => (call.Caller.Name, call.At.Line)));
        Assert.Equal([("report", 8), ("sort", 17)], graph.CallsInto(Named(program, "scale_of")).Select(call => (call.Caller.Name, call.At.Line)));
    }

    /// <summary>
    /// JavaScript works a default out each time the function is called, so a call in one is the function's own - an arrow
    /// function's too, as it is a function of its own. A default given to a parameter written as a pattern is each of its
    /// names' default, and is still one call.
    /// </summary>
    [Fact]
    public async Task ACallInAJavaScriptDefaultIsMadeByTheFunctionItself()
    {
        var read = await ReadAsync("defaults.js", """
            function limitOf() {
                return 10;
            }

            function settings() {
                return { size: 2, colour: "red" };
            }

            function report(marks, limit = limitOf()) {
                return marks.slice(0, limit);
            }

            function show({ size, colour } = settings()) {
                return size + colour;
            }

            const pick = (choice = limitOf()) => choice;

            console.log(report([1, 2]), show(), pick());
            """);
        if (read is null) return;
        var (program, _) = read.Value;
        var graph = CallGraph.Of(program);

        Assert.Equal([("report", 9), ("arrow at line 17", 17)], graph.CallsInto(Named(program, "limitOf")).Select(call => (call.Caller.Name, call.At.Line)));
        Assert.Equal([("show", 13)], graph.CallsInto(Named(program, "settings")).Select(call => (call.Caller.Name, call.At.Line)));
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
