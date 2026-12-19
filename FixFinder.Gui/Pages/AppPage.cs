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

    /// <summary>
    /// One program's overview: its health, its size, its facts, its recommended actions and its code. Opened from Overview,
    /// Projects or an action.
    /// </summary>
    Project,

    /// <summary>One program's report: what its analysis found. Opened by an analysis, from Reports, from Issues or from the program's overview.</summary>
    ProjectReport,

    /// <summary>One action in full. Opened from Actions or from a program's page.</summary>
    Action,
}
