using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Logic;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;
using FixFinder.Core.Teaching;
using FixFinder.Gui.Pages;
using Microsoft.Win32;

namespace FixFinder.Gui;

/// <summary>A fact about a program, as its page lists them.</summary>
public sealed record ProjectFact(string Name, string Value);

/// <summary>
/// A program's own page - its health and size, how it runs, its actions, its code and its report - and what is opened from
/// it: an action in full, an issue, a file of its code, and the report exported.
/// </summary>
public partial class MainWindow
{
    /// <summary>How many of a program's actions its page lists, the ones giving back the most health first.</summary>
    private const int ActionsOnProjectPage = 3;

    /// <summary>The largest file the code viewer shows, in bytes; a bigger one is opened in an editor instead.</summary>
    private const long LargestFileShown = 2_000_000;

    /// <summary>What a Quick analysis's report says first.</summary>
    private const string QuickNote =
        "Analysed in Quick mode: the code was read as it was saved, and nothing was built or run, so a mistake only a run shows was not looked for.";

    /// <summary>What a Quick analysis's health score leaves out, said wherever that score is shown.</summary>
    private const string QuickHealthLeavesOut =
        "Worked out from reading the code only, in Quick mode: nothing was built or run, so a mistake only a run shows is not counted.";

    /// <summary>How an analysis on screen was made, which decides what its report can say.</summary>
    private enum AnalysisKind
    {
        /// <summary>Built, run and read, as Standard and Deep do.</summary>
        BuiltAndRun,

        /// <summary>Read as it was saved, in Quick mode: nothing built or run.</summary>
        Quick,

        /// <summary>Read again after the program was saved, beside its last analysis: nothing built or run, and not written to the history.</summary>
        ReadAgainOnSave,
    }

    /// <summary>
    /// The last analysis of one program in this session, findings and all, held until Axiom closes - the only place its
    /// findings are, as the history keeps no more than a fingerprint of each.
    /// </summary>
    /// <param name="Record">What the history was told of the analysis.</param>
    /// <param name="RecordedFindings">The findings of that analysis, which the next one names the fixed ones from.</param>
    /// <param name="Report">The report shown: that analysis's, or the code read again after a save since.</param>
    /// <param name="AnalysedAt">When the report shown was made.</param>
    /// <param name="SinceLastSaid">What the report says of the analysis before it, when there was one.</param>
    /// <param name="CheckedAlone">Whether the program was analysed on its own, rather than as one of a folder's.</param>
    /// <param name="StartedAt">When the analysis began: a file written to after it may no longer hold the lines its fixes were worked out from.</param>
    /// <param name="Language">The language it was analysed as - Any when it was worked out.</param>
    /// <param name="WorkedOutLanguage">The language worked out from pasted code, when it was not chosen.</param>
    private sealed record HeldCheck(
        CheckRecord Record,
        IReadOnlyList<Finding> RecordedFindings,
        CheckReport Report,
        AnalysisKind Kind,
        DateTimeOffset AnalysedAt,
        CheckComparison? Comparison,
        string? SinceLastSaid,
        IReadOnlyList<string> Recurring,
        IReadOnlyList<string> Notes,
        IReadOnlyList<OutputRow> Output,
        string Subtitle,
        bool CheckedAlone,
        bool Pasted,
        DateTime StartedAt,
        CodeLanguage Language,
        CodeLanguage? WorkedOutLanguage)
    {
        public IReadOnlyList<Finding> Findings => Report.Findings;

        /// <summary>Apply this fix is offered only on a program chosen as a file, analysed on its own and built and run, as it was before pages.</summary>
        public bool OneClickFixesOffered => CheckedAlone && !Pasted && Kind == AnalysisKind.BuiltAndRun;
    }

    /// <summary>How the report on screen was made, for saving it.</summary>
    private AnalysisKind _shownKind;

    /// <summary>The files of the program open that the explorer lists, for the search box.</summary>
    private IReadOnlyList<string> _explorerFiles = [];

    /// <summary>The folder the explorer was last filled from, so opening the same program again does not read it again.</summary>
    private string? _exploredFolder;

    /// <summary>The pages Search online found in this session, by program and finding, which an action lists among its sources.</summary>
    private readonly Dictionary<string, IReadOnlyList<FixCandidate>> _foundOnline = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The actions marked as done in this session, by program and action; analysing the program again says whether they are.</summary>
    private readonly HashSet<string> _actionsDone = new(StringComparer.OrdinalIgnoreCase);

    private static string FoundOnlineKey(string file, Finding finding) => $"{file}|{finding.Id}";

    private static string ActionKey(string file, RecommendedAction action) => $"{file}|{action.Key}";

