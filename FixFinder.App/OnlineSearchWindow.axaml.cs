using Avalonia.Controls;
using FixFinder.Presentation;

namespace FixFinder.App;

/// <summary>What a search online came back with, in a window of its own beside the finding it is about.</summary>
public partial class OnlineSearchWindow : Window
{
    public OnlineSearchWindow() => InitializeComponent();

    public OnlineSearchWindow(OnlineSearch search) : this()
    {
        DataContext = search;
        Opened += async (_, _) => await search.ShowFirstAsync();
    }
}
