using System.Globalization;
using FixFinder.Core.Progress;
using Xunit;

namespace FixFinder.Tests.Progress;

/// <summary>A speed and a time left in words: a number only where one was measured.</summary>
public class PaceWordsTests
{
    public PaceWordsTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");

    private static ActivityNow With(PaceNow pace, CountedWork? work) =>
        new(1, ActivityState.Running, "a.py", "a.py", "Reading", TimeSpan.FromSeconds(40), 3, work, pace);

    private static readonly CountedWork Lines = new("Reading a.py in parts", "line", "lines", 10, 100);

    [Theory]
    [InlineData(1240.4, 130, "1,240 lines a second", "about 2 min 10 s")]
    [InlineData(3.24, 47, "3.2 lines a second", "about 45 s")]
    [InlineData(0.5, 7.4, "30 lines a minute", "about 7 s")]
    [InlineData(0.05, 1500, "3.0 lines a minute", "about 25 min")]
    [InlineData(12, 7500, "12 lines a second", "about 2 h 5 min")]
    [InlineData(12, 0.2, "12 lines a second", "under a second")]
    public void AMeasuredPaceIsSaidWithItsUnit(double aSecond, double left, string speed, string timeLeft)
    {
        var now = With(new PaceNow(PaceState.Measured, aSecond, TimeSpan.FromSeconds(left), TimeSpan.Zero), Lines);
        Assert.Equal(speed, PaceWords.Speed(now).Shown);
        Assert.Equal(timeLeft, PaceWords.TimeLeft(now).Shown);
    }

    [Theory]
    [InlineData(PaceState.Calculating, PaceWords.Calculating)]
    [InlineData(PaceState.Stalled, PaceWords.Unavailable)]
    [InlineData(PaceState.NotCounted, PaceWords.Unavailable)]
    public void WhatWasNotMeasuredIsSaidToBeSo(PaceState state, string shown)
    {
        var now = With(new PaceNow(state, null, null, TimeSpan.FromSeconds(31)), state == PaceState.NotCounted ? null : Lines);
        Assert.Equal(shown, PaceWords.Speed(now).Shown);
        Assert.Equal(shown, PaceWords.TimeLeft(now).Shown);
        Assert.DoesNotContain(PaceWords.Speed(now).Shown, char.IsDigit);
        Assert.NotEmpty(PaceWords.Speed(now).Why);
    }
}
