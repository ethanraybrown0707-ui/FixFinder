using System.Numerics;
using System.Text;
using FixFinder.Core.Analysis.Solver;
using FixFinder.Core.Analysis.Symbolic;

namespace FixFinder.Core.Analysis.Proofs;

/// <summary>
/// A question Axiom asked its solver, written in SMT-LIB 2 - the language every SMT solver reads - so that it can be read by
/// a person, kept as evidence, and asked again of another solver, such as Z3 or cvc5, to check the answer independently.
/// </summary>
public static class SmtLib
{
    /// <summary>
    /// The constraints as one SMT-LIB 2 script: a constant for each symbol, Int for whole numbers and Real for the rest, with
    /// a comment saying what it stands for; each constraint asserted, scaled to whole coefficients so that it reads the same
    /// in either kind of arithmetic; then check-sat.
    /// </summary>
    /// <param name="asking">What the question is, as a comment at its top: "is there a way to line 12 on which `total &gt;= 0` fails?".</param>
    public static string Write(IReadOnlyList<Constraint> constraints, SymbolTable symbols, string asking)
    {
        var used = constraints.SelectMany(c => c.Term.Symbols).Distinct().Order().ToList();
        var anyReal = used.Any(id => !symbols.IsWhole(id));
        var anyWhole = used.Any(symbols.IsWhole);

        var script = new StringBuilder();
        script.Append("; ").Append(OneLine(asking)).Append('\n');
        script.Append("(set-logic ").Append(anyReal && anyWhole ? "QF_LIRA" : anyReal ? "QF_LRA" : "QF_LIA").Append(")\n");

        foreach (var id in used)
            script.Append("(declare-const s").Append(id).Append(symbols.IsWhole(id) ? " Int)" : " Real)").Append(" ; ").Append(OneLine(symbols[id].Describes)).Append('\n');

        foreach (var constraint in constraints) script.Append("(assert ").Append(Asserted(constraint, symbols)).Append(")\n");

        script.Append("(check-sat)\n");
        return script.ToString();
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");

    /// <summary>
    /// One constraint - a term compared with zero - with its coefficients made whole by the smallest common multiple of their
    /// denominators. A term with a real number in it is written in real arithmetic throughout, its whole numbers turned real
    /// with to_real, as SMT-LIB does not mix the two in one sum.
    /// </summary>
    private static string Asserted(Constraint constraint, SymbolTable symbols)
    {
        var term = constraint.Term;
        var scale = term.Coefficients.Values.Append(term.Constant).Aggregate(BigInteger.One, (common, value) => Lcm(common, value.Denominator));
        var whole = term.Coefficients.Keys.All(symbols.IsWhole);

        var parts = term.Coefficients
            .Select(pair => Times(pair.Value * new Rational(scale, 1), whole || !symbols.IsWhole(pair.Key) ? $"s{pair.Key}" : $"(to_real s{pair.Key})", whole))
            .ToList();
        var constant = term.Constant * new Rational(scale, 1);
        if (!constant.IsZero || parts.Count == 0) parts.Add(Number(constant.Numerator, whole));

        var sum = parts.Count == 1 ? parts[0] : $"(+ {string.Join(' ', parts)})";
        var zero = whole ? "0" : "0.0";

        return constraint.Relation switch
        {
            Relation.LessOrEqual => $"(<= {sum} {zero})",
            Relation.Less => $"(< {sum} {zero})",
            Relation.Equal => $"(= {sum} {zero})",
            _ => $"(not (= {sum} {zero}))",
        };
    }

    private static string Times(Rational coefficient, string symbol, bool whole) =>
        coefficient == Rational.One ? symbol : $"(* {Number(coefficient.Numerator, whole)} {symbol})";

    /// <summary>A whole number as SMT-LIB writes it: a negative one as (- n), and with .0 where the arithmetic is real.</summary>
    private static string Number(BigInteger value, bool wholeContext)
    {
        var digits = BigInteger.Abs(value).ToString(System.Globalization.CultureInfo.InvariantCulture) + (wholeContext ? "" : ".0");
        return value.Sign < 0 ? $"(- {digits})" : digits;
    }

    private static BigInteger Lcm(BigInteger a, BigInteger b) => a / BigInteger.GreatestCommonDivisor(a, b) * b;
}
