using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Proofs;

namespace FixFinder.Tests;

/// <summary>
/// Contracts a program declares explicitly - icontract, deal, JML, Code Contracts, never a comment or a name - read as each
/// form writes them, joined with inherited ones as each form defines it, and checked across functions: a requirement no
/// call can meet, an override that asks more or promises less where its contracts stand alone, and icontract's refusal of
/// an override adding requirements to a method with none. What icontract and deal do was run against icontract 2.7.3 and
/// deal 4.24.6.
/// </summary>
public class ContractValidationTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;
        var path = Path.Combine(_temp.Path, "sample.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await PythonFrontend.ReadAsync([path], python);
    }

    private async Task<IrProgram> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Sample.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await CSharpFrontend.ReadAsync([path]);
    }

    private async Task<IrProgram?> Java(string code, string className)
    {
        if (JavaFrontend.FindTools() is not { } tools) return null;
        var path = Path.Combine(_temp.Path, className + ".java");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java);
    }

    private static IrFunction Function(IrProgram program, string fullName) => program.AllFunctions.Single(f => f.FullName.EndsWith(fullName, StringComparison.Ordinal));

    private static IReadOnlyList<AnalysisFinding> Checked(IrProgram program) => PropertyProver.Prove(program, new SourceText()).Findings;

    // ---- Reading ----

    [Fact]
    public async Task ACommentOrADecoratorOfTheProgramsOwnIsNeverAContract()
    {
        const string code = """
            def require(check):
                return lambda function: function


            # requires: amount > 0
            @require(lambda amount: amount > 0)
            def fee(amount):
                return amount - 5
            """;
        if (await Python(code) is not { } program) return;

        Assert.False(ExplicitContracts.Read(program, new SourceText()).Any);
    }

    [Fact]
    public async Task ALambdaWithSeveralParametersIsReadWhole()
    {
        const string code = """
            import icontract


            class Account:
                @icontract.require(lambda self, amount: amount > 0, "a positive amount")
                @icontract.ensure(lambda self, result: result >= 0)
                def fee(self, amount):
                    return amount
            """;
        if (await Python(code) is not { } program) return;
        var declared = ExplicitContracts.Read(program, new SourceText()).Of(Function(program, "Account.fee"));

        var requirement = Assert.Single(declared.Requires);
        Assert.Equal("amount > 0", requirement.Written);
        Assert.NotNull(requirement.Condition);
        Assert.Equal("result >= 0", Assert.Single(declared.Ensures).Written);
    }

    [Fact]
    public async Task DealsContractsSayTheErrorsDealRaises()
    {
        const string code = """
            import deal


            @deal.pre(lambda amount: amount > 0)
            @deal.post(lambda result: result >= 0)
            def fee(amount):
                return amount - 5
            """;
        if (await Python(code) is not { } program) return;
        var declared = ExplicitContracts.Read(program, new SourceText()).Of(Function(program, "fee"));

        Assert.Equal("deal.PreContractError", Assert.Single(declared.Requires).Raises);
        Assert.Equal("deal.PostContractError", Assert.Single(declared.Ensures).Raises);
    }

    [Fact]
    public async Task JmlCasesJoinedByAlsoRequireOneCaseOrTheOther()
    {
        const string code = """
            public class Cases {
                //@ requires x >= 0;
                //@ ensures \result == x;
                //@ also
                //@ requires x < 0;
                //@ ensures \result == -x;
                public static int magnitude(int x) {
                    return x < 0 ? -x : x;
                }

                /*@ pure @*/
                //@ requires a > 0;
                public static int keep(int a) {
                    return a;
                }

                public static void main(String[] args) {
                    System.out.println(magnitude(-3) + keep(1));
                }
            }
            """;
        if (await Java(code, "Cases") is not { } program) return;
        var contracts = ExplicitContracts.Read(program, new SourceText());

        var magnitude = contracts.Of(Function(program, "magnitude"));
        Assert.Equal("(x >= 0) || (x < 0)", Assert.Single(magnitude.Requires).Written);
        Assert.Equal(2, magnitude.Ensures.Count);
        Assert.Contains("for the case that requires `x >= 0`", magnitude.Ensures[0].DeclaredBy);

        // A modifier in a closed block is not carried into the clause after it.
        var keep = Assert.Single(contracts.Of(Function(program, "keep")).Requires);
        Assert.Equal("a > 0", keep.Written);
        Assert.Contains("on line 12", keep.DeclaredBy);
    }

    [Fact]
    public async Task NestedJmlCasesAreNotReadAndSoNotProven()
    {
        const string code = """
            public class Nested {
                /*@ requires x > 0;
                  @ {|
                  @   requires x < 10;
                  @   ensures \result > 0;
                  @ |}
                  @*/
                public static int small(int x) {
                    return x;
                }

                public static void main(String[] args) {
                    System.out.println(small(3));
                }
            }
            """;
        if (await Java(code, "Nested") is not { } program) return;
        var results = PropertyProver.Prove(program, new SourceText());

        Assert.All(results.Proofs, proof => Assert.Equal(ProofOutcome.Unsupported, proof.Outcome));
        Assert.Contains(results.Proofs, proof => proof.Explained.Contains("nested inside {| |}", StringComparison.Ordinal));
    }

    // ---- Across functions ----

    [Theory]
    [InlineData("count > 10", "count < 5", true)]
    [InlineData("count > 0", "count < 100", false)]
    public async Task RequirementsNoValuesCanMeetAreReported(string first, string second, bool impossible)
    {
        var code = $"import icontract\n\n\n@icontract.require(lambda count: {first})\n@icontract.require(lambda count: {second})\ndef between(count):\n    return count\n";
        if (await Python(code) is not { } program) return;

        Assert.Equal(impossible, Checked(program).Any(f => f.CheckId == "analysis-contract-impossible"));
    }

    private const string Overrides = """
        import icontract


        class Account:
            @icontract.require(lambda self, amount: amount > 0)
            @icontract.ensure(lambda self, result: result >= 0)
            def fee(self, amount):
                return amount


        class Premium(Account):
            @icontract.require(lambda self, amount: {REQUIRES})
            @icontract.ensure(lambda self, result: {ENSURES})
            def fee(self, amount):
                return amount
        """;

    [Theory]
    [InlineData("amount > 100", true)]
    [InlineData("amount > 0", false)]
    [InlineData("amount > -5", false)]
    public async Task AnOverrideAskingMoreThanTheMethodItReplacesIsReported(string requires, bool reported)
    {
        if (await Python(Overrides.Replace("{REQUIRES}", requires).Replace("{ENSURES}", "result >= 0")) is not { } program) return;
        var strengthened = Checked(program).Where(f => f.CheckId == "analysis-contract-strengthened").ToList();

        Assert.Equal(reported, strengthened.Count == 1);
        if (reported) Assert.Contains("when `amount` is", strengthened[0].Message);
    }

    [Theory]
    [InlineData("result >= -10", true)]
    [InlineData("result >= 0", false)]
    [InlineData("result >= 5", false)]
    public async Task AnOverridePromisingLessThanTheMethodItReplacesIsReported(string ensures, bool reported)
    {
        if (await Python(Overrides.Replace("{REQUIRES}", "amount > 0").Replace("{ENSURES}", ensures)) is not { } program) return;
        var weakened = Checked(program).Where(f => f.CheckId == "analysis-contract-weakened").ToList();

        Assert.Equal(reported, weakened.Count == 1);
        if (reported) Assert.Contains("when the value it gives back is", weakened[0].Message);
    }

    [Fact]
    public async Task UnderIcontractsDbcAnOverrideIsHeldToItsInheritedPromiseNotComparedWithIt()
    {
        const string code = """
            import icontract


            class Based(icontract.DBC):
                @icontract.require(lambda self, amount: amount > 0)
                @icontract.ensure(lambda self, result: result >= 0)
                def take(self, amount):
                    return amount


            class Weaker(Based):
                @icontract.ensure(lambda self, result: result >= -10)
                def take(self, amount):
                    return amount - 7
            """;
        if (await Python(code) is not { } program) return;
        var results = PropertyProver.Prove(program, new SourceText());

        Assert.DoesNotContain(results.Findings, f => f.CheckId is "analysis-contract-weakened" or "analysis-contract-strengthened");
        var inherited = Assert.Single(results.Proofs, proof => proof.Function.EndsWith("Weaker.take", StringComparison.Ordinal) && proof.DeclaredBy.Contains("which it inherits", StringComparison.Ordinal));
        Assert.Equal(ProofOutcome.Counterexample, inherited.Outcome);

        // The inherited requirement is assumed too, so the inputs found are ones icontract lets through.
        var amount = inherited.Counterexample!.Values.Single(value => value.Parameter == "amount").Value;
        Assert.True(amount > 0, inherited.Said);
    }

    [Theory]
    [InlineData("@icontract.ensure(lambda self, result: result >= 0)\n    ", true)]
    [InlineData("", true)]
    [InlineData("@icontract.require(lambda self, amount: amount > 0)\n    ", false)]
    public async Task UnderIcontractsDbcAddingRequirementsToAMethodWithNoneRaisesTypeError(string baseContract, bool reported)
    {
        var code = "import icontract\n\n\nclass Base(icontract.DBC):\n    " + baseContract + "def take(self, amount):\n        return abs(amount)\n\n\n" +
                   "class Child(Base):\n    @icontract.require(lambda self, amount: amount > 100)\n    def take(self, amount):\n        return amount\n";
        if (await Python(code) is not { } program) return;
        var refused = Checked(program).Where(f => f.CheckId == "analysis-contract-strengthened").ToList();

        Assert.Equal(reported, refused.Count == 1);
        if (reported) Assert.Contains("raises TypeError", refused[0].Message);
    }

    [Fact]
    public async Task DealsInheritIsNotFollowed()
    {
        const string code = """
            import deal


            class Account:
                @deal.post(lambda result: result >= 0)
                def fee(self, amount):
                    return amount


            class Premium(Account):
                @deal.inherit
                def fee(self, amount):
                    return amount - 7
            """;
        if (await Python(code) is not { } program) return;
        var results = PropertyProver.Prove(program, new SourceText());

        var premium = Assert.Single(results.Proofs, proof => proof.Function.EndsWith("Premium.fee", StringComparison.Ordinal));
        Assert.Equal(ProofOutcome.Unsupported, premium.Outcome);
        Assert.DoesNotContain(results.Findings, f => f.CheckId is "analysis-contract-weakened" or "analysis-property-broken" && f.Function!.EndsWith("Premium.fee", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACodeContractsOverrideIsHeldToThePromisesItInherits()
    {
        var program = await CSharp("""
            using System.Diagnostics.Contracts;

            public class Basket
            {
                public virtual int Total(int items)
                {
                    Contract.Requires(items >= 0);
                    Contract.Ensures(Contract.Result<int>() >= 0);
                    return items;
                }
            }

            public class Discounted : Basket
            {
                public override int Total(int items)
                {
                    return items - 3;
                }
            }
            """);
        var results = PropertyProver.Prove(program, new SourceText());

        var inherited = Assert.Single(results.Proofs, proof => proof.Function.EndsWith("Discounted.Total", StringComparison.Ordinal));
        Assert.Equal(ProofOutcome.Counterexample, inherited.Outcome);
        Assert.Contains("which it inherits", inherited.DeclaredBy);
    }

    [Theory]
    [InlineData("withdraw_fee(-3)", true)]
    [InlineData("withdraw_fee(8)", false)]
    public async Task ACallBreakingADeclaredRequirementIsReportedWithTheErrorTheLibraryRaises(string call, bool broken)
    {
        var code = "import icontract\n\n\n@icontract.require(lambda amount: amount > 0)\ndef withdraw_fee(amount):\n    return amount - 5\n\n\n" +
                   $"def caller():\n    return {call}\n";
        if (await Python(code) is not { } program) return;
        var findings = AbstractChecks.Run(program, new SourceText()).Where(f => f.CheckId == "analysis-contract-broken").ToList();

        Assert.Equal(broken, findings.Count == 1);
        if (broken) Assert.Contains("icontract.ViolationError", findings[0].Message);
    }
}
