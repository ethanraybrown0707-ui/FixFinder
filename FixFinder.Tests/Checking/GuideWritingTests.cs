using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;

namespace FixFinder.Tests;

/// <summary>
/// Every guide explains its mistake for someone new to programming, says why it matters and how to fix it. Each table is
/// checked on its own, so a failure names it, and every guide FixFinder has is checked as well, so a guide added later
/// cannot leave any of them out.
/// </summary>
public class GuideWritingTests
{
    private static readonly Dictionary<string, IReadOnlyList<GuideEntry>> Tables = new()
    {
        ["Python"] = PythonGuides.All,
        ["Java"] = JavaGuides.All,
        ["CSharp"] = CSharpGuides.All,
        ["Native"] = NativeGuides.All,
        ["JavaScript"] = JavaScriptGuides.All,
        ["Go"] = GoGuides.All,
        ["Scala"] = ScalaGuides.All,
        ["Scala patterns"] = ScalaPatternGuides.All,
        ["OCaml"] = OCamlGuides.All,
        ["OCaml patterns"] = OCamlPatternGuides.All,
        ["Go patterns"] = GoPatternGuides.All,
        ["Rust"] = RustGuides.All,
        ["Rust patterns"] = RustPatternGuides.All,
        ["Rust's analyses"] = RustAnalysisGuides.All,
        ["Ruby"] = RubyGuides.All,
        ["Ruby patterns"] = RubyPatternGuides.All,
        ["PHP"] = PhpGuides.All,
        ["PHP patterns"] = PhpPatternGuides.All,
        ["PHP's analyses"] = PhpAnalysisGuides.All,
        ["Lua"] = LuaGuides.All,
        ["Lua patterns"] = LuaPatternGuides.All,
        ["Perl"] = PerlGuides.All,
        ["Perl patterns"] = PerlPatternGuides.All,
        ["Dart"] = DartGuides.All,
        ["Dart patterns"] = DartPatternGuides.All,
        ["Fortran"] = FortranGuides.All,
        ["Fortran patterns"] = FortranPatternGuides.All,
        ["PowerShell"] = PowerShellGuides.All,
        ["PowerShell patterns"] = PowerShellPatternGuides.All,
        ["Bash"] = BashGuides.All,
        ["Bash patterns"] = BashPatternGuides.All,
        ["Bash analyses"] = BashAnalysisGuides.All,
        ["Kotlin"] = KotlinGuides.All,
        ["Kotlin patterns"] = KotlinPatternGuides.All,
        ["Kotlin's forms"] = KotlinFormGuides.All,
        ["Kotlin's analyses"] = KotlinAnalysisGuides.All,
        ["Swift"] = SwiftGuides.All,
        ["Swift patterns"] = SwiftPatternGuides.All,
        ["Swift's analyses"] = SwiftAnalysisGuides.All,
        ["Elixir"] = ElixirGuides.All,
        ["Elixir patterns"] = ElixirPatternGuides.All,
        ["Erlang"] = ErlangGuides.All,
        ["Erlang patterns"] = ErlangPatternGuides.All,
        ["F#"] = FSharpGuides.All,
        ["F# patterns"] = FSharpPatternGuides.All,
        ["TypeScript"] = TypeScriptGuides.All,
        ["HTML and CSS patterns"] = WebPatternGuides.All,
        ["Shared logic"] = LogicGuides.SharedGuides,
        ["Python patterns"] = PythonPatternGuides.All,
        ["Brace patterns"] = BracePatternGuides.All,
        ["Managed patterns"] = ManagedPatternGuides.All,
        ["Every language's patterns"] = EveryLanguagePatternGuides.All,
        ["Python analyses"] = AnalysisGuides.All,
        ["Go analyses"] = AnalysisGuides.Go,
        ["JavaScript analyses"] = AnalysisGuides.JavaScript,
        ["C and C++ analyses"] = AnalysisGuides.Native,
        ["Java analyses"] = AnalysisGuides.Java,
        ["C# analyses"] = AnalysisGuides.CSharp,
        ["PowerShell analyses"] = PowerShellAnalysisGuides.All,
        ["Any language's analyses"] = AnyLanguageAnalysisGuides.All,
    };

    public static TheoryData<string> Written
    {
        get
        {
            var written = new TheoryData<string>();
            foreach (var table in Tables.Keys) written.Add(table);
            return written;
        }
    }

    [Theory]
    [MemberData(nameof(Written))]
    public void EveryGuideExplainsItsMistakeWhyItMattersAndHowToFixIt(string table)
    {
        foreach (var entry in Tables[table]) AssertWrittenInFull(entry.Guide);
    }

    [Fact]
    public void EveryGuideFixFinderHasIsWrittenInFull()
    {
        foreach (var guide in Guidebook.Every()) AssertWrittenInFull(guide);
    }

    /// <summary>The guide used when nothing more specific is known is written for every kind of finding too.</summary>
    [Fact]
    public void EveryGeneralGuideIsWrittenInFull()
    {
        foreach (var kind in Enum.GetValues<FindingKind>()) AssertWrittenInFull(GeneralGuides.For("Python", kind));
        AssertWrittenInFull(GeneralGuides.ForWarning("Scala"));
    }

    /// <summary>
    /// A compiler's warning FixFinder has no guide for is explained as a warning - never with the guide for a logic mistake,
    /// which says the program gives wrong answers when nothing shows that it does.
    /// </summary>
    [Fact]
    public void AWarningWithNoGuideOfItsOwnIsExplainedAsAWarning()
    {
        var warning = new Core.Parsing.ParsedError
        {
            LanguageId = "scala", Confidence = 85, RawText = "", FirstLineSequence = 0, ExceptionType = "compile warning",
            Message = "a warning no guide describes", Frames = [],
        };

        var guide = Guidebook.For("Marks.scala", FindingKind.Logic, error: warning, isWarning: true);

        Assert.Equal(GeneralGuides.ForWarning("Scala"), guide);
        Assert.DoesNotContain("wrong", guide.Explanation, StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertWrittenInFull(MistakeGuide guide)
    {
        var named = guide.Title ?? guide.Explanation;

        Assert.False(string.IsNullOrWhiteSpace(guide.Explanation), $"no explanation for: {named}");
        Assert.False(string.IsNullOrWhiteSpace(guide.WhyItMatters), $"no reason it matters for: {named}");
        Assert.False(string.IsNullOrWhiteSpace(guide.SuggestedFix), $"no fix for: {named}");
    }
}
