using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Solver;

namespace FixFinder.Core.Analysis.Symbolic;

/// <summary>How a path goes on in Swift, by the same rules, seen in Swift 6.4.4's programs, that <see cref="Abstract.Evaluator"/> follows.</summary>
public sealed partial class SymbolicExecutor
{
    private bool IsSwift => _language == SourceLanguage.Swift;

    /// <summary>What an expression is worth on the path by Swift's own rules, or null where the rules every language shares say it.</summary>
    private SymbolicValue? SwiftValue(Expr expression, Path path)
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
            case Opaque { What: SwiftForms.Copy, Parts: [var copied, ..] }:
                return Evaluate(copied, path);

            // nil only where nothing more is typed, which ! says does not happen.
            case Call { Callee: Name { Identifier: "readLine" }, Arguments.Count: 0 } read when !IsOwn("readLine"):
                return FoundOrNot(read, Typed(read.Span.Line, path), path);

            case Opaque { What: SwiftForms.SaidToBeThere, Parts: [Call { Callee: Name { Identifier: "readLine" }, Arguments.Count: 0 } asked] } when !IsOwn("readLine"):
                return Typed(asked.Span.Line, path);

            // Int(typed)! is the number typed, where one is.
            case Opaque { What: SwiftForms.SaidToBeThere, Parts: [Opaque { What: SwiftForms.NumberRead, Parts: [var text] }] } when Evaluate(text, path) is SymText { TypedAt: { } line } typed:
                return Parsed(typed, line, whole: true, path);

            case Opaque { What: SwiftForms.NumberRead, Parts: [var text] } number:
                return Evaluate(text, path) is SymText { TypedAt: { } at } given ? FoundOrNot(number, Parsed(given, at, whole: true, path), path) : SymUnknown.Value;

            // marks.first! stops the program where marks is empty, and nowhere else.
            case Opaque { What: SwiftForms.SaidToBeThere, Parts: [Opaque { What: SwiftForms.AnItemIfAny, Parts: [var items, ..] }] } one when Evaluate(items, path) is SymSequence or SymText:
                var size = Evaluate(items, path) is SymSequence listed ? listed.Length : ((SymText)Evaluate(items, path)).Length;
                Check("analysis-empty-collection", one.Span, path, items, [[Constraint.Same(size, 0)]], [Constraint.AtLeast(size, 1)], items);
                if (!Constrain(path, [Constraint.AtLeast(size, 1)])) throw new PathEnded();
                return SymUnknown.Value;

            case Opaque { What: SwiftForms.AnItemIfAny, Parts: [var items, ..] } any:
                foreach (var part in any.Parts.Skip(1)) Evaluate(part, path);
                return Evaluate(items, path) switch
                {
                    SymSequence { Length: var many } => Choose(any, Condition.Of(Constraint.AtLeast(many, 1)), path) ? new SymOther("an item") : SymNull.Value,
                    SymText { Length: var letters } => Choose(any, Condition.Of(Constraint.AtLeast(letters, 1)), path) ? new SymOther("an item") : SymNull.Value,
                    _ => SymUnknown.Value,
                };

            case Opaque { What: SwiftForms.SaidToBeThere, Parts: [var said, ..] } sure:
                var there = Evaluate(said, path);
                GoneThrough(sure.Span, path, said, there);
                return there;

            case Opaque { What: SwiftForms.Text } made:
                foreach (var part in made.Parts) Evaluate(part, path);
                return new SymText(ApproximateLength(path));

            // The way gone on with is one where the number fits, and so stays as it is.
            case Opaque { What: SwiftForms.MadeToFit, Parts: [Cast cast] }:
                if (Evaluate(cast.Value, path) is SymNumber { Whole: true } fitted && Limits(cast.Type.Name) is { } fits &&
                    Constrain(path, [Constraint.AtLeast(fitted.Term, LinearTerm.Of(fits.Low)), Constraint.AtMost(fitted.Term, LinearTerm.Of(fits.High))]))
                    return fitted;
                return FromType(cast.Type, "an approximation", SymbolOrigin.Approximation, path);

