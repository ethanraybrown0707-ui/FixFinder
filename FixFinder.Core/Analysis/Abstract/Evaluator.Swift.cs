using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Abstract;

/// <summary>
/// What Swift works out by rules of its own, each as Swift 6.4.4's programs were seen to do: a sum whose answer its type cannot hold
/// stops the program, <c>!</c> gives what is there or stops it, and an array given to another name is a copy.
/// </summary>
public sealed partial class Evaluator
{
    private bool IsSwift => language == SourceLanguage.Swift;

    /// <summary>What an expression is worth by Swift's own rules, or null where the rules every language shares say it.</summary>
    private AbstractValue? SwiftValue(Expr expression, AbstractState state)
    {
        switch (expression)
        {
            case Binary { HasToFit: { } type } sum when EvaluateAsShared(sum, state) is { IsNumber: true } worked:
                var held = FromType(type);
                var fitting = worked.Number.Meet(held.Number);
                return fitting.IsEmpty ? held : AbstractValue.Integer(fitting);

            case Opaque { What: SwiftForms.Copy, Parts: [var copied, ..] }:
                return Evaluate(copied, state);

            case Opaque { What: SwiftForms.SaidToBeThere, Parts: [var said, ..] }:
                return Evaluate(said, state) is { IsNull: false } there ? there.WithoutNull() with { NullnessKnown = true } : AbstractValue.Unknown;

            case Opaque { What: SwiftForms.AnItemIfAny, Parts: [var items, ..] } when Evaluate(items, state) is var asked && asked.IsOnly(ValueKind.Sized):
                return asked.Length is { IsEmpty: false, High: <= 0 } ? AbstractValue.Null : AbstractValue.Unknown;

            case Opaque { What: SwiftForms.Text }:
                return AbstractValue.Text(Interval.NonNegative);

            case Opaque { What: SwiftForms.Numbers, Parts: [var first, var past, ..] }:
                return NumbersFrom(first, past, state);

            case Opaque { What: SwiftForms.MadeToFit, Parts: [Cast cast] }:
                var given = Evaluate(cast.Value, state);
                var target = FromType(cast.Type);
                return given.IsOnly(ValueKind.Integer) && given.Number.Meet(target.Number) == given.Number ? given : target;

            case Call { Callee: Member { Target: var asked, MemberName: var method }, Arguments: var handed } call when CallReturns?.Invoke(call) is null:
                var holder = Evaluate(asked, state);
                return holder.IsOnly(ValueKind.List | ValueKind.Set) ? OfASwiftCollection(method, handed.Count, holder) : null;

            default:
                return null;
        }
    }

    /// <summary>The kinds of collection only Swift has a name for, or null for any other type.</summary>
    private static AbstractValue? SwiftCollection(string type) => type switch
    {
        "Array" or "ContiguousArray" or "ArraySlice" => AbstractValue.Of(ValueKind.List),
        "Range" or "ClosedRange" => AbstractValue.Of(ValueKind.Range),
        "byte" => AbstractValue.Integer(new Interval(0, byte.MaxValue)),
        _ => null,
    };

    private static AbstractValue? OfASwiftCollection(string method, int arguments, AbstractValue items)
    {
        var length = items.Length.Meet(Interval.NonNegative);
        return method switch
        {
            "map" or "sorted" or "shuffled" or "reversed" => AbstractValue.Sized(ValueKind.List, length),
            "filter" or "compactMap" or "prefix" or "suffix" => AbstractValue.Sized(items.IsOnly(ValueKind.Set) && method == "filter" ? ValueKind.Set : ValueKind.List, new Interval(0, length.High)),
            "dropFirst" or "dropLast" when arguments == 0 => AbstractValue.Sized(ValueKind.List, new Interval(Math.Max(0, length.Low - 1), Math.Max(0, length.High - 1))),
            "dropFirst" or "dropLast" => AbstractValue.Sized(ValueKind.List, new Interval(0, length.High)),
            "contains" => AbstractValue.Boolean,
            _ => null,
        };
    }
}
