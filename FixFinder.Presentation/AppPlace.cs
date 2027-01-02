namespace FixFinder.Presentation;

/// <summary>Axiom's six destinations, in the rail: each the one home of what it holds, reachable the same way from everywhere.</summary>
public enum AppDestination
{
    Dashboard,
    Analyse,
    Findings,
    FixStudio,
    History,
    Settings,
}

/// <summary>
/// Every view a destination shows: its first one, or one of its others - each belonging to exactly one destination, so
/// nothing in Axiom has two homes.
/// </summary>
public enum AppPlace
{
    /// <summary>Where the programs analysed stand: their totals, the latest analysis, this computer and the accuracy measured.</summary>
    Dashboard,

    /// <summary>A program to analyse, how deep to go, how it runs, and the analysis as it goes.</summary>
    Analyse,

    /// <summary>The findings of the program open, or of every program analysed: the list, and the finding chosen in full.</summary>
    Findings,

    /// <summary>The program open itself: its measures, what the analysis said, its further analysis and its code.</summary>
    Program,

    /// <summary>The fix for the finding chosen: the code it changes, Apply and Undo, and how it was checked.</summary>
    Fix,

    /// <summary>Every recommended action, over every program analysed.</summary>
    Actions,

    /// <summary>One recommended action in full.</summary>
    Action,

    /// <summary>Every program analysed.</summary>
    Programs,

    /// <summary>Every analysis kept, and the report open exported.</summary>
    Reports,

    /// <summary>Two analyses of one program set side by side.</summary>
    Compare,

    /// <summary>How accurately Axiom finds the known mistakes of a benchmark dataset, run against run.</summary>
    Benchmarks,

    /// <summary>Every preference.</summary>
    Preferences,

    /// <summary>How to use Axiom, and its keyboard shortcuts.</summary>
    Help,
}

/// <summary>Which destination each view belongs to.</summary>
public static class AppPlaces
{
    public static AppDestination DestinationOf(this AppPlace place) => place switch
    {
        AppPlace.Dashboard => AppDestination.Dashboard,
        AppPlace.Analyse => AppDestination.Analyse,
        AppPlace.Findings or AppPlace.Program => AppDestination.Findings,
        AppPlace.Fix or AppPlace.Actions or AppPlace.Action => AppDestination.FixStudio,
        AppPlace.Programs or AppPlace.Reports or AppPlace.Compare or AppPlace.Benchmarks => AppDestination.History,
        _ => AppDestination.Settings,
    };

    /// <summary>A destination as the rail says it.</summary>
    public static string NameOf(this AppDestination destination) => destination == AppDestination.FixStudio ? "Fix Studio" : destination.ToString();

    /// <summary>A view as its tab and the search say it.</summary>
    public static string NameOf(this AppPlace place) => place switch
    {
        AppPlace.Fix => "This fix",
        AppPlace.Actions or AppPlace.Action => "Recommended actions",
        _ => place.ToString(),
    };

    /// <summary>The view a destination opens on when it is chosen in the rail.</summary>
    public static AppPlace FirstPlaceOf(this AppDestination destination) => destination switch
    {
        AppDestination.Dashboard => AppPlace.Dashboard,
        AppDestination.Analyse => AppPlace.Analyse,
        AppDestination.Findings => AppPlace.Findings,
        AppDestination.FixStudio => AppPlace.Fix,
        AppDestination.History => AppPlace.Programs,
        _ => AppPlace.Preferences,
    };
}
