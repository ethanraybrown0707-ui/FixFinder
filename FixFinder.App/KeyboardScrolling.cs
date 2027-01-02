using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using FixFinder.Core.Display;

namespace FixFinder.App;

/// <summary>
/// Lets the keyboard scroll a window's pages, wherever its focus is: Up and Down a short step, Page Up and Page Down a screenful, Home
/// and End to the top and the bottom - see <see cref="PageScrolling"/> - each gliding there smoothly, as <see cref="SmoothScrolling"/>
/// works out, unless the system's animation effects are switched off.
/// </summary>
/// <remarks>
/// They scroll before any control sees the keys, except where the focus is in a control that uses them for itself: a text box moves its
/// caret, a list its choice and a slider its value. What scrolls is the area the focus is in; when it is in none, the one under the
/// pointer; and when that is none either, the largest one on the page. A glide stops where it is when anything else may move the page.
/// </remarks>
public sealed class KeyboardScrolling
{
    /// <summary>The keys that move a page, as <see cref="PageScrolling"/> names them.</summary>
    private static readonly Key[] ScrollingKeys = [Key.Up, Key.Down, Key.PageUp, Key.PageDown, Key.Home, Key.End];

    private readonly Window _window;

    /// <summary>The area gliding, or null when nothing is.</summary>
    private ScrollViewer? _area;

    /// <summary>How far down this has put the page, and how far down it is going.</summary>
    private double _offset;
    private double _target;

    /// <summary>Whether it is going to the bottom, which moves as a list fills in what it had only estimated.</summary>
    private bool _isGoingToTheBottom;

    private bool _isAskingForFrames;
    private TimeSpan? _lastFrameDrawn;
    private Key? _held;

    private KeyboardScrolling(Window window) => _window = window;

    /// <summary>Makes the keys scroll the window's pages for as long as it is open.</summary>
    public static void Apply(Window window)
    {
        var scrolling = new KeyboardScrolling(window);
        window.AddHandler(InputElement.KeyDownEvent, (_, pressed) => scrolling.Scroll(pressed), RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.KeyUpEvent, (_, _) => scrolling._held = null, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => scrolling.Stop(), RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerPressedEvent, (_, _) => scrolling.Stop(), RoutingStrategies.Tunnel);
        window.Closed += (_, _) => scrolling.Stop();
    }

    private void Scroll(KeyEventArgs pressed)
    {
        var isHeldDown = _held == pressed.Key;
        _held = pressed.Key;
        var scroll = pressed.Handled || !ScrollingKeys.Contains(pressed.Key) ? null : PageScrolling.For(pressed.Key.ToString(), pressed.KeyModifiers != KeyModifiers.None);
        var focused = _window.FocusManager?.GetFocusedElement() as Visual;
        var area = scroll is null || KeepsTheKeys(focused) ? null : AreaToScroll(focused);
        if (scroll is null || area is null)
        {
            Stop();
            return;
        }

        if (_area != area) (_area, _offset, _target) = (area, area.Offset.Y, area.Offset.Y);
        _isGoingToTheBottom = scroll is { Distance: ScrollDistance.ToTheEnd, Direction: ScrollDirection.Down };
        _target = scroll.Distance switch
        {
            ScrollDistance.Step => PageScrolling.TargetAfter(_offset, _target, scroll.Direction, PageScrolling.StepPixels(isHeldDown), HeightToScroll(area)),
            ScrollDistance.Screenful => PageScrolling.TargetAfter(_offset, _target, scroll.Direction, area.Viewport.Height, HeightToScroll(area)),
            _ => _isGoingToTheBottom ? HeightToScroll(area) : 0,
        };
        pressed.Handled = true;

        if (Motion.IsWanted) AskForAFrame();
        else
        {
            PutAt(area, _target);
            Stop();
        }
    }

    private static double HeightToScroll(ScrollViewer area) => Math.Max(0, area.Extent.Height - area.Viewport.Height);

    private static void PutAt(ScrollViewer area, double down) => area.Offset = area.Offset.WithY(down);

    private void AskForAFrame()
    {
        if (_isAskingForFrames) return;
        _isAskingForFrames = true;
        _window.RequestAnimationFrame(GlideOneFrame);
    }

    /// <summary>
    /// Moves the page one frame on, and stops when it has arrived or gone from view. A list's length can change as it fills in what it
    /// had only estimated, so the glide goes by where it put the page, kept within the page's length now.
    /// </summary>
    private void GlideOneFrame(TimeSpan frameDrawn)
    {
        _isAskingForFrames = false;
        if (_area is not { IsEffectivelyVisible: true } area)
        {
            Stop();
            return;
        }

        var secondsSinceLastFrame = _lastFrameDrawn is { } last ? (frameDrawn - last).TotalSeconds : 1 / 60.0;
        _lastFrameDrawn = frameDrawn;
        if (secondsSinceLastFrame > 0)
        {
            var height = HeightToScroll(area);
            _target = _isGoingToTheBottom ? height : Math.Clamp(_target, 0, height);
            _offset = SmoothScrolling.NextOffset(Math.Clamp(_offset, 0, height), _target, secondsSinceLastFrame);
            PutAt(area, _offset);
            if (_offset == _target)
            {
                Stop();
                return;
            }
        }

        AskForAFrame();
    }

    /// <summary>Leaves the page where it is, for something else that may move it.</summary>
    private void Stop()
    {
        _area = null;
        _lastFrameDrawn = null;
    }

    private static bool KeepsTheKeys(Visual? focused) => Around(focused).Any(UsesTheKeys);

    private static bool UsesTheKeys(Visual element) => element is TextBox or ComboBox or ListBox or TreeView or Slider or MenuBase or MenuItem;

    private ScrollViewer? AreaToScroll(Visual? focused) =>
        ScrollableAround(focused)
        ?? ScrollableAround(_window.GetVisualDescendants().OfType<InputElement>().LastOrDefault(element => element.IsPointerOver))
        ?? _window.GetVisualDescendants().OfType<ScrollViewer>().Where(CanScroll).MaxBy(area => area.Bounds.Width * area.Bounds.Height);

    private static ScrollViewer? ScrollableAround(Visual? start) => Around(start).OfType<ScrollViewer>().FirstOrDefault(CanScroll);

    /// <summary>Whether an area is on screen and has more than it shows: not the one inside a text box or a list, which scroll themselves.</summary>
    private static bool CanScroll(ScrollViewer area) =>
        area.IsEffectivelyVisible && HeightToScroll(area) > 0 && !(area.TemplatedParent is Visual owner && UsesTheKeys(owner));

    /// <summary>An element and everything it is drawn in up to the window, or belongs to where it is in a pop-up of its own.</summary>
    private static IEnumerable<Visual> Around(Visual? start)
    {
        for (var element = start; element is not null and not Window; element = element.GetVisualParent() ?? (element as ILogical)?.LogicalParent as Visual) yield return element;
    }
}
