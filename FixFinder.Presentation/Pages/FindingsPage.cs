using System.Collections.ObjectModel;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Reporting;

namespace FixFinder.Presentation;

/// <summary>A program the Findings page can show, or every program at once.</summary>
public sealed record ProgramChoice(string? File, string Name, string? Health, string Band);

/// <summary>Which of the findings are listed.</summary>
public enum FindingsShown
{
    All,
    Errors,
    Warnings,
    Suggestions,
    Ignored,
}

/// <summary>One of the filters over the list, with how many findings it lists.</summary>
public sealed class FindingsFilter(FindingsShown shows) : Observable
{
    private int _count;
    private bool _isChosen = shows == FindingsShown.All;

    public FindingsShown Shows { get; } = shows;

    public int Count
    {
        get => _count;
        set
        {
            if (Set(ref _count, value)) Changed(nameof(Text));
        }
    }

    public bool IsChosen { get => _isChosen; set => Set(ref _isChosen, value); }

    public string Text => $"{Shows} ({Count})";
}

/// <summary>Findings: the findings of the program open, or of every program analysed in this session, and the one chosen in full.</summary>
public sealed class FindingsPage : PageModel
{
    private const string NotOffered = "A fix is written into the file only after a whole Standard or Deep analysis of a program opened as a file.";

    /// <summary>How many findings a list may have before there is a box to search it.</summary>
    private const int LongList = 8;

    private readonly IDesktop _desktop;
    private List<FindingRow> _rows = [];
    private FindingRow? _chosen;
    private string? _chosenKey;
    private string _search = "";
    private bool _isEveryProgram;
    private bool _isSpeed;
    private bool _isFilling;
    private FindingsShown _shows = FindingsShown.All;

    public FindingsPage(AnalysisSession session, ProgressModel progress, IDesktop desktop) : base(session)
    {
        _desktop = desktop;
        Progress = progress;
        Show = new Press(filter => ShowOnly(((FindingsFilter)filter!).Shows));
        ShowProblems = new Press(() => IsSpeed = false);
        ShowSpeed = new Press(() => IsSpeed = true);
        Ignore = new Press(() => ChangeIgnored());
        OpenReading = new Press(() => Open(Chosen?.FurtherReadingUrl));
        OpenWeakness = new Press(() => Open(Chosen?.WeaknessUrl));
        ShowInFolder = new Press(ShowChosenInFolder);
        StopAnalysis = progress.StopAnalysis;
        Status = new RowFilter<FindingRow>("Any status", row => row.HasStatus ? row.StatusText : "Found", List);
    }

    /// <summary>Lists only what is new, still there or put right since the analysis before - or found, by a program's first.</summary>
    public RowFilter<FindingRow> Status { get; }

    public ProgressModel Progress { get; }

    public Press Show { get; }

    public Press ShowProblems { get; }

    public Press ShowSpeed { get; }

    public Press Ignore { get; }

    public Press OpenReading { get; }

    public Press OpenWeakness { get; }

    public Press ShowInFolder { get; }

    public Press StopAnalysis { get; }

    /// <summary>The finding chosen is another, for Fix Studio, which shows its fix.</summary>
    public event Action? ChosenChanged;

    public ObservableCollection<FindingRow> Listed { get; } = [];

    public ObservableCollection<ProgramChoice> Programs { get; } = [];

    private ProgramChoice? _program;

    /// <summary>The program whose findings are listed, chosen in the box above them.</summary>
    public ProgramChoice? Program
    {
        get => _program;
        set
        {
            if (!Set(ref _program, value) || _isFilling || value is null) return;
            _isEveryProgram = value.File is null;
            if (value.File is { } file && !Session.Open(file))
            {
                _ = _desktop.TellAsync($"{Session.NameOf(Session.OpenFile)} is being analysed. Another program can be opened when it has finished, or after pressing Stop.");
                _desktop.OnTheWindow(Refresh);
                return;
            }

            Refresh();
        }
    }

