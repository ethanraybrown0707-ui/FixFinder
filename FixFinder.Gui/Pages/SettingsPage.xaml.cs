using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Execution.Libraries;
using FixFinder.Core.Http;
using FixFinder.Core.Security;
using FixFinder.Desktop;
using Microsoft.Win32;

namespace FixFinder.Gui.Pages;

/// <summary>
/// The choices that are the person's own - how an analysis goes, whether the history is kept, the colours, the keys for
/// searching online - each saved as it is made, with where Axiom keeps its data and which languages this computer can run.
/// </summary>
/// <remarks>
/// It changes the window's own preferences rather than a copy read from the file, so a choice made here and one made on
/// another page can never write over each other.
/// </remarks>
public partial class SettingsPage : UserControl
{
    private Preferences _preferences = new();

    private FixFinderHttpClient? _http;

    private StoredCredentials _stored = new(null, null);

    /// <summary>Set once the boxes are filled, so filling them is not mistaken for somebody choosing.</summary>
    private bool _choicesReady;

    public SettingsPage()
    {
        InitializeComponent();
    }

    /// <summary>Raised when a choice the rest of the window shows - the mode, the colours, the history - has been changed and saved.</summary>
    public event Action? PreferencesChanged;

    /// <summary>Shows the window's preferences, the keys stored and the cache, ready to be changed.</summary>
    public void Show(Preferences preferences, FixFinderHttpClient http)
    {
        _choicesReady = false;
        _preferences = preferences;
        _http = http;
        _stored = TokenStore.Load();

        DepthBox.SelectedIndex = (int)preferences.Depth;
        DepthSaidText.Text = CheckLimits.Said(preferences.Depth);
        ModeBox.SelectedIndex = (int)preferences.Mode;
        AppearanceBox.SelectedIndex = (int)preferences.Appearance;
        WindowsRunUntilClosedBox.IsChecked = preferences.WindowsRunUntilClosed;
        RestoreLibrariesBox.SelectedIndex = (int)preferences.RestoreLibraries;
        KeepHistoryBox.IsChecked = preferences.KeepHistory;

        if (RunTimeLimitBox.Items.Count == 0)
            foreach (var limit in TargetFactory.RunTimeLimitChoices)
                RunTimeLimitBox.Items.Add(new ComboBoxItem { Content = TimeSaid(limit), Tag = limit });
        RunTimeLimitBox.SelectedIndex = Array.IndexOf(TargetFactory.RunTimeLimitChoices, preferences.RunTimeLimit);

        RestoreWarningText.Text = $"{LibraryRestore.ScriptsWarning} Python's are installed into the project's own environment - a .venv made beside " +
                                  "requirements.txt when it has none - npm's into node_modules, Go's into its module cache, and Dart's into pub's. " +
                                  "Analysing never downloads anything by itself.";
        DataFolderText.Text = DataFolder.Root;
        CredentialPathText.Text = TokenStore.FilePath;
        if (ToolchainsText.Text.Length == 0) ToolchainsText.Text = string.Join(Environment.NewLine, Toolchains.Describe());

        RefreshCredentialState();
        RefreshCacheState();

        if (!TokenStore.IsSupported)
        {
            KeysStatusText.Text = "Keys cannot be stored on this platform.";
            GitHubTokenBox.IsEnabled = StackExchangeKeyBox.IsEnabled = SaveKeysButton.IsEnabled = false;
        }

        _choicesReady = true;
    }

    /// <summary>"30 seconds", "1 minute", "5 minutes".</summary>
    private static string TimeSaid(TimeSpan limit) =>
        limit.TotalSeconds < 60 ? $"{limit.TotalSeconds:0} seconds" : limit.TotalMinutes == 1 ? "1 minute" : $"{limit.TotalMinutes:0} minutes";

    /// <summary>Writes the choice down, and tells the window, which shows some of them elsewhere.</summary>
    private void SaveChoice()
    {
        _preferences.Save();
        PreferencesChanged?.Invoke();
    }

