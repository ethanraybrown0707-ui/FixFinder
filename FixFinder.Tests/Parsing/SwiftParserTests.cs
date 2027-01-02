using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Tests;

/// <summary>Swift's messages read, each as Swift 6.4.4 printed it, and a crash that names no line put on the one line it can be.</summary>
public class SwiftParserTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static CapturedLine[] Said(params string[] lines) => [.. lines.Select((line, index) => new CapturedLine(index + 1, StreamKind.StdErr, SystemPath.PrintedHere(line), TimeSpan.Zero))];

    [Fact]
    public void AWarningIsNotAnError()
    {
        var lines = Said("main.swift:1:5: warning: variable 'best' was never used; consider replacing with '_' or removing it [#NoUsage]", "var best = 3", "~~~~^~~~", "_");

        Assert.Empty(new SwiftCompileParser().ParseAll(lines));
        Assert.Equal(1, Assert.Single(SwiftCompileParser.ParseWarnings(lines)).CulpritFrame?.Line);
    }

    /// <summary>What swiftc says of its own way of working is about no program.</summary>
    [Fact]
    public void WhatTheCompilerSaysOfItselfIsNoFinding()
    {
        var lines = Said("warning: Unable to locate libSwiftScan. Fallback to `swift-frontend` dependency scanner invocation.");

        Assert.Empty(new SwiftCompileParser().ParseAll(lines));
        Assert.Empty(SwiftCompileParser.ParseWarnings(lines));
    }

    /// <summary>The runs kept of crashes, each with the line of the program it stopped at, or none where Swift gives none.</summary>
    [Theory]
    [InlineData("index-past-the-end", "Fatal error", "Index out of range", 3)]
    [InlineData("divided-by-zero", "Fatal error", "Division by zero", 2)]
    [InlineData("overflow-add", "Swift runtime failure", "arithmetic overflow", 3)]
    [InlineData("precondition", "Precondition failed", "no root of a negative number", 2)]
    [InlineData("unowned-gone", "Fatal error", "Attempted to read an unowned reference but object was already destroyed", null)]
    public void ACrashIsReadWithItsLine(string name, string type, string message, int? line)
    {
        var crash = new SwiftRuntimeParser().Parse(SwiftSamples.Said(name))!;
        CulpritFrameSelector.Select(crash, [SwiftSamples.MistakeFolder(name)]);

        Assert.Equal((type, message, line), (crash.ExceptionType, crash.Message, crash.CulpritFrame?.Line));
    }

    private ParsedError Located(string code)
    {
        var program = Path.Combine(_temp.Path, "main.swift");
        File.WriteAllText(program, code);
        File.WriteAllLines(Path.Combine(_temp.Path, SwiftCrashPlace.FilesBuilt), [program]);

        var cast = new SwiftRuntimeParser().Parse(Said("Could not cast value of type 'Swift.String' (0x7ffb7ed0a3b8) to 'Swift.Int' (0x7ffb7ed0a1f0)."))!;
        return SwiftCrashPlace.Located(cast, new TargetSpec { ExecutablePath = Path.Combine(_temp.Path, "program.exe"), WorkingDirectory = _temp.Path });
    }

    [Fact]
    public void ACastThatCouldBeOnOneLineOnlyIsPutThere() =>
        Assert.Equal(3, Located("let found: Any = \"seven\"\n// as! is not used here\nlet number = found as! Int\nprint(number)\n").Frames.FirstOrDefault(frame => frame.Line is not null)?.Line);

    /// <summary>Two lines it could be: which of them it was is not known, so none is named.</summary>
    [Fact]
    public void ACastThatCouldBeOnTwoLinesIsPutOnNeither() =>
        Assert.DoesNotContain(Located("let found: Any = \"seven\"\nlet number = found as! Int\nlet other = found as! Int\nprint(number, other)\n").Frames, frame => frame.Line is not null);

    /// <summary>A package's crash names its files from the package's folder: one of the program's is said whole, and another's is left as it is.</summary>
    [Fact]
    public void AFileNamedFromThePackagesFolderIsSaidWhole()
    {
        var rules = Path.Combine(_temp.Path, "Sources", "Rules", "Rules.swift");
        File.WriteAllLines(Path.Combine(_temp.Path, SwiftCrashPlace.FilesBuilt), [rules]);
        var crash = new SwiftRuntimeParser().Parse(Said("Swift/ContiguousArrayBuffer.swift:695: Fatal error: Index out of range", "", "Thread 0 crashed:", "",
            @"3 [ra] 0x00007ff749201460 first(_:) + 31 in program.exe at Sources\Rules\Rules.swift:2:17", @"4 [ra] 0x00007ff7492012e2 main + 49 in program.exe at Other\main.swift:3:7"))!;

        var placed = SwiftCrashPlace.Located(crash, new TargetSpec { ExecutablePath = Path.Combine(_temp.Path, "program.exe"), WorkingDirectory = _temp.Path });

        Assert.Equal([(rules, 2), (Path.Here(@"Other\main.swift"), 3)], placed.Frames.Select(frame => (frame.File!, frame.Line!.Value)));
        CulpritFrameSelector.Select(placed, [Path.Combine(_temp.Path, "Sources", "Marks")]);
        Assert.Equal(rules, placed.CulpritFrame?.File);
    }

    /// <summary>swiftc counts a line's columns in bytes, and rustc in characters: the same place after an é or an emoji is not the same number.</summary>
    [Theory]
    [InlineData("print(\"é\") x", 13, 11)]
    [InlineData("print(\"🙂\") x", 15, 12)]
    public void AColumnIsReadInWhatItsCompilerCountsIn(string line, int inBytes, int offset)
    {
        Assert.Equal(offset, SuggestedEdits.OffsetIn(line, inBytes, ColumnsOf.Bytes));
        Assert.Null(SuggestedEdits.OffsetIn(line, line.Length * 4, ColumnsOf.Bytes));
    }
}
