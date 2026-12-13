using System.IO;
using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Checking;
using FixFinder.Core.Reporting;
using FixFinder.Desktop;

namespace FixFinder.Gui.Pages;

/// <summary>A kind of source behind an action, with how many there are and each of them, for the evidence card.</summary>
public sealed record EvidenceGroup(string Kind, int Count, IReadOnlyList<EvidenceLink> Sources);

/// <summary>One source, as a link when it is a page and as words when it is one of Axiom's own rules.</summary>
public sealed record EvidenceLink(string Name, string? Url)
{
    public bool HasUrl => Url is not null;

    public bool HasNoUrl => Url is null;
}

/// <summary>A file an action changes, with the lines of its findings in it.</summary>
public sealed record AffectedFile(string Name, string Path, string Lines, int FirstLine);

/// <summary>A step of the suggested approach: where, and what to do there.</summary>
public sealed record ApproachStep(int Number, string Where, string What);

/// <summary>
/// One action in full: why it matters, what it would take and give - as far as the check measured either - where its
/// fixes come from, the files it changes, and what to do, a step for each of its findings.
/// </summary>
public partial class ActionPage : UserControl
{
    /// <summary>The most steps the suggested approach lists; the rest are on the project's report.</summary>
    private const int MostSteps = 10;

    private ActionRow? _shown;

    public ActionPage()
    {
        InitializeComponent();
    }

    public event Action? BackRequested;

    public event Action<ActionRow>? OpenProjectRequested;

    /// <summary>Asks for a file of the action's program to be shown at a line.</summary>
    public event Action<ActionRow, string, int>? OpenFileRequested;

    /// <summary>Asks for the error of one of the action's findings to be searched for online.</summary>
    public event Action<ActionRow, Finding>? SearchRequested;

    public event Action<ActionRow>? MarkedDoneChanged;

    public event Action<string>? OpenAddressRequested;

    /// <summary>Shows an action of a program whose health score is <paramref name="healthNow"/>.</summary>
    /// <param name="searched">Whether Search online has been pressed for its findings in this session.</param>
    public void Show(ActionRow row, int healthNow, bool searched)
    {
        _shown = row;
        var action = row.Action;
        var first = action.Issues[0];

        BreadcrumbText.Text = action.Title;
        InlineCode.SetText(TitleText, action.Title);
        TitleText.ToolTip = action.Title;
        ImpactBadge.Tag = action.ImpactSaid;
        ImpactText.Text = $"{action.ImpactSaid} impact";
        ProjectText.Text = $"{row.Project}  ·  {Shown.Counted(action.Issues.Count, "finding", "findings")}  ·  {row.ProjectFile}";

        InlineCode.SetText(WhyText, first.WhyItMatters);
        InlineCode.SetText(ExplanationText, first.Explanation);
        ExplanationText.Visibility = first.Explanation.Length > 0 && first.Explanation != first.WhyItMatters ? Visibility.Visible : Visibility.Collapsed;

        EffortText.Text = action.LinesToChange is { } lines ? $"{Shown.Counted(lines, "line", "lines")} to change" : "Not measured";
        EffortNote.Text = action.LinesToChange is null
            ? "None of its findings has a fix written as a change to count. Axiom does not estimate time."
            : $"{(action.ChangesCounted == action.Issues.Count ? "Counted" : $"Counted for {action.ChangesCounted} of its {action.Issues.Count} findings")} " +
              $"from its fixes' changes, in {Shown.Counted(action.Files.Count, "file", "files")}. Axiom does not estimate time.";

        ConfidenceText.Text = Shown.ConfidenceOf(action.Confidence);
        ConfidenceNote.Text = "The least sure Axiom is of any of its findings. " + (action.FixesShownToWork > 0
            ? $"{action.FixesShownToWork} of its fixes {(action.FixesShownToWork == 1 ? "was" : "were")} run in a copy of the program, and the failure stopped."
            : "None of its fixes was run in a copy of the program.");

        ImprovementsList.ItemsSource = Improvements(action, healthNow);
        ShowEvidence(row.Evidence, searched, action.Issues.Any(issue => issue.Error is not null));

        var files = AffectedFiles(action);
        FilesTitle.Text = $"Affected files ({files.Count})";
        FilesList.ItemsSource = files;
        StepsList.ItemsSource = Steps(action);

        ShowMarkedDone();
    }

