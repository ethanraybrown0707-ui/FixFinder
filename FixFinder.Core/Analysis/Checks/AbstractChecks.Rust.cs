using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// The ways a Rust program stops that no other language has, each as a program rustc 1.98.1 built was seen to stop: a sum its
/// type cannot hold, most often a usize taken below 0, and <c>unwrap()</c> on a None.
/// </summary>
public static partial class AbstractChecks
{
    private sealed partial class FunctionChecks
    {
        private bool IsRust => evaluator.Language == SourceLanguage.Rust;

        private void CheckRust(Expr expression, AbstractState state)
        {
            switch (expression)
            {
                case Binary { HasToFit: { } type } sum:
                    CheckFits(sum, type, state);
                    break;

                case Opaque { What: RustForms.TakenOut, Parts: [var option, ..] } taken:
                    CheckNotNull(option, taken, state, $"`{Quote(taken)}`", Failures.TakingOutOfNone(Quote(taken)));
                    break;
            }
        }

        /// <summary><c>marks.len() as i32</c>, which is 0 where the length is.</summary>
        private bool MadeFromWhatStartsAtZero(Expr divisor, AbstractState state) =>
            divisor is Opaque { What: RustForms.MadeToFit, Parts: [Cast { Value: var made }] } && evaluator.Evaluate(made, state).Number.Low == 0;

        private void CheckFits(Binary sum, IrType type, AbstractState state)
        {
            var (left, right) = (evaluator.Evaluate(sum.Left, state), evaluator.Evaluate(sum.Right, state));
            var holds = evaluator.FromType(type).Number;
            if (!left.IsOnly(ValueKind.Integer) || !right.IsOnly(ValueKind.Integer) || holds.IsEmpty) return;

            var answer = sum.Operator switch
            {
                BinaryOperator.Add => left.Number.Add(right.Number),
                BinaryOperator.Subtract => left.Number.Subtract(right.Number),
                _ => left.Number.Multiply(right.Number),
            };
            if (answer.IsEmpty) return;

            if (holds.Low == 0 && answer.High < 0)
            {
                Report(Failures.BelowZero, sum.Span,
                    $"`{Quote(sum)}` is always below 0 here, and its type holds nothing below 0, so it fails with {Failures.TakingBelowZero(evaluator.Language)}", Severity.Error, Confidence.Certain);
            }
            else if (holds.Low == 0 && answer.Low < 0 && (sum.Right is Literal || sum.Left is Member { MemberName: "Length" }) && Followable(sum))
            {
                // marks.len() - 1 where marks may be empty, or count - 1 where count may be 0: said only if a way to it is found.
                Report(Failures.BelowZero, sum.Span,
                    $"`{Quote(sum)}` can be below 0 here, and its type holds nothing below 0, so it can fail with {Failures.TakingBelowZero(evaluator.Language)}", Severity.Error, Confidence.Possible);
            }
        }
    }
}
