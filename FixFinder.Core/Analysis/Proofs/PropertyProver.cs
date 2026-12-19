using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>Every property checked in a program, the findings for those broken, and the contract checks across functions.</summary>
/// <param name="NotAvailable">Why nothing could be checked - a language Axiom has no reader of its own for - or null when it could.</param>
public sealed record ProofResults(IReadOnlyList<PropertyProof> Proofs, IReadOnlyList<AnalysisFinding> Findings, string? NotAvailable)
{
    public static ProofResults None { get; } = new([], [], null);

    /// <summary>How many functions with properties were at the escalation plan's proof level, and so proven first with twice the time.</summary>
    public int FunctionsAtProofLevel { get; init; }
}

/// <summary>
/// Formal verification of the properties a program states: each assert, each postcondition a function declares, each
/// invariant a class declares. A property is turned into an assertion in a copy of its function - a postcondition before
/// every return, an invariant before every return and assumed as the method starts, the function's declared requirements
/// assumed - and every way through the copy is followed with symbols for what is not known, the solver asked at each
/// assertion whether the way can break it.
/// <para>
/// A property is <see cref="ProofOutcome.Proven"/> only when every way was followed to its end, each way to its failure was
/// shown to have no input that takes it, nothing on those ways worked with numbers Axiom's exact arithmetic does not model,
/// and no sum on them could pass its type's limits. Inputs that break it on a way nothing approximated are a
/// <see cref="ProofOutcome.Counterexample"/>, and become a finding with those inputs, which the program can be run with.
/// Anything less is <see cref="ProofOutcome.Inconclusive"/>, with the reason, or <see cref="ProofOutcome.Unsupported"/> -
/// never a proof. What is proven is partial correctness: whenever the line is reached, the property holds there; whether
/// the function always gets there, or always finishes, is not part of it.
/// </para>
/// </summary>
public static partial class PropertyProver
{
    public const string FoundBy = "formal verification";

    /// <summary>The most questions kept with one property as evidence; how many there were in all is always said.</summary>
    public const int MostQuestionsKept = 12;

    /// <summary>The most functions whose properties one check proves, so a program full of asserts is checked in bounded time.</summary>
    public const int MostFunctions = 60;

    /// <summary>Columns past any a line can have, which mark the assertions a proof writes into its copy of a function.</summary>
    private const int WrittenColumn = 1_000_000;

    /// <summary>What formal verification looked at, as the coverage says it: how many properties, and what each came to.</summary>
    public static string CoverageSaid(ProofResults results)
    {
        const string looked = "Formal verification of the properties the code states - its asserts, and the contracts it declares with icontract, deal, JML or Code Contracts";
        var proofs = results.Proofs;
        if (proofs.Count == 0) return $"{looked}: it states none, so there was nothing to prove.";

        int Counted(ProofOutcome outcome) => proofs.Count(p => p.Outcome == outcome);
        var escalated = results.FunctionsAtProofLevel switch
        {
            0 => "",
            1 => " The one function with properties at the escalation plan's proof level, level 4, was proven first, with twice the time.",
            var many => $" The {many} functions with properties at the escalation plan's proof level, level 4, were proven first, each with twice the time.",
        };
        return $"{looked}: {proofs.Count} checked - {Counted(ProofOutcome.Proven)} proven, {Counted(ProofOutcome.Counterexample)} broken with inputs that show it, " +
               $"{Counted(ProofOutcome.Inconclusive)} neither shown nor broken, {Counted(ProofOutcome.Unsupported)} outside what Axiom models.{escalated}";
    }

    /// <summary>The languages whose programs Axiom reads into its own IR, the only ones it can prove anything of.</summary>
    public static string ReadIn => "Python, Java, C#, C, C++, JavaScript, TypeScript and Go";

