using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Reading JavaScript with FixFinder's own reader, and the checks that follow JavaScript's rules: dividing by zero gives
/// Infinity rather than failing, a position past the end gives undefined, and every array is true however empty.
/// </summary>
public class JavaScriptAnalysisTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<(IrProgram Program, IReadOnlyList<AnalysisFinding> Findings)> CheckAsync(string code, string name = "app.js")
    {
        var path = Path.Combine(_temp.Path, name);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));

        var program = await JavaScriptFrontend.ReadAsync([path]);
        foreach (var problem in program.Problems) output.WriteLine($"problem: {problem}");
        foreach (var function in program.AllFunctions)
            output.WriteLine($"== {function.FullName}" + Environment.NewLine + IrText.Of(FixFinder.Core.Analysis.Flow.CfgBuilder.Build(function)));

        var findings = AbstractChecks.Run(program, new SourceText());
        foreach (var finding in findings) output.WriteLine($"{finding.Span.Line} {finding.CheckId} {finding.Confidence}: {finding.Message}");

        return (program, findings);
    }

    [Fact]
    public async Task AModuleIsReadIntoTheIr()
    {
        const string code = """
            const PI = 3.14;

            function area(radius) {
                return PI * radius * radius;
            }

            class Shape {
                constructor(name) {
                    this.name = name;
                }

                describe() {
                    return `${this.name} has area ${area(2)}`;
                }
            }

            const shapes = [new Shape('circle')];
            shapes.forEach((s) => console.log(s.describe()));
            """;

        var (program, _) = await CheckAsync(code);

        Assert.Empty(program.Problems);
        Assert.Contains(program.Functions, f => f.Name == "area" && f.Parameters.Count == 1);
        var shape = Assert.Single(program.Classes);
        Assert.Equal("Shape", shape.Name);
        Assert.Contains(shape.Methods, m => m is { Name: "constructor", IsConstructor: true });
        Assert.Contains(shape.Methods, m => m.Name == "describe");
        Assert.Contains(program.Functions, f => f.Name.StartsWith("arrow at line", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReadingSomethingOfNothingIsFound()
    {
        const string code = """
            let person = null;
            console.log(person.name);
            """;

        var (_, findings) = await CheckAsync(code);

        var found = Assert.Single(findings, f => f.CheckId == "analysis-null-used");
        Assert.Equal(Confidence.Certain, found.Confidence);
        Assert.Contains("a TypeError", found.Message);
    }

    [Fact]
    public async Task AVariableDeclaredWithoutAValueIsNothing()
    {
        const string code = """
            function shout(word) {
                let result;
                return result.toUpperCase();
            }
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.Contains(findings, f => f.CheckId == "analysis-null-used" && f.Span.Line == 3);
    }

    [Fact]
    public async Task DividingByZeroIsNotAMistakeInJavaScript()
    {
        const string code = """
            function average(values) {
                let total = 0;
                for (const v of values) {
                    total += v;
                }
                return total / values.length;
            }

            console.log(average([]));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-division-by-zero");
    }

    /// <summary>
    /// Following each way through the code reached prize.total / winners with winners 0 - the if only prints - and said it
    /// fails with an ArithmeticException, which is Java's; Node.js printed Infinity for share({ total: 120 }, 0).
    /// </summary>
    [Fact]
    public async Task ADivisorTheCodeLetsBeZeroIsStillNotAMistakeInJavaScript()
    {
        const string code = """
            function share(prize, winners) {
              if (winners === 0) {
                console.log("none");
              }
              return prize.total / winners;
            }

            console.log(share({ total: 120 }, 0));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-division-by-zero");
    }

    [Fact]
    public async Task APositionPastTheEndIsNotAMistakeInJavaScript()
    {
        const string code = """
            const points = [1, 2, 3];
            console.log(points[5]);
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-index-out-of-range");
    }

    [Fact]
    public async Task AnEmptyArrayIsStillTrue()
    {
        const string code = """
            const items = [];
            if (items) {
                console.log('there is a list');
            }
            if (items.length === 0) {
                console.log('it is empty');
            }
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, f => f.CheckId is "analysis-never-true" or "analysis-always-true");
    }

    [Fact]
    public async Task ModernWritingIsRead()
    {
        const string code = """
            import fs from 'node:fs';

            export async function load(path, { encoding = 'utf8', retries = 3 } = {}) {
                const [first, ...rest] = path.split(',');
                const text = await fs.promises.readFile(first, encoding);
                const lines = text?.split('\n') ?? [];
                const counts = lines.map((line) => ({ line, length: line.length }));
                let total = 0;
                for (let i = 0; i < counts.length; i++) {
                    total += counts[i].length;
                }
                switch (rest.length) {
                    case 0:
                        break;
                    default:
                        total *= 2;
                }
                try {
                    return { total, average: total / (counts.length || 1) };
                } catch (error) {
                    console.error(`failed: ${error.message}`);
                    return null;
                } finally {
                    fs.close?.();
                }
            }
            """;

        var (program, _) = await CheckAsync(code);

        Assert.Empty(program.Problems);
        Assert.Contains(program.Functions, f => f.Name == "load" && f.IsAsync);
    }

    [Fact]
    public async Task ARegularExpressionIsNotADivision()
    {
        const string code = """
            function clean(text) {
                const tidy = text.replace(/\s+/g, ' ');
                const half = text.length / 2;
                return tidy.slice(0, half);
            }
            """;

        var (program, _) = await CheckAsync(code);

        Assert.Empty(program.Problems);
        Assert.Contains(program.Functions, f => f.Name == "clean");
    }

    /// <summary>
    /// A function written inside another that assigns the outer function's variable changes it. After the first loop i is 4
    /// and rows 3; what comes between the loops decides whether the second runs. Run with node, each program printed i, rows
    /// and more. The second loop runs, and is left alone, when rows is changed by a function declared there (11 10 0), by a
    /// function expression held in a constant (11 10 0), by an arrow function (11 10 0), and by a function expression handed
    /// to forEach (9 8 0). But for the arrow function, each was said never to run while the assignment was read as Python
    /// reads one: as the inner function declaring a rows of its own. It never runs, and is reported, when the inner function
    /// does declare a rows of its own and changes that (4 3 17), or changes only a count of its own (4 3 7).
    /// </summary>
    [Theory]
    [InlineData("function bump() { rows += 7; } bump();", false)]
    [InlineData("const bump = function () { rows = rows + 7; }; bump();", false)]
    [InlineData("const bump = () => { rows += 7; }; bump();", false)]
    [InlineData("extra.forEach(function (x) { rows += x; });", false)]
    [InlineData("function bump() { let rows = 10; rows += 7; return rows; } more = bump();", true)]
    [InlineData("function tally() { let count = 0; count += 7; return count; } more = tally();", true)]
    public async Task WhatAnInnerFunctionAssignsToAnOuterVariableIsSeenByTheLoopAfterIt(string between, bool neverRuns)
    {
        var (_, findings) = await CheckAsync($$"""
            function main() {
                const extra = [2, 3];
                let rows = 3;
                let more = 0;
                let i = 0;
                while (i <= rows) i++;
                {{between}}
                while (i <= rows) i++;
                console.log(i, rows, more);
            }

            main();
            """);

        int[] expected = neverRuns ? [8] : [];
        Assert.Equal(expected, findings.Where(f => f.CheckId == "analysis-loop-never-runs").Select(f => f.Span.Line));
    }

    /// <summary>
    /// Code at the top of a script whose variable a function declared beside it changes: run with node, the script printed
    /// 11, so the second loop runs. It was said never to, bump's rows += 7 having been read as bump declaring a rows of its own.
    /// </summary>
    [Fact]
    public async Task AFunctionThatAssignsAVariableOfTheScriptChangesIt()
    {
        var (_, findings) = await CheckAsync("""
            let rows = 3;
            let i = 0;
            while (i <= rows) i++;
            function bump() { rows += 7; }
            bump();
            while (i <= rows) i++;
            console.log(i);
            """);

        Assert.Empty(findings.Where(f => f.CheckId == "analysis-loop-never-runs"));
    }

    /// <summary>
    /// Each function's variables are its own, but never the module's: two functions with a parameter named value each keep
    /// the name value, where the reader gave the second value' - and the 1,000th function value and 999 primes, which made
    /// a file of 50,000 lines take minutes to read - while a function's own total still gets a name apart from the
    /// module's total, which every function can change.
    /// </summary>
    [Fact]
    public async Task EachFunctionsOwnVariablesKeepTheirNamesApartFromTheModules()
    {
        const string code = """
            let total = 0;

            function double(value) {
                let total = value * 2;
                return total;
            }

            function triple(value) {
                return value * 3;
            }

            console.log(double(1), triple(1), total);
            """;

        var read = await CheckAsync(code);

        foreach (var name in new[] { "double", "triple" })
            Assert.Equal("value", read.Program.AllFunctions.Single(each => each.Name == name).Parameters.Single().Name);
        Assert.Contains("total'", IrWalk.LocalNames(read.Program.AllFunctions.Single(each => each.Name == "double")));
    }

    /// <summary>
    /// A function written inside another, each with a parameter options it tests against null. The reader names the inner
    /// one options', so the two stay apart, and what was worked out about it said "`options'` is null" - in npm's diff.js,
    /// where functions inside one another each have an options, "`options''''''''''''` is null". It is said by the name the
    /// code gives it, while the IR and the values to run it with keep the name of its own.
    /// </summary>
    [Fact]
    public async Task AParameterThatHidesAnOuterOneIsSaidByTheNameTheCodeGivesIt()
    {
        const string code = """
            function describe(options) {
                function measure(options) {
                    if (options === null) {
                        console.log("no options to measure");
                    }
                    return options.size;
                }

                if (options === null) {
                    console.log("no options to describe");
                }
                return measure(options) + options.name;
            }

            console.log(describe({ size: 3, name: "box" }));
            """;

        var (program, findings) = await CheckAsync(code);

        Assert.Equal("options'", program.AllFunctions.Single(each => each.Name == "measure").Parameters.Single().Name);
        var inner = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used" && finding.Span.Line == 6);
        Assert.Equal("`options` is null", inner.Witness);
        Assert.Contains("for example when `options` is null", inner.Message);
        Assert.Equal("options'", Assert.Single(inner.WitnessValues!).Parameter);
    }

    /// <summary>
    /// Names the program declares at its top, each hidden inside a function by one of the function's own - names, found,
    /// stack and i - which the reader names names', found', stack' and i'. Each finding, the change offered for it and what a
    /// function is recognised as name them as the code does; the change makes a set from names, where a line naming names'
    /// would not even be JavaScript.
    /// </summary>
    [Fact]
    public async Task NamesAFunctionHidesFromTheModuleAreShownAsTheCodeWritesThem()
    {
        const string code = """
            let names = [];
            let found = false;
            let stack = [];
            let i = 0;

            function countKnown(people) {
                const names = ["ada", "grace", "alan"];
                let found = 0;
                for (const person of people) {
                    if (names.includes(person)) {
                        found++;
                    }
                }
                return found;
            }

            function report(marks, wanted) {
                let found = false;
                for (const mark of marks) {
                    if (mark === wanted) {
                        console.log("found it");
                    }
                }
                if (found) {
                    return "present";
                }
                return "missing";
            }

            function position(stack, wanted) {
                for (let i = 0; i < stack.length; i++) {
                    if (stack[i] === wanted) {
                        return i;
                    }
                }
                return -1;
            }

            console.log(countKnown(["ada"]), report([1, 2], 2), position([3, 4], 4), names, found, stack, i);
            """;

        var (program, findings) = await CheckAsync(code);
        var recognised = AlgorithmRecognition.Of(program);
        foreach (var seen in recognised) output.WriteLine($"{seen.Line} {seen.Said}");

        Assert.Contains("names'", IrWalk.LocalNames(program.AllFunctions.Single(each => each.Name == "countKnown")));

        var search = Assert.Single(findings, finding => finding.CheckId == PerformanceChecks.RepeatedSearchRule);
        Assert.StartsWith("`names` is ", search.Message);
        Assert.Equal("    const namesSet = new Set(names);",Assert.IsType<FixFinder.Core.LocalFixes.LocalFix>(search.Fix).NewLines[0]);

        var flag = Assert.Single(findings, finding => finding.CheckId == "analysis-flag-never-set");
        Assert.StartsWith("`found` is set to false on line 18", flag.Message);

        var linear = Assert.Single(recognised, seen => seen.Function == "position");
        Assert.Contains("stops at the first, `stack[i]`, that equals `wanted`", linear.HowItWorks);

        // No program text here has a ', so one after a name in anything shown is a name of the IR's own.
        var shown = findings.SelectMany(finding => new[] { finding.Message, finding.Witness, finding.Fix?.Title, finding.Fix?.Explanation }
                .Concat(finding.Fix?.NewLines ?? []))
            .Concat(recognised.Select(seen => seen.Said));
        Assert.DoesNotContain(shown, text => text is not null && Regex.IsMatch(text, @"[\w$]'+(?!\w)"));
    }
}
