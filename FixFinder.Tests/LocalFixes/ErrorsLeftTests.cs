using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// A change to a program with more than one compile error: the copy still does not build, and what counts is that the error the change was
/// for is gone and that it brought none of its own.
/// </summary>
public class ErrorsLeftTests
{
    private static ParsedError Error(int line, string message, string type = "compile error", string file = "Marks.java") => new()
    {
        LanguageId = "java", Confidence = 90, RawText = message, FirstLineSequence = 0, Message = message, ExceptionType = type,
        Frames = [new ErrorFrame { Order = 0, File = file, Line = line, RawLine = "" }],
    };

    private static readonly ParsedError Mended = Error(4, "cannot find symbol: variable totl");
    private static readonly ParsedError Another = Error(9, "incompatible types: String cannot be converted to int");

    /// <summary>One line put in place of one: every other line stays where it was.</summary>
    private static readonly ErrorsLeft.Changed OneLine = new(4, 4, 4);

    [Fact]
    public void TheOtherErrorOfAProgramIsNotTheChanges() =>
        Assert.Equal(1, ErrorsLeft.OthersThan(Mended, [Mended, Another], [Another], "Marks.java", OneLine));

    /// <summary>A change that adds two lines moves every error below it down by two, and each is still the one it was.</summary>
    [Fact]
    public void AnErrorBelowTheChangeIsKnownOnTheLineItMovedTo()
    {
        var added = new ErrorsLeft.Changed(4, 3, 5);

        Assert.Equal(1, ErrorsLeft.OthersThan(Mended, [Mended, Another], [Error(11, Another.Message!)], "Marks.java", added));
        Assert.Null(ErrorsLeft.OthersThan(Mended, [Mended, Another], [Another], "Marks.java", added));
    }

    [Fact]
    public void TheErrorStillThereIsNotMended() =>
        Assert.Null(ErrorsLeft.OthersThan(Mended, [Mended, Another], [Mended, Another], "Marks.java", new ErrorsLeft.Changed(6, 6, 6)));

    [Fact]
    public void AnErrorInTheChangedLinesIsTheChangesOwn() =>
        Assert.Null(ErrorsLeft.OthersThan(Mended, [Mended, Another], [Another, Error(4, "incompatible types: int cannot be converted to String")], "Marks.java", OneLine));

    [Fact]
    public void AnErrorThatWasNotSaidBeforeIsTheChangesOwn() =>
        Assert.Null(ErrorsLeft.OthersThan(Mended, [Mended, Another], [Error(12, "missing return statement")], "Marks.java", OneLine));

    /// <summary>A bracket left open stops a compiler before it looks at what names mean, so errors it says only afterwards were there all along.</summary>
    [Fact]
    public void AfterASyntaxErrorIsMendedTheErrorsItHidAreNotTheChangesOwn()
    {
        var unclosed = Error(4, "')' expected");

        Assert.Equal(2, ErrorsLeft.OthersThan(unclosed, [unclosed], [Error(9, Another.Message!), Error(12, "missing return statement")], "Marks.java", OneLine));
    }

    [Fact]
    public void WithNothingLeftThereIsNothingToSay() =>
        Assert.Null(ErrorsLeft.OthersThan(Mended, [Mended], [], "Marks.java", OneLine));

    [Theory]
    [InlineData("a b c", "a X c", 2, 2, 2)]
    [InlineData("a b c", "a X Y b c", 2, 1, 3)]
    [InlineData("a b c", "a c", 2, 2, 1)]
    [InlineData("a a", "a a a", 3, 2, 3)]
    public void WhatTwoFilesDifferInIsTheLeastItCanBe(string before, string after, int first, int lastBefore, int lastAfter) =>
        Assert.Equal(new ErrorsLeft.Changed(first, lastBefore, lastAfter), ErrorsLeft.Changed.Between(before.Split(' '), after.Split(' ')));
}
