using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// A check of one statement reads each statement on a line, not only a line holding one: <c>s.trim();</c> written after
/// the declaration on the same line is thrown away as surely as on a line of its own, and its fix changes that statement
/// and keeps the rest of the line.
/// </summary>
public class StatementsOnOneLineTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private SourceFile Source(string name, string text)
    {
        var path = Path.Combine(_temp.Path, name);
        File.WriteAllText(path, text);
        return SourceFile.Read(path)!;
    }

    [Fact]
    public void ALineIsReadAsTheStatementsItHolds()
    {
        Assert.Equal(new[] { (0, "int a = 1;"), (10, " a++;"), (15, " print(a);") }, CodeText.Statements("int a = 1; a++; print(a);"));
        Assert.Equal(new[] { (0, "for (int i = 0; i < n; i++) "), (29, " total += i;") }, CodeText.Statements("for (int i = 0; i < n; i++) { total += i; } "));
        Assert.Equal(new[] { (0, "    s.trim();") }, CodeText.Statements("    s.trim();"));
        Assert.Empty(CodeText.Statements("   "));
        Assert.Equal(new[] { (0, "x = f(a; b)") }, CodeText.Statements("x = f(a; b)"));
    }

    [Theory]
    [InlineData("App.java", "class App {\n    static void main() {\n        String s = \" hello \"; s.trim(); System.out.println(s);\n    }\n}\n", 3,
        "        String s = \" hello \"; s = s.trim(); System.out.println(s);")]
    [InlineData("Program.cs", "class Program {\n    static void Main() {\n        string name = \"ada\"; name.ToUpper(); System.Console.WriteLine(name);\n    }\n}\n", 3,
        "        string name = \"ada\"; name = name.ToUpper(); System.Console.WriteLine(name);")]
    [InlineData("app.js", "let word = \" hi \"; word.trim(); console.log(word);\n", 1, "let word = \" hi \"; word = word.trim(); console.log(word);")]
    [InlineData("App.java", "class App {\n    static void main() {\n        if (ready) { String s = \" a \"; s.strip(); }\n    }\n}\n", 3,
        "        if (ready) { String s = \" a \"; s = s.strip(); }")]
    public void AResultThrownAwayAfterAnotherStatementIsFoundAndKept(string file, string code, int line, string expected)
    {
        var source = Source(file, code);

        var finding = Assert.Single(LogicPatterns.Scan(source), found => found.PatternId == "logic-result-discarded");

        Assert.Equal(line, finding.Line);
        Assert.Contains(expected, finding.Fix!.ApplyTo(source)!);
    }

    [Theory]
    [InlineData("App.java", "class App {\n    static void main() {\n        String s = \" hello \"; s = s.trim(); System.out.println(s);\n    }\n}\n")]
    [InlineData("App.java", "class App {\n    static void main() {\n        String s = \" hello \"; int n = s.trim().length(); System.out.println(n);\n    }\n}\n")]
    [InlineData("app.js", "let word = \" hi \"; console.log(word.trim()); word.length;\n")]
    public void AResultKeptOrUsedOnTheSameLineIsLeftAlone(string file, string code) =>
        Assert.DoesNotContain(LogicPatterns.Scan(Source(file, code)), found => found.PatternId == "logic-result-discarded");

    [Fact]
    public void AnIncrementLostAfterAnotherStatementIsFoundAndTheRestOfTheLineKept()
    {
        var source = Source("App.java", "class App {\n    static void main() {\n        int n = 0; n = n++; System.out.println(n); // counts\n    }\n}\n");

        var finding = Assert.Single(LogicPatterns.Scan(source), found => found.PatternId == "logic-lost-increment");

        Assert.Equal(3, finding.Line);
        Assert.Contains("        int n = 0; n++; System.out.println(n); // counts", finding.Fix!.ApplyTo(source)!);
    }

    [Fact]
    public void AFieldItsParameterHidesIsSetInPlaceOnALineOfSeveral()
    {
        var source = Source("Tally.java", "class Tally {\n    private int count;\n    private int total;\n" +
                                          "    Tally(int count) {\n        total = 0; count = count; // both set\n    }\n}\n");

        var finding = Assert.Single(LogicPatterns.Scan(source), found => found.PatternId == "logic-self-assignment");

        Assert.Equal(5, finding.Line);
        Assert.Contains("        total = 0; this.count = count; // both set", finding.Fix!.ApplyTo(source)!);
    }

    [Theory]
    [InlineData("App.java", "        double average = 5 / 2;\n", "it is 2, not 2.5", "        double average = (double) 5 / 2;")]
    [InlineData("Program.cs", "        double third = 1 / 3;\n", "it is 0, not about 0.3333", "        double third = (double) 1 / 3;")]
    [InlineData("app.c", "    float rate = 7 / 4; int n = 3;\n", "it is 1, not 1.75", "    float rate = (double) 7 / 4; int n = 3;")]
    public void TwoWholeNumbersWrittenOutThatLeaveARemainderAreSaidAsWhatTheyGive(string file, string code, string said, string expected)
    {
        var source = Source(file, code);

        var finding = Assert.Single(LogicPatterns.Scan(source), found => found.PatternId == "logic-integer-division");

        Assert.EndsWith(said, finding.Message, StringComparison.Ordinal);
        Assert.Contains(expected, finding.Fix!.ApplyTo(source)!);
    }

    [Theory]
    [InlineData("App.java", "        double half = 10 / 2;\n")]
    [InlineData("App.java", "        double none = 0 / 5;\n")]
    [InlineData("App.java", "        double broken = 5 / 0;\n")]
    public void TwoWholeNumbersWrittenOutThatDivideExactlyAreLeftAlone(string file, string code) =>
        Assert.DoesNotContain(LogicPatterns.Scan(Source(file, code)), found => found.PatternId == "logic-integer-division");
}
