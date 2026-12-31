using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Analysis.ResourceBudgets;

namespace FixFinder.Tests;

/// <summary>The cases of an enum are known where its values are always one of them, and in every part of a file read in parts.</summary>
public class EnumCasesTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static string Said(IReadOnlyDictionary<string, IReadOnlyList<string>> cases) =>
        string.Join("; ", cases.OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => $"{each.Key}: {string.Join(" ", each.Value)}"));

    [Theory]
    [InlineData("enum Size { SMALL, LARGE }", "Size: SMALL LARGE")]
    [InlineData("enum Size { SMALL(1), LARGE(2); final int many; static final Size FIRST = SMALL; Size(int many) { this.many = many; } }", "Size: SMALL LARGE")]
    [InlineData("enum Size { SMALL { int of() { return 1; } }, LARGE { int of() { return 2; } }; abstract int of(); }", "Size: SMALL LARGE")]
    [InlineData("class Shop { enum Size { SMALL, LARGE } }", "Size: SMALL LARGE")]
    [InlineData("class Shop { enum Size { SMALL } }\nclass Other { enum Size { WIDE } }", "")]
    [InlineData("class Size { static final Size SMALL = new Size(); }", "")]
    public async Task JavasConstantsAreItsCases(string code, string expected)
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var path = Path.Combine(_temp.Path, "Sizes.java");
        await File.WriteAllTextAsync(path, code + "\n");

        Assert.Equal(expected, Said(EnumCases.Of(await JavaFrontend.ReadAsync([path], tools.Javac, tools.Java))));
    }

    [Theory]
    [InlineData("from enum import Enum\nclass Size(Enum):\n    SMALL = 1\n    LARGE = 2\n    _ignore_ = []\n    def wide(self):\n        return False\n", "Size: SMALL LARGE")]
    [InlineData("import enum\nclass Size(enum.IntEnum):\n    SMALL = 1\n", "Size: SMALL")]
    [InlineData("from enum import Flag\nclass Mood(Flag):\n    CALM = 1\n    LOUD = 2\n", "")]
    [InlineData("class Size:\n    SMALL = 1\n", "")]
    public async Task PythonsEnumsHaveCasesAndItsFlagsNone(string code, string expected)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var path = Path.Combine(_temp.Path, "sizes.py");
        await File.WriteAllTextAsync(path, code);

        Assert.Equal(expected, Said(EnumCases.Of(await PythonFrontend.ReadAsync([path], python))));
    }

    [Fact]
    public async Task PhpsCasesAreKnownAndCSharpsAreNotAsOneMayHoldAnyNumber()
    {
        var php = Path.Combine(_temp.Path, "sizes.php");
        await File.WriteAllTextAsync(php, "<?php\nenum Size: string { case Small = 's'; case Large = 'l'; const First = self::Small; }\n");
        var cSharp = Path.Combine(_temp.Path, "Sizes.cs");
        await File.WriteAllTextAsync(cSharp, "enum Size { Small, Large }\n");

        Assert.Equal("Size: Small Large", Said(EnumCases.Of(await PhpFrontend.ReadAsync([php]))));
        Assert.Equal("", Said(EnumCases.Of(await CSharpFrontend.ReadAsync([cSharp]))));
    }

    /// <summary>The outline names what javac does, or nothing: a constant with an annotation of its own leaves the enum's cases unknown.</summary>
    [Theory]
    [InlineData("enum Size { SMALL, LARGE }", "Size: SMALL LARGE")]
    [InlineData("enum Size {\n    SMALL(1, \"a, b\"), // the first, of two\n    LARGE(2);\n    final int many;\n}", "Size: SMALL LARGE")]
    [InlineData("enum Size {\n    SMALL,\n    LARGE,\n    ;\n    int many;\n}", "Size: SMALL LARGE")]
    [InlineData("enum Size {\n    SMALL,\n    @Deprecated LARGE\n}", "")]
    [InlineData("enum Size {\n    SMALL { int of() { return 1; } }, LARGE;\n}", "")]
    [InlineData("class Shop {\n    enum Size { SMALL }\n    int many;\n}\nclass Other {\n    enum Size { WIDE }\n}", "")]
    public async Task ALargeFilesOutlineKeepsThem(string code, string expected)
    {
        var path = Path.Combine(_temp.Path, "Sizes.java");
        await File.WriteAllTextAsync(path, code + "\n");

        var outline = await JavaFileOutline.ReadAsync(path, 2, PartitionedAnalysis.CharactersPerPart, CancellationToken.None);

        Assert.Equal(expected, Said(outline.EnumCases));
    }

    /// <summary>A part that uses an enum another part declares knows its cases as the whole file does.</summary>
    [Fact]
    public async Task APartKnowsTheCasesOfAnEnumDeclaredOutsideIt()
    {
        if (JavaFrontend.FindTools() is not { } tools) return;
        var path = Path.Combine(_temp.Path, "Sizes.java");
        await File.WriteAllTextAsync(path, """
            class Sizes {
                enum Size { SMALL, LARGE }

                static int first(int many) {
                    return many + 1;
                }

                static int all(Size size) {
                    String label = null;
                    switch (size) {
                        case SMALL: label = "small"; break;
                        case LARGE: label = "large"; break;
                    }
                    return label.length();
                }

                static int some(Size size) {
                    String label = null;
                    switch (size) {
                        case SMALL: label = "small"; break;
                    }
                    return label.length();
                }
            }

            """.ReplaceLineEndings("\n"));

        var read = await PartitionedAnalysis.ReadAsync(path, new LargeFileBudget { Profile = ResourceProfile.Custom, LinesPerPart = 3, PartsAtOnce = 2 }, new JavaPartsReader(tools.Javac, tools.Java), null,
            PartitionedAnalysis.ReportedUncompiled, null, null, CancellationToken.None);

        Assert.True(read.Parts > 2);
        Assert.Equal(["analysis-null-used@22"], read.Findings.Where(finding => finding.RuleId.StartsWith("analysis-", StringComparison.Ordinal)).Select(finding => $"{finding.RuleId}@{finding.Line}"));
    }
}
