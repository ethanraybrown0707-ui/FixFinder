using System.Runtime.InteropServices;

namespace FixFinder.Core.Engine;

/// <summary>
/// Writes text to a console window as Unicode, so the window shows × and → whatever its code page is.
/// </summary>
/// <remarks>
/// A console draws bytes in its own code page, and a code page that has no × or → turns them into question marks.
/// WriteConsoleW takes UTF-16 instead, so no code page is involved, and the window's code page is left as it is.
/// When the console refuses the text - a handle that is not a console, for one - the text goes to the fallback writer, which
/// is the console's own writer, so it is still shown.
/// </remarks>
public sealed class ConsoleUnicodeWriter : TextWriter
{
    /// <summary>The most characters given to one WriteConsoleW call.</summary>
    private const int MaxCharsPerCall = 4096;

    private readonly IntPtr _consoleHandle;
    private readonly TextWriter _fallback;
    private readonly Lock _gate = new();

    /// <summary>Set once the console refuses a write; everything after it goes to the fallback writer.</summary>
    private bool _refused;

    public ConsoleUnicodeWriter(IntPtr consoleHandle, TextWriter fallback)
    {
        _consoleHandle = consoleHandle;
        _fallback = fallback;
    }

    public override System.Text.Encoding Encoding => System.Text.Encoding.Unicode;

    public override void Write(char value) => Write([value], 0, 1);

    public override void Write(string? value)
    {
        if (!string.IsNullOrEmpty(value)) Write(value.ToCharArray(), 0, value.Length);
    }

    public override void Write(char[] buffer, int index, int count)
    {
        lock (_gate)
        {
            var done = 0;
            while (done < count)
            {
                if (_refused)
                {
                    _fallback.Write(buffer, index + done, count - done);
                    return;
                }

                done += WriteRun(buffer, index + done, count - done);
            }
        }
    }

    public override void Flush() => _fallback.Flush();

    /// <summary>Writes as much of the text as one call takes, and returns how many characters that was - 0 when the console refused.</summary>
    private int WriteRun(char[] buffer, int start, int remaining)
    {
        var length = Math.Min(MaxCharsPerCall, remaining);

        // A surrogate pair is written whole, never split between two calls.
        if (length < remaining && char.IsHighSurrogate(buffer[start + length - 1])) length--;

        var run = new char[length];
        Array.Copy(buffer, start, run, 0, length);

        if (NativeConsole.WriteUnicode(_consoleHandle, run, (uint)length, out var written) && written > 0) return (int)written;

        _refused = true;
        return 0;
    }
}

/// <summary>The Windows console calls the command line makes.</summary>
internal static class NativeConsole
{
    private const int StandardOutputHandle = -11;
    private const int StandardErrorHandle = -12;

    /// <summary>The process's standard output handle, or zero when it has none.</summary>
    public static IntPtr StandardOutput() => GetStdHandle(StandardOutputHandle);

    /// <summary>The process's standard error handle, or zero when it has none.</summary>
    public static IntPtr StandardError() => GetStdHandle(StandardErrorHandle);

    /// <summary>Writes UTF-16 text to a console handle. False when the handle is not a console, or the write fails.</summary>
    public static bool WriteUnicode(IntPtr consoleHandle, char[] text, uint length, out uint written) =>
        WriteConsoleW(consoleHandle, text, length, out written, IntPtr.Zero);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetStdHandle(int standardHandle);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteConsoleW(IntPtr consoleOutput, char[] buffer, uint charsToWrite, out uint charsWritten, IntPtr reserved);
}
