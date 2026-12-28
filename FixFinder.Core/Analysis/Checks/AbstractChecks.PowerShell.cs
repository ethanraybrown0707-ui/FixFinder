using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// The failures PowerShell has that no other language does, or has in fewer places, each as Windows PowerShell 5.1 was seen
/// to fail: reading a property of $null, or a place past the end of an array, gives $null with no error, while calling a
/// method on $null, setting a property of it, writing past either end of an array and adding to an array are errors.
/// </summary>
public static partial class AbstractChecks
{
    private sealed partial class FunctionChecks
    {
        private bool IsPowerShell => evaluator.Language == SourceLanguage.PowerShell;

        /// <summary>What PowerShell goes through item by item and has a fixed size: an array, and 1..5, which is one.</summary>
        private const ValueKind FixedSizeArray = ValueKind.Tuple | ValueKind.Range;

        /// <summary>A property given a value, or an item written by its place: <c>$user.Name = "Ann"</c>, <c>$marks[3] = 70</c>.</summary>
        private void CheckPowerShellWrite(Expr target, AbstractState state)
        {
            switch (target)
            {
                case Member { Target: not Literal } property:
                    CheckNotNull(property.Target, property, state, $"setting `.{property.MemberName}`", Failures.SettingAPropertyOfNothing(property.MemberName));
                    break;

                case ElementAccess element:
                    var array = evaluator.Evaluate(element.Target, state);
                    var place = evaluator.Evaluate(element.Key, state);
                    if (!array.IsOnly(FixedSizeArray | ValueKind.List) || !array.NullnessKnown || !place.IsOnly(ValueKind.Integer) || !place.NullnessKnown || array.Length.IsEmpty) return;

                    // $marks[-1] is the last item, so a place is only before the start when it counts back past the first.
                    if (place.Number.Low < array.Length.High && place.Number.High >= -array.Length.High) return;

                    var fixedSize = array.IsOnly(FixedSizeArray);
                    if (!fixedSize && !array.IsOnly(ValueKind.List)) return;

                    Report("analysis-index-out-of-range", element.Span,
                        $"`{Quote(element.Target)}` {HowMany(array.Length)} here, so setting `{Quote(element)}` fails with " +
                        (fixedSize ? Failures.OutsideTheList(SourceLanguage.PowerShell) : "the error \"Index was out of range. Must be non-negative and less than the size of the collection.\""),
                        Severity.Error, Confidence.Certain, raises: [fixedSize ? "IndexOutOfRangeException" : "ArgumentOutOfRangeException"]);
                    break;
            }
        }

        private static string HowMany(Interval length) => length is { IsExact: true, Low: 0 } ? "is empty" : length.IsExact ? $"has {length.Low} item{(length.Low == 1 ? "" : "s")}" : $"has at most {length.High} items";

        /// <summary>
        /// $null on the bottom of a division is 0: <c>10 / $null</c> is "Attempted to divide by zero." too. One whose top may be a
        /// Double gives Infinity instead, so only a whole number or $null over it is said to fail.
        /// </summary>
        private void CheckDividingByNothing(Binary division, AbstractValue dividend, AbstractValue divisor)
        {
            if (divisor.IsNull && dividend.NullnessKnown && dividend.IsOnly(ValueKind.Integer | ValueKind.Boolean | ValueKind.Null))
                Report("analysis-division-by-zero", division.Span,
                    $"`{Quote(division.Right)}` is $null here, which divides as 0, so `{Quote(division)}` fails with {Failures.DividingByZero(SourceLanguage.PowerShell)}",
                    Severity.Error, Confidence.Certain);
        }

