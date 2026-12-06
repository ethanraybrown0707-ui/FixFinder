using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// How many times each function of a Python program starts in a run of a copy of it - the V7 plan's runtime importance, the
/// part of a function's criticality a deep check measures - each count checked against what the program does.
/// </summary>
public class CallCountsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Helper = """
        def twice(value):
            return value * 2
        """;

    /// <summary>
    /// plain is called 3 times; factorial(5) starts 5 times, once for each of 5 down to 1; numbers, a generator, starts once
    /// though it gives 4 values; cached, under lru_cache, starts once though it is called twice, as the second call is
    /// answered from the cache; twice, in the other file, once; __init__ once and add twice; never not at all. The program
    /// also adds a line to written.txt in the folder it runs in.
    /// </summary>
    private const string Main = """
        import functools
        from helper import twice


        def plain(x):
            return x + 1


        def factorial(n):
            return 1 if n <= 1 else n * factorial(n - 1)


        def numbers(count):
            for each in range(count):
                yield each


        @functools.lru_cache(maxsize=None)
        def cached(n):
            return n


        class Marks:
            def __init__(self):
                self.items = []

            def add(self, mark):
                self.items.append(mark)


        def never():
            return 0


        for value in range(3):
            plain(value)
        print(factorial(5), list(numbers(4)), cached(1), cached(1), twice(2))
        marks = Marks()
        marks.add(1)
        marks.add(2)
        with open("written.txt", "a") as written:
            written.write("ran\n")
        """;

    private string Written(string name, string code)
    {
        var path = Path.Combine(_temp.Path, name);
        File.WriteAllText(path, code.ReplaceLineEndings("\n"));
        return path;
    }

    [Fact]
    public async Task EachFunctionIsGivenTheTimesItStarted()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var main = Written("main.py", Main);
        var helper = Written("helper.py", Helper);
        var started = await CallCounts.CountAsync(TargetFactory.FromFile(main), CancellationToken.None);

        Assert.NotNull(started);
        var program = await PythonFrontend.ReadAsync([main, helper], python);
        var counted = CountedRun.Of(program, started);
        int TimesStarted(string name) => counted.CallsOf(program.AllFunctions.Single(function => function.Name == name));

        Assert.Equal(3, TimesStarted("plain"));
        Assert.Equal(5, TimesStarted("factorial"));
        Assert.Equal(1, TimesStarted("numbers"));
        Assert.Equal(1, TimesStarted("cached"));
        Assert.Equal(1, TimesStarted("twice"));
        Assert.Equal(1, TimesStarted("__init__"));
        Assert.Equal(2, TimesStarted("add"));
        Assert.Equal(0, TimesStarted("never"));
    }

    [Fact]
    public async Task TheRunCountedIsOfACopySoThePersonsFolderIsNotWrittenTo()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var main = Written("main.py", Main);
        Written("helper.py", Helper);

        Assert.NotNull(await CallCounts.CountAsync(TargetFactory.FromFile(main), CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(_temp.Path, "written.txt")));
    }

    [Fact]
    public async Task WhatIsTypedAndTheArgumentsAreGivenToTheRunCountedToo()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        // 4 typed and 2 arguments: tick starts 6 times.
        var path = Written("ticks.py", "import sys\n\n\ndef tick():\n    return 1\n\n\nfor _ in range(int(input()) + len(sys.argv[1:])):\n    tick()\n");
        var launch = TargetFactory.FromFile(path);
        launch = launch with { Spec = launch.Spec!.WithInput("4").WithArguments("first second") };

        var started = await CallCounts.CountAsync(launch, CancellationToken.None);

        Assert.NotNull(started);
        var program = await PythonFrontend.ReadAsync([path], python);
        Assert.Equal(6, CountedRun.Of(program, started).CallsOf(program.AllFunctions.Single(function => function.Name == "tick")));
    }

    [Fact]
    public async Task ARunThatDoesNotFinishIsNotCounted()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var path = Written("spin.py", "def spin():\n    while True:\n        pass\n\n\nspin()\n");
        var launch = TargetFactory.FromFile(path);
        launch = launch with { Spec = launch.Spec!.WithTimeout(TimeSpan.FromSeconds(3)) };

        Assert.Null(await CallCounts.CountAsync(launch, CancellationToken.None));
    }

    /// <summary>mark is called once for each of 12 values: 12 times, 4 of 10; report once, 2 of 10.</summary>
    private const string Report = """
        def mark(value):
            return value * 2


        def report(values):
            return [mark(value) for value in values]


        print(report(list(range(12))))
        """;

    [Fact]
    public async Task ADeepCheckScoresHowMuchEachFunctionRuns()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var errors = new StringWriter();
        await CommandLine.RunAsync([Written("report.py", Report), "--depth", "deep"], new StringWriter(), errors);
        var lines = errors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.Contains(lines, line => line.StartsWith("critical: `mark` on line 1: ", StringComparison.Ordinal) &&
                                       line.EndsWith(", started 12 times in the run counted (4 of 10)", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("critical: `report` on line 5: ", StringComparison.Ordinal) &&
                                       line.EndsWith(", started 1 time in the run counted (2 of 10)", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("critical: Each score is the points its parts scored out of the 95 that could be measured", StringComparison.Ordinal) &&
                                       line.EndsWith("; how much it runs is the times it started in a run of a copy of the program with each function's calls counted.",
                                           StringComparison.Ordinal));
    }

    [Fact]
    public async Task AStandardCheckSaysHowMuchEachFunctionRunsWasNotMeasured()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var errors = new StringWriter();
        await CommandLine.RunAsync([Written("report.py", Report)], new StringWriter(), errors);
        var lines = errors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.DoesNotContain(lines, line => line.Contains("in the run counted", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("critical: Each score is the points its parts scored out of the 85 that could be measured", StringComparison.Ordinal) &&
                                       line.EndsWith("; how much it runs is not measured, as only a deep check of a Python program runs a copy of it to count each function's calls.",
                                           StringComparison.Ordinal));
    }
}
