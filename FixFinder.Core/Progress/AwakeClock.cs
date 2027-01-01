using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FixFinder.Core.Progress;

/// <summary>
/// A clock that only goes forward, whatever is done to the computer's time of day, and that stands still while the computer
/// sleeps - so an analysis left overnight on a laptop that slept is not said to have worked all night.
/// </summary>
/// <remarks>
/// Windows counts sleep in the clock <see cref="Stopwatch"/> reads, and leaves it out of its unbiased interrupt time. On Linux
/// and macOS <see cref="Stopwatch"/> reads a clock that leaves it out already.
/// </remarks>
public sealed class AwakeClock : TimeProvider
{
    public static AwakeClock Here { get; } = new();

    public override long TimestampFrequency => OperatingSystem.IsWindows() ? TimeSpan.TicksPerSecond : Stopwatch.Frequency;

    public override long GetTimestamp() =>
        OperatingSystem.IsWindows() && QueryUnbiasedInterruptTime(out var awake) ? (long)awake : Stopwatch.GetTimestamp();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);
}
