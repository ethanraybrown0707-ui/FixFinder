using Avalonia;
using Avalonia.Controls;
using FixFinder.Presentation;

namespace FixFinder.App.Views;

/// <summary>
/// Shows the view of one page at a time. A view is made the first time its page is shown and only hidden after that, so going back to a
/// page is quick and finds it as it was left: scrolled to the same place, with the same parts open.
/// </summary>
public sealed class PageOnScreen : Panel
{
    public static readonly StyledProperty<PageModel?> PageProperty = AvaloniaProperty.Register<PageOnScreen, PageModel?>(nameof(Page));

    public PageModel? Page { get => GetValue(PageProperty); set => SetValue(PageProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PageProperty || Page is not { } page) return;
        if (Children.All(view => view.DataContext != page))
        {
            var made = ViewOf(page);
            made.DataContext = page;
            Children.Add(made);
        }

        foreach (var view in Children) view.IsVisible = view.DataContext == page;
    }

    private static Control ViewOf(PageModel page) => page switch
    {
        DashboardPage => new DashboardView(),
        AnalysePage => new AnalyseView(),
        FindingsPage => new FindingsView(),
        ProgramPage => new ProgramView(),
        FixStudioPage => new FixStudioView(),
        ActionsPage => new ActionsView(),
        ProgramsPage => new ProgramsView(),
        ReportsPage => new ReportsView(),
        ComparePage => new CompareView(),
        BenchmarksPage => new BenchmarksView(),
        SettingsPage => new SettingsView(),
        HelpPage => new HelpView(),
        _ => throw new ArgumentOutOfRangeException(nameof(page), page, "No view is written for this page."),
    };
}
