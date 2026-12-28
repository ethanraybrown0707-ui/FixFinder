using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// What calling a Java method, or a Go, JavaScript, PowerShell, Rust or PHP function, again showed - with the values that made it fail when this
/// check confirmed its finding - in a copy of its file with a fix written in: still failing the same way, failing another way,
/// going to its end, or not run.
/// </summary>
public sealed record CalledAgain(RunAgainOutcome Outcome, string Said)
{
    /// <summary>Whether a function of this file can be called with values worked out to break it, and so again with a fix.</summary>
    public static bool CanBeIn(string file) =>
        Confirmation.RunsIn(file) || JavaConfirmation.RunsIn(file) || GoConfirmation.RunsIn(file) || JavaScriptConfirmation.RunsIn(file) ||
        PowerShellConfirmation.RunsIn(file) || RustConfirmation.RunsIn(file) || PhpConfirmation.RunsIn(file);

    /// <summary>
    /// What the harness printed of the call, read as an outcome: its own line once the call returned, nothing thrown; the
    /// failure the finding predicts; another failure; or nothing printed at all, as when the call ran past its time.
    /// </summary>
    /// <param name="printed">The harness's line - "FIXFINDER|thrown|line|message" - or null when it printed none.</param>
    /// <param name="nothingThrown">The line the harness prints when the call returned.</param>
    /// <param name="predicted">Whether what was thrown is the failure the finding predicts.</param>
    /// <param name="named">What was thrown, in the report's words: "ArithmeticException: / by zero".</param>
    internal static CalledAgain Read(string call, string? printed, string nothingThrown, string said, Func<string, bool> predicted, Func<string, string, string> named, TimeSpan runTimeout)
    {
        if (printed is null) return new CalledAgain(RunAgainOutcome.NotRun, $"{call} gave nothing back within {runTimeout.TotalSeconds:0} seconds");
        if (printed == nothingThrown) return new CalledAgain(RunAgainOutcome.RunsToItsEnd, $"{call} now returns without failing");
        if (printed[said.Length..].Split('|', 3) is not [var thrown, _, var message])
            return new CalledAgain(RunAgainOutcome.NotRun, $"what {call} printed could not be read");

        return predicted(thrown)
            ? new CalledAgain(RunAgainOutcome.StillFails, $"{call} still stops with {named(thrown, message)}")
            : new CalledAgain(RunAgainOutcome.FailsOtherwise, $"{call} now stops with {named(thrown, message)} instead");
    }

    /// <summary>
    /// A file's lines with each change written, the last first so the lines of those above it stay where they were; null when
    /// a change does not fit the lines.
    /// </summary>
    public static IReadOnlyList<string>? WithChanges(IReadOnlyList<string> lines, IReadOnlyList<LocalFix> changes)
    {
        var changed = lines;
        foreach (var change in changes.OrderByDescending(change => change.StartLine))
        {
            if (change.StartLine < 1 || change.RemoveCount < 0 || change.StartLine - 1 + change.RemoveCount > changed.Count) return null;
            changed = [.. changed.Take(change.StartLine - 1), .. change.NewLines, .. changed.Skip(change.StartLine - 1 + change.RemoveCount)];
        }

        return changed;
    }
}
