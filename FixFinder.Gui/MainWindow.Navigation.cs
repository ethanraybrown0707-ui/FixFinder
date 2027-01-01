using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Gui.Pages;

namespace FixFinder.Gui;

/// <summary>A match for what was typed in the search box - a page, a program, a file of the program open, an action or an issue - and how to open it.</summary>
public sealed record SearchResult(string Kind, string Icon, string Title, string Detail, Action Open);

/// <summary>The rail of six destinations and the views inside them, the keyboard shortcuts, and the search box.</summary>
public partial class MainWindow
{
    /// <summary>The most matches the search box lists.</summary>
    private const int MostSearchResults = 30;

    /// <summary>The view on screen.</summary>
    private AppPlace _placeShown = AppPlace.Dashboard;

    /// <summary>Set while the rail or a destination's tabs are marked from code, so marking them is not taken for somebody choosing.</summary>
    private bool _markingNavigation;

    /// <summary>Set while the program box in Findings is filled or chosen from code, so that is not taken for somebody choosing a program.</summary>
    private bool _fillingProgramBox;

    /// <summary>Whether Findings shows every program's findings at once rather than the program open's.</summary>
    private bool _showingEveryProgram;

    /// <summary>Hooks each view's requests to what the window does, and opens on the Dashboard.</summary>
    private void WireUpPages()
    {
        ProjectsPageView.OpenRequested += project => OpenProject(project.File, AppPlace.Findings);
        ActionsPageView.ViewRequested += OpenAction;
        ActionPageView.BackRequested += () => ShowPlace(AppPlace.Actions);
        ActionPageView.OpenProjectRequested += row => OpenProject(row.ProjectFile, AppPlace.Findings);
        ActionPageView.OpenFileRequested += (row, path, line) =>
        {
            OpenProject(row.ProjectFile, AppPlace.Program);
            ShowCode(path, line);
        };
        ActionPageView.MarkedDoneChanged += MarkActionDone;
        ActionPageView.OpenAddressRequested += Open;
        IssuesPageView.OpenRequested += row => OpenIssue(row.ProjectFile, row.Finding);
        ReportsPageView.OpenRequested += row => OpenProject(row.Check.File, AppPlace.Findings);
        ReportsPageView.ExportRequested += ExportReport;
        ReportsPageView.CopyRequested += CopyReport;
        ReportsPageView.ExportHistoryRequested += ExportHistory;
        HelpPageView.NavigateRequested += ShowPlace;

        ShowDepthChoices();
        ShowPlace(AppPlace.Dashboard);
    }

