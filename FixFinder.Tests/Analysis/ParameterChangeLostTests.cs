using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// A parameter given a new value nothing in the function reads after, so the caller's variable keeps its value - said with
/// the caller that reads it after the call. What the programs do was taken from runs: the swap programs print 1 2 in C
/// (gcc 13.2), Java 25 and Python 3.13, the Python one with tidy prints ' Ann ' with its spaces still on, and the reset
/// programs print 4 in Node.js, Go and C#.
/// </summary>
public class ParameterChangeLostTests : IDisposable
{
    private const string Rule = "analysis-parameter-change-lost";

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
        return Lost(AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText()));
    }

    private async Task<List<AnalysisFinding>> JavaScript(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.js");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Lost(AbstractChecks.Run(await JavaScriptFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Sample.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Lost(AbstractChecks.Run(await CSharpFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>> Native(string code, string fileName = "sample.c")
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Lost(AbstractChecks.Run(await CFrontend.ReadAsync([path]), new SourceText()));
    }

    private async Task<List<AnalysisFinding>?> Java(string code, string className)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Path.Combine(_temp.Path, className + ".java");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Lost(AbstractChecks.Run(await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java), new SourceText()));
    }

    private async Task<List<AnalysisFinding>?> Go(string code)
    {
        var folder = Path.Combine(_temp.Path, "gomodule");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "main.go");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        if (GoFrontend.FindGo(path) is not { } go) return null;
        return Lost(AbstractChecks.Run(await GoFrontend.ReadAsync([path], go), new SourceText()));
    }

    private static List<AnalysisFinding> Lost(IEnumerable<AnalysisFinding> findings) => findings.Where(finding => finding.CheckId == Rule).ToList();

    private static string Summary(IEnumerable<AnalysisFinding> findings) => string.Join("; ", findings.Select(finding => $"line {finding.Span.Line}: {finding.Message}"));

    private const string CSwap = """
        #include <stdio.h>

        void swap(int a, int b) {
            int held = a;
            a = b;
            b = held;
        }

        int main(void) {
            int x = 1, y = 2;
            swap(x, y);
            printf("%d %d\n", x, y);
            return 0;
        }
        """;

    [Fact]
    public async Task ACSwapOfItsOwnCopiesIsSaidWithTheCallerThatReadsItsVariables()
    {
        var found = await Native(CSwap);

        Assert.Equal([5, 6], found.Select(finding => finding.Span.Line).Order());
        var first = found.Single(finding => finding.Span.Line == 5);
        Assert.Equal(Severity.Warning, first.Severity);
        Assert.Equal(Confidence.Likely, first.Confidence);
        Assert.Equal("`a` holds a copy of what the caller of `swap` passes, so giving it `b` on line 5 changes nothing outside `swap`, and no line of " +
                     "`swap` reads it after: `swap(x, y)` on line 11 leaves the caller's `x` as it was, and line 12 reads it after the call; to change the " +
                     "caller's variable, have `swap` take `int *a`, give `*a` the value, and pass `&x`", first.Message);
        Assert.Contains("leaves the caller's `y` as it was", found.Single(finding => finding.Span.Line == 6).Message);
    }

    [Fact]
    public async Task ACppParameterTakenByValueIsSaidAndOneTakenByReferenceIsNot()
    {
        var byValue = await Native(CSwap.Replace("#include <stdio.h>", "#include <cstdio>"), "swap.cpp");
        Assert.Equal(2, byValue.Count);
        Assert.EndsWith("have `swap` take `int &a`, so `a` is the caller's variable", byValue.Single(finding => finding.Span.Line == 5).Message);

        var byReference = await Native(CSwap.Replace("#include <stdio.h>", "#include <cstdio>").Replace("void swap(int a, int b)", "void swap(int &a, int &b)"),
            "swapped.cpp");
        Assert.True(byReference.Count == 0, Summary(byReference));
    }

    [Fact]
    public async Task AJavaSwapIsSaidWithReturnAsTheWayBack()
    {
        var found = await Java("""
            public class Swap {
                static void swap(int a, int b) {
                    int held = a;
                    a = b;
                    b = held;
                }

                public static void main(String[] args) {
                    int x = 1, y = 2;
                    swap(x, y);
                    System.out.println(x + " " + y);
                }
            }
            """, "Swap");
        if (found is null) return;

        var first = found.Single(finding => finding.Span.Line == 4);
        Assert.Contains("`swap(x, y)` on line 10 leaves the caller's `x` as it was, and line 11 reads it after the call", first.Message);
        Assert.EndsWith("give the new value back with return and assign it there", first.Message);
    }

    [Fact]
    public async Task APythonParameterGivenWhatACallGivesBackIsSaid()
    {
        var found = await Python("""
            def tidy(text):
                text = text.strip()


            name = " Ann "
            tidy(name)
            print(repr(name))
            """);
        if (found is null) return;

        var lost = Assert.Single(found);
        Assert.Equal(2, lost.Span.Line);
        Assert.Equal("`text` holds a copy of what the caller of `tidy` passes, so giving it `text.strip()` on line 2 changes nothing outside `tidy`, and " +
                     "no line of `tidy` reads it after: `tidy(name)` on line 6 leaves the caller's `name` as it was, and line 7 reads it after the call; to " +
                     "change the caller's variable, give the new value back with return and assign it there", lost.Message);
    }

    [Fact]
    public async Task JavaScriptGoAndCSharpSayTheirOwnWayBack()
    {
        var script = await JavaScript("function reset(count) {\n    count = 0;\n}\n\nlet clicks = 4;\nreset(clicks);\nconsole.log(clicks);\n");
        Assert.Contains("`reset(clicks)` on line 6 leaves the caller's `clicks` as it was, and line 7 reads it after the call", Assert.Single(script).Message);

        var sharp = await CSharp("""
            class Program
            {
                static void Reset(int count)
                {
                    count = 0;
                }

                static void Main()
                {
                    int clicks = 4;
                    Reset(clicks);
                    System.Console.WriteLine(clicks);
                }
            }
            """);
        Assert.EndsWith("or make the parameter `ref`", Assert.Single(sharp).Message);

        var go = await Go("""
            package main

            import "fmt"

            func reset(count int) {
            	count = 0
            }

            func main() {
            	clicks := 4
            	reset(clicks)
            	fmt.Println(clicks)
            }
            """);
        if (go is null) return;
        Assert.EndsWith("or take a pointer", Assert.Single(go).Message);
    }

    [Fact]
    public async Task WithoutACallerThatReadsItsVariableTheChangeIsSaidWithoutOne()
    {
        var found = await Native("""
            #include <stdio.h>

            void reset(int count) {
                count = 0;
            }

            int main(void) {
                int clicks = 4;
                reset(clicks);
                clicks = 7;
                printf("%d\n", clicks);
                return 0;
            }
            """);

        var lost = Assert.Single(found);
        Assert.DoesNotContain("leaves the caller's", lost.Message);
        Assert.Contains("no line of `reset` reads it after; to change the caller's variable", lost.Message);
    }

    [Theory]
    [InlineData("a parameter read after it is given its value", "int scaled(int price) {\n    price = price * 2;\n    return price;\n}\n")]
    [InlineData("a C++ reference", "void reset(int &count) {\n    count = 0;\n}\n")]
    [InlineData("a pointer's target", "void reset(int *count) {\n    *count = 0;\n}\n")]
    public async Task LookAlikesAreLeftAlone(string why, string function)
    {
        var found = await Native($"{function}\nint main() {{\n    return 0;\n}}\n", "sample.cpp");
        Assert.True(found.Count == 0, $"{why}: {Summary(found)}");
    }

    [Fact]
    public async Task ACSharpRefParameterIsLeftAlone()
    {
        var found = await CSharp("""
            class Program
            {
                static void Reset(ref int count)
                {
                    count = 0;
                }
            }
            """);
        Assert.True(found.Count == 0, Summary(found));
    }

    [Fact]
    public async Task APointerHandedToACallThatChangesWhatItPointsToAndGivesItBackIsLeftAlone()
    {
        // TheAlgorithms' C stack: shrink_array changes the stack through the pointer and gives back the same pointer.
        var found = await Native("""
            #include <stdlib.h>

            typedef struct { int capacity; int *items; } Stack;

            Stack *shrink(Stack *stack, int capacity) {
                free(stack->items);
                stack->items = malloc(sizeof(int) * (capacity / 2));
                stack->capacity = capacity / 2;
                return stack;
            }

            int pop(Stack *stack) {
                stack = shrink(stack, stack->capacity);
                return 0;
            }
            """);
        Assert.True(found.Count == 0, Summary(found));
    }

    [Fact]
    public async Task AParameterGivenNullToLetGoOfWhatItRefersToIsLeftAlone()
    {
        var found = await JavaScript("function finish(callback) {\n    callback();\n    callback = null;\n}\n\nfinish(() => console.log(\"done\"));\n");
        Assert.True(found.Count == 0, Summary(found));
    }
}
