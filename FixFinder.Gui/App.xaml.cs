using System.IO;
using System.Windows;
using System.Windows.Threading;

using FixFinder.Core.Engine;
using FixFinder.Desktop;

namespace FixFinder.Gui;

public partial class App : Application
{
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;

        var path = Path.Combine(AppContext.BaseDirectory, "Logs", "Axiom-crash.txt");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTime.Now:O}{Environment.NewLine}{e.Exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (IOException)
        {
        }

        MessageBox.Show(
            $"Something inside Axiom failed:\n\n{e.Exception.GetType().Name}: {e.Exception.Message}\n\n" +
            "The window is still open and nothing has been rolled back automatically. If a patch " +
            $"was being applied, check the backup folder.\n\nDetails were written to:\n{path}",
            "Axiom", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnUnhandledException;

        // What was kept while Axiom was called FixFinder - the history, the preferences, the saved sign-in and the files kept
        // before a fix - copied into Axiom's own folder the first time it starts, before any of it is read.
        DataFolder.CopyFromFixFinder();

        // Before the window exists, so it is built in the colours it will keep rather than repainted on sight.
        var preferences = Preferences.Load();
        Theme.Apply(preferences.Appearance);

        // Before anything is run, so every run is given the time chosen.
        Core.Execution.TargetFactory.RunTimeLimit = preferences.RunTimeLimit;

        // The compiles of fixes' copies are kept between checks, and from one time Axiom is open to the next.
        Core.LocalFixes.KeptCompileChecks.KeepForThisProcess(Core.LocalFixes.KeptCompileChecks.UsualFolder);

        var window = new MainWindow(e.Args.FirstOrDefault(a => !a.StartsWith('-') && !a.StartsWith('/')));

        MainWindow = window;
        window.Show();
    }
}
