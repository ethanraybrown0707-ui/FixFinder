using System.Globalization;

namespace FixFinder.Core.Progress;

/// <summary>
/// An analysis's speed and time left as they are shown, each with why it is what it is: measured, still being worked out, or
/// not available - never a number that was not measured.
/// </summary>
public static class PaceWords
{
    public const string Calculating = "Calculating…";
    public const string Unavailable = "Unavailable";

    /// <summary>The speed of the step under way: "1,240 functions a second", and what it was measured from.</summary>
    public static (string Shown, string Why) Speed(ActivityNow now) => Of(now, pace => pace.ASecond, aSecond => (Said(aSecond, now.Work!),
        $"{Capitalised(now.Work!.Many)} finished over the time they took, lately. Another step counts other things, and has a speed of its own."));

    /// <summary>How long the step under way has left: "about 2 min 10 s", and what that rests on.</summary>
    public static (string Shown, string Why) TimeLeft(ActivityNow now) => Of(now, pace => pace.Left?.TotalSeconds, seconds => (Left(TimeSpan.FromSeconds(seconds)),
        $"An estimate for this step alone: the {now.Work!.Many} it has left, at the speed measured lately. The steps after it are not in it."));

    private static (string Shown, string Why) Of(ActivityNow now, Func<PaceNow, double?> wanted, Func<double, (string Shown, string Why)> said) => now.Pace.State switch
    {
        PaceState.Measured when now.Work is not null && wanted(now.Pace) is { } value => said(value),
        PaceState.Calculating => (Calculating, "Too little of this step is finished to measure yet."),
        PaceState.Stalled => (Unavailable, $"Nothing of this step has finished for {Exactly(now.Pace.SinceTheLast)}, much longer than before, so what was measured no longer says when it will end."),
        _ => (Unavailable, "This step cannot say how much of it is done, so it has no speed or time left to measure."),
    };

    /// <summary>A speed in the unit that reads best: each second, or each minute where less than one finishes a second.</summary>
    private static string Said(double aSecond, CountedWork work)
    {
        var (rate, each) = aSecond >= 1 ? (aSecond, "second") : (aSecond * 60, "minute");
        var number = rate.ToString(rate >= 10 ? "N0" : "N1", CultureInfo.CurrentCulture);
        return $"{number} {work.Many} a {each}";
    }

    /// <summary>Rounded the more, the longer it is: to 5 seconds past half a minute, to 10 past a minute, to a minute past ten.</summary>
    private static string Left(TimeSpan left)
    {
        if (left < TimeSpan.FromSeconds(1)) return "under a second";
        var roundedTo = left.TotalSeconds switch { < 30 => 1, < 60 => 5, < 600 => 10, _ => 60 };
        return "about " + Exactly(TimeSpan.FromSeconds(Math.Round(left.TotalSeconds / roundedTo) * roundedTo));
    }

    private static string Exactly(TimeSpan time) =>
        time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes} min"
        : time.TotalMinutes >= 10 ? $"{(int)time.TotalMinutes} min"
        : time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes} min {time.Seconds} s"
        : $"{(int)time.TotalSeconds} s";

    private static string Capitalised(string word) => char.ToUpperInvariant(word[0]) + word[1..];
}
