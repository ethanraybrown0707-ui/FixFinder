using System.Text;

namespace FixFinder.Core.Engine;

/// <summary>
/// Where the command line's standard output and standard error are written.
/// </summary>
/// <remarks>
/// Windows writes text to a redirected stream in the ANSI code page unless the program says otherwise, so the × and →
/// in Axiom's messages reached a file as bytes that Windows-1252 readers cannot make sense of. A stream that is
/// redirected to a file or a pipe is therefore written as UTF-8 bytes, whatever the console's code page is.
/// <para>
/// A stream attached to a console window is written as Unicode through WriteConsoleW, so the window shows × and →
/// whatever its code page is, and the code page is not changed. Setting the code page to UTF-8 was not used: while the
/// check ran, a command started from the same window still saw the old code page, so the change could not be relied on.
/// </para>
/// </remarks>
public static class CommandLineOutput
{
    /// <summary>UTF-8 without a byte order mark, which a file or an editor's problem matcher would read as text.</summary>
    public static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// The writers for this process's standard output and standard error: UTF-8 for a stream redirected to a file or a
    /// pipe, and Unicode for a stream attached to a console window.
    /// </summary>
    public static (TextWriter Output, TextWriter Error) ForProcess() => (
        Console.IsOutputRedirected ? Utf8Writer(Console.OpenStandardOutput()) : ForConsole(NativeConsole.StandardOutput(), Console.Out),
        Console.IsErrorRedirected ? Utf8Writer(Console.OpenStandardError()) : ForConsole(NativeConsole.StandardError(), Console.Error));

    /// <summary>A Unicode writer for a console handle where Windows has one, and the console's own writer where it does not.</summary>
    private static TextWriter ForConsole(IntPtr consoleHandle, TextWriter fallback) =>
        OperatingSystem.IsWindows() && consoleHandle != IntPtr.Zero && consoleHandle != new IntPtr(-1)
            ? new ConsoleUnicodeWriter(consoleHandle, fallback)
            : fallback;

    /// <summary>
    /// A writer that puts UTF-8 bytes on a stream. It flushes after every write, and leaves the stream open, so nothing
    /// written is waiting in a buffer when the check ends.
    /// </summary>
    public static StreamWriter Utf8Writer(Stream stream) => new(stream, Utf8, bufferSize: 4096, leaveOpen: true) { AutoFlush = true };
}
