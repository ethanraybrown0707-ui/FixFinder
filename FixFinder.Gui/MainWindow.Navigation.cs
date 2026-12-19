using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Gui.Pages;

namespace FixFinder.Gui;

/// <summary>A match for what was typed in the search box - a page, a program, a file of the program open, an action or an issue - and how to open it.</summary>
public sealed record SearchResult(string Kind, string Icon, string Title, string Detail, Action Open);

/// <summary>The sidebar and its pages, the keyboard shortcuts, the search box and the More menu.</summary>
public partial class MainWindow
{
    /// <summary>The most matches the search box lists.</summary>
    private const int MostSearchResults = 30;

    /// <summary>The page on screen.</summary>
    private AppPage _pageShown = AppPage.Overview;

    /// <summary>The page an action was opened from, which its page goes back to.</summary>
    private AppPage _pageBeforeAction = AppPage.Actions;

    /// <summary>Set while the sidebar is marked from code, so marking it is not taken for somebody choosing a page.</summary>
    private bool _markingSidebar;

    /// <summary>Set while a program's Overview or Report tab is marked from code, so marking it is not taken for a click on it.</summary>
    private bool _markingProjectPart;

    /// <summary>Hooks each page's requests to what the window does, and opens on the overview.</summary>
    private void WireUpPages()
    {
        RecentProjectsTable.OpenRequested += project => OpenProject(project.File);
        ProjectsPageView.OpenRequested += project => OpenProject(project.File);
        ProjectsPageView.NewAnalysisRequested += () => ShowPage(AppPage.Overview);
        ActionsPageView.ViewRequested += OpenAction;
        ActionPageView.BackRequested += () => ShowPage(_pageBeforeAction);
        ActionPageView.OpenProjectRequested += row => OpenProject(row.ProjectFile);
        ActionPageView.OpenFileRequested += (row, path, line) =>
        {
            OpenProject(row.ProjectFile);
            ShowCode(path, line);
        };
        ActionPageView.SearchRequested += (row, finding) => _ = SearchOnlineForActionAsync(row, finding);
        ActionPageView.MarkedDoneChanged += MarkActionDone;
        ActionPageView.OpenAddressRequested += Open;
        IssuesPageView.OpenRequested += row => OpenIssue(row.ProjectFile, row.Finding);
        ReportsPageView.OpenRequested += row => OpenProject(row.Check.File, AppPage.ProjectReport);
        ReportsPageView.ExportRequested += ExportReport;
        ReportsPageView.ExportHistoryRequested += ExportHistory;
        SettingsPageView.PreferencesChanged += PreferencesChanged;
        HelpPageView.NavigateRequested += ShowPage;

        ShowDepthChoices();
        ShowPage(AppPage.Overview);
    }

    /// <summary>
    /// Shows one page and hides the rest, marks its item in the sidebar - for a program's overview or report, Projects, and
    /// for an action's page, Actions - and fills it with what is known now.
    /// </summary>
    private void ShowPage(AppPage page)
    {
        _pageShown = page;
        SearchPopup.IsOpen = false;

        // A program's overview and its report are the two parts of one page.
        var pageHolding = page == AppPage.ProjectReport ? AppPage.Project : page;
        (UIElement Element, AppPage ShownOn)[] pages =
        [
            (OverviewPage, AppPage.Overview), (ProjectPage, AppPage.Project), (ProjectsPageView, AppPage.Projects),
            (ActionsPageView, AppPage.Actions), (ActionPageView, AppPage.Action), (IssuesPageView, AppPage.Issues),
            (ReportsPageView, AppPage.Reports), (SettingsPageView, AppPage.Settings), (HelpPageView, AppPage.Help),
        ];
        foreach (var (element, shownOn) in pages) element.Visibility = shownOn == pageHolding ? Visibility.Visible : Visibility.Collapsed;
        if (pageHolding == AppPage.Project) ShowProjectPart(page);

        var sidebarItem = page switch
        {
            AppPage.Project or AppPage.ProjectReport or AppPage.Projects => ProjectsNav,
            AppPage.Action or AppPage.Actions => ActionsNav,
            AppPage.Issues => IssuesNav,
            AppPage.Reports => ReportsNav,
            AppPage.Settings => SettingsNav,
            AppPage.Help => HelpNav,
            _ => OverviewNav,
        };
        _markingSidebar = true;
        sidebarItem.IsChecked = true;
        _markingSidebar = false;

        switch (page)
        {
            case AppPage.Overview:
                RefreshOverview();
                break;
            case AppPage.Projects:
                ProjectsPageView.Show(Projects(), _preferences.KeepHistory);
                break;
            case AppPage.Actions:
                ActionsPageView.Show(ActionRowsOfThisSession(), ProgramsNotHeld());
                break;
            case AppPage.Issues:
                IssuesPageView.Show(IssueRowsOfThisSession(), ProgramsNotHeld());
                break;
            case AppPage.Reports:
                ReportsPageView.Show(ReportRows(), ReportOpenSaid(), _preferences.KeepHistory);
                break;
            case AppPage.Settings:
                SettingsPageView.Show(_preferences, _http);
                break;
        }
    }

