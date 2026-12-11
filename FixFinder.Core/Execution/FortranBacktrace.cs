using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.RegularExpressions;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Execution;

/// <summary>
/// The lines a Fortran program stopped by a signal was at, read from the backtrace -fbacktrace has the program print after
/// <c>Program received signal SIGFPE: Floating-point exception - erroneous arithmetic operation.</c> The message names no
/// line itself; the backtrace lists the place the program stopped and the calls that led there, innermost first.
/// </summary>
/// <remarks>
/// <para>
/// On Windows the backtrace lists only addresses, <c>#7  0x4000171d</c>, and only the low 32 bits of each - as gfortran 13.2
/// was seen to print them here - so they are taken back to lines by addr2line, which comes with gfortran. That works only
/// for a program that was loaded where its file says it should be, which is why FortranBuild links it with
/// -Wl,--disable-dynamicbase; a program Windows was free to move is left unlocated.
/// </para>
/// <para>
/// A frame followed by a line giving its file and line - <c>at main.f90:10</c>, as gfortran's runtime writes when it can read
/// the program's debugging information as it stops - is read as it is, and addr2line is not asked. No such backtrace has
/// been seen here: gfortran 13.2 on Windows prints addresses only.
/// </para>
/// <para>
/// Only frames in the program's own Fortran files are kept - the runtime's frames, and the handler that prints the
/// backtrace, are passed over - so the first frame kept is the line the program stopped on.
/// </para>
/// </remarks>
public static partial class FortranBacktrace
{
    /// <summary>What the program prints before the frames.</summary>
    public const string Heading = "Backtrace for this error:";

    /// <summary>One frame: <c>#7  0x4000171d</c>, as printed here, with the name of what it is in after it when one is given - <c>in average</c>.</summary>
    [GeneratedRegex(@"^#(?<number>\d+)\s+0x(?<address>[0-9a-fA-F]+)(?:\s+in\s+(?<symbol>\S.*?))?\s*$")]
    private static partial Regex FramePattern();

    /// <summary>The file and line a frame is at, on the line after it: <c>	at /home/ann/marks/main.f90:10</c>.</summary>
    [GeneratedRegex(@"^\s+at\s+(?<file>.+?):(?<line>\d+)\s*$")]
    private static partial Regex WhereItIsPattern();

    /// <summary>addr2line's answer for one address: <c>C:/Users/ann/marks/main.f90:10</c>, or <c>??:0</c> for none.</summary>
    [GeneratedRegex(@"^(?<file>.+?):(?<line>\d+)(?:\s+\(discriminator \d+\))?\s*$")]
    private static partial Regex Addr2LineAnswerPattern();

    /// <summary>A frame as the backtrace lists it: its address, the name of what it is in, and its file and line when it says them.</summary>
    public sealed record ListedFrame(ulong Address, string? Symbol, string? File, int? Line, string RawLine);

    /// <summary>
    /// The error with the frames of the program's own files the backtrace after it lists - unchanged when it is not a
    /// Fortran program's, already names a line, has no backtrace after it, or none of its frames could be taken back to a
    /// line of the program.
    /// </summary>
    public static ParsedError Located(ParsedError error, IReadOnlyList<CapturedLine> lines, TargetSpec run)
    {
        if (error.LanguageId != "fortran" || error.Frames.Count > 0) return error;

        var headingIndex = -1;
        for (var index = 0; index < lines.Count && headingIndex < 0; index++)
            if (lines[index].Text.Trim() == Heading) headingIndex = index;
        if (headingIndex < 0) return error;

        var listed = Listed(lines.Skip(headingIndex + 1).Select(line => line.Text).ToList());
        if (listed.Count == 0) return error;

        var placed = listed.Any(frame => frame.File is not null)
            ? listed
            : WithLinesFromAddresses(listed, run.ExecutablePath);

        var programFrames = OwnFrames(placed, run.WorkingDirectory);
        return programFrames.Count == 0 ? error : WithFrames(error, programFrames);
    }

    /// <summary>The frames listed after the heading, each with the file and line on the line after it, when there is one.</summary>
    public static IReadOnlyList<ListedFrame> Listed(IReadOnlyList<string> afterHeading)
    {
        var frames = new List<ListedFrame>();

        for (var index = 0; index < afterHeading.Count; index++)
        {
            if (FramePattern().Match(afterHeading[index]) is not { Success: true } frame)
            {
                if (frames.Count > 0 && WhereItIsPattern().IsMatch(afterHeading[index])) continue;
                if (frames.Count > 0) break;
                continue;
            }

            var symbol = frame.Groups["symbol"].Success && frame.Groups["symbol"].Value != "???" ? frame.Groups["symbol"].Value : null;
            var address = ulong.Parse(frame.Groups["address"].Value, System.Globalization.NumberStyles.HexNumber);

            var whereItIs = index + 1 < afterHeading.Count ? WhereItIsPattern().Match(afterHeading[index + 1]) : Match.Empty;
            frames.Add(whereItIs.Success
                ? new ListedFrame(address, symbol, whereItIs.Groups["file"].Value, int.Parse(whereItIs.Groups["line"].Value), afterHeading[index].Trim())
                : new ListedFrame(address, symbol, null, null, afterHeading[index].Trim()));
        }

        return frames;
    }

