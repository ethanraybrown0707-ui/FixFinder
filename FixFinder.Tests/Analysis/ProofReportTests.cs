using System.Text.Json;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Proofs;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// How the advanced engines' results are written: the questions asked in SMT-LIB 2, so another solver can check them; each
/// property and what it came to on the page and in the JSON; and how far each finding was shown.
/// </summary>
public class ProofReportTests
{
    // ---- SMT-LIB 2 ----

    [Fact]
    public void AQuestionAboutWholeNumbersIsWrittenInLinearIntegerArithmetic()
    {
        var symbols = new SymbolTable();
        var total = symbols.New("`total`", SymbolOrigin.Parameter);
        var count = symbols.New("`count`", SymbolOrigin.Parameter);

        var script = SmtLib.Write([Constraint.AtMost(total, count), Constraint.Different(total, 3)], symbols, "is there a way to line 12 on which `total > count` fails?");

        Assert.Equal(
            "; is there a way to line 12 on which `total > count` fails?\n" +
            "(set-logic QF_LIA)\n" +
            "(declare-const s0 Int) ; `total`\n" +
            "(declare-const s1 Int) ; `count`\n" +
            "(assert (<= (+ s0 (* (- 1) s1)) 0))\n" +
            "(assert (not (= (+ s0 (- 3)) 0)))\n" +
            "(check-sat)\n",
            script);
    }

    [Fact]
    public void AQuestionWithFractionsIsScaledToWholeCoefficientsInRealArithmetic()
    {
        var symbols = new SymbolTable();
        var price = symbols.New("`price`", SymbolOrigin.Parameter, isWhole: false);

        var script = SmtLib.Write([Constraint.Below(price * new Rational(1, 2), LinearTerm.Of(new Rational(3, 4)))], symbols, "price");

        Assert.Contains("(set-logic QF_LRA)", script);
        Assert.Contains("(declare-const s0 Real)", script);
        Assert.Contains("(assert (< (+ (* 2.0 s0) (- 3.0)) 0.0))", script);
    }

    [Fact]
    public void AQuestionMixingWholeAndRealNumbersTurnsTheWholeOnesReal()
    {
        var symbols = new SymbolTable();
        var count = symbols.New("`count`", SymbolOrigin.Parameter);
        var share = symbols.New("`share`", SymbolOrigin.Parameter, isWhole: false);

        var script = SmtLib.Write([Constraint.AtMost(count, share)], symbols, "mixed");

        Assert.Contains("(set-logic QF_LIRA)", script);
        Assert.Contains("(to_real s0)", script);
    }

    [Fact]
    public void AnInstalledSolverAnswersTheQuestionsAxiomWritesAsAxiomsOwnSolverDoes()
    {
        if (ExternalSolver.OnThisComputer is not { } installed) return;

        var symbols = new SymbolTable();
        var total = symbols.New("`total`", SymbolOrigin.Parameter);
        var count = symbols.New("`count`", SymbolOrigin.Parameter);
        var canHold = SmtLib.Write([Constraint.AtMost(total, count), Constraint.Different(total, 3)], symbols, "a way that can be taken");
        var cannotHold = SmtLib.Write([Constraint.AtMost(total, count), Constraint.Below(count, total)], symbols, "a way that cannot be taken");

        Assert.False(string.IsNullOrWhiteSpace(installed.Version));
        Assert.Equal(SolverAnswer.Sat, installed.Ask(canHold));
        Assert.Equal(SolverAnswer.Unsat, installed.Ask(cannotHold));
    }

    // ---- The page and the JSON ----

    private static PropertyProof Proof(ProofOutcome outcome, string written) => new(
        PropertyKind.Assertion, outcome, "clamp", new SourceSpan("clamp.py", 8), written, "its assert on line 8", "Whenever line 8 is reached, it holds.",
        ["`low` has no declared type and is worked out as a number, so it is taken to be one"], ["; asked\n(set-logic QF_LIA)\n(check-sat)\n"],
        "Axiom's solver: 1 question, unsatisfiable.", null, []) { QuestionsAsked = 3 };

