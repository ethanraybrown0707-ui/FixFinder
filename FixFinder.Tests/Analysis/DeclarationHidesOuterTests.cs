using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// A variable declared again inside a block while the outer one of the same name is read after it, with programs it
/// reports and look-alikes it leaves alone. What the programs do was taken from runs: the Go loop prints 3 [3] 4 [4] 5 [5]
/// and then 0 []; the Go program given x prints the inner error and then &lt;nil&gt;; Node.js stops the first JavaScript
/// one with ReferenceError: Cannot access 'total' before initialization, and grade(70) prints P and gives back F; built
/// with gcc 13.2 the first C loop prints 3 4 5 and then 0, and the counter one prints first pass at 0.
/// </summary>
public class DeclarationHidesOuterTests : IDisposable
{
    private const string Rule = "analysis-declaration-hides-outer";

    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<List<AnalysisFinding>> Native(string code, string fileName = "sample.c")
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Hidings(AbstractChecks.Run(await CFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>> JavaScript(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.js");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Hidings(AbstractChecks.Run(await JavaScriptFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>?> Go(string code)
    {
        var folder = Path.Combine(_temp.Path, "gomodule");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "main.go");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        if (GoFrontend.FindGo(path) is not { } go) return null;
        return Hidings(AbstractChecks.Run(await GoFrontend.ReadAsync([path], go), new SourceText()));
    }

    private static List<AnalysisFinding> Hidings(IEnumerable<AnalysisFinding> findings) => findings.Where(finding => finding.CheckId == Rule).ToList();

    private static string Summary(IEnumerable<AnalysisFinding> findings) => string.Join("; ", findings.Select(finding => $"line {finding.Span.Line}: {finding.Message}"));

    [Fact]
    public async Task ATotalDeclaredAgainInsideACLoopIsSaidWithTheLineThatReadsTheOuterOne()
    {
        var found = await Native("""
            #include <stdio.h>

            int main(void) {
                int prices[] = {3, 4, 5};
                int total = 0;
                for (int index = 0; index < 3; index++) {
                    int total = prices[index];
                    printf("%d\n", total);
                }
                printf("%d\n", total);
                return 0;
            }
            """);

        var hiding = Assert.Single(found);
        Assert.Equal(7, hiding.Span.Line);
        Assert.Equal(Severity.Warning, hiding.Severity);
        Assert.Equal(Confidence.Likely, hiding.Confidence);
        Assert.Equal("Line 7 declares a new `total` inside the loop on line 6, so what it is given there is gone when the block ends, and line 10 reads the " +
                     "`total` declared on line 5, which no line changes - it is still 0; to give the outer `total` the value, take `int` off line 7, so it " +
                     "reads `total = ...`", hiding.Message);
    }

    [Fact]
    public async Task ACounterDeclaredAgainForACLoopLeavesTheOuterOneAtItsStart()
    {
        var found = await Native("""
            #include <stdio.h>

            int main(void) {
                int marks[] = {40, 75, 90};
                int i = 0;
                for (int i = 0; i < 3; i++) {
                    if (marks[i] > 70) break;
                }
                printf("first pass at %d\n", i);
                return 0;
            }
            """);

        var hiding = Assert.Single(found);
        Assert.Equal(6, hiding.Span.Line);
        Assert.Equal("Line 6 declares a new `i` for the loop on line 6, so what it is given there is gone when the loop ends, and line 9 reads the `i` " +
                     "declared on line 5, which no line changes - it is still 0; to give the outer `i` the value, take `int` off line 6, so it reads `i = ...`",
            hiding.Message);
    }

    [Fact]
    public async Task ACDeclarationReadingItselfSaysTheNewVariableHasNoValueYet()
    {
        var found = await Native("""
            #include <stdio.h>

            int main(void) {
                int prices[] = {3, 4, 5};
                int total = 0;
                for (int index = 0; index < 3; index++) {
                    int total = total + prices[index];
                    printf("%d\n", total);
                }
                printf("%d\n", total);
                return 0;
            }
            """);

        var hiding = Assert.Single(found);
        Assert.Contains("`total + prices[index]` there reads the new `total`, which has no value yet, not the one from line 5", hiding.Message);
    }

    [Fact]
    public async Task AJavaScriptLetReadingItselfThrowsAndIsCertain()
    {
        var found = await JavaScript("""
            const prices = [3, 4, 5];
            function sum() {
                let total = 0;
                for (const price of prices) {
                    let total = total + price;
                    console.log(total);
                }
                return total;
            }
            console.log(sum());
            """);

        var hiding = Assert.Single(found);
        Assert.Equal(5, hiding.Span.Line);
        Assert.Equal(Severity.Error, hiding.Severity);
        Assert.Equal(Confidence.Certain, hiding.Confidence);
        Assert.Equal("Line 5 declares a new `total` inside the loop on line 4, so what it is given there is gone when the block ends, and line 8 reads the " +
                     "`total` declared on line 3, which no line changes - it is still 0. And `total + price` on line 5 reads the new `total` before it has a " +
                     "value, so the line throws ReferenceError: Cannot access 'total' before initialization the first time it runs; to give the outer " +
                     "`total` the value, take `let` off line 5, so it reads `total = ...`", hiding.Message);
    }

    [Fact]
    public async Task AJavaScriptLetInsideAnIfIsSaidWithItsOwnWord()
    {
        var found = await JavaScript("""
            function grade(mark) {
                let letter = "F";
                if (mark >= 50) {
                    let letter = "P";
                    console.log(letter);
                }
                return letter;
            }
            console.log(grade(70));
            """);

        var hiding = Assert.Single(found);
        Assert.Equal(4, hiding.Span.Line);
        Assert.Equal(Severity.Warning, hiding.Severity);
        Assert.Contains("inside the if on line 3", hiding.Message);
        Assert.Contains("it is still \"F\"", hiding.Message);
        Assert.EndsWith("take `let` off line 4, so it reads `letter = ...`", hiding.Message);
    }

    [Fact]
    public async Task AGoTotalDeclaredWithColonEqualsInsideALoopIsSaid()
    {
        var found = await Go("""
            package main

            import "fmt"

            func main() {
            	prices := []int{3, 4, 5}
            	total := 0
            	var kept []int
            	for _, price := range prices {
            		total := total + price
            		kept := append(kept, total)
            		fmt.Println(total, kept)
            	}
            	fmt.Println(total, kept)
            }
            """);
        if (found is null) return;

        Assert.Equal([10, 11], found.Select(finding => finding.Span.Line).Order());
        var total = found.Single(finding => finding.Span.Line == 10);
        Assert.Equal("Line 10 declares a new `total` inside the loop on line 9, so what it is given there is gone when the block ends, and line 14 reads the " +
                     "`total` declared on line 7, which no line changes - it is still 0. `total + price` there reads the outer `total`, so each time it " +
                     "starts again from what line 7 gave it; to give the outer `total` the value, use `=` in place of `:=` on line 10", total.Message);
        Assert.Contains("it is still empty", found.Single(finding => finding.Span.Line == 11).Message);
    }

    [Fact]
    public async Task AGoErrorDeclaredAgainBesideANewValueNamesWhatToDeclareFirst()
    {
        var found = await Go("""
            package main

            import (
            	"fmt"
            	"os"
            	"strconv"
            )

            func main() {
            	var err error
            	if len(os.Args) > 1 {
            		value, err := strconv.Atoi(os.Args[1])
            		fmt.Println(value, err)
            	}
            	fmt.Println(err)
            }
            """);
        if (found is null) return;

        var hiding = Assert.Single(found);
        Assert.Equal(12, hiding.Span.Line);
        Assert.Contains("which no line changes - it is still nil", hiding.Message);
        Assert.EndsWith("use `=` in place of `:=` on line 12, declaring `value` on a line of its own before it", hiding.Message);
    }

    [Fact]
    public async Task ACppVariableHandedToAFunctionByValueIsStillSaid()
    {
        var found = await Native("""
            #include <iostream>

            int doubled(int value) { return value * 2; }

            int main() {
                int best = 0;
                for (int round = 0; round < 3; round++) {
                    int best = doubled(round);
                    std::cout << best << "\n";
                }
                std::cout << doubled(best) << "\n";
                return 0;
            }
            """, "sample.cpp");

        var hiding = Assert.Single(found);
        Assert.Equal(8, hiding.Span.Line);
        Assert.Contains("line 11 reads the `best` declared on line 6", hiding.Message);
    }

    [Theory]
    [InlineData("given another value after the loop", "int total = 0;\n    for (int index = 0; index < 3; index++) {\n        int total = index;\n        printf(\"%d\\n\", total);\n    }\n    total = 5;\n    printf(\"%d\\n\", total);")]
    [InlineData("a block that returns after the declaration", "int total = 0;\n    for (int index = 0; index < 3; index++) {\n        int total = index;\n        return total;\n    }\n    printf(\"%d\\n\", total);")]
    [InlineData("an outer variable never read after the block", "int total = 0;\n    printf(\"%d\\n\", total);\n    for (int index = 0; index < 3; index++) {\n        int total = index;\n        printf(\"%d\\n\", total);\n    }")]
    [InlineData("two loops each with a counter of its own", "for (int i = 0; i < 3; i++) printf(\"%d\\n\", i);\n    for (int i = 0; i < 2; i++) printf(\"%d\\n\", i);")]
    [InlineData("an array a call can fill", "int marks[3] = {0};\n    for (int index = 0; index < 3; index++) {\n        int marks = index;\n        printf(\"%d\\n\", marks);\n    }\n    printf(\"%d\\n\", marks[0]);")]
    [InlineData("a variable whose address is taken", "int total = 0;\n    scanf(\"%d\", &total);\n    for (int index = 0; index < 3; index++) {\n        int total = index;\n        printf(\"%d\\n\", total);\n    }\n    printf(\"%d\\n\", total);")]
    [InlineData("a constant", "const int limit = 3;\n    for (int index = 0; index < 3; index++) {\n        int limit = index;\n        printf(\"%d\\n\", limit);\n    }\n    printf(\"%d\\n\", limit);")]
    [InlineData("a static", "static int calls = 0;\n    for (int index = 0; index < 3; index++) {\n        int calls = index;\n        printf(\"%d\\n\", calls);\n    }\n    printf(\"%d\\n\", calls);")]
    public async Task CLookAlikesAreLeftAlone(string why, string body)
    {
        var found = await Native($"#include <stdio.h>\n\nint main(void) {{\n    {body}\n    return 0;\n}}\n");
        Assert.True(found.Count == 0, $"{why}: {Summary(found)}");
    }

    [Fact]
    public async Task ACppVariableHandedToAReferenceIsLeftAlone()
    {
        var found = await Native("""
            #include <iostream>

            void add(int &into, int value) { into += value; }

            int main() {
                int total = 0;
                for (int round = 0; round < 3; round++) {
                    int total = round;
                    std::cout << total << "\n";
                }
                add(total, 4);
                std::cout << total << "\n";
                return 0;
            }
            """, "sample.cpp");

        Assert.True(found.Count == 0, Summary(found));
    }

    [Theory]
    [InlineData("a const outer", "const label = \"sum\";\n    if (true) {\n        let label = \"other\";\n        console.log(label);\n    }\n    return label;")]
    [InlineData("var declared again, one variable", "var total = 0;\n    for (var index = 0; index < 3; index++) {\n        var total = index;\n    }\n    return total;")]
    [InlineData("an array with a method called on it", "let items = [];\n    for (const price of [3, 4]) {\n        let items = [price];\n        console.log(items);\n    }\n    items.push(1);\n    return items;")]
    [InlineData("an inner function using the outer", "let total = 0;\n    const add = (price) => { total = total + price; };\n    for (const price of [3, 4]) {\n        let total = price;\n        add(total);\n    }\n    return total;")]
    public async Task JavaScriptLookAlikesAreLeftAlone(string why, string body)
    {
        var found = await JavaScript($"function sum() {{\n    {body}\n}}\nconsole.log(sum());\n");
        Assert.True(found.Count == 0, $"{why}: {Summary(found)}");
    }

    [Fact]
    public async Task AGoIfWithItsOwnErrorAndAClosureUsingTheOuterAreLeftAlone()
    {
        var found = await Go("""
            package main

            import (
            	"fmt"
            	"strconv"
            )

            func main() {
            	_, err := strconv.Atoi("4")
            	if _, err := strconv.Atoi("x"); err != nil {
            		fmt.Println("not a number")
            	}
            	fmt.Println(err)

            	count := 0
            	bump := func() { count++ }
            	for round := 0; round < 3; round++ {
            		count := round
            		fmt.Println(count)
            		bump()
            	}
            	fmt.Println(count)
            }
            """);
        if (found is null) return;

        Assert.True(found.Count == 0, Summary(found));
    }
}
