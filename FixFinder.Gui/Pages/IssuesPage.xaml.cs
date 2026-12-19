using System.Windows;
using System.Windows.Controls;

namespace FixFinder.Gui.Pages;

/// <summary>Every finding of the programs checked in this session, and those fixed since their last check, with filters.</summary>
public partial class IssuesPage : UserControl
{
    private const string AllProjects = "All projects";

    private IReadOnlyList<IssueRow> _issues = [];

    private bool _filling;

    public IssuesPage()
    {
        InitializeComponent();
    }

    public event Action<IssueRow>? OpenRequested;

    public void Show(IReadOnlyList<IssueRow> issues, int programsNotHeld)
    {
        _issues = issues;

        _filling = true;
        var chosenProject = ProjectFilter.SelectedItem as string;
        ProjectFilter.Items.Clear();
        ProjectFilter.Items.Add(AllProjects);
        foreach (var project in issues.Select(issue => issue.Project).Distinct(StringComparer.OrdinalIgnoreCase)) ProjectFilter.Items.Add(project);
        ProjectFilter.SelectedItem = chosenProject is not null && ProjectFilter.Items.Contains(chosenProject) ? chosenProject : AllProjects;
        _filling = false;

        NotHeldText.Text = programsNotHeld == 0
            ? ""
            : $"{Shown.Counted(programsNotHeld, "program", "programs")} in the history {(programsNotHeld == 1 ? "was" : "were")} analysed before Axiom was opened " +
              "this time. The history keeps how many issues each analysis found, never the issues themselves, so theirs are listed once they are analysed again.";

        Filter();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && IsInitialized) Filter();
    }

    private void Filter()
    {
        if (Rows is null) return;

        var project = ProjectFilter.SelectedItem as string ?? AllProjects;
        var severity = (SeverityFilter.SelectedItem as ComboBoxItem)?.Content as string ?? "";
        var status = (StatusFilter.SelectedItem as ComboBoxItem)?.Content as string ?? "";

        var shown = _issues
            .Where(issue => project == AllProjects || string.Equals(issue.Project, project, StringComparison.OrdinalIgnoreCase))
            .Where(issue => SeverityFilter.SelectedIndex <= 0 || issue.Severity == severity)
            .Where(issue => StatusFilter.SelectedIndex <= 0 || issue.Status == status)
            .ToList();

        Rows.ItemsSource = shown;
        EmptyText.Text = _issues.Count == 0
            ? "No issues yet: analyse a program on the overview, and everything it finds is listed here."
            : shown.Count == 0 ? "No issue matches the filters chosen." : "";
        EmptyText.Visibility = EmptyText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is IssueRow row) OpenRequested?.Invoke(row);
    }
}
