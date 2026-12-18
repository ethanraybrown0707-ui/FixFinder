using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>What checking one property came to.</summary>
public enum ProofOutcome
{
    /// <summary>The property follows from the program, as Axiom models it, and the assumptions listed with it.</summary>
    Proven,

    /// <summary>Inputs were found that break it, on a way through the function that nothing approximated.</summary>
    Counterexample,

    /// <summary>Neither shown nor broken: a limit was reached, or a way that breaks it turns on something Axiom does not follow.</summary>
    Inconclusive,

    /// <summary>Outside what Axiom models - floating-point numbers, a contract it cannot read - so it was not checked at all.</summary>
    Unsupported,
}

/// <summary>What kind of property was checked.</summary>
public enum PropertyKind
{
    /// <summary>An assert in the code: assert, Debug.Assert, C's assert, console.assert.</summary>
    Assertion,

    /// <summary>What a function declares it gives back or leaves behind: @ensure, JML ensures, Contract.Ensures.</summary>
    Postcondition,

    /// <summary>What a class declares its objects keep between calls: @invariant, JML invariant, Contract.Invariant.</summary>
    Invariant,

    /// <summary>What a loop declares it keeps each time round: JML loop_invariant.</summary>
    LoopInvariant,
}

/// <summary>
/// One property and what checking it came to, with everything the result rests on: the assumptions it was checked under,
/// each question the solver was asked in SMT-LIB, and what the solvers said - so that it can be checked again, by a person
/// or by another solver, rather than taken on trust.
/// </summary>
/// <param name="Written">The property as the program writes it: "total &gt;= 0".</param>
/// <param name="DeclaredBy">Where it comes from: "its assert on line 12", "its @ensure on line 3".</param>
/// <param name="Explained">The result in plain words: "Whenever line 12 is reached, `total &gt;= 0` holds."</param>
/// <param name="Assumptions">What the result rests on besides the code, every one of them said.</param>
/// <param name="Questions">The questions the solver was asked, each as an SMT-LIB 2 script; at most <see cref="PropertyProver.MostQuestionsKept"/>.</param>
/// <param name="SolversSaid">What Axiom's solver, and an installed one when there is one, answered.</param>
/// <param name="Counterexample">The inputs that break it, for a counterexample.</param>
/// <param name="Way">The tests the breaking way went through, said in the program's names, for a counterexample.</param>
public sealed record PropertyProof(
    PropertyKind Kind, ProofOutcome Outcome, string Function, SourceSpan Span, string Written, string DeclaredBy, string Explained,
    IReadOnlyList<string> Assumptions, IReadOnlyList<string> Questions, string SolversSaid, Witness? Counterexample, IReadOnlyList<string> Way)
{
    /// <summary>The outcome as the report names it: PROVEN, COUNTEREXAMPLE, INCONCLUSIVE or UNSUPPORTED.</summary>
    public string OutcomeWord => Outcome switch
    {
        ProofOutcome.Proven => "PROVEN",
        ProofOutcome.Counterexample => "COUNTEREXAMPLE",
        ProofOutcome.Inconclusive => "INCONCLUSIVE",
        _ => "UNSUPPORTED",
    };

    /// <summary>How many questions the solver was asked in all; <see cref="Questions"/> keeps the first of them.</summary>
    public int QuestionsAsked { get; init; }

    /// <summary>One line for a list: "PROVEN - in `add_up`, `total &gt;= 0`, its assert on line 12: Whenever line 12 is reached, ...".</summary>
    public string Said => $"{OutcomeWord} - in `{Function}`, `{Written}`, {DeclaredBy}: {Explained}";
}
