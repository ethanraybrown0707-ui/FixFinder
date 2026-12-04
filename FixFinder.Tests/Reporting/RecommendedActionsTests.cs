using FixFinder.Core.Checking;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// The actions a check recommends: one for each rule its findings were made by, with the findings shown to follow from one
/// of them put with it; the one that gives most of the health score back first; its impact its most severe finding, its
/// confidence its least sure, and its effort the lines its fixes change - or not measured, where no fix is a change.
/// </summary>
public class RecommendedActionsTests
{
    private static Finding Found(string rule, int line, Severity severity = Severity.Warning, Confidence confidence = Confidence.Likely,
        string file = "marks.py", string? title = null) => new()
    {
        Kind = FindingKind.Logic,
        Severity = severity,
        Confidence = confidence,
        File = file,
        Line = line,
        Title = title ?? $"{rule} on line {line}",
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = rule,
    };

    /// <summary>A change taking out <paramref name="removed"/> lines and putting in <paramref name="added"/>, from line 1.</summary>
    private static CodeChange ChangeOf(int removed, int added) => new()
    {
        File = "marks.py",
        Lines =
        [
            .. Enumerable.Range(1, removed).Select(number => new ChangeLine { Kind = ChangeKind.Removed, Number = number, Text = "old" }),
            .. Enumerable.Range(1, added).Select(number => new ChangeLine { Kind = ChangeKind.Added, Number = number, Text = "new" }),
        ],
    };

    [Fact]
    public void NothingFoundRecommendsNothing() => Assert.Empty(RecommendedActions.Of([]));

    /// <summary>
    /// Three divisions by zero, warnings Axiom thinks likely, take 18 off; one possible suggestion takes 1. Fixing the three
    /// gives back 18, so theirs comes first, though the suggestion is the first in the file.
    /// </summary>
    [Fact]
    public void FindingsOfOneRuleAreOneActionAndTheOneGivingMostBackComesFirst()
    {
        var findings = new[]
        {
            Found("logic-unused", 1, Severity.Suggestion, Confidence.Possible),
            Found("analysis-division-by-zero", 9),
            Found("analysis-division-by-zero", 4),
            Found("analysis-division-by-zero", 12, confidence: Confidence.Certain),
        };

        var actions = RecommendedActions.Of(findings);

        Assert.Equal(["analysis-division-by-zero", "logic-unused"], actions.Select(action => action.Key));
        var divisions = actions[0];
        Assert.Equal([4, 9, 12], divisions.Issues.Select(issue => issue.Line ?? 0));
        Assert.Equal("analysis-division-by-zero on line 4", divisions.Title);

        // 100 - 6 - 6 - 8 - 1 is 79; without the three it is 99: 20 back. Without the suggestion it is 80: 1 back.
        Assert.Equal(20, divisions.HealthGain);
        Assert.Equal(1, actions[1].HealthGain);

        // No surer than the least sure of its findings, and as severe as the most severe.
        Assert.Equal(Confidence.Likely, divisions.Confidence);
        Assert.Equal(Severity.Warning, divisions.Impact);
        Assert.Equal("Medium", divisions.ImpactSaid);
        Assert.Equal("Low", actions[1].ImpactSaid);
    }

    /// <summary>A finding shown to follow from another is part of that one's action, listed after it, whatever its own rule.</summary>
    [Fact]
    public void AFindingThatFollowsFromAnotherIsFixedWithIt()
    {
        var undefined = Found("name-not-defined", 3, Severity.Error, Confidence.Certain);
        var following = Found("wrong-output", 8, Severity.Error, Confidence.Certain) with
        {
            CausedBy = new Relation(undefined.Id, RelationKind.SameMissingName, Confidence.Certain),
        };

        var action = Assert.Single(RecommendedActions.Of([following, undefined]));

        Assert.Equal("name-not-defined", action.Key);
        Assert.Same(undefined, action.Issues[0]);
        Assert.Same(following, action.Issues[1]);
        Assert.Equal(1, action.FollowingFromAnother);
        Assert.Equal(40, action.HealthGain);
    }

    /// <summary>A line replaced is one line; one taken out and two put in is two; a finding with no change is not counted.</summary>
    [Fact]
    public void TheEffortIsTheLinesItsChangesChange()
    {
        var replaced = Found("analysis-off-by-one", 2) with { Change = ChangeOf(removed: 1, added: 1) };
        var grown = Found("analysis-off-by-one", 7) with { Change = ChangeOf(removed: 1, added: 2) };
        var unwritten = Found("analysis-off-by-one", 11);

        var allWritten = Assert.Single(RecommendedActions.Of([replaced, grown]));
        Assert.Equal(3, allWritten.LinesToChange);
        Assert.Equal("3 lines", allWritten.EffortSaid);

        var oneUnwritten = Assert.Single(RecommendedActions.Of([replaced, grown, unwritten]));
        Assert.Equal(3, oneUnwritten.LinesToChange);
        Assert.Equal("3 lines, for 2 of its 3 findings", oneUnwritten.EffortSaid);

        var noneWritten = Assert.Single(RecommendedActions.Of([unwritten]));
        Assert.Null(noneWritten.LinesToChange);
        Assert.Equal("not measured", noneWritten.EffortSaid);
    }

    /// <summary>Equal in health given back, an error's action comes before a warning's; a finding no rule names is known by its title.</summary>
    [Fact]
    public void TiesGoToTheMoreSevereAndUnnamedFindingsAreKnownByTheirTitle()
    {
        var actions = RecommendedActions.Of(
        [
            Found("", 5, Severity.Warning, Confidence.Certain, title: "Prints the wrong total"),
            Found("", 6, Severity.Warning, Confidence.Certain, title: "Prints the wrong total"),
            Found("analysis-null", 9, Severity.Error, Confidence.Likely, file: "grades.py"),
            Found("analysis-null", 2, Severity.Suggestion, Confidence.Possible, file: "grades.py"),
        ]);

        // 16 back each: two certain warnings at 8, and a likely error at 15 with a possible suggestion at 1.
        Assert.Equal(["analysis-null", "Prints the wrong total"], actions.Select(action => action.Key));
        Assert.Equal([16, 16], actions.Select(action => action.HealthGain));
        Assert.Equal(["grades.py"], actions[0].Files);
        Assert.Equal(Severity.Error, actions[0].Impact);
        Assert.Equal(Confidence.Possible, actions[0].Confidence);
    }
}