    private static bool SameFile(string? first, string? second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a file is code pasted into this window, saved to be analysed.</summary>
    private bool IsPasted(string file) =>
        _pastedFolder is not null && file.StartsWith(_pastedFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Writes an analysis to the history - or keeps it for this session only, when the history is not being saved - with how
    /// it compares with the last analysis of the same program, and holds its findings for the pages.
    /// </summary>
    /// <remarks>
    /// The comparison is the point of keeping any of it. Five problems is good news or bad news depending on what there were
    /// before, and only the history knows which. Counts and times are kept, never code.
    /// </remarks>
    private HeldCheck RememberCheck(
        string file, CheckReport report, CheckDepth depth, bool checkedAlone, IReadOnlyList<string> notes, IReadOnlyList<OutputRow> output,
        string subtitle, DateTime startedAt, CodeLanguage language, CodeLanguage? workedOutLanguage)
    {
        var ran = report.Run is not null;
        var now = CheckRecord.Of(file, report.Findings, ran: ran, size: report.Size, depth: depth);
        var last = _history.LastTime(file);
        var before = _history.ChecksOf(file);

        // The last analysis's findings themselves are to hand only when it was made in this session, and only then is a fixed
        // one named; the history keeps no more than a fingerprint of each.
        var lastFindings = last is not null && _checkedThisSession.TryGetValue(file, out var heldBefore) && heldBefore.Record.When == last.When
            ? heldBefore.RecordedFindings
            : null;

        var comparison = CheckComparison.Of(last, report.Findings, ran, lastFindings, [.. before.Skip(1)]) is { } compared
            ? compared with { Trend = CheckHistory.Trend(before, now) }
            : null;
        var sinceLastSaid = comparison?.Summary(now.When) ?? CheckHistory.Since(last, now);
        if (sinceLastSaid is not null && comparison?.Trend is { } trend) sinceLastSaid += " " + trend;

        // The kinds of mistake that turned up in other programs lately, read before this analysis is added to the history.
        IReadOnlyList<string> recurring = [.. RecurringMistakes.Of(_history.All, now).Select(RecurringMistakes.Said)];

        // Recorded after the comparison, so this analysis is not compared with itself.
        _history.Record(now, save: _preferences.KeepHistory);

        var held = new HeldCheck(
            now, report.Findings, report, depth == CheckDepth.Quick ? AnalysisKind.Quick : AnalysisKind.BuiltAndRun, now.When, comparison,
            sinceLastSaid, recurring, notes, output, subtitle, checkedAlone, IsPasted(file), startedAt, language, workedOutLanguage);
        _checkedThisSession[file] = held;
        return held;
    }

    /// <summary>Clears the report column, before an analysis starts or another is shown in it - keeping the tab and filter chosen when asked.</summary>
    private void ResetReport(bool keepFilters = false)
    {
        _output.Clear();
        _notes.Clear();
        _findings = [];
        _visibleFindings.Clear();
        if (!keepFilters) FilterAll.IsChecked = true;
        UpdateFilterCounts();

        FilterPanel.Visibility = Visibility.Collapsed;
        ViewTabs.Visibility = Visibility.Collapsed;
        EfficiencyIntro.Visibility = Visibility.Collapsed;
        EmptyState.Visibility = Visibility.Collapsed;
        TriedExpander.Visibility = Visibility.Collapsed;
        _tried = [];
        RecognisedExpander.Visibility = Visibility.Collapsed;
        _recognised = [];
        FileMapExpander.Visibility = Visibility.Collapsed;
        _fileMap = [];
        RanAgainExpander.Visibility = Visibility.Collapsed;
        _ranAgain = [];
        WhatIfExpander.Visibility = Visibility.Collapsed;
        _whatIf = [];
        ProofsExpander.Visibility = Visibility.Collapsed;
        _proofs = [];
        ComplexityExpander.Visibility = Visibility.Collapsed;
        _complexity = [];
        CoverageExpander.Visibility = Visibility.Collapsed;
        _coverage = Coverage.None;
        EvidenceExpander.Visibility = Visibility.Collapsed;
        ReliedOnExpander.Visibility = Visibility.Collapsed;
        _reliedOn = [];
        OftenChangedExpander.Visibility = Visibility.Collapsed;
        _oftenChanged = [];
        CriticalityExpander.Visibility = Visibility.Collapsed;
        _criticality = ([], null, []);
        SuspicionExpander.Visibility = Visibility.Collapsed;
        EscalationExpander.Visibility = Visibility.Collapsed;
        VisualChangesExpander.Visibility = Visibility.Collapsed;
        PriorityExpander.Visibility = Visibility.Collapsed;
        CopyReportButton.IsEnabled = false;
        SaveReportButton.IsEnabled = false;
        HealthPanel.Visibility = Visibility.Collapsed;
        SinceLastPanel.Visibility = Visibility.Collapsed;
        _comparison = null;
        _recurring = [];
        _shownReport = null;
    }

    /// <summary>The health score as a report says it: with what a Quick analysis leaves out, and none for code read again after a save.</summary>
    private static string? HealthSaid(IReadOnlyList<Finding> findings, AnalysisKind kind, string? file) => kind switch
    {
        AnalysisKind.ReadAgainOnSave => null,
        AnalysisKind.Quick => $"{HealthScore.Of(findings, file).Said} {QuickHealthLeavesOut}",
        _ => HealthScore.Of(findings, file).Said,
    };

    /// <summary>
    /// Shows an analysis held for this session in the report column, as it was when it finished - keeping the findings the
    /// reader opened, and the tab and filter, when it is the same program's report shown again.
    /// </summary>
    private void ShowHeld(HeldCheck held, bool keepOpened = false)
    {
        var shownBefore = _findings;
        ResetReport(keepFilters: keepOpened);
        var report = held.Report;

        foreach (var note in held.Notes) _notes.Add(note);

        TriedList.ItemsSource = report.Tried.Select(tried => new TriedInputRow(tried)).ToList();
        TriedExpander.Visibility = report.Tried.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _tried = report.Tried;
        ShowRecognised(report.Recognised);
        ShowFileMap(report.FileMap);
        ShowRanAgain(report.RanAgain);
        ShowWhatIf(report.WhatIf);
        ShowProofs(report.Proofs);
        ShowComplexity(report.Complexity);
        ShowReliedOn(report.ReliedOn);
        ShowOftenChanged(report.OftenChanged);
        ShowCriticality(report.Criticality, report.CriticalityOutOf, report.CriticalityByFile, report.CriticalityMap);
        ShowSuspicion(report.Suspicion);
        ShowEscalation(report.Escalation);
        ShowVisualChanges(report.VisualChanges);
        ShowPriority(report.Priority, report.PriorityOutOf);
        ShowHistoricalRisk(report.HistoricalRisk);
        ShowCoverage(report.Coverage);
        ShowEvidence(EvidenceRegister.Of(report.Findings, report.Recognised, report.Tried));

        // Code read again after a save is not given a health that leaves out what building and running it would find.
        if (HealthSaid(report.Findings, held.Kind, held.Record.File) is { } health)
        {
            HealthText.Text = $"Health {health}";
            HealthPanel.Visibility = Visibility.Visible;
        }

        // Compared before the findings are shown, so each is shown with where it stands against the last analysis.
        _comparison = held.Comparison;
        _recurring = held.Recurring;
        SinceLastText.Text = held.SinceLastSaid ?? "";
        SinceLastText.Visibility = held.SinceLastSaid is null ? Visibility.Collapsed : Visibility.Visible;
        FixedSinceLastList.ItemsSource = held.Comparison?.Fixed.Select(finding => new FixedRow(finding.Title, FindingText.Location(finding))).ToList();
        RecurringText.Text = string.Join("\n\n", held.Recurring);
        RecurringText.Visibility = held.Recurring.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SinceLastPanel.Visibility = held.SinceLastSaid is null && held.Recurring.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        _checkStartedAt = held.StartedAt;
        _offerOneClickFixes = held.OneClickFixesOffered;
        if (keepOpened) _findings = shownBefore;
        ShowFindings(report.Findings);

        if (held.Kind == AnalysisKind.BuiltAndRun)
        {
            SetLane(SyntaxStatusText, SyntaxIcon, SyntaxProgress, report.SyntaxSummary,
                report.Findings.Any(f => f.Severity == Severity.Error && f.Kind is FindingKind.Syntax or FindingKind.Runtime && f.FoundBy is null) ? LaneState.Failed : LaneState.Passed);
            SetLane(LogicStatusText, LogicIcon, LogicProgress, report.LogicSummary,
                report.Findings.Any(f => (f.Kind == FindingKind.Logic || f.FoundBy is not null) && f.Severity != Severity.Suggestion) ? LaneState.Warned : LaneState.Passed);
        }
        else
        {
            SetLane(SyntaxStatusText, SyntaxIcon, SyntaxProgress, report.SyntaxSummary, LaneState.Stopped);
            SetLane(LogicStatusText, LogicIcon, LogicProgress, report.LogicSummary,
                report.Findings.Any(f => f.Severity != Severity.Suggestion) ? LaneState.Warned : LaneState.Passed);
        }

        ReportSubtitleText.Text = held.Subtitle;
        foreach (var line in held.Output) _output.Add(line);

        if (report.Findings.Count == 0)
        {
            EmptyState.Visibility = Visibility.Visible;
            (EmptyTitleText.Text, EmptyBodyText.Text) = held.Kind switch
            {
                AnalysisKind.Quick => ("No mistakes found in the code",
                    "It was read in Quick mode, and not built or run. Choose Standard on the overview and press Re-analyse to build and run it as well."),
                AnalysisKind.ReadAgainOnSave => ("No mistakes found in the code",
                    "It was read again as it was saved, but not compiled or run. Press Re-analyse to check what it does when it runs."),
                _ => ("No problems found",
                    "It builds and runs, and nothing in the code looks like a logic mistake. Give it the output it should print, " +
                    "under Input and expected output, to check what it prints as well."),
            };
        }

        CopyReportButton.IsEnabled = report.Findings.Count > 0;
        KeepForSaving(report, held.Kind, held.AnalysedAt);
    }

    /// <summary>What the report column says of a program with no analysis held for this session.</summary>
    private void ShowNotHeld(string file)
    {
        ResetReport();
        var last = _history.LastTime(file);

        ReportSubtitleText.Text = last is null ? "Not analysed yet" : $"Last analysed {Shown.Ago(last.When)}, before Axiom was opened this time";
        SetLane(SyntaxStatusText, SyntaxIcon, SyntaxProgress, "Not analysed in this session", LaneState.Stopped);
        SetLane(LogicStatusText, LogicIcon, LogicProgress, "Not analysed in this session", LaneState.Stopped);

        EmptyState.Visibility = Visibility.Visible;
        (EmptyTitleText.Text, EmptyBodyText.Text) = last is null
            ? ("Not analysed yet", "Press Re-analyse to build, run and read it, and its report is shown here.")
            : ("Analyse it again to see its findings",
               "The history keeps how many errors, warnings and suggestions each analysis found, its health and its size - never the " +
               "findings themselves. Press Re-analyse to list them again, each with its cause and its fix.");
    }

    /// <summary>Keeps the report on screen as it finished, so it can be exported as it stands.</summary>
    private void KeepForSaving(CheckReport report, AnalysisKind kind, DateTimeOffset analysedAt)
    {
        _shownReport = report;
        _shownKind = kind;
        _shownReportAt = analysedAt;
        SaveReportButton.IsEnabled = true;
    }

    /// <summary>
    /// Opens a program's page - its overview, or its report when <paramref name="part"/> says so: its analysis of this session
    /// in full when one is held, and otherwise what the history keeps of it. While one program is being analysed, only its own
    /// page opens.
    /// </summary>
    private void OpenProject(string file, AppPage part = AppPage.Project)
    {
        if (_cancellation is not null && !SameFile(file, _chosenPath))
        {
            MessageBox.Show(this,
                $"Axiom is analysing {ProgramShown(_chosenPath)}. Another program can be opened when it has finished, or after pressing Stop.",
                "Axiom", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // A running analysis of this program keeps the report column; it is already this program's.
        if (_cancellation is null)
        {
            var held = _checkedThisSession.GetValueOrDefault(file);

            _chosenPath = file;
            _pasting = IsPasted(file);
            _launch = TargetFactory.FromFile(file);
            _language = held?.Language ?? CodeLanguage.Of(file) ?? CodeLanguage.Any;
            _pastedLanguage = held?.WorkedOutLanguage;

            StopWatchingForSaves();
            CloseCodeViewer();

            if (held is null) ShowNotHeld(file);
            else
            {
                ShowHeld(held);

                // Saves are followed for a program analysed on its own; a folder's programs were each analysed once, as they were.
                if (held.CheckedAlone && !held.Pasted && _launch?.ForReadingTheCode is { Ok: true }) WatchForSaves();
            }

            if (ChosenPanel.Visibility == Visibility.Visible) ShowChosenOnOverview();
        }

        FillProjectPage(file);
        ShowPage(part);
    }

    /// <summary>Fills a program's page around its report: its header, its measures, its facts, its first actions and its code.</summary>
    private void FillProjectPage(string file)
    {
        var held = _checkedThisSession.GetValueOrDefault(file);
        var record = held?.Record ?? _history.LastTime(file);
        var project = Projects().FirstOrDefault(listed => SameFile(listed.File, file));
        var name = IsPasted(file) ? "Pasted code" : Path.GetFileName(file);

        ProjectTitleText.Text = name;
        ProjectBreadcrumbText.Text = name;
        ProjectPathText.Text = IsPasted(file) ? $"Saved as {file} to be analysed" : file;
        ProjectPathText.ToolTip = file;
        ProjectLastAnalysedText.Text = record is null ? "Not analysed yet" : $"Last analysed {Shown.Ago(record.When)}";
        ProjectLastAnalysedText.ToolTip = record?.When.ToLocalTime().ToString("d MMMM yyyy, HH:mm:ss");

        FillProjectMeasures(record);

        var launch = TargetFactory.FromFile(file);
        var packageManagers = ProjectFolder.PackageManagersOf(file);
        ProjectFactsList.ItemsSource = new List<ProjectFact>
        {
            new("Language", held is null ? CodeLanguage.Of(file)?.Name ?? "Worked out from the code when it is analysed" : LanguageOf(held)),
            new("How it runs", launch.Ok ? launch.Explanation : launch.Problem ?? "It cannot be run."),
            new("Package managers", packageManagers.Count == 0 ? "None found beside it" : string.Join(", ", packageManagers.Select(seen => seen.Said))),
            new("Last analysed", record?.When.ToLocalTime().ToString("d MMMM yyyy, HH:mm") ?? "Not yet"),
            new("Analysis mode", record is null ? "Not yet" : record.Depth is null ? "Not kept: analysed before Axiom kept it" : Shown.DepthOf(record.Depth)),
            new("Analyses kept", project is null ? "None" : Shown.Counted(project.Checks, "analysis", "analyses")),
        };

        var actions = held is null ? [] : ActionRowsOf(file, held);
        ProjectActionsList.ItemsSource = actions.Take(ActionsOnProjectPage).ToList();
        ProjectActionsEmptyText.Text = held is not null
            ? actions.Count == 0 ? "Nothing to do: it has no finding to fix." : ""
            : record is null
                ? "Analyse it to list what to fix first."
                : "Analyse it again to list its actions: the history keeps how many there were, never the actions.";
        ProjectActionsEmptyText.Visibility = ProjectActionsEmptyText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ViewProjectActionsButton.Content = actions.Count > ActionsOnProjectPage ? $"View all {actions.Count} of its actions →" : "View its actions →";
        ViewProjectActionsButton.Visibility = actions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ExploreFolder(Path.GetDirectoryName(file) ?? file);
    }

    /// <summary>The language an analysis held was made in, as its report says it.</summary>
    private static string LanguageOf(HeldCheck held) =>
        held.WorkedOutLanguage is { } workedOut ? $"{workedOut.Name}, worked out from the code"
        : held.Language.IsAny ? "Worked out from the code" : held.Language.Name;

    /// <summary>The measure cards from a program's last analysis; "—" with the reason for each one it did not keep or could not measure.</summary>
    private void FillProjectMeasures(CheckRecord? record)
    {
        const string NotYet = "Not analysed yet";

        ProjectHealthValue.Text = record?.Health?.ToString() ?? Shown.NotKept;
        ProjectHealthValueBar.Value = record?.Health ?? 0;
        ProjectHealthValueBar.Tag = Shown.BandOf(record?.Health);
        ProjectHealthNote.Text = record is null ? NotYet
            : record.Health is null ? "Not kept: analysed before Axiom kept a health score"
            : record.Depth == CheckDepth.Quick ? "Out of 100, from reading the code only"
            : "Out of 100";
        ProjectHealthNote.ToolTip = record?.Depth == CheckDepth.Quick ? QuickHealthLeavesOut : null;

        var size = record?.Size;
        var sizeNotKept = record is null ? NotYet
            : record.Depth is null ? "Not kept: analysed before Axiom kept its size"
            : "Not measured: its code could not be read";

        (ProjectFilesValue.Text, ProjectFilesNote.Text) = size is null
            ? (Shown.NotKept, sizeNotKept)
            : (size.Files.ToString(), "Its own files Axiom read");
        (ProjectLinesValue.Text, ProjectLinesNote.Text) = size is null
            ? (Shown.NotKept, sizeNotKept)
            : (size.Lines.ToString("N0"), "Lines that are not blank");
        (ProjectClassesValue.Text, ProjectClassesNote.Text) = size is null ? (Shown.NotKept, sizeNotKept)
            : size.Classes is { } classes ? (classes.ToString(), "As Axiom's reader of its language reads them")
            : (Shown.NotKept, "Not measured: Axiom does not read this language into classes, or could not read its code");
        (ProjectFunctionsValue.Text, ProjectFunctionsNote.Text) = size is null ? (Shown.NotKept, sizeNotKept)
            : size.Functions is { } functions ? (functions.ToString(), "Named functions and methods")
            : (Shown.NotKept, "Not measured: Axiom does not read this language into functions, or could not read its code");

        (ProjectIssuesValue.Text, ProjectIssuesNote.Text) = record is null
            ? (Shown.NotKept, NotYet)
            : ((record.Errors + record.Warnings + record.Suggestions).ToString(),
               $"{Shown.Counted(record.Errors, "error", "errors")}, {Shown.Counted(record.Warnings, "warning", "warnings")}, " +
               $"{Shown.Counted(record.Suggestions, "suggestion", "suggestions")}");
        (ProjectActionsValue.Text, ProjectActionsNote.Text) = record is null ? (Shown.NotKept, NotYet)
            : record.Actions is { } actions ? (actions.ToString(), "Each one fix for every finding one rule made")
            : (Shown.NotKept, "Not kept: analysed before Axiom counted actions");
    }

    /// <summary>Lists the code in the program's folder in the explorer, read away from the window, as a big folder takes a moment.</summary>
    private async void ExploreFolder(string folder)
    {
        if (SameFile(folder, _exploredFolder)) return;

        _exploredFolder = folder;
        _explorerFiles = [];
        CodeExplorer.ItemsSource = null;
        CodeExplorerNote.Text = "Reading the folder…";

        var explored = await Task.Run(() => ProjectFolder.Explore(folder));
        if (!SameFile(folder, _exploredFolder)) return;

        var files = new List<string>();
        void AddFilesOf(ExplorerEntry entry)
        {
            if (!entry.IsFolder) files.Add(entry.Path);
            foreach (var child in entry.Children) AddFilesOf(child);
        }
        AddFilesOf(explored);
        _explorerFiles = files;

        CodeExplorer.ItemsSource = explored.Children;
        CodeExplorerNote.Text = files.Count == 0
            ? "No file Axiom can analyse is in its folder."
            : $"{Shown.Counted(files.Count, "file", "files")} Axiom can analyse in {explored.Name}" +
              (files.Count >= ProjectFolder.MostEntries ? $" - only the first {ProjectFolder.MostEntries} are listed" : "") +
              ". Build output, dependencies and caches are left out. Click a file to read it.";
    }

    private void ExplorerEntry_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ExplorerEntry { IsFolder: false } entry) ShowCode(entry.Path, 0);
    }

    private void CodeExplorer_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && CodeExplorer.SelectedItem is ExplorerEntry { IsFolder: false } entry) ShowCode(entry.Path, 0);
    }

