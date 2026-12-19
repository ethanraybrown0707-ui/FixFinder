using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// An average recognised - a function whose name says it gives one, of a list whose items it adds up - and called with
/// lists of Axiom's own whose averages are known, in Python, JavaScript and Java: one that works is said to give the
/// average of each; one that gives back the total, or drops the average's fraction, is a certain finding saying which;
/// and a name that says another kind of mean, or code that adds nothing up, is not recognised.
/// </summary>
public class AverageTrialTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>The program's recognised algorithms called by its own language; null when this computer has not got it.</summary>
    private async Task<AlgorithmTrial.Outcome?> TriedAsync(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code);

        if (fileName.EndsWith(".py", StringComparison.Ordinal))
        {
            if (PythonFrontend.FindInterpreter() is not { } python) return null;
            var read = await PythonFrontend.ReadAsync([path], python);
            return await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(read), read, python, CancellationToken.None);
        }

        if (fileName.EndsWith(".java", StringComparison.Ordinal))
        {
            if (JavaFrontend.FindTools() is not { } jdk) return null;
            var compiled = await JavaFrontend.ReadAsync([path], jdk.Javac, jdk.Java);
            return await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(compiled), compiled, jdk.Javac, CancellationToken.None, jdk.Java);
        }

        if (TargetFactory.FindOnPath("node") is not { } node) return null;
        var program = await JavaScriptFrontend.ReadAsync([path]);
        return await AlgorithmTrial.TryAsync(AlgorithmRecognition.Of(program), program, node, CancellationToken.None);
    }

    private static IEnumerable<string> FindingsOf(AlgorithmTrial.Outcome outcome) =>
        outcome.Findings.Select(finding => $"{finding.Line} {finding.RuleId}: {finding.Title} | {finding.Found}");

    /// <summary>A Python average of sum divided by len, one that gives back the total, and one that divides with //.</summary>
    [Fact]
    public async Task APythonAverageIsCalledAndATotalOrADroppedFractionIsShown()
    {
        const string code = "def average(marks):\n    return sum(marks) / len(marks)\n\n\n" +
                            "def average_mark(marks):\n    total = 0\n    for mark in marks:\n        total += mark\n    return total\n\n\n" +
                            "def mean(marks):\n    return sum(marks) // len(marks)\n\n\nprint(average([2, 4]), average_mark([2, 4]), mean([2, 4]))\n";
        if (await TriedAsync("marks.py", code) is not { } outcome) return;

        Assert.Equal([
            "average: Called with 7 lists of Axiom's own - of one item and more, with averages with a fraction and without, below zero, and one holding the largest int - it gave the average of each.",
            "average_mark: Called with [2, 4], `average_mark` gave 6 - the items added up, not divided by how many there are - but the average of [2, 4] is 3.",
            "mean: Called with [7, 8], `mean` gave 7 - the average with its fraction dropped - but the average of [7, 8] is 7.5.",
        ], outcome.Seen.Select(seen => $"{seen.Function}: {seen.Tried ?? "not tried"}"));
        Assert.Equal([
            "7 algorithm-average-wrong: `average_mark` does not give back the average of every list | Called with [2, 4], `average_mark` gave 6 - the items added up, not divided by how many there are - but the average of [2, 4] is 3.",
            "13 algorithm-average-wrong: `mean` does not give back the average of every list | Called with [7, 8], `mean` gave 7 - the average with its fraction dropped - but the average of [7, 8] is 7.5.",
        ], FindingsOf(outcome));
        Assert.All(outcome.Findings, finding => Assert.Equal(Confidence.Certain, finding.Confidence));
    }

    [Fact]
    public async Task AJavaScriptAverageThatGivesBackTheTotalIsShownTheListItGetsWrong()
    {
        const string code = "function getAverage(scores) {\n    let total = 0;\n    for (let i = 0; i < scores.length; i++) {\n        total += scores[i];\n    }\n    return total / scores.length;\n}\n\n" +
                            "function averageScore(scores) {\n    let total = 0;\n    for (const score of scores) {\n        total = total + score;\n    }\n    return total;\n}\n\nconsole.log(getAverage([2, 4]), averageScore([2, 4]));\n";
        if (await TriedAsync("scores.js", code) is not { } outcome) return;

        Assert.Equal([
            "getAverage: Called with 7 lists of Axiom's own - of one item and more, with averages with a fraction and without, below zero, and one holding the largest int - it gave the average of each.",
            "averageScore: Called with [2, 4], `averageScore` gave 6 - the items added up, not divided by how many there are - but the average of [2, 4] is 3.",
        ], outcome.Seen.Select(seen => $"{seen.Function}: {seen.Tried ?? "not tried"}"));
        Assert.Equal([
            "11 algorithm-average-wrong: `averageScore` does not give back the average of every list | Called with [2, 4], `averageScore` gave 6 - the items added up, not divided by how many there are - but the average of [2, 4] is 3.",
        ], FindingsOf(outcome));
    }

    /// <summary>
    /// A Java double average whose int total is divided by an int, which drops the fraction; one cast first, which keeps it
    /// but whose int total wraps round below zero for the largest int and 1, as Java 25 run on its own gives it,
    /// -1.073741824E9; one whose total is a long, which is right; and one declared to give back an int, written to give the
    /// whole number, which is not called.
    /// </summary>
    [Fact]
    public async Task AJavaAverageDividingWholeNumbersIsShownItsDroppedFraction()
    {
        const string code = "public class Stats {\n" +
                            "    static double average(int[] marks) {\n        int total = 0;\n        for (int mark : marks) {\n            total += mark;\n        }\n        return total / marks.length;\n    }\n\n" +
                            "    static double mean(int[] marks) {\n        int total = 0;\n        for (int mark : marks) {\n            total += mark;\n        }\n        return (double) total / marks.length;\n    }\n\n" +
                            "    static double meanOfLongs(int[] marks) {\n        long total = 0;\n        for (int mark : marks) {\n            total += mark;\n        }\n        return (double) total / marks.length;\n    }\n\n" +
                            "    static int wholeAverage(int[] marks) {\n        int total = 0;\n        for (int mark : marks) {\n            total += mark;\n        }\n        return total / marks.length;\n    }\n\n" +
                            "    public static void main(String[] args) {\n        System.out.println(average(new int[] {7, 8}) + \" \" + mean(new int[] {7, 8}) + \" \" + wholeAverage(new int[] {7, 8}));\n    }\n}\n";
        if (await TriedAsync("Stats.java", code) is not { } outcome) return;

        Assert.Equal([
            "Stats.average: Called with [7, 8], `Stats.average` gave 7 - the average with its fraction dropped - but the average of [7, 8] is 7.5.",
            "Stats.mean: Called with [2147483647, 1], `Stats.mean` gave -1073741824 - its total went past the largest an int holds, 2147483647, and wrapped round to -2147483648 - but the average of [2147483647, 1] is 1073741824.",
            "Stats.meanOfLongs: Called with 7 lists of Axiom's own - of one item and more, with averages with a fraction and without, below zero, and one holding the largest int - it gave the average of each.",
            "Stats.wholeAverage: not tried",
        ], outcome.Seen.Select(seen => $"{seen.Function}: {seen.Tried ?? "not tried"}"));
        Assert.Equal([
            "4 algorithm-average-wrong: `Stats.average` does not give back the average of every list | Called with [7, 8], `Stats.average` gave 7 - the average with its fraction dropped - but the average of [7, 8] is 7.5.",
            "12 algorithm-average-wrong: `Stats.mean` does not give back the average of every list | Called with [2147483647, 1], `Stats.mean` gave -1073741824 - its total went past the largest an int holds, 2147483647, and wrapped round to -2147483648 - but the average of [2147483647, 1] is 1073741824.",
        ], FindingsOf(outcome));
    }

    /// <summary>
    /// Names that say another kind of mean, a median, a mean of two lists, and a function called average that adds nothing
    /// up are none of it.
    /// </summary>
    [Fact]
    public async Task AnotherKindOfMeanOrCodeThatAddsNothingIsNotAnAverage()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Path.Combine(_temp.Path, "others.py");
        await File.WriteAllTextAsync(path,
            "import math\n\n\ndef geometric_mean(values):\n    product = 1\n    for value in values:\n        product *= value\n    return product ** (1 / len(values))\n\n\n" +
            "def weighted_average(values):\n    total = 0\n    for value in values:\n        total += value\n    return total / 2\n\n\n" +
            "def median(values):\n    return sorted(values)[len(values) // 2]\n\n\n" +
            "def mean_squared_error(expected, actual):\n    return sum((e - a) ** 2 for e, a in zip(expected, actual)) / len(expected)\n\n\n" +
            "def average(values):\n    return values[0]\n");
        var program = await PythonFrontend.ReadAsync([path], python);

        Assert.DoesNotContain(AlgorithmRecognition.Of(program), seen => seen.IsAverage);
    }

    /// <summary>What makes an average look like one is said: the name, and the code adding up its list.</summary>
    [Fact]
    public async Task WhatMakesItAnAverageIsSaid()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Path.Combine(_temp.Path, "said.py");
        await File.WriteAllTextAsync(path, "def calculate_average(marks):\n    return sum(marks) / len(marks)\n\n\ndef avg(marks):\n    total = 0\n    for i in range(len(marks)):\n        total = total + marks[i]\n    return total / len(marks)\n");
        var program = await PythonFrontend.ReadAsync([path], python);

        Assert.Equal([
            "`calculate_average` looks like an average: its name says it gives an average, and it adds up the items of `marks` with `sum(marks)`. " +
            "The average of a list is its items added up and divided by how many there are, so the total has to be divided - by the list's length, " +
            "not one more or one less - and divided as a number with a fraction: the average of 7 and 8 is 7.5, which whole-number division makes 7. " +
            "A list with no items has no average, so the length has to be more than 0.",
            "`avg` looks like an average: its name says it gives an average, and it adds up the items of `marks`, adding each to `total`. " +
            "The average of a list is its items added up and divided by how many there are, so the total has to be divided - by the list's length, " +
            "not one more or one less - and divided as a number with a fraction: the average of 7 and 8 is 7.5, which whole-number division makes 7. " +
            "A list with no items has no average, so the length has to be more than 0.",
        ], AlgorithmRecognition.Of(program).Where(seen => seen.IsAverage).Select(seen => seen.Said));
    }
}
