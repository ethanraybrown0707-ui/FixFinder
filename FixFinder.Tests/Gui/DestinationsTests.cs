using System.Xml.Linq;
using Xunit;

namespace FixFinder.Tests.Gui;

/// <summary>
/// The window's layout, read from its XAML: exactly six destinations in the rail - Dashboard, Analyse, Findings, Fix Studio,
/// History and Settings - each feature with one home and one way to it, and none of the old pages' second ways left.
/// </summary>
public sealed class DestinationsTests
{
    /// <summary>The repository the tests were built from: the first folder above them holding FixFinder.Gui.</summary>
    private static string GuiFolder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "FixFinder.Gui", "MainWindow.xaml")))
                return Path.Combine(folder.FullName, "FixFinder.Gui");
        throw new DirectoryNotFoundException("No FixFinder.Gui folder above " + AppContext.BaseDirectory);
    }

    /// <summary>Every element of the window and of the views it holds, from their XAML.</summary>
    private static IReadOnlyList<XElement> EveryElement()
    {
        var gui = GuiFolder();
        var layouts = new[] { Path.Combine(gui, "MainWindow.xaml") }.Concat(Directory.EnumerateFiles(Path.Combine(gui, "Pages"), "*.xaml"));
        return [.. layouts.SelectMany(layout => XDocument.Load(layout).Descendants())];
    }

    private static string? Attribute(XElement element, string name) => element.Attribute(name)?.Value;

    [Fact]
    public void TheRailHasExactlySixDestinationsInTheirOrder()
    {
        var railItems = EveryElement().Where(element => Attribute(element, "GroupName") == "Destinations").ToList();

        Assert.All(railItems, item => Assert.Equal("Nav_Click", Attribute(item, "Click")));

        // Marked by a screen reader or a key, an item is not clicked, and shows its page all the same.
        Assert.All(railItems, item => Assert.Equal("Nav_Checked", Attribute(item, "Checked")));
        Assert.Equal(["Dashboard", "Analyse", "Findings", "FixStudio", "History", "Settings"],
            railItems.Select(item => Attribute(item, "Tag")).OrderBy(tag => tag == "Settings" ? 1 : 0).ToList());
        Assert.Equal(6, EveryElement().Count(element => Attribute(element, "Click") == "Nav_Click"));
    }

    /// <summary>
    /// The features that once had two or more ways to them, by the handler of the control that does each - Choose another
    /// file and Re-analyse used the same handlers as Choose a file and Analyse again, so one control each is left.
    /// </summary>
    [Theory]
    [InlineData("ChooseFileButton_Click")]
    [InlineData("ChooseFolderButton_Click")]
    [InlineData("PasteCodeButton_Click")]
    [InlineData("CloneButton_Click")]
    [InlineData("CheckAgainButton_Click")]
    [InlineData("StopButton_Click")]
    [InlineData("CopyReport_Click")]
    [InlineData("OpenLogButton_Click")]
    [InlineData("OpenDataFolder_Click")]
    [InlineData("SearchOnline_Click")]
    [InlineData("UndoFix_Click")]
    [InlineData("OpenInFixStudio_Click")]
    public void AFeatureThatHadTwoWaysToItHasOne(string handler)
    {
        Assert.Equal(1, EveryElement().Count(element => Attribute(element, "Click") == handler));
    }

    [Fact]
    public void EachExportFormatHasOneButton()
    {
        var formats = EveryElement().Where(element => Attribute(element, "Click") == "Export_Click").Select(element => Attribute(element, "Tag")).ToList();

        Assert.Equal(["Json", "Pdf", "WebPage"], formats.Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public void TheDepthAndLearnOrFixAreEachChosenInOnePlace()
    {
        var depthChoices = EveryElement().Where(element => Attribute(element, "Checked") == "DepthChoice_Checked").ToList();
        var modeChoices = EveryElement().Where(element => Attribute(element, "Checked") == "Mode_Checked").ToList();

        Assert.Equal(["Quick", "Standard", "Deep"], depthChoices.Select(choice => Attribute(choice, "Tag")).ToList());
        Assert.Single(depthChoices.Select(choice => Attribute(choice, "GroupName")).Distinct());
        Assert.Equal(2, modeChoices.Count);
        Assert.Single(modeChoices.Select(choice => Attribute(choice, "GroupName")).Distinct());
        Assert.DoesNotContain(EveryElement(), element => Attribute(element, "SelectionChanged") is "Depth_Changed" or "Mode_Changed");
    }

    /// <summary>The old pages' second ways to a feature - the More menu, a program page's own actions and its New analysis - are gone.</summary>
    [Theory]
    [InlineData("MoreButton_Click")]
    [InlineData("OpenFileMenu_Click")]
    [InlineData("ExportMenu_Click")]
    [InlineData("ViewAllProjects_Click")]
    [InlineData("BackToProjects_Click")]
    [InlineData("ProjectAction_Click")]
    [InlineData("ViewProjectActions_Click")]
    [InlineData("NewAnalysis_Click")]
    [InlineData("SaveReportButton_Click")]
    [InlineData("CopyReportButton_Click")]
    public void AnOldSecondWayIsGone(string handler)
    {
        Assert.DoesNotContain(EveryElement(), element => element.Attributes().Any(attribute => attribute.Value == handler));
    }
}
