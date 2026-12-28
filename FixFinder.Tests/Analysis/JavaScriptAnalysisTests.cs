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
    public async Task ANameTheAnalysisMadeIsNeverShown()
    {
        const string code = "class Reader {\n    constructor(options) {\n        this.options = options;\n    }\n\n    choose(isGood) {\n" +
                            "        this.hash = this.options?.integrity ? load(this.options?.integrity) : null;\n" +
                            "        return isGood ? this.hash[0] : null;\n    }\n}\n";
        var (_, findings) = await CheckAsync(code);
        var nothing = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used");
        Assert.Equal(8, nothing.Span.Line);
        Assert.Contains("when `this.options` is null and `isGood` is true", nothing.Message, StringComparison.Ordinal);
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

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-never-true");
        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-always-true" && f.Span.Line == 2);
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
        Assert.Contains("for example when it is passed null", inner.Message);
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

    /// <summary>
    /// npm's diff.js, line 602: options?.ignoreWhitespace != null as TypeScript writes it for older JavaScript. With
    /// options null the choice gives void 0, which is undefined, and undefined != null is false - == and != count null and
    /// undefined as the same - so the && stops before options.ignoreWhitespace. void 0 was read as a value not known, which
    /// could be anything but nothing, so the way with options null went on to read it and was said to fail with a TypeError.
    /// Node.js prints "trimmed trimmed kept" for null, undefined and { ignoreWhitespace: false }.
    /// </summary>
    [Fact]
    public async Task TheGuardTypeScriptWritesForAnOptionalChainStopsWhenThereIsNothing()
    {
        const string code = """
            function diffWords(oldText, newText, options) {
                if ((options === null || options === void 0 ? void 0 : options.ignoreWhitespace) != null && !options.ignoreWhitespace) {
                    return "kept";
                }
                return "trimmed";
            }

            console.log(diffWords("a b", "a c", null), diffWords("a b", "a c", undefined), diffWords("a b", "a c", { ignoreWhitespace: false }));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-null-used");
    }

    /// <summary>
    /// What TypeScript writes for value?.name when value is more than a variable - lines 970 and 1000 of npm's diff.js do it
    /// for hunk.lines[i + 1]?.startsWith('\\'): the value is kept in _a, declared without a value, and _a is tested against
    /// null and void 0 before it is used. Each use was said to fail with _a null. Node.js prints "undefined true undefined
    /// undefined 2".
    /// </summary>
    [Fact]
    public async Task TheGuardTypeScriptWritesForAnOptionalChainOnAnyValueStopsWhenThereIsNothing()
    {
        const string code = """
            function endsWithSlash(lines, i) {
                var _a;
                return ((_a = lines[i + 1]) === null || _a === void 0 ? void 0 : _a.startsWith('/'));
            }

            function firstName(people) {
                var _a;
                return (_a = people.find(p => p.age > 18)) === null || _a === void 0 ? void 0 : _a.name;
            }

            function pick(flag, box) {
                var _a;
                const chosen = flag ? null : box;
                return (_a = chosen) === null || _a === void 0 ? void 0 : _a.size;
            }

            console.log(endsWithSlash(["a"], 0), endsWithSlash(["a", "/b"], 0), firstName([{ age: 3, name: "x" }]), pick(true, {}), pick(false, { size: 2 }));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-null-used");
    }

    /// <summary>
    /// The same guard kept in a variable first: width is void 0 when options is null or undefined, and width != null is
    /// then false, so options.width is read only when options is something. Node.js prints "narrow narrow wide".
    /// </summary>
    [Fact]
    public async Task AVariableHoldingVoidZeroIsLooselyEqualToNull()
    {
        const string code = """
            function widthOf(options) {
                const width = options === null || options === void 0 ? void 0 : options.width;
                if (width != null && options.width > 10) {
                    return "wide";
                }
                return "narrow";
            }

            console.log(widthOf(null), widthOf(undefined), widthOf({ width: 12 }));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-null-used");
    }

    /// <summary>
    /// The plain form: name != null keeps out undefined as well as null, so name.length is never read of nothing. Node.js
    /// prints "? A".
    /// </summary>
    [Fact]
    public async Task ALooseTestAgainstNullKeepsUndefinedOut()
    {
        const string code = """
            function initial(person) {
                const name = person ? person.name : void 0;
                if (name != null && name.length > 0) {
                    return name[0];
                }
                return "?";
            }

            console.log(initial(null), initial({ name: "Ada" }));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-null-used");
    }

    /// <summary>
    /// === and !== do not count undefined as null: void 0 === null is never true, and a variable declared without a value
    /// is always !== null, so each function goes on to read something of undefined. Run on its own, each stops Node.js with
    /// "TypeError: Cannot read properties of undefined" - (reading 'toUpperCase') on line 6, (reading 'length') on line 12.
    /// Read as ==, size !== null was said never to be true, and the line it guards never to run.
    /// </summary>
    [Fact]
    public async Task UndefinedIsNeverStrictlyEqualToNull()
    {
        const string code = """
            function shout(word) {
                const chosen = void 0;
                if (chosen === null) {
                    return "nothing to shout";
                }
                return chosen.toUpperCase();
            }

            function measure(box) {
                let size;
                if (size !== null) {
                    return size.length;
                }
                return 0;
            }

            console.log(shout("hi"), measure({}));
            """;

        var (_, findings) = await CheckAsync(code);

        var shouted = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used" && finding.Span.Line == 6);
        Assert.StartsWith("`chosen` is undefined here", shouted.Message);
        var measured = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used" && finding.Span.Line == 12);
        Assert.StartsWith("`size` is undefined here", measured.Message);
        Assert.Contains(findings, finding => finding.CheckId == "analysis-never-true" && finding.Span.Line == 3);
        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-never-true" && finding.Span.Line == 11);
    }

    /// <summary>
    /// Only one arm of ?: runs, so what each arm assigns is kept only as a value the variable may hold: found is set only
    /// when a line is not empty, and stays undefined while every line read is - as tar's bundle reads its options. Node.js
    /// prints "tar at 2 2 empty". Both arms used to be taken to run, which said `found === void 0` could never be true.
    /// </summary>
    [Fact]
    public async Task WhatOneArmOfAChoiceAssignsMayNotHaveHappened()
    {
        const string code = """
            function firstFilled(lines) {
                let found = void 0;
                let empty = 0;
                let index = 0;
                do {
                    lines[index].length > 0 ? found = [index, lines[index]] : empty = empty + 1;
                    index++;
                } while (index < lines.length && found === void 0);
                return found === void 0 ? empty + " empty" : found[1] + " at " + found[0];
            }

            console.log(firstFilled(["", "", "tar"]), firstFilled(["", ""]));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId is "analysis-never-true" or "analysis-always-true");
    }

    /// <summary>
    /// What both arms of ?: assign is known after it, whichever ran: here x is an array either way, so x === void 0 is still
    /// never true. Node.js prints "1".
    /// </summary>
    [Fact]
    public async Task WhatBothArmsOfAChoiceAssignIsKnownAfterIt()
    {
        const string code = """
            function pick(small) {
                let x = void 0;
                small ? x = [1] : x = [1, 2];
                if (x === void 0) {
                    return 0;
                }
                return x[0];
            }

            console.log(pick(true));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.Contains(findings, finding => finding.CheckId == "analysis-never-true" && finding.Span.Line == 4);
    }

    /// <summary>
    /// The right of &amp;&amp; runs only when the left is true, so text may still be undefined after it. Node.js prints
    /// "count 3 unknown". The assignment used to be taken to have happened, which said `text === void 0` could never be true.
    /// </summary>
    [Fact]
    public async Task WhatTheRightOfAndAssignsMayNotHaveHappened()
    {
        const string code = """
            function label(count, known) {
                let text = void 0;
                known && (text = "count " + count);
                if (text === void 0) {
                    return "unknown";
                }
                return text;
            }

            console.log(label(3, true), label(3, false));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId is "analysis-never-true" or "analysis-always-true");
    }

    /// <summary>
    /// A comma list runs one value after another, so a value read after an assignment in it is read as the assignment left
    /// it - as glob's bundle fills its cache: this.#seen, undefined until then, is set to a Set before .add is read of it.
    /// Node.js prints "1 3". Each read used to be checked as the variables were before the list, which said `this.#seen`
    /// and `entry` were undefined there.
    /// </summary>
    [Fact]
    public async Task AValueLaterInACommaListIsReadAfterTheAssignmentsBeforeIt()
    {
        const string code = """
            class Lister {
                #seen;

                seen() {
                    return this.#seen !== void 0 ? this.#seen : (this.#seen = new Set(), this.#seen.add("."), this.#seen);
                }
            }

            function cached(store) {
                let entry = void 0;
                return entry !== void 0 ? entry : (entry = { hits: 0 }, entry.hits = store.length, entry);
            }

            console.log(new Lister().seen().size, cached([1, 2, 3]).hits);
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-null-used");
    }

    /// <summary>
    /// A value read before the assignment in a comma list is still read as the variables were: entry.hits is read of
    /// undefined, which stops Node.js with "TypeError: Cannot set properties of undefined (setting 'hits')" on line 3.
    /// </summary>
    [Fact]
    public async Task AValueEarlierInACommaListIsReadBeforeTheAssignmentsAfterIt()
    {
        const string code = """
            function cached(store) {
                let entry = void 0;
                return (entry.hits = store.length, entry = { hits: 0 }, entry);
            }

            console.log(cached([1, 2, 3]).hits);
            """;

        var (_, findings) = await CheckAsync(code);

        var used = Assert.Single(findings, finding => finding.CheckId == "analysis-null-used");
        Assert.Equal(3, used.Span.Line);
        Assert.StartsWith("`entry` is undefined here", used.Message);
    }

    /// <summary>
    /// A test that assigns - (found = text.match(...)) ? found[0] : ... - is worked out again for what it assigns when
    /// the way through the code is chosen, as glob's bundle reads its patterns. Node.js prints "3 2 0". The test was taken
    /// as chosen without being worked out again, so found kept the undefined it was declared with, and following each way
    /// said `found` was always undefined at found[0].
    /// </summary>
    [Fact]
    public async Task WhatATestAssignsIsKeptOnTheWayItChooses()
    {
        const string code = """
            function kind(text) {
                let found, size = null;
                (found = text.match(/^a+$/)) ? size = found[0].length : (found = text.match(/^(b+)$/)) ? size = found[1].length : size = 0;
                return size;
            }

            console.log(kind("aaa"), kind("bb"), kind("c"));
            """;

        var (_, findings) = await CheckAsync(code);

        Assert.DoesNotContain(findings, finding => finding.CheckId == "analysis-null-used");
    }
}
