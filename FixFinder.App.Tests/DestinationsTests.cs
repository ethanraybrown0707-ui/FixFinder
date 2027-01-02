using System.Xml.Linq;
using FixFinder.Presentation;

namespace FixFinder.App.Tests;

/// <summary>
/// The window's layout, read from its views: exactly six destinations in the rail - Dashboard, Analyse, Findings, Fix Studio, History and
/// Settings - with each view in one of them, and one button for each thing a person can do.
/// </summary>
public sealed class DestinationsTests
{
    /// <summary>The window's folder in the repository the tests were built from: the first folder above them holding it.</summary>
    private static string WindowFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "FixFinder.App", "MainWindow.axaml")))
                return Path.Combine(folder.FullName, "FixFinder.App");
        throw new DirectoryNotFoundException("No FixFinder.App folder above " + AppContext.BaseDirectory);
    }

    /// <summary>What every button of the window and its views does, as each view writes it.</summary>
    private static List<(string View, string Does)> EveryButton()
    {
        var views = Directory.EnumerateFiles(WindowFolder(), "*.axaml", SearchOption.AllDirectories).Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        return
        [
            .. views.SelectMany(view => XDocument.Load(view).Descendants().Where(element => element.Name.LocalName == "Button")
                .Select(button => button.Attribute("Command")?.Value).OfType<string>()
                .Select(command => (Path.GetFileNameWithoutExtension(view), command.TrimEnd('}').Split(' ', '.')[^1]))),
        ];
    }

    [Fact]
    public void ThereAreSixDestinationsInTheirOrder()
    {
        Assert.Equal(["Dashboard", "Analyse", "Findings", "Fix Studio", "History", "Settings"], Enum.GetValues<AppDestination>().Select(destination => destination.NameOf()));
        Assert.Single(EveryButton(), button => button.Does == "GoTo" && button.View == "MainWindow");
    }

    [Theory]
    [InlineData("AnalyseView", "OpenFile")]
    [InlineData("AnalyseView", "OpenFolder")]
    [InlineData("AnalyseView", "StartClone")]
    [InlineData("AnalyseView", "AnalysePasted")]
    [InlineData("AnalyseView", "AnalyseAgain")]
    [InlineData("AnalyseView", "StopAnalysis")]
    [InlineData("FindingsView", "OpenInFixStudio")]
    [InlineData("FindingsView", "Ignore")]
    [InlineData("FixStudioView", "Apply")]
    [InlineData("FixStudioView", "ApplyEverywhere")]
    [InlineData("FixStudioView", "Undo")]
    [InlineData("FixStudioView", "SearchOnline")]
    [InlineData("FixStudioView", "Learn")]
    [InlineData("FixStudioView", "Fix")]
    [InlineData("ProgramView", "OpenLog")]
    [InlineData("SettingsView", "OpenDataFolder")]
    [InlineData("SettingsView", "ExportSettings")]
    [InlineData("SettingsView", "Reset")]
    public void EachThingToDoHasOneButtonInOnePlace(string view, string does)
    {
        // A benchmark's results folder is opened from Benchmarks, which is another folder than the one Analyse opens.
        Assert.Single(EveryButton(), button => button.Does == does && (button.View == view || does != "OpenFolder"));
        Assert.Contains((view, does), EveryButton());
    }

    [Fact]
    public void EachReportFormatHasOneButton() => Assert.Equal(3, EveryButton().Count(button => button == ("ReportsView", "Save")));
}
