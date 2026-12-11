using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>
/// How a Scala program is read to follow its null back: what the JVM's message says was null, which lines set a variable,
/// which last line of a method is what the method gives back, and when the change that skips the line it stopped on is
/// offered.
/// </summary>
public class ScalaNullOriginTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>A local var changed inside a for is kept in a box, so the JVM names it best.elem: it is best that was null.</summary>
    [Theory]
    [InlineData("Cannot invoke \"String.length()\" because \"best.elem\" is null", "best", null)]
    [InlineData("Cannot invoke \"String.toUpperCase()\" because \"mark\" is null", "mark", null)]
    [InlineData("Cannot invoke \"String.trim()\" because the return value of \"Main$.lookup(scala.collection.immutable.List, String)\" is null", null, "lookup")]
    public void WhatWasNullIsReadFromTheJvmsMessage(string message, string? name, string? method)
    {
        Assert.Equal<(string?, string?)?>((name, method), ScalaNullOrigin.WhatWasNull(message));
    }

    [Fact]
    public void AMessageNamingNothingNullGivesNothing()
    {
        Assert.Null(ScalaNullOrigin.WhatWasNull("Index 3 out of bounds for length 3"));
    }

    /// <summary>
    /// The last line a method gives back: a value alone, in a method with = before its body and a result that is not Unit -
    /// not an assignment, a block's close, nor a line that goes on from the one above.
    /// </summary>
    [Theory]
    [InlineData("  def find(name: String): String = {\n    var found: String = null\n    found\n  }", 3)]
    [InlineData("  def lookup(names: List[String], wanted: String): String = {\n    names.find(_ == wanted).orNull\n  }", 2)]
    [InlineData("  def count(names: List[String]) = {\n    names.length\n  }", 2)]
    [InlineData("  def show(name: String): Unit = {\n    println(name)\n  }", 0)]
    [InlineData("  def show(name: String) {\n    println(name)\n  }", 0)]
    [InlineData("  def add(x: Int) = {\n    var total = 0\n    total += x\n  }", 0)]
    [InlineData("  def pick(x: Int): String = {\n    if (x > 0) {\n      \"up\"\n    } else {\n      \"down\"\n    }\n  }", 0)]
    [InlineData("  def names(people: List[String]): List[String] = {\n    people\n      .map(_.trim)\n  }", 0)]
    [InlineData("  def sum(a: Int, b: Int): Int = {\n    a +\n      b\n  }", 0)]
    [InlineData("  def one(): Int = {\n    1 }", 0)]
    public void TheLastLineGivenBackIsAValueAlone(string method, int line)
    {
        var (code, function) = Read(method);
        Assert.Equal(line == 0 ? null : line, code.LastLineGivenBack(function));
    }

    /// <summary>The line given back is printed at as a return is, and a name alone on it is the variable it gives back.</summary>
    [Fact]
    public void TheLastLineGivenBackIsOneOfTheMethodsReturns()
    {
        var (code, function) = Read("  def find(name: String): String = {\n    if (name.isEmpty) {\n      return null\n    }\n    var found = name\n    found\n  }");

        Assert.Equal(new[] { 3, 6 }, code.Returns(function));
        Assert.Equal("found", code.ReturnedName(6));
        Assert.Null(code.ReturnedName(3));
    }

    /// <summary>Only a language that gives back a last line has one: Java's last line is never read as given back.</summary>
    [Fact]
    public void JavaGivesBackOnlyWhatAReturnGives()
    {
        var lines = "class Main {\n    static String find() {\n        String found = null;\n        return found;\n    }\n}".Split('\n');
        var code = new BraceCode(JavaNullOrigin.Dialect, lines, JavaNullOrigin.Dialect.Blanked(lines));

        Assert.False(JavaNullOrigin.Dialect.GivesBackItsLastLine("    static String find() {"));
        Assert.Equal(new[] { 4 }, code.Returns(code.Unique["find"]));
    }

    /// <summary>A line that sets a name and ends there; not a comparison, a function's =&gt;, nor a value that goes on after an operator.</summary>
    [Theory]
    [InlineData("    var found: String = null", true)]
    [InlineData("    val found = find(marks, \"Linus\")", true)]
    [InlineData("    found = value", true)]
    [InlineData("    val found = total +", false)]
    [InlineData("    found == value", false)]
    [InlineData("    found => value", false)]
    public void ALineSettingTheNameIsOneThatEndsThere(string line, bool sets)
    {
        Assert.Equal(sets, ScalaNullOrigin.Dialect.Sets("found").IsMatch(line));
    }

    /// <summary>The check is offered for a line of its own, and not for the last line a method gives back, as skipping it changes what the method gives.</summary>
    [Theory]
    [InlineData("object Main {\n  def shout(word: String): String = {\n    word.toUpperCase\n  }\n}\n", 3, null)]
    [InlineData("object Main {\n  def main(args: Array[String]): Unit = {\n    var word: String = null\n    println(word.toUpperCase)\n  }\n}\n", 4,
        "    if (word != null) {|      println(word.toUpperCase)|    }")]
    public void TheCheckIsOfferedOnlyForALineOfItsOwn(string program, int crashLine, string? lines)
    {
        var path = Path.Combine(_temp.Path, "Main.scala");
        File.WriteAllText(path, program);

        var fix = ScalaNullOrigin.GuardFor(Cause("word", crashLine), SourceFile.Read(path)!, "calls toUpperCase on word");

        Assert.Equal(lines?.Split('|'), fix?.NewLines);
        if (fix is not null) Assert.Equal("scala-null-guard", fix.RuleId);
    }

    private static (BraceCode Code, BraceFunction Function) Read(string method)
    {
        var lines = method.Split('\n');
        var code = new BraceCode(ScalaNullOrigin.Dialect, lines, ScalaNullOrigin.Dialect.Blanked(lines));
        return (code, Assert.Single(code.Unique.Values));
    }

    private static RootCause Cause(string name, int crashLine) => new()
    {
        Name = name,
        Value = "null",
        CrashLine = crashLine,
        IntroducedLine = 1,
        IntroducedCode = "",
        Steps = [],
        Evidence = [],
        LinesInvolved = [1],
        WhatToDo = "",
    };
}
