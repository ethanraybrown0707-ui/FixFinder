using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using FixFinder.Core.Display;

namespace FixFinder.App;

/// <summary>
/// Makes a window fit the screen it opens on, all of it, and keeps it on that screen when the screens' sizes or scaling change while it
/// is open. Screens are measured in pixels and windows in units of 1/96 inch, so each screen's area is divided by its own scaling.
/// </summary>
public static class ScreenFit
{
    public static void Apply(Window window)
    {
        if (window.Screens.Primary is { } screen)
        {
            var fitted = WindowFit.Fit(AreaOf(screen), window.Width, window.Height, window.MinWidth, window.MinHeight);
            (window.MinWidth, window.MinHeight) = (fitted.SmallestWidth, fitted.SmallestHeight);
            (window.Width, window.Height) = (fitted.Width, fitted.Height);
        }

        void ScreensChanged(object? sender, EventArgs e) => KeepOnItsScreen(window);

        window.Opened += ScreensChanged;
        window.Screens.Changed += ScreensChanged;
        window.Closed += (_, _) => window.Screens.Changed -= ScreensChanged;
    }

    /// <summary>The part of a screen windows may use, in the units of a window on it.</summary>
    private static UsableArea AreaOf(Screen screen) =>
        new(screen.WorkingArea.X / screen.Scaling, screen.WorkingArea.Y / screen.Scaling, screen.WorkingArea.Width / screen.Scaling, screen.WorkingArea.Height / screen.Scaling);

    /// <summary>Moves the window back onto its screen, shrinking it if it has to. One that is maximised is left to the system.</summary>
    private static void KeepOnItsScreen(Window window)
    {
        if (window.WindowState != WindowState.Normal || window.Screens.ScreenFromWindow(window) is not { } screen) return;

        var size = window.FrameSize ?? window.ClientSize;
        var current = new WindowPlacement(window.Position.X / screen.Scaling, window.Position.Y / screen.Scaling, size.Width, size.Height, window.MinWidth, window.MinHeight);
        var kept = WindowFit.KeepInside(AreaOf(screen), current);
        if (kept == current) return;

        (window.MinWidth, window.MinHeight) = (kept.SmallestWidth, kept.SmallestHeight);

        // The frame round what is drawn is the system's, and is kept: only what is inside it can be given a size.
        window.Width = kept.Width - (size.Width - window.ClientSize.Width);
        window.Height = kept.Height - (size.Height - window.ClientSize.Height);
        window.Position = new PixelPoint((int)Math.Round(kept.Left * screen.Scaling), (int)Math.Round(kept.Top * screen.Scaling));
    }
}
