using System.Buffers.Binary;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// Reading where a Fortran program stopped by a signal was, from the backtrace it prints: the frames as listed, and where a
/// Windows program's file says it is loaded - which only a program that cannot be moved says for certain.
/// </summary>
public class FortranBacktraceTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What a program gfortran 13.2 built here printed after dividing by zero, its frames' addresses as printed.</summary>
    private static readonly string[] PrintedOnWindows =
    [
        "Program received signal SIGFPE: Floating-point exception - erroneous arithmetic operation.",
        "",
        FortranBacktrace.Heading,
        "#0  0x86fafbda", "#1  0x86f24483", "#2  0x40002708", "#3  0x94311d1e", "#4  0x96e3ab3e",
        "#5  0x96d96994", "#6  0x96e3a47d", "#7  0x4000171d", "#8  0x400017f6", "#9  0x4000186f",
    ];

    [Fact]
    public void EachFrameIsReadWithItsAddressAndNoFileWhenOnlyAddressesArePrinted()
    {
        var frames = FortranBacktrace.Listed(PrintedOnWindows.Skip(3).ToList());

        Assert.Equal(10, frames.Count);
        Assert.Equal(0x4000171dUL, frames[7].Address);
        Assert.All(frames, frame => Assert.Null(frame.File));
    }

    [Fact]
    public void TheFramesEndAtTheFirstLineThatIsNotOne()
    {
        var frames = FortranBacktrace.Listed(["#0  0x86fafbda", "#1  0x4000171d", "Average: 0"]);

        Assert.Equal([0x86fafbdaUL, 0x4000171dUL], frames.Select(frame => frame.Address));
    }

    [Fact]
    public void AnErrorThatNamesALineAlreadyIsLeftAsItIs()
    {
        var error = new ParsedError
        {
            LanguageId = "fortran", Confidence = 95, RawText = "", FirstLineSequence = 0, ExceptionType = "Fortran runtime error",
            Frames = [new ErrorFrame { Order = 0, File = "main.f90", Line = 6, RawLine = "At line 6 of file main.f90" }],
        };
        var lines = PrintedOnWindows.Select((text, index) => new CapturedLine(index, StreamKind.StdErr, text, TimeSpan.Zero)).ToList();

        Assert.Same(error, FortranBacktrace.Located(error, lines, new TargetSpec { ExecutablePath = "program.exe", WorkingDirectory = _temp.Path }));
    }

    /// <summary>The start of a 64-bit Windows program's file: where its headers are, and the load address, size and characteristics they give.</summary>
    private string ProgramFile(ushort characteristics)
    {
        var bytes = new byte[0x200];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        const int Header = 0x80;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3C), Header);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(Header), 0x0000_4550);
        const int Optional = Header + 24;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(Optional), 0x20B);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(Optional + 24), 0x1_4000_0000UL);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(Optional + 56), 0x3_0000);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(Optional + 70), characteristics);

        var path = Path.Combine(_temp.Path, $"program{characteristics}.exe");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void AProgramThatCannotBeMovedIsLoadedWhereItsFileSays() =>
        Assert.Equal((0x1_4000_0000UL, 0x3_0000UL), FortranBacktrace.LoadedAt(ProgramFile(characteristics: 0x0100)));

    [Fact]
    public void AProgramWindowsMayMoveHasNoLoadAddressToGoBy() =>
        Assert.Null(FortranBacktrace.LoadedAt(ProgramFile(characteristics: 0x0160)));

    [Fact]
    public void AFileThatIsNotAProgramHasNone()
    {
        var path = Path.Combine(_temp.Path, "notes.exe");
        File.WriteAllText(path, "not a program");

        Assert.Null(FortranBacktrace.LoadedAt(path));
    }
}
