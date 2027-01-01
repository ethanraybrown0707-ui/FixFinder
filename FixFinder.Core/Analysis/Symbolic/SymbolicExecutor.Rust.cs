using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>How a path goes on in Rust, by the same rules, seen in rustc 1.98.1's programs, that <see cref="Abstract.Evaluator"/> follows.</summary>
public sealed partial class SymbolicExecutor
{
    private bool IsRust => _language == SourceLanguage.Rust;

    /// <summary>
    /// A test that is not followed: which variant a value is, how two values of a type of the program's own compare. It is so or
    /// not on its own, and the witness says which. A second one, of something else, may be tied to the first - item is not
    /// below the one at first where it is above the one at last - so a path that rests on two is not one the program is sure to take.
    /// </summary>
    private Condition Asked(Opaque test, Path path)
    {
        var roundsOfLoops = string.Join(",", path.Visits.OrderBy(visits => visits.Key));
        var about = $"{string.Join(", ", test.Parts.Select(IrText.Of))}|{roundsOfLoops}|";
        var key = about + Quote(test);
        if (!path.Asked.TryGetValue(key, out var bit))
        {
            path.AskedOf ??= about;
            if (path.AskedOf != about) path.Approximated = true;

            bit = _symbols.New($"`{Quote(test)}`", SymbolOrigin.Flag);
            path.Constraints = path.Constraints.AddRange([Constraint.AtLeast(bit, 0), Constraint.AtMost(bit, 1)]);
            path.Asked = path.Asked.SetItem(key, bit);
        }

        return Condition.Of(Constraint.AtLeast(bit, 1));
    }

    /// <summary>What an expression is worth on the path by Rust's own rules, or null where the rules every language shares say it.</summary>
    private SymbolicValue? RustValue(Expr expression, Path path)
    {
        switch (expression)
        {
            // Taking more from a number with nothing below 0 than it is stops the program, so what is left is never below 0 after.
            case Binary { Operator: BinaryOperator.Subtract, HasToFit: { } type } taken when Limits(type.Name) is { Low.IsZero: true } && BinaryValue(taken, path) is SymNumber left:
                var enough = Constraint.AtLeast(left.Term, 0);
                Check(Failures.BelowZero, taken.Span, path, taken, [[Constraint.Below(left.Term, 0)]], [enough]);
                if (!Constrain(path, [enough])) throw new PathEnded();
                return left;

            // A copy has items of its own: what is done to one of the two is not done to the other.
            case Opaque { What: RustForms.Copy, Parts: [var copied, ..] }:
                return Evaluate(copied, path);

            case Opaque { What: RustForms.TakenOut, Parts: [var option, ..] } holding:
                var held = Evaluate(option, path);
                foreach (var said in holding.Parts.Skip(1)) Evaluate(said, path);
                Dereferenced(holding.Span, path, option, held);
                return held;

            // The way gone on with is one where the number fits, and so stays as it is: marks.len() as i32 is 0 where marks is empty.
            case Opaque { What: RustForms.MadeToFit, Parts: [Cast cast] }:
                if (Evaluate(cast.Value, path) is SymNumber { Whole: true } number && Limits(cast.Type.Name) is { } fits &&
                    Constrain(path, [Constraint.AtLeast(number.Term, LinearTerm.Of(fits.Low)), Constraint.AtMost(number.Term, LinearTerm.Of(fits.High))]))
                    return number;
                return FromType(cast.Type, "an approximation", SymbolOrigin.Approximation, path);

            // How many matrix[0] holds is not kept from one reading of it to the next, so nothing rests on its being any number.
            case Member { MemberName: "Length", Target: not Name } measured when MemberValue(measured, path) is not SymNumber:
                return new SymNumber(ApproximateLength(path), true);

            case Opaque { What: RustForms.WorkedOut } worked:
                foreach (var part in worked.Parts) Evaluate(part, path);
                return Approximate(true);

            case Opaque { What: RustForms.Numbers, Parts: [var first, var past, ..] } numbers:
                return NumbersFrom(numbers, first, past, path);

            default:
                return null;
        }
    }

    /// <summary>The numbers from one up to, and not with, another, by the step that is the third part where there is one.</summary>
    private SymbolicValue NumbersFrom(Opaque numbers, Expr first, Expr past, Path path)
    {
        var (start, stop) = (AsNumber(first, Evaluate(first, path), path, whole: true), AsNumber(past, Evaluate(past, path), path, whole: true));
        var step = numbers.Parts.Count > 2 && Evaluate(numbers.Parts[2], path) is SymNumber { Term: { IsConstant: true, Constant: var size } } && size.IsInteger && !size.IsZero ? size : (Rational?)null;
        return step switch
        {
            null => new SymOther(numbers.What),
            { Sign: < 0 } back => new SymRange(stop.Term - LinearTerm.Of(1), start.Term - LinearTerm.Of(1), back),
            { } forward => new SymRange(start.Term, stop.Term, forward),
        };
    }
}
