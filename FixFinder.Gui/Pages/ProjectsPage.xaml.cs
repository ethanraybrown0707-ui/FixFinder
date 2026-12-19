using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Engine;

namespace FixFinder.Gui.Pages;

/// <summary>Every program analysed, each by its last check, with a way to open it and a way to start a new analysis.</summary>
public partial class ProjectsPage : UserControl
{
    public ProjectsPage()
    {
        InitializeComponent();
        Table.OpenRequested += project => OpenRequested?.Invoke(project);
    }

    public event Action<CheckedProject>? OpenRequested;

    public event Action? NewAnalysisRequested;

    /// <summary>Lists the programs, and says how much of the history they come from and whether it is kept.</summary>
    public void Show(IReadOnlyList<CheckedProject> projects, bool historyKept)
    {
        Table.Show(projects);
        KeptText.Text = historyKept
            ? $"Listed from the history of checks Axiom keeps - the last {CheckHistory.MostKept} checks, counts only, never code. " +
              "Turn keeping it off in Settings."
            : "Keeping the history is turned off in Settings, so these are the programs analysed since Axiom was opened, and they are forgotten when it closes.";
    }

    private void NewAnalysis_Click(object sender, RoutedEventArgs e) => NewAnalysisRequested?.Invoke();
}
