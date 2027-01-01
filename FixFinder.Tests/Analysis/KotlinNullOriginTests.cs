using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>
/// How a Kotlin program is read to follow its null back: what the one !! on the line it stopped on was put after, which lines set a
/// variable, and when the change that skips the line is offered.
/// </summary>
public class KotlinNullOriginTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private SourceFile Program(string code)
    {
        var path = Path.Combine(_temp.Path, "marks.kt");
        File.WriteAllText(path, code);
        return SourceFile.Read(path)!;
    }

    /// <summary>Kotlin gives a !! that failed no message, so the line itself says what was null - when it has one !! alone.</summary>
    [Theory]
    [InlineData("println(grade!!.length)", "grade", null)]
    [InlineData("val found = find(names, \"Bob\")!!", null, "find")]
    [InlineData("println(\"a!!\" + best!!)", "best", null)]
    public void WhatWasNullIsReadFromTheLine(string line, string? name, string? method) =>
        Assert.Equal<(string?, string?)?>((name, method), KotlinNullOrigin.WhatWasNull(Program(line + "\n"), 1));

    [Theory]
    [InlineData("println(first!! + second!!)")]
    [InlineData("println(user.name!!.length)")]
    [InlineData("println(grades[name].length) // grade!!")]
    [InlineData("println(grade?.length)")]
    public void ALineThatDoesNotSayWhichWasNullGivesNothing(string line) =>
        Assert.Null(KotlinNullOrigin.WhatWasNull(Program(line + "\n"), 1));

    /// <summary>A line that sets a name and ends there; not a comparison, nor a value that goes on after an operator.</summary>
    [Theory]
    [InlineData("    var found: String? = null", true)]
    [InlineData("    val found = find(marks, \"Linus\")", true)]
    [InlineData("    found = value", true)]
    [InlineData("    found = value!!", true)]
    [InlineData("    val found = total +", false)]
    [InlineData("    found == value", false)]
    [InlineData("    founder = value", false)]
    public void ALineSettingTheNameIsOneThatEndsThere(string line, bool sets) =>
        Assert.Equal(sets, KotlinNullOrigin.Dialect.Sets("found").IsMatch(line));

    /// <summary>Only a function with its body in braces is followed.</summary>
    [Theory]
    [InlineData("private fun find(names: List<String>, wanted: String): String? {\n    return null\n}", "find")]
    [InlineData("fun <T> List<T>.pick(at: Int): T? {\n    return null\n}", "pick")]
    [InlineData("fun find(names: List<String>): String? = null", null)]
    public void AFunctionIsReadByItsBody(string code, string? name)
    {
        var lines = code.Split('\n');
        Assert.Equal(name, KotlinNullOrigin.Dialect.Functions(lines).SingleOrDefault()?.Name);
    }

    /// <summary>The check is offered for a line of its own, and not for a return or a declaration, whose skipping would leave the program without it.</summary>
    [Theory]
    [InlineData("fun main() {\n    val word: String? = null\n    println(word!!.uppercase())\n}\n", 3, "    if (word != null) {|        println(word!!.uppercase())|    }")]
    [InlineData("fun shout(word: String?): String {\n    return word!!.uppercase()\n}\n", 2, null)]
    [InlineData("fun main() {\n    val word: String? = null\n    val loud = word!!.uppercase()\n    println(loud)\n}\n", 3, null)]
    public void TheCheckIsOfferedOnlyForALineOfItsOwn(string program, int crashLine, string? lines)
    {
        var cause = new RootCause { Name = "word", Value = "null", CrashLine = crashLine, IntroducedLine = 1, IntroducedCode = "", Steps = [], Evidence = [], LinesInvolved = [1], WhatToDo = "" };

        var fix = KotlinNullOrigin.GuardFor(cause, Program(program), "uses word with !!");

        Assert.Equal(lines?.Split('|'), fix?.NewLines);
        if (fix is not null) Assert.Equal("kotlin-null-guard", fix.RuleId);
    }
}
