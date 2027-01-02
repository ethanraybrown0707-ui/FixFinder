using System.Globalization;
using System.Runtime.InteropServices;

namespace FixFinder.Core.Analysis.ResourceBudgets;

/// <summary>
/// The memory no program is using at this moment, asked of the system itself. What .NET gives is what it saw when it last tidied its
/// own memory: all of the computer's until the first time, and out of date after.
/// </summary>
internal static class MemoryFree
{
    /// <summary>The bytes free now, or null where the system did not say.</summary>
    public static long? Now() => OperatingSystem.IsWindows() ? OnWindows() : OperatingSystem.IsMacOS() ? OnMacOS() : OnLinux();

    [StructLayout(LayoutKind.Sequential)]
    private struct Status
    {
        public uint Length;
        public uint PercentInUse;
        public ulong Installed;
        public ulong Free;
        public ulong PagingFileLimit;
        public ulong PagingFileFree;
        public ulong Addresses;
        public ulong AddressesFree;
        public ulong Reserved;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref Status status);

    private static long? OnWindows()
    {
        var status = new Status { Length = (uint)Marshal.SizeOf<Status>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.Free : null;
    }

    /// <summary>MemAvailable: what Linux reckons a program could be given without anything being moved to the disk.</summary>
    private static long? OnLinux()
    {
        try
        {
            return InMemInfo(File.ReadLines("/proc/meminfo"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static long? InMemInfo(IEnumerable<string> lines)
    {
        const string available = "MemAvailable:";
        var line = lines.FirstOrDefault(line => line.StartsWith(available, StringComparison.Ordinal));
        return line?[available.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var kilobytes, "kB"] &&
               long.TryParse(kilobytes, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number * 1024 : null;
    }

    [DllImport("libc", EntryPoint = "sysctlbyname")]
    private static extern int ReadSetting([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out long value, ref nint size, nint changeTo, nint changeSize);

    private static long? OnMacOS()
    {
        static long? Setting(string name)
        {
            nint size = sizeof(long);
            return ReadSetting(name, out var value, ref size, 0, 0) == 0 ? size == sizeof(int) ? (int)value : value : null;
        }

        // The percentage macOS's own memory_pressure gives as the whole system's free memory.
        return Setting("kern.memorystatus_level") is { } percent && Setting("hw.memsize") is { } installed ? installed / 100 * percent : null;
    }
}