    /// <summary>Shows a program's overview or its report, and marks its tab.</summary>
    private void ShowProjectPart(AppPage part)
    {
        var showingReport = part == AppPage.ProjectReport;
        ProjectOverviewPart.Visibility = showingReport ? Visibility.Collapsed : Visibility.Visible;
        ProjectReportPart.Visibility = showingReport ? Visibility.Visible : Visibility.Collapsed;

        _markingProjectPart = true;
        (showingReport ? ProjectReportTab : ProjectOverviewTab).IsChecked = true;
        _markingProjectPart = false;
    }

    /// <summary>A program's Overview or Report tab clicked.</summary>
    private void ProjectPart_Checked(object sender, RoutedEventArgs e)
    {
        if (!_markingProjectPart) ShowPage(sender == ProjectReportTab ? AppPage.ProjectReport : AppPage.Project);
    }

    /// <summary>A page chosen in the sidebar - every click, so the item already marked still goes back to its own page.</summary>
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (!_markingSidebar && sender is RadioButton { Tag: string pageName } && Enum.TryParse<AppPage>(pageName, out var page)) ShowPage(page);
    }

    private void ViewAllProjects_Click(object sender, RoutedEventArgs e) => ShowPage(AppPage.Projects);

    private void BackToProjects_Click(object sender, RoutedEventArgs e) => ShowPage(AppPage.Projects);

    /// <summary>
    /// The shortcuts Help lists: Ctrl+O opens a file, Ctrl+R analyses the program open again, Ctrl+E exports its report
    /// as a web page, and Ctrl+K goes to the search box.
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        switch (e.Key)
        {
            case Key.K:
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
                break;
            case Key.O when IsFree:
                PickFile();
                e.Handled = true;
                break;
            case Key.R when IsFree && _chosenPath is not null:
                _ = CheckAsync();
                e.Handled = true;
                break;
            case Key.E when _shownReport is not null:
                ExportReport(ReportFormat.WebPage);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Whether nothing is being analysed, so another analysis can be started.</summary>
    private bool IsFree => !_busy;

    private void MoreButton_Click(object sender, RoutedEventArgs e)
    {
        ExportMenuItem.IsEnabled = _shownReport is not null;
        OpenLogMenuItem.IsEnabled = _logger is not null;
        MoreMenu.PlacementTarget = MoreButton;
        MoreMenu.Placement = PlacementMode.Bottom;
        MoreMenu.IsOpen = true;
    }

    private void OpenFileMenu_Click(object sender, RoutedEventArgs e)
    {
        if (IsFree) PickFile();
    }

    private void ExportMenu_Click(object sender, RoutedEventArgs e) => ExportReport(ReportFormat.WebPage);

    private void OpenDataFolderMenu_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataFolder.Root);
            Process.Start(new ProcessStartInfo(DataFolder.Root) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, $"The folder could not be opened:\n\n{ex.Message}", "Axiom", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Lists what the words typed match - pages, programs, files of the program open, actions and issues - as they are typed.</summary>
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

    /// <summary>Everything whose name has every word typed in it, pages first, then programs, files, actions and issues.</summary>
    private IEnumerable<SearchResult> SearchFor(string typed)
    {
        var words = typed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(string text) => words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

        foreach (var page in new[] { AppPage.Overview, AppPage.Projects, AppPage.Actions, AppPage.Issues, AppPage.Reports, AppPage.Settings, AppPage.Help })
            if (Matches(page.ToString()))
                yield return new SearchResult("Page", "", page.ToString(), "Go to the page", () => ShowPage(page));

        foreach (var project in Projects())
            if (Matches(project.File))
                yield return new SearchResult("Project", "", project.Name, project.Folder, () => OpenProject(project.File));

        foreach (var file in _explorerFiles)
            if (Matches(Path.GetFileName(file)))
                yield return new SearchResult("File", "", Path.GetFileName(file), file, () =>
                {
                    ShowPage(AppPage.Project);
                    ShowCode(file, 0);
                });

        foreach (var row in ActionRowsOfThisSession())
            if (Matches(row.Title))
                yield return new SearchResult("Action", "", row.Title, row.Project, () => OpenAction(row));

        foreach (var (file, held) in _checkedThisSession)
            foreach (var finding in held.Findings)
                if (Matches(finding.Title))
                    yield return new SearchResult("Issue", "", finding.Title, FindingLocation(finding), () => OpenIssue(file, finding));
    }

    private static string FindingLocation(Finding finding) => Core.Reporting.FindingText.Location(finding);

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

    /// <summary>A choice Settings changed that this window shows elsewhere: Learn or Fix, and the analysis mode.</summary>
    private void PreferencesChanged()
    {
        var fixShown = _preferences.Mode == WorkingMode.Fix;
        if ((FixMode.IsChecked == true) != fixShown)
        {
            ShowMode();
            foreach (var row in _findings) row.CorrectionShown = fixShown;
        }

        ShowDepthChoices();
    }
}
