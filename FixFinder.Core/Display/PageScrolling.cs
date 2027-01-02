namespace FixFinder.Core.Display;

/// <summary>Which way a key scrolls a page.</summary>
public enum ScrollDirection
{
    Up,
    Down,
}

/// <summary>How far a key scrolls a page: a short step, a screenful, or all the way to one end.</summary>
public enum ScrollDistance
{
    Step,
    Screenful,
    ToTheEnd,
}

/// <summary>One press of a key that scrolls: which way, and how far.</summary>
public sealed record PageScroll(ScrollDirection Direction, ScrollDistance Distance);

/// <summary>
/// The keys that scroll a page, as they do in a web browser: Up and Down a short step, Page Up and Page Down a screenful, and
/// Home and End to the top and the bottom. Only a key pressed on its own scrolls; with Ctrl, Shift or Alt held it keeps
/// whatever else it does.
/// </summary>
public static class PageScrolling
{
    /// <summary>The pixels one press of Up or Down scrolls - a little less than one notch of a mouse wheel, 48 with Windows' usual setting.</summary>
    public const double PixelsPerPress = 40;

    /// <summary>
    /// The pixels each repeat of Up or Down adds while the key is held down: half a press, so a held key moves the page about
    /// 600 pixels a second at Windows' usual repeat rate of about 30 a second, rather than racing away.
    /// </summary>
    public const double PixelsPerHeldRepeat = 20;

    /// <summary>What a key scrolls, or null for a key that does not scroll a page.</summary>
    /// <param name="key">
    /// The key's name as the window gives it. Page Up and Page Down each have two names there - PageUp and Prior, PageDown and Next -
    /// and either may be the one given.
    /// </param>
    /// <param name="modifierHeld">Whether Ctrl, Shift, Alt or the Windows key was held with it.</param>
    public static PageScroll? For(string key, bool modifierHeld) => modifierHeld ? null : key switch
    {
        "Up" => new PageScroll(ScrollDirection.Up, ScrollDistance.Step),
        "Down" => new PageScroll(ScrollDirection.Down, ScrollDistance.Step),
        "PageUp" or "Prior" => new PageScroll(ScrollDirection.Up, ScrollDistance.Screenful),
        "PageDown" or "Next" => new PageScroll(ScrollDirection.Down, ScrollDistance.Screenful),
        "Home" => new PageScroll(ScrollDirection.Up, ScrollDistance.ToTheEnd),
        "End" => new PageScroll(ScrollDirection.Down, ScrollDistance.ToTheEnd),
        _ => null,
    };

    /// <summary>The pixels a step of Up or Down scrolls: a press's, or a held key's repeat's.</summary>
    public static double StepPixels(bool keyHeldDown) => keyHeldDown ? PixelsPerHeldRepeat : PixelsPerPress;

    /// <summary>
    /// Where a step or a screenful scrolls to from the place a page is already gliding towards - or, when it turns back, from
    /// where the page is now, so pressing Up while the page still glides down turns it straight round.
    /// </summary>
    /// <param name="offsetNow">How far down the page is now, in pixels.</param>
    /// <param name="glidingTo">How far down the page is gliding to; the same as <paramref name="offsetNow"/> when it is still.</param>
    /// <param name="direction">The way to scroll.</param>
    /// <param name="pixels">How far.</param>
    /// <param name="scrollableHeight">How far down the page can go.</param>
    public static double TargetAfter(double offsetNow, double glidingTo, ScrollDirection direction, double pixels, double scrollableHeight)
    {
        var goingDown = direction == ScrollDirection.Down;
        var turningBack = goingDown ? glidingTo < offsetNow : glidingTo > offsetNow;
        var from = turningBack ? offsetNow : glidingTo;
        return Math.Clamp(from + (goingDown ? pixels : -pixels), 0, Math.Max(0, scrollableHeight));
    }
}
