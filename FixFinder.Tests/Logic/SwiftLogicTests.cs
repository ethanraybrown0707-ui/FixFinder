using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Tests;

/// <summary>
/// Every logic check Swift has, on a program with the mistake it looks for and on the same program put right: it is found once, its change
/// makes the one the other, and nothing at all is said of the right one. Each pair was built and run with Swift 6.4.4.
/// </summary>
public class SwiftLogicTests
{
    private const string Prefix = "logic-swift-";

    /// <summary>One whose mistake can be put right in more than one way, so that no change is offered: a question for whoever wrote it.</summary>
    private const string WithNoChange = "not-found-as-position";

    public static TheoryData<string> Checks => SwiftSamples.Names("Logic");

    [Theory]
    [MemberData(nameof(Checks))]
    public void TheMistakeIsFoundAndItsChangeMakesTheRightProgram(string check)
    {
        var wrong = SourceFile.Read(SwiftSamples.FileOf("Logic", check, "wrong"))!;
        var right = SourceFile.Read(SwiftSamples.FileOf("Logic", check, "right"))!;

        var found = Assert.Single(LogicPatterns.Scan(wrong));
        Assert.Equal(Prefix + check, found.PatternId);

        if (check == WithNoChange) Assert.Null(found.Fix);
        else Assert.Equal(right.Lines, found.Fix!.ApplyTo(wrong));
    }

    [Theory]
    [MemberData(nameof(Checks))]
    public void NothingIsSaidOfTheRightProgram(string check) =>
        Assert.Empty(LogicPatterns.Scan(SourceFile.Read(SwiftSamples.FileOf("Logic", check, "right"))!));

    /// <summary>A check added for Swift comes with a pair here, so that none is said to work that was never seen to.</summary>
    [Fact]
    public void EveryCheckHasAPair()
    {
        var checks = LogicPatterns.All.Where(pattern => pattern.Extensions.Contains(".swift")).Select(pattern => pattern.Id).Order(StringComparer.Ordinal);
        Assert.Equal(checks, SwiftSamples.NamesIn("Logic").Select(name => Prefix + name).Order(StringComparer.Ordinal));
    }

    /// <summary>Code that looks like one of Swift's own mistakes and is right.</summary>
    [Theory]
    // A class taken out of an array is the same object, so what is changed is the one in the array.
    [InlineData("final class Student {\n    var mark = 50\n}\n\nlet students = [Student()]\nvar first = students[0]\nfirst.mark = 60\nprint(students[0].mark)\n")]
    // The copy is what was wanted: it is read afterwards.
    [InlineData("struct Student {\n    var mark: Int\n}\n\nlet students = [Student(mark: 50)]\nvar first = students[0]\nfirst.mark = 60\nprint(first.mark)\n")]
    // A struct is copied into each place, so each has its own.
    [InlineData("struct Seat {\n    var taken = false\n}\n\nvar seats = Array(repeating: Seat(), count: 3)\nseats[0].taken = true\nprint(seats[2].taken)\n")]
    // The last time round is kept from asking.
    [InlineData("let marks = [70, 80]\nfor i in 0...marks.count {\n    if i < marks.count { print(marks[i]) } else { print(\"end\") }\n}\n")]
    // What the function reads is there by the time it is called.
    [InlineData("func show() {\n    print(total)\n}\n\nlet total = 60\nshow()\n")]
    // A parameter copied so that it can be changed, and a second name that starts as it does.
    [InlineData("func arranged(_ n: Int, _ k: Int) -> Int {\n    var n = n\n    var answer = n\n    for _ in 1..<k {\n        n -= 1\n        answer *= n\n    }\n    return answer\n}\n\nprint(arranged(5, 3))\n")]
    public void CodeThatIsRightIsLeftAlone(string code)
    {
        using var folder = new TempFolder();
        var program = Path.Combine(folder.Path, "main.swift");
        File.WriteAllText(program, code);

        Assert.Empty(LogicPatterns.Scan(SourceFile.Read(program)!));
    }

    /// <summary>The names a call gives its values are taken out before a check reads it, with the columns left as they were; the ? and : of a choice stay.</summary>
    [Theory]
    [InlineData("find(3, in: marks)", "find(3,     marks)")]
    [InlineData("func find(_ wanted: Int, in marks: [Int]) -> Int? {", "func find(  wanted: Int,    marks: [Int]) -> Int? {")]
    [InlineData("show(ready ? first : second)", "show(ready ? first : second)")]
    [InlineData("let ages = [name: 3, other: 4]", "let ages = [name: 3, other: 4]")]
    [InlineData("let (width, height): (Int, Int) = size", "let (width, height): (Int, Int) = size")]
    [InlineData("init(value: Int, next node: Node?) {", "init(value: Int,      node: Node?) {")]
    public void ACallIsReadWithoutTheNamesOfItsValues(string line, string read) =>
        Assert.Equal(read, Assert.Single(SwiftLabels.Blanked([line])));

    [Fact]
    public void ACallThatGoesOnOverLinesIsReadWithoutThemToo() =>
        Assert.Equal(["find(", "      3,", "        marks)"], SwiftLabels.Blanked(["find(", "  of: 3,", "    in: marks)"]));
}
