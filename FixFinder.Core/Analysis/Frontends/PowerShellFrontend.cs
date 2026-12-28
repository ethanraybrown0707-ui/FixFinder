using System.Text;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Reads PowerShell scripts into the IR with PowerShell's own parser, which reads a script and runs none of it - in Windows
/// PowerShell, the one a check runs scripts with, so a script is read as the PowerShell that runs it reads it.
/// </summary>
public static class PowerShellFrontend
{
    /// <summary>How long the parser may take on a course program; files that hold more are given longer, <see cref="ReaderRuns.TimeFor"/>.</summary>
    private static readonly TimeSpan ShortestParseTime = TimeSpan.FromSeconds(30);

    public static string? FindPowerShell() => TargetFactory.FindOnPath("powershell");

    public static async Task<IrProgram> ReadAsync(IReadOnlyList<string> files, string powerShell, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "FixFinder-analysis");
        var id = Guid.NewGuid().ToString("N");
        var output = Path.Combine(folder, $"powershell-{id}.json");
        var listing = Path.Combine(folder, $"powershell-{id}.files");

        try
        {
            Directory.CreateDirectory(folder);
            var script = TempScripts.Written(TempScripts.PathOf("FixFinder-analysis", "powershell_ast", PowerShellAstScript.Source, ".ps1"), PowerShellAstScript.Source);
            await File.WriteAllLinesAsync(listing, files.Select(Path.GetFullPath), new UTF8Encoding(false), cancellationToken);

            var allowed = ReaderRuns.TimeFor(files, ShortestParseTime);
            var run = await new TargetRunner().RunAsync(new TargetSpec
            {
                ExecutablePath = powerShell,
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" \"{output}\" \"{listing}\"",
                WorkingDirectory = folder,
                Timeout = allowed,
            }, cancellationToken);

            if (!File.Exists(output) || run.ExitCode != 0) return Unread(files, ReaderRuns.WhyNothingWritten("PowerShell could not read the program", run, allowed));

            var trees = new List<PowerShellNode>();
            var problems = new List<string>();
            await ReaderRuns.ReadEachLineAsync(output, entry =>
            {
                var file = files.FirstOrDefault(given => string.Equals(Path.GetFullPath(given), entry.GetProperty("path").GetString(), StringComparison.OrdinalIgnoreCase))
                    ?? entry.GetProperty("path").GetString() ?? "";
                if (entry.TryGetProperty("problem", out var problem)) problems.Add($"{Path.GetFileName(file)}: {problem.GetString()}");
                else trees.Add(PowerShellNode.Read(entry.GetProperty("nodes"), file));
            }, cancellationToken);

            var names = new PowerShellNames(trees);
            var functions = new List<IrFunction>();
            var classes = new List<IrClass>();
            foreach (var tree in trees)
            {
                var (fileFunctions, fileClasses) = new PowerShellAstReader(tree, names).ReadScript();
                functions.AddRange(fileFunctions);
                classes.AddRange(fileClasses);
            }

            return ProgramStops.Lower(new IrProgram(SourceLanguage.PowerShell, files, classes, functions, problems));
        }
        finally
        {
            TryDelete(output);
            TryDelete(listing);
        }
    }

    private static IrProgram Unread(IReadOnlyList<string> files, string problem) =>
        new(SourceLanguage.PowerShell, files, [], [], [problem]) { NotRead = problem };

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
