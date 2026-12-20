using FixFinder.Core.Display;

namespace FixFinder.Tests.Display;

public class SmoothScrollingTests
{
    private const double SixtyFramesASecond = 1 / 60.0;

    /// <summary>Where a page gliding from <paramref name="offsetNow"/> to <paramref name="glidingTo"/> is after some frames, and the largest move any one frame made.</summary>
    private static (double Offset, double LargestFrameMove, int FramesToArrive) Glide(double offsetNow, double glidingTo, int frames, double frameSeconds)
    {
        var offset = offsetNow;
        var largestFrameMove = 0.0;
        var framesToArrive = -1;
        for (var frame = 1; frame <= frames; frame++)
        {
            var next = SmoothScrolling.NextOffset(offset, glidingTo, frameSeconds);
            largestFrameMove = Math.Max(largestFrameMove, Math.Abs(next - offset));
            offset = next;
            if (offset == glidingTo && framesToArrive < 0) framesToArrive = frame;
        }

        return (offset, largestFrameMove, framesToArrive);
    }

    [Fact]
    public void A_press_glides_its_40_pixels_over_several_frames_instead_of_jumping()
    {
        var (offset, largestFrameMove, framesToArrive) = Glide(0, 40, frames: 60, SixtyFramesASecond);

        Assert.Equal(40, offset);
        Assert.True(largestFrameMove < 10, $"one frame moved {largestFrameMove:0.0} pixels");
        Assert.InRange(framesToArrive, 10, 30);
    }

    [Fact]
    public void It_starts_briskly_and_slows_as_it_arrives()
    {
        var first = SmoothScrolling.NextOffset(0, 40, SixtyFramesASecond);
        var second = SmoothScrolling.NextOffset(first, 40, SixtyFramesASecond);

        Assert.True(first > second - first);
        Assert.True(second - first > 0);
    }

    [Theory]
    [InlineData(0, 40)]
    [InlineData(500, 120)]
    public void It_never_goes_past_where_it_is_going(double offsetNow, double glidingTo)
    {
        var offset = offsetNow;
        for (var frame = 0; frame < 120; frame++)
        {
            offset = SmoothScrolling.NextOffset(offset, glidingTo, SixtyFramesASecond);
            Assert.InRange(offset, Math.Min(offsetNow, glidingTo), Math.Max(offsetNow, glidingTo));
        }
    }

    [Fact]
    public void It_is_as_far_on_after_the_same_time_however_often_frames_are_drawn()
    {
        var atSixty = Glide(0, 400, frames: 6, SixtyFramesASecond).Offset;
        var atThirty = Glide(0, 400, frames: 3, 2 * SixtyFramesASecond).Offset;

        Assert.Equal(atSixty, atThirty, precision: 6);
    }

    [Fact]
    public void A_long_pause_counts_as_one_short_frame_rather_than_a_leap_the_whole_way()
    {
        var afterPause = SmoothScrolling.NextOffset(0, 1000, secondsSinceLastFrame: 2);
        var afterLongestFrame = SmoothScrolling.NextOffset(0, 1000, SmoothScrolling.LongestFrameSeconds);

        Assert.Equal(afterLongestFrame, afterPause);
        Assert.True(afterPause < 1000);
    }

    [Fact]
    public void Nothing_moves_in_no_time() => Assert.Equal(100, SmoothScrolling.NextOffset(100, 300, 0));

    [Fact]
    public void A_held_key_gives_one_steady_motion_of_small_moves()
    {
        const int FramesPerRepeat = 2;
        var offset = 0.0;
        var glidingTo = 0.0;
        var frameMoves = new List<double>();
        for (var repeat = 0; repeat < 30; repeat++)
        {
            glidingTo = PageScrolling.TargetAfter(offset, glidingTo, ScrollDirection.Down, PageScrolling.PixelsPerHeldRepeat, scrollableHeight: 100_000);
            for (var frame = 0; frame < FramesPerRepeat; frame++)
            {
                var next = SmoothScrolling.NextOffset(offset, glidingTo, SixtyFramesASecond);
                frameMoves.Add(next - offset);
                offset = next;
            }
        }

        var steadyMoves = frameMoves.Skip(20).ToList();
        Assert.All(steadyMoves, move => Assert.InRange(move, 5, 15));
        Assert.All(frameMoves, move => Assert.True(move >= 0));
    }
}
