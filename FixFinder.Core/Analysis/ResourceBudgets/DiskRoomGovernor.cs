namespace FixFinder.Core.Analysis.ResourceBudgets;

/// <summary>The room on the disk Axiom's temporary files are on.</summary>
public sealed record DiskNow(long TotalBytes, long FreeBytes)
{
    /// <summary>The disk a folder is on, or nothing of it where the system does not say: a total of 0.</summary>
    public static DiskNow Read(string folder)
    {
        try
        {
            // On Linux and macOS a folder names the disk it is on; on Windows the drive at its start does.
            var drive = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(folder))! : folder);
            return new DiskNow(drive.TotalSize, drive.AvailableFreeSpace);
        }
        catch (Exception unknown) when (unknown is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new DiskNow(0, 0);
        }
    }
}

/// <summary>
/// How many runs of a file's parts the room on the disk allows: as many as were planned while there is plenty, one at a time once what
/// is left over falls to what the computer itself needs, and none while the next run's own files would not fit. A reading then waits, and
/// goes on by itself when there is room again.
/// </summary>
public sealed class DiskRoomGovernor(Func<DiskNow> read)
{
    private const long Megabyte = 1024 * 1024;

    /// <summary>How often a reading that waits looks at the disk again.</summary>
    public static readonly TimeSpan LookedAtEvery = TimeSpan.FromSeconds(2);

    /// <summary>How many times the reading waited for room.</summary>
    public int TimesPaused { get; private set; }

    /// <summary>Whether it ever read fewer parts at once for want of room.</summary>
    public bool OneAtATime { get; private set; }

    /// <summary>The least room it saw, in bytes; null until the disk has been read.</summary>
    public long? LeastFreeSeen { get; private set; }

    /// <summary>The room left alone for the system and every other program: a hundredth of the disk, between 200 MB and 1 GB.</summary>
    public static long LeftAlone(long totalBytes) => Math.Clamp(totalBytes / 100, 200 * Megabyte, 1024 * Megabyte);

    /// <summary>The most runs at once the disk has room for, each writing so many bytes: none when not even one fits. A disk that cannot be read allows any number.</summary>
    public int AllowedNow(long bytesOneRunWrites)
    {
        var disk = read();
        if (disk.TotalBytes <= 0) return int.MaxValue;

        LeastFreeSeen = Math.Min(LeastFreeSeen ?? long.MaxValue, disk.FreeBytes);
        if (disk.FreeBytes < bytesOneRunWrites) return 0;
        if (disk.FreeBytes - LeftAlone(disk.TotalBytes) >= bytesOneRunWrites) return int.MaxValue;

        OneAtATime = true;
        return 1;
    }

    /// <summary>Waits until the disk has room for one run, saying once that it waits and what for.</summary>
    public async Task WaitForRoomAsync(long bytesOneRunWrites, Action<string>? say, CancellationToken stop, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        if (AllowedNow(bytesOneRunWrites) > 0) return;

        TimesPaused++;
        say?.Invoke($"Paused: {InMegabytes(read().FreeBytes)} MB is free on the disk Axiom works on, and the next parts need {InMegabytes(bytesOneRunWrites)} MB. " +
                    "The analysis goes on by itself once there is room.");
        do await (wait ?? Task.Delay)(LookedAtEvery, stop);
        while (AllowedNow(bytesOneRunWrites) == 0);
    }

    /// <summary>What it did, for the report: nothing when there was room throughout.</summary>
    public string Said() =>
        !OneAtATime && TimesPaused == 0 ? ""
            : $"the disk was nearly full, with as little as {InMegabytes(LeastFreeSeen ?? 0)} MB free, so parts were read one run at a time" +
              (TimesPaused == 0 ? "" : $", and the analysis waited for room {(TimesPaused == 1 ? "once" : $"{TimesPaused} times")}");

    private static string InMegabytes(long bytes) => (bytes / Megabyte).ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
