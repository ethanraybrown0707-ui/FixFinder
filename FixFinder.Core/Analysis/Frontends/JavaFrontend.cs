using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Profiling;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>Reads Java files into the IR with javac's own parser, through a small helper compiled once with the program's JDK.</summary>
public static class JavaFrontend
{
    private static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(60);
    private static readonly SemaphoreSlim Compiling = new(1, 1);

    /// <summary>javac and java of the JDK the program is built with - the one its project or code asks for - or of the JDK in use.</summary>
    public static (string Javac, string Java)? FindTools(string? programFile = null)
    {
        var jdk = programFile is not null && JavaSetup.For(programFile).Setup is { } setup ? setup.Jdk : Jdks.InUse;
        return jdk is null ? null : (jdk.Javac, jdk.Java);
    }

    /// <summary>Reads the program's files with the JDK it is built with, and with its preview features on when its build has them on.</summary>
    public static Task<IrProgram> ReadAsync(IReadOnlyList<string> files, JavaSetup setup, CancellationToken cancellationToken = default) =>
        ReadAsync(files, setup.Jdk.Javac, setup.Jdk.Java, cancellationToken, setup.Preview ? setup.CompilerOptions : []);

    public static async Task<IrProgram> ReadAsync(
        IReadOnlyList<string> files, string javac, string java, CancellationToken cancellationToken = default, IReadOnlyList<string>? parseOptions = null)
    {
        var helper = await HelperAsync(javac, cancellationToken);
        if (helper.Problem is { } problem) return Unread(files, problem);

        var filesRead = new List<string>();
        var functions = new List<IrFunction>();
        var classes = new List<IrClass>();
        var problems = new List<string>();
        var why = await ParseAsync(files, java, helper.Folder, parseOptions, entry =>
        {
            var path = entry.GetProperty("path").GetString() ?? "";
            filesRead.Add(path);

            if (entry.TryGetProperty("problem", out var problemSaid))
            {
                problems.Add($"{Path.GetFileName(path)}: {problemSaid.GetString()}");
                return;
            }

            if (!entry.TryGetProperty("tree", out var tree)) return;
            var (unitFunctions, unitClasses) = new JavaAstReader(path).ReadUnit(tree);
            functions.AddRange(unitFunctions);
            classes.AddRange(unitClasses);
        }, cancellationToken);

        if (why is not null) return Unread(files, why);
        return ProgramStops.Lower(new IrProgram(SourceLanguage.Java, filesRead, classes, functions, problems));
    }

    /// <summary>
    /// The clock a read is timed by, with the names of its two stages - Java's parser running, and what it wrote turned into
    /// Axiom's form - the stage they run inside, and what the read is about, for the trace.
    /// </summary>
    public sealed record StagesTimed(StageClock Clock, string Parsing, string Converting, string Within, string? Detail);