    /// <summary>
    /// Shows one view: its destination, with the others hidden, the view's own part of it, its tab and its item in the rail
    /// marked - and fills it with what is known now.
    /// </summary>
    private void ShowPlace(AppPlace place)
    {
        _placeShown = place;
        _shownByMarking = null;
        SearchPopup.IsOpen = false;
        var destination = place.DestinationOf();

        (UIElement Element, AppDestination ShownOn)[] destinations =
        [
            (DashboardPage, AppDestination.Dashboard), (AnalysePage, AppDestination.Analyse), (FindingsPage, AppDestination.Findings),
            (FixStudioPage, AppDestination.FixStudio), (HistoryPage, AppDestination.History), (SettingsDestination, AppDestination.Settings),
        ];
        foreach (var (element, shownOn) in destinations) element.Visibility = shownOn == destination ? Visibility.Visible : Visibility.Collapsed;

        // Each destination's own views: the one chosen shown, the rest hidden, and its tab marked.
        (UIElement Part, RadioButton Tab, AppPlace ShownAt)[] parts =
        [
            (FindingsListPart, FindingsViewTab, AppPlace.Findings), (ProgramPart, ProgramViewTab, AppPlace.Program),
            (FixPart, FixViewTab, AppPlace.Fix), (ActionsPart, ActionsViewTab, AppPlace.Actions),
            (ProjectsPageView, ProgramsViewTab, AppPlace.Programs), (ReportsPageView, ReportsViewTab, AppPlace.Reports), (BenchmarksPageView, BenchmarksViewTab, AppPlace.Benchmarks),
            (SettingsPageView, PreferencesViewTab, AppPlace.Preferences), (HelpPageView, HelpViewTab, AppPlace.Help),
        ];
        var shownPlace = place == AppPlace.Action ? AppPlace.Actions : place;
        var railItem = destination switch
        {
            AppDestination.Analyse => AnalyseNav,
            AppDestination.Findings => FindingsNav,
            AppDestination.FixStudio => FixStudioNav,
            AppDestination.History => HistoryNav,
            AppDestination.Settings => SettingsNav,
            _ => DashboardNav,
        };

        // Let go of whatever happens in between: left set, it would have every item of the rail do nothing from then on.
        _markingNavigation = true;
        try
        {
            foreach (var (part, tab, shownAt) in parts)
            {
                if (shownAt.DestinationOf() != destination) continue;
                var shown = shownAt == shownPlace;
                part.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                if (shown) tab.IsChecked = true;
            }

            railItem.IsChecked = true;
        }
        finally
        {
            _markingNavigation = false;
        }

        switch (place)
        {
            case AppPlace.Dashboard:
                RefreshDashboard();
                break;
            case AppPlace.Findings:
                FillProgramBox();
                ShowEveryProgramOrOne();
                break;
            case AppPlace.Program:
                FillProgramBox();
                break;
            case AppPlace.Fix:
                ShowFixOfChosenFinding();
                break;
            case AppPlace.Actions:
                ActionPageView.Visibility = Visibility.Collapsed;
                ActionsPageView.Visibility = Visibility.Visible;
                ActionsPageView.Show(ActionRowsOfThisSession(), ProgramsNotHeld());
                break;
            case AppPlace.Action:
                ActionsPageView.Visibility = Visibility.Collapsed;
                ActionPageView.Visibility = Visibility.Visible;
                break;
            case AppPlace.Programs:
                ProjectsPageView.Show(Projects(), _preferences.KeepHistory);
                break;
            case AppPlace.Reports:
                ReportsPageView.Show(ReportRows(), ReportOpenSaid(), _preferences.KeepHistory);
                break;
            case AppPlace.Benchmarks:
                BenchmarksPageView.Show(_http, _preferences.LargeFiles);
                break;
            case AppPlace.Preferences:
                SettingsPageView.Show(_preferences, _http);
                break;
        }
    }

    /// <summary>The item of the rail whose marking showed the page on screen, so the click that marked it does not show it twice.</summary>
    private object? _shownByMarking;

