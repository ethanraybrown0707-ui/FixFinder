using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Measures;

/// <summary>
/// The V8 plan's escalation levels: how far the analysis of a function should go, by how suspicious it looks. 0 is a quick
/// scan, 1 standard, 2 enhanced, 3 deep and 4 proof.
/// </summary>
public enum EscalationLevel
{
    QuickScan = 0,
    Standard = 1,
    Enhanced = 2,
    Deep = 3,
    Proof = 4,
}

/// <summary>A function's escalation level, the suspicion it comes from, and what forced or lowered it.</summary>
/// <param name="Suspicion">Its suspicion score, 0 to 100, as <see cref="Measures.Suspicion"/> measured it.</param>
/// <param name="ForcedBy">
/// The emergency of the plan's the function showed, which puts it at the proof level whatever its score; null when none did.
/// </param>
/// <param name="LoweredFrom">
/// The level its signals gave it before verification - a run given every value worked out that went to its end, a trial
/// right in every answer - took points off, when that level was higher: the plan's de-escalation. Null when nothing was lowered.
/// </param>
public sealed record FunctionEscalation(IrFunction Function, EscalationLevel Level, int Suspicion, string? ForcedBy, EscalationLevel? LoweredFrom)
{
    /// <summary>"`average` on line 1: level 4, proof - forced by a potential security issue, suspicion 55".</summary>
    public string Said =>
        $"{CallGraph.NameOf(Function)} on line {Function.Span.Line}: {Escalation.Named(Level)} - " +
        (ForcedBy is { } forced ? $"forced by {forced}, suspicion {Suspicion}" : $"suspicion {Suspicion}") +
        (LoweredFrom is { } before ? $" - lowered by what verification showed, from {Escalation.Named(before)}" : "");
}

/// <summary>
/// The V8 plan's escalation: each function's level from its suspicion - over 40 enhanced, over 60 deep, over 80 proof - with
/// the plan's emergencies forcing the proof level, and verification that shows a function safe lowering it. A function at the
/// proof level before anything is run has its failing inputs worked out run first, and all of them, past the
/// standard check's limit: the plan's proof prioritisation.
/// </summary>
/// <remarks>
/// The plan names six emergencies. Four are measured: code, a command or SQL built from text (a potential security issue);
/// a data race, a lost update or memory used after it was freed (potential data corruption); a problem in a function whose
/// names say money (a potential financial error); and a failure a run showed (a proof of incorrectness generated). Axiom
/// has no check for a credential leak or an authentication bypass, so those two never force a level. The plan gives no
/// line between a quick scan and standard; a function with no suspicion at all is taken as a quick scan, any other as
/// standard.
/// </remarks>
public static class Escalation
{
    /// <summary>The most functions listed, the highest level first.</summary>
    public const int MostSaid = 5;

    /// <summary>The suspicion over which a function is analysed at the enhanced level, the plan's 40.</summary>
    public const int EnhancedAbove = 40;

    /// <summary>The suspicion over which a function is analysed at the deep level, the plan's 60.</summary>
    public const int DeepAbove = 60;

    /// <summary>The suspicion over which a function is analysed at the proof level, the plan's 80.</summary>
    public const int ProofAbove = 80;

    /// <summary>A level from a suspicion score alone, as the plan's lines give it.</summary>
    public static EscalationLevel LevelOf(int suspicion) => suspicion switch
    {
        > ProofAbove => EscalationLevel.Proof,
        > DeepAbove => EscalationLevel.Deep,
        > EnhancedAbove => EscalationLevel.Enhanced,
        > 0 => EscalationLevel.Standard,
        _ => EscalationLevel.QuickScan,
    };

    /// <summary>A level as the pages say it: "level 4, proof".</summary>
    public static string Named(EscalationLevel level) => level switch
    {
        EscalationLevel.QuickScan => "level 0, quick scan",
        EscalationLevel.Standard => "level 1, standard",
        EscalationLevel.Enhanced => "level 2, enhanced",
        EscalationLevel.Deep => "level 3, deep",
        _ => "level 4, proof",
    };

