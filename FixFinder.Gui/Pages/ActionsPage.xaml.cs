using System.Windows;
using System.Windows.Controls;

namespace FixFinder.Gui.Pages;

/// <summary>
/// The actions recommended for every program checked in this session, the one giving most back first, with filters by
/// project, impact and confidence.
/// </summary>
public partial class ActionsPage : UserControl
{
    private const string AllProjects = "All programs";

    private IReadOnlyList<ActionRow> _actions = [];

    /// <summary>Set while the filters are filled, so filling them is not taken for somebody choosing.</summary>
    private bool _filling;

    public ActionsPage()
    {
        InitializeComponent();
    }

    public event Action<ActionRow>? ViewRequested;

    /// <summary>
    /// Lists these actions, keeping the filters chosen where they still apply, and says how many programs in the history have
    /// no findings held to make actions from.
    /// </summary>
    public void Show(IReadOnlyList<ActionRow> actions, int programsNotHeld)
    {
        _actions = actions;

        _filling = true;
        var chosenProject = ProjectFilter.SelectedItem as string;
        ProjectFilter.Items.Clear();
        ProjectFilter.Items.Add(AllProjects);
        foreach (var project in actions.Select(action => action.Project).Distinct(StringComparer.OrdinalIgnoreCase)) ProjectFilter.Items.Add(project);
        ProjectFilter.SelectedItem = chosenProject is not null && ProjectFilter.Items.Contains(chosenProject) ? chosenProject : AllProjects;
        _filling = false;

        NotHeldText.Text = programsNotHeld == 0
            ? ""
            : $"{Shown.Counted(programsNotHeld, "program", "programs")} in the history {(programsNotHeld == 1 ? "was" : "were")} analysed before Axiom was opened " +
              "this time. The history keeps counts, never findings, so their actions are listed once they are analysed again - open one in History's Programs and press Analyse again, in Analyse.";

        Filter();
    }

    /// <summary>The project the actions are filtered to, or null for every project.</summary>
    public void ShowProject(string? projectName)
    {
        ProjectFilter.SelectedItem = projectName is not null && ProjectFilter.Items.Contains(projectName) ? projectName : AllProjects;
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && IsInitialized) Filter();
    }

    private void Filter()
    {
        if (Rows is null) return;

        var project = ProjectFilter.SelectedItem as string ?? AllProjects;
        var impact = (ImpactFilter.SelectedItem as ComboBoxItem)?.Content as string ?? "";
        var confidence = (ConfidenceFilter.SelectedItem as ComboBoxItem)?.Content as string ?? "";

        var shown = _actions
            .Where(action => project == AllProjects || string.Equals(action.Project, project, StringComparison.OrdinalIgnoreCase))
            .Where(action => ImpactFilter.SelectedIndex <= 0 || action.Impact == impact)
            .Where(action => ConfidenceFilter.SelectedIndex <= 0 || action.Confidence == confidence)
            .ToList();

        Rows.ItemsSource = shown;
        EmptyText.Text = _actions.Count == 0
            ? "No actions yet: analyse a program in Analyse, and what would fix what it finds is listed here."
            : shown.Count == 0 ? "No action matches the filters chosen." : "";
        EmptyText.Visibility = EmptyText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void View_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ActionRow row) ViewRequested?.Invoke(row);
    }
}