    /// <summary>
    /// Reads parts of a file too large to read whole - several at once, in one run of Java - each into a program of its own, its
    /// lines given the numbers they have in the file by <paramref name="partOf"/>. Each part read is said with the problem, if
    /// any, that kept it from being read: Java could not run, or the part could not be parsed.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, IrProgram>> ReadPartsAsync(IReadOnlyList<string> partFiles, string javac, string java,
        Func<string, (string File, Func<int, int, int> FileLineOf)> partOf, CancellationToken cancellationToken = default, StagesTimed? timed = null)
    {
        var programs = new Dictionary<string, IrProgram>(StringComparer.OrdinalIgnoreCase);
        var helper = await HelperAsync(javac, cancellationToken);
        if (helper.Problem is { } problem)
        {
            foreach (var part in partFiles) programs[Path.GetFullPath(part)] = Unread([partOf(part).File], problem);
            return programs;
        }

        var why = await ParseAsync(partFiles, java, helper.Folder, null, entry =>
        {
            var path = Path.GetFullPath(entry.GetProperty("path").GetString() ?? "");
            var (file, fileLineOf) = partOf(path);
            programs[path] = ReadEntry(entry, file, fileLineOf);
        }, cancellationToken, timed);

        if (why is not null)
            foreach (var part in partFiles) programs[Path.GetFullPath(part)] = Unread([partOf(part).File], why);
        return programs;
    }

    /// <summary>
    /// Runs Java's parser over the files and hands each file's entry of what it wrote to <paramref name="eachFile"/>, one at
    /// a time; returns why it wrote nothing, or null when it did. Java runs with its serial collector: reading four
    /// 28,604-line parts it peaked at 331 MB with it and 855 MB with the default one, in the same 3.1 seconds.
    /// </summary>
    private static async Task<string?> ParseAsync(IReadOnlyList<string> files, string java, string helperFolder,
        IReadOnlyList<string>? parseOptions, Action<JsonElement> eachFile, CancellationToken cancellationToken, StagesTimed? timed = null)
    {
        var clock = timed?.Clock ?? StageClock.None;
        var output = Path.Combine(Path.GetTempPath(), "FixFinder-analysis", $"java-ast-{Guid.NewGuid():N}.json");
        var listing = Path.ChangeExtension(output, ".files");
        var options = Path.ChangeExtension(output, ".options");

        try
        {
            await File.WriteAllLinesAsync(listing, files, new UTF8Encoding(false), cancellationToken);
            await File.WriteAllLinesAsync(options, parseOptions ?? [], new UTF8Encoding(false), cancellationToken);

            var allowed = ReaderRuns.TimeFor(files, ToolTimeout);
            TargetRunResult run;
            using (clock.Time(timed?.Parsing ?? "", timed?.Within, timed?.Detail))
            {
                run = await new TargetRunner().RunAsync(new TargetSpec
                {
                    ExecutablePath = java,
                    Arguments = $"-XX:+UseSerialGC -cp \"{helperFolder}\" {JavaAstScript.ClassName} \"{output}\" \"{listing}\" \"{options}\"",
                    WorkingDirectory = Path.GetDirectoryName(files[0]) ?? helperFolder,
                    Timeout = allowed,
                }, cancellationToken);
            }

            if (!File.Exists(output))
                return ReaderRuns.WhyNothingWritten("Java could not read the program", run, allowed);

            using (clock.Time(timed?.Converting ?? "", timed?.Within, timed?.Detail))
                await ReaderRuns.ReadEachLineAsync(output, eachFile, cancellationToken);
            return null;
        }
        finally
        {
            foreach (var written in new[] { output, output + ".partial", listing, options })
            {
                try { File.Delete(written); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>
    /// Compiles the helper into a folder named after its source and the javac compiling it, so a changed helper is compiled
    /// afresh - and so is one for another JDK, as an older java cannot load what a newer javac compiled.
    /// </summary>
    private static async Task<(string Folder, string? Problem)> HelperAsync(string javac, CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JavaAstScript.Source + "\n" + Path.GetFullPath(javac).ToLowerInvariant())))[..12];
        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-analysis", $"java-ast-{hash}");
        var compiled = Path.Combine(folder, JavaAstScript.ClassName + ".class");

        await Compiling.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(compiled)) return (folder, null);

            Directory.CreateDirectory(folder);
            var source = Path.Combine(folder, JavaAstScript.ClassName + ".java");
            await File.WriteAllTextAsync(source, JavaAstScript.Source, new UTF8Encoding(false), cancellationToken);

            var build = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = javac,
                Arguments = $"-d \"{folder}\" \"{source}\"",
                WorkingDirectory = folder,
                Timeout = ToolTimeout,
            }, cancellationToken);

            // javac says why it could not, as a rule; when it says nothing, it ran out of time or did not start.
            var said = string.Join(" ", build.Lines.Select(l => l.Text)).Trim();
            var why = said.Length > 0 ? said
                : build.Outcome == RunOutcome.TimedOut ? $"javac was still running after {ToolTimeout.TotalSeconds:0} seconds, and was stopped."
                : build.Explanation;
            return File.Exists(compiled) ? (folder, null) : (folder, "The Java reader could not be compiled with this JDK: " + why);
        }
        finally
        {
            Compiling.Release();
        }
    }

    /// <summary>One part's entry of what Java's parser wrote, read into a program of its own, at the file's own lines.</summary>
    private static IrProgram ReadEntry(JsonElement entry, string file, Func<int, int, int> fileLineOf)
    {
        if (entry.TryGetProperty("problem", out var problem))
        {
            var said = problem.GetString() ?? "";
            return new IrProgram(SourceLanguage.Java, [file], [], [], [$"{Path.GetFileName(file)}: {said}"]);
        }

        if (!entry.TryGetProperty("tree", out var tree)) return new IrProgram(SourceLanguage.Java, [file], [], [], []);
        var (functions, classes) = new JavaAstReader(file, fileLineOf).ReadUnit(tree);
        return ProgramStops.Lower(new IrProgram(SourceLanguage.Java, [file], classes, functions, []));
    }

    private static IrProgram Unread(IReadOnlyList<string> files, string problem) => new(SourceLanguage.Java, files, [], [], [problem]) { NotRead = problem };
}
