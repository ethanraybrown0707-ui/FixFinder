using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FixFinder.Presentation;

[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace FixFinder.App.Tests;

/// <summary>
/// Axiom's real window drawn in memory, with a data folder of its own, so a test can press what a person presses and read what a
/// person reads.
/// </summary>
internal static class OpenWindow
{
    /// <summary>Where the tests' history, preferences and kept analyses go: never the folder the person running them uses.</summary>
    private static readonly string DataFolder = Directory.CreateTempSubdirectory("axiom-window-tests-").FullName;

    private static readonly Lazy<HeadlessUnitTestSession> Screen = new(() =>
    {
        Environment.SetEnvironmentVariable("AXIOM_DATA_FOLDER", DataFolder);
        return HeadlessUnitTestSession.StartNew(typeof(DrawnInMemory));
    });

    /// <summary>Opens a window, does <paramref name="steps"/> with it on its own thread, and closes it. A binding that failed fails the test.</summary>
    public static async Task WithAsync(Func<MainWindow, Task> steps, double width = 1280, double height = 800)
    {
        ExceptionDispatchInfo? failed = null;
        await Screen.Value.Dispatch(async () =>
        {
            FailedBindings.Seen.Clear();
            var window = new MainWindow(new Asked()) { Width = width, Height = height };
            window.Show();
            try
            {
                await steps(window);
                await Drawn();
                Assert.True(FailedBindings.Seen.IsEmpty, string.Join("\n", FailedBindings.Seen.Distinct()));
            }
            catch (Exception ex)
            {
                failed = ExceptionDispatchInfo.Capture(ex);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None);
        failed?.Throw();
    }

    /// <summary>Lets everything waiting to be laid out and drawn be so.</summary>
    public static async Task Drawn()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    /// <summary>The control on screen a screen reader knows by this id.</summary>
    public static T Find<T>(this MainWindow window, string id) where T : Control =>
        window.GetVisualDescendants().OfType<T>().SingleOrDefault(control => control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control) == id)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} called {id} is on screen.");

    public static bool IsShown(this MainWindow window, string id) =>
        window.GetVisualDescendants().OfType<Control>().Any(control => control.IsEffectivelyVisible && AutomationProperties.GetAutomationId(control) == id);

    public static string Reads(this MainWindow window, string id) => window.Find<TextBlock>(id).Text ?? "";

    /// <summary>Presses what is in the middle of a control, which is the control only where nothing lies over it.</summary>
    public static async Task ClickAsync(this MainWindow window, string id)
    {
        await Drawn();
        var control = window.Find<Control>(id);
        control.BringIntoView();
        await Drawn();
        var middle = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(middle);
        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
        await Drawn();
    }

    public static async Task PressAsync(this MainWindow window, PhysicalKey key, RawInputModifiers held = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, held);
        window.KeyReleaseQwerty(key, held);
        await Drawn();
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

    public static Task EndedAsync(this MainWindow window) => UntilAsync(() => !window.Shell.Session.IsBusy, "the analysis to end");
}

/// <summary>The application without its start-up, drawn by Skia into memory.</summary>
internal static class DrawnInMemory
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .AfterSetup(_ =>
            {
                Logger.Sink = new FailedBindings();
                Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            });
}

/// <summary>
/// Writes down each binding that failed: one that found no such control above it, or could not show what it found. Nothing being there yet
/// is no failure, as on a page that has just been taken off the screen.
/// </summary>
internal sealed class FailedBindings : ILogSink
{
    public static ConcurrentQueue<string> Seen { get; } = new();

    public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Seen.Enqueue($"{source}: {messageTemplate}");

    public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues)
    {
        if (!propertyValues.Any(value => value?.ToString() == "Value is null.")) Seen.Enqueue($"{source}: {messageTemplate} [{string.Join(", ", propertyValues)}]");
    }
}

/// <summary>A desktop that answers the pages' questions as a test set it to, and writes down what was asked of it.</summary>
internal sealed class Asked : IDesktop
{
    public string? File { get; set; }

    public string? Folder { get; set; }

    public string? SaveTo { get; set; }

    public bool Agrees { get; set; } = true;

    public List<string> Told { get; } = [];

    public List<string> Opened { get; } = [];

    public string? Copied { get; private set; }

    public Task<string?> ChooseFileAsync(string title, FileKind kind) => Task.FromResult(File);

    public Task<string?> ChooseFolderAsync(string title, string? startIn = null) => Task.FromResult(Folder);

    public Task<string?> ChooseWhereToSaveAsync(string title, string suggestedName, FileKind kind, string? startIn = null) => Task.FromResult(SaveTo);

    public Task<bool> AskAsync(string question, string yes, string no = "Cancel") => Task.FromResult(Agrees);

    public Task TellAsync(string said)
    {
        Told.Add(said);
        return Task.CompletedTask;
    }

    public Task<bool> CopyAsync(string text)
    {
        Copied = text;
        return Task.FromResult(true);
    }

    public string? Open(string addressOrPath)
    {
        Opened.Add(addressOrPath);
        return null;
    }

    public string? ShowInFolder(string path) => Open(path);

    public void OnTheWindow(Action does) => Dispatcher.UIThread.Post(does);

    public void Paint(Core.Engine.AppearanceChoice appearance) => App.Paint(appearance);
}
