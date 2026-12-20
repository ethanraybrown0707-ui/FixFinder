using FixFinder.Core.Display;

namespace FixFinder.Tests.Display;

public class PageScrollingTests
{
    [Theory]
    [InlineData("Up", ScrollDirection.Up)]
    [InlineData("Down", ScrollDirection.Down)]
    public void The_arrow_keys_scroll_a_step(string key, ScrollDirection direction) =>
        Assert.Equal(new PageScroll(direction, ScrollDistance.Step), PageScrolling.For(key, modifierHeld: false));

    [Theory]
    [InlineData("PageUp", ScrollDirection.Up)]
    [InlineData("Prior", ScrollDirection.Up)]
    [InlineData("PageDown", ScrollDirection.Down)]
    [InlineData("Next", ScrollDirection.Down)]
    public void Page_Up_and_Page_Down_scroll_a_screenful_by_either_of_their_names(string key, ScrollDirection direction) =>
        Assert.Equal(new PageScroll(direction, ScrollDistance.Screenful), PageScrolling.For(key, modifierHeld: false));

    [Theory]
    [InlineData("Home", ScrollDirection.Up)]
    [InlineData("End", ScrollDirection.Down)]
    public void Home_and_End_go_to_the_top_and_the_bottom(string key, ScrollDirection direction) =>
        Assert.Equal(new PageScroll(direction, ScrollDistance.ToTheEnd), PageScrolling.For(key, modifierHeld: false));

    [Theory]
    [InlineData("Up")]
    [InlineData("Down")]
    [InlineData("PageDown")]
    [InlineData("Home")]
    [InlineData("End")]
    public void A_key_pressed_with_Ctrl_Shift_or_Alt_keeps_what_else_it_does(string key) =>
        Assert.Null(PageScrolling.For(key, modifierHeld: true));

    [Theory]
    [InlineData("Left")]
    [InlineData("Right")]
    [InlineData("Space")]
    [InlineData("Tab")]
    [InlineData("Enter")]
    [InlineData("K")]
    public void Other_keys_scroll_nothing(string key) => Assert.Null(PageScrolling.For(key, modifierHeld: false));

    [Fact]
    public void A_press_steps_40_pixels_and_each_repeat_of_a_held_key_20()
    {
        Assert.Equal(40, PageScrolling.StepPixels(keyHeldDown: false));
        Assert.Equal(20, PageScrolling.StepPixels(keyHeldDown: true));
    }

    [Fact]
    public void A_held_key_moves_less_than_half_as_far_a_second_as_the_old_three_lines_a_repeat()
    {
        const int WindowsUsualRepeatsPerSecond = 30;
        const int OldPixelsPerRepeat = 3 * 16;

        Assert.True(PageScrolling.PixelsPerHeldRepeat * WindowsUsualRepeatsPerSecond < OldPixelsPerRepeat * WindowsUsualRepeatsPerSecond / 2.0);
    }

    [Fact]
    public void A_step_goes_on_from_where_the_page_is_already_gliding_to() =>
        Assert.Equal(160, PageScrolling.TargetAfter(offsetNow: 100, glidingTo: 140, ScrollDirection.Down, 20, scrollableHeight: 1000));

    [Fact]
    public void A_step_back_turns_from_where_the_page_is_now_not_where_it_was_going() =>
        Assert.Equal(80, PageScrolling.TargetAfter(offsetNow: 100, glidingTo: 140, ScrollDirection.Up, 20, scrollableHeight: 1000));

    [Theory]
    [InlineData(990, ScrollDirection.Down, 1000)]
    [InlineData(10, ScrollDirection.Up, 0)]
    public void A_step_stops_at_either_end(double offsetNow, ScrollDirection direction, double expected) =>
        Assert.Equal(expected, PageScrolling.TargetAfter(offsetNow, offsetNow, direction, 40, scrollableHeight: 1000));

    [Fact]
    public void A_page_with_nothing_more_to_show_stays_at_its_top() =>
        Assert.Equal(0, PageScrolling.TargetAfter(0, 0, ScrollDirection.Down, 40, scrollableHeight: 0));
}
