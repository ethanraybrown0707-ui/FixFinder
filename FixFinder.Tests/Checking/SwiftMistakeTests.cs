using System.Text;
using FixFinder.Core.Checking;
using FixFinder.Core.Checking.Guides;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Tests;

/// <summary>
/// What a reader is told of each thing Swift says: every error kept, or each warning where there is no error, how its explanation starts,
/// and the change a rule makes, held to expected.txt beside the program, which was read through by hand. What Swift said is its own words,
/// from Swift 6.4.4, and the changes it suggests are read from the file it saved them in.
/// </summary>
public class SwiftMistakeTests
{
    private static readonly IReadOnlyList<ILocalFixRule> SwiftsRules = [.. LocalFixEngine.Rules.Where(rule => rule.Id.StartsWith("swift-", StringComparison.Ordinal))];

    public static TheoryData<string> Mistakes => SwiftSamples.Names("Mistakes");

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void EachMistakeIsExplainedAndChangedAsExpected(string name) =>
        Assert.Equal(File.ReadAllText(Path.Combine(SwiftSamples.MistakeFolder(name), "expected.txt")).ReplaceLineEndings("\n"), WhatIsToldOf(name));

    /// <summary>A mistake with a change offered for it is not left with the program as it was.</summary>
    [Fact]
    public void EveryRuleHasAMistakeItPutsRight()
    {
        var used = SwiftSamples.NamesIn("Mistakes").SelectMany(ErrorsIn).Select(each => ChangeFor(each.Error, each.Folder)?.RuleId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        Assert.Empty(SwiftsRules.Select(rule => rule.Id).Where(id => !used.Contains(id)));
    }

    private static string WhatIsToldOf(string name)
    {
        var program = Path.Combine(SwiftSamples.MistakeFolder(name), "main.swift");
        var told = new StringBuilder();
        foreach (var (error, folder, kind) in ErrorsIn(name))
        {
            var line = error.Frames.FirstOrDefault(frame => frame.File?.EndsWith("main.swift", StringComparison.Ordinal) == true && frame.Line is not null)?.Line ?? 0;
            var said = kind == FindingKind.Syntax ? error.Message! : error.ExceptionType + (error.Message is null ? "" : ": " + error.Message);
            var explanation = Guidebook.For(program, kind, null, error).Explanation;
            told.Append($"line {line}: {said.Split('\n')[0]}\n  explained as: {FirstSentence(explanation)}\n");

            if (ChangeFor(error, folder) is not { } change)
            {
                told.Append("  no change\n");
                continue;
            }

            var place = change.RemoveCount switch { 0 => $"what comes before line {change.StartLine}, adding", 1 => $"line {change.StartLine} to", var lines => $"lines {change.StartLine} to {change.StartLine + lines - 1} to" };
            told.Append($"  {change.RuleId} changes {place}:\n");
            foreach (var changed in change.NewLines) told.Append(("    | " + changed).TrimEnd() + "\n");
        }

        return told.ToString();
    }

    private static string FirstSentence(string explanation) => explanation.IndexOf(". ", StringComparison.Ordinal) is >= 0 and var end ? explanation[..(end + 1)] : explanation;

    private static LocalFix? ChangeFor(ParsedError error, string folder)
    {
        var context = new LocalFixContext { Error = error, SourceRoot = folder };
        return SwiftsRules.Select(rule => rule.Propose(context)).FirstOrDefault(change => change is not null);
    }

    private static IEnumerable<(ParsedError Error, string Folder, FindingKind Kind)> ErrorsIn(string name)
    {
        var folder = SwiftSamples.MistakeFolder(name);
        var said = SwiftSamples.Said(name);
        var build = new TargetSpec { ExecutablePath = "swiftc", WorkingDirectory = folder, Arguments = $"-output-file-map \"{Path.Combine(folder, "program.map.json")}\" main.swift" };

        var (errors, kind) = (SwiftSavedDiagnostics.Placed(new SwiftCompileParser().ParseAll(said), build), FindingKind.Syntax);
        if (errors.Count == 0) errors = SwiftSavedDiagnostics.Placed(SwiftCompileParser.ParseWarnings(said), build);
        if (errors.Count == 0 && new SwiftRuntimeParser().Parse(said) is { } crash) (errors, kind) = ([crash], FindingKind.Runtime);

        foreach (var error in errors)
        {
            CulpritFrameSelector.Select(error, [folder]);
            yield return (error, folder, kind);
        }
    }
}
