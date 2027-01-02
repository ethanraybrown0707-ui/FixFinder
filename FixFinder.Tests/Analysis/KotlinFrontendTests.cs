using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>Kotlin read by Axiom's own reader into the shared IR: what it reads and what it does not, and what a program's pieces become.</summary>
public class KotlinFrontendTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IrProgram> ReadAsync(params (string File, string Code)[] files)
    {
        var paths = new List<string>();
        foreach (var (file, code) in files)
        {
            paths.Add(Path.Combine(_temp.Path, file));
            await File.WriteAllTextAsync(paths[^1], code);
        }

        return await KotlinFrontend.ReadAsync(paths);
    }

    private async Task<IrFunction> FunctionAsync(string code, string name)
    {
        var program = await ReadAsync(("marks.kt", code));
        Assert.Empty(program.Problems);
        return program.AllFunctions.Single(function => function.Name == name);
    }

    private static IEnumerable<T> Parts<T>(IrFunction function) where T : Expr =>
        IrWalk.Statements(function.Body).SelectMany(IrWalk.Expressions).SelectMany(IrWalk.Within).OfType<T>();

    /// <summary>A file with every shape the language has, which Kotlin 2.5.0's own parser reads without an error.</summary>
    [Fact]
    public async Task EveryShapeIsReadAndGoneThroughByEveryCheck()
    {
        var program = await KotlinFrontend.ReadAsync([Path.Combine(KotlinSamples.Root, "Shapes", "shapes.kt")]);

        Assert.Empty(program.Problems);
        Assert.NotEmpty(program.AllFunctions);
        AbstractChecks.Run(program, new SourceText());
    }

    /// <summary>The programs Kotlin said it could not read.</summary>
    public static TheoryData<string> NotRead =>
        [.. KotlinSamples.NamesIn("Mistakes").Where(name => File.ReadAllText(Path.Combine(KotlinSamples.FolderOf("Mistakes", name), "said.txt")).Contains("syntax error", StringComparison.Ordinal))];

    /// <summary>A file Kotlin does not read is said to be unread, and the file beside it is read all the same.</summary>
    [Theory]
    [MemberData(nameof(NotRead))]
    public async Task WhatKotlinDoesNotReadIsNamed(string name)
    {
        var broken = Directory.EnumerateFiles(KotlinSamples.FolderOf("Mistakes", name), "*.kt").Single();
        var whole = Path.Combine(_temp.Path, "whole.kt");
        await File.WriteAllTextAsync(whole, "fun whole(): Int = 1\n");

        var program = await KotlinFrontend.ReadAsync([broken, whole]);

        Assert.Contains(Path.GetFileName(broken), Assert.Single(program.Problems), StringComparison.Ordinal);
        Assert.Contains(program.AllFunctions, function => function.Name == "whole");
    }

    /// <summary>A property is always of the object, whether or not this is written, so a variable of the same name is never taken for it.</summary>
    [Fact]
    public async Task APropertyIsTheObjectsAndAVariableIsNot()
    {
        var add = await FunctionAsync("class Account(var total: Int) {\n    fun add(amount: Int) {\n        total += amount\n        this.total = total\n    }\n}\n", "add");

        Assert.All(Parts<Member>(add).Where(member => member.MemberName == "total"), member => Assert.Equal("this", Assert.IsType<Name>(member.Target).Identifier));
        Assert.DoesNotContain(Parts<Name>(add), name => name.Identifier == "total");
    }

    /// <summary>fun Int.half() is asked of a number, and is a function given that number first.</summary>
    [Fact]
    public async Task AFunctionAddedToATypeIsGivenWhatItIsAskedOf()
    {
        var program = await ReadAsync(("marks.kt", "fun Int.half(): Int = this / 2\nfun show(mark: Int) = mark.half()\n"));
        Assert.Empty(program.Problems);

        var half = program.AllFunctions.Single(function => function.Name == "half");
        Assert.Equal("this", Assert.Single(half.Parameters).Name);

        var call = Assert.Single(Parts<Call>(program.AllFunctions.Single(function => function.Name == "show")));
        Assert.Equal("half", Assert.IsType<Name>(call.Callee).Identifier);
        Assert.Equal("mark", Assert.IsType<Name>(Assert.Single(call.Arguments).Value).Identifier);
    }

    /// <summary>!! says a value is there, which is asked of it and can fail, so it is kept as what it is.</summary>
    [Fact]
    public async Task SayingAValueIsThereIsKept()
    {
        var length = await FunctionAsync("fun length(name: String?): Int = name!!.length\n", "length");

        Assert.Contains(Parts<Opaque>(length), part => part.What == KotlinForms.SaidToBeThere);
    }

    /// <summary>A range that leaves its end out, and one that holds it, whose last place is one past the end: a check of Kotlin's lines says so, or the analyses do, or both, which a report joins into one.</summary>
    [Theory]
    [InlineData("for (i in 0 until marks.size) println(marks[i])", false)]
    [InlineData("for (i in 0..<marks.size) println(marks[i])", false)]
    [InlineData("for (i in marks.indices) println(marks[i])", false)]
    [InlineData("for (i in 0..marks.lastIndex) println(marks[i])", false)]
    [InlineData("for (i in 0..marks.size) println(marks[i])", true)]
    [InlineData("for (i in marks.size downTo 0) println(marks[i])", true)]
    public async Task OnlyARangeThatReachesTheSizeReadsPastTheEnd(string loop, bool readsPastTheEnd)
    {
        var program = await ReadAsync(("marks.kt", $"fun show(marks: IntArray) {{\n    {loop}\n}}\n\nfun main() = show(intArrayOf(40, 55))\n"));
        Assert.Empty(program.Problems);

        var followed = AbstractChecks.Run(program, new SourceText()).Any(finding => finding.CheckId == "analysis-index-out-of-range");
        var read = LogicPatterns.Scan(SourceFile.Read(Path.Combine(_temp.Path, "marks.kt"))!).Any(finding => finding.PatternId == "logic-kotlin-range-to-size");
        Assert.Equal(readsPastTheEnd, followed || read);
    }

    /// <summary>A loop over a range that holds nothing is said to start past its end, in the numbers as they are written.</summary>
    [Theory]
    [InlineData("10..1", "`i` would start past `1`")]
    [InlineData("1 downTo 5", "`i` would start past `5`")]
    [InlineData("5 until 5", "`i` would start at or past `5`")]
    public async Task ALoopOverNothingIsSaidInItsOwnNumbers(string range, string said)
    {
        var program = await ReadAsync(("marks.kt", $"fun main() {{\n    for (i in {range}) println(i)\n}}\n"));

        var never = Assert.Single(AbstractChecks.Run(program, new SourceText()), finding => finding.CheckId == "analysis-loop-never-runs");
        Assert.StartsWith(said, never.Message, StringComparison.Ordinal);
    }

    /// <summary>One file's function called from another is followed, as both are one program.</summary>
    [Fact]
    public async Task AFunctionOfAnotherFileIsFollowed()
    {
        var program = await ReadAsync(
            ("main.kt", "fun main() {\n    println(average(emptyList()))\n}\n"),
            ("stats.kt", "fun average(marks: List<Int>): Int = marks.sum() / marks.size\n"));
        Assert.Empty(program.Problems);

        var findings = AbstractChecks.Run(program, new SourceText());
        Assert.Contains(findings, finding => finding.CheckId == "analysis-division-by-zero" && Path.GetFileName(finding.Span.File) == "stats.kt");
    }

    /// <summary>What a text puts in is code and stays; the text, its quotes' insides and comments - which hold others - go.</summary>
    [Theory]
    [InlineData("val a = \"Total: $total of ${marks.size}\" // done", "val a = \"        total      marks.size \"        ")]
    [InlineData("val b = \"${if (x) \"yes\" else \"no\"}\"", "val b = \"  if (x)       else      \"")]
    [InlineData("val c = '\"' + \"\\\"}\"", "val c = ' ' + \"   \"")]
    [InlineData("/* one /* two */ still */ val d = 1", "                          val d = 1")]
    [InlineData("val `a // b` = 2", "val `a // b` = 2")]
    public void TextAndCommentsAreToldFromCode(string line, string code)
    {
        string? open = null;
        Assert.Equal(code, FixFinder.Core.LocalFixes.KotlinText.Mask(line, ref open));
        Assert.Null(open);
    }

    [Fact]
    public void ATextInThreeQuotesGoesOnToTheNextLineAndOneLeftOpenDoesNot()
    {
        string? open = null;
        FixFinder.Core.LocalFixes.KotlinText.Mask("val long = \"\"\"first", ref open);
        Assert.NotNull(open);
        Assert.Equal("                   .trim()", FixFinder.Core.LocalFixes.KotlinText.Mask("second { // \" } \"\"\".trim()", ref open));
        Assert.Null(open);

        FixFinder.Core.LocalFixes.KotlinText.Mask("println(\"never closed)", ref open);
        Assert.Null(open);
    }
}
