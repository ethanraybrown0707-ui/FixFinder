using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Xunit;

namespace FixFinder.Gui.Tests;

/// <summary>Every item of the rail shows its page, however it is chosen and from wherever: the item marked is always the page on screen.</summary>
public class RailTests
{
    private static void Chosen(Rail rail, int item, string how)
    {
        var choice = rail.Items[item];
        switch (how)
        {
            case "a click":
                OpenWindow.Press(choice);
                break;
            case "a screen reader":
                ((ISelectionItemProvider)new RadioButtonAutomationPeer(choice).GetPattern(PatternInterface.SelectionItem)).Select();
                break;
            default:
                choice.IsChecked = true;
                break;
        }

        rail.Shows(item);
    }

    [Theory]
    [InlineData("a click")]
    [InlineData("a screen reader")]
    [InlineData("being marked")]
    public Task EveryPageIsReachedFromEveryOther(string how) => OpenWindow.WithAsync(window =>
    {
        var rail = new Rail(window);
        for (var from = 0; from < rail.Items.Length; from++)
            for (var to = 0; to < rail.Items.Length; to++)
            {
                Chosen(rail, from, "a click");
                Chosen(rail, to, how);
            }

        return Task.CompletedTask;
    });

    /// <summary>Nothing lies over an item of the rail: the middle of each is the item itself, at the window's own size and at a small one.</summary>
    [Theory]
    [InlineData(1440, 852)]
    [InlineData(1180, 680)]
    public Task AClickInTheMiddleOfAnItemReachesIt(double width, double height) => OpenWindow.WithAsync(async window =>
    {
        (window.Width, window.Height) = (width, height);
        await Task.Delay(200);
        foreach (var item in new Rail(window).Items)
        {
            var hit = window.InputHitTest(item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), window)) as DependencyObject;
            while (hit is not null && hit != item) hit = VisualTreeHelper.GetParent(hit);
            Assert.Same(item, hit);
        }
    });
}

/// <summary>The rail's six items and the page each shows, in one order.</summary>
internal sealed class Rail(MainWindow window)
{
    public RadioButton[] Items { get; } = [window.DashboardNav, window.AnalyseNav, window.FindingsNav, window.FixStudioNav, window.HistoryNav, window.SettingsNav];

    private readonly FrameworkElement[] _pages =
        [window.DashboardPage, window.AnalysePage, window.FindingsPage, window.FixStudioPage, window.HistoryPage, window.SettingsDestination];

    public const int Dashboard = 0;

    /// <summary>The page of this item is on screen, alone, and this item is the one marked.</summary>
    public void Shows(int item)
    {
        Assert.Equal([_pages[item].Name], _pages.Where(page => page.Visibility == Visibility.Visible).Select(page => page.Name));
        Assert.Equal([Items[item].Name], Items.Where(each => each.IsChecked == true).Select(each => each.Name));
    }
}
