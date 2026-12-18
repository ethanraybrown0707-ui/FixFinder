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
}
