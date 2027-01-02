using FixFinder.Core.Checking;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;

namespace FixFinder.Presentation;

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
/// Fix Studio's recommended actions, over every program analysed in this session, and the one chosen in full: why it matters, what it
/// would take and give as far as the analysis measured either, where its fixes come from, the files it changes, and what to do.
/// </summary>
public sealed class ActionsPage : PageModel
{
    /// <summary>The most steps the suggested approach lists; the rest are in the program's findings.</summary>
    private const int MostSteps = 10;

    /// <summary>How many of the problems a fix brings, or of the complexity changes, are named before the rest are counted.</summary>
    private const int MostNamed = 3;

    private readonly IDesktop _desktop;

    /// <summary>The actions marked as done in this session, by program and action; analysing the program again says whether they are.</summary>
    private readonly HashSet<string> _done = new(StringComparer.OrdinalIgnoreCase);

    private ActionRow? _chosen;
    private List<ActionRow> _rows = [];

    public ActionsPage(AnalysisSession session, IDesktop desktop) : base(session)
    {
        _desktop = desktop;
        Program = new RowFilter<ActionRow>("Every program", row => row.Project, List);
        Impact = new RowFilter<ActionRow>("Any impact", row => row.Impact, List);
        Confidence = new RowFilter<ActionRow>("Any confidence", row => row.Confidence, List);
        MarkDone = new Press(ChangeDone, () => Chosen is not null);
        OpenSource = new Press(source =>
        {
            if (source is EvidenceLink { Url: { } address } && WebAddress.OpenIn(_desktop, address) is { } problem) _ = _desktop.TellAsync(problem);
        });
    }

    public Press MarkDone { get; }

    public Press OpenSource { get; }

    public RowFilter<ActionRow> Program { get; }

    public RowFilter<ActionRow> Impact { get; }

    public RowFilter<ActionRow> Confidence { get; }

    public bool CanNarrow => Program.IsUseful || Impact.IsUseful || Confidence.IsUseful;

    public IReadOnlyList<ActionRow> Actions { get; private set; } = [];

    public ActionRow? Chosen
    {
        get => _chosen;
        set
        {
            if (value is null || !Set(ref _chosen, value)) return;
            AllChanged();
            MarkDone.AskAgain();
        }
    }

    public bool HasActions => Actions.Count > 0;

    public bool HasNoActions => !HasActions;

    public string EmptySaid => _rows.Count > 0 ? "No action matches what is chosen above." : Session.Held.Count == 0
        ? "Analyse a program in Analyse, and what to do to it is listed here."
        : "The programs analysed in this session have nothing to put right.";

    /// <summary>How many programs in the history have no findings held, so no actions to list.</summary>
    public string NotHeldSaid => Session.Programs.Count(program => Session.HeldOf(program.File) is null) is var count and > 0
        ? $"{Shown.Counted(count, "program", "programs")} analysed before Axiom was opened {(count == 1 ? "is" : "are")} not in the list: the history keeps no findings. Analyse {(count == 1 ? "it" : "one")} again to have {(count == 1 ? "its" : "their")} actions."
        : "";

    public bool HasNotHeld => NotHeldSaid.Length > 0;

    private static string KeyOf(string file, RecommendedAction action) => $"{file}|{action.Key}";

    /// <summary>
    /// Lists the actions of every program held for this session, by the health each gives back, then by impact, then by how many findings
    /// each fixes, which is the order each program's own actions are in.
    /// </summary>
    public override void Refresh()
    {
        var ordered = Session.Held
            .SelectMany(held => RecommendedActions.Of(held.Findings, held.File).Select(action => (held.File, Action: action)))
            .OrderByDescending(found => found.Action.HealthGain)
            .ThenBy(found => found.Action.Impact)
            .ThenByDescending(found => found.Action.Issues.Count);
        _rows = [.. ordered.Select((found, index) => RowOf(found.Action, found.File, index + 1))];
        foreach (var filter in new[] { Program, Impact, Confidence }) filter.Offer(_rows);
        List();
        base.Refresh();
    }