    /// <summary>One property of one function: what it says, where it comes from, and what is already known about checking it.</summary>
    /// <param name="Raises">The exception breaking it throws when the program runs, when it throws one: what a handler around it would catch.</param>
    /// <param name="Consequence">What breaking it does when the program runs, said after "so": "so it raises AssertionError".</param>
    private sealed record Property(int Number, PropertyKind Kind, string Written, string DeclaredBy, SourceSpan At, Expr? Condition, string? Raises, string Consequence)
    {
        /// <summary>Why it is not checked at all, when that is known before following anything: a contract Axiom cannot read.</summary>
        public string? NotChecked { get; init; }

        /// <summary>Why it can be neither proven nor broken, when that is known before following anything.</summary>
        public string? CannotBeSettled { get; init; }

        /// <summary>Whether it is code the program runs - an assert - rather than a contract that only declares something.</summary>
        public bool Runs => Kind == PropertyKind.Assertion || Raises is not null;

        /// <summary>The while loop a loop invariant is declared for.</summary>
        public SourceSpan? Loop { get; init; }
    }

    /// <summary>The most time the proofs of one check take in all; what is left when it runs out is said to be not reached.</summary>
    public static readonly TimeSpan MostTime = TimeSpan.FromSeconds(30);

    /// <summary>The most time following one copy of one function takes, so that one hard function leaves time for the rest.</summary>
    public static readonly TimeSpan MostTimeForOne = TimeSpan.FromSeconds(5);

    /// <summary>The most questions one check sends to an installed solver, each a program started and waited for.</summary>
    public const int MostSolverQuestions = 60;

    /// <summary>What is left of one check's time for proofs and of its questions to an installed solver.</summary>
    private sealed class ProofBudget
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        public int SolverQuestionsLeft { get; set; } = MostSolverQuestions;

        public bool Spent => _clock.Elapsed >= MostTime;

        /// <summary>Whether the function being proven is at the escalation plan's proof level, and so given twice the time.</summary>
        public bool AtProofLevel { get; set; }

        private TimeSpan OwnLimit => AtProofLevel ? MostTimeForOne * 2 : MostTimeForOne;

