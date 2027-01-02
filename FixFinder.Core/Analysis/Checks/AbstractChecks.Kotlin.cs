using FixFinder.Core.Analysis.Abstract;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>
/// The way a Kotlin program stops that no other language has: <c>name!!</c> where name is null. A plain dot never does, as the compiler
/// lets it stand only after what is known to be there, or before a function that takes null as well.
/// </summary>
public static partial class AbstractChecks
{
    private sealed partial class FunctionChecks
    {
        private bool IsKotlin => evaluator.Language == SourceLanguage.Kotlin;

        private void CheckKotlin(Expr expression, AbstractState state)
        {
            if (expression is Opaque { What: KotlinForms.SaidToBeThere, Parts: [var said, ..] } sure)
                CheckNotNull(said, sure, state, $"`{Quote(sure)}`", Failures.UsingNothing(SourceLanguage.Kotlin));
        }

        /// <summary>name?.length asks whether name is there because the compiler wants it asked, often where the code around it has shown it is.</summary>
        private bool IsAskedForTheCompiler(Expr condition) => (IsKotlin || IsSwift || evaluator.Language == SourceLanguage.CSharp) && condition is Binary { AskedInPassing: true };

        /// <summary>Whether a test that is always true is one the program does not build without: if let name = found, where found is known to be there.</summary>
        private static bool IsNeededAnyway(Expr condition, bool isAlwaysTrue) => isAlwaysTrue && condition is Binary { IsNeededToUseIt: true };
    }
}
