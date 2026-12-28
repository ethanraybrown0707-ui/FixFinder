using System.Text;
using System.Text.Json;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Analysis.Profiling;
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
        IrProgram? program = null;
        var why = await ParseAsync(files, interpreter, "", async output =>
        {
            using var document = await ReaderRuns.ReadJsonAsync(output, cancellationToken);
            program = Read(document.RootElement);
        }, StageClock.None, "", null, cancellationToken);
        return program ?? Unread(files, why ?? "");
    }

    /// <summary>
    /// Reads parts of a file too large to read whole, each into a program of its own, its lines given the numbers they have in
    /// the file by <paramref name="partOf"/>. Each part is said with the problem, if any, that kept it from being read: Python
    /// could not run, or the part could not be parsed - by the name of Python's own error for it.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, IrProgram>> ReadPartsAsync(IReadOnlyList<string> partFiles, string interpreter,
        Func<string, (string File, Func<int, int, int> FileLineOf)> partOf, StageClock stages, string partNumbers, CancellationToken cancellationToken = default)
    {
        var programs = new Dictionary<string, IrProgram>(StringComparer.OrdinalIgnoreCase);
        var why = await ParseAsync(partFiles, interpreter, " a-line-each", async output =>
        {
            using (stages.Time(PartitionedAnalysis.Stages.IntoAxiomsForm, PartitionedAnalysis.Stages.ReadingInParts, partNumbers))
            {
                await ReaderRuns.ReadEachLineAsync(output, entry =>
                {
                    var path = Path.GetFullPath(entry.GetProperty("path").GetString() ?? "");
                    var (file, fileLineOf) = partOf(path);
                    var (functions, classes, problems) = ReadEntry(entry, file, fileLineOf);
                    programs[path] = ProgramStops.Lower(new IrProgram(SourceLanguage.Python, [file], classes, functions, problems));
                }, cancellationToken);
            }
        }, stages, PartitionedAnalysis.Stages.PythonsParser, partNumbers, cancellationToken);

        if (why is not null)
            foreach (var part in partFiles) programs[Path.GetFullPath(part)] = Unread([partOf(part).File], why);
        return programs;
    }

    /// <summary>
    /// Runs Python's parser over the files and hands what it wrote to <paramref name="readOutput"/>; returns why it wrote
    /// nothing, or null when it did. The run is timed as <paramref name="stage"/>, unless that is empty.
    /// </summary>
    private static async Task<string?> ParseAsync(IReadOnlyList<string> files, string interpreter, string options, Func<string, Task> readOutput,
        StageClock stages, string stage, string? detail, CancellationToken cancellationToken)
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
            TargetRunResult run;
            using (stages.Time(stage, PartitionedAnalysis.Stages.ReadingInParts, detail))
            {
                run = await new TargetRunner().RunAsync(new TargetSpec
                {
                    ExecutablePath = interpreter,
                    Arguments = $"-X utf8 \"{script}\" \"{output}\" \"{listing}\"{options}",
                    WorkingDirectory = Path.GetDirectoryName(files[0]) ?? folder,
                    Timeout = allowed,
                }, cancellationToken);
            }

            // The output is opened before the first file is read: one that ran to its end wrote every file's entry.
            if (!File.Exists(output) || run.ExitCode != 0) return ReaderRuns.WhyNothingWritten("Python could not read the program", run, allowed);

            await readOutput(output);
            return null;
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
            var (fileFunctions, fileClasses, fileProblems) = ReadEntry(entry, path, null);
            functions.AddRange(fileFunctions);
            classes.AddRange(fileClasses);
            problems.AddRange(fileProblems);
        }

        return ProgramStops.Lower(new IrProgram(SourceLanguage.Python, files, classes, functions, problems));
    }

    /// <summary>One file's entry of what Python's parser wrote: its functions and classes, or the problem that kept it from being read.</summary>
    private static (IReadOnlyList<IrFunction> Functions, IReadOnlyList<IrClass> Classes, IReadOnlyList<string> Problems) ReadEntry(
        JsonElement entry, string file, Func<int, int, int>? fileLineOf)
    {
        if (entry.TryGetProperty("problem", out var problem)) return ([], [], [$"{Path.GetFileName(file)}: {problem.GetString()}"]);

        var reader = new PythonAstReader(file, fileLineOf);
        var (functions, classes) = reader.ReadModule(entry.GetProperty("tree"));
        return (functions, classes, reader.Problems);
    }

    private static IrProgram Unread(IReadOnlyList<string> files, string problem) =>
        new(SourceLanguage.Python, files, [], [], [problem]) { NotRead = problem };

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
