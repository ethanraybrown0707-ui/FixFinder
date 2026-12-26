using System.Text;
using System.Text.Json;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Reads Python files into the IR with Python's own parser, run by the program's own interpreter.</summary>
public static class PythonFrontend
{
    /// <summary>How long Python's ast may take on a course program; files that hold more are given longer, <see cref="ReaderRuns.TimeFor"/>.</summary>
    private static readonly TimeSpan ShortestParseTime = TimeSpan.FromSeconds(30);

    public static string? FindInterpreter() => TargetFactory.FindOnPath("python") ?? TargetFactory.FindOnPath("py");

    public static async Task<IrProgram> ReadAsync(IReadOnlyList<string> files, string interpreter, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-analysis");
        var id = Guid.NewGuid().ToString("N");
        var script = Path.Combine(folder, $"ast-{id}.py");
        var output = Path.Combine(folder, $"ast-{id}.json");
        var listing = Path.Combine(folder, $"ast-{id}.files");

        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(script, PythonAstScript.Source, new UTF8Encoding(false), cancellationToken);
            await File.WriteAllLinesAsync(listing, files, new UTF8Encoding(false), cancellationToken);

            var allowed = ReaderRuns.TimeFor(files, ShortestParseTime);
            var run = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = interpreter,
                Arguments = $"-X utf8 \"{script}\" \"{output}\" \"{listing}\"",
                WorkingDirectory = Path.GetDirectoryName(files[0]) ?? folder,
                Timeout = allowed,
            }, cancellationToken);

            if (!File.Exists(output))
                return Unread(files, ReaderRuns.WhyNothingWritten("Python could not read the program", run, allowed));

            using var document = await ReaderRuns.ReadJsonAsync(output, cancellationToken);
            return Read(document.RootElement);
        }
        finally
        {
            TryDelete(script);
            TryDelete(output);
            TryDelete(listing);
        }
    }

    private static IrProgram Read(JsonElement root)
    {
        var files = new List<string>();
        var functions = new List<IrFunction>();
        var classes = new List<IrClass>();
        var problems = new List<string>();

        foreach (var entry in root.GetProperty("files").EnumerateArray())
        {
            var path = entry.GetProperty("path").GetString() ?? "";
            files.Add(path);

            if (entry.TryGetProperty("problem", out var problem))
            {
                problems.Add($"{Path.GetFileName(path)}: {problem.GetString()}");
                continue;
            }

            var reader = new PythonAstReader(path);
            var (moduleFunctions, moduleClasses) = reader.ReadModule(entry.GetProperty("tree"));
            functions.AddRange(moduleFunctions);
            classes.AddRange(moduleClasses);
            problems.AddRange(reader.Problems);
        }

        return ProgramStops.Lower(new IrProgram(SourceLanguage.Python, files, classes, functions, problems));
    }

    private static IrProgram Unread(IReadOnlyList<string> files, string problem) =>
        new(SourceLanguage.Python, files, [], [], [problem]) { NotRead = problem };

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
