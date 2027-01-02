using System.Collections.ObjectModel;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Reporting;

namespace FixFinder.Presentation;

/// <summary>The key held with another for a shortcut, as this system calls it.</summary>
public static class CommandKey
{
    public static string Name { get; } = OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl";
}

/// <summary>A destination as an item of the rail, marked while one of its views is on screen.</summary>
public sealed class RailItem(AppDestination destination) : Observable
{
    private bool _isShown;

    public AppDestination Destination { get; } = destination;

    public string Name => Destination.NameOf();

    /// <summary>"Findings (Ctrl+3)".</summary>
    public string Tip => $"{Name} ({CommandKey.Name}+{(int)Destination + 1})";

    public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }
}

/// <summary>One of a destination's views as its tab, marked while it is the one on screen.</summary>
public sealed class PlaceTab(AppPlace place) : Observable
{
    private bool _isShown;

    public AppPlace Place { get; } = place;

    public string Name => Place.NameOf();

    public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }
}

/// <summary>A match for what was typed in the search box, and how to open it.</summary>
public sealed record SearchMatch(string Kind, string Title, string Detail, Action Open);

/// <summary>
/// The window around the pages: the rail of six destinations and the views inside them, what Axiom is doing, the search, and the pages
/// themselves. The place on screen is kept here once, and the rail, the tabs and the page are all drawn from it, so they can never differ.
/// </summary>
public sealed class Shell : Observable, IDisposable
{
    /// <summary>The most matches the search lists.</summary>
    private const int MostMatches = 30;

    private readonly IDesktop _desktop;
    private AppPlace _place = AppPlace.Dashboard;
    private string _search = "";
    private bool _wasBusy;

    public Shell(IDesktop desktop)
    {
        _desktop = desktop;
        Session = new AnalysisSession(desktop);
        Progress = new ProgressModel(Session);
        Dashboard = new DashboardPage(Session, Progress);
        Analyse = new AnalysePage(Session, Progress, desktop);
        Findings = new FindingsPage(Session, Progress, desktop);
        Program = new ProgramPage(Session, desktop);
        FixStudio = new FixStudioPage(Session, Findings, desktop);
        Actions = new ActionsPage(Session, desktop);
        Programs = new ProgramsPage(Session);
        Reports = new ReportsPage(Session, desktop);
        Compare = new ComparePage(Session);
        Benchmarks = new BenchmarksPage(Session, desktop);
        Settings = new SettingsPage(Session, desktop);
        Help = new HelpPage(Session);

        GoTo = new Press(destination => Show(((AppDestination)destination!).FirstPlaceOf()));
        ShowPlace = new Press(place => Show((AppPlace)place!));
        OpenMatch = new Press(match => Open((SearchMatch)match!));
        OpenProgram = new Press(file => OpenProgramFile((string)file!));
        OpenLatest = new Press(OpenTheLatest);
        OpenInFixStudio = new Press(() => Show(AppPlace.Fix));
        ShowCode = new Press(file => ShowTheCode((AffectedFile)file!));
        ShowFixes = new Press(() => Show(AppPlace.Actions));

        Session.DoingChanged += FollowDoing;
        Session.ReportChanged += RefreshShown;
        Session.AnalysisReported += () =>
        {
            Findings.ShowOpenProgram();
            if (_place == AppPlace.Analyse) Show(AppPlace.Findings);
        };
        Settings.Saved += RefreshShown;
        Mark();
        Progress.Read();
        PageOf(_place).Refresh();
    }

    public AnalysisSession Session { get; }

    public ProgressModel Progress { get; }

    public DashboardPage Dashboard { get; }

    public AnalysePage Analyse { get; }

    public FindingsPage Findings { get; }

    public ProgramPage Program { get; }

    public FixStudioPage FixStudio { get; }

    public ActionsPage Actions { get; }

    public ProgramsPage Programs { get; }

    public ReportsPage Reports { get; }

    public ComparePage Compare { get; }

    public BenchmarksPage Benchmarks { get; }

    public SettingsPage Settings { get; }

    public HelpPage Help { get; }

    public Press GoTo { get; }

    public Press ShowPlace { get; }

    public Press OpenMatch { get; }

    /// <summary>Opens a program from a list, in Findings.</summary>
    public Press OpenProgram { get; }

