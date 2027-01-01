using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;

namespace FixFinder.Tests;

/// <summary>
/// What a finding says its line fails for has to be so when it fails: a variable a loop gives a value each time round is said to be what it was
/// the time that matters, and never what it was a round before, and a field that was read is not one of nothing.
/// </summary>
public class WhatAnExampleSaysTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<string> SaidOf(string file, string code)
    {
        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));
        var program = Path.GetExtension(file) switch
        {
            ".js" => await JavaScriptFrontend.ReadAsync([path]),
            ".cs" => await CSharpFrontend.ReadAsync([path]),
            ".php" => await PhpFrontend.ReadAsync([path]),
            _ => await CFrontend.ReadAsync([path]),
        };
        Assert.Empty(program.Problems);
        return Assert.Single(AbstractChecks.Run(program, new SourceText()), finding => finding.CheckId == "analysis-null-used").Message;
    }

    [Theory]
    [InlineData("first.js", "=== null")]
    [InlineData("first.js", "== null")]
    [InlineData("first.js", "=== undefined")]
    public async Task InJavaScriptTheItemThatWasNotChosenIsTheOneItSays(string file, string asked)
    {
        var said = await SaidOf(file, $$"""
            function first(items) {
                if (items.length === 0) return 0;
                let chosen = null;
                for (const item of items) if (item.size > 3) chosen = item;
                if (chosen {{asked}}) console.log("none");
                return chosen.size;
            }
            """);

        Assert.Contains("`item.size` is 0", said);
    }

    [Fact]
    public async Task InCSharpTheLoopsVariableIsCalledByItsName()
    {
        var said = await SaidOf("First.cs", """
            using System;
            using System.Collections.Generic;
            static class First
            {
                static int Of(List<string> items)
                {
                    if (items.Count == 0) return 0;
                    string chosen = null;
                    foreach (var item in items) if (item.Length > 3) chosen = item;
                    if (chosen == null) Console.WriteLine("none");
                    return chosen.Length;
                }
            }
            """);

        Assert.Contains("`item.Length` is 0", said);
        Assert.DoesNotContain("next(", said);
    }

    [Fact]
    public async Task InPhpAFieldThatWasReadIsOneOfSomething()
    {
        var said = await SaidOf("first.php", """
            <?php
            function first(array $items): int
            {
                if (!$items) {
                    return 0;
                }
                $chosen = null;
                foreach ($items as $item) {
                    if ($item->size > 3) {
                        $chosen = $item;
                    }
                }
                if ($chosen === null) {
                    echo "none";
                }
                return $chosen->size();
            }
            """);

        Assert.Contains("`$item->size` is 0", said);
    }

    /// <summary>A list whose length was asked for and that is then gone through has one length: it is not 1 item long and empty.</summary>
    [Theory]
    [InlineData("last.js", "function last(items) {\n    if (items.length === 0) return 0;\n    let chosen = null;\n    for (const item of items) {\n        if (item.size > 3) chosen = item;\n    }\n    return chosen.size;\n}", "`items.length` is 4 and `item.size` is 0", "`items` ")]
    [InlineData("Last.cs", "class Last\n{\n    static int Of(dynamic rows)\n    {\n        if (rows.Count == 0) return 0;\n        string chosen = null;\n        foreach (string row in rows) if (row.Length > 3) chosen = row;\n        return chosen.Length;\n    }\n}", "`rows.Count` is 4 and `row` is empty", "`rows` ")]
    public async Task AListAndTheLengthAskedForAreOneThing(string file, string code, string expected, string twice)
    {
        var said = await SaidOf(file, code + "\n");

        Assert.Contains(expected, said);
        Assert.DoesNotContain(twice, said);
    }

    /// <summary>How many a list holds is never below 0, so the number other than 0 that an example gives is 1.</summary>
    [Theory]
    [InlineData("rows.js", "function first(at, one) {\n    let chosen = null;\n    if (at.rows.length === 0) chosen = one;\n    return chosen.value;\n}", "`at.rows.length` is 1")]
    [InlineData("Rows.cs", "class Rows\n{\n    public System.Collections.Generic.List<string> Held;\n    static int First(Rows at, string one)\n    {\n        string chosen = null;\n        if (at.Held.Count == 0) chosen = one;\n        return chosen.Length;\n    }\n}", "`at.Held.Count` is 1")]
    [InlineData("rows.cpp", "#include <vector>\nstruct Page { std::vector<int> rows; };\nint first(Page *at, int *one) {\n    int *chosen = nullptr;\n    if (at->rows.size() == 0) chosen = one;\n    return *chosen;\n}", "what `at->rows.size()` returns is 1")]
    [InlineData("rows.c", "#include <string.h>\nstruct page { char *name; };\nint first(struct page *at, int *one) {\n    int *chosen = NULL;\n    if (strlen(at->name) == 0) chosen = one;\n    return *chosen;\n}", "what `strlen(at->name)` returns is 1")]
    public async Task ALengthIsNeverSaidToBeBelowZero(string file, string code, string expected) => Assert.Contains(expected, await SaidOf(file, code + "\n"));

    [Fact]
    public async Task InGoTheLengthOfAListIsNeverBelowZeroAndAFieldCalledLengthMayBe()
    {
        var path = Path.Combine(_temp.Path, "rows.go");
        if (GoFrontend.FindGo(path) is not { } go) return;
        await File.WriteAllTextAsync(path, "package main\n\ntype node struct{ value int }\ntype page struct {\n\trows   []int\n\tLength int\n}\n\n" +
                                          "func held(at *page, one *node) int {\n\tvar chosen *node\n\tif len(at.rows) == 0 {\n\t\tchosen = one\n\t}\n\treturn chosen.value\n}\n\n" +
                                          "func said(at *page, one *node) int {\n\tvar chosen *node\n\tif at.Length >= 0 {\n\t\tchosen = one\n\t}\n\treturn chosen.value\n}\n");

        var said = AbstractChecks.Run(await GoFrontend.ReadAsync([path], go), new SourceText()).Where(finding => finding.CheckId == "analysis-null-used").OrderBy(finding => finding.Span.Line).ToList();

        Assert.Equal([14, 22], said.Select(finding => finding.Span.Line));
        Assert.Contains("`len(at.rows)` is 1", said[0].Message);
        Assert.Contains("`at.Length` is -1", said[1].Message);
    }

    /// <summary>scanf("%d", &amp;parts); gives parts whatever number is typed, 0 among them, unless the code asks before it goes on.</summary>
    [Theory]
    [InlineData("int parts;\n    scanf(\"%d\", &parts);", "division-by-zero@6: the number typed at line 5 is 0")]
    [InlineData("int parts = 1;\n    std::scanf(\"%d\", &parts);", "division-by-zero@6: the number typed at line 5 is 0")]
    [InlineData("int first;\n    int parts;\n    scanf(\"%d %d\", &first, &parts);", "division-by-zero@7: the number typed at line 6 is 0")]
    [InlineData("int parts;\n    scanf(\"%d\", &parts);\n    if (parts == 0) printf(\"no parts\");", "division-by-zero@7: the number typed at line 5 is 0")]
    [InlineData("int parts;\n    scanf(\"%d\", &parts);\n    if (parts == 0) return 0;", "")]
    [InlineData("int parts = 0;\n    do { scanf(\"%d\", &parts); } while (parts <= 0);", "")]
    [InlineData("char parts;\n    scanf(\"%c\", &parts);", "")]
    [InlineData("int parts;\n    if (scanf(\"%d\", &parts) != 1) return 1;", "")]
    [InlineData("unsigned parts;\n    scanf(\"%u\", &parts);\n    if (parts < 0) return 1;\n    if (parts == 0) return 2;", "never-true@6: `parts` has a type that holds no number below 0")]
    public async Task InCWhatScanfReadsIsTheNumberTyped(string asked, string expected)
    {
        var path = Path.Combine(_temp.Path, asked.Contains("std::", StringComparison.Ordinal) ? "parts.cpp" : "parts.c");
        await File.WriteAllTextAsync(path, $"#include <stdio.h>\n\nint shared(void) {{\n    {asked}\n    return 10 / parts;\n}}\n");

        var program = await CFrontend.ReadAsync([path]);
        Assert.Empty(program.Problems);
        var found = AbstractChecks.Run(program, new SourceText()).Where(finding => finding.Severity != Severity.Suggestion).ToList();

        if (expected.Length == 0) Assert.Empty(found.Select(finding => finding.Message));
        else
        {
            var parts = expected.Split(": ", 2);
            Assert.Equal($"analysis-{parts[0]}", $"{Assert.Single(found).CheckId}@{found[0].Span.Line}");
            Assert.Contains(parts[1], found[0].Message);
        }
    }

    [Fact]
    public async Task InCWhatAnEarlierRoundFoundIsNotSaidOfTheRoundThatFails()
    {
        var said = await SaidOf("split.c", """
            #include <stdlib.h>
            #include <string.h>
            void split(const char *line) {
                for (const char *at = line; *at != '\0'; at++) {
                    const char *equals = strchr(at, '=');
                    if (equals != NULL) {
                        int length = equals - at;
                        char *name = malloc(length + 1);
                        name[length] = '\0';
                        free(name);
                    }
                }
            }
            """);

        Assert.Contains("what `malloc(length + 1)` returns is NULL", said);
        Assert.DoesNotContain("`equals` is NULL", said);
    }

    /// <summary>if ((made = socket(...)) &lt; 0) fail(); on an unsigned made catches nothing, and is said to although it only stops the program.</summary>
    [Fact]
    public async Task AnUnsignedNumberAskedWhetherItIsBelowZeroIsSaidToNeverBe()
    {
        var path = Path.Combine(_temp.Path, "made.c");
        await File.WriteAllTextAsync(path, "#include <stdint.h>\n#include <stdlib.h>\nint made(void) {\n    uint32_t held;\n    if ((held = socket(1, 2, 0)) < 0) {\n        exit(1);\n    }\n    return 0;\n}\n" +
                                          "int counted(int many) {\n    if (many > 0) {\n        if (many < 0) exit(1);\n    }\n    return 0;\n}\n");

        var finding = Assert.Single(AbstractChecks.Run(await CFrontend.ReadAsync([path]), new SourceText()));

        Assert.Equal(("analysis-never-true", 5), (finding.CheckId, finding.Span.Line));
        Assert.EndsWith("`held` has a type that holds no number below 0", finding.Message);
    }
}
