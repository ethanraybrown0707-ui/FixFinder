using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.UnhandledException += SayWhatFailed;
            desktop.MainWindow = Open(desktop.Args ?? []);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The window as it is when Axiom starts, with the program named on the command line analysed straight away.</summary>
    public static MainWindow Open(IReadOnlyList<string> arguments)
    {
        // What was kept while Axiom was called FixFinder, copied into Axiom's own folder the first time, before any of it is read.
        DataFolder.CopyFromFixFinder();

        // The compiles of fixes' copies are kept between analyses, and from one time Axiom is open to the next.
        KeptCompileChecks.KeepForThisProcess(KeptCompileChecks.UsualFolder);

        var window = new MainWindow();
        var preferences = window.Shell.Session.Preferences;
        TargetFactory.RunTimeLimit = preferences.RunTimeLimit;
        Paint(preferences.Appearance);

        if (arguments.FirstOrDefault(argument => !argument.StartsWith('-')) is { } program && (File.Exists(program) || Directory.Exists(program)))
            window.Opened += (_, _) => window.Take(Path.GetFullPath(program));
        return window;
    }

    public static void Paint(AppearanceChoice appearance) =>
        Current!.RequestedThemeVariant = appearance switch
        {
            AppearanceChoice.Light => ThemeVariant.Light,
            AppearanceChoice.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };

    /// <summary>A failure inside Axiom itself is written down and said, and the window stays open.</summary>
    private static void SayWhatFailed(object sender, DispatcherUnhandledExceptionEventArgs failure)
    {
        failure.Handled = true;
        var kept = Path.Combine(DataFolder.Root, "Logs", "Axiom-crash.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            File.AppendAllText(kept, $"{DateTime.Now:O}{Environment.NewLine}{failure.Exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            kept = "nowhere, as the file could not be written";
        }

        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow window })
            _ = window.Desktop.TellAsync($"Something inside Axiom failed: {failure.Exception.GetType().Name}: {failure.Exception.Message}\n\n" +
                                         $"The window is still open. If a fix was being applied, Undo last fix in Fix Studio puts the files back. Details were written to {kept}");
    }
}
