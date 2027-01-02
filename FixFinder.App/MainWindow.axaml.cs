using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FixFinder.Presentation;

namespace FixFinder.App;

/// <summary>Axiom's one window: the rail, the top bar and the page on screen, each drawn from the <see cref="Presentation.Shell"/>.</summary>
public partial class MainWindow : Window
{
    /// <summary>How often the analysis's time, speed and what Axiom uses are read again.</summary>
    private static readonly TimeSpan BetweenReadings = TimeSpan.FromSeconds(1);

    private readonly DispatcherTimer _clock;

    public MainWindow() : this(null)
    {
    }

    /// <param name="desktop">What answers the pages' questions; the window itself where none is given.</param>
    public MainWindow(IDesktop? desktop)
    {
        Desktop = desktop ?? new Desktop(this);
        Shell = new Shell(Desktop);
        DataContext = Shell;
        InitializeComponent();
        ScreenFit.Apply(this);
        KeyboardScrolling.Apply(this);

        AddHandler(KeyDownEvent, TakeShortcut, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragOverEvent, (_, drag) => drag.DragEffects = drag.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, drop) =>
        {
            if (drop.DataTransfer.TryGetFiles() is [var first, ..] && first.TryGetLocalPath() is { } path) Take(path);
        });
        SearchBox.AddHandler(KeyDownEvent, TakeSearchKey, RoutingStrategies.Tunnel);
        MatchList.AddHandler(KeyDownEvent, (_, key) =>
        {
            if (key.Key == Key.Enter) OpenTheMatchChosen();
        }, RoutingStrategies.Tunnel);
        MatchList.Tapped += (_, _) => OpenTheMatchChosen();

        Shell.FixStudio.FoundOnline += search => new OnlineSearchWindow(search).Show(this);

        _clock = new DispatcherTimer(BetweenReadings, DispatcherPriority.Background, (_, _) => Shell.Tick());
        Opened += (_, _) => _clock.Start();
        Closed += (_, _) =>
        {
            _clock.Stop();
            Shell.Session.Stop();
            Shell.Dispose();
        };
    }

    public Shell Shell { get; }

    public IDesktop Desktop { get; }

    /// <summary>A file or a folder dropped on the window, or named when Axiom was started: shown in Analyse and analysed.</summary>
    public void Take(string path)
    {
        if (Shell.Session.IsBusy) return;
        Shell.Show(AppPlace.Analyse);
        _ = Shell.Analyse.TakeAsync(path);
    }

    /// <summary>The shortcuts Help lists: the six destinations by number, a file to open, the program open again, its report saved, and the search.</summary>
    private void TakeShortcut(object? sender, KeyEventArgs key)
    {
        if (key.KeyModifiers != (this.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control)) return;
        var number = key.Key switch { >= Key.D1 and <= Key.D6 => key.Key - Key.D1, >= Key.NumPad1 and <= Key.NumPad6 => key.Key - Key.NumPad1, _ => -1 };
        if (number >= 0) Shell.Show(((AppDestination)number).FirstPlaceOf());
        else if (key.Key == Key.O) Shell.OpenAFile();
        else if (key.Key == Key.R) Shell.AnalyseAgain();
        else if (key.Key == Key.E) Shell.SaveReport();
        else if (key.Key == Key.K)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }
        else return;
        key.Handled = true;
    }

    /// <summary>Enter opens the first match, the down arrow goes into the list, and Escape clears the search.</summary>
    private void TakeSearchKey(object? sender, KeyEventArgs key)
    {
        if (key.Key == Key.Escape) Shell.Search = "";
        else if (Shell.Matches.Count == 0) return;
        else if (key.Key == Key.Enter) Shell.Open(Shell.Matches[0]);
        else if (key.Key == Key.Down)
        {
            MatchList.SelectedIndex = 0;
            MatchList.ContainerFromIndex(0)?.Focus();
        }
        else return;
        key.Handled = true;
    }

    private void OpenTheMatchChosen()
    {
        if (MatchList.SelectedItem is SearchMatch match) Shell.Open(match);
    }
}