    /// <summary>The Dashboard's link under the analysis now or last: to its progress, or its findings.</summary>
    public Press OpenLatest { get; }

    public Press OpenInFixStudio { get; }

    public Press ShowCode { get; }

    public Press ShowFixes { get; }

    /// <summary>The five destinations at the top of the rail; Settings is apart, at its foot.</summary>
    public IReadOnlyList<RailItem> Rail { get; } = [.. Enum.GetValues<AppDestination>().Where(destination => destination != AppDestination.Settings).Select(destination => new RailItem(destination))];

    public RailItem SettingsItem { get; } = new(AppDestination.Settings);

    /// <summary>The views of the destination on screen; none for a destination with only one.</summary>
    public ObservableCollection<PlaceTab> Tabs { get; } = [];

    public bool HasTabs => Tabs.Count > 1;

    public string SearchHint => $"Search ({CommandKey.Name}+K)";

    /// <summary>The view on screen.</summary>
    public AppPlace Place => _place;

    public AppDestination Destination => _place.DestinationOf();

    public string Title => Destination.NameOf();

    public string Subtitle => _place switch
    {
        AppPlace.Dashboard => "Where your programs stand, and what this computer has free",
        AppPlace.Analyse => "Check a program for mistakes, crashes and slow code",
        AppPlace.Findings => "What was found, why, and what to do about it",
        AppPlace.Program => "The program open: its measures, what the analysis said of it, what it printed and its code",
        AppPlace.Fix => "The change to make, and how it was checked",
        AppPlace.Actions or AppPlace.Action => "What to do first. Each action fixes every finding one rule made",
        AppPlace.Programs => "Every program analysed, and how the last ones went",
        AppPlace.Reports => "Every analysis kept, and the report of the program open",
        AppPlace.Compare => "Any two analyses of one program, side by side",
        AppPlace.Benchmarks => "How accurately Axiom finds mistakes that are known, measured on this computer",
        AppPlace.Preferences => "How an analysis goes, what it may use, and what is kept",
        _ => "How to use Axiom",
    };

    /// <summary>The page on screen, which its view is found by.</summary>
    public PageModel Page => PageOf(_place);

    private PageModel PageOf(AppPlace place) => place switch
    {
        AppPlace.Dashboard => Dashboard,
        AppPlace.Analyse => Analyse,
        AppPlace.Findings => Findings,
        AppPlace.Program => Program,
        AppPlace.Fix => FixStudio,
        AppPlace.Actions or AppPlace.Action => Actions,
        AppPlace.Programs => Programs,
        AppPlace.Reports => Reports,
        AppPlace.Compare => Compare,
        AppPlace.Benchmarks => Benchmarks,
        AppPlace.Preferences => Settings,
        _ => Help,
    };

    /// <summary>Shows a view, filled with what is known now, and marks it in the rail and among its destination's tabs.</summary>
    public void Show(AppPlace place)
    {
        _place = place;
        Search = "";
        if (place == AppPlace.Fix) Findings.Refresh();
        PageOf(place).Refresh();
        Mark();
        AllChanged();
    }

    private void Mark()
    {
        foreach (var item in Rail.Append(SettingsItem)) item.IsShown = item.Destination == Destination;

        var places = Enum.GetValues<AppPlace>().Where(place => place != AppPlace.Action && place.DestinationOf() == Destination).ToList();
        if (!places.SequenceEqual(Tabs.Select(tab => tab.Place)))
        {
            Tabs.Clear();
            foreach (var place in places) Tabs.Add(new PlaceTab(place));
        }

        foreach (var tab in Tabs) tab.IsShown = tab.Place == (_place == AppPlace.Action ? AppPlace.Actions : _place);
    }

    /// <summary>Something else is being done, or nothing is: the page on screen follows it, and is read again in full as it starts and ends.</summary>
    private void FollowDoing()
    {
        Dashboard.FollowProgress();
        if (_wasBusy == Session.IsBusy) return;
        _wasBusy = Session.IsBusy;
        RefreshShown();
    }

    private void RefreshShown()
    {
        // Fix Studio shows the finding chosen in Findings, so the findings are read again before it.
        if (_place == AppPlace.Fix) Findings.Refresh();
        Page.Refresh();
    }