    private static ReportPage Page(params PropertyProof[] proofs) => new()
    {
        Program = "clamp.py", Language = "Python", CheckedAt = DateTimeOffset.Now, SyntaxSummary = "No syntax errors", LogicSummary = "No logic mistakes found in the code",
        Findings = [], Proofs = proofs,
    };

    [Fact]
    public void ThePageListsEachPropertyWhatItRestsOnAndTheQuestionsAsked()
    {
        var html = Page(Proof(ProofOutcome.Proven, "m >= 0"), Proof(ProofOutcome.Inconclusive, "i >= 0")).ToHtml();

        Assert.Contains("<h2>Properties checked</h2>", html);
        Assert.Contains("<b>PROVEN</b>", html);
        Assert.Contains("<b>INCONCLUSIVE</b>", html);
        Assert.Contains("It rests on:", html);
        Assert.Contains("The questions asked, in SMT-LIB 2 (the first 1 of 3)", html);
        Assert.Contains("(set-logic QF_LIA)", html);
    }

    [Fact]
    public void APageWithNoPropertiesHasNoSectionForThem()
    {
        Assert.DoesNotContain("Properties checked", Page().ToHtml());
    }

    [Fact]
    public void TheJsonCarriesEachPropertyWithItsAnswerAndQuestions()
    {
        using var json = JsonDocument.Parse(Page(Proof(ProofOutcome.Counterexample, "low <= result <= high")).ToJson());
        var property = Assert.Single(json.RootElement.GetProperty("properties").EnumerateArray());

        Assert.Equal("COUNTEREXAMPLE", property.GetProperty("outcome").GetString());
        Assert.Equal("low <= result <= high", property.GetProperty("property").GetString());
        Assert.Equal(8, property.GetProperty("line").GetInt32());
        Assert.Equal(3, property.GetProperty("questionsAsked").GetInt32());
        Assert.Single(property.GetProperty("smtLib").EnumerateArray());
        Assert.Single(property.GetProperty("restsOn").EnumerateArray());
    }

    [Fact]
    public void EachAnswerHasItsOwnWord()
    {
        Assert.Equal("PROVEN", Proof(ProofOutcome.Proven, "a").OutcomeWord);
        Assert.Equal("COUNTEREXAMPLE", Proof(ProofOutcome.Counterexample, "a").OutcomeWord);
        Assert.Equal("INCONCLUSIVE", Proof(ProofOutcome.Inconclusive, "a").OutcomeWord);
        Assert.Equal("UNSUPPORTED", Proof(ProofOutcome.Unsupported, "a").OutcomeWord);
        Assert.StartsWith("PROVEN - in `clamp`, `a`, its assert on line 8: ", Proof(ProofOutcome.Proven, "a").Said);
    }

    // ---- How far each finding was shown ----

    private static Finding Found(string? foundBy) => new()
    {
        Kind = FindingKind.Runtime, Severity = Severity.Error, Confidence = Confidence.Likely, File = "clamp.py", Line = 8,
        Title = "Title", Explanation = "", WhyItMatters = "", SuggestedFix = "", CorrectedExample = "", RuleId = "analysis-property-broken", FoundBy = foundBy,
    };

    [Fact]
    public void AFindingSaysWhetherItWasReproducedRejectedDemonstratedOrUnverified()
    {
        Assert.StartsWith("Reproduced:", FindingText.Demonstrated(Found("formal verification") with { Confirmation = "ran", Witness = "`n` is 1" }));
        Assert.StartsWith("Rejected:", FindingText.Demonstrated(Found("formal verification") with { Contested = "went to its end" }));
        Assert.StartsWith("Symbolically demonstrated: inputs", FindingText.Demonstrated(Found("formal verification") with { Witness = "`n` is 1" }));
        Assert.StartsWith("Symbolically demonstrated: an order", FindingText.Demonstrated(Found("concurrency") with { Schedule = ["1. thread A reads `count`: 0"] }));
        Assert.StartsWith("Unverified:", FindingText.Demonstrated(Found("formal verification")));
        Assert.Null(FindingText.Demonstrated(Found(null)));
    }
}
