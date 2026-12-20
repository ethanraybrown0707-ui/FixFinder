using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.PreciseFixes.Verification;

/// <summary>What calling a function again, with values that made it fail in this check, did in a copy with a fix.</summary>
public sealed record Replayed(KeptFailure Failure, RunAgainOutcome Outcome, string Said);

/// <summary>
/// The calls this check ran with the values the analyses worked out to break the code - and saw fail - made again in a copy
/// of the program with a fix: the same function, the same values, the same typing. A fix the failure is gone with passes;
/// one it still fails with does not. Only Python's are kept, so only Python's are run again.
/// </summary>
public static class CounterexampleReplay
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The most failing calls made again for one fix.</summary>
    public const int MostCalls = 3;

    /// <summary>The failing calls of this check that stopped on the finding's line of its file.</summary>
    public static IReadOnlyList<KeptFailure> For(Finding finding, IReadOnlyList<KeptFailure> failedNow) =>
    [
        .. failedNow
            .Where(failed => failed.Line == finding.Line && string.Equals(Path.GetFullPath(failed.File), Path.GetFullPath(finding.File), StringComparison.OrdinalIgnoreCase))
            .DistinctBy(failed => (failed.Function, string.Join(",", failed.Arguments.Select(argument => argument.Parameter + "=" + argument.Literal)), failed.Typed))
            .Take(MostCalls),
    ];

    /// <summary>
    /// Makes each failing call again in a copy of the program with the fix's files written in it, and says what came of them:
    /// passed when every one now ends without the error; failed when any still stops with it; inconclusive when a call did not
    /// finish in time or stopped with another error.
    /// </summary>
    public static async Task<(VerificationStatus Status, string Said, IReadOnlyList<Replayed> Calls)> RunAsync(
        IReadOnlyList<KeptFailure> failures, string runFrom, IReadOnlyList<(SourceFile Source, IReadOnlyList<string> Changed)> changed, string interpreter,
        CancellationToken cancellationToken)
    {
        if (failures.Count == 0) return (VerificationStatus.NotRun, "no call with values worked out to break this line failed in this check", []);

        var folder = Path.Combine(FixRun.Root, Guid.NewGuid().ToString("N")[..12]);
        try
        {
            Directory.CreateDirectory(folder);
            var (_, whole) = FixRun.CopyProgram(runFrom, folder);
            foreach (var (source, lines) in changed)
                await File.WriteAllBytesAsync(InCopy(source.Path, runFrom, folder, whole), source.Render(lines), cancellationToken);

            var calls = new List<Replayed>();
            foreach (var failure in failures)
            {
                var file = InCopy(failure.File, runFrom, folder, whole);
                var arguments = "{" + string.Join(", ", failure.Arguments.Select(argument => $"'{argument.Parameter}': {argument.Literal}")) + "}";
                var trace = await PythonProbe.CallAsync(interpreter, file, failure.Function, arguments, failure.Typed, RunTimeout, cancellationToken);
                var call = Confirmation.CallSaid(failure);
                calls.Add(trace switch
                {
                    null => new Replayed(failure, RunAgainOutcome.NotRun, $"{call} gave nothing back within {RunTimeout.TotalSeconds:0} seconds"),
                    { Error: { } error } when error == failure.Error => new Replayed(failure, RunAgainOutcome.StillFails, $"{call} still stops with {error}"),
                    { Error: { } error } => new Replayed(failure, RunAgainOutcome.FailsOtherwise, $"{call} now stops with {error} instead of {failure.Error}"),
                    { Exited: true } => new Replayed(failure, RunAgainOutcome.FailsOtherwise, $"{call} now ends the whole program instead of stopping with {failure.Error}"),
                    _ => new Replayed(failure, RunAgainOutcome.RunsToItsEnd, $"{call} now ends without {failure.Error}"),
                });
            }

            var said = string.Join("; ", calls.Select(replayed => replayed.Said));
            return calls switch
            {
                _ when calls.Any(replayed => replayed.Outcome == RunAgainOutcome.StillFails) => (VerificationStatus.Failed, said, calls),
                _ when calls.All(replayed => replayed.Outcome == RunAgainOutcome.RunsToItsEnd) => (VerificationStatus.Passed, said, calls),
                _ => (VerificationStatus.Inconclusive, said, calls),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (VerificationStatus.NotRun, "a copy of the program to make the calls in could not be made", []);
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally
            {
                Execution.ProgramCopy.Forget(folder);
            }
        }
    }

    /// <summary>Where a file of the program is in the copy: laid out as it is when the whole program was copied, else beside the file run.</summary>
    private static string InCopy(string file, string runFrom, string folder, bool whole) =>
        whole ? Execution.ProgramCopy.InCopy(Execution.ProgramCopy.RootOf(runFrom), file, folder) : Path.Combine(folder, Path.GetFileName(file));
}
