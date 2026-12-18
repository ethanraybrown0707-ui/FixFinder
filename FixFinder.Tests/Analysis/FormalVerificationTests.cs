using System.Diagnostics;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Proofs;

namespace FixFinder.Tests;

/// <summary>
/// Formal verification of the properties code states. Each assert and declared contract is PROVEN only when every way to
/// it was followed and ruled out, a COUNTEREXAMPLE only with inputs that break it - which, run, do break it - and
/// INCONCLUSIVE or UNSUPPORTED, never proven, when a limit is reached or it holds what Axiom does not model.
/// </summary>
public class FormalVerificationTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<(IrProgram Program, string File)?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;
        var path = Path.Combine(_temp.Path, "sample.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return (await PythonFrontend.ReadAsync([path], python), path);
    }

    private async Task<IrProgram> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Sample.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await CSharpFrontend.ReadAsync([path]);
    }

    private async Task<IrProgram> JavaScript(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.js");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await JavaScriptFrontend.ReadAsync([path]);
    }

    private async Task<IrProgram> C(string code)
    {
        var path = Path.Combine(_temp.Path, "sample.c");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await CFrontend.ReadAsync([path]);
    }

    private async Task<IrProgram?> Java(string code, string className)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Path.Combine(_temp.Path, className + ".java");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java);
    }

    private static ProofResults Proven(IrProgram program) => PropertyProver.Prove(program, new SourceText());

    private static PropertyProof Of(ProofResults results, string written, string? function = null) =>
        Assert.Single(results.Proofs, proof => proof.Written == written && (function is null || proof.Function.EndsWith(function, StringComparison.Ordinal)));

    private static string Summary(ProofResults results) => string.Join("\n", results.Proofs.Select(proof => proof.Said));

    private const string PythonFunctions = """
        def clamp(value, low, high):
            if value < low:
                result = low
            elif value > high:
                result = high
            else:
                result = value
            assert low <= result <= high
            return result


        def absolute(n):
            if n < 0:
                m = -n
            else:
                m = n
            assert m >= 0
            return m


        def count_up(n):
            i = 0
            while i < n:
                assert i >= 0
                i = i + 1
            return i


        def half(x):
            y = x / 2
            assert y <= x
            return y
        """;

    [Fact]
    public async Task AnAssertEveryWayKeepsIsProven()
    {
        if (await Python(PythonFunctions) is not { } read) return;
        var proof = Of(Proven(read.Program), "m >= 0");

        Assert.Equal(ProofOutcome.Proven, proof.Outcome);
        Assert.Null(proof.Counterexample);
        Assert.Contains(proof.Assumptions, assumed => assumed.Contains("each time it is reached", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAssertSomeInputsBreakIsACounterexampleWhoseInputsBreakItWhenRun()
    {
        if (await Python(PythonFunctions) is not { } read) return;
        var results = Proven(read.Program);
        var proof = Of(results, "low <= result <= high");

        Assert.Equal(ProofOutcome.Counterexample, proof.Outcome);
        var finding = Assert.Single(results.Findings, f => f.CheckId == "analysis-property-broken" && f.Function!.EndsWith("clamp", StringComparison.Ordinal));
        Assert.Contains("AssertionError", finding.Message);
        Assert.Contains("-O", finding.Message);

        // The inputs worked out, given to the real function, stop it with AssertionError.
        var given = read.Program.AllFunctions.Single(f => f.Name == "clamp").Parameters
            .Select(parameter => finding.WitnessValues!.Single(value => value.Parameter == parameter.Name).Value)
            .ToList();
        Assert.All(given, value => Assert.Equal(1, (int)value.Denominator));
        var arguments = string.Join(", ", given.Select(value => value.Numerator.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        var run = Process.Start(new ProcessStartInfo(PythonFrontend.FindInterpreter()!,
            ["-I", "-c", $"import sys; sys.path.insert(0, r'{_temp.Path}'); import sample; sample.clamp({arguments})"])
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        })!;
        var printed = await run.StandardError.ReadToEndAsync();
        await run.WaitForExitAsync();

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("AssertionError", printed);
    }

    [Fact]
    public async Task ALoopIsCutWithTheAssertAtTheTopOfItsBody()
    {
        if (await Python(PythonFunctions) is not { } read) return;
        var proof = Of(Proven(read.Program), "i >= 0");

        Assert.Equal(ProofOutcome.Proven, proof.Outcome);
    }

    [Fact]
    public async Task ADivisionWhoseAnswerIsAFloatIsUnsupportedNotProven()
    {
        if (await Python(PythonFunctions) is not { } read) return;
        var proof = Of(Proven(read.Program), "y <= x");

        Assert.Equal(ProofOutcome.Unsupported, proof.Outcome);
        Assert.Contains("floating-point", proof.Explained);
    }

    [Fact]
    public async Task EveryProofListsTheSmtLibQuestionsItAsked()
    {
        if (await Python(PythonFunctions) is not { } read) return;
        var proof = Of(Proven(read.Program), "m >= 0");

        Assert.NotEmpty(proof.Questions);
        Assert.All(proof.Questions, question =>
        {
            Assert.StartsWith("; ", question);
            Assert.Contains("(set-logic ", question);
            Assert.EndsWith("(check-sat)\n", question);
        });
    }

    [Fact]
    public async Task ADeclaredRequirementIsAssumedAndSaid()
    {
        const string code = """
            import icontract


            @icontract.require(lambda amount: amount > 10)
            @icontract.ensure(lambda result: result >= 0)
            def safe_fee(amount):
                return amount - 5


            @icontract.require(lambda amount: amount > 0)
            @icontract.ensure(lambda result: result >= 0)
            def withdraw_fee(amount):
                return amount - 5
            """;
        if (await Python(code) is not { } read) return;
        var results = Proven(read.Program);

        var safe = Of(results, "result >= 0", "safe_fee");
        Assert.Equal(ProofOutcome.Proven, safe.Outcome);
        Assert.Contains(safe.Assumptions, assumed => assumed.StartsWith("`amount > 10` holds as it is called", StringComparison.Ordinal));

        var broken = Of(results, "result >= 0", "withdraw_fee");
        Assert.Equal(ProofOutcome.Counterexample, broken.Outcome);
        Assert.Contains("icontract.ViolationError", broken.Explained);
    }

    [Fact]
    public async Task ATestsOwnAssertsAreLeftToTheTestRun()
    {
        const string code = """
            def add(a, b):
                return a + b


            def test_add():
                assert add(1, 2) == 3
            """;
        if (await Python(code) is not { } read) return;

        Assert.Empty(Proven(read.Program).Proofs);
    }

    [Fact]
    public async Task CodeThatStatesNoPropertyHasNothingToProve()
    {
        if (await Python("def add(a, b):\n    return a + b\n") is not { } read) return;
        var results = Proven(read.Program);

        Assert.Empty(results.Proofs);
        Assert.Contains("it states none, so there was nothing to prove", PropertyProver.CoverageSaid(results));
    }

    [Fact]
    public async Task PastTheMostFunctionsAPropertyIsInconclusiveNeverProven()
    {
        var code = string.Concat(Enumerable.Range(1, PropertyProver.MostFunctions + 1).Select(number => $"def keep_{number}(n):\n    m = n * n\n    assert m >= 0\n    return m\n\n\n"));
        if (await Python(code) is not { } read) return;
        var results = Proven(read.Program);

        Assert.Equal(PropertyProver.MostFunctions + 1, results.Proofs.Count);
        var notReached = Assert.Single(results.Proofs, proof => proof.Explained.Contains($"at most {PropertyProver.MostFunctions} functions", StringComparison.Ordinal));
        Assert.Equal(ProofOutcome.Inconclusive, notReached.Outcome);
    }

    [Fact]
    public async Task ConsoleAssertKeptOnEveryWayIsProvenAndSaysTheProgramCarriesOn()
    {
        var program = await JavaScript("""
            function middle(a, b) {
                let m = b;
                if (a > b) {
                    m = a;
                }
                console.assert(m >= a && m >= b, "m is the larger");
                return m;
            }

            function smaller(a, b) {
                console.assert(a <= b);
                return a;
            }

            console.log(middle(1, 2), smaller(1, 2));
            """);
        var results = Proven(program);

        Assert.Equal(ProofOutcome.Proven, Of(results, "m >= a && m >= b").Outcome);
        var broken = Of(results, "a <= b");
        Assert.Equal(ProofOutcome.Counterexample, broken.Outcome);
        Assert.Contains("prints \"Assertion failed\" and the program carries on", broken.Explained);
    }

    [Fact]
    public async Task AJavaScriptSumThatCanPassTwoToTheFiftyThirdIsInconclusive()
    {
        var program = await JavaScript("""
            function steps(n) {
                let count = 0;
                while (count < n) {
                    console.assert(count >= 0);
                    count = count + 1;
                }
                return count;
            }

            console.log(steps(3));
            """);
        var proof = Of(Proven(program), "count >= 0");

        Assert.Equal(ProofOutcome.Inconclusive, proof.Outcome);
        Assert.Contains("2⁵³", proof.Explained);
    }

    [Fact]
    public async Task ACAssertThatBreaksSaysNdebugLeavesItOut()
    {
        var program = await C("""
            #include <assert.h>
            #include <stdio.h>

            int bound(int x, int limit) {
                int y = x;
                if (y > limit) {
                    y = limit;
                }
                assert(y <= limit);
                return y;
            }

            int twice(int x) {
                int y = x + x;
                assert(y >= x);
                return y;
            }

            int main(void) {
                printf("%d %d\n", bound(5, 3), twice(2));
                return 0;
            }
            """);
        var results = Proven(program);

        Assert.Equal(ProofOutcome.Proven, Of(results, "y <= limit").Outcome);
        var broken = Of(results, "y >= x");
        Assert.Equal(ProofOutcome.Counterexample, broken.Outcome);
        Assert.Contains("NDEBUG", broken.Explained);
    }

    [Fact]
    public async Task CSharpDebugAssertAndCodeContractsAreBothChecked()
    {
        var program = await CSharp("""
            using System;
            using System.Diagnostics;
            using System.Diagnostics.Contracts;

            public static class Gauge
            {
                public static int Scale(int reading)
                {
                    Contract.Requires(reading >= 0);
                    Contract.Ensures(Contract.Result<int>() > 0);
                    return reading * 2;
                }

                public static int Bounded(int x)
                {
                    int y = x < 0 ? 0 : x;
                    Debug.Assert(y >= 0);
                    return y;
                }
            }
            """);
        var results = Proven(program);

        Assert.Equal(ProofOutcome.Proven, Of(results, "y >= 0").Outcome);
        var broken = Of(results, "Contract.Result<int>() > 0");
        Assert.Equal(ProofOutcome.Counterexample, broken.Outcome);
        Assert.Contains("ccrewrite", broken.Explained);
    }

    [Fact]
    public async Task JmlSpecificationCasesJoinedByAlsoAreEachHeldToTheirOwnRequirement()
    {
        const string code = """
            public class Cases {
                //@ requires x >= 0;
                //@ ensures \result == x;
                //@ also
                //@ requires x < 0;
                //@ ensures \result == x;
                public static int wrongMagnitude(int x) {
                    if (x < 0) {
                        return -x;
                    }
                    return x;
                }

                //@ requires x >= 0;
                //@ ensures \result == x + 1;
                //@ also
                //@ requires x < 0;
                //@ ensures \result == 0;
                public static int nextOrZero(int x) {
                    if (x < 0) {
                        return 0;
                    }
                    return x + 1;
                }

                public static void main(String[] args) {
                    System.out.println(wrongMagnitude(-3) + nextOrZero(-2));
                }
            }
            """;
        if (await Java(code, "Cases") is not { } program) return;
        var results = Proven(program);
        var findings = AbstractChecks.Run(program, new SourceText());

        var wrong = results.Proofs.Where(proof => proof.Function.EndsWith("wrongMagnitude", StringComparison.Ordinal)).ToList();
        Assert.Contains(wrong, proof => proof.Outcome == ProofOutcome.Counterexample && proof.DeclaredBy.Contains("requires `x < 0`", StringComparison.Ordinal));
        Assert.Contains(wrong, proof => proof.Outcome == ProofOutcome.Proven && proof.DeclaredBy.Contains("requires `x >= 0`", StringComparison.Ordinal));
        Assert.Equal(ProofOutcome.Proven, Of(results, "\\result == 0").Outcome);

        // Either case's requirement is enough to call it, so neither call breaks what it requires.
        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-contract-broken");
    }

    [Fact]
    public async Task AJavaOverrideIsHeldToTheJmlPromisesItInherits()
    {
        const string code = """
            public class Shop {
                static class Basket {
                    //@ requires items >= 0;
                    //@ ensures \result >= 0;
                    public int total(int items) { return items; }
                }

                static class Discounted extends Basket {
                    public int total(int items) { return items - 3; }
                }

                public static void main(String[] args) {
                    System.out.println(new Discounted().total(12));
                }
            }
            """;
        if (await Java(code, "Shop") is not { } program) return;
        var results = Proven(program);

        var inherited = Assert.Single(results.Proofs, proof => proof.Function.EndsWith("Discounted.total", StringComparison.Ordinal));
        Assert.Equal(ProofOutcome.Counterexample, inherited.Outcome);
        Assert.Contains("which it inherits", inherited.DeclaredBy);
        Assert.DoesNotContain(results.Findings, f => f.CheckId is "analysis-contract-weakened" or "analysis-contract-strengthened");
    }

    [Fact]
    public async Task AJmlLoopInvariantBrokenAsTheLoopStartsIsACounterexample()
    {
        const string code = """
            public class Sums {
                public static int sumTo(int n) {
                    int total = 0;
                    int i = 0;
                    //@ loop_invariant 0 <= i && i <= n;
                    while (i < n) {
                        i = i + 1;
                        total = total + i;
                    }
                    return total;
                }

                public static void main(String[] args) {
                    System.out.println(sumTo(3));
                }
            }
            """;
        if (await Java(code, "Sums") is not { } program) return;
        var proof = Of(Proven(program), "0 <= i && i <= n");

        Assert.Equal(PropertyKind.LoopInvariant, proof.Kind);
        Assert.Equal(ProofOutcome.Counterexample, proof.Outcome);
        Assert.Contains("as the loop on line 6 starts", proof.Explained);
    }
}
