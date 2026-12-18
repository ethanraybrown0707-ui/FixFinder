using FixFinder.Core.Analysis.Flow;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>
/// What a proof needs from following a function, kept only when <see cref="SymbolicExecutor.KeepsProofs"/> asks: at each
/// assertion, every way to its failure the solver ruled out and the question that ruled it out, and the first way that
/// fails with the inputs that take it; and on every way, the sums that may pass their type's limits and the numbers that
/// are not worked out exactly, which a proof about exact numbers does not cover.
/// </summary>
public sealed partial class SymbolicExecutor
{
    /// <summary>What a way that divides with JavaScript's / or Python's true division works with, which is not exact.</summary>
    private const string InexactDivision = "a division whose answer is a floating-point number";

    /// <summary>Where JavaScript's numbers stop being exact: every whole number up to 2⁵³ is held exactly, and not all beyond.</summary>
    private static readonly Rational JavaScriptExactUpTo = new(System.Numerics.BigInteger.Pow(2, 53), 1);

    /// <summary>The assertion a block raises the failure of, when it is the block an assertion fails into; null for any other.</summary>
    private SourceSpan? AssertionFailingAt(int block) =>
        _graph.Blocks[block] is { Instructions.Count: 0, Terminator: Raise { Exception: Opaque { What: "AssertionError" } } raise } ? raise.Span : null;

    private AssertionSearch SearchAt(SourceSpan assertion)
    {
        if (!_report.Assertions.TryGetValue(assertion, out var search)) _report.Assertions[assertion] = search = new AssertionSearch();
        return search;
    }

    /// <summary>
    /// A way to an assertion's failure that no input can take: <paramref name="before"/> is the way as it was, and
    /// <paramref name="failingCase"/> the case that fails, which together have no answer.
    /// </summary>
    private void RuledOut(SourceSpan assertion, Path before, IReadOnlyList<Constraint> failingCase, bool byTheCodeAlone)
    {
        var asked = byTheCodeAlone ? [] : (IReadOnlyList<Constraint>)[.. before.Constraints, .. failingCase];
        SearchAt(assertion).RuledOut.Add(new RuledOutWay(asked, byTheCodeAlone, CanPassLimits(before), before.Inexact));
    }

    /// <summary>
    /// The first sum on a way that can pass its type's limits for some input the way allows, said with the limits; null when
    /// none can. The question is asked of the way as it is before the assertion, not with its failing case added - with it
    /// added there is no answer at all, so no sum could be shown to pass anything.
    /// </summary>
    private string? CanPassLimits(Path path)
    {
        foreach (var sum in path.Sums)
        {
            var aboveHighest = Solve(path.Constraints.Add(Constraint.Above(sum.Term, LinearTerm.Of(sum.Highest))));
            var belowLowest = Solve(path.Constraints.Add(Constraint.Below(sum.Term, LinearTerm.Of(sum.Lowest))));
            if (!aboveHighest.IsUnsatisfiable || !belowLowest.IsUnsatisfiable) return $"{sum.Said} can pass {sum.Limited}";
        }

        return null;
    }

    /// <summary>A path that has reached an assertion's failure: the first trusted one gives the inputs that make it fail.</summary>
    private void AssertionFailed(Path path, SourceSpan assertion)
    {
        var search = SearchAt(assertion);
        search.CanFail = true;
        search.Inexact ??= path.Inexact;
        if (search.Witness is { IsComplete: true }) return;

        var result = Solve(path.Constraints);
        if (result.Verdict == Verdict.Unknown)
        {
            search.Untrusted ??= "the solver could not decide whether a way that fails can be taken";
            return;
        }

        if (!result.IsSatisfiable) return;

        if (path.UnfollowedTest is { } test)
        {
            search.Untrusted ??= $"a way that fails goes through a test Axiom cannot follow, `{test}`, so it cannot say which inputs take it";
            return;
        }

        if (!Trusted(path, path.Constraints))
        {
            search.Untrusted ??= "a way that fails goes through something Axiom approximated - a product of two unknowns, a value it could not follow";
            return;
        }

        if (path.Sums.FirstOrDefault(sum => sum.Term.Evaluate(result.Model!) is var value && (value > sum.Highest || value < sum.Lowest)) is { } passed)
        {
            search.Untrusted ??= $"the inputs found to fail make {passed.Said} pass {passed.Limited}, which Axiom's exact numbers do not model";
            return;
        }

        var witness = Describe(result.Model!, path, []);
        if (search.Witness is not null && !witness.IsComplete) return;

        search.Witness = witness;
        search.FailingWay = path.Decisions;
        search.FailingConstraints = path.Constraints;
    }

