using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>What the checks take into account only in Bash.</summary>
public static partial class AbstractChecks
{
    private sealed partial class FunctionChecks
    {
        private bool IsBash => evaluator.Language == SourceLanguage.Bash;

        /// <summary>
        /// Whether a test asks after a setting rather than a value: <c>[ "$verbose" = true ]</c> of a variable the script only ever gives values
        /// written out, or <c>[ "$MAX_TRIES" -gt 0 ]</c>. Bash has no true or false, so what other languages write <c>if verbose:</c> is
        /// a comparison here, and is left alone as that is.
        /// </summary>
        private bool AsksAfterASetting(Expr condition) => condition switch
        {
            Unary { Operator: UnaryOperator.Not, Operand: var denied } => AsksAfterASetting(denied),
            Binary { Left: Name { Identifier: var first }, Right: Literal } test => IsConstantName(first) || IsASwitch(first, test),
            Binary { Left: Literal, Right: Name { Identifier: var second } } test => IsConstantName(second) || IsASwitch(second, test),
            Binary { Left: Name { Identifier: var one }, Right: Name { Identifier: var other } } => IsConstantName(one) && IsConstantName(other),
            _ => false,
        };

        private bool IsASwitch(string name, Binary test) => test.Operator is BinaryOperator.Equal or BinaryOperator.NotEqual && Switches.Contains(name);
    }
}
