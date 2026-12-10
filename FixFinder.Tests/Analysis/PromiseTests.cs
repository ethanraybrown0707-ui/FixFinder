using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// What each of the program's own functions promises to give back - its postcondition, worked out from every way out of
/// it - held against the tests its callers make of what it gave: a test the promise rules out can never be true, and the
/// finding says what the function gives back and where it returns.
/// </summary>
public class PromiseTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "sample.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>> Analysed(string name, string code, Func<string, Task<IrProgram>> read)
    {
        var path = Path.Combine(_temp.Path, name);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await read(path), new SourceText());
    }

    private static string Listed(IEnumerable<AnalysisFinding> findings) =>
        string.Join("; ", findings.Select(finding => $"{finding.CheckId} line {finding.Span.Line}: {finding.Message}"));

    /// <summary>find gives back a position from range or -1: never None.</summary>
    private const string FindGivingMinusOne = """
        def find(items, wanted):
            for place in range(len(items)):
                if items[place] == wanted:
                    return place
            return -1


        def report(items):
            place = find(items, 3)
            if place is None:
                print("no 3")
            else:
                print("3 at", place)


        report([1, 2, 3])
        """;

    [Fact]
    public async Task ATestForNoneOfWhatAFunctionThatNeverGivesNoneGaveCanNeverBeTrue()
    {
        if (await Python(FindGivingMinusOne) is not { } findings) return;

        var never = Assert.Single(findings, finding => finding.CheckId == "analysis-never-true");
        Assert.Equal(10, never.Span.Line);
        Assert.Equal("`place is None` can never be true here, so the code it guards never runs: `place` is what `find` gave back on line 9, " +
                     "and `find` gives back a whole number of -1 or more, never None - it returns on lines 4 and 5", never.Message);
    }

    [Fact]
    public async Task ATestThatWhatAFunctionThatNeverGivesNoneGaveIsNotNoneIsAlwaysTrue()
    {
        if (await Python(FindGivingMinusOne.Replace("if place is None:", "if place is not None:")) is not { } findings) return;

        var always = Assert.Single(findings, finding => finding.CheckId == "analysis-always-true");
        Assert.Equal("`place is not None` is always true here, so checking it changes nothing: `place` is what `find` gave back on line 9, " +
                     "and `find` gives back a whole number of -1 or more, never None - it returns on lines 4 and 5", always.Message);
    }

    /// <summary>The other way round: find gives back a position or None, and the caller tests for -1.</summary>
    [Fact]
    public async Task ATestForAValueAFunctionNeverGivesBackSaysWhatItDoesGive()
    {
        var code = FindGivingMinusOne.Replace("    return -1", "    return None").Replace("if place is None:", "if place == -1:");
        if (await Python(code) is not { } findings) return;

        var never = Assert.Single(findings, finding => finding.CheckId == "analysis-never-true");
        Assert.Equal("`place == -1` can never be true here, so the code it guards never runs: `place` is what `find` gave back on line 9, " +
                     "and `find` gives back None or a whole number of 0 or more - it returns on lines 4 and 5", never.Message);
    }

    /// <summary>A count that starts at 0 and only goes up, tested straight from the call.</summary>
    [Fact]
    public async Task ATestOfTheCallItselfSaysWhatTheFunctionGivesBack()
    {
        const string code = """
            def count_over(marks, line):
                total = 0
                for mark in marks:
                    if mark > line:
                        total += 1
                return total


            def describe(marks):
                if count_over(marks, 40) < 0:
                    print("something went wrong")


            describe([10, 50, 60])
            """;
        if (await Python(code) is not { } findings) return;

        var never = Assert.Single(findings, finding => finding.CheckId == "analysis-never-true");
        Assert.Equal(10, never.Span.Line);
        Assert.EndsWith("so the code it guards never runs: `count_over` gives back a whole number of 0 or more, never None - it returns on line 6",
            never.Message);
    }

    /// <summary>
    /// Functions that can give back None, or may: one that ends after calling a function of the program's, which comes back;
    /// one that gives back what dict.get gives; one under a decorator, which may give back anything; one that gives back
    /// what it was given; a variable set twice; and one with a bare return.
    /// </summary>
    [Theory]
    [InlineData("def log(value):\n    print(value)\n\n\ndef check(value):\n    if value > 0:\n        return value\n    log(value)\n\n\nresult = check(-1)\nif result is None:\n    print('nothing')\n")]
    [InlineData("def lookup(marks, name):\n    return marks.get(name)\n\n\nfound = lookup({'ann': 3}, 'bob')\nif found is None:\n    print('no mark')\n")]
    [InlineData("def quietly(function):\n    def wrapper(*args):\n        try:\n            return function(*args)\n        except ValueError:\n            return None\n    return wrapper\n\n\n" +
                "@quietly\ndef parse(text):\n    return int(text)\n\n\nnumber = parse('x')\nif number is None:\n    print('not a number')\n")]
    [InlineData("def first_or(items, default):\n    if items:\n        return items[0]\n    return default\n\n\nchosen = first_or([], None)\nif chosen is None:\n    print('nothing chosen')\n")]
    [InlineData("def find(items, wanted):\n    for place in range(len(items)):\n        if items[place] == wanted:\n            return place\n    return -1\n\n\n" +
                "place = find([1, 2], 3)\nif place < 0:\n    place = None\nif place is None:\n    print('no 3')\n")]
    [InlineData("def half(number):\n    if number % 2 == 0:\n        return number // 2\n    return\n\n\nhalved = half(3)\nif halved is None:\n    print('odd')\n")]
    public async Task ATestForNoneIsLeftAloneWhereTheFunctionCanGiveNoneBack(string code)
    {
        if (await Python(code) is not { } findings) return;

        Assert.True(findings.All(finding => finding.CheckId is not ("analysis-never-true" or "analysis-always-true")), Listed(findings));
    }

    private const string Grades = """
        public class App {
            static String grade(int mark) {
                if (mark >= 70) return "A";
                if (mark >= 40) return "C";
                return "F";
            }

            public static void main(String[] args) {
                String letter = grade(55);
                if (letter == null) {
                    System.out.println("no grade");
                }
                System.out.println(letter);
            }
        }
        """;

    [Fact]
    public async Task AJavaTestForNullOfWhatAMethodThatNeverGivesNullGaveCanNeverBeTrue()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;

        var findings = await Analysed("App.java", Grades, path => JavaFrontend.ReadAsync([path], tools.Javac, tools.Java));

        var never = Assert.Single(findings, finding => finding.CheckId == "analysis-never-true");
        Assert.Equal(10, never.Span.Line);
        Assert.EndsWith(": `letter` is what `grade` gave back on line 9, and `grade` gives back text, never null - it returns on lines 3, 4 and 5",
            never.Message);
    }

    [Fact]
    public async Task ACSharpTestForNullOfWhatAMethodThatNeverGivesNullGaveCanNeverBeTrue()
    {
        var code = Grades.Replace("public class App {", "class App {").Replace("static String grade", "static string Grade")
            .Replace("public static void main(String[] args)", "static void Main()").Replace("String letter = grade(55)", "string letter = Grade(55)")
            .Replace("System.out.println", "System.Console.WriteLine");

        var findings = await Analysed("App.cs", code, path => CSharpFrontend.ReadAsync([path]));

        var never = Assert.Single(findings, finding => finding.CheckId == "analysis-never-true");
        Assert.EndsWith(": `letter` is what `Grade` gave back on line 9, and `Grade` gives back text, never null - it returns on lines 3, 4 and 5",
            never.Message);
    }

    /// <summary>
    /// find gives back a position or -1, never undefined; half runs off its end for an odd number, which gives back
    /// undefined, so a test for it is left alone. JavaScript's largest number, the bound on find's positions, is not said.
    /// </summary>
    [Fact]
    public async Task AJavaScriptTestForUndefinedIsHeldToWhatTheFunctionGivesBack()
    {
        const string code = """
            function find(items, wanted) {
              for (let place = 0; place < items.length; place++) {
                if (items[place] === wanted) return place;
              }
              return -1;
            }

            function half(number) {
              if (number % 2 === 0) return number / 2;
            }

            const place = find([1, 2, 3], 3);
            if (place === undefined) {
              console.log("no 3");
            }
            const halved = half(3);
            if (halved === undefined) {
              console.log("3 is odd");
            }
            """;

        var findings = await Analysed("find.js", code, path => JavaScriptFrontend.ReadAsync([path]));

        var never = Assert.Single(findings, finding => finding.CheckId == "analysis-never-true");
        Assert.Equal(13, never.Span.Line);
        Assert.EndsWith(": `place` is what `find` gave back on line 12, and `find` gives back a whole number of -1 or more, never null or undefined - " +
                        "it returns on lines 3 and 5", never.Message);
    }

    public static TheoryData<AbstractValue, string?> ValuesInWords => new()
    {
        { AbstractValue.Integer(new Interval(0, double.PositiveInfinity)), "a whole number of 0 or more" },
        { AbstractValue.Integer(new Interval(double.NegativeInfinity, 10)), "a whole number of 10 or less" },
        { AbstractValue.Integer(new Interval(-1, double.MaxValue)), "a whole number of -1 or more" },
        { AbstractValue.Integer(Interval.Exactly(0)), "0" },
        { AbstractValue.Real(new Interval(1, 5)), "a number from 1 to 5" },
        { AbstractValue.Real(new Interval(double.Epsilon, double.PositiveInfinity)), "a number" },
        { AbstractValue.Text(Interval.NonNegative).Join(AbstractValue.Null), "None or text" },
        { AbstractValue.Boolean with { Number = Interval.Exactly(1) }, "True" },
        { AbstractValue.Boolean, "True or False" },
        { AbstractValue.Integer(Interval.NonNegative).Join(AbstractValue.Boolean), null },
        { AbstractValue.Of(ValueKind.Function), null },
    };

    [Theory]
    [MemberData(nameof(ValuesInWords))]
    public void WhatAFunctionGivesBackIsSaidAsBoundsOnIt(AbstractValue gives, string? said) =>
        Assert.Equal(said, new Promise(gives, gives, NeverGivesNothing: false, [1], ReturnsWithoutAValue: false).Said(SourceLanguage.Python));

    [Fact]
    public void WhereAFunctionReturnsIsSaidWithTheNoneItGivesWithoutAValue()
    {
        var gives = AbstractValue.Integer(Interval.Exactly(1)).Join(AbstractValue.Null);

        Assert.Equal("it returns a value on line 3, and None where it returns without one",
            new Promise(gives, gives, NeverGivesNothing: false, [3], ReturnsWithoutAValue: true).WhereSaid(SourceLanguage.Python));
        Assert.Equal("it returns on lines 2, 4 and 7", new Promise(gives, gives, false, [2, 4, 7], false).WhereSaid(SourceLanguage.Python));
        Assert.Equal("1, never None", new Promise(AbstractValue.Integer(Interval.Exactly(1)), gives, true, [2], false).Said(SourceLanguage.Python));
    }
}
