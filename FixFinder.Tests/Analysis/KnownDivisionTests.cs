using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// A division of two whole numbers that are both known on a path - the middle of a search, half a list's length - is
/// worked out there and then, as the language divides, so the list can be read at it and the path goes on decided: a
/// search that reads past the end of a list it was given in full is reported, and one that does not stays quiet.
/// </summary>
public class KnownDivisionTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IReadOnlyList<AnalysisFinding>> CSharp(string code)
    {
        var path = Path.Combine(_temp.Path, "Sample.cs");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await CSharpFrontend.ReadAsync([path]), new SourceText());
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> Python(string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "sample.py");
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        return AbstractChecks.Run(await PythonFrontend.ReadAsync([path], python), new SourceText());
    }

    private static string Summary(IEnumerable<AnalysisFinding> findings) =>
        string.Join("; ", findings.Select(f => $"{f.CheckId} line {f.Span.Line} [{f.FoundBy}] {f.Message}"));

    [Fact]
    public async Task ASearchWrittenOnOneLineThatReadsPastTheEndOfItsListIsReported()
    {
        const string code = "class Grades\n{\n    static int Find()\n    {\n" +
                            "        int[] marks = { 2, 9, 14, 20, 31, 47 }; int first = 0, last = marks.Length; while (first <= last) { int centre = (first + last) / 2; if (marks[centre] == 50) return centre; if (marks[centre] < 50) first = centre + 1; else last = centre - 1; } return -1;\n" +
                            "    }\n}\n";

        var findings = await CSharp(code);

        var past = Assert.Single(findings, f => f.CheckId == "analysis-index-out-of-range");
        Assert.Equal(5, past.Span.Line);
        Assert.Equal(SymbolicChecks.FoundBy, past.FoundBy);
        Assert.Contains("`centre` is always outside the list", past.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSameSearchKeptWithinItsListIsLeftAlone()
    {
        const string code = "class Grades\n{\n    static int Find()\n    {\n" +
                            "        int[] marks = { 2, 9, 14, 20, 31, 47 };\n        int first = 0, last = marks.Length - 1;\n" +
                            "        while (first <= last)\n        {\n            int centre = (first + last) / 2;\n" +
                            "            if (marks[centre] == 50) return centre;\n            if (marks[centre] < 50) first = centre + 1;\n" +
                            "            else last = centre - 1;\n        }\n        return -1;\n    }\n}\n";

        var findings = await CSharp(code);

        Assert.DoesNotContain(findings, f => f.CheckId == "analysis-index-out-of-range");
    }

    [Fact]
    public async Task HalfAListsLengthBoundsALoopExactly()
    {
        // Reversing a list in place goes round length / 2 times: worked out, the loop's turns are known, so its swaps are
        // followed to the end and nothing is said of them.
        const string code = "class Order\n{\n    static int Reverse()\n    {\n        int[] row = { 5, 1, 4, 2, 3 };\n" +
                            "        for (int i = 0; i < row.Length / 2; i++)\n        {\n            int held = row[i];\n" +
                            "            row[i] = row[row.Length - 1 - i];\n            row[row.Length - 1 - i] = held;\n        }\n" +
                            "        return row[0];\n    }\n}\n";

        var findings = await CSharp(code);

        Assert.True(findings.All(f => f.CheckId != "analysis-index-out-of-range"), Summary(findings));
    }

    [Fact]
    public async Task CSharpDividesTowardsZero()
    {
        // -7 / 2 is -3 in C#, so order[2] is read: 5, past the end of stock. Rounded down it would be order[1], 0, which
        // stock has - only the number worked out exactly can say which item of order is read.
        var findings = await CSharp("class Shelf\n{\n    static int Pick()\n    {\n        int[] stock = { 4, 5, 6 };\n" +
                                    "        int[] order = { 1, 0, 5, 2 };\n        return stock[order[-7 / 2 + 5]];\n    }\n}\n");

        var past = Assert.Single(findings, f => f.CheckId == "analysis-index-out-of-range");
        Assert.Equal(7, past.Span.Line);
        Assert.Contains("is always outside the list", past.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PythonFloorDividesDownwards()
    {
        // -7 // 2 is -4 in Python, so order[-4] is read: 5, past the end of stock. Rounded towards zero it would be
        // order[-3], 0, which stock has.
        if (await Python("def pick():\n    stock = [4, 5, 6]\n    order = [5, 0, 1, 1]\n    return stock[order[-7 // 2]]\n") is not { } findings) return;

        var past = Assert.Single(findings, f => f.CheckId == "analysis-index-out-of-range");
        Assert.Equal(4, past.Span.Line);
        Assert.Contains("is always outside the list", past.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PythonsRemainderTakesTheDivisorsSign()
    {
        // -7 % 3 is 2 in Python, so order[2] is read: 5, past the end of stock. Rounded towards zero the remainder would
        // be -1, and order[-1] is 1, which stock has.
        if (await Python("def pick():\n    stock = [4, 5, 6]\n    order = [0, 0, 5, 1]\n    return stock[order[-7 % 3]]\n") is not { } findings) return;

        var past = Assert.Single(findings, f => f.CheckId == "analysis-index-out-of-range");
        Assert.Equal(4, past.Span.Line);
        Assert.Contains("is always outside the list", past.Message, StringComparison.Ordinal);
    }
}
