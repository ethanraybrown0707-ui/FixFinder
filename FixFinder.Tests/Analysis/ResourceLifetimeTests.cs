using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Resource ownership: a file a function opens is its own until it is closed or handed to other code. Left open on a way
/// out, it is never closed - which, for a writer, can mean what was written never reaches the file. Checked beside the
/// ways ownership legitimately moves on: returned, wrapped in another stream that is closed, or closed automatically.
/// </summary>
public class ResourceLifetimeTests(ITestOutputHelper output) : IDisposable
{
    private const string Rule = "analysis-resource-not-closed";

    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Java(string code)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;

        var path = Path.Combine(_temp.Path, code.Split("public class ")[1].Split(' ', '{')[0] + ".java");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Leaks(AbstractChecks.Run(await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java), new SourceText()));
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "files.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Leaks(AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText()));
    }

    private async Task<IReadOnlyList<AnalysisFinding>> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Program.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return Leaks(AbstractChecks.Run(await CSharpFrontend.ReadAsync([path]), new SourceText()));
    }

    private List<AnalysisFinding> Leaks(IEnumerable<AnalysisFinding> findings)
    {
        var leaks = findings.Where(f => f.CheckId == Rule).ToList();
        foreach (var leak in leaks) output.WriteLine($"line {leak.Span.Line} [{leak.Severity}]: {leak.Message}");
        return leaks;
    }

    private static string Summary(IEnumerable<AnalysisFinding> findings) => string.Join("; ", findings.Select(f => $"line {f.Span.Line}: {f.Message}"));

    private static void Says(string expected, AnalysisFinding finding) =>
        Assert.True(finding.Message.Contains(expected, StringComparison.Ordinal), $"expected \"{expected}\" in: {finding.Message}");

    private const string Report = """
        import java.io.FileWriter;
        import java.io.IOException;

        public class Report {
            public static void main(String[] args) throws IOException {
                FileWriter writer = new FileWriter("report.txt");
                writer.write("total: 42");
            }
        }
        """;

    /// <summary>The classic empty output file: the writer's buffer is never flushed, because the writer is never closed.</summary>
    [Fact]
    public async Task AWriterNeverClosedMayNeverWriteAnything()
    {
        if (await Java(Report) is not { } findings) return;

        var found = Assert.Single(findings);
        Assert.Equal(6, found.Span.Line);
        Assert.Equal(Severity.Warning, found.Severity);
        Says("`writer`, opened here, is still open when the function returns on line", found);
        Says("so what was written to it may never reach the file", found);
        Says("try-with-resources", found);
    }

    [Theory]
    [InlineData("writer.write(\"total: 42\");\n        writer.close();")]
    public async Task AWriterClosedBeforeTheMethodEndsIsFine(string closing)
    {
        if (await Java(Report.ReplaceLineEndings("\n").Replace("writer.write(\"total: 42\");", closing, StringComparison.Ordinal)) is not { } findings) return;

        Assert.True(findings.Count == 0, Summary(findings));
    }

    [Fact]
    public async Task TryWithResourcesClosesItOnEveryWayOut()
    {
        const string code = """
            import java.io.FileWriter;
            import java.io.IOException;

            public class Report {
                public static void main(String[] args) throws IOException {
                    try (FileWriter writer = new FileWriter("report.txt")) {
                        writer.write("total: 42");
                    }
                }
            }
            """;
        if (await Java(code) is not { } findings) return;

        Assert.True(findings.Count == 0, Summary(findings));
    }

    /// <summary>Closed at the end - but the early return leaves before it gets there.</summary>
    [Fact]
    public async Task AnEarlyReturnBeforeTheCloseLeavesItOpen()
    {
        const string code = """
            import java.io.BufferedReader;
            import java.io.FileReader;
            import java.io.IOException;

            public class FirstLine {
                static String first(String path) throws IOException {
                    BufferedReader reader = new BufferedReader(new FileReader(path));
                    String line = reader.readLine();
                    if (line == null) {
                        return "";
                    }
                    reader.close();
                    return line;
                }
            }
            """;
        if (await Java(code) is not { } findings) return;

        var found = Assert.Single(findings);
        Assert.Equal(7, found.Span.Line);
        Says("`reader`, opened here, is still open when the function returns on line 10", found);
        Says("so the file stays open until the program ends", found);
    }

    /// <summary>Returning the reader hands it to the caller, who owns it from then on.</summary>
    [Fact]
    public async Task AReaderReturnedBelongsToTheCaller()
    {
        const string code = """
            import java.io.BufferedReader;
            import java.io.FileReader;
            import java.io.IOException;

            public class Opener {
                static BufferedReader open(String path) throws IOException {
                    BufferedReader reader = new BufferedReader(new FileReader(path));
                    return reader;
                }
            }
            """;
        if (await Java(code) is not { } findings) return;

        Assert.True(findings.Count == 0, Summary(findings));
    }

    /// <summary>The BufferedReader wrapped around the FileReader owns it, and closing the wrapper closes both.</summary>
    [Fact]
    public async Task AStreamWrappedInAnotherIsClosedWithIt()
    {
        const string code = """
            import java.io.BufferedReader;
            import java.io.FileReader;
            import java.io.IOException;

            public class Wrapped {
                static String first(String path) throws IOException {
                    FileReader file = new FileReader(path);
                    BufferedReader reader = new BufferedReader(file);
                    String line = reader.readLine();
                    reader.close();
                    return line;
                }
            }
            """;
        if (await Java(code) is not { } findings) return;

        Assert.True(findings.Count == 0, Summary(findings));
    }

    [Fact]
    public async Task APythonFileOpenedInAFunctionAndNeverClosedIsReported()
    {
        const string code = """
            def read_marks(path):
                handle = open(path)
                return handle.read()
            """;
        if (await Python(code) is not { } findings) return;

        var found = Assert.Single(findings);
        Assert.Equal(2, found.Span.Line);
        Assert.Equal(Severity.Suggestion, found.Severity);
        Says("with open(...) as f:", found);
    }

    [Fact]
    public async Task APythonFileOpenedWithWithIsClosedForIt()
    {
        const string code = """
            def read_marks(path):
                with open(path) as handle:
                    return handle.read()
            """;
        if (await Python(code) is not { } findings) return;

        Assert.True(findings.Count == 0, Summary(findings));
    }

    [Fact]
    public async Task ACSharpWriterNeverDisposedIsReported()
    {
        const string code = """
            using System.IO;

            class Program
            {
                static void Main()
                {
                    var writer = new StreamWriter("out.txt");
                    writer.Write("total: 42");
                }
            }
            """;

        var found = Assert.Single(await CSharp(code));
        Assert.Equal(7, found.Span.Line);
        Says("Declare it with `using`", found);

        var disposed = await CSharp(code.Replace("var writer = new StreamWriter", "using var writer = new StreamWriter", StringComparison.Ordinal));
        Assert.True(disposed.Count == 0, Summary(disposed));
    }

    private const string OpenLog = """
        def open_log(path):
            return open(path, "a")


        def write_line(path, text):
            log = open_log(path)
            log.write(text)
        """;

    [Fact]
    public async Task AFileAHelperOpensAndGivesBackIsTheCallersToClose()
    {
        if (await Python(OpenLog) is not { } findings) return;

        var found = Assert.Single(findings);
        Assert.Equal(6, found.Span.Line);
        Assert.Equal(Severity.Suggestion, found.Severity);
        Says("`log`, opened here - `open_log` opens it on line 2 and gives it back - is still open when the function returns on line 7", found);
        Says("so what was written to it may never reach the file", found);
    }

    [Theory]
    [InlineData("    log = open_log(path)\n    log.write(text)", "    with open_log(path) as log:\n        log.write(text)")]
    [InlineData("    log.write(text)", "    log.write(text)\n    log.close()")]
    [InlineData("    log.write(text)", "    log.write(text)\n    return log")]
    public async Task AFileAHelperGivesBackThatTheCallerClosesOrHandsOnIsNotReported(string written, string closedOrHandedOn)
    {
        if (await Python(OpenLog.ReplaceLineEndings("\n").Replace(written, closedOrHandedOn, StringComparison.Ordinal)) is not { } findings) return;

        Assert.True(findings.Count == 0, Summary(findings));
    }

    [Fact]
    public async Task AHelperThatOnlySometimesGivesBackAFileItOpenedIsNotTakenToOpenOne()
    {
        const string code = """
            def open_log(path, wanted):
                if wanted:
                    return open(path, "a")
                return None


            def write_line(path, text):
                log = open_log(path, True)
                log.write(text)
            """;
        if (await Python(code) is not { } findings) return;

        Assert.True(findings.Count == 0, Summary(findings));
    }

    [Fact]
    public async Task AJavaReaderAStaticHelperOpensIsTheCallersToClose()
    {
        const string code = """
            import java.io.*;

            public class Logs {
                static BufferedReader openFile(String path) throws IOException {
                    return new BufferedReader(new FileReader(path));
                }

                static String firstLine(String path) throws IOException {
                    BufferedReader reader = openFile(path);
                    return reader.readLine();
                }
            }
            """;
        if (await Java(code) is not { } findings) return;

        var found = Assert.Single(findings);
        Assert.Equal(9, found.Span.Line);
        Says("`Logs.openFile` opens it on line 5 and gives it back", found);

        var closed = await Java(code.ReplaceLineEndings("\n").Replace("        BufferedReader reader = openFile(path);\n        return reader.readLine();",
            "        try (BufferedReader reader = openFile(path)) {\n            return reader.readLine();\n        }", StringComparison.Ordinal));
        Assert.True(closed is { Count: 0 }, Summary(closed ?? []));
    }

    [Fact]
    public async Task ACSharpReaderAStaticHelperOpensIsTheCallersToDispose()
    {
        const string code = """
            using System.IO;

            class Program
            {
                static StreamReader OpenMarks(string path)
                {
                    var reader = new StreamReader(path);
                    return reader;
                }

                static void Main()
                {
                    var marks = OpenMarks("marks.txt");
                    System.Console.WriteLine(marks.ReadLine());
                }
            }
            """;

        var found = Assert.Single(await CSharp(code));
        Assert.Equal(13, found.Span.Line);
        Says("`Program.OpenMarks` opens it on line 7 and gives it back", found);

        var disposed = await CSharp(code.Replace("var marks = OpenMarks", "using var marks = OpenMarks", StringComparison.Ordinal));
        Assert.True(disposed.Count == 0, Summary(disposed));
    }

    // ---- A throw that leaves the function with the file still open ----

    /// <summary>
    /// Run with Java 25, this program prints negative mark -1 and then saved: [] - the 60 and 70 written before the throw
    /// never reached the file, as the writer was never closed to send them.
    /// </summary>
    private const string SaveJava = """
        import java.io.FileWriter;
        import java.io.IOException;
        import java.io.PrintWriter;
        import java.nio.file.Files;
        import java.nio.file.Path;

        public class Report {
            static void save(String path, int[] marks) throws IOException {
                PrintWriter writer = new PrintWriter(new FileWriter(path));
                for (int mark : marks) {
                    if (mark < 0) throw new IllegalArgumentException("negative mark " + mark);
                    writer.println(mark);
                }
                writer.close();
            }

            public static void main(String[] args) throws IOException {
                try {
                    save("marks.txt", new int[] {60, 70, -1});
                } catch (IllegalArgumentException problem) {
                    System.out.println(problem.getMessage());
                }
                System.out.println("saved: [" + Files.readString(Path.of("marks.txt")).strip() + "]");
            }
        }
        """;

    [Fact]
    public async Task AJavaWriterAThrowLeavesOpenIsReported()
    {
        var findings = await Java(SaveJava);
        if (findings is null) return;

        var found = Assert.Single(findings);
        Assert.Equal(9, found.Span.Line);
        Says("is still open when line 11 throws `new IllegalArgumentException(\"negative mark \" + mark)` out of the function", found);
        Says("so what was written to it may never reach the file", found);
    }

    [Theory]
    [InlineData("try-with-resources", "        PrintWriter writer = new PrintWriter(new FileWriter(path));\n", "        try (PrintWriter writer = new PrintWriter(new FileWriter(path))) {\n", "        writer.close();\n", "        }\n")]
    [InlineData("a finally that closes", "        PrintWriter writer = new PrintWriter(new FileWriter(path));\n", "        PrintWriter writer = new PrintWriter(new FileWriter(path));\n        try {\n", "        writer.close();\n", "        } finally {\n            writer.close();\n        }\n")]
    [InlineData("System.exit in place of the throw", "            if (mark < 0) throw new IllegalArgumentException(\"negative mark \" + mark);\n", "            if (mark < 0) System.exit(1);\n", "", "")]
    public async Task AJavaWriterClosedOnEveryWayOutIsLeftAlone(string how, string from, string to, string closingFrom, string closingTo)
    {
        var code = SaveJava.ReplaceLineEndings("\n");
        Assert.Contains(from, code);
        Assert.Contains(closingFrom, code);
        code = code.Replace(from, to, StringComparison.Ordinal);
        if (closingFrom.Length > 0) code = code.Replace(closingFrom, closingTo, StringComparison.Ordinal);
        var findings = await Java(code);
        if (findings is null) return;

        Assert.True(findings.Count == 0, $"{how}: {Summary(findings)}");
    }

    /// <summary>
    /// Run with Python 3.13, the file is still empty inside the handler; CPython closes it - and so writes 60 and 70 to it -
    /// only once the handler ends and the traceback holding the function's variables goes.
    /// </summary>
    private const string SavePython = """
        def save(path, marks):
            out = open(path, "w")
            for mark in marks:
                if mark < 0:
                    raise ValueError(f"negative mark {mark}")
                out.write(f"{mark}\n")
            out.close()


        try:
            save("marks.txt", [60, 70, -1])
        except ValueError as problem:
            print(problem)
        """;

    [Fact]
    public async Task APythonFileARaiseLeavesOpenIsReported()
    {
        var findings = await Python(SavePython);
        if (findings is null) return;

        var found = Assert.Single(findings);
        Assert.Equal(2, found.Span.Line);
        Assert.Equal(Severity.Suggestion, found.Severity);
        Says("is still open when line 5 raises", found);
    }

    [Theory]
    [InlineData("a with block", "    out = open(path, \"w\")\n    for mark in marks:\n        if mark < 0:\n            raise ValueError(f\"negative mark {mark}\")\n        out.write(f\"{mark}\\n\")\n    out.close()\n",
        "    with open(path, \"w\") as out:\n        for mark in marks:\n            if mark < 0:\n                raise ValueError(f\"negative mark {mark}\")\n            out.write(f\"{mark}\\n\")\n")]
    [InlineData("closed before the raise", "            raise ValueError(f\"negative mark {mark}\")\n", "            out.close()\n            raise ValueError(f\"negative mark {mark}\")\n")]
    [InlineData("sys.exit in place of the raise", "            raise ValueError(f\"negative mark {mark}\")\n", "            sys.exit(1)\n")]
    [InlineData("an assert in place of the raise", "        if mark < 0:\n            raise ValueError(f\"negative mark {mark}\")\n", "        assert mark >= 0, \"negative mark\"\n")]
    public async Task APythonFileClosedOnEveryWayOutIsLeftAlone(string how, string from, string to)
    {
        var code = SavePython.ReplaceLineEndings("\n");
        Assert.Contains(from, code);
        code = (how.StartsWith("sys", StringComparison.Ordinal) ? "import sys\n\n\n" : "") + code.Replace(from, to, StringComparison.Ordinal);
        var findings = await Python(code);
        if (findings is null) return;

        Assert.True(findings.Count == 0, $"{how}: {Summary(findings)}");
    }

    /// <summary>
    /// Run with .NET 10, this prints negative mark -1 and then saved: [] - after a garbage collection and its finalizers too,
    /// as a StreamWriter not disposed never writes out what it holds.
    /// </summary>
    private const string SaveCSharp = """
        using System;
        using System.IO;

        class Program
        {
            static void Save(string path, int[] marks)
            {
                var writer = new StreamWriter(path);
                foreach (var mark in marks)
                {
                    if (mark < 0) throw new ArgumentException($"negative mark {mark}");
                    writer.WriteLine(mark);
                }
                writer.Close();
            }
        }
        """;

    [Fact]
    public async Task ACSharpWriterAThrowLeavesOpenIsReportedAndUsingLeavesItAlone()
    {
        var found = Assert.Single(await CSharp(SaveCSharp));
        Assert.Equal(8, found.Span.Line);
        Says("is still open when line 11 throws", found);

        var disposed = await CSharp(SaveCSharp.Replace("var writer = new StreamWriter", "using var writer = new StreamWriter", StringComparison.Ordinal));
        Assert.True(disposed.Count == 0, Summary(disposed));

        const string throwing = "            if (mark < 0) throw new ArgumentException($\"negative mark {mark}\");\n";
        Assert.Contains(throwing, SaveCSharp.ReplaceLineEndings("\n"));
        var closedFirst = await CSharp(SaveCSharp.ReplaceLineEndings("\n").Replace(throwing,
            "            if (mark < 0)\n            {\n                writer.Close();\n                throw new ArgumentException($\"negative mark {mark}\");\n            }\n", StringComparison.Ordinal));
        Assert.True(closedFirst.Count == 0, Summary(closedFirst));
    }

    // ---- Cleanup written as a test of what the variable holds, and files returned inside another object ----

    [Fact]
    public async Task APythonFileReturnedInsideAnObjectACallMakesIsHandedOn()
    {
        const string code = """
            class Proxy:
                def __init__(self, handle):
                    self.handle = handle


            def get_file(path):
                f = open(path, "rb")
                return Proxy(f)
            """;
        var handedOn = await Python(code);
        if (handedOn is null) return;
        Assert.True(handedOn.Count == 0, Summary(handedOn));

        var readAndLost = await Python(code.Replace("return Proxy(f)", "return f.read()", StringComparison.Ordinal));
        var found = Assert.Single(readAndLost!);
        Assert.Equal(7, found.Span.Line);
    }

    [Theory]
    [InlineData("is not", false)]
    [InlineData("is", true)]
    public async Task APythonFileClosedUnlessItIsStandardOutputIsLeftAloneAndTheOtherWayRoundIsNot(string test, bool leftOpen)
    {
        var code = $$"""
            import sys


            def copy(name):
                if name == "-":
                    target = sys.stdout
                else:
                    target = open(name + ".out", "w")
                target.write("done\n")
                if target {{test}} sys.stdout:
                    target.close()
            """;
        var findings = await Python(code);
        if (findings is null) return;

        if (!leftOpen) Assert.True(findings.Count == 0, Summary(findings));
        else Assert.Equal(8, Assert.Single(findings).Span.Line);
    }

    [Theory]
    [InlineData("is not None", false)]
    [InlineData("is None", true)]
    public async Task APythonFileAFinallyClosesWhenItIsNotNoneIsLeftAloneAndTheOtherWayRoundIsNot(string test, bool leftOpen)
    {
        var code = $$"""
            def first_line(path):
                f = None
                try:
                    f = open(path)
                    return f.readline()
                finally:
                    if f {{test}}:
                        f.close()
            """;
        var findings = await Python(code);
        if (findings is null) return;

        if (!leftOpen) Assert.True(findings.Count == 0, Summary(findings));
        else Assert.Equal(4, Assert.Single(findings).Span.Line);
    }

    /// <summary>The cleanup taught before try-with-resources: the writer starts as null and the finally block closes it if it was made.</summary>
    [Theory]
    [InlineData("!=", false)]
    [InlineData("==", true)]
    public async Task AJavaWriterAFinallyClosesWhenItIsNotNullIsLeftAloneAndTheOtherWayRoundIsNot(string test, bool leftOpen)
    {
        var code = $$"""
            import java.io.FileWriter;
            import java.io.IOException;

            public class Log {
                static void write(String path, String line) throws IOException {
                    FileWriter writer = null;
                    try {
                        writer = new FileWriter(path);
                        writer.write(line);
                    } finally {
                        if (writer {{test}} null) writer.close();
                    }
                }

                public static void main(String[] args) throws IOException {
                    write("log.txt", "started");
                }
            }
            """;
        var findings = await Java(code);
        if (findings is null) return;

        if (!leftOpen) Assert.True(findings.Count == 0, Summary(findings));
        else Assert.Equal(8, Assert.Single(findings).Span.Line);
    }

    [Theory]
    [InlineData("!=", false)]
    [InlineData("==", true)]
    public async Task ACSharpReaderAFinallyClosesWhenItIsNotNullIsLeftAloneAndTheOtherWayRoundIsNot(string test, bool leftOpen)
    {
        var code = $$"""
            using System.IO;

            class Program
            {
                static string FirstLine(string path)
                {
                    StreamReader reader = null;
                    try
                    {
                        reader = new StreamReader(path);
                        return reader.ReadLine();
                    }
                    finally
                    {
                        if (reader {{test}} null) reader.Close();
                    }
                }
            }
            """;
        var findings = await CSharp(code);

        if (!leftOpen) Assert.True(findings.Count == 0, Summary(findings));
        else Assert.Equal(10, Assert.Single(findings).Span.Line);
    }
}