            case Member { MemberName: SwiftForms.Size, Target: not Name } measured when MemberValue(measured, path) is not SymNumber:
                return new SymNumber(ApproximateLength(path), true);

            case Opaque { What: SwiftForms.WorkedOut } worked:
                foreach (var part in worked.Parts) Evaluate(part, path);
                return Approximate(true);

            case Opaque { What: SwiftForms.Numbers, Parts: [var first, var past, ..] } numbers:
                return NumbersFrom(numbers, first, past, path);

            // 1...count stops the program where count is less than 1.
            case Opaque { What: SwiftForms.RangeMade, Parts: [var from, var to, ..] } range:
                if (Evaluate(from, path) is not SymNumber start || Evaluate(to, path) is not SymNumber end) return SymUnknown.Value;
                var goesOn = Constraint.AtLeast(end.Term, start.Term);
                Check(Failures.RangeBackwards, range.Span, path, to, [[Constraint.Below(end.Term, start.Term)]], [goesOn]);
                if (!Constrain(path, [goesOn])) throw new PathEnded();
                return SymUnknown.Value;

            default:
                return null;
        }
    }

    /// <summary>What was asked for, or nil where there is none of it: both ways are followed, and which one a program takes is for what it is run with.</summary>
    private SymbolicValue FoundOrNot(Expr asked, SymbolicValue found, Path path)
    {
        var foundNothing = $"{Subject(asked)} is {NullWord}";
        if (!Choose(asked, Condition.Either, path))
        {
            path.Facts = path.Facts.Remove(foundNothing);
            return found;
        }

        path.OutsideDecided = true;
        path.Facts = path.Facts.Add(foundNothing);
        return SymNull.Value;
    }

    /// <summary>
    /// What a function of an array, a set or a dictionary gives and changes, where Swift's library says; not known for every other, whose
    /// name the analyses of another language may take for one of theirs.
    /// </summary>
    private SymbolicValue? SwiftMethod(Member member, SymbolicValue holder, IReadOnlyList<SymbolicValue> given, Call call, Path path)
    {
        if (holder is not SymSequence items) return null;

        var method = member.MemberName;
        void Becomes(LinearTerm length)
        {
            if (VariableOf(member.Target) is { } owner) Changed(path, owner, items with { Length = length, Items = null });
        }

        switch (method)
        {
            case "append" or "add" or "addAll" or "removeFirst" or "removeLast" or "clear" or "sort" or "reverse" or "contains":
            case "get" when items.Kind == CollectionKind.Dictionary:
                return MethodValue(member, holder, given, call, path);

            case "RemoveAt" when given is [SymNumber { Whole: true } position]:
                CheckIndex(call.Span, items.Length, position.Term, path, call.Arguments[0].Value, member.Target);
                Becomes(items.Length - LinearTerm.Of(1));
                return SymUnknown.Value;

            // An item can be put just past the last one, and no further.
            case "Insert" when given is [_, SymNumber { Whole: true }]:
                Becomes(items.Length + LinearTerm.Of(1));
                return SymUnknown.Value;

            case "poll" when given.Count == 0:
                if (!Choose(call, Condition.Of(Constraint.AtLeast(items.Length, 1)), path)) return SymNull.Value;
                Becomes(items.Length - LinearTerm.Of(1));
                return SymUnknown.Value;

            case "map" or "sorted" or "shuffled" or "reversed":
                if (given.Count > 0) AfterUnknownCall(call, given, path);
                return new SymSequence(CollectionKind.List, items.Length);

            case "filter" or "compactMap" or "dropFirst" or "dropLast" or "prefix" or "suffix":
                if (given.Count > 0) AfterUnknownCall(call, given, path);
                var length = ApproximateLength(path);
                return Within(new SymSequence(items.Kind == CollectionKind.Set && method == "filter" ? CollectionKind.Set : CollectionKind.List, length), length, items.Length, path);

            default:
                return null;
        }
    }
}
