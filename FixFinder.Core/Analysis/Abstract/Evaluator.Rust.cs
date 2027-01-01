using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// What Rust works out by rules of its own, each as rustc 1.98.1's programs were seen to do: a sum whose answer its type cannot
/// hold stops the program instead of wrapping round, a number made a smaller type drops what does not fit, and what an Option
/// holds is taken out or the program stops.
/// </summary>
public sealed partial class Evaluator
{
    private bool IsRust => language == SourceLanguage.Rust;

    /// <summary>What an expression is worth by Rust's own rules, or null where the rules every language shares say it.</summary>
    private AbstractValue? RustValue(Expr expression, AbstractState state)
    {
        switch (expression)
        {
            case Binary { HasToFit: { } type } sum when EvaluateAsShared(sum, state) is { IsNumber: true } worked:
                var held = FromType(type);
                var fitting = worked.Number.Meet(held.Number);
                return fitting.IsEmpty ? held : AbstractValue.Integer(fitting);

            case Opaque { What: RustForms.Copy, Parts: [var copied, ..] }:
                return Evaluate(copied, state);

            case Opaque { What: RustForms.TakenOut, Parts: [var option, ..] }:
                return Evaluate(option, state) is { IsNull: false } inside ? inside.WithoutNull() with { NullnessKnown = false } : AbstractValue.Unknown;

            case Opaque { What: RustForms.MadeToFit, Parts: [Cast cast] }:
                var given = Evaluate(cast.Value, state);
                var target = FromType(cast.Type);
                return given.IsOnly(ValueKind.Integer) && given.Number.Meet(target.Number) == given.Number ? given : target;

            case Opaque { What: RustForms.Numbers, Parts: [var first, var past, ..] }:
                return NumbersFrom(first, past, state);

            default:
                return null;
        }
    }

    /// <summary>The numbers from one up to, and not with, another.</summary>
    private AbstractValue NumbersFrom(Expr first, Expr past, AbstractState state)
    {
        var (start, stop) = (Evaluate(first, state), Evaluate(past, state));
        if (!start.IsNumber || !stop.IsNumber) return AbstractValue.Of(ValueKind.Range);

        var count = stop.Number.Subtract(start.Number).Meet(Interval.NonNegative);
        return new AbstractValue(ValueKind.Range, new Interval(start.Number.Low, stop.Number.High - 1), count.IsEmpty ? Interval.Exactly(0) : new Interval(0, count.High));
    }
}
