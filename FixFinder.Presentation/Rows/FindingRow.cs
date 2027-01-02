using System.ComponentModel;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Reporting;
using FixFinder.Core.Teaching;

namespace FixFinder.Presentation;

/// <summary>One finding as the report shows it.</summary>
/// <remarks>
/// A card reads in the order the report does: what happened, its cause in this program, the most likely fix and how sure
/// FixFinder is of it, the exact code to change - behind a button, so the reader can try the fix themselves before seeing
/// it - what FixFinder saw that makes it say so, and then what this kind of mistake is in general. The rest of what lies
/// behind the finding waits under More detail.
/// </remarks>
public sealed class FindingRow(Finding finding) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(params string[] properties)
    {
        foreach (var property in properties) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }

    public Finding Finding { get; } = finding;

    /// <summary>The program it was found in, which one of its other files may be the place of.</summary>
    public required string Program { get; init; }

    /// <summary>Whether the last analysis of its program found it and this one did not.</summary>
    public bool WasFixed { get; init; }

    /// <summary>Whether the person said to leave it out of the list.</summary>
    public bool IsIgnored { get; init; }

    public string IgnoreText => IsIgnored ? "Stop ignoring" : "Ignore this issue";

    public bool IsEfficiency => Finding.Kind == FindingKind.Performance;

    public bool IsError => Finding.Severity == Severity.Error;

    public bool IsWarning => Finding.Severity == Severity.Warning;

    public bool IsSuggestion => Finding.Severity == Severity.Suggestion;

    /// <summary>A finding as the list knows it from one analysis to the next: where it is and what it says.</summary>
    public string Key => $"{Program}|{Finding.File}|{Finding.Line}|{Finding.RuleId}|{Finding.Title}";

    public string SeverityText => Finding.Severity.ToString();

    /// <summary>The confidence word with where it comes from: "Certain (seen when it ran)".</summary>
    public string ConfidenceText => Evidence.Labelled(Finding);

    public string ConfidenceDots => Finding.Confidence switch
    {
        Confidence.Certain => "●●●",
        Confidence.Likely => "●●○",
        _ => "●○○",
    };

    /// <summary>
    /// What stands behind this finding's confidence, rather than what the word means in general.
    /// </summary>
    /// <remarks>
    /// The same word covers a compiler refusing the file and a pattern that is usually a mistake, and a reader
    /// deciding whether to act on a finding wants the difference, not the dictionary definition.
    /// </remarks>
    public string ConfidenceTooltip => Evidence.Behind(Finding);

    public string KindText => FindingText.Kind(Finding);

    /// <summary>The file the finding is in: for a notebook's code, the notebook, not the script FixFinder checked it as.</summary>
    public string FileName => FindingText.FileName(Finding);

    public string LineText => FindingText.Line(Finding);

    public string LocationText => FindingText.Location(Finding);

    public string Title => Finding.Title;

    /// <summary>Where this finding stands against the last check of the same program, or null when there was none to compare.</summary>
    public SinceLastCheck? Status { get; init; }

    public bool HasStatus => Status is not null || WasFixed;

    /// <summary>How many checks in a row have found it, when it is still there and earlier checks were kept.</summary>
    public FindingStreak? Streak { get; init; }

    public bool IsNew => Status == SinceLastCheck.New;

    public string StatusText => WasFixed ? "Fixed" : Status switch
    {
        SinceLastCheck.New => "New",
        SinceLastCheck.StillThere => "Still there",
        _ => "",
    };

    public string StatusTooltip => WasFixed ? "The last analysis of this program found this, and this one did not." : Status switch
    {
        SinceLastCheck.New => "The last check of this program did not find this.",
        SinceLastCheck.StillThere => Streak?.Said(DateTimeOffset.Now) ?? "The last check of this program found this too.",
        _ => "",
    };

    public string Explanation => Finding.Explanation;

    public string WhyItMatters => Finding.WhyItMatters;

    public string SuggestedFix => Finding.SuggestedFix;

    /// <summary>Where it went wrong and where it showed, under the title: "Crash on line 10. Root cause introduced on line 9."</summary>
    public string SummaryText => FindingLayout.Summary(Finding) ?? "";

    public bool HasSummary => FindingLayout.Summary(Finding) is not null;

    /// <summary>Why it happened in this program - what was said of this code, before anything about the language.</summary>
    public string Cause => FindingLayout.Cause(Finding);

    /// <summary>How it got there: the way the value went, call by call, each step indented by how many calls deep it was.</summary>
    public IReadOnlyList<PathRow> Path => FindingLayout.Path(Finding)
        .Select(step => new PathRow(FindingLayout.PathLine(step), step.Depth * 18))
        .ToList();

    public bool HasPath => FindingLayout.Path(Finding).Count > 0;

    /// <summary>What calls the function this finding is in, nearest first, from the calls the code makes plainly.</summary>
    public IReadOnlyList<string> CalledBy => Finding.CalledBy;

    public bool HasCalledBy => Finding.CalledBy.Count > 0;

    /// <summary>Why the line it stopped on ran: each if, elif, else and while around it, and what its condition read then.</summary>
    public IReadOnlyList<string> WhyThisLineRan => FindingLayout.WhyThisLineRan(Finding);

    public bool HasWhyThisLineRan => Finding.Branches.Count > 0;

    public string MostLikelyFix => FindingLayout.MostLikelyFix(Finding);

    /// <summary>How sure FixFinder is of the fix, beside how sure it is of the finding: "Fix confidence: Likely - ...".</summary>
    public string FixConfidenceText => FindingLayout.FixConfidence(Finding) is { } certainty ? $"Fix confidence: {certainty.Labelled}" : "";

    public bool HasFixConfidence => FindingLayout.FixConfidence(Finding) is not null;

    /// <summary>One line of what FixFinder saw that makes it say so, with its mark.</summary>
    public sealed record MarkedReason(string Mark, string Text, bool Failed);

    public IReadOnlyList<MarkedReason> Reasons =>
        FindingLayout.WhyItThinksThis(Finding).Select(reason => new MarkedReason(FindingText.Mark(reason.Mark), reason.Text, reason.Mark == StageResult.Failed)).ToList();

    /// <summary>The fix engine's status for the fix shown, and what it rests on.</summary>
    public string FixStatusText => FindingLayout.FixStatus(Finding) ?? "";

    public bool HasFixStatus => FindingLayout.FixStatus(Finding) is not null;

    /// <summary>Each stage the fix engine took the fix through, with its mark.</summary>
    public IReadOnlyList<MarkedReason> FixStages =>
        [.. FindingLayout.HowTheFixWasChecked(Finding).Select(stage => new MarkedReason(FindingText.Mark(stage.Mark), stage.Text, stage.Mark == StageResult.Failed))];

    public IReadOnlyList<string> FixAssumptions => FindingLayout.FixAssumptions(Finding);

    public bool HasFixAssumptions => FixAssumptions.Count > 0;

    public IReadOnlyList<string> OtherFixes => FindingLayout.OtherFixesConsidered(Finding);

    public bool HasOtherFixes => OtherFixes.Count > 0;

    /// <summary>Whether a run recorded what the variables held where the program stopped.</summary>
    public bool HasTimeline => Finding.Timeline.Count > 0;

    public string TimelineIntroduction => FindingText.TimelineIntroduction;

    public IReadOnlyList<string> TimelineNames => [.. Finding.Timeline.Select(variable => variable.Name)];

    private string? _timelineName;

    /// <summary>The variable whose values are shown: the one the program stopped on, until another is chosen.</summary>
    public string? SelectedTimelineName
    {
        get => _timelineName ??= FindingText.TimelineShownFirst(Finding);
        set
        {
            _timelineName = value;
            Changed(nameof(SelectedTimelineName), nameof(TimelineRows), nameof(TimelineSummary));
        }
    }

    private VariableHistory? SelectedTimeline => Finding.Timeline.FirstOrDefault(variable => variable.Name == SelectedTimelineName);

    /// <summary>One value the chosen variable was given, with the line that gave it.</summary>
    public sealed record TimelineRow(string GivenBy, string Value);

    public IReadOnlyList<TimelineRow> TimelineRows => SelectedTimeline is { } chosen ? [.. chosen.Changes.Select(change => new TimelineRow(change.GivenBy, change.Value))] : [];

    public string TimelineSummary => SelectedTimeline?.Summary ?? "";

    /// <summary>What this kind of mistake is in general, once what happened in this program has been said.</summary>
    public string LearnMore => FindingLayout.LearnMore(Finding);

    public bool HasLearnMore => LearnMore.Length > 0;

    private FurtherExplanation? _further;

    /// <summary>The steps, the language's own message, the words and the habit - worked out once, when first shown.</summary>
    private FurtherExplanation Further => _further ??= FurtherExplanation.For(Finding);

    /// <summary>One step of putting the finding right, with its number.</summary>
    public sealed record NumberedStep(int Number, string Text)
    {
        public string NumberText => $"{Number}.";
    }

    public IReadOnlyList<NumberedStep> Steps => Further.Steps.Select((text, index) => new NumberedStep(index + 1, text)).ToList();

    /// <summary>Whether the language said something about this finding that can be shown, with how to read it.</summary>
    public bool HasMessage => Further.Message is not null;

    public string MessageHeading => Further.Message is { } message ? $"What {message.SaidBy} said" : "";

    public string MessageText => Further.Message is { } message ? message.Message + (message.WasShortened ? "\n..." : "") : "";

    public string HowToReadMessage => Further.Message?.HowToRead ?? "";

    /// <summary>The programming words this finding uses, each with what it means.</summary>
    public IReadOnlyList<GlossaryEntry> Words => Further.Words;

    public bool HasWords => Words.Count > 0;

    /// <summary>A habit that stops this kind of mistake happening again.</summary>
    public string NextTime => Further.NextTime;

    /// <summary>How to make it happen for yourself, from what FixFinder ran - empty when nothing ran it.</summary>
    public string Reproduce => Further.Reproduce ?? "";

    public bool HasReproduce => Further.Reproduce is not null;

    /// <summary>The reader's own lines beside the corrected ones. Empty whenever FixFinder has no fix to show.</summary>
    public IReadOnlyList<ChangeLine> ChangeLines => Finding.Change?.Lines ?? [];

    /// <summary>The change as two columns: each line as it is now beside the line as the fix leaves it.</summary>
    public IReadOnlyList<SideBySideRow> ChangeRows => Finding.Change?.SideBySide ?? [];

    public bool HasChange => ChangeLines.Count > 0;

    public string CorrectedExample => Finding.CorrectedExample;

    public bool HasExample => Finding.CorrectedExample.Trim().Length > 0;

    /// <summary>
    /// What the corrected code is: the reader's own lines put right, or - where FixFinder could not work the fix out from
    /// them - a small example of its own, which is said plainly so it is not taken for a change to the reader's program.
    /// </summary>
    public string ExampleLabel => Finding.ExampleIsFromYourCode
        ? "CORRECTED CODE  ·  FROM YOUR FILE"
        : "A SMALL EXAMPLE OF THIS KIND OF FIX  ·  NOT YOUR CODE";

    /// <summary>Whether there is corrected code to show at all - the reader's own lines put right, or an example.</summary>
    public bool HasCorrection => HasChange || HasExample;

    private bool _correctionShown;

    /// <summary>
    /// Whether the corrected code is showing. In Learn mode it starts hidden: working the fix out from what is wrong and how
    /// to fix it is how the idea goes in, and the answer is one press away for whoever wants it. In Fix mode it starts shown.
    /// </summary>
    public bool CorrectionShown
    {
        get => _correctionShown;
        set
        {
            if (_correctionShown == value) return;

            _correctionShown = value;
            Changed(nameof(CorrectionShown), nameof(CorrectionToggleText));
        }
    }

    /// <summary>
    /// Whether Apply this fix is offered: after a full check of a program chosen as a file, for a fix OneClickFix
    /// allows - one FixFinder is certain solves the mistake, and of 3 lines or fewer.
    /// </summary>
    public bool CanApplyFix { get; init; }

    /// <summary>Why its change is not offered to be written into the file, or nothing when it is.</summary>
    public string WhyNotApplied { get; init; } = "";

    public bool IsNotApplied => HasCorrection && WhyNotApplied.Length > 0;

    /// <summary>
    /// Whether the fix is also offered in every file that has the same mistake: when OneClickFix allows it in one file, and the
    /// change in every file was checked in a copy of the whole program.
    /// </summary>
    public bool CanApplyEverywhere { get; init; }

    /// <summary>The button's words: "Apply it in all 3 files".</summary>
    public string ApplyEverywhereText => OneClickFix.Everywhere(Finding) is { } carried ? $"Apply it in all {carried.Candidate.FilesChanged} files" : "";

    public string CorrectionToggleText => CorrectionShown
        ? "Hide the corrected code"
        : Finding.ExampleIsFromYourCode || HasChange ? "Show the corrected code" : "Show a small example of the fix";

    /// <summary>The lines that decide the value that goes wrong, numbered, with their shared indent taken off.</summary>
    public string SliceCode => _sliceCode ??= FindingText.Slice(Finding);

    public bool HasSlice => SliceCode.Length > 0;

    private string? _sliceCode;
    public string CheckedText => Finding.FixCheckedBy is { Length: > 0 } how ? how : "";

    public bool HasCheck => CheckedText.Length > 0;

    /// <summary>One tested stage, as a mark and a sentence the reader can hold the claim against.</summary>
    public sealed record VerificationLine(string Mark, string Text, bool Passed, bool Failed);

    /// <summary>The finding this one follows from, filled in by the window, which can see them all.</summary>
    public Finding? FollowsFrom { get; init; }

    /// <summary>The findings that follow from this one, in the order of their lines.</summary>
    public IReadOnlyList<Finding> LeadsTo { get; init; } = [];

    public bool Follows => FollowsFrom is not null;

    public string FollowsText => FollowsFrom is { } cause ? FindingText.Follows(cause, Finding) : "";

    public bool Explains => LeadsTo.Count > 0;

    public string ExplainsText => FindingText.Explains(LeadsTo);

    public bool HasState => Finding.State is { Rows.Count: > 0 };

    public string StateHeading => FindingText.StateHeading(Finding);

    public IReadOnlyList<string> StateColumns => Finding.State?.Columns ?? [];

    public IReadOnlyList<StateRow> StateRows => Finding.State?.Rows ?? [];

    public bool StateWasCut => Finding.State?.WasCut == true;

    public string StateCutNote => Finding.State?.CutNote ?? "";

    /// <summary>Where to read more about what this finding is about, on the language's own documentation.</summary>
    public bool HasFurtherReading => Finding.FurtherReading is not null;

    public string FurtherReadingText => FindingText.FurtherReading(Finding) ?? "";

    public string FurtherReadingUrl => Finding.FurtherReading?.Url ?? "";

    /// <summary>The CWE entry this finding is an instance of, when one fits exactly.</summary>
    public bool HasWeakness => Finding.Weakness is not null;

    public string WeaknessText => FindingText.Weakness(Finding) ?? "";

    public string WeaknessUrl => Finding.Weakness?.Url ?? "";

    /// <summary>Where the fix came from, so it can be checked rather than taken on trust.</summary>
    public bool HasOrigin => Finding.CameFrom is not null && Finding.Fix is not null;

    public string OriginText => FindingText.Origin(Finding) ?? "";

    public bool HasOriginLink => Finding.CameFrom?.HasLink == true;

    public string OriginUrl => Finding.CameFrom?.Url ?? "";

    public bool HasVerification => Finding.Verified.WasTested;

    public bool IsVerified => Finding.Verified.IsVerified;

    public string VerificationSummary => Finding.Verified.Summary;

    public IReadOnlyList<VerificationLine> VerificationLines => Finding.Verified.Steps
        .OrderBy(step => step.Stage)
        .Select(step => new VerificationLine(
            FindingText.Mark(step.Result),
            step.Detail,
            step.Result == StageResult.Passed,
            step.Result == StageResult.Failed))
        .ToList();

    public bool CanSearch => Finding.Error is not null && Finding.Kind is FindingKind.Syntax or FindingKind.Runtime;

    /// <summary>The finding's way to Fix Studio, saying what waits there: corrected code to see or apply, or what to do.</summary>
    public string FixStudioButtonText => CanApplyFix ? "Open its fix in Fix Studio, to apply it →"
        : HasCorrection ? "Open its fix in Fix Studio →"
        : "See how to fix it in Fix Studio →";

    private bool _isExpanded;

    /// <summary>Whether More detail is open: the evidence behind the finding, and how its fix was checked.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;

            _isExpanded = value;
            Changed(nameof(IsExpanded));
        }
    }

    public bool HasFoundBy => Finding.FoundBy is not null;

    public string FoundByText => FindingText.FoundBy(Finding) ?? "";

    public bool HasWitness => Finding.Witness is not null;

    public string WitnessText => FindingText.Witness(Finding) ?? "";

    public bool HasConfirmation => Finding.Confirmation is not null;

    public string ConfirmationText => FindingText.Confirmation(Finding) ?? "";

    public bool HasContested => Finding.Contested is not null;

    /// <summary>The ids of the evidence the finding rests on, in the report's Evidence - or that it rests on its code alone.</summary>
    public string RestsOnText { get; init; } = FindingText.RestsOnNothingThatRan;

    public string ContestedText => FindingText.Contested(Finding) ?? "";

    /// <summary>How far an analysis's finding has been shown: reproduced, rejected, symbolically demonstrated or unverified.</summary>
    public string DemonstratedText => FindingText.Demonstrated(Finding) ?? "";

    public bool HasDemonstrated => DemonstratedText.Length > 0;

    /// <summary>The order of two threads' steps that loses an update, a step a line.</summary>
    public string ScheduleText => string.Join("\n", FindingText.Schedule(Finding));

    public bool HasSchedule => ScheduleText.Length > 0;

    /// <summary>What the proposed fix changes in what the program does, from comparing it with the original path by path.</summary>
    public IReadOnlyList<string> FixChanges => Finding.FixChanges ?? [];

    public bool HasFixChanges => FixChanges.Count > 0;

    /// <summary>What the fix was measured to bring, made in a copy and its file read again: new problems, and changes in complexity.</summary>
    public IReadOnlyList<string> FixBrings { get; } = FindingText.WhatTheFixBrings(finding);

    public bool HasFixBrings => FixBrings.Count > 0;

    /// <summary>The idea this finding is an example of.</summary>
    public Concept Concept { get; } = ConceptMap.Of(finding);

    public string IdeaTitle => $"The idea behind it: {Concept.Title}";

    public string Idea => Concept.Idea;

    /// <summary>The card as text, in the order the card reads: summary, cause, most likely fix, the change, why, then learn more.</summary>
    public string AsText()
    {
        var lines = new List<string> { $"{SeverityText} ({ConfidenceText}, {KindText}) - {LocationText}", Title };

        if (HasSummary) lines.Add(SummaryText);
        if (HasFoundBy) lines.Add(FoundByText);
        if (HasWitness) lines.Add(WitnessText);
        if (HasConfirmation) lines.Add(ConfirmationText);
        if (HasContested) lines.Add(ContestedText);

        lines.Add("");
        lines.Add($"Cause: {Cause}");
        if (HasPath)
        {
            lines.Add("How it got there:");
            lines.AddRange(FindingLayout.Path(Finding).Select(step => "    " + new string(' ', step.Depth * 4) + FindingLayout.PathLine(step)));
        }
        if (HasWhyThisLineRan)
        {
            lines.Add("Why this line ran:");
            lines.AddRange(WhyThisLineRan.Select(branch => "    " + branch));
        }
        lines.Add($"Most likely fix: {MostLikelyFix}");
        if (HasFixConfidence) lines.Add(FixConfidenceText);

        if (HasExample)
        {
            lines.Add(Finding.ExampleIsFromYourCode ? "Corrected code:" : "A small example of this kind of fix (not your code):");
            lines.AddRange(CorrectedExample.Split('\n').Select(line => "    " + line));
        }

        if (HasFixChanges)
        {
            lines.Add("What the fix changes:");
            lines.AddRange(FixChanges.Select(change => "    " + change));
        }

        if (HasFixBrings)
        {
            lines.Add("What the fix brings:");
            lines.AddRange(FixBrings.Select(brought => "    " + brought));
        }

        if (HasFixStatus)
        {
            lines.Add($"How this fix was checked: {FixStatusText}");
            lines.AddRange(FixStages.Select(stage => $"    {stage.Mark} {stage.Text}"));
        }

        if (HasFixAssumptions)
        {
            lines.Add("What this fix assumes:");
            lines.AddRange(FixAssumptions.Select(assumption => "    " + assumption));
        }

        if (HasOtherFixes)
        {
            lines.Add("Other fixes considered:");
            lines.AddRange(OtherFixes.Select(other => "    " + other));
        }

        if (HasCheck) lines.Add($"Checked: {CheckedText}");

        lines.Add("Why Axiom thinks this:");
        lines.AddRange(Reasons.Select(reason => $"    {reason.Mark} {reason.Text}"));
        lines.Add(RestsOnText);

        if (HasTimeline)
        {
            lines.Add("Variable timeline:");
            foreach (var variable in Finding.Timeline)
            {
                lines.Add($"    {variable.Name} ({variable.Summary}):");
                lines.AddRange(variable.Changes.Select(change => $"        {change.GivenBy}: {change.Value}"));
            }
        }

        if (HasSlice)
        {
            lines.Add("The lines that decide it:");
            lines.AddRange(SliceCode.Split('\n').Select(line => "    " + line));
        }

        if (HasCalledBy)
        {
            lines.Add("What calls it:");
            lines.AddRange(CalledBy.Select(caller => "    " + caller));
        }

        lines.Add("Learn more:");
        if (HasLearnMore) lines.Add($"What this kind of mistake is: {LearnMore}");
        lines.Add($"Why it matters: {WhyItMatters}");

        lines.Add("Step by step:");
        lines.AddRange(Steps.Select(step => $"    {step.NumberText} {step.Text}"));
        if (HasReproduce) lines.Add($"To see it happen: {Reproduce}");

        if (HasMessage)
        {
            lines.Add($"What {Further.Message!.SaidBy} said:");
            lines.AddRange(MessageText.Split('\n').Select(line => "    " + line));
            lines.Add($"Reading it: {HowToReadMessage}");
        }

        if (HasWords)
        {
            lines.Add("Words used here:");
            lines.AddRange(Words.Select(word => $"    {word.Word} - {word.Meaning}"));
        }

        lines.Add($"The idea behind it: {Concept.Title}");
        lines.Add($"Next time: {NextTime}");

        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>One step of how it got there, as the card shows it: its line, and how far in it is.</summary>
public sealed record PathRow(string Text, double Indent);