    /// <summary>
    /// Shows a file of the program beside its code explorer, read-only, with its lines numbered and <paramref name="line"/>
    /// selected when it is above 0.
    /// </summary>
    private void ShowCode(string path, int line)
    {
        CodeViewerTitle.Text = Path.GetFileName(path);
        CodeViewerTitle.ToolTip = path;
        CodeViewerHint.Visibility = Visibility.Collapsed;
        CodeViewer.Visibility = Visibility.Visible;

        string[] lines;
        try
        {
            if (new FileInfo(path).Length > LargestFileShown)
            {
                CodeViewerText.Text = "";
                CodeViewerNote.Text = $"It is larger than {LargestFileShown / 1_000_000} MB, so it is not shown here. Open it in an editor.";
                return;
            }

            lines = File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            CodeViewerText.Text = "";
            CodeViewerNote.Text = $"It could not be read: {ex.Message}";
            return;
        }

        var numberWidth = lines.Length.ToString().Length;
        CodeViewerText.Text = string.Join("\n", lines.Select((text, index) => $"{(index + 1).ToString().PadLeft(numberWidth)}  {text}"));
        CodeViewerNote.Text = line > 0 && line <= lines.Length
            ? $"Line {line} of {lines.Length}  ·  read-only"
            : $"{Shown.Counted(lines.Length, "line", "lines")}  ·  read-only";

        if (line <= 0 || line > lines.Length)
        {
            CodeViewerText.ScrollToHome();
            return;
        }

        // Selected once the text has been laid out, as only then does the box know where each line is.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var start = CodeViewerText.GetCharacterIndexFromLineIndex(line - 1);
            if (start < 0) return;

            CodeViewerText.Focus();
            CodeViewerText.Select(start, numberWidth + 2 + lines[line - 1].Length);
            CodeViewerText.ScrollToLine(line - 1);
        });
    }

    private void CloseCodeViewer_Click(object sender, RoutedEventArgs e) => CloseCodeViewer();

    private void CloseCodeViewer()
    {
        CodeViewer.Visibility = Visibility.Collapsed;
        CodeViewerHint.Visibility = Visibility.Visible;
    }

    private void ProjectAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ActionRow row) OpenAction(row);
    }

    private void ViewProjectActions_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(AppPage.Actions);
        ActionsPageView.ShowProject(_chosenPath is null ? null : Path.GetFileName(_chosenPath));
    }

    /// <summary>Opens one action in full, remembering the page it was opened from for its Back.</summary>
    private void OpenAction(ActionRow row)
    {
        if (_pageShown != AppPage.Action) _pageBeforeAction = _pageShown;

        // The health its improvements start from is that of the findings it was made from, which may have been read again since.
        var findings = _checkedThisSession.TryGetValue(row.ProjectFile, out var held) ? held.Findings : row.Action.Issues;
        var searched = row.Action.Issues.Any(issue => _foundOnline.ContainsKey(FoundOnlineKey(row.ProjectFile, issue)));

        ActionPageView.Show(row, HealthScore.Of(findings, row.ProjectFile).Score, searched);
        ShowPage(AppPage.Action);
    }

    /// <summary>Opens the program a finding is in, with the finding opened and scrolled to - or the program alone, for one fixed since.</summary>
    private void OpenIssue(string file, Finding finding)
    {
        OpenProject(file, AppPage.ProjectReport);
        if (_pageShown != AppPage.ProjectReport || !SameFile(_chosenPath, file)) return;
        if (_findings.FirstOrDefault(row => row.Finding.Id == finding.Id) is not { } shownRow) return;

        if (IsEfficiency(shownRow)) EfficiencyTab.IsChecked = true;
        else
        {
            ProblemsTab.IsChecked = true;
            FilterAll.IsChecked = true;
        }

        shownRow.IsExpanded = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => BringFindingIntoView(shownRow));
    }

    /// <summary>
    /// Scrolls the findings column to a finding's card. Only the cards the column shows are built, so a card further down
    /// is brought into the column by its place in the list first, and scrolled to once the column has built it - looked
    /// for again each time the column has laid itself out, a few times at most.
    /// </summary>
    private void BringFindingIntoView(FindingRow row, int triesLeft = 4)
    {
        var place = FindingsList.Items.IndexOf(row);
        if (place < 0 || FindingsColumnPanel() is not { } column || column.ScrollOwner is not { } scroller) return;

        if (FindingsList.ItemContainerGenerator.ContainerFromIndex(place) is not FrameworkElement card)
        {
            column.BringIndexIntoViewPublic(place);
            if (triesLeft > 1) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => BringFindingIntoView(row, triesLeft - 1));
            return;
        }

        // As much of it as the column shows at once, as WPF's scroll viewer shows a child taller than itself: its top when it
        // is below the column, its bottom when it is above, and the part shown already when it fills the column.
        var top = card.TransformToAncestor(scroller).Transform(new Point(0, 0)).Y;
        var shown = Math.Min(card.ActualHeight, scroller.ViewportHeight);
        var fillsTheColumn = top <= 0 && top + card.ActualHeight >= scroller.ViewportHeight;
        var partTop = fillsTheColumn ? -top : top < 0 ? card.ActualHeight - shown : 0;
        KeepPartOfCardShown(card, scroller, new Rect(0, partTop, card.ActualWidth, shown));
    }

    /// <summary>
    /// Scrolls the findings column to show that part of a card, and keeps it there while the column settles: the cards
    /// built around it make the column estimate again the height of those not built, which moves what it shows. Each time
    /// the estimate changes the part is shown again - until the reader scrolls, clicks or types in the column, or for 5
    /// seconds at most.
    /// </summary>
    private void KeepPartOfCardShown(FrameworkElement card, ScrollViewer scroller, Rect part)
    {
        var settling = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };

        void ShowIfMoved()
        {
            if (!card.IsDescendantOf(scroller)) return;
            var partTop = card.TransformToAncestor(scroller).Transform(new Point(0, part.Top)).Y;
            if (partTop < -0.5 || partTop + part.Height > scroller.ViewportHeight + 0.5) card.BringIntoView(part);
        }
        void OnScrollChanged(object sender, ScrollChangedEventArgs changed)
        {
            // Only the column's own estimate, not a code block's scrolling inside a card.
            if (ReferenceEquals(changed.OriginalSource, scroller) && changed.ExtentHeightChange != 0) ShowIfMoved();
        }
        void StopKeeping()
        {
            settling.Stop();
            scroller.ScrollChanged -= OnScrollChanged;
            scroller.PreviewMouseWheel -= OnReadersOwn;
            scroller.PreviewMouseDown -= OnReadersOwn;
            scroller.PreviewKeyDown -= OnReadersOwn;
        }
        void OnReadersOwn(object sender, RoutedEventArgs e) => StopKeeping();

        ShowIfMoved();
        scroller.ScrollChanged += OnScrollChanged;
        scroller.PreviewMouseWheel += OnReadersOwn;
        scroller.PreviewMouseDown += OnReadersOwn;
        scroller.PreviewKeyDown += OnReadersOwn;
        settling.Tick += (_, _) => StopKeeping();
        settling.Start();
    }

    /// <summary>The panel the findings column lays its items out in: the nearest of its kind inside the column.</summary>
    private VirtualizingStackPanel? FindingsColumnPanel()
    {
        var waiting = new Queue<DependencyObject>([FindingsList]);
        while (waiting.TryDequeue(out var element))
        {
            if (element is VirtualizingStackPanel panel) return panel;
            for (var child = 0; child < VisualTreeHelper.GetChildrenCount(element); child++) waiting.Enqueue(VisualTreeHelper.GetChild(element, child));
        }
        return null;
    }

    /// <summary>An action as a row, with its sources and whether it was marked done.</summary>
    private ActionRow NewActionRow(RecommendedAction action, string file, int number)
    {
        IReadOnlyList<FixCandidate> foundOnline =
            [.. action.Issues.SelectMany(issue => _foundOnline.GetValueOrDefault(FoundOnlineKey(file, issue)) ?? [])];

        return new ActionRow(action, file, number, ActionEvidence.Of(action, foundOnline)) { MarkedDone = _actionsDone.Contains(ActionKey(file, action)) };
    }

    /// <summary>One program's actions, in the order Axiom recommends them.</summary>
    private List<ActionRow> ActionRowsOf(string file, HeldCheck held) =>
        [.. RecommendedActions.Of(held.Findings, file).Select((action, index) => NewActionRow(action, file, index + 1))];

    /// <summary>
    /// The actions of every program held for this session, by the health each gives back, then by impact, then by how many
    /// findings each fixes - the order each program's own actions are in.
    /// </summary>
    private IReadOnlyList<ActionRow> ActionRowsOfThisSession()
    {
        var ordered = _checkedThisSession
            .SelectMany(held => RecommendedActions.Of(held.Value.Findings, held.Key).Select(action => (File: held.Key, Action: action)))
            .OrderByDescending(found => found.Action.HealthGain)
            .ThenBy(found => found.Action.Impact)
            .ThenByDescending(found => found.Action.Issues.Count)
            .ToList();

        return [.. ordered.Select((found, index) => NewActionRow(found.Action, found.File, index + 1))];
    }

    /// <summary>
    /// Every finding of the programs held for this session, each as it stands against the last analysis of its program - New or
    /// Still there, or Found for a first analysis - and those that analysis found that this one did not, as Fixed.
    /// </summary>
    private IReadOnlyList<IssueRow> IssueRowsOfThisSession()
    {
        var rows = new List<IssueRow>();
        foreach (var (file, held) in _checkedThisSession.OrderByDescending(held => held.Value.AnalysedAt))
        {
            foreach (var finding in held.Findings)
            {
                var status = held.Comparison?.StatusOf(finding) switch
                {
                    SinceLastCheck.New => "New",
                    SinceLastCheck.StillThere => "Still there",
                    _ => "Found",
                };
                rows.Add(new IssueRow(finding, file, rows.Count + 1, status));
            }

            foreach (var fixedFinding in held.Comparison?.Fixed ?? []) rows.Add(new IssueRow(fixedFinding, file, rows.Count + 1, "Fixed"));
        }

        return rows;
    }

    /// <summary>How many programs in the history have no analysis held for this session, so no findings to list.</summary>
    private int ProgramsNotHeld() => Projects().Count(project => !_checkedThisSession.ContainsKey(project.File));

    /// <summary>Every analysis the history holds, the most recent first, each saying whether its report is still to hand.</summary>
    private IReadOnlyList<ReportRow> ReportRows()
    {
        var analyses = _history.All.OrderByDescending(check => check.When).ToList();
        var latestOfEach = analyses
            .GroupBy(check => check.File, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(checks => checks.Key, checks => checks.Max(check => check.When), StringComparer.OrdinalIgnoreCase);

        return [.. analyses.Select(check => new ReportRow(
            check,
            heldInFull: _checkedThisSession.TryGetValue(check.File, out var held) && held.Record.When == check.When,
            isLatest: latestOfEach[check.File] == check.When))];
    }

    /// <summary>Which report the exports save: the one in the report column, or none.</summary>
    private string? ReportOpenSaid() =>
        _shownReport is null ? null : $"{ProgramShown(_chosenPath)}, analysed {Shown.Ago(_shownReportAt)}";

    /// <summary>The report in the report column, as a page to export: everything the window shows of each finding.</summary>
    private ReportPage? ShownReportPage()
    {
        if (_shownReport is not { } report) return null;

        return new ReportPage
        {
            Program = ProgramShown(_launch?.ShownFile ?? _chosenPath),
            Language = LanguageShown(finished: true),
            CheckedAt = _shownReportAt,
            HowItRan = _shownKind switch
            {
                AnalysisKind.ReadAgainOnSave => "Read again as it was saved, and not compiled or run.",
                AnalysisKind.Quick => "Analysed in Quick mode: the code was read as it was saved, and nothing was built or run.",
                _ => _launch?.Explanation,
            },
            SyntaxSummary = report.SyntaxSummary,
            LogicSummary = report.LogicSummary,
            Notes = [.. _notes],
            Tried = _tried,
            Recognised = _recognised,
            FileMap = _fileMap,
            RanAgain = _ranAgain,
            WhatIf = _whatIf,
            Proofs = _proofs,
            Complexity = _complexity,
            Coverage = _coverage,
            ReliedOn = _reliedOn,
            OftenChanged = _oftenChanged,
            Criticality = _criticality.Said,
            CriticalityOutOf = _criticality.OutOf,
            CriticalityByFile = _criticality.ByFile,
            CriticalityMap = report.CriticalityMap,
            Suspicion = report.Suspicion,
            Escalation = report.Escalation,
            VisualChanges = report.VisualChanges,
            Priority = report.Priority,
            PriorityOutOf = report.PriorityOutOf,
            HistoricalRisk = report.HistoricalRisk,
            Health = HealthSaid(report.Findings, _shownKind, _launch?.ShownFile ?? _chosenPath),
            Findings = [.. _findings.Select(row => row.Finding)],
            SinceLastCheck = _comparison,
            Recurring = _recurring,
            Output = [.. _output.Select(row => row.DisplayLine)],
        };
    }

    /// <summary>
    /// Saves the report on screen - as a web page with everything the window shows, a PDF of its summary and each finding's
    /// cause, fix and code, or the same in JSON - beside the program, unless it was pasted.
    /// </summary>
    private void ExportReport(ReportFormat format)
    {
        if (ShownReportPage() is not { } page) return;

        var (filter, fileName, extension) = format switch
        {
            ReportFormat.Pdf => ("PDF document (*.pdf)|*.pdf", page.SuggestedPdfFileName, ".pdf"),
            ReportFormat.Json => ("JSON (*.json)|*.json", page.SuggestedJsonFileName, ".json"),
            _ => ("Web page (*.html)|*.html", page.SuggestedFileName, ".html"),
        };

        // Beside the program, where the person will look for it - unless it was pasted, and lives in the temp folder.
        var programFolder = _pasting ? null : Path.GetDirectoryName(_chosenPath);
        var dialog = new SaveFileDialog
        {
            Title = "Export the report",
            Filter = filter,
            FileName = fileName,
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = programFolder is not null && Directory.Exists(programFolder) ? programFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var withoutMark = new UTF8Encoding(false);
            var bytes = format switch
            {
                ReportFormat.Pdf => page.ToPdf(),
                ReportFormat.Json => withoutMark.GetBytes(page.ToJson()),
                _ => withoutMark.GetBytes(page.ToHtml()),
            };
            File.WriteAllBytes(dialog.FileName, bytes);
            if (format == ReportFormat.WebPage) Flash(SaveReportButton, "Saved");
            _logger?.Write($"Report exported to {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The report could not be saved there:\n\n{ex.Message}", "Axiom", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Saves the history as Axiom keeps it - counts, times and fingerprints, never code - as JSON.</summary>
    private void ExportHistory()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export the analysis history",
            Filter = "JSON (*.json)|*.json",
            FileName = "Axiom history.json",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(_history, JsonOptions.Default), new UTF8Encoding(false));
            _logger?.Write($"History exported to {dialog.FileName}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"The history could not be saved there:\n\n{ex.Message}", "Axiom", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Searches online for the fix of a finding with an error - GitHub, Stack Overflow and the official Python, Microsoft and
    /// Java documentation - and keeps what was found for the actions' sources. Only the error's normalised text is sent.
    /// </summary>
    private async Task<SessionOutcome?> LookUpOnlineAsync(Finding finding, string programFile, LaunchPlan launch, CodeLanguage language)
    {
        if (finding.Error is not { } error || launch.Spec is not { } spec) return null;

        var session = new FixFinderSession(_http, _sources) { Language = language };
        session.Log += OnLog;

        try
        {
            var run = new TargetRunResult
            {
                Outcome = RunOutcome.ExitedNonZero,
                Lines = [],
                Duration = TimeSpan.Zero,
                Explanation = "",
                Error = error,
            };

            var outcome = await session.LookUpAsync(run, error, spec, launch.SourceFolder, finding.Kind == FindingKind.Syntax);
            _foundOnline[FoundOnlineKey(programFile, finding)] = outcome.Candidates;
            return outcome;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"The search did not work:\n\n{ex.Message}", "Axiom", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        finally
        {
            session.Log -= OnLog;
        }
    }

    private void ShowFixFound(SessionOutcome outcome) =>
        new FixFoundWindow(new FixFoundContext(outcome, _http, _logger)) { Owner = this }.ShowDialog();

    /// <summary>Search online, pressed on an action's page: shows what was found, then the action again with those pages among its sources.</summary>
    private async Task SearchOnlineForActionAsync(ActionRow row, Finding finding)
    {
        var held = _checkedThisSession.GetValueOrDefault(row.ProjectFile);
        var language = held?.Language ?? CodeLanguage.Of(row.ProjectFile) ?? CodeLanguage.Any;

        if (await LookUpOnlineAsync(finding, row.ProjectFile, TargetFactory.FromFile(row.ProjectFile), language) is not { } outcome) return;

        ShowFixFound(outcome);
        if (_pageShown == AppPage.Action) OpenAction(NewActionRow(row.Action, row.ProjectFile, row.Number));
    }

    private void MarkActionDone(ActionRow row)
    {
        var key = ActionKey(row.ProjectFile, row.Action);
        if (row.MarkedDone) _actionsDone.Add(key);
        else _actionsDone.Remove(key);
    }
}
