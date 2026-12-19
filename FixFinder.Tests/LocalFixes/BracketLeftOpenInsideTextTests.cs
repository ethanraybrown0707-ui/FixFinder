using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// A bracket left open inside a value put into text, in each language that puts values into text, from the words its
/// compiler or interpreter was seen to use for it here: the bracket closed just before the } that ends the value, and only
/// inside text that takes values - JavaScript's backticks, Python's f-strings, Ruby's double quotes, Scala's s-strings,
/// C#'s $-strings and PHP's double quotes.
/// </summary>
public class BracketLeftOpenInsideTextTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private LocalFix? Fix(string rule, string language, string? code, string message, string fileName, string line)
    {
        var path = Path.Combine(_temp.Path, fileName);
        File.WriteAllText(path, line + "\n");
        var error = new ParsedError
        {
            LanguageId = language, Confidence = 90, RawText = message, FirstLineSequence = 0, ExceptionType = "SyntaxError", ErrorCode = code,
            Message = message, Frames = [new ErrorFrame { Order = 0, File = path, Line = 1, RawLine = "" }],
        };
        return LocalFixEngine.Rules.Single(each => each.Id == rule).Propose(new LocalFixContext { Error = error, SourceRoot = _temp.Path });
    }

    [Theory]
    [InlineData("js-bracket-left-open-in-text", "node", null, "missing ) after argument list", "main.js", "console.log(`Average: ${average(marks}`);", "console.log(`Average: ${average(marks)}`);")]
    [InlineData("js-bracket-left-open-in-text", "node", null, "Unexpected token '}'", "main.js", "console.log(`First: ${marks[0}`);", "console.log(`First: ${marks[0]}`);")]
    [InlineData("js-bracket-left-open-in-text", "node", "ERR_INVALID_TYPESCRIPT_SYNTAX", "Expected ',', got '}'", "main.ts", "console.log(`Average: ${average(marks}`);", "console.log(`Average: ${average(marks)}`);")]
    [InlineData("js-bracket-left-open-in-text", "node", "ERR_INVALID_TYPESCRIPT_SYNTAX", "Expected ']', got '}'", "main.ts", "console.log(`First: ${marks[0}`);", "console.log(`First: ${marks[0]}`);")]
    [InlineData("python-bracket-left-open-in-text", "python", null, "closing parenthesis '}' does not match opening parenthesis '('", "main.py", "print(f\"Average: {average(marks}\")", "print(f\"Average: {average(marks)}\")")]
    [InlineData("python-bracket-left-open-in-text", "python", null, "closing parenthesis '}' does not match opening parenthesis '['", "main.py", "print(f\"First: {marks[0}, {{kept}}\")", "print(f\"First: {marks[0]}, {{kept}}\")")]
    [InlineData("python-bracket-left-open-in-text", "python", null, "closing parenthesis '}' does not match opening parenthesis '('", "main.py", "print(rf'{len(marks} marks')", "print(rf'{len(marks)} marks')")]
    [InlineData("ruby-bracket-left-open-in-text", "ruby", null, "syntax error, unexpected '}', expecting ')'", "main.rb", "puts \"Average: #{average(marks}\"", "puts \"Average: #{average(marks)}\"")]
    [InlineData("scala-bracket-left-open-in-text", "scala", "E040", "')' expected, but '}' found", "main.scala", "  println(s\"Average: ${average(marks}\")", "  println(s\"Average: ${average(marks)}\")")]
    [InlineData("csharp-bracket-left-open-in-text", "msvc", "CS1026", ") expected", "Program.cs", "Console.WriteLine($\"Average: {Average(marks}\");", "Console.WriteLine($\"Average: {Average(marks)}\");")]
    [InlineData("csharp-bracket-left-open-in-text", "msvc", "CS1003", "Syntax error, ']' expected", "Program.cs", "Console.WriteLine($@\"First: {marks[0}\");", "Console.WriteLine($@\"First: {marks[0]}\");")]
    [InlineData("php-bracket-left-open-in-text", "php", null, "Unclosed '[' does not match '}'", "main.php", "echo \"First: {$marks[0}\" . PHP_EOL;", "echo \"First: {$marks[0]}\" . PHP_EOL;")]
    public void ABracketLeftOpenInsideAValueIsClosedBeforeItsEnd(string rule, string language, string? code, string message, string fileName, string line, string changedTo) =>
        Assert.Equal(changedTo, Fix(rule, language, code, message, fileName, line)?.NewLines.Single());

    [Theory]
    // Text that takes no values: single quotes in JavaScript and Ruby, a plain string in Python and C#, and Scala's without s.
    [InlineData("js-bracket-left-open-in-text", "node", null, "missing ) after argument list", "main.js", "console.log('Average: ${average(marks}');")]
    [InlineData("python-bracket-left-open-in-text", "python", null, "closing parenthesis '}' does not match opening parenthesis '('", "main.py", "print(\"Average: {average(marks}\")")]
    [InlineData("ruby-bracket-left-open-in-text", "ruby", null, "syntax error, unexpected '}', expecting ')'", "main.rb", "puts 'Average: #{average(marks}'")]
    [InlineData("scala-bracket-left-open-in-text", "scala", "E040", "')' expected, but '}' found", "main.scala", "  println(\"Average: ${average(marks}\")")]
    [InlineData("csharp-bracket-left-open-in-text", "msvc", "CS1026", ") expected", "Program.cs", "Console.WriteLine(\"Average: {Average(marks}\");")]
    // A { in code, not in text.
    [InlineData("csharp-bracket-left-open-in-text", "msvc", "CS1026", ") expected", "Program.cs", "if (ready) { Show(marks; }")]
    // {{ is a brace itself in an f-string, not a value.
    [InlineData("python-bracket-left-open-in-text", "python", null, "closing parenthesis '}' does not match opening parenthesis '('", "main.py", "print(f\"{{average(marks}}\")")]
    // Every bracket in the value closed.
    [InlineData("js-bracket-left-open-in-text", "node", null, "missing ) after argument list", "main.js", "console.log(`Average: ${average(marks)}`;")]
    // Another language's words.
    [InlineData("python-bracket-left-open-in-text", "ruby", null, "closing parenthesis '}' does not match opening parenthesis '('", "main.py", "print(f\"Average: {average(marks}\")")]
    public void WhatIsNotABracketLeftOpenInsideAValueIsLeftAlone(string rule, string language, string? code, string message, string fileName, string line) =>
        Assert.Null(Fix(rule, language, code, message, fileName, line));
}
