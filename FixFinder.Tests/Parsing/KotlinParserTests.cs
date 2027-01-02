using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Tests;

/// <summary>Kotlin's messages read, each as Kotlin 2.5.0 printed it, and the lines of a crash put where they were written.</summary>
public class KotlinParserTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static CapturedLine[] Said(params string[] lines) => [.. lines.Select((line, index) => new CapturedLine(index + 1, StreamKind.StdErr, line, TimeSpan.Zero))];

    /// <summary>What a message says under its first line - the functions that could have been meant - is part of it, and not errors of their own.</summary>
    [Fact]
    public void AMessageIsReadWithTheLinesUnderIt()
    {
        var error = Assert.Single(new KotlinCompileParser().ParseAll(Said(
            "marks.kt:18:20: error: method 'iterator()' is ambiguous for this expression. Applicable candidates:",
            "fun <T> Enumeration<T>.iterator(): Iterator<T>",
            "fun <T> Iterator<T>.iterator(): Iterator<T>",
            "    for (letter in text) println(letter)",
            "                   ^^^^")));

        Assert.Equal((18, 20), (error.CulpritFrame?.Line, error.CulpritFrame?.Column));
        Assert.Contains("fun <T> Iterator<T>.iterator()", error.RawText, StringComparison.Ordinal);
    }

    [Fact]
    public void AWarningIsNotAnError()
    {
        var lines = Said("marks.kt:2:9: warning: variable 'best' is never used", "    val best = 3", "        ^^^^");

        Assert.Empty(new KotlinCompileParser().ParseAll(lines));
        Assert.Equal(2, Assert.Single(KotlinCompileParser.ParseWarnings(lines)).CulpritFrame?.Line);
    }

    /// <summary>A name a broken line was to make is missing on every later line that uses it, and that is the one mistake.</summary>
    [Fact]
    public void ALaterUseOfANameABrokenLineWasToMakeIsLeftOut()
    {
        var errors = new KotlinCompileParser().ParseAll(Said(
            "marks.kt:2:18: error: syntax error: Expecting an element.", "    val total = 3 +", "                   ^",
            "marks.kt:3:13: error: unresolved reference 'total'.", "    println(total)", "            ^^^^^",
            "marks.kt:4:13: error: unresolved reference 'totl'.", "    println(totl)", "            ^^^^"));

        Assert.Equal([2, 4], errors.Select(error => error.CulpritFrame!.Line!.Value));
    }

    /// <summary>A name whose import failed is missing wherever it is used; another import of the same package is an error of its own.</summary>
    [Fact]
    public void ALaterUseOfANameWhoseImportFailedIsLeftOut()
    {
        var errors = new KotlinCompileParser().ParseAll(Said(
            "marks.kt:1:13: error: unresolved reference 'utl'.", "import java.utl.Scanner", "            ^^^",
            "marks.kt:2:13: error: unresolved reference 'utl'.", "import java.utl.Random as Dice", "            ^^^",
            "marks.kt:5:14: error: unresolved reference 'Scanner'.", "    val read = Scanner(System.`in`)", "               ^^^^^^^",
            "marks.kt:6:14: error: unresolved reference 'Dice'.", "    val dice = Dice()", "               ^^^^"));

        Assert.Equal([1, 2], errors.Select(error => error.CulpritFrame!.Line!.Value));
    }

    private ParsedError Crash(int line) => new()
    {
        LanguageId = "kotlin", Confidence = 90, RawText = "", FirstLineSequence = 0, ExceptionType = "java.lang.ArithmeticException", Message = "/ by zero",
        Frames = [new ErrorFrame { Order = 0, Symbol = "MarksKt.main", File = "marks.kt", Line = line, RawLine = "" }],
    };

    /// <summary>The run of a program whose class holds the map Kotlin gives one that has an inline function's code copied into it.</summary>
    private TargetSpec RunOfAClassWithAMap()
    {
        var map = string.Join("\n",
            "SMAP", "marks.kt", "Kotlin",
            "*S Kotlin", "*F", "+ 1 marks.kt", "MarksKt", "+ 2 _Collections.kt", "kotlin/collections/CollectionsKt___CollectionsKt",
            "*L", "1#1,12:1", "4#1,3:20", "1915#2,2:13",
            "*S KotlinDebug", "*F", "+ 1 marks.kt", "MarksKt", "*L", "9#1:20,3", "10#1:13,2", "*E");
        File.WriteAllText(Path.Combine(_temp.Path, "MarksKt.class"), "\u0001\u0002" + map + "\u0003");
        return new TargetSpec { ExecutablePath = "java", Arguments = $"-cp \"{_temp.Path}{Path.PathSeparator}library.jar\" MarksKt", WorkingDirectory = _temp.Path };
    }

    /// <summary>marks.kt has 12 lines, and the trace names line 21: the program's own inline function at line 5, called for at line 9.</summary>
    [Fact]
    public void ALineCopiedFromAnInlineFunctionIsPlacedWhereItWasWrittenAndCalledFor() =>
        Assert.Equal([5, 9], KotlinInlined.Placed(Crash(21), RunOfAClassWithAMap()).Frames.Select(frame => frame.Line!.Value));

    /// <summary>A line of Kotlin's own library is in no file a reader has, so only the line that called for it is named.</summary>
    [Fact]
    public void ALineOfTheLibrarysInlineFunctionIsPlacedWhereItWasCalledFor() =>
        Assert.Equal([10], KotlinInlined.Placed(Crash(14), RunOfAClassWithAMap()).Frames.Select(frame => frame.Line!.Value));

    [Theory]
    [InlineData(7)]
    [InlineData(40)]
    public void ALineTheMapDoesNotMoveIsLeftWhereItIs(int line) =>
        Assert.Equal([line], KotlinInlined.Placed(Crash(line), RunOfAClassWithAMap()).Frames.Select(frame => frame.Line!.Value));
}
