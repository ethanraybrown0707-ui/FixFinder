using System.Diagnostics;
using FixFinder.Core.Benchmarking.GroundTruth;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Benchmarking.Runner;

/// <summary>
/// Runs each mutant beside the correct program it was made from and keeps it as a mistake only when what it prints, or how
/// it ends, differs: a change that prints the same - an equivalent mutant, or one the program's own output does not show -
/// is not known to be wrong, so it is let go and said so.
/// </summary>
public static class MutantRuns
{
    /// <summary>How long one run of a correct program or a mutant is given before it is taken as not ending.</summary>
    public static readonly TimeSpan MostTimeEach = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The mutants whose runs differ from their correct program's, in the order given, at most <paramref name="mostPerFile"/>
    /// of each program; and a line saying how many were let go and why, for the setup notes.
    /// </summary>
    public static async Task<(IReadOnlyList<Mutant> Kept, IReadOnlyList<string> Said)> KeepThoseThatDifferAsync(
        IReadOnlyList<Mutant> mutants, Func<string, string> correctPathOf, string workFolder, int mostPerFile, CancellationToken cancellationToken)
    {
        var kept = new List<Mutant>();
        var said = new List<string>();
        foreach (var fromOneProgram in mutants.GroupBy(mutant => mutant.FromFile))
        {
            var correctPath = correctPathOf(fromOneProgram.Key);
            var reference = await RunAsync(correctPath, cancellationToken);
            if (reference is null)
            {
                said.Add($"{fromOneProgram.Key}: it could not be run here, so none of its {fromOneProgram.Count()} mutants could be shown to differ, and none is used");
                continue;
            }

            var sameOutput = 0;
            var keptOfThisProgram = 0;
            foreach (var mutant in fromOneProgram)
            {
                if (keptOfThisProgram >= mostPerFile) break;
                var mutantPath = Path.Combine(workFolder, "mutant-runs", mutant.Program.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(mutantPath)!);
                await File.WriteAllLinesAsync(mutantPath, mutant.Lines, cancellationToken);
                var outcome = await RunAsync(mutantPath, cancellationToken);
                if (outcome == reference) sameOutput++;
                else
                {
                    kept.Add(mutant);
                    keptOfThisProgram++;
                }
            }

            if (sameOutput > 0)
                said.Add($"{fromOneProgram.Key}: {sameOutput} {(sameOutput == 1 ? "mutant printed" : "mutants printed")} the same as the correct program and ended the same way, so " +
                         $"{(sameOutput == 1 ? "it is" : "they are")} not known to be wrong and {(sameOutput == 1 ? "is" : "are")} not used");
        }

        return (kept, said);
    }

    /// <summary>What a run printed and how it ended, as one string to compare; null when the program cannot be run here.</summary>
    private static async Task<string?> RunAsync(string path, CancellationToken cancellationToken)
    {
        var launch = TargetFactory.FromFile(path);
        if (!launch.Ok || launch.Spec is not { } spec) return null;

        var start = new ProcessStartInfo(spec.ExecutablePath, $"{spec.Arguments} {spec.ProgramArguments}".Trim())
        {
            WorkingDirectory = spec.WorkingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var (name, value) in spec.ExtraEnvironment) start.Environment[name] = value;
        start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";

        using var process = Process.Start(start);
        if (process is null) return null;
        process.StandardInput.Close();
        var printed = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(MostTimeEach);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            process.Kill(entireProcessTree: true);
            return "did not end";
        }

        // The error stream names the file, which differs between a program and its mutant; only whether there was one counts.
        var errorText = await errors;
        return $"{process.ExitCode}\n{await printed}\n{(errorText.Length > 0 ? "wrote to its error stream" : "")}";
    }
}