    private void Depth_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_choicesReady || DepthBox.SelectedIndex < 0) return;

        _preferences.Depth = (CheckDepth)DepthBox.SelectedIndex;
        DepthSaidText.Text = CheckLimits.Said(_preferences.Depth);
        SaveChoice();
    }

    private void Mode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_choicesReady || ModeBox.SelectedIndex < 0) return;

        _preferences.Mode = (WorkingMode)ModeBox.SelectedIndex;
        SaveChoice();
    }

    /// <summary>Repaints the whole application at once. Nothing is analysed again and no finding moves: the colours are all this touches.</summary>
    private void Appearance_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_choicesReady || AppearanceBox.SelectedIndex < 0) return;

        _preferences.Appearance = (AppearanceChoice)AppearanceBox.SelectedIndex;
        Theme.Apply(_preferences.Appearance);
        SaveChoice();
    }

    /// <summary>Takes effect for the next run; a run already going keeps the time it was given.</summary>
    private void RunTimeLimit_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_choicesReady || (RunTimeLimitBox.SelectedItem as ComboBoxItem)?.Tag is not TimeSpan chosen) return;

        _preferences.RunSeconds = (int)chosen.TotalSeconds;
        TargetFactory.RunTimeLimit = _preferences.RunTimeLimit;
        SaveChoice();
    }

    /// <summary>For the next analysis; one already running keeps the run it started with.</summary>
    private void WindowsRunUntilClosed_Changed(object sender, RoutedEventArgs e)
    {
        if (!_choicesReady) return;

        _preferences.WindowsRunUntilClosed = WindowsRunUntilClosedBox.IsChecked == true;
        SaveChoice();
    }

    /// <summary>Whether a project's missing libraries are restored before the next analysis - which downloads them - and whether to ask first.</summary>
    private void RestoreLibraries_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_choicesReady || RestoreLibrariesBox.SelectedIndex < 0) return;

        _preferences.RestoreLibraries = (RestoreChoice)RestoreLibrariesBox.SelectedIndex;
        SaveChoice();
    }

    /// <summary>Whether the next analyses are written to the history; those already written stay in it either way.</summary>
    private void KeepHistory_Changed(object sender, RoutedEventArgs e)
    {
        if (!_choicesReady) return;

        _preferences.KeepHistory = KeepHistoryBox.IsChecked == true;
        SaveChoice();
    }

    private void RefreshCredentialState()
    {
        GitHubTokenStateText.Text = $"Stored: {TokenStore.Mask(_stored.GitHubToken)}";
        StackExchangeKeyStateText.Text = $"Stored: {TokenStore.Mask(_stored.StackExchangeKey)}";

        ClearGitHubTokenButton.IsEnabled = _stored.GitHubToken is not null;
        ClearStackExchangeKeyButton.IsEnabled = _stored.StackExchangeKey is not null;
    }

    private void RefreshCacheState()
    {
        if (_http is null) return;

        try
        {
            var cache = _http.Cache;
            CacheStateText.Text = $"Search cache: {Shown.Counted(cache.Count, "answer", "answers")} kept, in {cache.Directory}";
        }
        catch (IOException ex)
        {
            CacheStateText.Text = $"The search cache could not be read: {ex.Message}";
        }
    }

    private void ClearGitHubToken_Click(object sender, RoutedEventArgs e)
    {
        _stored = _stored with { GitHubToken = null };
        GitHubTokenBox.Clear();
        RefreshCredentialState();
        KeysStatusText.Text = "The token goes when you press Save keys.";
    }

    private void ClearStackExchangeKey_Click(object sender, RoutedEventArgs e)
    {
        _stored = _stored with { StackExchangeKey = null };
        StackExchangeKeyBox.Clear();
        RefreshCredentialState();
        KeysStatusText.Text = "The key goes when you press Save keys.";
    }

    private void SaveKeys_Click(object sender, RoutedEventArgs e)
    {
        var github = GitHubTokenBox.Password is { Length: > 0 } typedToken ? typedToken.Trim() : _stored.GitHubToken;
        var stackExchange = StackExchangeKeyBox.Password is { Length: > 0 } typedKey ? typedKey.Trim() : _stored.StackExchangeKey;

        var credentials = new StoredCredentials(
            string.IsNullOrWhiteSpace(github) ? null : github,
            string.IsNullOrWhiteSpace(stackExchange) ? null : stackExchange);

        if (credentials.GitHubToken is null && credentials.StackExchangeKey is null)
        {
            TokenStore.Clear();
        }
        else if (!TokenStore.Save(credentials))
        {
            MessageBox.Show(Window.GetWindow(this), "The keys could not be encrypted and stored, so they have not been saved.",
                "Axiom", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _http?.SetGitHubToken(credentials.GitHubToken);
        _http?.SetStackExchangeKey(credentials.StackExchangeKey);
        _stored = credentials;

        GitHubTokenBox.Clear();
        StackExchangeKeyBox.Clear();
        RefreshCredentialState();
        KeysStatusText.Text = "Saved.";
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataFolder.Root);
            Process.Start(new ProcessStartInfo(DataFolder.Root) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(Window.GetWindow(this), $"The folder could not be opened:\n\n{ex.Message}", "Axiom", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Saves the choices on this page as a file to keep or move to another computer. The keys are never in it.</summary>
    private void ExportSettings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Axiom's settings",
            Filter = "JSON (*.json)|*.json",
            FileName = "Axiom settings.json",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        if (!_preferences.Save(dialog.FileName))
            MessageBox.Show(Window.GetWindow(this), "The settings could not be saved there.", "Axiom", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        if (_http is null) return;

        var answer = MessageBox.Show(Window.GetWindow(this),
            "Delete every answer kept from searching online?\n\nNothing is lost for good - each is fetched again the next time it is needed. " +
            "But those requests come out of your rate-limit allowance, so a search already made costs it a second time.",
            "Axiom", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;

        _http.Cache.Clear();
        RefreshCacheState();
    }

    private void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(Window.GetWindow(this),
            "Put every setting on this page back as it was before any was chosen?\n\n" +
            "The analysis mode, the corrected code, the time a run is given, programs with a window, restoring libraries, saving the " +
            "history and the theme are reset. The history itself, the keys and the search cache are left as they are.",
            "Axiom", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK || _http is null) return;

        _preferences.ResetToDefaults();
        TargetFactory.RunTimeLimit = _preferences.RunTimeLimit;
        Theme.Apply(_preferences.Appearance);
        Show(_preferences, _http);
        SaveChoice();
    }
}
