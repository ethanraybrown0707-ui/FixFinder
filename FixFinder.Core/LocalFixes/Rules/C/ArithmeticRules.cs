namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>
/// A whole number divided by zero in C or C++, <c>int-divide-by-zero</c>: the one whole-number division on the line named is
/// given an answer for when the divisor is zero, with ?:, as C# and Java are. Windows stops a program that divides a whole
/// number by zero without a word, so Axiom builds it again to find the line - with AddressSanitizer, or with gcc and its own
/// crash report (<see cref="Execution.NativeCrashReport"/>), which names the crash as AddressSanitizer does: the line changed
/// is always the one that build's run named.
/// </summary>
public sealed class CDivisionGuard : ILocalFixRule
{
    public string Id => "c-division-guard";

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error is not { LanguageId: "gcc", ExceptionType: "int-divide-by-zero" } || CCode.Locate(context) is not { } at) return null;
        if (Guards.GuardDivision(at.Line, Syntax.CLike, python: false) is not { } guarded) return null;

        return LocalFix.ReplaceLine(Id, "Give an answer for when the divisor is zero",
            "Dividing a whole number by zero has no answer: C and C++ leave what happens undefined, and on Windows the program is " +
            "stopped with exception 0xC0000094, integer divide by zero. Checking the divisor first and giving 0 in that case keeps the " +
            "program going - change the 0 to whatever an empty case should give.",
            at.Source.Path, at.Number, guarded);
    }
}
