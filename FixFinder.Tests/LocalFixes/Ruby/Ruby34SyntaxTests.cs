using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests;

/// <summary>
/// Ruby 3.4 reads a program with a new parser, which shows the lines and puts each of its messages after ^~~~ marks under them, often
/// more than one. Each program here is with what Ruby 3.4.13 printed for it - and Ruby 4.1.0, where it shows other lines.
/// </summary>
public class Ruby34SyntaxTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string MissingEnd = "def total(marks)\n  marks.sum\n\nputs total([1, 2])\n";

    /// <summary>The program, what Ruby printed after its own name, the message read from it, and the rule with the lines it gives.</summary>
    public static TheoryData<string, string, string, string, string> Refused => new()
    {
        {
            MissingEnd,
            "main.rb:4: syntax errors found (SyntaxError)\n  2 |   marks.sum\n  3 | \n> 4 | puts total([1, 2])\n    |                   ^ unexpected end-of-input, assuming it is closing the parent top level context\n> 5 | \n    | ^ expected an `end` to close the `def` statement",
            "expected an `end` to close the `def` statement", "ruby-missing-end", "end"
        },
        {
            MissingEnd,
            "main.rb:4: syntax errors found (SyntaxError)\n> 1 | def total(marks)\n    | ^~~ expected an `end` to close the `def` statement\n  2 |   marks.sum\n  3 | \n> 4 | puts total([1, 2])\n    |                   ^ unexpected end-of-input, assuming it is closing the parent top level context",
            "expected an `end` to close the `def` statement", "ruby-missing-end", "end"
        },
        {
            "mark = 70\nif mark > 80\n  puts \"high\"\nelse if mark > 50\n  puts \"pass\"\nend\n",
            "main.rb:6: syntax errors found (SyntaxError)\n  4 | else if mark > 50\n  5 |   puts \"pass\"\n> 6 | end\n    |    ^ unexpected end-of-input, assuming it is closing the parent top level context\n> 7 | \n    | ^ expected an `end` to close the `else` clause",
            "expected an `end` to close the `else` clause", "ruby-else-if", "elsif mark > 50"
        },
        {
            "mark = 70\nif mark > 50\n  puts \"pass\"\nend\nend\nputs \"done\"\n",
            "main.rb:5: syntax error found (SyntaxError)\n  3 |   puts \"pass\"\n  4 | end\n> 5 | end\n    | ^~~ unexpected 'end', ignoring it\n  6 | puts \"done\"",
            "unexpected 'end', ignoring it", "ruby-extra-end", ""
        },
        {
            "[70, 80].each |mark|\n  puts mark\nend\n",
            "main.rb:2: syntax errors found (SyntaxError)\n  1 | [70, 80].each |mark|\n> 2 |   puts mark\n    |        ^~~~ unexpected local variable or method, expecting end-of-input\n> 3 | end\n    | ^~~ unexpected 'end', ignoring it",
            "unexpected local variable or method, expecting end-of-input", "ruby-missing-do", "[70, 80].each do |mark|"
        },
        {
            "total = 0\n[70, 80].each |mark|\n  total += mark\nend\nputs total\n",
            "main.rb:4: syntax error found (SyntaxError)\n  2 | [70, 80].each |mark|\n  3 |   total += mark\n> 4 | end\n    | ^~~ unexpected 'end', ignoring it\n  5 | puts total",
            "unexpected 'end', ignoring it", "ruby-missing-do", "[70, 80].each do |mark|"
        },
        {
            "x = 1\nif x > 0:\n  puts x\nend\n",
            "main.rb:2: syntax errors found (SyntaxError)\n  1 | x = 1\n> 2 | if x > 0:\n    |         ^ unexpected ':', ignoring it\n    |         ^ expected `then` or `;` or '\\n'\n  3 |   puts x\n  4 | end",
            "unexpected ':', ignoring it", "ruby-python-colon", "if x > 0"
        },
        {
            "puts(1 + 2\nputs 3\n",
            "main.rb:2: syntax errors found (SyntaxError)\n  1 | puts(1 + 2\n> 2 | puts 3\n    | ^~~~ unexpected local variable or method, expecting end-of-input\n    | ^~~~ unexpected local variable or method; expected a `)` to close the arguments",
            "unexpected local variable or method; expected a `)` to close the arguments", "ruby-unclosed-bracket", "puts(1 + 2)"
        },
        {
            "x = (1 + 2\nputs x\n",
            "main.rb:2: syntax errors found (SyntaxError)\n  1 | x = (1 + 2\n> 2 | puts x\n    |       ^ unexpected end-of-input, assuming it is closing the parent top level context\n> 3 | \n    | ^ expected a matching `)`",
            "expected a matching `)`", "ruby-unclosed-bracket", "x = (1 + 2)"
        },
        {
            "name = \"Ada\nputs name\n",
            "main.rb:2: syntax error found (SyntaxError)\n  1 | name = \"Ada\n> 2 | puts name\n    |          ^ unterminated string meets end of file",
            "unterminated string meets end of file", "ruby-unterminated-string", "name = \"Ada\""
        },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void WhatTheNewParserSaysIsReadAndPutRight(string program, string printed, string message, string ruleId, string newLines)
    {
        var (error, change) = Read(program, "ruby: " + printed);

        Assert.Equal(message, error.Message);
        Assert.NotNull(change);
        Assert.Equal((ruleId, newLines), (change.RuleId, string.Join("\n", change.NewLines)));
    }

    /// <summary>Ruby 3.3 stops at the end as well when the do before it was left out: taking that end out would leave a program that still does not work.</summary>
    [Fact]
    public void AnEndWhoseDoWasLeftOutIsNotTakenOut()
    {
        var (_, change) = Read("total = 0\n[70, 80].each |mark|\n  total += mark\nend\nputs total\n", "ruby: main.rb:4: syntax error, unexpected `end' (SyntaxError)");

        Assert.Equal("ruby-missing-do", change?.RuleId);
        Assert.Equal(2, change?.StartLine);
    }

    private (ParsedError Error, LocalFix? Change) Read(string program, string printed)
    {
        File.WriteAllText(Path.Combine(_temp.Path, "main.rb"), program);
        var lines = Fixtures.FromText(printed);
        var error = new ParserRegistry().Parse(lines);
        Assert.NotNull(error);

        var context = new LocalFixContext { Error = error, SourceRoot = _temp.Path, Output = lines };
        ILocalFixRule[] rules =
        [
            new RubyElseIf(), new RubyMissingEnd(), new RubyExtraEnd(), new RubyMissingDo(), new RubyPythonColon(), new RubyUnclosedBracket(), new RubyUnterminatedString(),
        ];
        return (error, rules.Select(rule => rule.Propose(context)).FirstOrDefault(change => change is not null));
    }
}
