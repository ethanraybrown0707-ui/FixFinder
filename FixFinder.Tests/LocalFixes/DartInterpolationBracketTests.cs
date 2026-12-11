using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// A bracket left open inside a value Dart puts into text - <c>"${average(marks}"</c> - which the analyzer names as
/// "Expected to find ')'." at the <c>}</c> that ends the value: dart-unclosed-bracket closes it just before that <c>}</c>,
/// and leaves alone what it cannot read.
/// </summary>
public class DartInterpolationBracketTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private LocalFix? Fix(string statement, string expected)
    {
        var path = Path.Combine(_temp.Path, "main.dart");
        File.WriteAllText(path, $"void main() {{\n  {statement}\n}}\n");
        var message = $"Expected to find '{expected}'.";
        var error = new ParsedError
        {
            LanguageId = "dart", Confidence = 90, RawText = message, FirstLineSequence = 0, ExceptionType = "compile error",
            ErrorCode = "expected_token", Message = message, Frames = [new ErrorFrame { Order = 0, File = path, Line = 2, RawLine = "" }],
        };
        return LocalFixEngine.Rules.Single(each => each.Id == "dart-unclosed-bracket").Propose(new LocalFixContext { Error = error, SourceRoot = _temp.Path });
    }

    [Theory]
    [InlineData("print(\"Average: ${average(marks}\");", ")", "  print(\"Average: ${average(marks)}\");")]
    [InlineData("print(\"First: ${marks[0}\");", "]", "  print(\"First: ${marks[0]}\");")]
    [InlineData("print('Top: ${best(marks[0}');", "]", "  print('Top: ${best(marks[0])}');")]
    [InlineData("print(\"${names['Ada'}, ${count(marks}\");", "]", "  print(\"${names['Ada']}, ${count(marks)}\");")]
    [InlineData("print(\"Sum: ${[1, 2].fold(0, (a, b) => a + b}\");", ")", "  print(\"Sum: ${[1, 2].fold(0, (a, b) => a + b)}\");")]
    public void ABracketLeftOpenInsideAValueIsClosedBeforeItsEnd(string statement, string expected, string changedTo) =>
        Assert.Equal(changedTo, Fix(statement, expected)?.NewLines.Single());

    [Theory]
    // Every bracket inside the value is closed: the line's own bracket is the one left open.
    [InlineData("print(\"Average: ${average(marks)}\";", ")", "  print(\"Average: ${average(marks)}\");")]
    // The value is never ended, so where its bracket closes cannot be told.
    [InlineData("print(\"Average: ${average(marks\");", ")", null)]
    // A closer the value never opened.
    [InlineData("print(\"Average: ${average marks)}\");", ")", null)]
    // \${ is the characters themselves.
    [InlineData("print(\"Costs \\${average(marks}\");", ")", null)]
    public void WhatIsNotABracketLeftOpenInsideAValueIsLeftToTheLine(string statement, string expected, string? changedTo) =>
        Assert.Equal(changedTo, Fix(statement, expected)?.NewLines.Single());
}
