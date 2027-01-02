using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;

namespace FixFinder.Presentation;

/// <summary>How an analysis was made, which decides what its report can say.</summary>
public enum AnalysisKind
{
    /// <summary>Built, run and read, as Standard and Deep do.</summary>
    BuiltAndRun,

    /// <summary>Read as it was saved, in Quick mode: nothing built or run.</summary>
    Quick,

    /// <summary>Read again after the program was saved, beside its last analysis: nothing built or run, and not written to the history.</summary>
    ReadAgainOnSave,
}

/// <summary>
/// The last analysis of one program in this session, findings and all, held until Axiom closes - the only place its findings are, as
/// the history keeps no more than a fingerprint of each.
/// </summary>
/// <param name="Record">What the history was told of the analysis.</param>
/// <param name="RecordedFindings">The findings of that analysis, which the next one names the fixed ones from.</param>
/// <param name="Report">The report shown: that analysis's, or the code read again after a save since.</param>
/// <param name="AnalysedAt">When the report shown was made.</param>
/// <param name="SinceLastSaid">What the report says of the analysis before it, when there was one.</param>
/// <param name="CheckedAlone">Whether the program was analysed on its own, rather than as one of a folder's.</param>
/// <param name="StartedAt">When the analysis began: a file written to after it may no longer hold the lines its fixes were worked out from.</param>
/// <param name="Language">The language it was analysed as - Any when it was worked out.</param>
/// <param name="WorkedOutLanguage">The language worked out from pasted code, when it was not chosen.</param>
public sealed record HeldAnalysis(
    CheckRecord Record,
    IReadOnlyList<Finding> RecordedFindings,
    CheckReport Report,
    AnalysisKind Kind,
    DateTimeOffset AnalysedAt,
    CheckComparison? Comparison,
    string? SinceLastSaid,
    IReadOnlyList<string> Recurring,
    IReadOnlyList<string> Notes,
    IReadOnlyList<OutputRow> Output,
    string Subtitle,
    bool CheckedAlone,
    bool Pasted,
    DateTime StartedAt,
    CodeLanguage Language,
    CodeLanguage? WorkedOutLanguage)
{
    public string File => Record.File;

    public IReadOnlyList<Finding> Findings => Report.Findings;

    /// <summary>A fix is applied with one press only to a program chosen as a file, analysed on its own, and built and run.</summary>
    public bool OneClickFixesOffered => CheckedAlone && !Pasted && Kind == AnalysisKind.BuiltAndRun;

    /// <summary>The language it was made in, as its report says it.</summary>
    public string LanguageSaid => WorkedOutLanguage is { } workedOut ? $"{workedOut.Name}, worked out from the code"
        : Language.IsAny ? "Worked out from the code" : Language.Name;

    /// <summary>The health score as the report says it: with what a Quick analysis leaves out, and none for code read again after a save.</summary>
    public string? HealthSaid => Kind switch
    {
        AnalysisKind.ReadAgainOnSave => null,
        AnalysisKind.Quick => $"{HealthScoreSaid} {QuickHealthLeavesOut}",
        _ => HealthScoreSaid,
    };

    private string HealthScoreSaid => Core.Reporting.HealthScore.Of(Findings, File).Said;

    /// <summary>What a Quick analysis's report says first.</summary>
    public const string QuickNote =
        "Analysed in Quick mode: the code was read as it was saved, and nothing was built or run, so a mistake only a run shows was not looked for.";

    /// <summary>What a Quick analysis's health score leaves out, said wherever that score is shown.</summary>
    public const string QuickHealthLeavesOut =
        "Worked out from reading the code only, in Quick mode: nothing was built or run, so a mistake only a run shows is not counted.";
}
