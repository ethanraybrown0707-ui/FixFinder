namespace FixFinder.Core.Display;

/// <summary>Which way a key scrolls a page.</summary>
public enum ScrollDirection
{
    Up,
    Down,
}

/// <summary>How far a key scrolls a page: a few lines, a screenful, or all the way to one end.</summary>
public enum ScrollDistance
{
    Lines,
    Screenful,
    ToTheEnd,
}

/// <summary>One press of a key that scrolls: which way, how far, and - for lines - how many.</summary>
public sealed record PageScroll(ScrollDirection Direction, ScrollDistance Distance, int Lines = 0);

/// <summary>
/// The keys that scroll a page, as they do in a web browser: Up and Down three lines, Page Up and Page Down a screenful, and
/// Home and End to the top and the bottom. Only a key pressed on its own scrolls; with Ctrl, Shift or Alt held it keeps
/// whatever else it does.
/// </summary>
public static class PageScrolling
{
    /// <summary>
    /// The lines one press of Up or Down scrolls: three, of 16 pixels each in a window - as far as one notch of a mouse wheel
    /// goes with Windows' usual setting.
    /// </summary>
    public const int LinesPerArrowPress = 3;

    /// <summary>What a key scrolls, or null for a key that does not scroll a page.</summary>
    /// <param name="key">
    /// The key's name as WPF gives it. Page Up and Page Down each have two names there - PageUp and Prior, PageDown and Next -
    /// and either may be the one given.
    /// </param>
    /// <param name="modifierHeld">Whether Ctrl, Shift, Alt or the Windows key was held with it.</param>
    public static PageScroll? For(string key, bool modifierHeld) => modifierHeld ? null : key switch
    {
        "Up" => new PageScroll(ScrollDirection.Up, ScrollDistance.Lines, LinesPerArrowPress),
        "Down" => new PageScroll(ScrollDirection.Down, ScrollDistance.Lines, LinesPerArrowPress),
        "PageUp" or "Prior" => new PageScroll(ScrollDirection.Up, ScrollDistance.Screenful),
        "PageDown" or "Next" => new PageScroll(ScrollDirection.Down, ScrollDistance.Screenful),
        "Home" => new PageScroll(ScrollDirection.Up, ScrollDistance.ToTheEnd),
        "End" => new PageScroll(ScrollDirection.Down, ScrollDistance.ToTheEnd),
        _ => null,
    };
}