    public IReadOnlyList<FindingsFilter> Filters { get; } =
        [new(FindingsShown.All), new(FindingsShown.Errors), new(FindingsShown.Warnings), new(FindingsShown.Suggestions), new(FindingsShown.Ignored)];

    /// <summary>Whether the ways to do less work are listed, none of which is a problem, rather than the problems.</summary>
    public bool IsSpeed
    {
        get => _isSpeed;
        set
        {
            if (Set(ref _isSpeed, value)) List();
        }
    }

    public bool IsProblems => !IsSpeed;

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value ?? "")) List();
        }
    }

    /// <summary>Whether the list is long enough to need searching, or is being searched.</summary>
    public bool CanSearch => _search.Length > 0 || _rows.Count > LongList;

    public string TotalSaid => $"{_rows.Count(row => !row.IsIgnored)} total";

    public string ProblemsText => $"Problems ({_rows.Count(row => !row.IsEfficiency && !row.IsIgnored)})";

    public string SpeedText => $"Speed ({_rows.Count(row => row.IsEfficiency && !row.IsIgnored)})";

    public FindingRow? Chosen
    {
        get => _chosen;
        set
        {
            // The list lets go of its choice while it is filled again, which is not the person choosing nothing.
            if (_isFilling || ReferenceEquals(_chosen, value)) return;
            Choose(value);
        }
    }

    private void Choose(FindingRow? row)
    {
        if (ReferenceEquals(_chosen, row) && row is not null) return;
        _chosen = row;
        if (row is not null) _chosenKey = row.Key;
        Changed(nameof(Chosen));
        Changed(nameof(HasChosen));
        ChosenChanged?.Invoke();
    }

    public bool HasChosen => Chosen is not null;

    public bool IsEmpty => Listed.Count == 0;

    /// <summary>What the page says where no finding is listed: that none was found, none matches, or what to do to have some.</summary>
    public (string Title, string Said) Empty
    {
        get
        {
            if (_rows.Count > 0) return NothingListed();
            if (_isEveryProgram || Session.OpenFile is not { } file)
                return ("No findings to list", "Analyse a program in Analyse and its findings are listed here. Findings are held until Axiom closes, and the history keeps only their counts.");
            if (Session.IsAnalysingTheOpenProgram) return ("Nothing found so far", "The analysis is still running, and each finding is listed here as it is made.");
            if (Session.Problem is { } problem) return problem;
            return Session.OpenReport switch
            {
                null when Session.History.LastTime(file) is null => ("Not analysed yet", "Press Analyse again, in Analyse, and its findings are listed here."),
                null => ("Analyse it again to see its findings",
                    "The history keeps how many errors, warnings and suggestions each analysis found, its health and its size, never the findings themselves."),
                { Kind: AnalysisKind.Quick } => ("No mistakes found in the code",
                    "It was read in Quick mode, and not built or run. Choose Standard in Analyse to build and run it as well."),
                { Kind: AnalysisKind.ReadAgainOnSave } => ("No mistakes found in the code",
                    "It was read again as it was saved, but not built or run. Analyse it again to check what it does when it runs."),
                _ => ("No problems found",
                    "Nothing it was checked for was found. Give it the output it should print, in Analyse, to check what it prints as well. The Program tab says what was looked for and what was not."),
            };
        }
    }

    private (string, string) NothingListed()
    {
        if (Search.Trim().Length > 0) return ("No finding has those words in it", "Clear the search box to list them all.");
        if (IsSpeed) return ("Nothing to speed up was found",
            "Axiom looks for work that grows with the data, as a list searched from the start on every pass of a loop, and found none here. It cannot promise the program is quick.");
        if (Status.IsNarrowing) return ($"None here is marked {Status.Chosen.ToLowerInvariant()}", "Choose Any status to list the others.");
        if (_shows == FindingsShown.Ignored) return ("No finding is ignored", "A finding you ignore is left out of the list and kept here. It still counts in the health and the reports.");
        return _shows == FindingsShown.All
            ? ("No problems found", "Nothing in the code looks like a mistake. The Speed tab lists ways the program could do less work.")
            : ($"No {_shows.ToString().ToLowerInvariant()} here", "Choose All to list every problem.");
    }

    public string EmptyTitle => Empty.Title;

    public string EmptySaid => Empty.Said;

    public string ReportSaid => _isEveryProgram ? "Every program analysed since Axiom was opened" : Session.OpenReport?.Subtitle ?? "";

    public IReadOnlyList<string> SaidOfTheFix => Session.SaidOfTheFix;

    /// <summary>What the rows were made from, when they are one program's: they are made again only when it is another.</summary>
    private (string? File, IReadOnlyList<Finding>? Findings, HeldAnalysis? Held) _rowsFrom;

    public override void Refresh()
    {
        var from = _isEveryProgram ? default : (Session.OpenFile, Session.Findings, Session.OpenReport);
        if (_isEveryProgram || from != _rowsFrom) _rows = _isEveryProgram ? RowsOfEveryProgram() : RowsOfTheOpenProgram();
        _rowsFrom = from;
        FillPrograms();
        List();
        AllChanged();
    }

    private void FillPrograms()
    {
        List<ProgramChoice> choices = [new ProgramChoice(null, "Every program", null, "None"), .. Session.Programs.Select(program => ChoiceOf(program.File, program.Last.Health))];
        if (Session.OpenFile is { } open && !choices.Any(choice => AnalysisSession.SameFile(choice.File, open))) choices.Add(ChoiceOf(open, null));

        _isFilling = true;
        FillWith(Programs, choices);
        _program = _isEveryProgram || Session.OpenFile is null ? Programs[0] : Programs.First(choice => AnalysisSession.SameFile(choice.File, Session.OpenFile));
        _isFilling = false;
        Changed(nameof(Program));
    }

    /// <summary>Puts other items in a list on screen, and leaves it be when they are the ones it has.</summary>
    private static void FillWith<T>(ObservableCollection<T> list, IReadOnlyList<T> items)
    {
        if (list.SequenceEqual(items)) return;
        list.Clear();
        foreach (var item in items) list.Add(item);
    }

    private ProgramChoice ChoiceOf(string file, int? health) =>
        new(file, Session.NameOf(file), health is { } score ? $"Health {score}/100" : null, Shown.BandOf(health));

    private List<FindingRow> RowsOfTheOpenProgram() => Session.OpenFile is { } file ? RowsOf(file, Session.Findings, Session.OpenReport) : [];

    private List<FindingRow> RowsOfEveryProgram() =>
    [
        .. Session.Held.SelectMany(held => RowsOf(held.File, held.Findings, held)
            .Concat((held.Comparison?.Fixed ?? []).Select(finding => new FindingRow(finding) { Program = held.File, WasFixed = true }))),
    ];

    private List<FindingRow> RowsOf(string file, IReadOnlyList<Finding> findings, HeldAnalysis? held)
    {
        // What the person opened stays open when the findings come back with more in them.
        var opened = _rows.Where(row => row.IsExpanded).Select(row => row.Key).ToHashSet();
        var corrected = _rows.Where(row => row.CorrectionShown).Select(row => row.Key).ToHashSet();
        var listedBefore = _rows.Select(row => row.Key).ToHashSet();

        var links = FindingLinks.Of(findings);
        var evidence = EvidenceRegister.Of(findings, [], []);
        var fingerprints = CheckRecord.FingerprintsOf(findings);
        var fixesOffered = held is { OneClickFixesOffered: true } && ReferenceEquals(findings, held.Findings);

        return
        [
            .. findings.Select((finding, index) =>
            {
                var row = new FindingRow(finding)
                {
                    Program = file,
                    FollowsFrom = links.FollowsFrom(finding),
                    LeadsTo = links.LeadsTo(finding),
                    Status = held?.Comparison?.StatusOf(finding),
                    Streak = held?.Comparison?.StreakOf(finding),
                    CanApplyFix = fixesOffered && OneClickFix.WhyNot(finding) is null,
                    WhyNotApplied = fixesOffered ? OneClickFix.WhyNot(finding) ?? "" : NotOffered,
                    CanApplyEverywhere = fixesOffered && OneClickFix.WhyNotEverywhere(finding) is null,
                    RestsOnText = FindingText.RestsOn(evidence, finding),
                    IsIgnored = Session.Ignored.Has(file, fingerprints[index]),
                };
                row.IsExpanded = opened.Contains(row.Key);
                row.CorrectionShown = listedBefore.Contains(row.Key) ? corrected.Contains(row.Key) : Session.Preferences.Mode == WorkingMode.Fix;
                return row;
            }),
        ];
    }

    private void ShowOnly(FindingsShown shows)
    {
        _shows = shows;
        List();
    }

    private bool IsListed(FindingRow row)
    {
        if (row.IsIgnored != (_shows == FindingsShown.Ignored)) return false;
        return _shows == FindingsShown.Ignored || (row.IsEfficiency == IsSpeed && (IsSpeed || IsOf(row, _shows)));
    }

    private static bool IsOf(FindingRow row, FindingsShown shows) => shows switch
    {
        FindingsShown.Errors => row.IsError,
        FindingsShown.Warnings => row.IsWarning,
        FindingsShown.Suggestions => row.IsSuggestion,
        _ => true,
    };

    /// <summary>Lists the findings the tab, the filter and the words typed leave, and keeps the one chosen before where it is still among them.</summary>
    private void List()
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool HasTheWords(FindingRow row)
        {
            if (words.Length == 0) return true;
            var searched = $"{row.Title} {row.LocationText} {row.KindText} {row.SeverityText} {row.Explanation} {row.Finding.RuleId} {row.StatusText}";
            return words.All(word => searched.Contains(word, StringComparison.OrdinalIgnoreCase));
        }

        Status.Offer(_rows);
        _isFilling = true;
        FillWith(Listed, [.. _rows.Where(row => IsListed(row) && Status.Lists(row) && HasTheWords(row))]);
        _isFilling = false;

        var problems = _rows.Where(row => !row.IsEfficiency && !row.IsIgnored).ToList();
        foreach (var filter in Filters)
        {
            filter.Count = filter.Shows == FindingsShown.Ignored ? _rows.Count(row => row.IsIgnored) : problems.Count(row => IsOf(row, filter.Shows));
            filter.IsChosen = filter.Shows == _shows;
        }

        Choose(Listed.FirstOrDefault(row => row.Key == _chosenKey) ?? Listed.FirstOrDefault());
        AllChanged();
    }

    /// <summary>Opens the program a finding is in, with the finding chosen - or the program alone, for one put right since.</summary>
    public void OpenFinding(string file, Finding finding)
    {
        if (!Session.Open(file)) return;
        _isEveryProgram = false;
        _search = "";
        Status.ListEverything();
        _isSpeed = finding.Kind == FindingKind.Performance;
        _shows = FindingsShown.All;
        Refresh();
        if (_rows.FirstOrDefault(row => row.Finding.Id == finding.Id) is not { } row) return;
        if (row.IsIgnored) ShowOnly(FindingsShown.Ignored);
        if (Listed.Contains(row)) Choose(row);
    }

    /// <summary>Lists the program open's findings, rather than every program's.</summary>
    public void ShowOpenProgram()
    {
        _isEveryProgram = false;
        Refresh();
    }

    private void ChangeIgnored()
    {
        if (Chosen is not { WasFixed: false } row || !Session.Open(row.Program)) return;
        _rowsFrom = default;
        Session.Ignore(row.Finding, !row.IsIgnored);
    }

    public bool CanIgnore => Chosen is { WasFixed: false };

    private void Open(string? address)
    {
        if (address is { Length: > 0 } && WebAddress.OpenIn(_desktop, address) is { } problem) _ = _desktop.TellAsync(problem);
    }

    private void ShowChosenInFolder()
    {
        // A notebook's code is analysed as a script Axiom writes, but the file the person has is the notebook.
        if (Chosen is not { } row || (row.Finding.InNotebook?.Notebook ?? row.Finding.File) is not { } file || !File.Exists(file)) return;
        if (_desktop.ShowInFolder(file) is { } problem) _ = _desktop.TellAsync(problem);
    }
}
