using System.Globalization;
using FixFinder.Core.Engine;

namespace FixFinder.Presentation;

/// <summary>History's first view: every program analysed, each by its last analysis.</summary>
public sealed class ProgramsPage(AnalysisSession session) : PageModel(session)
{
    /// <summary>One program's progress, and its last two analyses side by side.</summary>
    public ComparePage LastTwo { get; } = new(session);

    public IReadOnlyList<ProjectRow> Programs { get; private set; } = [];

    public bool HasNone => Programs.Count == 0;

    public string KeptSaid => Session.Preferences.KeepHistory
        ? $"From the last {CheckHistory.MostKept} analyses. The history keeps counts only, never code."
        : "Saving the history is turned off in Settings, so these are the programs analysed since Axiom was opened, and they are forgotten when it closes.";

    public override void Refresh()
    {
        Programs = [.. Session.Programs.Select((program, index) => new ProjectRow(program, index + 1))];
        LastTwo.Refresh();
        base.Refresh();
    }
}

/// <summary>Every analysis kept, and the report of the program open saved or copied.</summary>
public sealed class ReportsPage : PageModel
{
    private readonly IDesktop _desktop;
    private string _copied = "";

    public ReportsPage(AnalysisSession session, IDesktop desktop) : base(session)
    {
        _desktop = desktop;
        Save = new Press(format => _ = Session.SaveReportAsync((ReportFormat)format!), () => HasReport);
        Copy = new Press(() => _ = CopyAsync(), () => HasReport);
        SaveHistory = new Press(() => _ = Session.SaveHistoryAsync(), () => Reports.Count > 0);
    }

    public Press Save { get; }

    public Press Copy { get; }

    public Press SaveHistory { get; }

    public IReadOnlyList<ReportRow> Reports { get; private set; } = [];

    public bool HasNone => Reports.Count == 0;

    private bool HasReport => Session.OpenReport is not null;

    public string ReportSaid => Session.OpenReport is { } held
        ? $"The report of {Session.NameOf(held.File)}, analysed {held.AnalysedAt.ToLocalTime():d MMMM, HH:mm}."
        : "No report is open. Analyse a program, or open one analysed since Axiom was opened, to save its report.";

    public string CopyText => _copied.Length > 0 ? _copied : "Copy as text";

    public string KeptSaid => Session.Preferences.KeepHistory
        ? $"The last {CheckHistory.MostKept} analyses are kept: their counts and a fingerprint of each finding, never code or findings."
        : "Analyses are not being saved (Settings, Save analysis history), so those of this session are listed only until Axiom closes.";

    public override void Refresh()
    {
        var latest = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Reports =
        [
            .. Session.History.All.OrderByDescending(check => check.When)
                .Select(check => new ReportRow(check, ReferenceEquals(Session.HeldOf(check.File)?.Record, check), latest.Add(check.File))),
        ];
        foreach (var press in new[] { Save, Copy, SaveHistory }) press.AskAgain();
        base.Refresh();
    }

    private async Task CopyAsync()
    {
        if (!await _desktop.CopyAsync(Session.ReportAsText)) return;
        _copied = "Copied";
        Changed(nameof(CopyText));
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        _copied = "";
        Changed(nameof(CopyText));
    }
}

/// <summary>A program with its analyses kept, to choose between.</summary>
public sealed record ProgramToCompare(string File, string Name, IReadOnlyList<ReportRow> Analyses);

/// <summary>An analysis as a point of the progress chart: its health and how many issues it found.</summary>
public sealed record ProgressPoint(string When, int? Health, int Issues, string Spoken);

/// <summary>A program's progress over its last analyses, and two of them set side by side by the fingerprints each kept of its findings.</summary>
public sealed class ComparePage(AnalysisSession session) : PageModel(session)
{
    /// <summary>The most analyses the progress shows.</summary>
    private const int MostShown = 5;

    private ProgramToCompare? _program;
    private ReportRow? _earlier;
    private ReportRow? _later;
    private RecordComparison? _comparison;
    private bool _isFilling;

    public IReadOnlyList<ProgramToCompare> Programs { get; private set; } = [];

    public bool HasNone => Programs.Count == 0;

    public bool HasSome => !HasNone;

    public ProgramToCompare? Program
    {
        get => _program;
        set
        {
            if (_isFilling || value is null || !Set(ref _program, value)) return;
            ChooseTheLastTwo();
        }
    }

    public IReadOnlyList<ReportRow> Analyses => _program?.Analyses ?? [];

