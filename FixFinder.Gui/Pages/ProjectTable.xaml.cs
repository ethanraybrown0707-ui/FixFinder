using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Engine;

namespace FixFinder.Gui.Pages;

/// <summary>The table of programs checked, as both the overview and the projects page show it.</summary>
public partial class ProjectTable : UserControl
{
    public ProjectTable()
    {
        InitializeComponent();
    }

    /// <summary>Asks for a program to be opened on its project page.</summary>
    public event Action<CheckedProject>? OpenRequested;

    /// <summary>Lists these programs, the most recently checked first, at most <paramref name="most"/> of them.</summary>
    public void Show(IReadOnlyList<CheckedProject> projects, int most = int.MaxValue)
    {
        Rows.ItemsSource = projects.Take(most).Select((project, index) => new ProjectRow(project, index + 1)).ToList();
        NothingYetText.Visibility = projects.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ProjectRow row) OpenRequested?.Invoke(row.Project);
    }
}