    /// <summary>
    /// A sum, difference, product or negation just worked out: kept on the path with its type's limits when its language's
    /// numbers have limits, and the path marked as not exact when it worked with an unsigned number, which wraps round.
    /// </summary>
    private SymbolicValue Watched(Expr worked, SymbolicValue value, Path path)
    {
        if (value is not SymNumber { Whole: true } number) return value;
        if (worked is Binary { Operator: not (BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply) }) return value;

        var operandTypes = IrWalk.Names(worked).Select(name => _declared.TryGetValue(name, out var type) ? type.Name : null).OfType<string>().ToList();
        if (operandTypes.FirstOrDefault(IsUnsigned) is { } unsigned)
        {
            path.Inexact ??= $"`{Quote(worked)}` works with an unsigned {unsigned}, which wraps round past its limits";
            return value;
        }

        if (LimitsFor(operandTypes) is not var (lowest, highest, limited)) return value;

        var said = $"`{Quote(worked)}` on line {worked.Span.Line}";
        path.Sums = path.Sums.Add(new LimitedSum(number.Term, lowest, highest, said, limited));
        _report.SumsWatched++;
        return value;
    }

    private static bool IsUnsigned(string type) =>
        type is "uint" or "ulong" or "ushort" or "byte" or "UInt32" or "UInt64" or "UInt16" or "uint8" or "uint16" or "uint32" or "uint64" or "uintptr";

    /// <summary>
    /// The limits a whole-number sum has in this language, from the types of what it adds: in Java, C#, C and C++ a sum of
    /// ints - or shorts, bytes and chars, which are made ints first - is an int, and a sum with a long in it a long (C and
    /// C++'s long is taken as 32 bits, as it is on Windows, so a sum near them is never taken as safe); Go's int is 64 bits;
    /// JavaScript's numbers are exact up to 2⁵³; Python's whole numbers have no limits at all.
    /// </summary>
    private (Rational Lowest, Rational Highest, string Limited)? LimitsFor(IReadOnlyList<string> operandTypes)
    {
        static (Rational, Rational, string) Bits(int bits, string named)
        {
            var half = System.Numerics.BigInteger.Pow(2, bits - 1);
            var shown = System.Globalization.CultureInfo.InvariantCulture;
            return (-new Rational(half, 1), new Rational(half - 1, 1), $"{named}'s limits, {(-half).ToString("N0", shown)} to {(half - 1).ToString("N0", shown)}");
        }

        var longest = operandTypes.Any(type => type is "long" or "Long" or "Int64" or "nint" or "int64");

        return _language switch
        {
            SourceLanguage.Python => null,
            SourceLanguage.JavaScript => (-JavaScriptExactUpTo, JavaScriptExactUpTo, "2⁵³ (9,007,199,254,740,992), past which JavaScript's numbers are not all exact"),
            SourceLanguage.Go when operandTypes.Count > 0 && operandTypes.All(type => type is "int32" or "rune") => Bits(32, "int32"),
            SourceLanguage.Go when operandTypes.Count > 0 && operandTypes.All(type => type == "int16") => Bits(16, "int16"),
            SourceLanguage.Go when operandTypes.Count > 0 && operandTypes.All(type => type == "int8") => Bits(8, "int8"),
            SourceLanguage.Go => Bits(64, "int"),
            SourceLanguage.C or SourceLanguage.Cpp => Bits(32, longest ? "long (32 bits on Windows)" : "int"),
            _ when longest => Bits(64, "long"),
            _ => Bits(32, "int"),
        };
    }

    /// <summary>Whether a condition has a part Axiom could not turn into constraints, which goes both ways with nothing to tell them apart.</summary>
    private static bool Undecides(Condition condition) => condition switch
    {
        Known or Atom => false,
        AllOf both => Undecides(both.Left) || Undecides(both.Right),
        AnyOf either => Undecides(either.Left) || Undecides(either.Right),
        Negation negation => Undecides(negation.Inner),
        _ => true,
    };

    /// <summary>A number written with a point, which is a floating-point number in every language Axiom follows.</summary>
    private SymbolicValue Inexactly(Literal real, Path path)
    {
        path.Inexact ??= $"the floating-point number {Quote(real)}";
        return Constant(real);
    }
}