    /// <summary>
    /// An item of the rail marked, however it was: by a click, by a key, or by a screen reader, which marks it and clicks
    /// nothing. Its destination is shown, so the item marked is always the page on screen.
    /// </summary>
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_markingNavigation || !IsInitialized) return;
        ShowDestinationOf(sender);
        _shownByMarking = sender;
    }

    /// <summary>A click on an item of the rail: on the one already marked, which marks nothing anew, it goes back to its first view.</summary>
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(_shownByMarking, sender)) ShowDestinationOf(sender);
    }

    private void ShowDestinationOf(object railItem)
    {
        if (railItem is RadioButton { Tag: string destinationName } && Enum.TryParse<AppDestination>(destinationName, out var destination))
            ShowPlace(destination.FirstPlaceOf());
    }

    /// <summary>One of a destination's own tabs chosen - not the first of each, marked as the window is built.</summary>
    private void SubView_Checked(object sender, RoutedEventArgs e)
    {
        if (_markingNavigation || !IsInitialized) return;
        (RadioButton Tab, AppPlace Place)[] tabs =
        [
            (FindingsViewTab, AppPlace.Findings), (ProgramViewTab, AppPlace.Program), (FixViewTab, AppPlace.Fix), (ActionsViewTab, AppPlace.Actions),
            (ProgramsViewTab, AppPlace.Programs), (ReportsViewTab, AppPlace.Reports), (BenchmarksViewTab, AppPlace.Benchmarks),
            (PreferencesViewTab, AppPlace.Preferences), (HelpViewTab, AppPlace.Help),
        ];
        foreach (var (tab, place) in tabs)
            if (ReferenceEquals(sender, tab)) ShowPlace(place);
    }

    /// <summary>What Axiom is doing, in the top bar: opens Analyse, where its progress is.</summary>
    private void AnalysisStatus_Click(object sender, RoutedEventArgs e) => ShowPlace(AppPlace.Analyse);

    /// <summary>
    /// The program box in Findings: every program at once first, then every program analysed, the most recent first - with
    /// the program open chosen, or every program when that is what is shown.
    /// </summary>
    private void FillProgramBox()
    {
        _fillingProgramBox = true;
        var projects = Projects();
        FindingsProgramBox.Items.Clear();
        FindingsProgramBox.Items.Add(new ComboBoxItem { Content = "Every program", Tag = null });
        foreach (var project in projects)
            FindingsProgramBox.Items.Add(new ComboBoxItem { Content = IsPasted(project.File) ? "Pasted code" : project.Name, Tag = project.File, ToolTip = project.File });
        if (_chosenPath is not null && !projects.Any(project => SameFile(project.File, _chosenPath)))
            FindingsProgramBox.Items.Add(new ComboBoxItem { Content = IsPasted(_chosenPath) ? "Pasted code" : Path.GetFileName(_chosenPath), Tag = _chosenPath, ToolTip = _chosenPath });

        FindingsProgramBox.SelectedIndex = _showingEveryProgram || _chosenPath is null
            ? 0
            : Math.Max(0, FindingsProgramBox.Items.Cast<ComboBoxItem>().ToList().FindIndex(item => item.Tag is string file && SameFile(file, _chosenPath)));
        _fillingProgramBox = false;
    }

    /// <summary>A program chosen in Findings - or every program.</summary>
    private void FindingsProgram_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingProgramBox || FindingsProgramBox.SelectedItem is not ComboBoxItem chosen) return;

        if (chosen.Tag is string file)
        {
            _showingEveryProgram = false;
            OpenProject(file, _placeShown == AppPlace.Program ? AppPlace.Program : AppPlace.Findings);
        }
        else
        {
            _showingEveryProgram = true;
            ShowPlace(AppPlace.Findings);
        }
    }

    /// <summary>Every program's findings, in the list of every issue, or the program open's, in the list beside the finding chosen.</summary>
    private void ShowEveryProgramOrOne()
    {
        var everyProgram = _showingEveryProgram || _chosenPath is null;
        IssuesPageView.Visibility = everyProgram ? Visibility.Visible : Visibility.Collapsed;
        FindingsMasterDetail.Visibility = everyProgram ? Visibility.Collapsed : Visibility.Visible;
        OneProgramListTools.Visibility = everyProgram ? Visibility.Collapsed : Visibility.Visible;
        ProgramViewTab.Visibility = everyProgram ? Visibility.Collapsed : Visibility.Visible;
        if (!everyProgram)
        {
            FillProjectPage(_chosenPath!);
            return;
        }

        ProjectTitleText.Text = "Every program";
        ProjectPathText.Text = "";
        ProjectPathText.ToolTip = null;
        ProjectLastAnalysedText.Text = "";
        IssuesPageView.Show(IssueRowsOfThisSession(), ProgramsNotHeld());
    }

    /// <summary>
    /// The shortcuts Help lists: Ctrl+1 to Ctrl+6 go to the six destinations, Ctrl+O opens a file, Ctrl+R analyses the
    /// program open again, Ctrl+E exports its report as a web page, and Ctrl+K goes to the search box.
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        if (DestinationKey(e.Key) is { } destination)
        {
            ShowPlace(destination.FirstPlaceOf());
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.K:
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
                break;
            case Key.O when IsFree:
                ShowPlace(AppPlace.Analyse);
                PickFile();
                e.Handled = true;
                break;
            case Key.R when IsFree && _chosenPath is not null:
                ShowPlace(AppPlace.Analyse);
                _ = CheckAsync();
                e.Handled = true;
                break;
            case Key.E when _shownReport is not null:
                ExportReport(ReportFormat.WebPage);
                e.Handled = true;
                break;
        }
    }

    /// <summary>The destination a number key goes to with Ctrl: 1 the Dashboard, through 6 Settings, as the rail lists them.</summary>
    private static AppDestination? DestinationKey(Key key) => key switch
    {
        Key.D1 or Key.NumPad1 => AppDestination.Dashboard,
        Key.D2 or Key.NumPad2 => AppDestination.Analyse,
        Key.D3 or Key.NumPad3 => AppDestination.Findings,
        Key.D4 or Key.NumPad4 => AppDestination.FixStudio,
        Key.D5 or Key.NumPad5 => AppDestination.History,
        Key.D6 or Key.NumPad6 => AppDestination.Settings,
        _ => null,
    };

    /// <summary>Whether nothing is being analysed, so another analysis can be started.</summary>
    private bool IsFree => !_busy;

    /// <summary>Lists what the words typed match - views, programs, files of the program open, actions and findings - as they are typed.</summary>
    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        var typed = SearchBox.Text.Trim();
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (typed.Length == 0)
        {
            SearchPopup.IsOpen = false;
            return;
        }

        var results = SearchFor(typed).Take(MostSearchResults).ToList();
        SearchResults.ItemsSource = results;
        SearchNothingText.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchPopup.IsOpen = true;
    }

    /// <summary>Everything whose name has every word typed in it, views first, then programs, files, actions and findings.</summary>
    private IEnumerable<SearchResult> SearchFor(string typed)
    {
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(string text) => words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

        foreach (var place in Enum.GetValues<AppPlace>().Where(place => place != AppPlace.Action))
            if (Matches(PlaceName(place)))
                yield return new SearchResult("Place", "", PlaceName(place), $"In {DestinationName(place.DestinationOf())}", () => ShowPlace(place));

        foreach (var project in Projects())
            if (Matches(project.File))
                yield return new SearchResult("Program", "", project.Name, project.Folder, () => OpenProject(project.File, AppPlace.Findings));

        foreach (var file in _explorerFiles)
            if (Matches(Path.GetFileName(file)))
                yield return new SearchResult("File", "", Path.GetFileName(file), file, () =>
                {
                    ShowPlace(AppPlace.Program);
                    ShowCode(file, 0);
                });

        foreach (var row in ActionRowsOfThisSession())
            if (Matches(row.Title))
                yield return new SearchResult("Action", "", row.Title, row.Project, () => OpenAction(row));

        foreach (var (file, held) in _checkedThisSession)
            foreach (var finding in held.Findings)
                if (Matches(finding.Title))
                    yield return new SearchResult("Finding", "", finding.Title, FindingLocation(finding), () => OpenIssue(file, finding));
    }

    private static string FindingLocation(Finding finding) => Core.Reporting.FindingText.Location(finding);

    /// <summary>A view as the search box lists it.</summary>
    private static string PlaceName(AppPlace place) => place switch
    {
        AppPlace.Actions => "Recommended actions",
        AppPlace.Programs => "Programs analysed",
        _ => place.ToString(),
    };

    /// <summary>A destination as the rail says it.</summary>
    private static string DestinationName(AppDestination destination) => destination == AppDestination.FixStudio ? "Fix Studio" : destination.ToString();

    /// <summary>Enter opens the first match, the down arrow goes into the list, and Escape closes it.</summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when SearchResults.Items.Count > 0:
                OpenSearchResult(SearchResults.Items[0] as SearchResult);
                e.Handled = true;
                break;
            case Key.Down when SearchResults.Items.Count > 0:
                SearchResults.SelectedIndex = 0;
                (SearchResults.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                e.Handled = true;
                break;
            case Key.Escape:
                SearchBox.Clear();
                SearchPopup.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    private void SearchResults_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => OpenSearchResult(SearchResults.SelectedItem as SearchResult);

    private void SearchResults_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OpenSearchResult(SearchResults.SelectedItem as SearchResult);
        else if (e.Key == Key.Escape) SearchPopup.IsOpen = false;
    }

    private void OpenSearchResult(SearchResult? result)
    {
        if (result is null) return;

        SearchPopup.IsOpen = false;
        SearchBox.Clear();
        result.Open();
    }
}
