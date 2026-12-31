using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Tests;

/// <summary>
/// A reader left open keeps a file open only where it reads one: new BufferedReader(new InputStreamReader(System.in)), a Scanner of a text
/// and a StreamReader of memory keep none, and one handed what another part of the program opened is not the one to close it.
/// </summary>
public class WhatAReaderReadsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Theory]
    [InlineData("Opens.java", """
        import java.io.*;
        import java.net.*;
        import java.util.*;

        public class Opens {
            static String typed() throws IOException {
                BufferedReader keyboard = new BufferedReader(new InputStreamReader(System.in));
                return keyboard.readLine();
            }

            static int words(String text) {
                Scanner words = new Scanner(text);
                int many = 0;
                while (words.hasNext()) { words.next(); many++; }
                return many;
            }

            static String first(String text) throws IOException {
                BufferedReader lines = new BufferedReader(new StringReader(text));
                return lines.readLine();
            }

            static String trace(Exception problem) {
                StringWriter written = new StringWriter();
                PrintWriter to = new PrintWriter(written);
                problem.printStackTrace(to);
                return written.toString();
            }

            static byte[] bytes(Object kept) throws IOException {
                ByteArrayOutputStream bytes = new ByteArrayOutputStream();
                ObjectOutputStream to = new ObjectOutputStream(bytes);
                to.writeObject(kept);
                return bytes.toByteArray();
            }

            static String over(HttpURLConnection connection) throws IOException {
                BufferedReader reader = new BufferedReader(new InputStreamReader(connection.getInputStream()));
                return reader.readLine();
            }

            static String handed(InputStream given) throws IOException {
                BufferedReader reader = new BufferedReader(new InputStreamReader(given));
                return reader.readLine();
            }

            static void print(int[] marks) {
                PrintWriter out = new PrintWriter(System.out);
                for (int mark : marks) out.println(mark);
                out.flush();
            }

            static String file(String path) throws IOException {
                BufferedReader reader = new BufferedReader(new FileReader(path));
                return reader.readLine();
            }

            static String scanned(File file) throws IOException {
                Scanner lines = new Scanner(file);
                return lines.nextLine();
            }

            static String named() throws IOException {
                Scanner lines = new Scanner(new File("marks.txt"));
                return lines.nextLine();
            }
        }
        class More {
            static String round(String path) throws IOException {
                FileReader file = new FileReader(path);
                BufferedReader reader = new BufferedReader(file);
                return reader.readLine();
            }
            static void write(String path) throws IOException {
                PrintWriter out = new PrintWriter(path);
                out.println("mark");
            }
            static void twice(String path) throws IOException {
                PrintWriter out = new PrintWriter(new BufferedWriter(new FileWriter(path)));
                out.println("mark");
            }
            static String after() throws IOException {
                BufferedReader keyboard = new BufferedReader(new InputStreamReader(System.in));
                keyboard.close();
                return keyboard.readLine();
            }
        }
        """, "54 59 64 71 75 79")]
    [InlineData("Opens.cs", """
        using System;
        using System.IO;
        using System.Net.Http;
        using System.Text;

        class Opens
        {
            private readonly string _path = "marks.txt";
            static string Text(string text) { var bytes = new MemoryStream(Encoding.UTF8.GetBytes(text)); var reader = new StreamReader(bytes); return reader.ReadToEnd(); }
            static string Over(Stream given) { var reader = new StreamReader(given); return reader.ReadToEnd(); }
            static string Typed() { var reader = new StreamReader(Console.OpenStandardInput()); return reader.ReadToEnd(); }
            static string Named(string path) { var reader = new StreamReader(path); return reader.ReadToEnd(); }
            static string Written() { var reader = new StreamReader("marks.txt"); return reader.ReadToEnd(); }
            string Kept() { var reader = new StreamReader(_path); return reader.ReadToEnd(); }
            static string Joined(string folder) { var reader = new StreamReader(Path.Combine(folder, "a.txt")); return reader.ReadToEnd(); }
            static string Round(string path) { var file = new FileStream(path, FileMode.Open); var reader = new StreamReader(file); return reader.ReadToEnd(); }
            static string Opened(string path) { var reader = new StreamReader(File.OpenRead(path)); return reader.ReadToEnd(); }
        }
        """, "12 13 14 15 16 17")]
    public async Task OnlyAReaderOfAFileIsSaidToKeepOneOpen(string file, string code, string lines)
    {
        if (await FoundIn(file, code) is not { } found) return;

        Assert.Equal(lines, string.Join(' ', found.Where(finding => finding.CheckId == "analysis-resource-not-closed").Select(finding => finding.Span.Line).Order()));
    }

    /// <summary>One that reads the keyboard still cannot be read from once it is closed: Java's says Stream closed.</summary>
    [Fact]
    public async Task AReaderOfTheKeyboardIsStillClosedOnceItIsClosed()
    {
        if (await FoundIn("After.java", """
            import java.io.*;

            class After {
                static String after() throws IOException {
                    BufferedReader keyboard = new BufferedReader(new InputStreamReader(System.in));
                    keyboard.close();
                    return keyboard.readLine();
                }
            }
            """) is not { } found) return;

        var used = Assert.Single(found);
        Assert.Equal(("analysis-used-after-close", 7), (used.CheckId, used.Span.Line));
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> FoundIn(string file, string code)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        IrProgram program;
        if (file.EndsWith(".cs", StringComparison.Ordinal)) program = await CSharpFrontend.ReadAsync([path]);
        else if (JavaFrontend.FindTools() is { } tools) program = await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java);
        else return null;

        Assert.Empty(program.Problems);
        return AbstractChecks.Run(program, new SourceText());
    }
}