    /// <summary>Lists the actions every box above the list leaves, and keeps the one chosen before where it is still among them.</summary>
    private void List()
    {
        Actions = [.. _rows.Where(row => Program.Lists(row) && Impact.Lists(row) && Confidence.Lists(row))];
        var chosenBefore = _chosen is null ? null : KeyOf(_chosen.ProjectFile, _chosen.Action);
        _chosen = Actions.FirstOrDefault(row => KeyOf(row.ProjectFile, row.Action) == chosenBefore) ?? Actions.FirstOrDefault();
        MarkDone.AskAgain();
        AllChanged();

        // Said again once the list holds its new rows: a list given new rows forgets which was chosen.
        Changed(nameof(Chosen));
    }

    private ActionRow RowOf(RecommendedAction action, string file, int number)
    {
        IReadOnlyList<FixCandidate> foundOnline = [.. action.Issues.SelectMany(issue => Session.FoundOnlineFor(file, issue) ?? [])];
        return new ActionRow(action, file, number, ActionEvidence.Of(action, foundOnline)) { MarkedDone = _done.Contains(KeyOf(file, action)) };
    }

    private void ChangeDone()
    {
        var key = KeyOf(Chosen!.ProjectFile, Chosen.Action);
        if (!_done.Remove(key)) _done.Add(key);
        Refresh();
    }

    public string MarkDoneText => Chosen is { MarkedDone: true } ? "Marked as done" : "Mark as done";

    public string WhyItMatters => Chosen?.Action.Issues[0].WhyItMatters ?? "";

    public string Explanation => Chosen?.Action.Issues[0] is { } first && first.Explanation != first.WhyItMatters ? first.Explanation : "";

    public string Effort => Chosen?.Action.LinesToChange is { } lines ? $"{Shown.Counted(lines, "line", "lines")} to change" : "Not measured";

    public string EffortNote => Chosen?.Action is not { } action ? "" : action.LinesToChange is null
        ? "None of its findings has a fix written as a change to count. Axiom does not estimate time."
        : $"{(action.ChangesCounted == action.Issues.Count ? "Counted" : $"Counted for {action.ChangesCounted} of its {action.Issues.Count} findings")} " +
          $"from its fixes' changes, in {Shown.Counted(action.Files.Count, "file", "files")}. Axiom does not estimate time.";

    public string ImpactSaid => Chosen?.Impact ?? "";

    public string ImpactNote => "Its most severe finding: an error is high, a warning medium and a suggestion low.";

    public string ConfidenceSaid => Chosen?.Confidence ?? "";

    public string ConfidenceNote => Chosen?.Action is not { } action ? "" : "The least sure Axiom is of any of its findings. " + (action.FixesShownToWork > 0
        ? $"{action.FixesShownToWork} of its fixes {(action.FixesShownToWork == 1 ? "was" : "were")} run in a copy of the program, and the failure stopped."
        : "No run of a copy of the program has shown a fix of it to work.");

    public IReadOnlyList<string> Gives => Chosen is not { } chosen ? []
        : Improvements(chosen.Action, HealthScore.Of(Session.HeldOf(chosen.ProjectFile)?.Findings ?? chosen.Action.Issues, chosen.ProjectFile).Score);

    public IReadOnlyList<EvidenceGroup> Sources => Chosen is not { } chosen ? []
        :
        [
            .. chosen.Evidence.GroupBy(source => source.Kind)
                .Select(kind => new EvidenceGroup(ActionEvidence.Said(kind.Key), kind.Count(), [.. kind.Select(source => new EvidenceLink(source.Name, source.Url))])),
        ];

    public string SearchedSaid => Chosen?.Action.Issues is not { } issues ? ""
        : !issues.Any(issue => issue.Error is not null) ? "None of its findings is an error message to search online for; its sources are Axiom's own rules and the documentation each finding points to."
        : issues.Any(issue => Session.FoundOnlineFor(Chosen.ProjectFile, issue) is not null) ? "Searched online for in this session: the pages found are listed above."
        : "Not searched online yet: open one of its findings in Fix Studio and press Search online to add what GitHub, Stack Overflow and the official documentation say.";

    public IReadOnlyList<AffectedFile> Files => Chosen is { } chosen ? AffectedFiles(chosen.Action) : [];

    public IReadOnlyList<ApproachStep> ToDo => Chosen is { } chosen ? Steps(chosen.Action) : [];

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
}
