using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Tests;

/// <summary>Bash's messages read, each as Bash 5.3.15 printed it, and a script's lines told into code and text.</summary>
public class BashParserTests
{
    private static readonly BashParser Parser = new();

    private static CapturedLine[] Said(params string[] lines) => [.. lines.Select((line, index) => new CapturedLine(index + 1, StreamKind.StdErr, line, TimeSpan.Zero))];

    /// <summary>The line repeated under a syntax error is part of it, and not an error of its own.</summary>
    [Fact]
    public void ASyntaxErrorIsReadWithTheLineBashRepeats()
    {
        var error = Parser.Parse(Said("marks.sh: line 3: syntax error near unexpected token `{'", "marks.sh: line 3: `if (mark > 50) {'"));

        Assert.Equal(BashParser.SyntaxError, error?.ExceptionType);
        Assert.Equal(3, error?.CulpritFrame?.Line);
        Assert.Contains("`if (mark > 50) {'", error!.RawText);
    }

    /// <summary>A block never closed is met at the file's end; the message says where it began, and that is its line.</summary>
    [Theory]
    [InlineData("marks.sh: line 8: syntax error: unexpected end of file from `if' command on line 3", 3)]
    [InlineData("marks.sh: line 3: unexpected EOF while looking for matching `\"'", 3)]
    public void WhatIsNeverClosedIsPlacedWhereBashSaysItBegan(string said, int line) =>
        Assert.Equal(line, Parser.Parse(Said(said))?.CulpritFrame?.Line);

    /// <summary>A [[ ]] closed with ] is said in three lines, all of one mistake.</summary>
    [Fact]
    public void TheLinesOfAMistakeInATestAreOneError()
    {
        var lines = Said("marks.sh: line 3: syntax error in conditional expression: unexpected token `]'", "marks.sh: line 3: syntax error near `;'", "marks.sh: line 3: `if [[ $mark -gt 50 ]; then'");

        Assert.Equal(3, Parser.Parse(lines)!.RawText.Split('\n').Length);
        Assert.Empty(BashParser.RunErrors(lines));
    }

    /// <summary>Bash goes on past each of these, so a run can print several, and each is an error of its own.</summary>
    [Fact]
    public void EveryErrorARunPrintedIsRead()
    {
        var errors = BashParser.RunErrors(Said(
            "marks.sh: line 2: ehco: command not found", "marks.sh: line 4: total / count : division by 0 (error token is \"count \")", "marks.sh: line 6: [: seventy: integer expected"));

        Assert.Equal([2, 4, 6], errors.Select(error => error.CulpritFrame!.Line!.Value));
        Assert.All(errors, error => Assert.Equal(BashParser.RuntimeError, error.ExceptionType));
        Assert.All(errors, error => Assert.Equal("an error", BashParser.CarriedOnPast(error)));
    }

    /// <summary>Bash says its errors on standard error: a line a script prints that looks like one is the script's own.</summary>
    [Fact]
    public void WhatAScriptPrintsIsNotTakenForAnError() =>
        Assert.Empty(BashParser.RunErrors([new CapturedLine(1, StreamKind.StdOut, "marks.sh: line 2: ehco: command not found", TimeSpan.Zero)]));

    [Fact]
    public void APathAsBashWritesItIsReadAsWindowsWritesIt()
    {
        if (!OperatingSystem.IsWindows()) return;

        Assert.Equal(@"C:\work\marks.sh", Parser.Parse(Said("/c/work/marks.sh: line 2: ehco: command not found"))?.CulpritFrame?.File);
    }

    /// <summary>What stands in quotes, in a here-document or after # is text; the quotes stay, and every line keeps its length.</summary>
    [Theory]
    [InlineData("echo \"if then\" # fi", "echo \"       \"     ")]
    [InlineData("echo 'done' && ls", "echo '    ' && ls")]
    [InlineData("echo \"a \\\" b\"; ls", "echo \"      \"; ls")]
    [InlineData("echo ${#marks} $# a#b", "echo ${#marks} $# a#b")]
    [InlineData("cat <<END\nif [ x\nEND\nls", "cat <<END\n      \n   \nls")]
    [InlineData("cat <<-'END'\n\tdone\n\tEND\nls", "cat <<-'   '\n     \n    \nls")]
    [InlineData("grep x <<< \"done\"\nls", "grep x <<< \"    \"\nls")]
    [InlineData("echo \"one\ntwo\" three", "echo \"   \n   \" three")]
    public void ALinesTextIsToldFromItsCode(string code, string expected)
    {
        string? open = null;

        Assert.Equal(expected, string.Join("\n", code.Split('\n').Select(line => BashText.Mask(line, ref open))));
        Assert.Null(open);
    }
}
