using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Gui.Pages;

/// <summary>A step of getting started, and the view it is done in.</summary>
public sealed record HelpStep(int Number, string Title, string Said, AppPlace Place);

/// <summary>A key to press, and what it does.</summary>
public sealed record HelpShortcut(string Keys, string Does);

/// <summary>A question, and its answer - each answer said from what Axiom's code does.</summary>
public sealed record HelpQuestion(string Question, string Answer)
{
    public bool IsOpen { get; set; }
}

/// <summary>Getting started, the keyboard shortcuts, and the questions people ask, answered from what the code does - searchable.</summary>
public partial class HelpPage : UserControl
{
    public HelpPage()
    {
        InitializeComponent();

        StepsList.ItemsSource = Steps;
        ShortcutsList.ItemsSource = Shortcuts;
        QuestionsList.ItemsSource = Questions;

        var version = typeof(HelpPage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        VersionText.Text = $"Axiom {version.Split('+')[0]}";
        VersionText.ToolTip = version;
    }

    /// <summary>Asks for a view to be shown: the one a step of getting started is done in.</summary>
    public event Action<AppPlace>? NavigateRequested;

    public static readonly IReadOnlyList<HelpStep> Steps =
    [
        new(1, "Analyse a program",
            "In Analyse, drop a file or a folder, choose one, clone a repository or paste code, and choose how deep the analysis goes. Its " +
            "progress is shown there as it runs: the lines read and analysed, its speed, the time left, its stages and the memory it uses.", AppPlace.Analyse),
        new(2, "Understand your results",
            "Findings lists every finding of the program open, with the one chosen in full beside the list: its cause, why it matters and why Axiom " +
            "thinks it. Its Program tab has the program's health, its size, what the analysis said and its code.", AppPlace.Findings),
        new(3, "Fix it",
            "Fix Studio shows the fix for the finding chosen - the code it changes, Apply and Undo, and how it was checked - and the recommended " +
            "actions, each one fix for every finding one rule made, listed by the health it would give back.", AppPlace.Fix),
        new(4, "Track improvements",
            "Analyse the program again after a fix: its findings say what is new, still there or fixed, and History's Reports compares any two analyses.", AppPlace.Reports),
    ];

    public static readonly IReadOnlyList<HelpShortcut> Shortcuts =
    [
        new("Ctrl+1 ... Ctrl+6", "Go to Dashboard, Analyse, Findings, Fix Studio, History or Settings"),
        new("Ctrl+O", "Open a file to analyse"),
        new("Ctrl+R", "Analyse the program open again"),
        new("Ctrl+E", "Export the report open as a web page"),
        new("Ctrl+K", "Search programs, files and findings"),
        new("Up / Down", "Scroll the page smoothly - hold to keep it moving"),
        new("Page Up / Page Down", "Scroll the page a screenful"),
        new("Home / End", "Go to the top or the bottom of the page"),
    ];

    public static readonly IReadOnlyList<HelpQuestion> Questions =
    [
        new("What is the health score?",
            "A number out of 100 for how healthy a program's code is: 100 when no problem is found, and less for each one. An error takes off 20 " +
            "points when Axiom is certain of it, 15 when it thinks it likely and 10 when it thinks it possible; a warning takes off 8, 6 or 4, and a " +
            "suggestion 2, 2 or 1. It never goes below 0, and efficiency findings take nothing off. The points are Axiom's own choice, not worked " +
            "out from any study of programs, so every report says what each kind of finding took off. Its bar is green from 80, amber from 60 and red below."),
        new("What is an action?",
            "One thing to do to a program: every finding one rule made - the same mistake wherever it is - together with any finding shown to follow " +
            "from one of them, as fixing that one fixes it too. Actions are listed by the health they would give back, then by impact, then by how " +
            "many findings they fix. Impact is the most severe of its findings - high for an error, medium for a warning, low for a suggestion - and " +
            "confidence is the least sure Axiom is of any of them."),
        new("How are an action's improvements worked out?",
            "Each is counted, not estimated. The health it gives back is the score without its findings less the score with them, if nothing else " +
            "changes. Its effort is the lines its fixes change, counted from each fix written as a change - a line replaced is one line - and is " +
            "\"not measured\" when none of its fixes is written as one. A fix shown to work was run in a copy of the program, and the failure stopped. " +
            "For the first fixes in the order the report lists their findings, the most severe first - 3, or 12 in Deep - the fix is made in a copy " +
            "and the file read again by the same checks, beside " +
            "a copy as it is: a problem found then that was not found before is one the fix brings, and a function whose McCabe complexity is " +
            "different is named with both counts. What calls the code its fixes change is listed too, as the code a change there could affect. " +
            "Reliability, maintenance cost, future risk and time are not measured, so Axiom does not say them."),
        new("What do Quick, Standard and Deep do?",
            $"Quick: {CheckLimits.Said(CheckDepth.Quick)}\n\nStandard: {CheckLimits.Said(CheckDepth.Standard)}\n\nDeep: {CheckLimits.Said(CheckDepth.Deep)}"),
        new("Where do the findings and fixes come from?",
            "There is no AI in Axiom. Every finding comes from a compiler, a run of the program, one of Axiom's own rules or an analysis of the code, " +
            "and says which. Every fix says where it came from: Axiom's own rule, the language's own suggestion, or - only when you press Search online " +
            "on a finding's fix in Fix Studio - an answer on GitHub or Stack Overflow, or a page of the official Python, Microsoft or Java documentation. A " +
            "finding also points to further reading in its language's documentation: the Python, Oracle Java, Microsoft Learn and Go documentation, " +
            "MDN Web Docs or cppreference. A recommended action, in Fix Studio, lists each of these with its link."),
        new("How is a fix checked?",
            "For the first findings in the report's order - 3, or 12 in Deep - Axiom's fix engine gathers every fix there is for the finding, makes " +
            "each an exact change to your file, and takes each through up to ten checks: the change fits the file, reads as its language, builds, " +
            "the problem is gone, your tests that passed still pass, Axiom's own tests and the inputs that broke it run again, the function's " +
            "contracts still hold, nothing new is found, and it prints what you said it should. Each is marked passed, failed, inconclusive or not " +
            "run - never a percentage. From them the fix is Verified against the available requirements, Validated against the available checks, " +
            "Inconclusive, Suggested or Rejected, shown under How this fix was checked with what it assumes and the other fixes considered. A " +
            "rejected fix is never applied with one click, and Undo last fix puts back every file the last applied fix wrote. Where the same " +
            "misspelt name is in more of your files, Apply it in all the files changes every one together, once that change was checked in a " +
            "copy of the whole program. For a C# compile error, the fixes Roslyn - the C# compiler - offers are among those checked."),
        new("How does Axiom check a large file?",
            $"A file of up to {FixFinder.Core.LocalFixes.SourceFile.LargestRead / 1048576} MB is read and checked whole, and its fixes are worked out like " +
            $"any other's. From {FixFinder.Core.LocalFixes.SourceFile.LargeFrom / 1048576} MB, its logic checks run several at a time, each given its own " +
            "time, and a check still reading when its time runs out is named in the report as not having finished. The values are followed through " +
            "the functions that hold a possible mistake first, and the report says how many of those were followed before the work allowed ran out. " +
            "How many checks run at once, the time each is given, the memory they share and the work allowed are set in Settings, under Large files. " +
            "A Java or Python file from the size set there for it - and any past " + $"{FixFinder.Core.LocalFixes.SourceFile.LargestRead / 1048576} MB - is read in parts: " +
            "every line of it, a part at a time, each cut between two members or statements so no function is split, with each finding at the file's own line, and " +
            "the report says what reading in parts cannot show. How many parts are read at once follows the pace chosen in Settings and the memory " +
            "free when the reading starts, and the report says which. A file in another language past that size is still built and run, but the " +
            "logic checks do not read it, and a note says so."),
        new("What is a benchmark?",
            "A dataset whose mistakes are already known - each listed in an answer key with its file, its line and its kind - checked by Axiom as " +
            "any program is. Each finding is paired with at most one known mistake in the same file, near its line: found when the finding is of a " +
            "kind that counts for that mistake, by place only when it is of another kind. Recall is the share of known mistakes found; precision is " +
            "worked out only over findings someone has reviewed, because a finding the key does not list may be a real mistake it missed - on a " +
            "dataset of programs known to be correct, every finding is a false positive. The fixes and the actions are measured apart, and an action " +
            "is never counted as a mistake found. History's Benchmarks runs a dataset and compares it with the run before it; each run is kept in " +
            "Axiom's data folder as JSON and as a web page, and the command axiom --benchmark does the same."),
        new("Does Axiom work on private repositories?",
            "Yes, when git on this computer can already reach them. Clone runs your own git, which uses your own credentials - its credential helper " +
            "or your SSH key - as it would if you cloned the repository yourself. git is told not to ask for a password at the terminal, and Axiom never " +
            "asks for, sees or keeps one. Only https and ssh addresses, and folders on this computer, are cloned. A folder already on this computer " +
            "needs no clone: choose it with Folder in Analyse."),
        new("Is my code sent anywhere?",
            "No. An analysis runs on this computer and sends nothing. Search online sends an error's normalised text - never your code, your file " +
            "paths or your machine name - and only when you press it; Clone downloads only the repository you typed; and restoring a project's " +
            "libraries, which is off unless chosen in Settings, downloads only what the project names. Axiom collects no usage data."),
        new("What does the history keep?",
            $"For each analysis: when, which program, how many errors, warnings and suggestions it found, its health score, its number of actions, " +
            $"its size, its mode, and a fingerprint of each finding - a hash of its rule, its file's name and its line's code, never the code. It keeps " +
            $"the last {CheckHistory.MostKept} analyses. The findings themselves are held only until Axiom closes, so a program analysed before is " +
            "listed with its counts, and analysed again for its findings. Saving the history can be turned off in Settings."),
    ];

    private void Step_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is AppPlace place) NavigateRequested?.Invoke(place);
    }

    /// <summary>Shows only the questions whose words or answer have every word typed, each opened; all of them, closed, when nothing is typed.</summary>
    private void HelpSearch_Changed(object sender, TextChangedEventArgs e)
    {
        var words = HelpSearchBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        HelpSearchHint.Visibility = HelpSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var shown = words.Length == 0
            ? Questions.Select(question => question with { IsOpen = false }).ToList()
            : Questions
                .Where(question => words.All(word => $"{question.Question} {question.Answer}".Contains(word, StringComparison.OrdinalIgnoreCase)))
                .Select(question => question with { IsOpen = true })
                .ToList();

        QuestionsList.ItemsSource = shown;
        NoAnswerText.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