        /// <summary>
        /// Whether what is divided is a whole number when what the divisor counts is empty. <c>$sum += $mark</c> may make $sum a
        /// Double, and a Double over 0 is no error - but with no marks the loop never runs, $sum is the whole 0 it started as, and
        /// <c>$sum / $marks.Count</c> is "Attempted to divide by zero."
        /// </summary>
        private bool WholeWhenNothingIsWalked(Binary division)
        {
            var statements = IrWalk.Statements(graph.Function.Body).ToList();
            var measured = division.Right is Name { Identifier: var count }
                ? statements.OfType<Assign>().Where(assign => assign.Target is Name { Identifier: var set } && set == count).ToList() is [{ Compound: null, Value: var only }] ? only : null
                : division.Right;
            if (measured is null || WhatIsMeasured(measured) is not Name { Identifier: var collection }) return false;

            var notRun = statements.Where(statement => statement switch
            {
                ForEach loop => WhatIsWalked(loop.Items) is Name { Identifier: var walked } && walked == collection,
                For { Setup: [Assign { Value: Literal { Value: long and >= 0 } }], Condition: { } test } => StopsAtTheCount(test),
                _ => false,
            }).SelectMany(loop => IrWalk.Statements([loop])).ToHashSet<Stmt>(ReferenceEqualityComparer.Instance);
            return notRun.Count > 0 && IsWholeThen(division.Left);

            bool StopsAtTheCount(Expr test) => test is Binary { Operator: BinaryOperator.Less, Right: var limit } && WhatIsMeasured(limit) is Name { Identifier: var limiting } && limiting == collection;

            bool IsWholeThen(Expr value) => value switch
            {
                Literal { Kind: LiteralKind.Integer } => true,
                Binary { Operator: BinaryOperator.Add or BinaryOperator.Subtract or BinaryOperator.Multiply } joined => IsWholeThen(joined.Left) && IsWholeThen(joined.Right),
                Name { Identifier: var name } => graph.Function.Parameters.All(parameter => parameter.Name != name) &&
                    statements.OfType<Assign>().Where(assign => assign.Target is Name { Identifier: var set } && set == name && !notRun.Contains(assign)).ToList()
                        is [{ Compound: null, Value: Literal { Kind: LiteralKind.Integer } }],
                _ => false,
            };
        }

        /// <summary>
        /// Text with no digit in it made a number: <c>[int]'twelve'</c>. PowerShell reads many texts as numbers - '1,000', ' 12 ', '0x1F', and
        /// '' as 0 - so only one that none of its number types was seen to take is said to fail.
        /// </summary>
        private void CheckTextMadeANumber(Expr conversion, string into, string text)
        {
            var fullName = into switch { "int" => "System.Int32", "long" => "System.Int64", "double" => "System.Double", "decimal" => "System.Decimal", _ => null };
            if (fullName is null || text.Length == 0 || text.Any(char.IsAsciiDigit) || text.Trim() is "NaN" or "Infinity" or "+Infinity" or "-Infinity" or "∞" or "-∞") return;

            var says = conversion is Cast ? $"Cannot convert value \"{text}\" to type \"{fullName}\"." : "Input string was not in a correct format.";
            Report("analysis-not-a-number", conversion.Span, $"\"{text}\" is not a number, so `{Quote(conversion)}` fails with the error \"{says}\"",
                Severity.Error, Confidence.Certain, raises: ["RuntimeException"]);
        }

        /// <summary>A method that would change how many items an array has, which PowerShell's arrays - @() and 1, 2, 3 - never do.</summary>
        private void CheckArrayKeepsItsSize(Call call, AbstractState state)
        {
            if (call.Callee is not Member { Target: var array, MemberName: var method } ||
                (method, call.Arguments.Count) is not (("Add" or "Remove" or "RemoveAt", 1) or ("Insert", 2))) return;

            if (evaluator.Evaluate(array, state) is { NullnessKnown: true, IsImpossible: false } held && held.IsOnly(FixedSizeArray))
                Report("analysis-fixed-size-array", call.Span,
                    $"`{Quote(array)}` is an array here, and an array's size never changes, so `{Quote(call)}` fails with the error \"Collection was of a fixed size.\"",
                    Severity.Error, Confidence.Certain);
        }
    }
}
