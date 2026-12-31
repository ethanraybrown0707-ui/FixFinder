using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;

namespace FixFinder.Tests;

/// <summary>
/// A finding is explained in the words of the language its file is written in. What the analyses find once had, where a language
/// had no guide of its own for it, the one written for Python - so a TypeScript finding was explained with None.
/// </summary>
public partial class GuidesSpeakTheFilesLanguageTests
{
    /// <summary>Words only Python has: its None - which Rust has one of its own of - and its errors - PHP has a ValueError too, a def, its elif, which Bash has too, and its library.</summary>
    [GeneratedRegex(@"\bNone\b|\bPython\b|\b(?:Attribute|Index|Key|Value|ZeroDivision|UnboundLocal|Recursion)Error\b|^\s*def \w+\(|\belif\b|\bfunctools\b", RegexOptions.Multiline)]
    private static partial Regex OnlyPythonSays();

    public static TheoryData<string> Files => ["a.java", "a.cs", "a.c", "a.cpp", "a.js", "a.ts", "a.go", "a.ps1", "a.psm1", "a.rs", "a.php", "a.sh"];

    /// <summary>What only a Python program can be told: a type hint is checked by nothing, and a name an error left with no value cannot be read.</summary>
    private static readonly string[] OnlyOfPython = ["analysis-type-hint-broken", "analysis-unassigned-after-error"];

    private static IEnumerable<string> EveryAnalysis => AnalysisGuides.All.Concat(AnyLanguageAnalysisGuides.All)
        .SelectMany(entry => entry.RuleIds).Where(id => id.StartsWith("analysis-", StringComparison.Ordinal) || id.StartsWith("efficiency-", StringComparison.Ordinal))
        .Except(OnlyOfPython).Distinct();

    [Theory]
    [MemberData(nameof(Files))]
    public void AFindingIsNotExplainedAsIfItWerePython(string file)
    {
        var borrowed = EveryAnalysis
            .Select(id => (Id: id, Guide: Guidebook.For(file, FindingKind.Logic, id)))
            .Select(each => (each.Id, Said: OnlyPythonSays().Match(string.Join("\n", each.Guide.Title, each.Guide.Explanation, each.Guide.WhyItMatters, each.Guide.SuggestedFix, each.Guide.Example))))
            .Where(each => each.Said.Success && !(file == "a.rs" && each.Said.Value == "None") && !(file == "a.php" && each.Said.Value == "ValueError") && !(file == "a.sh" && each.Said.Value == "elif"))
            .Select(each => $"{each.Id} says {each.Said.Value.Trim()}")
            .ToList();

        Assert.True(borrowed.Count == 0, string.Join("\n", borrowed));
    }

    /// <summary>Each has a guide written for what was found, never the general one for any logic mistake.</summary>
    [Theory]
    [MemberData(nameof(Files))]
    public void EveryAnalysisHasAGuideInEveryLanguage(string file)
    {
        var general = Guidebook.For(file, FindingKind.Logic, "analysis-there-is-none-of-this-name");

        Assert.Equal([], EveryAnalysis.Where(id => Guidebook.For(file, FindingKind.Logic, id) == general));
    }
}
