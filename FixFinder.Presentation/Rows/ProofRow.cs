using FixFinder.Core.Analysis.Proofs;

namespace FixFinder.Presentation;

/// <summary>One property the code states, as the Properties checked list shows it: what it came to, the way that breaks it, what it rests on, and the solver's questions.</summary>
public sealed class ProofRow(PropertyProof proof)
{
    public PropertyProof Proof => proof;

    public string Said => proof.Said;

    public bool HasWay => proof.Way.Count > 0;

    public string WayText => HasWay ? $"The way that breaks it: {string.Join("; ", proof.Way.Select(step => $"`{step}`"))}" : "";

    public string RestsOnText => proof.Assumptions.Count == 0 ? "It rests on the code alone." : "It rests on:\n" + string.Join("\n", proof.Assumptions.Select(assumed => $"• {assumed}"));

    public string SolversSaid => proof.SolversSaid;

    public bool HasQuestions => proof.Questions.Count > 0;

    /// <summary>The questions the solver was asked, in SMT-LIB 2, with how many there were when only the first are kept.</summary>
    public string QuestionsText => !HasQuestions ? ""
        : (proof.QuestionsAsked > proof.Questions.Count ? $"; the first {proof.Questions.Count} of the {proof.QuestionsAsked} questions asked\n" : "")
          + string.Join("\n", proof.Questions);
}