    /// <summary>How many of the problems a fix brings, or of the complexity changes, are named before the rest are counted.</summary>
    private const int MostNamed = 3;

    /// <summary>
    /// What fixing it would give and change, each measured: the findings it fixes, the health it gives back, fixes shown to
    /// work, what its fixes bring and do to complexity when made in a copy, and the code that calls what they change.
    /// </summary>
    private static List<string> Improvements(RecommendedAction action, int healthNow)
    {
        var said = new List<string>
        {
            action.FollowingFromAnother > 0
                ? $"{Shown.Counted(action.Issues.Count, "finding", "findings")} fixed - {action.FollowingFromAnother} of them shown to follow from another, and gone when it is fixed"
                : $"{Shown.Counted(action.Issues.Count, "finding", "findings")} fixed",
            action.HealthGain > 0
                ? $"Health {healthNow} → {healthNow + action.HealthGain} (+{action.HealthGain}), by Axiom's health score, if nothing else changes"
                : "Health unchanged: its findings are efficiency findings, which take nothing off the score",
        };
        if (action.AreaGains.Count > 0)
            said.Add($"By part of the page's health: {string.Join("; ", action.AreaGains.Select(gain => gain.Said))}");

        if (action.FixesShownToWork > 0)
            said.Add($"{action.FixesShownToWork} of its fixes shown to work, each run in a copy of the program");

        said.AddRange(SideEffects(action));
        return said;
    }

    /// <summary>
    /// What its fixes were measured to bring when each was made in a copy and the file read again by the same checks: new
    /// problems, and changes in how complex a function is; then what calls the code they change.
    /// </summary>
    private static List<string> SideEffects(RecommendedAction action)
    {
        var said = new List<string>();
        if (action.FixesReadAgain > 0)
        {
            var fixesRead = action.FixesReadAgain == action.FixesWritten ? "its fixes" : $"{action.FixesReadAgain} of its {action.FixesWritten} fixes";
            var problems = action.ProblemsBrought;
            said.Add(problems.Count == 0
                ? $"No new problem found with {fixesRead} made, each in a copy read again by the same checks"
                : $"{Shown.Counted(problems.Count, "new problem", "new problems")} found with {fixesRead} made, each in a copy read again: " +
                  Named(problems.Select(brought => $"{brought.Problem.Said.TrimEnd('.')} - line {brought.Problem.Line} of {Path.GetFileName(brought.File)} with the fix made")));

            if (action.ComplexityChanged.Count > 0)
            {
                said.AddRange(action.ComplexityChanged.Take(MostNamed).Select(changed =>
                    $"Complexity of {changed.Change.Function} {changed.Change.AsItIs} → {changed.Change.WithTheFix} with the fix on line {changed.FixLine} made, by McCabe's count"));
                if (action.ComplexityChanged.Count > MostNamed)
                    said.Add($"{action.ComplexityChanged.Count - MostNamed} more changes in complexity, not listed");
            }
            else if (action.ComplexityCompared)
            {
                said.Add("No function's complexity changed with its fixes made, by McCabe's count");
            }

            if (action.FixesReadLessWell > 0)
                said.Add($"{Shown.Counted(action.FixesReadLessWell, "fix", "fixes")} left the file reading less well, so nothing was compared for {(action.FixesReadLessWell == 1 ? "it" : "them")}");
        }
        else if (action.FixesWritten > 0)
        {
            said.Add("What its fixes bring not measured: an analysis reads again, each in a copy with its fix made, only the first " +
                     $"{CheckLimits.Standard.FixesFollowed} fixes in the order the report lists their findings - {CheckLimits.Deep.FixesFollowed} in Deep - " +
                     "and none of these was among them");
        }

        if (action.CalledBy.Count > 0)
            said.Add($"What it changes is called from {Shown.Counted(action.CalledBy.Count, "place", "places")}, which a change there could affect: {Named(action.CalledBy)}");

        return said;
    }

