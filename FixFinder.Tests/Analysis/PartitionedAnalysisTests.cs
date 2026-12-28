using System.Text;
using System.Text.Json;
using FixFinder.Core;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.Sources;
using Xunit;

namespace FixFinder.Tests.Analysis;

/// <summary>
/// A Java file too large to read whole is read in parts: cut only between members, each part read with a line of Axiom's
/// before it, and everything found said at the file's own lines - so a part finds what the whole file finds there.
/// </summary>
public sealed class PartitionedAnalysisTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "axiom-parts-tests", Guid.NewGuid().ToString("N"));

    public PartitionedAnalysisTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    /// <summary>
    /// A file with every kind of member and every way a brace can hide - in a string, a character, a comment, a text block, an
    /// annotation's values, an array or an anonymous class given to a field - each member's last line marked // END, and
    /// every other line not.
    /// </summary>
    private const string EveryKindOfMember = """"
        package shop.orders; // END
        import java.util.List; // END
        import java.util.Map; // END

        /** A class's comment, with a brace { in it. */
        @SuppressWarnings({"unchecked", "rawtypes"})
        public class Orders {
            static final int LIMIT = 10; // END
            private int[] sizes = {1, 2, 3}; // END
            private Runnable onEmpty = new Runnable() {
                public void run() { System.out.println("}"); }
            }; // END
            private String brace = "{"; // END
            private char open = '{'; // END
            private String block = """
                a text block with { and }
                """; // END
            @Deprecated(since = "1")
            int count; // END
            static { System.out.println("loaded"); } // END
            /* a comment with } in it */
            Orders() { this.count = 0; } // END
            @Override
            public String toString() {
                return "Orders{" + count + "}"; // a } in a comment
            } // END
            int total(List<Integer> items) {
                int sum = 0;
                for (int item : items) { sum += item; }
                return sum;
            } // END
            abstract static class Shape { abstract double area(); } // END
            enum Size {
                SMALL { int weight() { return 1; } },
                LARGE { int weight() { return 9; } }; // END
                abstract int weight(); // END
            } // END
            record Pair(int left, int right) {
                int sum() { return left + right; } // END
            } // END
            interface Priced { default int price() { return 0; } } // END
            Map<String, Integer> lookup = Map.of("a", 1); // END
        } // END
        """";

    [Fact]
    public void TheFileIsCutAfterEveryMembersLastLineAndNowhereElse()
    {
        var lines = EveryKindOfMember.Split('\n');
        var reader = new JavaMemberReader();
        var cuts = new List<int>();
        foreach (var line in lines)
        {
            reader.Read(line);
            if (reader.EndsAMember) cuts.Add(reader.LinesRead);
        }

        // Every member's last line, and the lines a class opens on: a class's declaration ends there, and its members start
        // after it - but not an enum's, as its constants come first and a part never starts among them.
        var memberEnds = lines.Select((line, index) => (line, number: index + 1)).Where(entry => entry.line.Contains("// END")).Select(entry => entry.number);
        var classOpens = lines.Select((line, index) => (line, number: index + 1))
            .Where(entry => entry.line.TrimEnd().EndsWith('{') && System.Text.RegularExpressions.Regex.IsMatch(entry.line, @"\b(class|record|interface)\s"))
            .Select(entry => entry.number);
        Assert.Equal(memberEnds.Concat(classOpens).Order().ToList(), cuts);
    }

    [Fact]
    public void EachClassIsOutlinedWithItsFieldsAndItsMethodsCountedAsTheClassTooBigCheckCountsThem()
    {
        var reader = new JavaMemberReader();
        foreach (var line in EveryKindOfMember.Split('\n')) reader.Read(line);

        var orders = reader.Classes.Single(outline => outline.Name == "Orders");
        Assert.Equal("package shop.orders; import java.util.List; import java.util.Map;", reader.Prologue);
        Assert.StartsWith("@SuppressWarnings({\"unchecked\", \"rawtypes\"}) public class Orders {", orders.Declaration);
        Assert.Equal(["static final int LIMIT = 10;", "private int[] sizes = {1, 2, 3};", "private String brace = \"{\";", "private char open = '{';",
            "private String block;", "@Deprecated(since = \"1\") int count;", "Map<String, Integer> lookup = Map.of(\"a\", 1);"],
            orders.Fields.Where(field => !field.Text.StartsWith("private Runnable", StringComparison.Ordinal)).Select(field => field.Text));
        Assert.Equal(2, orders.Methods);
        Assert.Equal(1, orders.Constructors);
        Assert.Equal(["Orders", "Shape", "Size", "Pair", "Priced"], reader.Classes.Select(outline => outline.Name));
    }

    [Fact]
    public void ALineOfAPartIsGivenItsNumberInTheFileAndTheHeadersPiecesTheLinesTheyAreWrittenOn()
    {
        var part = new FilePart(3, "Orders.java", 500, ["  int a() { return 1; }", "  int b() { return 2; }"],
            [new WrittenLine("class Orders { int x; int y;", [new HeaderPlace(1, 7, true), new HeaderPlace(16, 9, false), new HeaderPlace(23, 12, false)])],
            [WrittenLine.ClosingBrace]);

        Assert.Equal(["class Orders { int x; int y;", "  int a() { return 1; }", "  int b() { return 2; }", "}"], part.Written());
        Assert.Equal(500, part.FileLineOf(2));
        Assert.Equal(501, part.FileLineOf(3));
        Assert.Equal(502, part.FileLineOf(4));
        Assert.False(part.Holds(part.FileLineOf(4)));
        Assert.Equal(7, part.FileLineOf(1));
        Assert.Equal(7, part.FileLineOf(1, 5));
        Assert.Equal(9, part.FileLineOf(1, 20));
        Assert.Equal(12, part.FileLineOf(1, 27));
        Assert.Equal("`b` on line 501 and lines 500 to 501, Line 500", part.Renumbered("`b` on line 3 and lines 2 to 3, Line 2"));
        Assert.Null(part.Renumbered("the field declared on line 1"));
        Assert.Null(part.Renumbered("the brace on line 4"));
    }

    [Fact]
    public void APartsLinesAreFoundAtTheirNumbersInTheFileAndGoneThroughAsTheirOwnAlone()
    {
        var window = new WindowLines(1_000_000, ["first", "second"]);

        Assert.Equal(1_000_001, window.Count);
        Assert.Equal("first", window[999_999]);
        Assert.Equal("second", window[1_000_000]);
        Assert.Equal("", window[5]);
        Assert.Equal(["first", "second"], window.ToList());
        Assert.Equal(999_999, WindowLines.FirstIndexHeld(window));
        Assert.Equal(0, WindowLines.FirstIndexHeld(["a"]));
    }

    [Fact]
    public async Task APlanCutsAtMembersEndsAndEveryLineIsInExactlyOnePart()
    {
        var file = Path.Combine(_folder, "Orders.java");
        await File.WriteAllTextAsync(file, ManyMethods(400, out _));

        var outline = await JavaFileOutline.ReadAsync(file, 50, PartitionedAnalysis.CharactersPerPart, CancellationToken.None);

        Assert.True(outline.Parts.Count > 5);
        Assert.Equal(1, outline.Parts[0].FirstLine);
        Assert.Equal(outline.Lines, outline.Parts[^1].LastLine);
        for (var next = 1; next < outline.Parts.Count; next++) Assert.Equal(outline.Parts[next - 1].LastLine + 1, outline.Parts[next].FirstLine);
        Assert.All(outline.Parts.Take(outline.Parts.Count - 1), plan => Assert.True(plan.LineCount is >= 50 and < 100));
        Assert.False(outline.EndedOpen);
    }

    /// <summary>A class of many small methods, each with a different number in it, and one dividing by zero, whose line is given back.</summary>
    private static string ManyMethods(int count, out int divisionByZeroLine)
    {
        var code = new StringBuilder("package shop;\nimport java.util.List;\n\npublic class Orders {\n    static int sink = 0;\n");
        var line = 6;
        divisionByZeroLine = 0;
        for (var method = 0; method < count; method++)
        {
            code.Append($"    static int work{method}(int x) {{\n");
            code.Append($"        int y = x + {method};\n");
            line += 2;
            if (method == count * 3 / 4)
            {
                code.Append("        int zero = 0;\n        sink += y / zero;\n");
                divisionByZeroLine = line + 1;
                line += 2;
            }

            code.Append("        return y * 2;\n    }\n");
            line += 2;
        }

        code.Append("}\n");
        return code.ToString();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public async Task EveryPartReadsAsJavaAndHoldsTheFunctionsTheWholeFileHoldsAtTheSameLines(int linesPerPart)
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Orders.java");
        var third = string.Join('\n', ManyMethods(60, out _).Split('\n').Skip(3)).Replace("public class Orders", "class Third");
        await File.WriteAllTextAsync(file, EveryKindOfMember + "\nclass Second {\n    int value;\n    int twice() { return value * 2; }\n}\n" + third);

        var whole = await JavaFrontend.ReadAsync([file], tools.Javac, tools.Java);
        Assert.Empty(whole.Problems);

        // One line a part cuts at every place a cut can be made - after each member, an enum's constants among them.
        var outline = await JavaFileOutline.ReadAsync(file, linesPerPart, PartitionedAnalysis.CharactersPerPart, CancellationToken.None);
        var allLines = await File.ReadAllLinesAsync(file);
        var partFiles = new Dictionary<string, FilePart>(StringComparer.OrdinalIgnoreCase);
        foreach (var plan in outline.Parts)
        {
            var part = outline.PartOf(plan, allLines[(plan.FirstLine - 1)..plan.LastLine]);
            var folder = Directory.CreateDirectory(Path.Combine(_folder, $"part-{plan.Number}")).FullName;
            var partFile = Path.Combine(folder, "Orders.java");
            await File.WriteAllTextAsync(partFile, string.Join('\n', part.Written()) + "\n");
            partFiles[Path.GetFullPath(partFile)] = part;
        }

        var programs = await JavaFrontend.ReadPartsAsync([.. partFiles.Keys], tools.Javac, tools.Java, path => (Path.GetFullPath(file), partFiles[path].FileLineOf));

        Assert.All(programs.Values, program => Assert.Empty(program.Problems));
        var inParts = programs.SelectMany(entry => entry.Value.AllFunctions
            .Where(function => Declared(function) && partFiles[entry.Key].Holds(function.Span.Line))
            .Select(function => (function.Name, function.Span.Line, function.Span.EndLine))).Order().ToList();
        var inTheWhole = whole.AllFunctions.Where(Declared).Select(function => (function.Name, function.Span.Line, function.Span.EndLine)).Order().ToList();
        Assert.True(inTheWhole.Count > 60);
        Assert.Equal(inTheWhole, inParts);
    }

    /// <summary>A function the code declares - a method, a constructor, a lambda - not one the reader makes for a file's or a class's own code.</summary>
    private static bool Declared(FixFinder.Core.Analysis.Ir.IrFunction function) =>
        function.Name != FixFinder.Core.Analysis.Ir.IrFunction.ModuleBody && !function.Name.StartsWith('<');

    [Fact]
    public async Task ReadInPartsAMistakeIsFoundAtTheFilesOwnLineAsReadWhole()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Orders.java");
        await File.WriteAllTextAsync(file, ManyMethods(2_000, out var divisionByZeroLine));

        var read = await PartitionedAnalysis.ReadAsync(file, new LargeFileBudget { Profile = ResourceProfile.Custom, LinesPerPart = 1_000, PartsAtOnce = 2 }, new JavaPartsReader(tools.Javac, tools.Java), null,
            PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(read.Parts > 5);
        var division = Assert.Single(read.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(divisionByZeroLine, division.Line);
        Assert.Equal(Path.GetFullPath(file), division.File);
        Assert.Contains($"Line {divisionByZeroLine} is `", division.SuggestedFix, StringComparison.Ordinal);
        Assert.Empty(read.Problems);
        var lines = read.Lines.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"{lines} of its {lines} lines were read", read.FilesSaid, StringComparison.Ordinal);
    }

    /// <summary>
    /// Comparing a fix with the code as it is, and reading the file again with the fix made, each read the whole file - the
    /// memory reading it in parts saves - so a check of a file read in parts does neither, and says so, while each finding
    /// still comes with its fix.
    /// </summary>
    [Fact]
    public async Task AFileReadInPartsIsNotReadWholeAgainForItsFixes()
    {
        if (JavaFrontend.FindTools() is null) return;
        var withoutItsLastBrace = ManyMethods(14_000, out _)[..^"}\n".Length];
        var lineOfTheMistake = withoutItsLastBrace.Count(character => character == '\n') + 2;
        var file = Path.Combine(_folder, "Orders.java");
        await File.WriteAllTextAsync(file, withoutItsLastBrace + "    static boolean same(String typed) {\n        return typed == \"yes\";\n    }\n}\n");
        Assert.True(new FileInfo(file).Length > 1024 * 1024);
        var launch = TargetFactory.FromFile(file);
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(file)!,
            LargeFiles = new LargeFileBudget { Profile = ResourceProfile.Custom, ReadInPartsFromMB = 1, LinesPerPart = 20_000, PartsAtOnce = 2 },
        };
        var report = await checker.CheckCodeAsync(launch);

        Assert.Contains(report.Notes, note => note.StartsWith("Orders.java was read in ", StringComparison.Ordinal));
        var stringsCompared = Assert.Single(report.Findings, finding => finding.RuleId == "logic-java-string-equals");
        Assert.Equal(lineOfTheMistake, stringsCompared.Line);
        Assert.NotNull(stringsCompared.Fix);
        Assert.Null(stringsCompared.FixChanges);
        Assert.Null(stringsCompared.FixImpact);
        Assert.Contains(report.Coverage.NotLookedFor, said => said.StartsWith("What each fix in Orders.java changes, and which other mistakes it removes", StringComparison.Ordinal));
    }

    /// <summary>
    /// A file whose first lines and last lines are far apart, with one-line methods between them: what is written at the top
    /// and the bottom is in different parts of 1,000 lines. The line of the bottom's first line is given back.
    /// </summary>
    private static string FarApart(string top, string bottom, out int bottomsFirstLine)
    {
        var code = new StringBuilder("package shop;\n\npublic class Shop {\n").Append(top);
        for (var method = 0; method < 3_000; method++) code.Append($"    static int work{method}(int x) {{ return x + {method}; }}\n");
        bottomsFirstLine = code.ToString().Count(character => character == '\n') + 1;
        return code.Append(bottom).Append("}\n").ToString();
    }

    private static LargeFileBudget InPartsOfAThousandLines => new() { Profile = ResourceProfile.Custom, LinesPerPart = 1_000, PartsAtOnce = 4 };

    /// <summary>The lines the analyses find a division by zero on when the file is read whole, as a file under 2 MB is.</summary>
    private static async Task<List<int>> DivisionsByZeroReadWholeAsync(string file, (string Javac, string Java) tools) =>
        [.. AbstractChecks.Run(await JavaFrontend.ReadAsync([file], tools.Javac, tools.Java), new SourceText())
            .Where(found => found.CheckId == "analysis-division-by-zero").Select(found => found.Span.Line).Order()];

    private static List<int> DivisionsByZeroIn(PartsRead read) =>
        [.. read.Findings.Where(finding => finding.RuleId == "analysis-division-by-zero").Select(finding => finding.Line ?? 0).Order()];

    private const string SearchAskingWhereItHasBeen =
        "    static Set<Integer> visited = new HashSet<>();\n    static Map<Integer, List<Integer>> links = new HashMap<>();\n" +
        "    static void search(int place) {\n        if (visited.contains(place)) {\n            return;\n        }\n        System.out.println(place);\n" +
        "        for (int next : links.get(place)) {\n            search(next);\n        }\n    }\n";

    private const string MemoAskedAndNeverGiven =
        "    static Map<Integer, Long> memo = new HashMap<>();\n" +
        "    static long ways(int steps) {\n        if (memo.containsKey(steps)) {\n            return memo.get(steps);\n        }\n" +
        "        if (steps < 2) {\n            return 1;\n        }\n        return ways(steps - 1) + ways(steps - 2);\n    }\n";

    /// <summary>
    /// "No line of the file ever adds anything to visited" is said of a file read in parts only when none does: a line of
    /// another part that names it - a method marking the places, another class reaching the field, one with a field of the
    /// same name - leaves the finding out, and the report counts it; one far from it that names something else, or names
    /// it in a comment, does not.
    /// </summary>
    [Theory]
    [InlineData("logic-java-visited-never-added", "    static int last() {\n        return 1;\n    }\n", true)]
    [InlineData("logic-java-visited-never-added", "    static int last() {\n        return 1; // not a place visited\n    }\n", true)]
    [InlineData("logic-java-visited-never-added", "    static void mark(int place) {\n        visited.add(place);\n    }\n", false)]
    [InlineData("logic-java-visited-never-added", "    static class Guide {\n        void mark(int place) {\n            Shop.visited.add(place);\n        }\n    }\n", false)]
    [InlineData("logic-java-visited-never-added", "    static class Guide {\n        Set<Integer> visited = new TreeSet<>();\n    }\n", false)]
    [InlineData("logic-java-memo-never-kept", "    static long after(int steps) {\n        return ways(steps) + 1;\n    }\n", true)]
    [InlineData("logic-java-memo-never-kept", "    static void keep(int steps, long answer) {\n        memo.put(steps, answer);\n    }\n", false)]
    public async Task WhatNoLineOfTheFileDoesIsSaidOnlyOnceEveryPartHasBeenLookedThrough(string check, string farBelow, bool said)
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        var code = FarApart(check.Contains("memo", StringComparison.Ordinal) ? MemoAskedAndNeverGiven : SearchAskingWhereItHasBeen, farBelow, out _);
        await File.WriteAllTextAsync(file, code.Replace("package shop;\n", "package shop;\nimport java.util.*;\n", StringComparison.Ordinal));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(read.Parts > 2);
        Assert.Equal(said ? 1 : 0, read.Findings.Count(finding => finding.RuleId == check));
        Assert.Equal(!said, read.NotFollowedSaid.Any(each => each.StartsWith("1 possible mistake in Shop.java was left out: each would say no line of the file", StringComparison.Ordinal)));
    }

    /// <summary>
    /// How many places test what a call gives back is counted over the lines a part holds, and said to be: three that test it
    /// and one that does not, at the top of the file, with more places in another part.
    /// </summary>
    [Fact]
    public async Task PlacesCountedInAPartAreSaidToBeItsLines()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        string Testing(string method) => $"    static int {method}(int code) {{\n        String name = Names.of(code);\n        if (name == null) {{\n            return 0;\n        }}\n        return name.length();\n    }}\n";
        const string notTesting = "    static int bare(int code) {\n        String name = Names.of(code);\n        return name.length();\n    }\n";
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(Testing("first") + Testing("second") + Testing("third") + notTesting, Testing("last"), out _));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        var odd = Assert.Single(read.Findings, finding => finding.RuleId == "analysis-caller-unchecked");
        Assert.Contains("which 3 of the 4 places in lines 1 to 1000 that keep it test for null before using it", odd.Found + odd.Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a static method gives back is known to the calls other parts make to it: a method that always gives back null,
    /// and one that always gives back 0, at the top of the file, are used at the bottom, in another part - found there as
    /// they are when the file is read whole, by a second reading of the part that calls them.
    /// </summary>
    [Fact]
    public async Task WhatAMethodInAnotherPartGivesBackIsKnownWhereItIsCalled()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(
            "    static String nameOf(int code) {\n        return null;\n    }\n    static int perBox() {\n        return 0;\n    }\n",
            "    static int lengthOfFive() {\n        String name = nameOf(5);\n        return name.length();\n    }\n" +
            "    static int boxes(int items) {\n        return items / perBox();\n    }\n",
            out var bottom));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(read.Parts > 2);
        Assert.Equal(bottom + 2, Assert.Single(read.Findings, finding => finding.RuleId == "analysis-null-used").Line);
        Assert.Equal(bottom + 5, Assert.Single(read.Findings, finding => finding.RuleId == "analysis-division-by-zero").Line);
        Assert.Equal(1, read.AcrossParts.PartsReadAgain);
        Assert.Equal(2, read.AcrossParts.FoundMore);
        Assert.Equal(1, read.AcrossParts.Rounds);
        Assert.Contains(read.ValuesSaid, said => said.Contains("read again, given what those methods give back", StringComparison.Ordinal));
    }

    /// <summary>
    /// A method in another part that always throws never comes back to the call, so what follows is not reached with the 0 it
    /// was called for. One whose throw an if decides, or that returns first, or that waits for a class to write it, may.
    /// </summary>
    [Theory]
    [InlineData("    static void refuse(String why) {\n        System.out.println(why);\n        throw new IllegalArgumentException(why);\n    }\n", false)]
    [InlineData("    static void refuse(String why) {\n        if (why.isEmpty())\n            throw new IllegalArgumentException(why);\n    }\n", true)]
    [InlineData("    static void refuse(String why) {\n        if (why.isEmpty()) return;\n        throw new IllegalArgumentException(why);\n    }\n", true)]
    [InlineData("    static void refuse(String why) {\n        throw new UnsupportedOperationException(why);\n    }\n", true)]
    [InlineData("    static void refuse(String why) {\n        System.out.println(why);\n    }\n", true)]
    public async Task ACallToAMethodInAnotherPartThatAlwaysThrowsIsTheEndOfTheWay(string top, bool dividesByZero)
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(top,
            "    static int share(int total, int count) {\n        if (count == 0) {\n            refuse(\"none\");\n        }\n        return total / count;\n    }\n", out var bottom));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        List<int> divisions = dividesByZero ? [bottom + 4] : [];
        Assert.Equal(divisions, await DivisionsByZeroReadWholeAsync(file, tools));
        Assert.Equal(divisions, DivisionsByZeroIn(read));
    }

    /// <summary>
    /// The outline says a method never comes back only when that is sure: its last statement a throw that always runs, no
    /// return anywhere, and no other method of the name with as many parameters. A method with no body says nothing of the one before it.
    /// </summary>
    [Fact]
    public async Task TheOutlineKnowsTheMethodsThatNeverComeBack()
    {
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, """
            public abstract class Shop {
                void always(int code) {
                    try {
                        System.out.println(code);
                    } finally {
                        System.out.println("done");
                    }

                    // why it refuses
                    throw new IllegalStateException(
                        "refused");
                }
                abstract void written();
                int next = 0;
                void afterAnElse(int code) {
                    if (code > 0) System.out.println(code); else
                    throw new IllegalStateException();
                }
                void afterAComment(int code) {
                    if (code > 0) // only then;
                    throw new IllegalStateException();
                }
                void insideABlock(int code) {
                    if (code > 0) {
                        throw new IllegalStateException();
                    }
                }
                void onOneLine(int code) { if (code > 0) return;
                    throw new IllegalStateException();
                }
                void twice(int code) {
                    throw new IllegalStateException();
                }
                void twice(String code) {
                    System.out.println(code);
                }
            }
            """);

        var outline = await JavaFileOutline.ReadAsync(file, 50, PartitionedAnalysis.CharactersPerPart, CancellationToken.None);

        Assert.True(outline.NeverComesBack("Shop.always/1"));
        foreach (var method in new[] { "always/0", "written/0", "afterAnElse/1", "afterAComment/1", "insideABlock/1", "onOneLine/1", "twice/1" })
            Assert.False(outline.NeverComesBack($"Shop.{method}"), method);
    }

    /// <summary>
    /// A file of sections far apart, each a part of its own when read in parts of 1,000 lines: one-line methods between
    /// them. The first line of each section after the first is given back, in order.
    /// </summary>
    private static string SectionsFarApart(IReadOnlyList<string> sections, out List<int> sectionsFirstLines)
    {
        var code = new StringBuilder("package shop;\n\npublic class Shop {\n").Append(sections[0]);
        sectionsFirstLines = [];
        var spacer = 0;
        foreach (var section in sections.Skip(1))
        {
            for (var method = 0; method < 1_500; method++, spacer++) code.Append($"    static int work{spacer}(int x) {{ return x + {spacer}; }}\n");
            sectionsFirstLines.Add(code.ToString().Count(character => character == '\n') + 1);
            code.Append(section);
        }

        return code.Append("}\n").ToString();
    }

    /// <summary>
    /// What a method gives back because of a method in yet another part is known where it is called: perBox, at the top,
    /// always gives back 0; boxSize, in a part of its own, gives back what perBox does; the bottom divides by boxSize. Read
    /// whole, the division by zero is found; read in parts, it takes a second round of reading again to pass it along.
    /// </summary>
    [Fact]
    public async Task WhatAMethodGivesBackThroughAThirdPartIsKnownWhereItIsCalled()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, SectionsFarApart(
        [
            "    static int perBox() {\n        return 0;\n    }\n",
            "    static int boxSize() {\n        return perBox();\n    }\n",
            "    static int boxes(int items) {\n        return items / boxSize();\n    }\n",
        ], out var firstLines));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(read.Parts > 2);
        Assert.Equal(firstLines[1] + 1, Assert.Single(read.Findings, finding => finding.RuleId == "analysis-division-by-zero").Line);
        Assert.Equal(await DivisionsByZeroReadWholeAsync(file, tools), DivisionsByZeroIn(read));
        Assert.Equal(2, read.AcrossParts.Rounds);
        Assert.Equal(2, read.AcrossParts.PartsReadAgain);
        Assert.False(read.AcrossParts.ChainLeftOpen);
        Assert.Contains(read.ValuesSaid, said => said.Contains("That took 2 rounds", StringComparison.Ordinal));
        Assert.DoesNotContain(read.NotFollowedSaid, said => said.Contains("further parts", StringComparison.Ordinal));
    }

    /// <summary>
    /// A chain of methods across more parts than the rounds of reading again pass along is not followed to its end, and the
    /// report says so: each of six methods, in a part of its own, gives back what the one before it does, the first 0.
    /// </summary>
    [Fact]
    public async Task AChainLongerThanTheRoundsIsSaidNotToBeFollowed()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        var chain = new List<string> { "    static int step1() {\n        return 0;\n    }\n" };
        for (var step = 2; step <= PartitionedAnalysis.MostRoundsAcrossParts + 2; step++)
            chain.Add($"    static int step{step}() {{\n        return step{step - 1}();\n    }}\n");
        chain.Add($"    static int boxes(int items) {{\n        return items / step{PartitionedAnalysis.MostRoundsAcrossParts + 2}();\n    }}\n");
        await File.WriteAllTextAsync(file, SectionsFarApart(chain, out _));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.DoesNotContain(read.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(PartitionedAnalysis.MostRoundsAcrossParts, read.AcrossParts.Rounds);
        Assert.True(read.AcrossParts.ChainLeftOpen);
        Assert.Contains(read.NotFollowedSaid, said => said.Contains($"past {PartitionedAnalysis.MostRoundsAcrossParts} rounds of reading again", StringComparison.Ordinal));
    }

    /// <summary>
    /// A method whose name is written twice in its class, with as many parameters, is never taken for the one a call in
    /// another part runs: the one that gives back 0 is not the one called with a text, and nothing is said of a division.
    /// </summary>
    [Fact]
    public async Task AnOverloadedNameIsNotTakenForAMethodInAnotherPart()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(
            "    static int perBox(int size) {\n        return 0;\n    }\n    static int perBox(String size) {\n        return 5;\n    }\n",
            "    static int boxes(int items) {\n        return items / perBox(\"large\");\n    }\n",
            out _));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.DoesNotContain(read.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(0, read.AcrossParts.PartsReadAgain);
    }

    /// <summary>
    /// A call is not taken to run the method of its name a part holds when another part writes one with as many parameters:
    /// perBox(String), at the top, gives back 5; perBox(int), at the bottom, gives back 0; the bottom calls perBox("large").
    /// Read whole, the call is not taken for either, and no division by zero is said; read in parts, neither.
    /// </summary>
    [Fact]
    public async Task AMethodThePartHoldsIsNotTakenForAnOverloadInAnotherPart()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(
            "    static int perBox(String size) {\n        return 5;\n    }\n",
            "    static int perBox(int size) {\n        return 0;\n    }\n    static int boxes(int items) {\n        return items / perBox(\"large\");\n    }\n",
            out _));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(read.Parts > 2);
        Assert.DoesNotContain(read.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Empty(await DivisionsByZeroReadWholeAsync(file, tools));
    }

    /// <summary>The outline of a file notes the names of each class's methods written more than once, once the class has closed.</summary>
    [Fact]
    public async Task TheOutlineNotesEachClasssOverloadedNames()
    {
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, "public class Shop {\n    static int perBox(int size) { return 0; }\n    static int perBox(String size) { return 5; }\n" +
                                           "    static int boxes() { return 1; }\n    Shop() { }\n    Shop(int size) { }\n}\n");

        var outline = await JavaFileOutline.ReadAsync(file, 50, PartitionedAnalysis.CharactersPerPart, CancellationToken.None);

        var shop = Assert.Single(outline.Classes);
        Assert.Equal(["perBox"], shop.MethodNamesWrittenMoreThanOnce!);
        Assert.Equal(["perBox/1"], shop.OverloadsNotToldApart!);
        Assert.False(outline.MethodWrittenOnce("Shop.perBox/1"));
        Assert.True(outline.MayRunAnotherMethod("Shop.perBox/1"));
        Assert.True(outline.MethodWrittenOnce("Shop.boxes/0"));
        Assert.False(outline.MayRunAnotherMethod("Shop.boxes/0"));
        Assert.False(outline.MethodWrittenOnce("Elsewhere.boxes/0"));
    }

    /// <summary>
    /// The outline counts each method's parameters as Java does: a type's angle brackets, an annotation's arguments and an
    /// array's brackets hold no comma between two parameters, none written is none, and one that takes a variable number of
    /// arguments makes every call by its name one that could run it.
    /// </summary>
    [Fact]
    public async Task TheOutlineCountsEachMethodsParameters()
    {
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file,
            "import java.util.*;\n\npublic class Shop {\n" +
            "    static int perBox() { return 0; }\n" +
            "    static int perBox(Map<String, List<Integer>> sizes) { return 1; }\n" +
            "    static int perBox(@SuppressWarnings({\"a\", \"b\"}) int[] sizes, String name) { return 2; }\n" +
            "    static <K, V> int perBox(K key, V value, int count) { return 3; }\n" +
            "    static int boxes(int... counts) { return 4; }\n" +
            "    static int boxes(String label, int count) { return 5; }\n" +
            "    static int total(String text /* one, two */, int count) { return 6; }\n" +
            "    static int total(char comma, int count) { return ',' + count; }\n" +
            "}\n");

        var outline = await JavaFileOutline.ReadAsync(file, 50, PartitionedAnalysis.CharactersPerPart, CancellationToken.None);

        var shop = Assert.Single(outline.Classes);
        Assert.Equal(["boxes/*", "total/2"], shop.OverloadsNotToldApart!.Order(StringComparer.Ordinal));
        foreach (var arguments in Enumerable.Range(0, 4)) Assert.True(outline.MethodWrittenOnce($"Shop.perBox/{arguments}"));
        Assert.False(outline.MethodWrittenOnce("Shop.boxes/2"));
        Assert.True(outline.MayRunAnotherMethod("Shop.boxes/0"));
        Assert.False(outline.MethodWrittenOnce("Shop.total/2"));
    }

    /// <summary>
    /// What a method in another part gives back is known where it is called when the name is written again with another
    /// number of parameters, as when the file is read whole: perBox() gives back 0 and perBox(int) the size it is given,
    /// both at the top; the bottom divides by perBox().
    /// </summary>
    [Fact]
    public async Task AnOverloadWithAnotherNumberOfParametersIsToldApartAcrossParts()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(
            "    static int perBox() {\n        return 0;\n    }\n    static int perBox(int size) {\n        return size;\n    }\n",
            "    static int boxes(int items) {\n        return items / perBox();\n    }\n",
            out var bottom));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.Equal(bottom + 1, Assert.Single(read.Findings, finding => finding.RuleId == "analysis-division-by-zero").Line);
        Assert.Equal(await DivisionsByZeroReadWholeAsync(file, tools), DivisionsByZeroIn(read));
        Assert.Equal(1, read.AcrossParts.PartsReadAgain);
    }

    /// <summary>
    /// A method taking a variable number of arguments is never taken for the one a call in another part runs, nor is a method
    /// the part holds taken for a call it may not run: perBox(int...) gives back 0, at the top; the bottom divides by perBox().
    /// </summary>
    [Fact]
    public async Task AMethodTakingAVariableNumberOfArgumentsIsNotTakenForAnotherPartsCall()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(
            "    static int perBox(int... sizes) {\n        return 0;\n    }\n",
            "    static int boxes(int items) {\n        return items / perBox();\n    }\n",
            out _));

        var read = await PartitionedAnalysis.ReadAsync(file, InPartsOfAThousandLines, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.DoesNotContain(read.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Empty(await DivisionsByZeroReadWholeAsync(file, tools));
        Assert.Equal(0, read.AcrossParts.PartsReadAgain);
    }

    /// <summary>
    /// The fix engine is given the part's reading of the method round a finding of a file read in parts, as it is given the
    /// whole file's reading of one read whole: what it examined names the method and what is known of the names the line uses,
    /// not just the lines round it.
    /// </summary>
    [Fact]
    public async Task TheFixEngineSeesTheMethodRoundAFindingOfAFileReadInParts()
    {
        if (JavaFrontend.FindTools() is null) return;
        var file = Path.Combine(_folder, "Orders.java");
        await File.WriteAllTextAsync(file, ManyMethods(14_000, out var divisionByZeroLine));
        Assert.True(new FileInfo(file).Length > 1024 * 1024);
        var launch = TargetFactory.FromFile(file);
        Assert.True(launch.Ok, launch.Problem);

        using var http = new FixFinderHttpClient();
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(file)!,
            LargeFiles = new LargeFileBudget { Profile = ResourceProfile.Custom, ReadInPartsFromMB = 1, LinesPerPart = 20_000, PartsAtOnce = 2 },
        };
        var report = await checker.CheckCodeAsync(launch);

        Assert.Contains(report.Notes, note => note.StartsWith("Orders.java was read in ", StringComparison.Ordinal));
        var division = Assert.Single(report.Findings, finding => finding.RuleId == "analysis-division-by-zero");
        Assert.Equal(divisionByZeroLine, division.Line);
        var examined = Assert.IsType<string>(division.Precise?.Evidence.Examined);
        Assert.Contains($"the function `Orders.work{14_000 * 3 / 4}`", examined, StringComparison.Ordinal);
        Assert.Contains("what is known of", examined, StringComparison.Ordinal);
        Assert.Contains("`zero`", examined, StringComparison.Ordinal);
    }

    /// <summary>
    /// The pace changes how many parts are read at once, never what is found: every pace - the Custom one too - finds the same
    /// mistakes at the same lines, in the same order, each with the same change.
    /// </summary>
    [Fact]
    public async Task EveryPaceFindsTheSameMistakesAtTheSameLines()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Orders.java");
        // Strings compared with == at the end, a mistake whose finding comes with its change.
        await File.WriteAllTextAsync(file, ManyMethods(2_000, out _)[..^"}\n".Length] +
                                           "    static boolean same(String typed) {\n        return typed == \"yes\";\n    }\n}\n");

        var findingsByPace = new Dictionary<ResourceProfile, List<string>>();
        foreach (var pace in new[] { ResourceProfile.Eco, ResourceProfile.Balanced, ResourceProfile.Performance, ResourceProfile.Custom })
        {
            var budget = new LargeFileBudget { Profile = pace, LinesPerPart = 1_000, PartsAtOnce = 3 };
            var read = await PartitionedAnalysis.ReadAsync(file, budget, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);
            Assert.Contains(pace == ResourceProfile.Custom ? "as chosen in Settings" : $"({pace}", read.PlanSaid, StringComparison.Ordinal);
            findingsByPace[pace] = read.Findings
                .Select(finding => $"{finding.RuleId} at {finding.Line}, changing line {finding.Fix?.StartLine} to {string.Join(" / ", finding.Fix?.NewLines ?? [])}")
                .ToList();
        }

        Assert.NotEmpty(findingsByPace[ResourceProfile.Eco]);
        Assert.Contains(findingsByPace[ResourceProfile.Eco], said => !said.EndsWith("changing line  to ", StringComparison.Ordinal));
        Assert.Equal(findingsByPace[ResourceProfile.Eco], findingsByPace[ResourceProfile.Balanced]);
        Assert.Equal(findingsByPace[ResourceProfile.Eco], findingsByPace[ResourceProfile.Performance]);
        Assert.Equal(findingsByPace[ResourceProfile.Eco], findingsByPace[ResourceProfile.Custom]);
    }

    [Fact]
    public async Task AStoppedReadingGoesOnFromThePartsItFinished()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Orders.java");
        await File.WriteAllTextAsync(file, ManyMethods(1_200, out var divisionByZeroLine));
        var checkpoints = Path.Combine(_folder, "kept");
        var budget = new LargeFileBudget { Profile = ResourceProfile.Custom, LinesPerPart = 500, PartsAtOnce = 1 };

        // Stopped once the first parts have been kept.
        using var stopping = new CancellationTokenSource();
        var partsSaid = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PartitionedAnalysis.ReadAsync(file, budget, new JavaPartsReader(tools.Javac, tools.Java), checkpoints,
            PartitionedAnalysis.ReportedUncompiled, said => { if (said.Contains(" parts, ", StringComparison.Ordinal) && ++partsSaid >= 1) stopping.Cancel(); }, null, stopping.Token));

        var again = await PartitionedAnalysis.ReadAsync(file, budget, new JavaPartsReader(tools.Javac, tools.Java), checkpoints, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(again.PartsFromBefore > 0);
        Assert.Equal(divisionByZeroLine, Assert.Single(again.Findings, finding => finding.RuleId == "analysis-division-by-zero").Line);
        Assert.Empty(Directory.GetFiles(checkpoints));
    }

    /// <summary>
    /// A reading stopped after the part that holds nameOf and perBox was kept goes on to find what the calls to them at the
    /// bottom find - as a reading never stopped does - though that part is not read again: what its methods give back, and
    /// the calls it makes to methods it does not hold, are kept with what it found.
    /// </summary>
    [Fact]
    public async Task AStoppedReadingGoesOnKnowingWhatThePartsItFinishedGiveBack()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var file = Path.Combine(_folder, "Shop.java");
        await File.WriteAllTextAsync(file, FarApart(
            "    static String nameOf(int code) {\n        return null;\n    }\n    static int perBox() {\n        return 0;\n    }\n",
            "    static int lengthOfFive() {\n        String name = nameOf(5);\n        return name.length();\n    }\n" +
            "    static int boxes(int items) {\n        return items / perBox();\n    }\n",
            out _));
        var budget = new LargeFileBudget { Profile = ResourceProfile.Custom, LinesPerPart = 1_000, PartsAtOnce = 1 };
        var neverStopped = await PartitionedAnalysis.ReadAsync(file, budget, new JavaPartsReader(tools.Javac, tools.Java), null, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);
        var checkpoints = Path.Combine(_folder, "kept");

        using var stopping = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PartitionedAnalysis.ReadAsync(file, budget, new JavaPartsReader(tools.Javac, tools.Java), checkpoints,
            PartitionedAnalysis.ReportedUncompiled, said => { if (said.Contains(" parts, ", StringComparison.Ordinal)) stopping.Cancel(); }, null, stopping.Token));
        var wentOn = await PartitionedAnalysis.ReadAsync(file, budget, new JavaPartsReader(tools.Javac, tools.Java), checkpoints, PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(wentOn.PartsFromBefore > 0);
        Assert.Equal(2, neverStopped.AcrossParts.FoundMore);
        Assert.Equal(Said(neverStopped), Said(wentOn));
        Assert.Equal(neverStopped.AcrossParts.FoundMore, wentOn.AcrossParts.FoundMore);

        static List<string> Said(PartsRead read) => [.. read.Findings.Select(finding => $"{finding.RuleId} at {finding.Line}").Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void WhatAPartFoundIsKeptAndReadBackAsItWas()
    {
        var outcome = new PartOutcome
        {
            Number = 7, FirstLine = 120_001, LastLine = 140_000,
            Findings =
            [
                new Finding
                {
                    Kind = FindingKind.Logic, Severity = Severity.Error, Confidence = Confidence.Certain, File = "Big.java", Line = 120_500,
                    Title = "Division by zero", Explanation = "x", WhyItMatters = "y", SuggestedFix = "z", CorrectedExample = "", RuleId = "analysis-division-by-zero",
                    Slice = [120_498, 120_500], Witness = "n = 0",
                    Verified = Verification.NotTested.With(VerificationStage.Compiled, StageResult.Skipped, "Not compiled."),
                },
            ],
            Problems = [new PartProblem(120_777, "';' expected")],
            MostComplex = [new ComplexityKept(9, 120_100, "`work` decides 9 ways")],
            Tally = new PartTally { Functions = 140, CouldSettle = 3, Followed = 3, LogicGaveUp = ["logic-java-x"] },
        };

        var kept = JsonSerializer.Serialize(outcome);
        var readBack = JsonSerializer.Deserialize<PartOutcome>(kept)!;

        Assert.Equal(kept, JsonSerializer.Serialize(readBack));
        Assert.Equal(120_500, readBack.Findings[0].Line);
        Assert.Equal(StageResult.Skipped, readBack.Findings[0].Verified.Steps.Single().Result);
    }
}
