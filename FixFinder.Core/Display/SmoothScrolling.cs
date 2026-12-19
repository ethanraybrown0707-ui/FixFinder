namespace FixFinder.Core.Display;

/// <summary>
/// How a page glides to where a key scrolled it rather than jumping there: each frame it covers the same share of the way still
/// left, so it starts briskly and slows as it arrives, and keys pressed again before it arrives - a held key's repeats - only
/// move where it is going, so it keeps one smooth motion.
/// </summary>
public static class SmoothScrolling
{
    /// <summary>
    /// The glide's time constant, in seconds: in this long it covers about two thirds of the way left, and in five times this
    /// it has all but arrived.
    /// </summary>
    public const double GlideSeconds = 0.08;

    /// <summary>
    /// The longest time one frame counts for. After a pause - a slow computer busy elsewhere - the glide goes on from where it
    /// was rather than leaping the whole way at once.
    /// </summary>
    public const double LongestFrameSeconds = 0.05;

    /// <summary>How close to where it is going the page counts as there, in pixels.</summary>
    public const double ArrivedWithinPixels = 0.5;

    /// <summary>Where a gliding page is one frame on.</summary>
    /// <param name="offsetNow">How far down the page is now, in pixels.</param>
    /// <param name="glidingTo">How far down it is going.</param>
    /// <param name="secondsSinceLastFrame">The time since the frame before; nothing moves in no time.</param>
    public static double NextOffset(double offsetNow, double glidingTo, double secondsSinceLastFrame)
    {
        if (secondsSinceLastFrame <= 0) return offsetNow;

        var frameSeconds = Math.Min(secondsSinceLastFrame, LongestFrameSeconds);
        var shareCovered = 1 - Math.Exp(-frameSeconds / GlideSeconds);
        var next = offsetNow + (glidingTo - offsetNow) * shareCovered;
        return Math.Abs(glidingTo - next) <= ArrivedWithinPixels ? glidingTo : next;
    }
}
