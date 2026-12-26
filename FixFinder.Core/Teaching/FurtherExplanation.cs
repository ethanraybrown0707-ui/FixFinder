using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Teaching;

/// <summary>
/// More explanation for one finding, in the same plain words as the rest of it: the steps that put it right, how to make it
/// happen for yourself, what the language said about it and how to read that, what the programming words in it mean, and a
/// habit that stops it happening again. The window, a saved report and the command line all show the same.
/// </summary>
/// <param name="Reproduce">How to make it happen, from what FixFinder ran - or null when nothing ran it.</param>
/// <remarks>
/// Given a <see cref="FilesReadOnce"/>, the steps read the finding's file through it: a report that explains every finding
/// reads each file once. Without one, the file is read for this finding alone.
/// </remarks>
public sealed record FurtherExplanation(
    IReadOnlyList<string> Steps,
    MessageRead? Message,
    IReadOnlyList<GlossaryEntry> Words,
    string NextTime,
    string? Reproduce)
{
    public static FurtherExplanation For(Finding finding, FilesReadOnce? filesRead = null) => new(
        StepByStep.For(finding, filesRead),
        MessageReading.For(finding),
        Glossary.In(finding),
        Habits.For(ConceptMap.Of(finding)),
        Reproduction.For(finding));
}