    /// <summary>
    /// The functions of <paramref name="chosenFile"/> - every file's when none is named - at the enhanced level or above, or
    /// lowered by verification, the highest level first, at most <see cref="MostSaid"/>.
    /// </summary>
    public static IReadOnlyList<FunctionEscalation> Of(IReadOnlyList<FunctionSuspicion> measured, string? chosenFile) =>
        [.. measured
            .Where(function => chosenFile is null || SameFile(function.Function.Span.File, chosenFile))
            .Select(Escalated)
            .Where(escalated => escalated.Level >= EscalationLevel.Enhanced || escalated.LoweredFrom is not null)
            .OrderByDescending(escalated => escalated.Level).ThenByDescending(escalated => escalated.Suspicion).ThenBy(escalated => escalated.Function.Span.Line)
            .Take(MostSaid)];

    /// <summary>
    /// One function's level: the proof level when it showed one of the plan's emergencies, otherwise its suspicion's; and the
    /// level its signals gave it before verification took points off, when that was higher.
    /// </summary>
    public static FunctionEscalation Escalated(FunctionSuspicion measured)
    {
        var forcedBy = measured.Signals.Select(signal => signal.Signal).FirstOrDefault(IsEmergency);
        var level = forcedBy is not null ? EscalationLevel.Proof : LevelOf(measured.Score);

        var beforeVerification = LevelOf(Math.Clamp(measured.Signals.Where(signal => signal.Points > 0).Sum(signal => signal.Points), 0, 100));
        return new FunctionEscalation(measured.Function, level, measured.Score, forcedBy, beforeVerification > level ? beforeVerification : null);
    }

    /// <summary>
    /// Whether each analysis finding's function is at the proof level before anything is run: its suspicion from the
    /// analysis's findings in it alone over 80, or one of them one of the plan's emergencies - see
    /// <see cref="Measures.Suspicion.EmergencyBeforeAnyRun"/>. A finding in the code at the top of a file is in no function.
    /// </summary>
    public static Func<AnalysisFinding, bool> AtProofBeforeAnyRun(IrProgram program, IReadOnlyList<AnalysisFinding> findings)
    {
        var atProof = FunctionsAtProofBeforeAnyRun(program, findings);
        return finding => FunctionOf(program, finding) is { } function && atProof(function);
    }

    /// <summary>
    /// Whether a function is at the proof level before anything is run, by the analysis's findings in it alone - as
    /// <see cref="AtProofBeforeAnyRun"/> decides it for each finding's function.
    /// </summary>
    public static Func<IrFunction, bool> FunctionsAtProofBeforeAnyRun(IrProgram program, IReadOnlyList<AnalysisFinding> findings)
    {
        IrFunction? FunctionOf(AnalysisFinding finding) => Escalation.FunctionOf(program, finding);

        var findingsIn = findings
            .Select(finding => (Finding: finding, Function: FunctionOf(finding)))
            .Where(each => each.Function is not null)
            .ToLookup(each => each.Function!, each => each.Finding, ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);
        var atProof = findingsIn
            .Where(inFunction => Suspicion.BeforeAnyRun(inFunction.Key, [.. inFunction]) > ProofAbove ||
                                 Suspicion.EmergencyBeforeAnyRun(inFunction.Key, [.. inFunction]) is not null)
            .Select(inFunction => inFunction.Key)
            .ToHashSet(ReferenceEqualityComparer.Instance as IEqualityComparer<IrFunction>);

        return atProof.Contains;
    }

    /// <summary>The function a finding is in; null for one in the code at the top of a file, which is in no function.</summary>
    private static IrFunction? FunctionOf(IrProgram program, AnalysisFinding finding) =>
        finding.Span.File.Length > 0 && CallGraph.FunctionAt(program, finding.Span.File, finding.Span.Line) is { } function &&
        function.Name != IrFunction.ModuleBody
            ? function : null;

    /// <summary>Whether a signal is one of the plan's emergencies, which force the proof level.</summary>
    private static bool IsEmergency(string signal) =>
        signal == Suspicion.SecuritySignal || signal == Suspicion.DataCorruptionSignal ||
        signal.StartsWith(Suspicion.FinancialErrorSignal, StringComparison.Ordinal) ||
        signal.StartsWith(Suspicion.ProofOfIncorrectnessSignal, StringComparison.Ordinal);

    private static bool SameFile(string? first, string second) =>
        first is { Length: > 0 } && string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
}
