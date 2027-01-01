using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>What is followed the same way in every language whose values are followed, asked of several of them.</summary>
public class EveryLanguageFollowedTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>What the analyses say of a program, or null where its language's own tools, which the reader asks, are not installed.</summary>
    private async Task<IReadOnlyList<AnalysisFinding>?> FoundAsync(string file, string code)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code);
        if (await AnyReader.ReadAsync(path) is not { } program) return null;

        Assert.Empty(program.Problems);
        return AbstractChecks.Run(program, new SourceText());
    }

    /// <summary>Spaces round a typed number change nothing of it, so the number to type is said as surely as without them.</summary>
    [Theory]
    [InlineData("share.py", "people = int(input(\"How many? \").strip())\nprint(12 // people)\n", 2)]
    [InlineData("Share.java", "import java.util.Scanner;\n\nclass Share {\n    public static void main(String[] args) {\n        int people = Integer.parseInt(new Scanner(System.in).nextLine().trim());\n        if (people < 0) return;\n        System.out.println(12 / people);\n    }\n}\n", 7)]
    [InlineData("share.cs", "using System;\n\nint people = int.Parse(Console.ReadLine()!.Trim());\nif (people < 0) return;\nConsole.WriteLine(12 / people);\n", 5)]
    [InlineData("share.php", "<?php\n$people = (int) trim(fgets(STDIN));\nif ($people < 0) exit;\necho intdiv(12, $people);\n", 4)]
    [InlineData("share.kt", "fun main() {\n    val people = readln().trim().toInt()\n    println(12 / people)\n}\n", 3)]
    public async Task ATypedNumberTrimmedFirstIsTheNumberTyped(string file, string code, int line)
    {
        if (await FoundAsync(file, code) is not { } findings) return;

        var divided = Assert.Single(findings, finding => finding.CheckId == "analysis-division-by-zero");
        Assert.Equal(line, divided.Span.Line);
        Assert.Contains("is 0 when the number typed at line ", divided.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A function written inside another uses the other's collections, and what each was made as is known there: a list is looked through
    /// from its start each time it is searched, and a set is not.
    /// </summary>
    [Theory]
    [InlineData("walk.py", "def reached(graph, start):\n    seen = {0}\n\n    def visit(node):\n        seen.{1}(node)\n        for each in graph[node]:\n            if each not in seen:\n                visit(each)\n\n    visit(start)\n    return seen\n\n\nprint(reached({{1: [2, 3], 2: [3], 3: []}}, 1))\n", "[]", "append", "set()", "add", 7)]
    [InlineData("walk.js", "function reached(graph, start) {{\n  const seen = {0};\n  function visit(node) {{\n    seen.{1}(node);\n    for (const each of graph[node]) {{\n      if (!seen.{2}(each)) visit(each);\n    }}\n  }}\n  visit(start);\n  return seen;\n}}\n\nconsole.log(reached({{ 1: [2, 3], 2: [3], 3: [] }}, 1));\n", "[]", "push", "new Set()", "add", 6)]
    [InlineData("walk.cs", "using System;\nusing System.Collections.Generic;\n\nstatic ICollection<int> Reached(Dictionary<int, int[]> graph, int start)\n{{\n    var seen = new {0}<int>();\n\n    void Visit(int node)\n    {{\n        seen.{1}(node);\n        foreach (var each in graph[node])\n        {{\n            if (!seen.Contains(each)) Visit(each);\n        }}\n    }}\n\n    Visit(start);\n    return seen;\n}}\n\nConsole.WriteLine(Reached(new Dictionary<int, int[]> {{ [1] = [2, 3], [2] = [3], [3] = [] }}, 1).Count);\n", "List", "Add", "HashSet", "Add", 13)]
    [InlineData("walk.kt", "fun reached(graph: Map<Int, List<Int>>, start: Int): Collection<Int> {{\n    val seen = {0}<Int>()\n    fun visit(node: Int) {{\n        seen.{1}(node)\n        for (each in graph.getValue(node)) {{\n            if (each !in seen) visit(each)\n        }}\n    }}\n    visit(start)\n    return seen\n}}\n\nfun main() = println(reached(mapOf(1 to listOf(2, 3), 2 to listOf(3), 3 to listOf()), 1))\n", "mutableListOf", "add", "mutableSetOf", "add", 6)]
    public async Task ACollectionOfTheFunctionAroundIsKnownForWhatItIs(string file, string code, string list, string addsToList, string set, string addsToSet, int line)
    {
        if (await FoundAsync(file, string.Format(code, list, addsToList, "includes")) is not { } ofTheList) return;
        var ofTheSet = await FoundAsync(file, string.Format(code, set, addsToSet, "has"));

        var searched = Assert.Single(ofTheList, finding => finding.CheckId == "analysis-repeated-search");
        Assert.Equal(line, searched.Span.Line);
        Assert.DoesNotContain("If `seen` is", searched.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ofTheSet!, finding => finding.CheckId == "analysis-repeated-search");
    }

    /// <summary>The exception an index past the end stops the program with is the one that language raises for what is indexed.</summary>
    [Theory]
    [InlineData("Marks.java", "class Marks {\n    static int last(int[] marks) { return marks[marks.length]; }\n}\n", 2, "ArrayIndexOutOfBoundsException")]
    [InlineData("array.kt", "fun last(marks: IntArray): Int = marks[marks.size]\n", 1, "ArrayIndexOutOfBoundsException")]
    [InlineData("list.kt", "fun last(marks: List<Int>): Int = marks[marks.size]\n", 1, " IndexOutOfBoundsException")]
    [InlineData("text.kt", "fun last(name: String): Char = name[name.length]\n", 1, "StringIndexOutOfBoundsException")]
    public async Task AnIndexPastTheEndNamesTheErrorItRaises(string file, string code, int line, string raises)
    {
        if (await FoundAsync(file, code) is not { } findings) return;

        var past = Assert.Single(findings, finding => finding.CheckId == "analysis-index-out-of-range");
        Assert.Equal(line, past.Span.Line);
        Assert.Contains(raises, past.Message, StringComparison.Ordinal);
    }
}