    /// <summary>
    /// The frames with the file and line addr2line gives for each address inside the program, when the program was built to
    /// be loaded where its file says. An address is printed as its low 32 bits, so the high ones are the load address's.
    /// </summary>
    private static IReadOnlyList<ListedFrame> WithLinesFromAddresses(IReadOnlyList<ListedFrame> listed, string program)
    {
        if (!OperatingSystem.IsWindows() || LoadedAt(program) is not { } image || Addr2Line() is not { } addr2line) return [];

        var insideProgram = new List<(ListedFrame Frame, ulong Full)>();
        foreach (var frame in listed)
        {
            var full = (image.Base & 0xFFFF_FFFF_0000_0000UL) | (frame.Address & 0xFFFF_FFFFUL);
            if (full >= image.Base && full < image.Base + image.Size) insideProgram.Add((frame, full));
        }
        if (insideProgram.Count == 0) return [];

        var answers = Ask(addr2line, $"-f -e \"{program}\" " + string.Join(" ", insideProgram.Select(inside => $"0x{inside.Full:x}")));
        if (answers is null || answers.Count < insideProgram.Count * 2) return [];

        var placed = new List<ListedFrame>();
        for (var index = 0; index < insideProgram.Count; index++)
        {
            var function = answers[index * 2].Trim();
            if (Addr2LineAnswerPattern().Match(answers[index * 2 + 1].Trim()) is not { Success: true } answer || answer.Groups["file"].Value == "??") continue;

            placed.Add(insideProgram[index].Frame with
            {
                Symbol = function == "??" ? null : function,
                File = answer.Groups["file"].Value,
                Line = int.Parse(answer.Groups["line"].Value),
            });
        }

        return placed;
    }

    /// <summary>The frames at a line of one of the program's own Fortran files, as full paths, innermost first.</summary>
    private static IReadOnlyList<ErrorFrame> OwnFrames(IReadOnlyList<ListedFrame> placed, string programFolder)
    {
        var frames = new List<ErrorFrame>();

        foreach (var frame in placed)
        {
            if (frame is not { File: { } file, Line: > 0 and var line } || !FortranBuild.Extensions.Contains(Path.GetExtension(file))) continue;

            var full = Path.GetFullPath(Path.IsPathRooted(file) ? file : Path.Combine(programFolder, file));
            if (!File.Exists(full)) continue;

            frames.Add(new ErrorFrame { Order = frames.Count, Symbol = Readable(frame.Symbol), File = full, Line = line, RawLine = frame.RawLine });
        }

        // The outermost is the main gfortran writes to start the program, which calls the program's own code: it is listed at
        // a line of the program, but none of its code is the program's.
        if (frames.Count > 1 && frames[^1].Symbol == "main") frames.RemoveAt(frames.Count - 1);

        return frames;
    }

    /// <summary>A procedure's name as written: a module's <c>__stats_MOD_show_average</c> is <c>show_average</c>.</summary>
    private static string? Readable(string? symbol) =>
        symbol is not null && ModuleProcedurePattern().Match(symbol) is { Success: true } inModule ? inModule.Groups["name"].Value : symbol;

    /// <summary>How gfortran names a procedure of a module: two underscores, the module, _MOD_, and the procedure.</summary>
    [GeneratedRegex(@"^__\w+?_MOD_(?<name>\w+)$")]
    private static partial Regex ModuleProcedurePattern();

    private static ParsedError WithFrames(ParsedError error, IReadOnlyList<ErrorFrame> frames) => new()
    {
        LanguageId = error.LanguageId,
        Confidence = error.Confidence,
        RawText = error.RawText,
        FirstLineSequence = error.FirstLineSequence,
        ExceptionType = error.ExceptionType,
        ErrorCode = error.ErrorCode,
        Message = error.Message,
        Frames = frames,
        Causes = error.Causes,
        Suggestions = error.Suggestions,
    };

    /// <summary>
    /// Where a Windows program's file says it is to be loaded, and how much it takes there - null when its file cannot be read
    /// or lets Windows load it anywhere (DYNAMIC_BASE), as then the addresses it prints say nothing of its lines.
    /// </summary>
    public static (ulong Base, ulong Size)? LoadedAt(string program)
    {
        const int OffsetOfHeaderAddress = 0x3C;
        const ushort SixtyFourBitHeader = 0x20B;
        const ushort ThirtyTwoBitHeader = 0x10B;
        const ushort MayBeMoved = 0x0040;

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

            return (characteristics & MayBeMoved) != 0 ? null : (imageBase, size);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The addr2line beside gfortran, from the same toolchain, else one on PATH.</summary>
    private static string? Addr2Line()
    {
        if (FortranBuild.Gfortran() is { } gfortran && Path.Combine(Path.GetDirectoryName(gfortran)!, "addr2line.exe") is var beside && File.Exists(beside))
            return beside;

        return TargetFactory.FindOnPath("addr2line");
    }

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