    /// <summary>The first few of a list, joined, with how many more there are: "a; b; c, and 2 more".</summary>
    private static string Named(IEnumerable<string> listed)
    {
        var all = listed.ToList();
        var named = string.Join("; ", all.Take(MostNamed));
        return all.Count > MostNamed ? $"{named}, and {all.Count - MostNamed} more" : named;
    }

    private void ShowEvidence(IReadOnlyList<EvidenceSource> evidence, bool searched, bool searchable)
    {
        EvidenceList.ItemsSource = evidence
            .GroupBy(source => source.Kind)
            .Select(kind => new EvidenceGroup(ActionEvidence.Said(kind.Key), kind.Count(), [.. kind.Select(source => new EvidenceLink(source.Name, source.Url))]))
            .ToList();
        SourcesCountText.Text = Shown.Counted(evidence.Count, "source", "sources");

        NotSearchedText.Text = !searchable
            ? "None of its findings is an error message to search online for; its sources are Axiom's own rules and the documentation each finding points to."
            : searched
                ? "Searched online for in this session: the pages found are listed above."
                : "Not searched online yet: GitHub, Stack Overflow and the official Python, Microsoft and Java documentation are searched only when you ask.";
        SearchOnlineButton.Visibility = searchable ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Each file its findings are in, with the lines of them, in the order its findings are.</summary>
    private static List<AffectedFile> AffectedFiles(RecommendedAction action) =>
        [.. action.Issues
            .GroupBy(issue => issue.InNotebook?.Notebook ?? issue.File, StringComparer.OrdinalIgnoreCase)
            .Select(inFile =>
            {
                var lines = inFile.Select(issue => issue.InNotebook?.Line ?? issue.Line).OfType<int>().Distinct().Order().ToList();
                var said = lines.Count == 0 ? "the whole file" : lines.Count == 1 ? $"line {lines[0]}" : $"lines {string.Join(", ", lines)}";
                return new AffectedFile(Path.GetFileName(inFile.Key), inFile.Key, said, lines.FirstOrDefault(1));
            })];

    /// <summary>A step for each finding: its fix where it is, or, for one that follows from another, that it goes with that one.</summary>
    private static List<ApproachStep> Steps(RecommendedAction action)
    {
        var steps = new List<ApproachStep>();
        var stepOfFinding = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var issue in action.Issues.Take(MostSteps))
        {
            var what = issue.CausedBy is { } relation && stepOfFinding.TryGetValue(relation.RootId, out var rootStep)
                ? $"Goes when step {rootStep} is done: {relation.Because}."
                : issue.SuggestedFix;
            steps.Add(new ApproachStep(steps.Count + 1, FindingText.Location(issue), what));
            stepOfFinding.TryAdd(issue.Id, steps.Count);
        }

        if (action.Issues.Count > MostSteps)
            steps.Add(new ApproachStep(steps.Count + 1, "", $"And the other {action.Issues.Count - MostSteps}, each on the project's report."));

        steps.Add(new ApproachStep(steps.Count + 1, "", "Analyse the program again: its report says which findings are gone, and which are still there."));
        return steps;
    }

    private void ShowMarkedDone()
    {
        if (_shown is null) return;
        MarkDoneText.Text = _shown.MarkedDone ? "Marked as done" : "Mark as done";
    }

    private void BackToActions_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not null) OpenProjectRequested?.Invoke(_shown);
    }

    private void MarkDone_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is null) return;

        _shown.MarkedDone = !_shown.MarkedDone;
        ShowMarkedDone();
        MarkedDoneChanged?.Invoke(_shown);
    }

    private void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not null && (sender as FrameworkElement)?.Tag is AffectedFile file) OpenFileRequested?.Invoke(_shown, file.Path, file.FirstLine);
    }

    private void SearchOnline_Click(object sender, RoutedEventArgs e)
    {
        if (_shown?.Action.Issues.FirstOrDefault(issue => issue.Error is not null) is { } searchable) SearchRequested?.Invoke(_shown, searchable);
    }

    private void OpenSource_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string address) OpenAddressRequested?.Invoke(address);
    }
}
