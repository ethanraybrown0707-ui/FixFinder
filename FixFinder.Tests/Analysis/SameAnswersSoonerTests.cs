using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;

namespace FixFinder.Tests;

/// <summary>
/// The analyses and measures give the answers they always gave, sooner: which function a line is in, looked up in each
/// program's functions kept by file, is the function a scan of every function finds; the names a function declares,
/// worked out once for each function, still keep a call to a name the function gave a value of its own from being
/// followed; and each distinct name, read once, finds the same first name of each kind of sensitive data or security.
/// </summary>
public class SameAnswersSoonerTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>How CallGraph.FunctionAt found the function before it kept each program's functions by file: every function compared, every time.</summary>
    private static IrFunction? ScanningEveryFunction(IrProgram program, string file, int line)
    {
        bool InFile(IrFunction function) => string.Equals(Path.GetFullPath(function.Span.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);

        var inFile = program.AllFunctions.Where(InFile).ToList();
        var holding = inFile.Where(function => function.Name != IrFunction.ModuleBody && function.Span.Line <= line && line <= CallGraph.LastLine(function))
            .OrderBy(function => function.Span.Line == line).ThenByDescending(function => function.Span.Line).FirstOrDefault();

        return holding ?? inFile.FirstOrDefault(function => function.Name == IrFunction.ModuleBody);
    }

    /// <summary>Every line of each file, from before its first to past its last, and each file's name in capitals too, finds the same function both ways.</summary>
    private static void EveryLineFindsTheSameFunction(IrProgram program, IReadOnlyList<string> files, int lastLine)
    {
        foreach (var file in files.Concat(files.Select(file => Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileName(file).ToUpperInvariant()))))
        {
            for (var line = 0; line <= lastLine + 2; line++)
                Assert.Same(ScanningEveryFunction(program, file, line), CallGraph.FunctionAt(program, file, line));
        }
    }

    private async Task<string> WrittenAsync(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return path;
    }

    /// <summary>
    /// Two files of JavaScript - a function inside a function, an arrow function written on the line of the function holding
    /// it, code at the top of each file - and a file the program does not hold.
    /// </summary>
    [Fact]
    public async Task EveryLineOfAJavaScriptProgramIsInTheFunctionAScanFinds()
    {
        var shapes = await WrittenAsync("shapes.js", """
            function area(width, height) {
                function half(value) {
                    return value / 2;
                }
                return half(width * height);
            }

            const double = (value) => value * 2;
            const sizes = [1, 2, 3].map((size) => area(size, double(size)));
            console.log(sizes);
            """);
        var report = await WrittenAsync("report.js", """
            function summary(rows) { return rows.filter((row) => row.length > 0).length; }

            function heading(title) {
                const shout = (text) => text.toUpperCase();
                return shout(title);
            }

            console.log(summary([[1], []]), heading("marks"));
            """);
        var program = await JavaScriptFrontend.ReadAsync([shapes, report]);

        EveryLineFindsTheSameFunction(program, [shapes, report, Path.Combine(_temp.Path, "elsewhere.js")], lastLine: 10);
    }

    /// <summary>A C# class with methods, a local function and a lambda, and a second class in the same file.</summary>
    [Fact]
    public async Task EveryLineOfACSharpProgramIsInTheFunctionAScanFinds()
    {
        var path = await WrittenAsync("Marks.cs", """
            using System;
            using System.Linq;

            static class Marks
            {
                public static double Average(int[] marks)
                {
                    int Total() => marks.Sum();
                    return (double)Total() / marks.Length;
                }

                public static int Highest(int[] marks) => marks.Max();
            }

            class Program
            {
                static void Main()
                {
                    Func<int, int> twice = mark => mark * 2;
                    Console.WriteLine(Marks.Average([70, 80]) + twice(Marks.Highest([1, 2])));
                }
            }
            """);
        var program = await CSharpFrontend.ReadAsync([path]);

        EveryLineFindsTheSameFunction(program, [path], lastLine: 22);
    }

    [Fact]
    public async Task EveryLineOfAPythonProgramIsInTheFunctionAScanFinds()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = await WrittenAsync("grades.py", """
            def average(marks):
                def total():
                    return sum(marks)
                return total() / len(marks)


            class Course:
                def __init__(self, marks):
                    self.marks = marks

                def best(self):
                    return max(self.marks, key=lambda mark: mark)


            print(average([70, 80]), Course([1, 2]).best())
            """);
        var program = await PythonFrontend.ReadAsync([path], python);

        EveryLineFindsTheSameFunction(program, [path], lastLine: 15);
    }

    /// <summary>
    /// safe gives run a value of its own, so its call is to print, not to the program's run; unsafe's call is to the
    /// program's run, which hands what it is given to os.system. Only unsafe's call is injection - in a program where
    /// both functions are followed one after the other with their own names.
    /// </summary>
    [Fact]
    public async Task ANameAFunctionGaveAValueOfItsOwnIsNotFollowedToTheProgramsFunction()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = await WrittenAsync("commands.py", """
            import os


            def run(command):
                os.system(command)


            def safe():
                run = print
                run(input("Name: "))


            def unsafe():
                run(input("Command: "))


            safe()
            unsafe()
            """);
        var findings = AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText());

        var injection = Assert.Single(findings, finding => finding.CheckId == Taint.CommandRule);
        Assert.Equal(14, injection.Span.Line);
    }

    /// <summary>
    /// price is read four times and salary once, after it: money is said with price, the first. get_access_token holds access
    /// and token one after the other, a token; access_the_token holds them apart, and is not.
    /// </summary>
    [Fact]
    public async Task ANameMetAgainSaysNoMoreThanItDidTheFirstTime()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = await WrittenAsync("settle.py", """
            def settle(price, rows):
                total = price * 2
                salary = rows[0]
                print(price, salary, price)
                given = access_the_token(total)
                return get_access_token(price, given)
            """);
        var program = await PythonFrontend.ReadAsync([path], python);
        var settle = program.AllFunctions.Single(function => function.Name == "settle");

        Assert.Equal([new SensitiveKind("money", "price")], Sensitivity.NamedIn(settle));
        Assert.Equal([new SensitiveKind("tokens", "get_access_token")], Sensitivity.SecurityNamedIn(settle));
    }
}
