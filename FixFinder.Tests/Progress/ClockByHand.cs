namespace FixFinder.Tests.Progress;

/// <summary>A clock a test moves on itself, so a speed can be held against times that are known exactly.</summary>
internal sealed class ClockByHand : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Interlocked.Read(ref _ticks);
    public void Pass(double seconds) => Interlocked.Add(ref _ticks, TimeSpan.FromSeconds(seconds).Ticks);
}
