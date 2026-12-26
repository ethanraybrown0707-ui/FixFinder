using System.IO;
using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Gui.Pages;
using Microsoft.Win32;

namespace FixFinder.Gui;

/// <summary>Analyse: a program to analyse - a file, a folder, a repository or pasted code - and how deep to go.</summary>
public partial class MainWindow
{
    /// <summary>Set while the depth choices are marked from the preferences, so marking them saves nothing.</summary>
    private bool _showingDepth;

    /// <summary>The folder a repository is cloned into: Documents, until another is chosen.</summary>
    private string _cloneInto = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>The clone running, if one is; Stop and Cancel end it.</summary>
    private CancellationTokenSource? _cloning;

    /// <summary>Says what each depth does, from the limits themselves, and marks the one the preferences hold.</summary>
    private void ShowDepthChoices()
    {
        QuickDepthSaid.Text = CheckLimits.Said(CheckDepth.Quick);
        StandardDepthSaid.Text = CheckLimits.Said(CheckDepth.Standard);
        DeepDepthSaid.Text = CheckLimits.Said(CheckDepth.Deep);

        _showingDepth = true;
        (_preferences.Depth switch
        {
            CheckDepth.Quick => QuickDepthChoice,
            CheckDepth.Deep => DeepDepthChoice,
            _ => StandardDepthChoice,
        }).IsChecked = true;
        _showingDepth = false;
    }

    /// <summary>A depth chosen: kept for next time, and used by the next analysis - here, and by the command line.</summary>
    private void DepthChoice_Checked(object sender, RoutedEventArgs e)
    {
        if (_showingDepth || sender is not RadioButton { Tag: string depthName } || !Enum.TryParse<CheckDepth>(depthName, out var depth)) return;
        if (_preferences.Depth == depth) return;

        _preferences.Depth = depth;
        _preferences.Save();
    }

    /// <summary>Shows one of the drop zone's panels - what to choose, the program chosen, pasted code, a folder, or a clone - and hides the rest.</summary>
    private void ShowDropZonePanel(FrameworkElement shownPanel)
    {
        foreach (var panel in new FrameworkElement[] { NothingChosenPanel, ChosenPanel, PastePanel, FolderPanel, ClonePanel })
            panel.Visibility = ReferenceEquals(panel, shownPanel) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CloneButton_Click(object sender, RoutedEventArgs e)
    {
        if (!IsFree) return;

        ShowDropZonePanel(ClonePanel);
        CloneIntoText.Text = $"Into {_cloneInto}";
        CloneProgressText.Text = "";
        CloneAddressBox.Focus();
    }

    private void CloneInto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Choose the folder to clone the repository into",
            InitialDirectory = Directory.Exists(_cloneInto) ? _cloneInto : "",
        };
        if (dialog.ShowDialog(this) != true) return;

        _cloneInto = dialog.FolderName;
        CloneIntoText.Text = $"Into {_cloneInto}";
    }

    /// <summary>
    /// Clones the repository with the git on this computer - its own credentials for a private one - into a new folder, saying
    /// what git says as it works, and then analyses every program in it as a folder is analysed.
    /// </summary>
    private async void StartClone_Click(object sender, RoutedEventArgs e)
    {
        if (!IsFree) return;

        var address = CloneAddressBox.Text.Trim();
        if (RepositoryClone.ProblemWith(address) is { } problem)
        {
            CloneProgressText.Text = problem;
            return;
        }

        using var cloning = new CancellationTokenSource();
        _cloning = cloning;
        SetBusy(true);
        CancelCloneButton.IsEnabled = true;
        ShowActivity(true, $"Cloning {RepositoryClone.NameOf(address)}…");
        CloneProgressText.Text = "Starting git…";

        CloneResult? cloned = null;
        try
        {
            cloned = await RepositoryClone.CloneAsync(address, _cloneInto, cloning.Token,
                said => Dispatcher.BeginInvoke(() => CloneProgressText.Text = said));
            CloneProgressText.Text = cloned.Said;
        }
        catch (OperationCanceledException)
        {
            CloneProgressText.Text = "Stopped. The clone was ended, and git may have left a part-cloned folder behind.";
        }
        finally
        {
            _cloning = null;
            SetBusy(false);
            ShowActivity(false, cloned is { Ok: true } ? "Cloned" : "Not running");
        }

        if (cloned is { Ok: true, Folder: { } folder }) await CheckFolderAsync(folder);
    }

    /// <summary>Back to choosing a program - or, while a clone runs, the end of it.</summary>
    private void CancelClone_Click(object sender, RoutedEventArgs e)
    {
        if (_cloning is not null)
        {
            _cloning.Cancel();
            return;
        }

        ShowDropZonePanel(NothingChosenPanel);
    }
}
