using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// The ways a Swift program stops that no other language has, each as a program Swift 6.4.4 built was seen to stop: <c>name!</c> where
/// name is nil, a range that ends before it starts, and a number with nothing below 0 taken below it.
/// </summary>
public static partial class AbstractChecks
{
    private sealed partial class FunctionChecks
    {
        private bool IsSwift => evaluator.Language == SourceLanguage.Swift;

        private void CheckSwift(Expr expression, AbstractState state)
        {
            switch (expression)
            {
                case Binary { HasToFit: { } type } sum:
                    CheckFits(sum, type, state);
                    break;

                case Opaque { What: SwiftForms.SaidToBeThere, Parts: [Opaque { What: SwiftForms.AnItemIfAny, Parts: [var items, ..] }] } first:
                    CheckHasAnItem(first, items, state);
                    break;

                case Opaque { What: SwiftForms.SaidToBeThere, Parts: [var said, ..] } sure:
                    CheckNotNull(said, sure, state, $"`{Quote(sure)}`", Failures.UsingNothing(SourceLanguage.Swift));
                    break;

                case Opaque { What: SwiftForms.RangeMade, Parts: [var from, var to, ..] } range:
                    CheckRange(range, from, to, state);
                    break;

                case Call { Callee: Member { Target: var list, MemberName: "RemoveAt" }, Arguments: [{ Value: var position }] } removed:
                    CheckIndex(new ElementAccess(removed.Span, list, position), state);
                    break;
            }
        }

        /// <summary><c>marks.first!</c>, which is nil where marks is empty.</summary>
        private void CheckHasAnItem(Opaque first, Expr items, AbstractState state)
        {
            if (evaluator.Evaluate(items, state) is not { } asked || !asked.IsOnly(ValueKind.List | ValueKind.Set | ValueKind.Dictionary)) return;

            var failure = Failures.TakingFromEmpty(SourceLanguage.Swift, Quote(first));
            if (asked.Length is { IsExact: true, Low: 0 })
                Report("analysis-empty-collection", first.Span, $"`{Quote(items)}` is empty here, so `{Quote(first)}` fails with {failure}", Severity.Error, Confidence.Certain);
            else if (asked.Length is { Low: 0, High: >= 1 } && !double.IsPositiveInfinity(asked.Length.High) && Followable(items))
                Report("analysis-empty-collection", first.Span, $"`{Quote(items)}` can still be empty here, so `{Quote(first)}` can fail with {failure}", Severity.Error, Confidence.Possible);
        }

        /// <summary><c>1...marks.count</c>, which stops the program where marks is empty: 0 is below the 1 it starts at.</summary>
        private void CheckRange(Opaque range, Expr from, Expr to, AbstractState state)
        {
            var (start, end) = (evaluator.Evaluate(from, state), evaluator.Evaluate(to, state));
            if (!start.IsOnly(ValueKind.Integer) || !end.IsOnly(ValueKind.Integer) || start.Number.IsEmpty || end.Number.IsEmpty) return;

            var further = end.Number.Subtract(start.Number);
            if (further.High < 0)
                Report(Failures.RangeBackwards, range.Span, $"`{Quote(range)}` always ends before it starts here, so it fails with {Failures.MakingARangeBackwards}", Severity.Error, Confidence.Certain);
            else if (further.Low < 0 && !double.IsNegativeInfinity(further.Low) && Followable(Given(from)) && Followable(Given(to)))
                Report(Failures.RangeBackwards, range.Span, $"`{Quote(range)}` can end before it starts here, and then it fails with {Failures.MakingARangeBackwards}", Severity.Error, Confidence.Possible);
        }

        /// <summary>What a name the reader made was given, where it is given one thing once: marks.count - 1, kept while the range is made.</summary>
        private Expr Given(Expr kept) =>
            kept is Name { Identifier: var name } && MadeNames.IsMade(name) &&
            IrWalk.Statements(graph.Function.Body).OfType<Declare>().Where(declared => declared.Variable == name).ToList() is [{ Initial: { } value }] ? value : kept;
    }
}
