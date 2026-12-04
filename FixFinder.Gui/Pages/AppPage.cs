namespace FixFinder.Gui.Pages;

/// <summary>
/// The pages the sidebar goes to - every one of them reachable from every other - and the two opened from them: a
/// program's own page, and one action in full.
/// </summary>
public enum AppPage
{
    Overview,
    Projects,
    Actions,
    Issues,
    Reports,
    Settings,
    Help,

    /// <summary>One program: its health, its size, its code, its actions and its report. Opened from Overview, Projects, Reports or an action.</summary>
    Project,

    /// <summary>One action in full. Opened from Actions or from a program's page.</summary>
    Action,
}
