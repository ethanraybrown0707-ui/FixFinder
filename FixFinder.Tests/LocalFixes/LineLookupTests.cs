using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using Xunit;

namespace FixFinder.Tests.LocalFixes;

/// <summary>
/// What is worked out once for all of a file's lines - the headings each is under, the lines each word is on, the function
/// each is in - gives, for every line and every word, what looking through the file for that one gives.
/// </summary>
public sealed class LineLookupTests
{
    private static readonly string[] Pieces =
    [
        "for item in items:", "if total > 0:", "{", "}", "", "   ", "total += item", "int count = 0;", "class Shelf {", "Get-Item $Total", "Total.empty?", "getItem(total)", "été = naïve_1",
    ];

    /// <summary>Lines of code at depths that go in and out, blank ones and braces alone among them: the same ones for the same seed.</summary>
    private static List<string> LinesOfCode(int seed)
    {
        var random = new Random(seed);
        var lines = new List<string>();
        var depth = 0;
        for (var line = 0; line < 200; line++)
        {
            depth = Math.Clamp(depth + random.Next(-2, 3), 0, 6);
            lines.Add(new string(random.Next(10) == 0 ? '\t' : ' ', depth) + Pieces[random.Next(Pieces.Length)]);
        }

        return lines;
    }

    /// <summary>The headings a line is under, found by going up the file from it.</summary>
    private static List<int> GoingUpFrom(List<string> lines, int line, bool pastBracesAlone)
    {
        static int Depth(string text) => text.Length - text.TrimStart().Length;

        var headings = new List<int>();
        var depth = Depth(lines[line]);
        for (var above = line - 1; above >= 0; above--)
        {
            if (lines[above].Trim().Length == 0 || pastBracesAlone && lines[above].Trim() == "{" || Depth(lines[above]) >= depth) continue;
            headings.Add(above);
            depth = Depth(lines[above]);
        }

        return headings;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void TheHeadingsALineIsUnderAreThoseFoundByGoingUpFromIt(int seed, bool pastBracesAlone)
    {
        var lines = LinesOfCode(seed);

        for (var line = 0; line < lines.Count; line++)
        {
            var headings = GoingUpFrom(lines, line, pastBracesAlone);
            Assert.Equal(headings, EnclosingLines.Of(lines, line, pastBracesAlone));
            if (!pastBracesAlone) Assert.Equal(headings.FirstOrDefault(-1), EnclosingLines.Closest(lines, line));
        }
    }

    [Theory]
    [InlineData("total", false)]
    [InlineData("total", true)]
    [InlineData("$Total", false)]
    [InlineData("item", false)]
    [InlineData("getItem", true)]
    [InlineData("naïve_1", false)]
    [InlineData("été", false)]
    [InlineData("missing", true)]
    public void TheLinesHoldingAWordAreThoseThatHaveItWhole(string name, bool inAnyCase)
    {
        var lines = LinesOfCode(5);
        var whole = new Regex($@"(?<!\w){Regex.Escape(name.TrimStart('$'))}(?!\w)", inAnyCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        var holding = Enumerable.Range(0, lines.Count).Where(line => whole.IsMatch(lines[line])).ToList();

        Assert.Equal(holding, WordLines.Holding(lines, name, inAnyCase));
        Assert.Equal(holding.Where(line => line is >= 40 and < 120), WordLines.HoldingBetween(lines, name, 40, 120, inAnyCase));
    }

    /// <summary>A name of two words is on the lines of its rarer one; a name with no word in it could be on any line.</summary>
    [Fact]
    public void ANameOfMoreThanOneWordIsLookedForByItsRarest()
    {
        string[] lines = ["Get-Item a", "Get-Content b", "Get-Item c", "Remove-Item d", "Get-Date"];

        Assert.Equal([0, 2, 3], WordLines.Holding(lines, "Get-Item"));
        Assert.Equal([4], WordLines.Holding(lines, "Get-Date"));
        Assert.Empty(WordLines.Holding(lines, "Get-Nothing"));
        Assert.Equal([0, 1, 2, 3, 4], WordLines.Holding(lines, "?"));
    }

    [Fact]
    public void TheWordsOfSomeLinesAreEveryWordOnThem()
    {
        string[] lines = ["left out", "self.size += 1", "Self.items", "and this"];

        var words = WordLines.Between(lines, 1, 3, StringComparer.Ordinal);

        Assert.Equal(["1", "Self", "items", "self", "size"], words.Order(StringComparer.Ordinal));
    }

    /// <summary>The function a line of C is in, found by going up to the line outside every brace and down to the one before the next.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void TheFunctionEachLineIsInIsTheOneFoundFromThatLine(int seed)
    {
        var lines = LinesOfCode(seed);
        var depths = Brackets.BraceDepths(lines);

        var functions = CCode.EnclosingFunctions(lines);

        for (var line = 0; line < lines.Count; line++)
        {
            var header = line;
            while (header > 0 && depths[header] > 0) header--;
            if (lines[header].Trim() == "{" && header > 0) header--;
            var end = line;
            while (end + 1 < lines.Count && depths[end + 1] > 0) end++;

            Assert.Equal((header, end), functions[line]);
        }
    }
}
