using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// A value nothing reads, and a total replaced each time round a loop instead of added to - each with programs it reports
/// and look-alikes it leaves alone. What a replaced total ends at was taken from runs: in Python 3.13 and Node.js, 3, 4 and 5
/// give 5 where += gives 12.
/// </summary>
public class UnusedValueTests : IDisposable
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

    private async Task<IReadOnlyList<AnalysisFinding>> JavaScript(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.js");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await JavaScriptFrontend.ReadAsync([path]), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Sample.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await CSharpFrontend.ReadAsync([path]), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>> Native(string code, string fileName)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await CFrontend.ReadAsync([path]), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Java(string code, string className)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Path.Combine(_temp.Path, className + ".java");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Go(string code)
    {
        var folder = Path.Combine(_temp.Path, "gomodule");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "main.go");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        if (GoFrontend.FindGo(path) is not { } go) return null;
        return AbstractChecks.Run(await GoFrontend.ReadAsync([path], go), new SourceText());
    }

    private static List<AnalysisFinding> NeverRead(IEnumerable<AnalysisFinding> findings) =>
        findings.Where(finding => finding.CheckId == "analysis-value-never-read").ToList();

    private static List<AnalysisFinding> Replaced(IEnumerable<AnalysisFinding> findings) =>
        findings.Where(finding => finding.CheckId == "analysis-total-replaced-each-time").ToList();

    // ---- A value nothing reads ----

    [Theory]
    [InlineData("    reduced = price * 0.9\n    return price\n", true)]
    [InlineData("    reduced = price * 0.9\n    return reduced\n", false)]
    [InlineData("    try:\n        number = int(price)\n    except ValueError:\n        return False\n    return True\n", false)]
    [InlineData("    doubled = price * 2\n    return [doubled for _ in range(3)]\n", false)]
    [InlineData("    width = price + 2\n    return f\"{price:{width}}\"\n", false)]
    [InlineData("    wanted = ValueError\n    try:\n        return int(price)\n    except wanted:\n        return 0\n", false)]
    [InlineData("    first = second = None\n    return price\n", false)]
    [InlineData("    _unused = price * 2\n    return price\n", false)]
    public async Task APythonValueNothingReadsIsReported(string body, bool reported)
    {
        if (await Python("def priced(price):\n" + body) is not { } findings) return;
        var unread = NeverRead(findings);

        Assert.Equal(reported, unread.Count == 1);
        if (reported)
        {
            Assert.Equal(2, unread[0].Span.Line);
            Assert.Equal(Severity.Warning, unread[0].Severity);
            Assert.Contains("`reduced` is given `price * 0.9` on line 2, and no line after it reads `reduced` before `priced` ends", unread[0].Message);
        }
    }

    [Fact]
    public async Task WhatACallGivesBackAndNothingReadsIsASuggestionThatSaysTheCallStillRuns()
    {
        if (await Python("def priced(price):\n    shown = str(price)\n    return price\n") is not { } findings) return;
        var unread = Assert.Single(NeverRead(findings));

        Assert.Equal(Severity.Suggestion, unread.Severity);
        Assert.Contains("what that call gives back is never used - the call itself still runs", unread.Message);
    }

    [Theory]
    [InlineData("    return len(items)\n", true)]
    [InlineData("    return seen\n", false)]
    public async Task AVariableOnlyEverAddedToIsReported(string ending, bool reported)
    {
        var code = "def counted(items):\n    seen = 0\n    for item in items:\n        seen += 1\n" + ending;
        if (await Python(code) is not { } findings) return;
        var unread = NeverRead(findings);

        Assert.Equal(reported, unread.Count == 1);
        if (reported)
        {
            Assert.Equal(4, unread[0].Span.Line);
            Assert.Contains("`seen` is worked out on line 4 (`seen += 1`), but the only lines that read it are the ones that give it its next value", unread[0].Message);
        }
    }

    [Theory]
    [InlineData("    const reduced = price * 0.9;\n    return price;\n", true)]
    [InlineData("    const reduced = price * 0.9;\n    return reduced;\n", false)]
    [InlineData("    const key = 'p' + price;\n    return { [key]: true };\n", false)]
    public async Task AJavaScriptValueNothingReadsIsReported(string body, bool reported)
    {
        var findings = await JavaScript("function priced(price) {\n" + body + "}\n\nconsole.log(priced(3));\n");

        Assert.Equal(reported, NeverRead(findings).Count == 1);
    }

    [Fact]
    public async Task AJavaValueNothingReadsIsReported()
    {
        const string code = """
            public class Prices {
                static int priced(int price) {
                    int reduced = price * 9 / 10;
                    return price;
                }

                public static void main(String[] args) {
                    System.out.println(priced(10));
                }
            }
            """;
        if (await Java(code, "Prices") is not { } findings) return;

        Assert.Equal(3, Assert.Single(NeverRead(findings)).Span.Line);
    }

    [Fact]
    public async Task ACSharpValueNothingReadsIsReported()
    {
        const string code = """
            static int Priced(int price)
            {
                int reduced = price * 9 / 10;
                return price;
            }

            System.Console.WriteLine(Priced(10));
            """;

        Assert.Equal(3, Assert.Single(NeverRead(await CSharp(code))).Span.Line);
    }

    [Theory]
    [InlineData("    int reduced = price * 9 / 10;\n    return price;\n", true)]
    [InlineData("    static int calls = 0;\n    calls = calls + 1;\n    return price;\n", false)]
    public async Task ACValueNothingReadsIsReportedButNotOneKeptBetweenCalls(string body, bool reported)
    {
        var findings = await Native("int priced(int price) {\n" + body + "}\n\nint main(void) {\n    return priced(3) == 3 ? 0 : 1;\n}\n", "prices.c");

        Assert.Equal(reported, NeverRead(findings).Count == 1);
    }

    [Fact]
    public async Task ACppLockGuardIsNotAValueNothingReads()
    {
        const string code = """
            #include <mutex>

            std::mutex gate;
            int counted = 0;

            void add() {
                std::lock_guard<std::mutex> guard(gate);
                counted = counted + 1;
            }

            int main() {
                add();
                return counted == 1 ? 0 : 1;
            }
            """;

        Assert.Empty(NeverRead(await Native(code, "counter.cpp")));
    }

    [Fact]
    public async Task AGoValueOnlyEverAddedToIsReported()
    {
        const string code = """
            package main

            import "fmt"

            func priced(price int) int {
            	reduced := price * 9 / 10
            	reduced = reduced + 1
            	return price
            }

            func main() {
            	fmt.Println(priced(10))
            }
            """;
        if (await Go(code) is not { } findings) return;

        Assert.Equal(6, Assert.Single(NeverRead(findings)).Span.Line);
    }

    [Fact]
    public async Task WhatARefOrOutParameterOrAReferenceIsGivenIsReadByTheCaller()
    {
        const string csharp = """
            class Sample
            {
                static bool TrySplit(string text, out string left)
                {
                    left = text;
                    return true;
                }

                static void Grow(ref int n) { n += 2; }
            }
            """;
        var found = NeverRead(await CSharp(csharp));
        Assert.True(found.Count == 0, string.Join("; ", found.Select(finding => $"line {finding.Span.Line}: {finding.Message}")));

        const string cpp = """
            void grow(int &n) {
                n += 2;
            }
            """;
        var native = NeverRead(await Native(cpp, "grow.cpp"));
        Assert.True(native.Count == 0, string.Join("; ", native.Select(finding => $"line {finding.Span.Line}: {finding.Message}")));
    }

    // ---- A total replaced each time round instead of added to ----

    [Theory]
    [InlineData("        total = price\n", true)]
    [InlineData("        total += price\n", false)]
    [InlineData("        total = total + price\n", false)]
    [InlineData("        if price > 0:\n            total = price\n", false)]
    [InlineData("        total = price\n        if price > 10:\n            break\n", false)]
    [InlineData("        if price > total:\n            total = price\n", false)]
    public async Task APythonTotalReplacedEachTimeRoundIsReported(string loopBody, bool reported)
    {
        var code = "def order_total(prices):\n    total = 0\n    for price in prices:\n" + loopBody + "    return total\n";
        if (await Python(code) is not { } findings) return;
        var replaced = Replaced(findings);

        Assert.Equal(reported, replaced.Count == 1);
        if (reported)
        {
            Assert.Equal(4, replaced[0].Span.Line);
            Assert.Contains("`total` starts at 0 on line 2, and each time round the loop on line 3, line 4 gives it `price` without using the value it had", replaced[0].Message);
            Assert.Contains("(0 when the loop never runs)", replaced[0].Message);
            Assert.EndsWith("`total += price` keeps every one", replaced[0].Message);
        }
    }

    [Fact]
    public async Task AVariableKeptAsTheLastOneSeenIsNotATotal()
    {
        const string code = "def last_price(prices):\n    last = None\n    for price in prices:\n        last = price\n    return last\n";
        if (await Python(code) is not { } findings) return;

        Assert.Empty(Replaced(findings));
    }

    [Fact]
    public async Task AJavaScriptTotalReplacedEachTimeRoundIsReported()
    {
        const string code = """
            function orderTotal(prices) {
                let total = 0;
                for (const price of prices) {
                    total = price;
                }
                return total;
            }

            console.log(orderTotal([3, 4, 5]));
            """;

        Assert.Equal(4, Assert.Single(Replaced(await JavaScript(code))).Span.Line);
    }

    [Fact]
    public async Task ACTotalReplacedEachTimeRoundIsReported()
    {
        const string code = """
            int order_total(const int *prices, int count) {
                int total = 0;
                for (int i = 0; i < count; i++) {
                    total = prices[i];
                }
                return total;
            }

            int main(void) {
                int prices[] = {3, 4, 5};
                return order_total(prices, 3);
            }
            """;
        var replaced = Assert.Single(Replaced(await Native(code, "totals.c")));

        Assert.Equal(4, replaced.Span.Line);
        Assert.EndsWith("`total += prices[i]` keeps every one", replaced.Message);
    }

    [Fact]
    public async Task APositionASearchMovesOnByAnInnerLoopIsKeptOnPurposeAndLeftAlone()
    {
        // TheAlgorithms' strings/duval.cpp: ans keeps the start of the last stretch the search looked at, which is its answer.
        const string code = """
            #include <string>

            size_t duval(const std::string &s) {
                size_t n = s.size();
                size_t i = 0, ans = 0;
                while (i < n) {
                    ans = i;
                    size_t j = i + 1, k = i;
                    while (j < (n + n) && s[j % n] >= s[k % n]) {
                        if (s[k % n] < s[j % n]) {
                            k = i;
                        } else {
                            k++;
                        }
                        j++;
                    }
                    while (i <= k) {
                        i += j - k;
                    }
                }
                return ans;
            }
            """;
        Assert.Empty(Replaced(await Native(code, "duval.cpp")));
    }

    [Fact]
    public async Task AJavaTotalReplacedEachTimeRoundIsReported()
    {
        const string code = """
            public class Totals {
                static int orderTotal(int[] prices) {
                    int total = 0;
                    for (int price : prices) {
                        total = price;
                    }
                    return total;
                }

                public static void main(String[] args) {
                    System.out.println(orderTotal(new int[] {3, 4, 5}));
                }
            }
            """;
        if (await Java(code, "Totals") is not { } findings) return;

        Assert.Equal(5, Assert.Single(Replaced(findings)).Span.Line);
    }

    [Fact]
    public async Task ACSharpTotalReplacedEachTimeRoundIsReported()
    {
        const string code = """
            static int OrderTotal(int[] prices)
            {
                int total = 0;
                foreach (int price in prices)
                {
                    total = price;
                }
                return total;
            }

            System.Console.WriteLine(OrderTotal(new[] { 3, 4, 5 }));
            """;

        Assert.Equal(6, Assert.Single(Replaced(await CSharp(code))).Span.Line);
    }

    [Fact]
    public async Task AGoTotalReplacedEachTimeRoundIsReported()
    {
        const string code = """
            package main

            import "fmt"

            func orderTotal(prices []int) int {
            	total := 0
            	for _, price := range prices {
            		total = price
            	}
            	return total
            }

            func main() {
            	fmt.Println(orderTotal([]int{3, 4, 5}))
            }
            """;
        if (await Go(code) is not { } findings) return;

        Assert.Equal(8, Assert.Single(Replaced(findings)).Span.Line);
    }
}
