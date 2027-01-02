using Avalonia;

namespace FixFinder.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] arguments)
    {
        Core.Execution.SystemPrograms.CompleteThePath();
        return Build().StartWithClassicDesktopLifetime(arguments);
    }

    /// <summary>The application with the system's own window and drawing, which falls back to the processor where there is no graphics card to use.</summary>
    public static AppBuilder Build() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont();
}
