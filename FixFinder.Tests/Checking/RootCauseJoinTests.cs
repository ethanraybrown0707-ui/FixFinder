using FixFinder.Core.Checking;
using FixFinder.Core.Parsing;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests.Checking;

/// <summary>
/// Where a missing value came from stays on the finding for the line the program stopped on whichever finishes first: the
/// second run that follows the value back, or the analysis that finds the same mistake in the code and is joined with the
/// crash. Written from <c>items = items.sort()</c> then <c>print(items[0])</c>, which GitHub's runner once finished in the
/// order that lost it.
/// </summary>
public class RootCauseJoinTests
{
    private const string Program = @"C:\work\sorted_result.py";

    private static readonly Finding AnalysisFound = new()
    {
        Kind = FindingKind.Logic,
        Severity = Severity.Error,
        Confidence = Confidence.Certain,
        File = Program,
        Line = 3,
        RuleId = "analysis-null-used",
        Title = "Using something that can be None",
        Found = "`items` is None here, so taking an item from it fails with TypeError.",
        Explanation = "`items` is None here, so taking an item from it fails with TypeError.",
        WhyItMatters = "The program stops.",
        SuggestedFix = "Check `items` is not None first.",
        CorrectedExample = "",
    };

    private static readonly Finding CrashFound = new()
    {
        Kind = FindingKind.Runtime,
        Severity = Severity.Error,
        Confidence = Confidence.Certain,
        File = Program,
        Line = 3,
        RuleId = "python-type-error",
        Title = "TypeError: 'NoneType' object is not subscriptable",
        Explanation = "Something that is None was used as a list.",
        WhyItMatters = "The program stops.",
        SuggestedFix = "",
        CorrectedExample = "",
        Error = new ParsedError
        {
            LanguageId = "python",
            Confidence = 90,
            FirstLineSequence = 0,
            RawText = "",
            ExceptionType = "TypeError",
            Message = "'NoneType' object is not subscriptable",
            Frames = [new ErrorFrame { Order = 0, File = Program, Line = 3, Origin = FrameOrigin.FirstParty, RawLine = "" }],
        },
    };

    /// <summary>The finding for line 2, which says sort gives back None, with the crash joined to it - the same change fixes both.</summary>
    private static readonly Finding MakerWithTheCrash = AnalysisFound with
    {
        Kind = FindingKind.Logic,
        Line = 2,
        RuleId = "logic-python-none-returned-assigned",
        Title = "A list method's result assigned",
        Error = CrashFound.Error,
    };

    private static readonly RootCause MadeNoneOnLine2 = new()
    {
        Name = "items",
        Value = "None",
        CrashLine = 3,
        IntroducedLine = 2,
        IntroducedCode = "items = items.sort()",
        Steps = ["The program stopped on line 3: it picks an item out of `items` with [ ], but `items` is None there.", "`items` became None on line 2: `items = items.sort()`."],
        Evidence = ["`items` held None when line 3 ran."],
        LinesInvolved = [2, 3],
        WhatToDo = "Call sort on a line of its own, without keeping what it gives back: `items.sort()`.",
    };

    private const string RootCauseTitle = "items is None on line 3 - it was made None on line 2";

    [Fact]
    public void An_analysis_joined_with_the_crash_before_the_second_run_ends_is_still_found_as_where_it_stopped()
    {
        var joinedFirst = ProgramChecker.Joined(AnalysisFound, CrashFound);

        Assert.Equal(FindingKind.Logic, joinedFirst.Kind);
        Assert.Same(joinedFirst, ProgramChecker.StoppedAmong([joinedFirst], 3, Program));
    }

    [Fact]
    public void An_analysis_joined_after_the_second_run_keeps_where_the_value_came_from_in_its_title_and_what_was_found()
    {
        var traced = ProgramChecker.WithRootCause(CrashFound, MadeNoneOnLine2);

        var joinedAfter = ProgramChecker.Joined(AnalysisFound, traced);

        Assert.Equal("analysis-null-used", joinedAfter.RuleId);
        Assert.Equal(RootCauseTitle, joinedAfter.Title);
        Assert.Equal(MadeNoneOnLine2.Cause, joinedAfter.Found);
        Assert.StartsWith(MadeNoneOnLine2.Cause, joinedAfter.Explanation);
        Assert.Same(MadeNoneOnLine2, joinedAfter.RootCause);
        Assert.NotNull(joinedAfter.Error);
    }

    [Fact]
    public void The_traced_finding_kept_in_a_join_is_left_as_it_was_said()
    {
        var traced = ProgramChecker.WithRootCause(CrashFound, MadeNoneOnLine2);

        var joined = ProgramChecker.Joined(traced, AnalysisFound);

        Assert.Equal(traced.Title, joined.Title);
        Assert.Equal(traced.Explanation, joined.Explanation);
    }

    [Fact]
    public void Saying_where_the_value_came_from_twice_does_not_say_it_twice()
    {
        var once = ProgramChecker.WithRootCause(CrashFound, MadeNoneOnLine2);

        Assert.Equal(once.Explanation, ProgramChecker.WithRootCause(once, MadeNoneOnLine2).Explanation);
    }

    [Fact]
    public void A_join_of_two_findings_that_know_no_root_cause_is_said_as_before()
    {
        var joined = ProgramChecker.Joined(AnalysisFound, CrashFound);

        Assert.Equal(AnalysisFound.Title, joined.Title);
        Assert.Null(joined.RootCause);
    }

    [Fact]
    public void A_finding_on_that_line_that_holds_no_error_of_the_run_is_not_where_it_stopped() =>
        Assert.Null(ProgramChecker.StoppedAmong([AnalysisFound], 3, Program));

    [Fact]
    public void A_root_cause_found_before_any_finding_is_on_its_line_waits_for_the_one_that_arrives_there()
    {
        var awaited = new ProgramChecker.AwaitedRootCause(3, Program, finding => ProgramChecker.WithRootCause(finding, MadeNoneOnLine2));
        var analysisOnTheCrashLine = AnalysisFound with { Kind = FindingKind.Runtime };

        Assert.False(awaited.IsFor(MakerWithTheCrash));
        Assert.True(awaited.IsFor(analysisOnTheCrashLine));
        Assert.Equal(RootCauseTitle, awaited.SayOn(analysisOnTheCrashLine).Title);
    }

    [Fact]
    public void A_root_cause_waits_only_for_its_own_file() =>
        Assert.False(new ProgramChecker.AwaitedRootCause(3, @"C:\work\other.py", finding => finding).IsFor(CrashFound));

    [Fact]
    public void The_run_joined_with_the_line_that_made_its_value_is_said_to_have_stopped_where_it_did() =>
        Assert.Equal("The program stopped on line 3 with TypeError: 'NoneType' object is not subscriptable.", FindingLayout.ErrorSeen(MakerWithTheCrash));

    [Fact]
    public void A_crash_on_its_own_line_is_said_as_before() =>
        Assert.Equal("The program stopped on line 3 with TypeError: 'NoneType' object is not subscriptable.", FindingLayout.ErrorSeen(CrashFound));
}
