using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FixFinder.Core.Display;

namespace FixFinder.Desktop;

/// <summary>
/// Lets the keyboard scroll a window's pages, wherever its focus is: Up and Down a few lines, Page Up and Page Down a
/// screenful, Home and End to the top and the bottom - see <see cref="PageScrolling"/>.
/// </summary>
/// <remarks>
/// WPF scrolls an area with those keys only while the focus is inside it, and there moves the focus from button to button
/// rather than scrolling, so after a click on the sidebar, or on nothing, they did nothing at all. Here they scroll before any
/// control sees them, except where the focus is in a control that uses them for itself - a text box moves its caret, a list,
/// a tree or a drop-down its choice, a slider its value and a menu its item - which keeps them. What scrolls is the
/// scrollable area the focus is in; when it is in none, the one under the pointer; and when that is none either, the largest
/// one on the page.
/// </remarks>
public static class KeyboardScrolling
{
    /// <summary>Makes the keys scroll the window's pages for as long as it is open.</summary>
    public static void Apply(Window window) => window.PreviewKeyDown += (_, pressed) => Scroll(window, pressed);

    private static void Scroll(Window window, KeyEventArgs pressed)
    {
        if (pressed.Handled) return;
        if (PageScrolling.For(pressed.Key.ToString(), Keyboard.Modifiers != ModifierKeys.None) is not { } scroll) return;

        var focused = Keyboard.FocusedElement as DependencyObject;
        if (focused is not null && KeepsTheKeys(focused)) return;
        if (AreaToScroll(window, focused) is not { } area) return;

        switch (scroll)
        {
            case { Distance: ScrollDistance.Lines, Direction: ScrollDirection.Up }:
                for (var line = 0; line < scroll.Lines; line++) area.LineUp();
                break;
            case { Distance: ScrollDistance.Lines, Direction: ScrollDirection.Down }:
                for (var line = 0; line < scroll.Lines; line++) area.LineDown();
                break;
            case { Distance: ScrollDistance.Screenful, Direction: ScrollDirection.Up }:
                area.PageUp();
                break;
            case { Distance: ScrollDistance.Screenful, Direction: ScrollDirection.Down }:
                area.PageDown();
                break;
            case { Distance: ScrollDistance.ToTheEnd, Direction: ScrollDirection.Up }:
                area.ScrollToTop();
                break;
            case { Distance: ScrollDistance.ToTheEnd, Direction: ScrollDirection.Down }:
                area.ScrollToBottom();
                break;
        }

        pressed.Handled = true;
    }

    /// <summary>Whether the focus is in a control that uses the scrolling keys for itself.</summary>
    private static bool KeepsTheKeys(DependencyObject focused)
    {
        for (var element = focused; element is not null; element = ParentOf(element))
            if (UsesTheKeys(element))
                return true;
        return false;
    }

    private static bool UsesTheKeys(DependencyObject element) =>
        element is TextBoxBase or PasswordBox or ComboBox or ListBox or TreeView or Slider or MenuBase or MenuItem or DataGrid
            or Calendar or DatePicker;

    /// <summary>The area the keys scroll: the one the focus is in, else the one under the pointer, else the page's largest.</summary>
    private static ScrollViewer? AreaToScroll(Window window, DependencyObject? focused) =>
        ScrollableAround(focused)
        ?? (Mouse.DirectlyOver is DependencyObject pointedAt && Window.GetWindow(pointedAt) == window ? ScrollableAround(pointedAt) : null)
        ?? LargestScrollable(window);

    /// <summary>The nearest area around an element that has something to scroll to.</summary>
    private static ScrollViewer? ScrollableAround(DependencyObject? start)
    {
        for (var element = start; element is not null; element = ParentOf(element))
            if (element is ScrollViewer area && CanScroll(area))
                return area;
        return null;
    }

    /// <summary>The largest area on screen in the window that has something to scroll to.</summary>
    private static ScrollViewer? LargestScrollable(Window window)
    {
        ScrollViewer? largest = null;
        var waiting = new Stack<DependencyObject>([window]);
        while (waiting.Count > 0)
        {
            var element = waiting.Pop();
            if (element is UIElement { IsVisible: false }) continue;
            if (element is ScrollViewer area && CanScroll(area) &&
                (largest is null || area.ActualWidth * area.ActualHeight > largest.ActualWidth * largest.ActualHeight))
                largest = area;

            for (var child = 0; child < VisualTreeHelper.GetChildrenCount(element); child++) waiting.Push(VisualTreeHelper.GetChild(element, child));
        }

        return largest;
    }

    /// <summary>
    /// Whether an area is on screen and has more than it shows - not the one inside a text box, list or tree, which scroll
    /// themselves as their caret or choice moves.
    /// </summary>
    private static bool CanScroll(ScrollViewer area) =>
        area.IsVisible && area.ScrollableHeight > 0 && !(area.TemplatedParent is DependencyObject owner && UsesTheKeys(owner));

    /// <summary>The element an element is drawn in - or, for one in a pop-up or not drawn itself, the one it belongs to.</summary>
    private static DependencyObject? ParentOf(DependencyObject element) =>
        (element is Visual or Visual3D ? VisualTreeHelper.GetParent(element) : null) ?? LogicalTreeHelper.GetParent(element);
}