        /// <summary>The time one follow may take: its own limit, or what is left of the check's when that is less.</summary>
        public TimeSpan ForOne => MostTime - _clock.Elapsed is var left && left < OwnLimit ? (left > TimeSpan.FromMilliseconds(200) ? left : TimeSpan.FromMilliseconds(200)) : OwnLimit;
    }

    /// <summary>
    /// Proves or breaks every property the program states. Functions the escalation plan puts at its proof level, level 4 -
    /// see <paramref name="atProofLevel"/> - are proven first, so the check's limits are spent on them before any other, and
    /// each follow of theirs is given twice the time.
    /// </summary>
    public static ProofResults Prove(IrProgram program, SourceText source, ExplicitContracts? contracts = null, ExternalSolver? solver = null,
        Func<IrFunction, bool>? atProofLevel = null)
    {
        contracts ??= ExplicitContracts.Read(program, source);
        var nesting = new Nesting(program);
        var ownTypes = program.Classes.Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        var proofs = new List<PropertyProof>();
        var findings = new List<AnalysisFinding>();
        var budget = new ProofBudget();
        var functionsProven = 0;
        var functionsAtProofLevel = 0;

        foreach (var function in program.AllFunctions.Where(IsCheckedHere).OrderBy(function => atProofLevel?.Invoke(function) == true ? 0 : 1))
        {
            var properties = PropertiesOf(function, program, source, contracts);
            if (properties.Count == 0) continue;
            budget.AtProofLevel = atProofLevel?.Invoke(function) == true;
            if (budget.AtProofLevel) functionsAtProofLevel++;

            var proving = new Proving(program, function, properties, contracts, nesting, ownTypes, source, solver, budget);
            var settled = ++functionsProven > MostFunctions ? proving.NotReached($"Axiom proves the properties of at most {MostFunctions} functions in one check, and this is one more")
                : budget.Spent ? proving.NotReached($"the {MostTime.TotalSeconds:0} seconds Axiom gives the proofs of one check ran out before it reached this function")
                : proving.Run();

            foreach (var proof in settled)
            {
                proofs.Add(proof.Proof);
                if (proof.Finding is { } broken) findings.Add(broken);
            }
        }

        findings.AddRange(ContractChecks.Run(program, contracts, nesting, ownTypes));
        return new ProofResults(proofs, findings, null) { FunctionsAtProofLevel = functionsAtProofLevel };
    }

    /// <summary>
    /// A function whose properties are checked: not a test, whose asserts check what other code does and are run by the
    /// tests themselves, and not the method Code Contracts keeps a class's invariants in, which declares rather than runs.
    /// </summary>
    private static bool IsCheckedHere(IrFunction function)
    {
        var file = Path.GetFileNameWithoutExtension(function.Span.File).ToLowerInvariant();
        var isTest = function.Name.StartsWith("test", StringComparison.OrdinalIgnoreCase) || file.StartsWith("test_", StringComparison.Ordinal) ||
                     file.EndsWith("_test", StringComparison.Ordinal) || file.EndsWith("test", StringComparison.Ordinal) || file.EndsWith(".test", StringComparison.Ordinal) ||
                     file.EndsWith(".spec", StringComparison.Ordinal);
        var declaresInvariants = function.Body.Count > 0 && function.Body.All(s => ExplicitContracts.ContractCall(s) is ("Invariant", _));
        return !isTest && !declaresInvariants;
    }

    /// <summary>Every property of a function, numbered in the order the function states them.</summary>
    private static List<Property> PropertiesOf(IrFunction function, IrProgram program, SourceText source, ExplicitContracts contracts)
    {
        string Quote(Expr expression) => source.Of(expression.Span) is { Length: > 0 } text && expression.Span.Column < WrittenColumn ? text : IrText.AsWritten(expression);

        var properties = new List<Property>();
        var requirements = Contracts.Of(function).Select(precondition => precondition.Span).ToHashSet();
        var language = program.Language;

        foreach (var statement in IrWalk.Statements(function.Body))
        {
            switch (statement)
            {
                case AssertThat check when !requirements.Contains(check.Span):
                    properties.Add(new Property(properties.Count, PropertyKind.Assertion, Quote(check.Condition), $"its assert on line {check.Span.Line}", check.Span,
                        check.Condition, RaisedBy("assert", language), ConsequenceOf("assert", language)));
                    break;
                case Evaluate { Value: Call call } when AssertionCall(call, program) is var (condition, named):
                    properties.Add(new Property(properties.Count, PropertyKind.Assertion, Quote(condition), $"its {named} on line {call.Span.Line}", call.Span,
                        condition, RaisedBy(named, language), ConsequenceOf(named, language)));
                    break;
                case While loop when contracts.LoopInvariantAt(loop.Span) is { } invariant:
                    properties.Add(FromDeclared(properties.Count, PropertyKind.LoopInvariant, invariant) with { Loop = loop.Span });
                    break;
                case For loop when contracts.LoopInvariantAt(loop.Span) is { } invariant:
                    properties.Add(FromDeclared(properties.Count, PropertyKind.LoopInvariant, invariant) with { Loop = loop.Span });
                    break;
            }
        }

        foreach (var promise in contracts.Of(function).Ensures)
            properties.Add(FromDeclared(properties.Count, PropertyKind.Postcondition, promise));

        if (function.Owner is { } owner && !function.IsStatic)
            foreach (var invariant in contracts.InvariantsOf(owner))
                properties.Add(FromDeclared(properties.Count, PropertyKind.Invariant, invariant));

        return properties;
    }

    private static Property FromDeclared(int number, PropertyKind kind, DeclaredCondition declared) =>
        new(number, kind, declared.Written, declared.DeclaredBy, declared.Span, declared.Condition, declared.Raises, DeclaredConsequence(declared))
        {
            NotChecked = declared.NotRead is { } why ? $"Axiom could not read it: {why}" : null,
        };

    /// <summary>What breaking a declared contract does when the program runs, as the tool that declares it checks it - or that nothing does.</summary>
    private static string DeclaredConsequence(DeclaredCondition declared) => declared switch
    {
        { Raises: { } raised } => $"so it raises {raised}",
        { DeclaredBy: var by } when by.Contains("JML", StringComparison.Ordinal) =>
            "breaking what it declares (javac treats JML as comments, so only a JML tool such as OpenJML's runtime checking would stop the run)",
        { DeclaredBy: var by } when by.Contains("Contract.", StringComparison.Ordinal) =>
            "breaking what it declares (only the Code Contracts rewriter, ccrewrite, checks it while the program runs)",
        _ => "breaking what it declares",
    };

    /// <summary>The exception a broken assert throws, by what the code calls it - null where it stops or reports some other way.</summary>
    private static string? RaisedBy(string named, SourceLanguage language) => (named, language) switch
    {
        ("assert", SourceLanguage.Python or SourceLanguage.Java) => "AssertionError",
        ("assert" or "assert.ok", SourceLanguage.JavaScript) => "AssertionError",
        _ => null,
    };

    /// <summary>What a broken assert does when the program runs, by what the code calls it, with what turns it off.</summary>
    private static string ConsequenceOf(string named, SourceLanguage language) => (named, language) switch
    {
        ("assert", SourceLanguage.Python) => "so it raises AssertionError (unless Python runs with -O, which leaves asserts out)",
        ("assert", SourceLanguage.Java) => "so it throws AssertionError when Java runs with -ea (without -ea Java skips asserts)",
        ("assert", SourceLanguage.C or SourceLanguage.Cpp) => "so assert stops the program (unless NDEBUG is defined, which leaves asserts out)",
        ("assert" or "assert.ok", SourceLanguage.JavaScript) => "so it throws AssertionError",
        ("console.assert", _) => "so console.assert prints \"Assertion failed\" and the program carries on",
        ("Debug.Assert", _) => "so Debug.Assert fails in a Debug build (a Release build leaves it out)",
        ("Contract.Assert", _) => "so Contract.Assert fails in a Debug build (a Release build leaves it out)",
        ("Trace.Assert", _) => "so Trace.Assert fails",
        _ => "",
    };

    /// <summary>
    /// An assert written as a call - C and C++'s assert(x), C#'s Debug.Assert(x), Trace.Assert(x) and Contract.Assert(x),
    /// JavaScript's console.assert(x), and Node's assert(x) and assert.ok(x) where the module takes assert from Node - with
    /// what the code calls it.
    /// </summary>
    private static (Expr Condition, string Named)? AssertionCall(Call call, IrProgram program)
    {
        if (call.Arguments.Count == 0) return null;
        var condition = call.Arguments[0].Value;

        return (program.Language, call.Callee) switch
        {
            (SourceLanguage.C or SourceLanguage.Cpp, Name { Identifier: "assert" }) => (condition, "assert"),
            (SourceLanguage.CSharp, Member { Target: Name { Identifier: var type and ("Debug" or "Trace" or "Contract") }, MemberName: "Assert" }) => (condition, $"{type}.Assert"),
            (SourceLanguage.JavaScript, Member { Target: Name { Identifier: "console" }, MemberName: "assert" }) => (condition, "console.assert"),
            (SourceLanguage.JavaScript, Name { Identifier: "assert" }) when TakesNodeAssert(program) => (condition, "assert"),
            (SourceLanguage.JavaScript, Member { Target: Name { Identifier: "assert" }, MemberName: "ok" }) when TakesNodeAssert(program) => (condition, "assert.ok"),
            _ => null,
        };
    }

    private static bool TakesNodeAssert(IrProgram program) =>
        program.Functions.Any(f => f.Imports.Any(taken => taken.Local == "assert" && taken.Specifier is "assert" or "node:assert" or "assert/strict" or "node:assert/strict"));

    /// <summary>A property with what checking it came to, and the finding for it when it is broken.</summary>
    private sealed record Settled(PropertyProof Proof, AnalysisFinding? Finding);
}
