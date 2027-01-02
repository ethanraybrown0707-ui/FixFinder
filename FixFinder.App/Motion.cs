using System.Runtime.InteropServices;

namespace FixFinder.App;

/// <summary>Whether the person wants things on screen to move.</summary>
public static class Motion
{
    private const uint AnimationsInWindows = 0x1042;

    /// <summary>Windows says so in its accessibility settings. Linux and macOS are not asked, and are taken to.</summary>
    public static bool IsWanted
    {
        get
        {
            if (!OperatingSystem.IsWindows()) return true;
            var isOn = 1;
            return !SystemParametersInfo(AnimationsInWindows, 0, ref isOn, 0) || isOn != 0;
        }
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint asked, uint unused, ref int answer, uint saved);
}
