using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Execution;

/// <summary>
/// Taking addresses inside a Windows program that gcc or gfortran built back to the lines of its source: where the
/// program's file says it is to be loaded, and what addr2line - from the same toolchain - says is at each address.
/// </summary>
public static partial class ProgramAddresses
{
    /// <summary>Where a Windows program's file says it is to be loaded, how much it takes there, and whether Windows may load it elsewhere.</summary>
    public sealed record Image(ulong Base, ulong Size, bool MayBeMoved);

    /// <summary>What addr2line says is at one address: the function, its file and its line.</summary>
    public sealed record SourcePlace(string? Function, string File, int Line);

    /// <summary>addr2line's answer for one address: <c>C:/Users/ann/marks/main.f90:10</c>, or <c>??:0</c> for none.</summary>
    [GeneratedRegex(@"^(?<file>.+?):(?<line>\d+)(?:\s+\(discriminator \d+\))?\s*$")]
    private static partial Regex AnswerPattern();

    /// <summary>
    /// The load address, size and movability a program's file gives in its headers - null when the file cannot be read or is
    /// not a Windows program.
    /// </summary>
    public static Image? ImageOf(string program)
    {
        const int OffsetOfHeaderAddress = 0x3C;
        const ushort SixtyFourBitHeader = 0x20B;
        const ushort ThirtyTwoBitHeader = 0x10B;
        const ushort MayBeMovedFlag = 0x0040;

        try
        {
            var bytes = File.ReadAllBytes(program);
            if (bytes.Length < OffsetOfHeaderAddress + 4) return null;

            var header = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(OffsetOfHeaderAddress));
            var optional = header + 24;
            if (header < 0 || optional + 72 > bytes.Length || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header)) != 0x0000_4550) return null;

            var kind = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(optional));
            var imageBase = kind switch
            {
                SixtyFourBitHeader => BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(optional + 24)),
                ThirtyTwoBitHeader => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(optional + 28)),
                _ => 0UL,
            };
            if (imageBase == 0) return null;

            var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(optional + 56));
            var characteristics = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(optional + 70));

            return new Image(imageBase, size, (characteristics & MayBeMovedFlag) != 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The addr2line beside a compiler, from the same toolchain, else one on PATH.</summary>
    public static string? Addr2LineBeside(string? compiler)
    {
        if (compiler is not null && Path.GetDirectoryName(compiler) is { } folder && Path.Combine(folder, "addr2line.exe") is var beside && File.Exists(beside))
            return beside;

        return TargetFactory.FindOnPath("addr2line");
    }

    /// <summary>
    /// What addr2line says is at each address - in the same order, null for one it names no file and line for - or null when
    /// it could not be asked. Function names are shown as written, without what C++ adds to them: <c>average</c> for
    /// <c>_Z7averageRKSt6vectorIiSaIiEE</c>.
    /// </summary>
    public static IReadOnlyList<SourcePlace?>? PlacesOf(string addr2line, string program, IReadOnlyList<ulong> addresses)
    {
        if (addresses.Count == 0) return [];

        var answers = Ask(addr2line, $"-f -C -e \"{program}\" " + string.Join(" ", addresses.Select(address => $"0x{address:x}")));
        if (answers is null || answers.Count < addresses.Count * 2) return null;

        var places = new List<SourcePlace?>();
        for (var index = 0; index < addresses.Count; index++)
        {
            var function = answers[index * 2].Trim();
            var answer = AnswerPattern().Match(answers[index * 2 + 1].Trim());

            places.Add(answer.Success && answer.Groups["file"].Value != "??"
                ? new SourcePlace(function == "??" ? null : WithoutParameters(function), answer.Groups["file"].Value, int.Parse(answer.Groups["line"].Value))
                : null);
        }

        return places;
    }

    /// <summary>
    /// A C++ function's name without the list of what it takes, the last bracketed list in it: <c>average(std::vector&lt;int&gt;
    /// const&amp;)</c> is <c>average</c>, <c>Scores::operator()(int) const</c> is <c>Scores::operator()</c>. A C function's name has no
    /// brackets, and is as it is.
    /// </summary>
    public static string WithoutParameters(string function)
    {
        var close = function.LastIndexOf(')');
        if (close < 0) return function;

        var depth = 0;
        for (var index = close; index >= 0; index--)
        {
            if (function[index] == ')') depth++;
            else if (function[index] == '(' && --depth == 0) return index > 0 ? function[..index].TrimEnd() : function;
        }

        return function;
    }

    /// <summary>
    /// STATUS_SYSTEM_INTEGRITY_POLICY_VIOLATION, the exit code of a program Windows stopped as it started because an
    /// Application Control policy blocks a file it loads - the addr2line of Strawberry Perl's gcc loads the libzstd.dll beside it.
    /// </summary>
    private const int StoppedByApplicationControl = unchecked((int)0xC0E90002);

    /// <summary>ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION: Windows would not start a program an Application Control policy blocks.</summary>
    private const int NotStartedByApplicationControl = 4551;

    /// <summary>
    /// Why Windows will not let a tool run - an Application Control policy, such as Smart App Control, blocking the tool or a
    /// file it loads - or null when it runs, or fails for any other reason. The tool is asked for its version, which every
    /// binutils tool answers.
    /// </summary>
    public static string? WhyWindowsRefuses(string tool)
    {
        var name = Path.GetFileNameWithoutExtension(tool);

        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, "--version")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            });
            if (process is null) return null;

            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(15_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            return RefusalOf(name, process.ExitCode, startError: null);
        }
        catch (System.ComponentModel.Win32Exception notStarted)
        {
            return RefusalOf(name, exitCode: null, notStarted.NativeErrorCode);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// What is said of a tool that ended with the exit code, or could not be started with the error - null for anything but
    /// an Application Control policy.
    /// </summary>
    public static string? RefusalOf(string name, int? exitCode, int? startError) => (exitCode, startError) switch
    {
        (_, NotStartedByApplicationControl) =>
            $"Windows would not start {name}: an Application Control policy, such as Smart App Control, has blocked it.",
        (StoppedByApplicationControl, _) =>
            $"Windows stopped {name} as it started: an Application Control policy, such as Smart App Control, has blocked it or a file it loads.",
        _ => null,
    };

    /// <summary>What a tool printed, line by line - null when it could not be started or took longer than 15 seconds.</summary>
    private static IReadOnlyList<string>? Ask(string tool, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(tool, arguments)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            });
            if (process is null) return null;

            var printed = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(15_000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            return printed.Result.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0).ToList();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
