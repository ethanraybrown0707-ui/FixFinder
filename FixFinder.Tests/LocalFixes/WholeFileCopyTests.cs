using System.Text;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>
/// A copy of a whole file with a change in it - what every change is compiled in - is made with one array of its bytes and
/// one of its lines, and is the same, byte for byte and line for line, as when it was joined into a text and encoded.
/// </summary>
public class WholeFileCopyTests
{
    private static readonly string[][] LinesTried =
    [
        [],
        [""],
        ["", ""],
        ["int x = 1;"],
        ["public class Shop {", "    static int perBox() { return 0; }", "", "}"],
        ["String café = \"crème brûlée\";", "// 😀 two characters of UTF-16, four bytes of UTF-8", "char lone = '\uD800';", "    \t"],
    ];

    private static SourceFile FileOf(string[] lines, string lineEnding, bool endsWithNewline, bool byteOrderMark) => new()
    {
        Path = "Shop.java",
        Lines = new SourceFile.ReadLines(lines),
        LineEnding = lineEnding,
        EndsWithNewline = endsWithNewline,
        HasByteOrderMark = byteOrderMark,
    };

    /// <summary>The bytes as they were made before: the lines joined into one text, the last line ending added, and encoded.</summary>
    private static byte[] JoinedAndEncoded(SourceFile file, IReadOnlyList<string> lines)
    {
        var text = string.Join(file.LineEnding, lines) + (file.EndsWithNewline ? file.LineEnding : "");
        var encoding = new UTF8Encoding(file.HasByteOrderMark);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
    }

    [Fact]
    public void TheBytesOfACopyAreThoseOfItsLinesJoinedAndEncoded()
    {
        foreach (var lines in LinesTried)
        foreach (var lineEnding in new[] { "\n", "\r\n" })
        foreach (var endsWithNewline in new[] { true, false })
        foreach (var byteOrderMark in new[] { true, false })
        {
            var file = FileOf(lines, lineEnding, endsWithNewline, byteOrderMark);
            Assert.Equal(JoinedAndEncoded(file, lines), file.Render(lines));
        }
    }

    /// <summary>The lines of a change, as they were made before: those before it, the change's own, and those after it.</summary>
    private static List<string> TakenAndSkipped(SourceFile file, LocalFix fix) =>
        [.. file.Lines.Take(fix.StartLine - 1), .. fix.NewLines, .. file.Lines.Skip(fix.StartLine - 1 + fix.RemoveCount)];

    private static LocalFix FixOf(int startLine, int removeCount, params string[] newLines) => new()
    {
        RuleId = "test", Title = "test", Explanation = "test", File = "Shop.java", StartLine = startLine, RemoveCount = removeCount, NewLines = newLines,
    };

    [Fact]
    public void TheLinesOfAChangeAreThoseBeforeItItsOwnAndThoseAfterIt()
    {
        var file = FileOf(["one", "two", "three", "four", "five"], "\n", true, false);
        LocalFix[] fixes =
        [
            FixOf(1, 0, "zero"), FixOf(1, 1, "ONE"), FixOf(3, 1, "THREE", "three and a half"), FixOf(3, 2), FixOf(5, 1, "FIVE"),
            FixOf(6, 0, "six"), FixOf(1, 5), FixOf(1, 5, "all"), FixOf(2, 0),
        ];

        foreach (var fix in fixes) Assert.Equal(TakenAndSkipped(file, fix), fix.ApplyTo(file));
    }

    [Fact]
    public void AChangeOutsideTheFileGivesNoLines()
    {
        var file = FileOf(["one", "two"], "\n", true, false);

        Assert.Null(FixOf(0, 0, "zero").ApplyTo(file));
        Assert.Null(FixOf(2, 2, "two").ApplyTo(file));
        Assert.Null(FixOf(1, -1, "one").ApplyTo(file));
    }
}
