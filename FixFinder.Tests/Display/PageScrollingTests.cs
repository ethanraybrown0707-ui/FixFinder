using FixFinder.Core.Display;

namespace FixFinder.Tests.Display;

public class PageScrollingTests
{
    [Theory]
    [InlineData("Up", ScrollDirection.Up)]
    [InlineData("Down", ScrollDirection.Down)]
    public void The_arrow_keys_scroll_three_lines(string key, ScrollDirection direction)
    {
        var scroll = PageScrolling.For(key, modifierHeld: false);

        Assert.Equal(new PageScroll(direction, ScrollDistance.Lines, 3), scroll);
        Assert.Equal(3, PageScrolling.LinesPerArrowPress);
    }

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
}
