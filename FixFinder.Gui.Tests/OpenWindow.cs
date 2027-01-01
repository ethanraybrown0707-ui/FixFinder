using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using FixFinder.Core.Engine;
using FixFinder.Desktop;

namespace FixFinder.Gui.Tests;

/// <summary>
/// Axiom's real window, opened off the screen with a data folder of its own, so a test can press what a person presses and
/// read what a person reads. Every window lives on one thread, as WPF allows one application in a process.
/// </summary>
internal static class OpenWindow
{
    private static readonly Lazy<Dispatcher> Screen = new(StartTheApplication);

    /// <summary>Where the tests' history, preferences and saved checks go: never the folder the person running them uses.</summary>
    public static string DataFolder { get; } = Directory.CreateTempSubdirectory("axiom-window-tests-").FullName;

    /// <summary>Opens a window, does <paramref name="steps"/> with it on its own thread, and closes it.</summary>
    public static async Task WithAsync(Func<MainWindow, Task> steps, string? program = null)
    {
        ExceptionDispatchInfo? failed = null;
        await Screen.Value.InvokeAsync(async () =>
        {
            var window = new MainWindow(program) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = 0 };
            window.Show();
            try
            {
                await steps(window);
            }
            catch (Exception ex)
            {
                failed = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                window.Close();
            }
        }).Task.Unwrap();
        failed?.Throw();
    }

    /// <summary>Presses a button, a tab or an item of the rail, as a click does.</summary>
    public static void Press(ButtonBase pressed)
    {
        if (pressed is RadioButton choice) choice.IsChecked = true;
        pressed.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pressed));
    }

    /// <summary>Waits, leaving the window free to work, until something is so.</summary>
    public static async Task UntilAsync(Func<bool> isSo, string what, int mostSeconds = 120)
    {
        var waited = Stopwatch.StartNew();
        while (!isSo())
        {
            if (waited.Elapsed.TotalSeconds > mostSeconds) throw new TimeoutException($"Waited {mostSeconds} seconds for {what}.");
            await Task.Delay(20);
        }
    }

    private static Dispatcher StartTheApplication()
    {
        Environment.SetEnvironmentVariable("AXIOM_DATA_FOLDER", DataFolder);
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            try
            {
                // The application's own resources without its start-up, which would open a window of its own.
                var application = new App();
                application.InitializeComponent();
                application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Theme.Apply(AppearanceChoice.Dark);
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                ready.TrySetException(ex);
            }
        }) { IsBackground = true, Name = "Axiom's window" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }
}
