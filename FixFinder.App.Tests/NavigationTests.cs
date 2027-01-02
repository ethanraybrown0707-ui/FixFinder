using Avalonia;
using Avalonia.Input;
using FixFinder.Presentation;

namespace FixFinder.App.Tests;

/// <summary>Every destination shows its page, however it is chosen and from wherever: the item marked is always the page on screen.</summary>
public class NavigationTests
{
    private static readonly string[] Destinations = ["Dashboard", "Analyse", "Findings", "Fix Studio", "History", "Settings"];

    private static void Shows(MainWindow window, string destination)
    {
        Assert.Equal(destination, window.Reads("PageTitle"));
        Assert.Equal([destination], window.Shell.Rail.Append(window.Shell.SettingsItem).Where(item => item.IsShown).Select(item => item.Name));
        Assert.Equal([window.Shell.Page], window.PageShown.Children.Where(view => view.IsVisible).Select(view => view.DataContext));
    }

    [Theory]
    [InlineData(1280, 800)]
    [InlineData(860, 600)]
    public Task EveryPageIsReachedFromEveryOtherByAClick(double width, double height) => OpenWindow.WithAsync(async window =>
    {
        foreach (var from in Destinations)
            foreach (var to in Destinations)
            {
                await window.ClickAsync(from);
                Shows(window, from);
                await window.ClickAsync(to);
                Shows(window, to);
            }
    }, width, height);

    [Fact]
    public Task EveryPageIsReachedByItsNumber() => OpenWindow.WithAsync(async window =>
    {
        PhysicalKey[] numbers = [PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3, PhysicalKey.Digit4, PhysicalKey.Digit5, PhysicalKey.Digit6];
        var command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        foreach (var number in Enumerable.Range(0, numbers.Length).Reverse())
        {
            await window.PressAsync(numbers[number], command);
            Shows(window, Destinations[number]);
        }
    });

    [Fact]
    public Task EveryViewInsideADestinationIsReachedByItsTab() => OpenWindow.WithAsync(async window =>
    {
        foreach (var destination in Destinations)
        {
            await window.ClickAsync(destination);
            foreach (var tab in window.Shell.Tabs.Where(_ => window.Shell.HasTabs).Select(tab => tab.Place).ToList())
            {
                await window.ClickAsync($"{tab}Tab");
                Assert.Equal(tab, window.Shell.Place);
                Shows(window, destination);
            }
        }
    });
}
