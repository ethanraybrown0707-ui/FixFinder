using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FixFinder.Core.Display;

namespace FixFinder.Desktop;

/// <summary>
/// Lets the keyboard scroll a window's pages, wherever its focus is: Up and Down a short step, Page Up and Page Down a
/// screenful, Home and End to the top and the bottom - see <see cref="PageScrolling"/> - each gliding there smoothly, as
/// <see cref="SmoothScrolling"/> works out, unless Windows' animation effects are switched off.
/// </summary>
/// <remarks>
/// WPF scrolls an area with those keys only while the focus is inside it, and there moves the focus from button to button
/// rather than scrolling, so after a click on the sidebar, or on nothing, they did nothing at all. Here they scroll before any
/// control sees them, except where the focus is in a control that uses them for itself - a text box moves its caret, a list,
/// a tree or a drop-down its choice, a slider its value and a menu its item - which keeps them. What scrolls is the
/// scrollable area the focus is in; when it is in none, the one under the pointer; and when that is none either, the largest
/// one on the page. A glide stops where it is when anything else may move the page - the mouse wheel, the scroll bar, a click,
/// or a key that does not scroll, such as Tab bringing a control into view - so it never pulls against them.
/// </remarks>
public static class KeyboardScrolling
{
    /// <summary>A page gliding: where this has put it, and where it is going.</summary>
    private sealed class Glide
    {
        /// <summary>How far down this has put the page.</summary>
        public double Offset;

        /// <summary>How far down the page is going.</summary>
        public double Target;

        /// <summary>Whether it is going to the bottom, which moves as a list fills in what it had only estimated.</summary>
        public bool ToTheBottom;
    }

    /// <summary>The pages gliding now, in every window; empty when nothing is.</summary>
    private static readonly Dictionary<ScrollViewer, Glide> Gliding = [];

    /// <summary>When the frame before was drawn, while anything glides.</summary>
    private static TimeSpan? _lastFrameDrawn;

    /// <summary>Makes the keys scroll the window's pages for as long as it is open.</summary>
    public static void Apply(Window window)
    {
        window.PreviewKeyDown += (_, pressed) => Scroll(window, pressed);
        window.PreviewMouseWheel += (_, _) => StopGliding(window);
        window.PreviewMouseDown += (_, _) => StopGliding(window);
        window.AddHandler(ScrollBar.ScrollEvent, new ScrollEventHandler((_, _) => StopGliding(window)), handledEventsToo: true);
        window.Closed += (_, _) => StopGliding(window);
    }

    private static void Scroll(Window window, KeyEventArgs pressed)
    {
        var scroll = pressed.Handled ? null : PageScrolling.For(pressed.Key.ToString(), Keyboard.Modifiers != ModifierKeys.None);
        var focused = Keyboard.FocusedElement as DependencyObject;
        var area = scroll is null || (focused is not null && KeepsTheKeys(focused)) ? null : AreaToScroll(window, focused);
        if (scroll is null || area is null)
        {
            StopGliding(window);
            return;
        }

        var glide = Gliding.TryGetValue(area, out var running)
            ? running
            : new Glide { Offset = area.VerticalOffset, Target = area.VerticalOffset };
        switch (scroll)
        {
            case { Distance: ScrollDistance.Step }:
                glide.ToTheBottom = false;
                glide.Target = PageScrolling.TargetAfter(glide.Offset, glide.Target, scroll.Direction,
                    PageScrolling.StepPixels(pressed.IsRepeat), area.ScrollableHeight);
                break;
            case { Distance: ScrollDistance.Screenful }:
                glide.ToTheBottom = false;
                glide.Target = PageScrolling.TargetAfter(glide.Offset, glide.Target, scroll.Direction, area.ViewportHeight, area.ScrollableHeight);
                break;
            case { Distance: ScrollDistance.ToTheEnd, Direction: ScrollDirection.Up }:
                glide.ToTheBottom = false;
                glide.Target = 0;
                break;
            case { Distance: ScrollDistance.ToTheEnd, Direction: ScrollDirection.Down }:
                glide.ToTheBottom = true;
                glide.Target = area.ScrollableHeight;
                break;
        }

        if (SystemParameters.ClientAreaAnimation) StartGliding(area, glide);
        else JumpTo(area, glide);
        pressed.Handled = true;
    }

    /// <summary>Scrolls straight to where a key sends the page, for someone who has switched Windows' animation effects off.</summary>
    private static void JumpTo(ScrollViewer area, Glide glide)
    {
        if (glide.ToTheBottom) area.ScrollToBottom();
        else area.ScrollToVerticalOffset(glide.Target);
    }

    private static void StartGliding(ScrollViewer area, Glide glide)
    {
        if (Gliding.Count == 0) CompositionTarget.Rendering += GlideOneFrame;
        Gliding[area] = glide;
    }

    /// <summary>
    /// Moves every gliding page one frame on, and stops each that has arrived or gone from view. A list may apply where it is
    /// put a frame late, and its length can change as it fills in what it had only estimated, so the glide goes by where it put
    /// the page, kept within the page's length now, rather than by where the list says it is.
    /// </summary>
    private static void GlideOneFrame(object? sender, EventArgs frameEvent)
    {
        var frameDrawn = ((RenderingEventArgs)frameEvent).RenderingTime;
        var secondsSinceLastFrame = _lastFrameDrawn is { } lastFrameDrawn ? (frameDrawn - lastFrameDrawn).TotalSeconds : 1 / 60.0;
        if (secondsSinceLastFrame <= 0) return;
        _lastFrameDrawn = frameDrawn;

        foreach (var (area, glide) in Gliding.ToList())
        {
            if (!area.IsVisible)
            {
                Gliding.Remove(area);
                continue;
            }

            var scrollableHeight = Math.Max(0, area.ScrollableHeight);
            glide.Target = glide.ToTheBottom ? scrollableHeight : Math.Clamp(glide.Target, 0, scrollableHeight);
            glide.Offset = SmoothScrolling.NextOffset(Math.Clamp(glide.Offset, 0, scrollableHeight), glide.Target, secondsSinceLastFrame);
            area.ScrollToVerticalOffset(glide.Offset);
            if (glide.Offset != glide.Target) continue;

            if (glide.ToTheBottom) area.ScrollToBottom();
            Gliding.Remove(area);
        }

        if (Gliding.Count == 0) StopFrames();
    }

    /// <summary>Stops every page gliding in a window, where it is, for something else that may move it.</summary>
    private static void StopGliding(Window window)
    {
        foreach (var area in Gliding.Keys.Where(area => Window.GetWindow(area) == window || Window.GetWindow(area) is null).ToList())
            Gliding.Remove(area);
        if (Gliding.Count == 0) StopFrames();
    }

    private static void StopFrames()
    {
        CompositionTarget.Rendering -= GlideOneFrame;
        _lastFrameDrawn = null;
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
