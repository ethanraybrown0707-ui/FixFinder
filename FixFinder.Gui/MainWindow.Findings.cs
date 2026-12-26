using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Checking;
using FixFinder.Gui.Pages;

namespace FixFinder.Gui;

/// <summary>Findings: the list of the program open's findings, the finding chosen in full beside it, and its fix in Fix Studio.</summary>
public partial class MainWindow
{
    /// <summary>The finding chosen, by where it is and what it says - kept when the findings come back with more in them, or are filtered.</summary>
    private string? _chosenFindingKey;

    /// <summary>The words typed in the Findings search box, every one of which a finding shown has in it.</summary>
    private string[] _findingsSearchWords = [];

    /// <summary>A finding as the list knows it from one analysis to the next: where it is and what it says.</summary>
    private static string FindingKey(Finding finding) => $"{finding.File}|{finding.Line}|{finding.RuleId}|{finding.Title}";

    /// <summary>Whether a finding has every word typed in the Findings search box: in its title, its place, its kind or what it says.</summary>
    private bool MatchesFindingsSearch(FindingRow row)
    {
        if (_findingsSearchWords.Length == 0) return true;
        var searched = $"{row.Finding.Title} {row.LocationText} {row.KindText} {row.SeverityText} {row.Finding.Explanation} {row.Finding.RuleId}";
        return _findingsSearchWords.All(word => searched.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private void FindingsSearch_Changed(object sender, TextChangedEventArgs e)
    {
        _findingsSearchWords = FindingsSearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        FindingsSearchHint.Visibility = FindingsSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
    }

    /// <summary>
    /// After the list is filled again: the finding chosen before chosen again when it is still listed, the first listed
    /// otherwise - and nothing, with the detail emptied, when none is.
    /// </summary>
    private void ChooseFindingAgain()
    {
        var chosen = _visibleFindings.FirstOrDefault(row => FindingKey(row.Finding) == _chosenFindingKey) ?? _visibleFindings.FirstOrDefault();
        if (ReferenceEquals(FindingsList.SelectedItem, chosen)) ShowChosenFinding(chosen);
        else FindingsList.SelectedItem = chosen;
    }

    private void FindingsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var chosen = FindingsList.SelectedItem as FindingRow;
        if (chosen is not null) _chosenFindingKey = FindingKey(chosen.Finding);
        ShowChosenFinding(chosen);
    }

    /// <summary>The finding chosen, in full beside the list and in Fix Studio - or neither, when no finding is chosen.</summary>
    private void ShowChosenFinding(FindingRow? chosen)
    {
        FindingDetail.Content = chosen;
        FindingDetail.Visibility = chosen is null ? Visibility.Collapsed : Visibility.Visible;
        if (chosen is not null) FindingDetailScroller.ScrollToTop();
        ShowFixOfChosenFinding();
    }

    /// <summary>Fix Studio's fix: the finding chosen in Findings, or what to do to choose one.</summary>
    private void ShowFixOfChosenFinding()
    {
        var chosen = FindingsList.SelectedItem as FindingRow;
        FixDetail.Content = chosen;
        FixDetail.Visibility = chosen is null ? Visibility.Collapsed : Visibility.Visible;
        FixStudioEmptyText.Visibility = chosen is null ? Visibility.Visible : Visibility.Collapsed;
        FixStudioEmptyText.Text = _chosenPath is null
            ? "Analyse a program, choose one of its findings in Findings, and its fix is shown here."
            : _findings.Count == 0
                ? "The program open has no finding to fix."
                : "Choose a finding in Findings, and its fix is shown here.";
    }

    /// <summary>The finding a button belongs to, opened in Fix Studio.</summary>
    private void OpenInFixStudio_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FindingRow row)
        {
            if (!ReferenceEquals(FindingsList.SelectedItem, row) && _visibleFindings.Contains(row)) FindingsList.SelectedItem = row;
            ShowPlace(AppPlace.Fix);
        }
    }

    /// <summary>A finding chosen in the list and scrolled to, with its detail beside it.</summary>
    private void BringFindingIntoView(FindingRow row)
    {
        if (!_visibleFindings.Contains(row)) return;
        FindingsList.SelectedItem = row;
        FindingsList.ScrollIntoView(row);
    }
}