    public ReportRow? Earlier
    {
        get => _earlier;
        set
        {
            if (!_isFilling && value is not null && Set(ref _earlier, value)) Compare();
        }
    }

    public ReportRow? Later
    {
        get => _later;
        set
        {
            if (!_isFilling && value is not null && Set(ref _later, value)) Compare();
        }
    }

    public string FixedSaid => _comparison?.Fixed.ToString(CultureInfo.CurrentCulture) ?? "";

    public string NewSaid => _comparison?.New.ToString(CultureInfo.CurrentCulture) ?? "";

    public string StillThereSaid => _comparison?.StillThere.ToString(CultureInfo.CurrentCulture) ?? "";

    public bool HasComparison => _comparison is not null;

    public string ComparedSaid { get; private set; } = "";

    /// <summary>The last analyses of the program, the earliest first.</summary>
    public IReadOnlyList<ProgressPoint> Progress =>
    [
        .. Analyses.Take(MostShown).Reverse().Select(row => new ProgressPoint(row.Check.When.ToLocalTime().ToString("d MMM, HH:mm"), row.Check.Health, IssuesOf(row.Check),
            $"{row.WhenExactly}: health {(row.Check.Health is { } health ? $"{health} out of 100" : "not kept")}, {Shown.Counted(IssuesOf(row.Check), "issue", "issues")}")),
    ];

    public string ProgressSaid
    {
        get
        {
            if (Progress is not [var first, .., var last]) return "";
            var issues = first.Issues == last.Issues ? $"Issues unchanged at {last.Issues}" : $"Issues went from {first.Issues} to {last.Issues}";
            var health = first.Health is not { } before || last.Health is not { } now ? "" : before == now ? $", health unchanged at {now}" : $", health from {before} to {now}";
            return $"{issues}{health}, over the last {Progress.Count} analyses.";
        }
    }

    private static int IssuesOf(CheckRecord check) => check.Errors + check.Warnings + check.Suggestions;

    public override void Refresh()
    {
        var chosenBefore = _program?.File;
        _isFilling = true;
        Programs =
        [
            .. Session.History.All.GroupBy(check => check.File, StringComparer.OrdinalIgnoreCase)
                .Where(analyses => analyses.Count() >= 2)
                .Select(analyses => new ProgramToCompare(analyses.Key, Session.NameOf(analyses.Key),
                    [.. analyses.OrderByDescending(check => check.When).Select((check, index) => new ReportRow(check, false, index == 0))]))
                .OrderByDescending(program => program.Analyses[0].Check.When),
        ];
        _program = Programs.FirstOrDefault(program => AnalysisSession.SameFile(program.File, chosenBefore))
                   ?? Programs.FirstOrDefault(program => AnalysisSession.SameFile(program.File, Session.OpenFile)) ?? Programs.FirstOrDefault();
        ChooseTheLastTwo();
    }

    private void ChooseTheLastTwo()
    {
        // The lists are filled before one of each is chosen, as a list filled again lets go of its choice.
        _isFilling = true;
        (_earlier, _later) = (null, null);
        AllChanged();
        (_earlier, _later) = Analyses is [var last, var before, ..] ? (before, last) : (null, null);
        _isFilling = false;
        Compare();
    }

    private void Compare()
    {
        (_comparison, ComparedSaid) = Compared();
        AllChanged();
    }

    private (RecordComparison?, string) Compared()
    {
        if (Earlier is not { } first || Later is not { } second) return (null, "");
        if (ReferenceEquals(first, second)) return (null, "Choose two different analyses.");

        var (earlier, later) = first.Check.When <= second.Check.When ? (first.Check, second.Check) : (second.Check, first.Check);
        if (RecordComparison.Of(earlier, later) is not { } comparison)
            return (null, "One of the two was analysed before Axiom kept a fingerprint of each finding, so their findings cannot be set side by side.");

        var said = $"From {earlier.When.ToLocalTime():d MMM, HH:mm} to {later.When.ToLocalTime():d MMM, HH:mm}: {IssuesOf(earlier)} issues before, {IssuesOf(later)} after" +
                   (earlier.Health is { } healthBefore && later.Health is { } healthAfter ? $"; health {healthBefore} before, {healthAfter} after." : ".");
        if (comparison.NotLookedFor > 0)
            said += $" {Shown.Counted(comparison.NotLookedFor, "finding", "findings")} only a run finds {(comparison.NotLookedFor == 1 ? "was" : "were")} not looked for, as the later analysis did not run the program.";
        return (comparison, said);
    }
}
