using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using IoPath = System.IO.Path;

namespace FixFinder.Tests;

/// <summary>
/// What the tests call Path. Their files and folders are written as Windows writes them - src\Main.java, C:\work\marks.py - and here each
/// is made the same place as the system the tests are run on writes it: src/Main.java, /work/marks.py. On Windows nothing is changed.
/// </summary>
public static partial class SystemPath
{
    public static readonly char DirectorySeparatorChar = IoPath.DirectorySeparatorChar;
    public static readonly char PathSeparator = IoPath.PathSeparator;

    /// <summary>A place written as Windows writes it, as this system does.</summary>
    [return: NotNullIfNotNull(nameof(path))]
    public static string? Here(string? path)
    {
        if (OperatingSystem.IsWindows() || path is null) return path;
        var isOnADrive = path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';
        return (isOnADrive ? path[2..] : path).Replace('\\', '/');
    }

    /// <summary>A whole path on a drive, up to what cannot be in one: <c>C:\Users\Public\FixFinderCapture\python\misspelt-name\main.py</c>.</summary>
    [GeneratedRegex(@"(?<![A-Za-z])(?:(?<=file:///)[A-Za-z]:/|[A-Za-z]:\\{1,2})(?:(?!\b[A-Za-z]:[\\/])[^""'<>|*?:\r\n])*")]
    private static partial Regex OnADrive();

    /// <summary>A file in folders below the one a program was run from, as a compiler names it: <c>Nested\Nested.kt</c>.</summary>
    [GeneratedRegex(@"(?<![\w\\/.])\w+(?:\\\w+)+\.(?:kt|swift)\b")]
    private static partial Regex BelowTheFolder();

    /// <summary>What a program printed on Windows, with each place in it written as this system writes it.</summary>
    public static string PrintedHere(string text)
    {
        if (OperatingSystem.IsWindows()) return text;
        var onADrive = OnADrive().Replace(text, path => path.Value[(path.Value[2] == '/' ? 3 : 2)..].Replace(@"\\", "/").Replace('\\', '/'));
        return BelowTheFolder().Replace(onADrive, path => path.Value.Replace('\\', '/'));
    }

    public static string Combine(params string[] parts) => IoPath.Combine([.. parts.Select(Here).OfType<string>()]);

    public static string? GetDirectoryName(string? path) => IoPath.GetDirectoryName(Here(path));

    [return: NotNullIfNotNull(nameof(path))]
    public static string? GetFileName(string? path) => IoPath.GetFileName(Here(path));

    [return: NotNullIfNotNull(nameof(path))]
    public static string? GetFileNameWithoutExtension(string? path) => IoPath.GetFileNameWithoutExtension(Here(path));

    [return: NotNullIfNotNull(nameof(path))]
    public static string? GetExtension(string? path) => IoPath.GetExtension(Here(path));

    [return: NotNullIfNotNull(nameof(path))]
    public static string? ChangeExtension(string? path, string? extension) => IoPath.ChangeExtension(Here(path), extension);

    public static string GetFullPath(string path) => IoPath.GetFullPath(Here(path));

    public static string GetRelativePath(string from, string to) => IoPath.GetRelativePath(Here(from), Here(to));

    public static string GetTempPath() => IoPath.GetTempPath();

    public static string GetTempFileName() => IoPath.GetTempFileName();
}