    /// <summary>What the clock does, once a second: the analysis's time, speed and what Axiom uses are read again.</summary>
    public void Tick()
    {
        Progress.Read();
        if (Progress.IsAnalysing) Dashboard.FollowProgress();
    }

    public void OpenProgramFile(string file)
    {
        if (!Session.Open(file))
        {
            _ = _desktop.TellAsync($"{Session.NameOf(Session.OpenFile)} is being analysed. Another program can be opened when it has finished, or after pressing Stop.");
            return;
        }

        Findings.ShowOpenProgram();
        Show(AppPlace.Findings);
    }

    private void OpenTheLatest()
    {
        if (Dashboard is { CheckLinkOpensFindings: true, LatestFile: { } file }) OpenProgramFile(file);
        else Show(AppPlace.Analyse);
    }

    private void OpenFinding(string file, Finding finding)
    {
        Findings.OpenFinding(file, finding);
        Show(AppPlace.Findings);
    }

    private void ShowTheCode(AffectedFile file)
    {
        if (Actions.Chosen is { } action && !Session.Open(action.ProjectFile)) return;
        Show(AppPlace.Program);
        Program.ShowCode(file.Path, file.FirstLine);
    }

    /// <summary>What is typed in the search box.</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (!Set(ref _search, value ?? "")) return;
            Matches = Search.Trim() is { Length: > 0 } typed ? [.. MatchesFor(typed).Take(MostMatches)] : [];
            Changed(nameof(Matches));
            Changed(nameof(IsSearching));
            Changed(nameof(HasNoMatch));
        }
    }

    public bool IsSearching => Search.Trim().Length > 0;

    public IReadOnlyList<SearchMatch> Matches { get; private set; } = [];

    public bool HasNoMatch => IsSearching && Matches.Count == 0;

    /// <summary>Everything whose name has every word typed in it: views first, then programs, files, actions and findings.</summary>
    private IEnumerable<SearchMatch> MatchesFor(string typed)
    {
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Has(string text) => words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

        foreach (var place in Enum.GetValues<AppPlace>().Where(place => place != AppPlace.Action && Has(place.NameOf())))
            yield return new SearchMatch("Page", place.NameOf(), $"In {place.DestinationOf().NameOf()}", () => Show(place));

        foreach (var program in Session.Programs.Where(program => Has(program.File)))
            yield return new SearchMatch("Program", Session.NameOf(program.File), program.Folder, () => OpenProgramFile(program.File));

        foreach (var file in Program.Files.Where(file => Has(Path.GetFileName(file))))
            yield return new SearchMatch("File", Path.GetFileName(file), file, () =>
            {
                Show(AppPlace.Program);
                Program.ShowCode(file, 0);
            });

        foreach (var (held, action) in Session.Held.SelectMany(held => RecommendedActions.Of(held.Findings, held.File).Select(action => (held, action))).Where(found => Has(found.action.Title)))
            yield return new SearchMatch("Action", action.Title, Session.NameOf(held.File), () =>
            {
                Show(AppPlace.Actions);
                Actions.Chosen = Actions.Actions.FirstOrDefault(row => AnalysisSession.SameFile(row.ProjectFile, held.File) && row.Action.Key == action.Key);
            });

        foreach (var (held, finding) in Session.Held.SelectMany(held => held.Findings.Select(finding => (held, finding))).Where(found => Has(found.finding.Title)))
            yield return new SearchMatch("Finding", finding.Title, FindingText.Location(finding), () => OpenFinding(held.File, finding));
    }

    public void Open(SearchMatch match)
    {
        Search = "";
        match.Open();
    }

    /// <summary>Ctrl+O: a file to analyse is chosen in Analyse.</summary>
    public void OpenAFile()
    {
        if (Session.IsBusy) return;
        Show(AppPlace.Analyse);
        _ = Analyse.ChooseFileAsync();
    }

    /// <summary>Ctrl+R: the program open is analysed again.</summary>
    public void AnalyseAgain()
    {
        if (Session.IsBusy || Session.OpenFile is null) return;
        Show(AppPlace.Analyse);
        Analyse.AnalyseAgain.Execute(null);
    }

    /// <summary>Ctrl+E: the report of the program open is saved as a web page.</summary>
    public void SaveReport() => _ = Session.SaveReportAsync(ReportFormat.WebPage);

    public void Dispose() => Session.Dispose();
}
