using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// Reading the crash report Axiom builds into a second copy of a C or C++ program gcc built: the exception and the calls it
/// prints, what the crash is named and how it is described, and a C++ function's name as addr2line gives it, shortened.
/// </summary>
public class NativeCrashReportTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static List<CapturedLine> Captured(params (StreamKind Stream, string Text)[] lines) =>
        lines.Select((line, index) => new CapturedLine(index, line.Stream, line.Text, TimeSpan.Zero)).ToList();

    /// <summary>What a program gcc 13.2 built here with the report printed after reading a field through a null pointer.</summary>
    private static readonly (StreamKind, string)[] NullFieldRead =
    [
        (StreamKind.StdErr, "Axiom crash report: exception 0xC0000005 reading address 0000000000000004"),
        (StreamKind.StdErr, "Axiom crash report: frame 000000000000177C"),
        (StreamKind.StdErr, "Axiom crash report: frame 000000000000133F"),
        (StreamKind.StdErr, "Axiom crash report: frame 0000000000001145"),
    ];

    private TargetSpec NoProgram => new() { ExecutablePath = Path.Combine(_temp.Path, "missing.exe"), WorkingDirectory = _temp.Path };

    [Fact]
    public void TheReportIsReadWithItsExceptionAddressAndCalls()
    {
        var report = NativeCrashReport.Read(Captured(NullFieldRead))!;

        Assert.Equal(0xC0000005u, report.Code);
        Assert.Equal("reading", report.Access);
        Assert.Equal(4UL, report.Address);
        Assert.Equal([0x177CUL, 0x133FUL, 0x1145UL], report.Calls.Select(call => call.Offset));
    }

    [Fact]
    public void WhatTheProgramPrintedBetweenTheReportsLinesIsPassedOver()
    {
        var report = NativeCrashReport.Read(Captured(
            (StreamKind.StdErr, "Axiom crash report: exception 0xC0000094"),
            (StreamKind.StdOut, "Average: 75"),
            (StreamKind.StdErr, "Axiom crash report: frame 0000000000001756")))!;

        Assert.Equal([0x1756UL], report.Calls.Select(call => call.Offset));
        Assert.DoesNotContain("Average", report.RawText, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a program gcc 15.2 built here with the report printed when a check of the C++ library's stopped it: the library's
    /// message - its folder written as the one GitHub's runner unpacks gcc 15.2 to - then the report of the abort that
    /// followed, with the calls from operator[] to main and on into the C runtime's start.
    /// </summary>
    private static readonly (StreamKind, string)[] LibraryCheckThenAbort =
    [
        (StreamKind.StdErr, "C:/mingw64/lib/gcc/x86_64-w64-mingw32/15.2.0/include/c++/bits/stl_vector.h:1263: std::vector<_Tp, _Alloc>::reference std::vector<_Tp, _Alloc>::operator[](size_type) [with _Tp = int; _Alloc = std::allocator<int>; reference = int&; size_type = long long unsigned int]: Assertion '__n < this->size()' failed."),
        (StreamKind.StdErr, "Axiom crash report: abort"),
        (StreamKind.StdErr, "Axiom crash report: frame 0000000000008456"),
        (StreamKind.StdErr, "Axiom crash report: frame 000000000000146c"),
        (StreamKind.StdErr, "Axiom crash report: frame 00000000000010c6"),
        (StreamKind.StdErr, "Axiom crash report: frame 0000000000001405"),
    ];

    [Fact]
    public void AnAbortIsReadWithItsCallsAndNoException()
    {
        var report = NativeCrashReport.Read(Captured(LibraryCheckThenAbort))!;

        Assert.True(report.Aborted);
        Assert.Equal(0u, report.Code);
        Assert.Null(report.Address);
        Assert.Equal([0x8456UL, 0x146CUL, 0x10C6UL, 0x1405UL], report.Calls.Select(call => call.Offset));
        Assert.Equal("abort() ended the program", NativeCrashReport.MessageOf(report));
    }

    [Fact]
    public void AnAbortAfterACheckOfTheLibrarysIsThatCheck()
    {
        var error = NativeCrashReport.Located(Captured(LibraryCheckThenAbort), NoProgram)!;

        Assert.Equal(Core.Parsing.Parsers.CppLibraryCheckParser.LibraryCheck, error.ExceptionType);
        Assert.Equal("'__n < this->size()' failed in std::vector::operator[]", error.Message);
        Assert.StartsWith(LibraryCheckThenAbort[0].Item2 + Environment.NewLine + "Axiom crash report: abort", error.RawText, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbortAfterAnAssertOfTheProgramsOwnIsThatAssert()
    {
        var error = NativeCrashReport.Located(Captured(
            (StreamKind.StdErr, @"Assertion failed: total(marks, 3) == 210, file C:\work\marks.c, line 14"),
            (StreamKind.StdErr, "Axiom crash report: abort"),
            (StreamKind.StdErr, "Axiom crash report: frame 00000000000016E5")), NoProgram)!;

        Assert.Equal(Core.Parsing.Parsers.CAssertParser.AssertionFailed, error.ExceptionType);
        Assert.Equal("total(marks, 3) == 210", error.Message);
    }

    [Fact]
    public void AnAbortWithNothingPrintedBeforeItIsAnAbort()
    {
        var error = NativeCrashReport.Located(Captured(
            (StreamKind.StdOut, "Checking marks"),
            (StreamKind.StdErr, "Axiom crash report: abort"),
            (StreamKind.StdErr, "Axiom crash report: frame 00000000000016E5")), NoProgram)!;

        Assert.Equal(NativeCrashReport.Abort, error.ExceptionType);
        Assert.Equal("abort() ended the program", error.Message);
    }

    /// <summary>A check of the library's printed after the report is not what the report's abort was.</summary>
    [Fact]
    public void ACheckPrintedAfterTheAbortIsNotTheAborts()
    {
        var error = NativeCrashReport.Located(Captured(
            (StreamKind.StdErr, "Axiom crash report: abort"),
            (StreamKind.StdErr, "Axiom crash report: frame 00000000000016E5"),
            LibraryCheckThenAbort[0]), NoProgram)!;

        Assert.Equal(NativeCrashReport.Abort, error.ExceptionType);
    }

    [Fact]
    public void ARunThatPrintedNoReportHasNone() =>
        Assert.Null(NativeCrashReport.Located(Captured((StreamKind.StdOut, "Average: 75"), (StreamKind.StdErr, "Segmentation fault")), NoProgram));

    [Theory]
    [InlineData("Axiom crash report: exception 0xC0000005 reading address 0000000000000004", "access-violation", "access violation (0xC0000005) reading address 0x4 (a null pointer)")]
    [InlineData("Axiom crash report: exception 0xC0000005 writing address 0000000000000000", "access-violation", "access violation (0xC0000005) writing address 0x0 (a null pointer)")]
    [InlineData("Axiom crash report: exception 0xC0000005 running address 0000000000000000", "access-violation", "access violation (0xC0000005) running address 0x0 (a null pointer)")]
    [InlineData("Axiom crash report: exception 0xC0000005 reading address 00007FF6A1B21000", "access-violation", "access violation (0xC0000005) reading address 0x7ff6a1b21000")]
    [InlineData("Axiom crash report: exception 0xC0000094", "int-divide-by-zero", "integer divide by zero (0xC0000094)")]
    [InlineData("Axiom crash report: exception 0xC00000FD", "stack-overflow", "stack overflow (0xC00000FD)")]
    [InlineData("Axiom crash report: exception 0xC000001D", "exception 0xC000001D", "illegal instruction (0xC000001D)")]
    [InlineData("Axiom crash report: exception 0xE06D7363", "exception 0xE06D7363", "exception 0xE06D7363")]
    public void TheCrashIsNamedAsAddressSanitizerNamesItAndDescribedAsWindowsDoes(string printed, string type, string message)
    {
        var error = NativeCrashReport.Located(Captured((StreamKind.StdErr, printed)), NoProgram)!;

        Assert.Equal("gcc", error.LanguageId);
        Assert.Equal(type, error.ExceptionType);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void WithoutTheProgramToReadTheCallsAreNotPlacedAtLines()
    {
        var error = NativeCrashReport.Located(Captured(NullFieldRead), NoProgram)!;

        Assert.Empty(error.Frames);
        Assert.Equal(string.Join(Environment.NewLine, NullFieldRead.Select(line => line.Item2)), error.RawText);
    }

    /// <summary>
    /// A pointer that led somewhere the program may not touch is explained by the guide for one, however the crash was
    /// written: by the report, by AddressSanitizer - whose name for it has a hyphen - or by a runtime.
    /// </summary>
    [Theory]
    [InlineData("access violation (0xC0000005) reading address 0x4 (a null pointer)")]
    [InlineData("access-violation on unknown address 0x000000000004 (a null pointer)")]
    [InlineData("Segmentation fault")]
    public void ThePointersGuideExplainsTheCrashHoweverItIsWritten(string message)
    {
        var error = new ParsedError
        {
            LanguageId = "gcc", Confidence = 90, RawText = message, FirstLineSequence = 0, ExceptionType = "access-violation", Message = message, Frames = [],
        };

        var guide = FixFinder.Core.Checking.Guides.Guidebook.For("app.c", FixFinder.Core.Checking.FindingKind.Runtime, error: error);

        Assert.StartsWith("A pointer holds an address in memory.", guide.Explanation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("average(std::vector<int, std::allocator<int> > const&)", "average")]
    [InlineData("Scores::operator()(int) const", "Scores::operator()")]
    [InlineData("main::{lambda(int)#1}::operator()(int) const", "main::{lambda(int)#1}::operator()")]
    [InlineData("apply", "apply")]
    [InlineData("__stats_MOD_show_average", "__stats_MOD_show_average")]
    public void AFunctionsNameIsShownWithoutWhatItTakes(string fromAddr2Line, string shown) =>
        Assert.Equal(shown, ProgramAddresses.WithoutParameters(fromAddr2Line));

    /// <summary>
    /// Windows stopping a tool as it started, STATUS_SYSTEM_INTEGRITY_POLICY_VIOLATION, or not starting it,
    /// ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION, is said to be an Application Control policy; any other way a tool ends or is
    /// not started - a clean exit, a failure, STATUS_DLL_NOT_FOUND, ERROR_FILE_NOT_FOUND - is not put down to one.
    /// </summary>
    [Theory]
    [InlineData(unchecked((int)0xC0E90002), null, "Windows stopped addr2line as it started: an Application Control policy, such as Smart App Control, has blocked it or a file it loads.")]
    [InlineData(null, 4551, "Windows would not start addr2line: an Application Control policy, such as Smart App Control, has blocked it.")]
    [InlineData(0, null, null)]
    [InlineData(1, null, null)]
    [InlineData(unchecked((int)0xC0000135), null, null)]
    [InlineData(null, 2, null)]
    public void OnlyAnApplicationControlPolicyIsSaidToHaveRefusedATool(int? exitCode, int? startError, string? said) =>
        Assert.Equal(said, ProgramAddresses.RefusalOf("addr2line", exitCode, startError));

    [Fact]
    public void AToolThatIsNotThereIsNotSaidToBeRefused() =>
        Assert.Null(ProgramAddresses.WhyWindowsRefuses(Path.Combine(_temp.Path, "addr2line.exe")));
}
