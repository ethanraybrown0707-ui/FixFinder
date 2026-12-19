using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// An inner loop that counts with the outer loop's variable, with programs it reports and look-alikes it leaves alone.
/// What each program does was taken from runs: the counted loops below give 2 rounds, not 6, in C (gcc 13.2), Java 25,
/// C#, Go and Node.js with var; with i &lt; 5 the C program was still printing after 3 seconds and 30 million lines; and
/// the Python program prints b where its own loop's row is a,b.
/// </summary>
public class InnerLoopTests : IDisposable
{
    private const string Rule = "analysis-inner-loop-shares-counter";

    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<List<AnalysisFinding>?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;
        var path = Path.Combine(_temp.Path, "sample.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Shared(AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText()));
    }

    private async Task<List<AnalysisFinding>> JavaScript(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.js");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Shared(AbstractChecks.Run(await JavaScriptFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Sample.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Shared(AbstractChecks.Run(await CSharpFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>> C(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.c");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Shared(AbstractChecks.Run(await CFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>?> Java(string code)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Path.Combine(_temp.Path, "Shared.java");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Shared(AbstractChecks.Run(await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java), new SourceText()));
    }

    private async Task<List<AnalysisFinding>?> Go(string code)
    {
        var folder = Path.Combine(_temp.Path, "gomodule");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "main.go");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        if (GoFrontend.FindGo(path) is not { } go) return null;
        return Shared(AbstractChecks.Run(await GoFrontend.ReadAsync([path], go), new SourceText()));
    }

    private static List<AnalysisFinding> Shared(IEnumerable<AnalysisFinding> findings) => findings.Where(finding => finding.CheckId == Rule).ToList();

    private static string Summary(IEnumerable<AnalysisFinding> findings) => string.Join("; ", findings.Select(finding => $"line {finding.Span.Line}: {finding.Message}"));

    private const string CountedC = """
        int rounds(void) {
            int i, count = 0;
            for (i = 0; i < 3; i++) {
                for (i = 0; i < 2; i++) {
                    count++;
                }
            }
            return count;
        }
        """;

    [Fact]
    public async Task ACountedLoopWhoseCounterTheInnerLoopStartsAgainRunsOnce()
    {
        var found = Assert.Single(await C(CountedC));

        Assert.Equal(4, found.Span.Line);
        Assert.Equal(Severity.Error, found.Severity);
        Assert.Equal(Confidence.Certain, found.Confidence);
        Assert.Equal("`i` counts the loop on line 3, and the loop on line 4 inside it starts `i` again at 0, so when that loop finishes `i` is 2, and the " +
                     "step on line 3 makes it 3, which `i < 3` stops - so the loop on line 3 runs once instead of 3 times; give the inner loop a counter of " +
                     "its own, such as `j`", found.Message);
    }

    [Fact]
    public async Task ACountedLoopTheInnerLoopKeepsTakingBackNeverEnds()
    {
        var found = Assert.Single(await C(CountedC.Replace("i < 3", "i < 5", StringComparison.Ordinal)));

        Assert.Contains("which `i < 5` still lets through - so the inner loop takes `i` back to 0 each time and the loop on line 3 never ends", found.Message);
    }

    [Theory]
    [InlineData("for (int i = 0; i < 3; i++) {\n        for (int i = 0; i < 2; i++) {")]
    [InlineData("for (i = 0; i < 3; i++) {\n        for (j = 0; j < 2; j++) {")]
    [InlineData("for (i = 0; i < 3; i++) {\n        for (i = i + 1; i < 2; i++) {")]
    [InlineData("for (i = 0; i < 3; i++) {\n        while (i < 2) i++;\n        {")]
    public async Task AnInnerLoopWithItsOwnCounterOrCarryingOnFromTheOuterOneIsLeftAlone(string loops)
    {
        var code = """
            int rounds(void) {
                int i, j, count = 0;
                LOOPS
                        count++;
                    }
                }
                return count;
            }
            """.ReplaceLineEndings("\n").Replace("LOOPS", loops, StringComparison.Ordinal);

        var found = await C(code);

        Assert.True(found.Count == 0, Summary(found));
    }

    [Fact]
    public async Task AnInnerLoopUnderATestIsSaidWithoutWorkingOutHowTheOuterLoopEnds()
    {
        var code = CountedC.ReplaceLineEndings("\n").Replace("        for (i = 0; i < 2; i++) {", "        if (count == 0) for (i = 0; i < 2; i++) {", StringComparison.Ordinal);

        var found = Assert.Single(await C(code));

        Assert.Equal(Severity.Warning, found.Severity);
        Assert.Contains("so each time that loop finishes, the loop on line 3 carries on from the value it left in `i`, not from where it was", found.Message);
    }

    [Fact]
    public async Task AnotherLineThatGivesTheCounterAValueLeavesTheLoopsAlone()
    {
        var code = CountedC.ReplaceLineEndings("\n").Replace("            count++;\n        }\n", "            count++;\n        }\n        i = count;\n", StringComparison.Ordinal);

        var found = await C(code);

        Assert.True(found.Count == 0, Summary(found));
    }

    [Fact]
    public async Task JavaScriptVarIsOneVariableForTheWholeFunctionButLetIsNot()
    {
        const string code = """
            function rounds() {
              let count = 0;
              for (var i = 0; i < 3; i++) {
                for (var i = 0; i < 2; i++) {
                  count++;
                }
              }
              return count;
            }
            """;

        var found = Assert.Single(await JavaScript(code));
        Assert.Equal(4, found.Span.Line);
        Assert.Contains("runs once instead of 3 times", found.Message);

        var own = await JavaScript(code.Replace("var i", "let i", StringComparison.Ordinal));
        Assert.True(own.Count == 0, Summary(own));
    }

    [Fact]
    public async Task JavaCSharpAndGoCountersSharedByAnInnerLoopRunTheOuterLoopOnce()
    {
        const string java = """
            public class Shared {
                static int rounds() {
                    int i, count = 0;
                    for (i = 0; i < 3; i++) {
                        for (i = 0; i < 2; i++) {
                            count++;
                        }
                    }
                    return count;
                }
            }
            """;
        if (await Java(java) is { } javaFound) Assert.Equal(5, Assert.Single(javaFound).Span.Line);

        const string csharp = """
            class Sample
            {
                static int Rounds()
                {
                    int i, count = 0;
                    for (i = 0; i < 3; i++)
                    {
                        for (i = 0; i < 2; i++)
                        {
                            count++;
                        }
                    }
                    return count;
                }
            }
            """;
        var csharpFound = Assert.Single(await CSharp(csharp));
        Assert.Equal(8, csharpFound.Span.Line);
        Assert.Contains("runs once instead of 3 times", csharpFound.Message);

        const string go = """
            package main

            func rounds() int {
            	count := 0
            	var i int
            	for i = 0; i < 3; i++ {
            		for i = 0; i < 2; i++ {
            			count++
            		}
            	}
            	return count
            }

            func main() {
            	println(rounds())
            }
            """;
        if (await Go(go) is not { } goFound) return;
        Assert.Equal(7, Assert.Single(goFound).Span.Line);

        var own = await Go(go.Replace("for i = 0", "for i := 0", StringComparison.Ordinal));
        Assert.True(own is { Count: 0 }, Summary(own ?? []));
    }

    private const string Labels = """
        def labels(rows):
            found = []
            for row in rows:
                for row in row.split(","):
                    found.append(row)
                print(row)
            return found
        """;

    [Fact]
    public async Task APythonLineAfterTheInnerLoopReadsItsLastValueInPlaceOfTheItem()
    {
        if (await Python(Labels) is not { } found) return;

        var reading = Assert.Single(found);
        Assert.Equal(6, reading.Span.Line);
        Assert.Equal(Severity.Warning, reading.Severity);
        Assert.Equal("`row` is the item of the loop on line 3, and the loop on line 4 inside it gives `row` values of its own, so line 6 reads the inner " +
                     "loop's last `row` whenever that loop runs, not the item of the loop on line 3; give the inner loop's item a name of its own", reading.Message);
    }

    [Theory]
    [InlineData("        for row in row.split(\",\"):", "        for part in row.split(\",\"):")]
    [InlineData("        print(row)\n", "")]
    [InlineData("        print(row)\n", "        row = rows[0]\n        print(row)\n")]
    public async Task APythonItemNotReadAfterTheInnerLoopOrGivenItsOwnNameIsLeftAlone(string written, string instead)
    {
        if (await Python(Labels.ReplaceLineEndings("\n").Replace(written, instead, StringComparison.Ordinal)) is not { } found) return;

        Assert.True(found.Count == 0, Summary(found));
    }

    [Fact]
    public async Task JavaScriptConstItemsAreTheirOwnInEachLoop()
    {
        const string code = """
            function lastItems(rows) {
              const seen = [];
              for (const row of rows) {
                for (const row of [1, 2]) {
                  seen.push(row);
                }
                seen.push(row);
              }
              return seen;
            }
            """;

        var found = await JavaScript(code);

        Assert.True(found.Count == 0, Summary(found));
    }
}
