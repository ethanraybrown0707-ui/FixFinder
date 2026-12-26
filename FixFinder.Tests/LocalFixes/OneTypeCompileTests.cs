using System.Diagnostics;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Tests;

/// <summary>
/// Showing a copy of a large Java file compiles by compiling only the type its change is in: how the file is split into
/// its types, what a class file shows other types, and that the answer is only ever yes when the whole copy does compile.
/// </summary>
public class OneTypeCompileTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Shop = """
        import java.util.List;

        public class Shop {
            public static void main(String[] args) {
                int total = Prices.total(List.of(1, 2, 3));
                System.out.println(total);
            }
        }

        class Prices {
            static final int TAX = 20;

            static int total(List<Integer> prices) {
                int sum = 0;
                for (int price : prices) sum += price;
                return sum;
            }

            private static int unused() {
                return 0;
            }
        }
        """;

    private static string[] LinesOf(string text) => text.Replace("\r\n", "\n").Split('\n');

    private static string[] Replaced(string[] lines, int lineNumber, params string[] replacement) =>
        [.. lines.Take(lineNumber - 1), .. replacement, .. lines.Skip(lineNumber)];

    [Fact]
    public void EachTopLevelTypeRunsFromAfterTheOneBeforeToItsClosingBrace()
    {
        var split = OneTypeCompile.TypesOf(LinesOf(Shop));

        Assert.NotNull(split);
        Assert.Equal(1, split.Value.HeaderEnd);
        Assert.Equal([new OneTypeCompile.TypeLines(2, 8), new OneTypeCompile.TypeLines(9, 22)], split.Value.Types);
    }

    [Fact]
    public void AFileWithAUnicodeEscapeIsNotSplit() =>
        Assert.Null(OneTypeCompile.TypesOf(["class A {", "    char letter = '\\u0041';", "}", "class B { }"]));

    [Fact]
    public void TwoTypesOnOneLineAreNotSplit() =>
        Assert.Null(OneTypeCompile.TypesOf(["class A { }  class B {", "}"]));

    [Fact]
    public void ATypeThatBeginsOnTheLastImportsLineIsNotSplit() =>
        Assert.Null(OneTypeCompile.TypesOf(["import java.util.List; class A {", "}", "class B { }"]));

    [Fact]
    public void BracesInTextAndCommentsAreNotCounted()
    {
        var split = OneTypeCompile.TypesOf(["class A {", "    String open = \"{\"; // }", "    /* } */", "}", "class B {", "}"]);

        Assert.NotNull(split);
        Assert.Equal([new OneTypeCompile.TypeLines(1, 4), new OneTypeCompile.TypeLines(5, 6)], split.Value.Types);
    }

    [Fact]
    public void TheLinesAChangeReplacesAreFoundFromBothEnds()
    {
        var lines = LinesOf(Shop);

        Assert.Equal((14, 14), OneTypeCompile.ChangedLines(lines, Replaced(lines, 14, "        int sum = 1;")));
        Assert.Equal((15, 14), OneTypeCompile.ChangedLines(lines, [.. lines.Take(14), "        sum += 0;", .. lines.Skip(14)]));
        Assert.Equal((14, 14), OneTypeCompile.ChangedLines(lines, [.. lines.Take(13), .. lines.Skip(14)]));
        Assert.Null(OneTypeCompile.ChangedLines(lines, [.. lines]));
    }

    [Fact]
    public void ATypeAloneIsCompiledAgainstTheWholeFilesClassesWithNoOtherSource()
    {
        var copy = Path.Combine("folder", "Shop.java");

        var alone = OneTypeCompile.AloneArguments(
            ["--release", "17", "-proc:none", "-Xlint:cast", "-d", "out", "-cp", "lib.jar", "-sourcepath", "src", copy], copy, "whole", "none");

        Assert.Equal(["--release", "17", "-proc:none", "-Xlint:cast", "-d", "out", "-cp", "whole" + Path.PathSeparator + "lib.jar", "-sourcepath", "none", "-implicit:none", copy], alone);
        Assert.Equal(["-proc:none", "-d", "out", "-sourcepath", "none", "-cp", "whole", "-implicit:none", copy],
            OneTypeCompile.AloneArguments(["-proc:none", "-d", "out", "-sourcepath", "src", copy], copy, "whole", "none"));
    }

    [Theory]
    [InlineData("-processorpath")]
    [InlineData("--module-path")]
    [InlineData("--patch-module")]
    [InlineData("-Werror")]
    public void AProgramWithAProcessorAModuleOrWarningsMadeErrorsIsCompiledWhole(string argument)
    {
        var copy = Path.Combine("folder", "Shop.java");
        Assert.Null(OneTypeCompile.AloneArguments(["-d", "out", argument, "value", copy], copy, "whole", "none"));
    }

    [Fact]
    public void ACopyNotGivenLastIsCompiledWhole()
    {
        var copy = Path.Combine("folder", "Shop.java");
        Assert.Null(OneTypeCompile.AloneArguments(["-d", "out", copy, "Other.java"], copy, "whole", "none"));
    }

    /// <summary>The class file javac makes of <paramref name="type"/> from this source, or null with no javac here.</summary>
    private byte[]? Compiled(string name, string source, string type)
    {
        if (Toolchains.FindJavac() is not { } javac) return null;

        var folder = Path.Combine(_temp.Path, name);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "Shop.java");
        File.WriteAllText(file, source);

        var start = new ProcessStartInfo(javac.Program) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "-proc:none", "-d", Path.Combine(folder, "out"), file }) start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var said = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, said);

        return File.ReadAllBytes(Path.Combine(folder, "out", type + ".class"));
    }

    private string? ShownOf(string name, string source, string type = "Prices") =>
        Compiled(name, source, type) is { } bytes ? JavaClassFile.From(bytes)?.Shown : null;

    [Fact]
    public void AChangeInsideAMethodOrToAPrivateMethodShowsOtherTypesNothingNew()
    {
        if (ShownOf("before", Shop) is not { } before) return;

        Assert.Equal(before, ShownOf("body", Shop.Replace("int sum = 0;", "int sum = 0 + 0;")));
        Assert.Equal(before, ShownOf("private", Shop.Replace("private static int unused()", "private static long unused()").Replace("return 0;", "return 1L;")));
    }

    [Theory]
    [InlineData("return type", "static int total(", "static long total(")]
    [InlineData("constant", "TAX = 20;", "TAX = 21;")]
    [InlineData("access", "static int total(", "public static int total(")]
    [InlineData("generic signature", "List<Integer> prices", "List<? extends Integer> prices")]
    [InlineData("exceptions", "static int total(List<Integer> prices) {", "static int total(List<Integer> prices) throws Exception {")]
    public void AChangeToWhatOtherTypesCanUseShowsThem(string what, string written, string changedTo)
    {
        var changed = Shop.Replace(written, changedTo).Replace("int total = Prices.total(List.of(1, 2, 3));", "long total = 0;");
        if (ShownOf("before-" + what.Replace(' ', '-'), Shop.Replace("int total = Prices.total(List.of(1, 2, 3));", "long total = 0;")) is not { } before) return;

        Assert.NotEqual(before, ShownOf("after-" + what.Replace(' ', '-'), changed));
    }

    [Fact]
    public void AnAnnotationIsNotComparedSoTwoOfItAreNeverSaidToShowTheSame()
    {
        if (Compiled("annotated", Shop.Replace("    static int total(", "    @Deprecated\n    static int total("), "Prices") is not { } bytes) return;

        Assert.Null(JavaClassFile.From(bytes)!.Shown);
    }

    [Fact]
    public void BytesThatAreNotAClassFileAreNotRead() => Assert.Null(JavaClassFile.From([1, 2, 3, 4, 5, 6, 7, 8]));

    /// <summary>Asks until the file as it is has been compiled - it is not waited for - and the answer is yes, for up to two minutes.</summary>
    private static async Task<bool> CompilesOnceReadyAsync(SourceFile source, IReadOnlyList<string> changed)
    {
        var until = DateTime.UtcNow.AddMinutes(2);
        while (DateTime.UtcNow < until)
        {
            if (await OneTypeCompile.CompilesAsync(source, changed, CancellationToken.None)) return true;
            await Task.Delay(250);
        }

        return false;
    }

    [Fact]
    public async Task OnlyACopyTheWholeOfWhichCompilesIsSaidToCompile()
    {
        var file = Path.Combine(_temp.Path, "whole", "Shop.java");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, Shop);
        var source = SourceFile.Read(file)!;

        if (JavaSetup.For(file).Setup is not { } setup || JavaCompileServer.For(setup.Jdk.Javac) is not { } server) return;

        var lines = source.Lines.ToArray();

        // The javac kept running is trusted only once it has agreed with javac run on its own; two checks of different copies compare them.
        Assert.True((await CompileCheck.RunAsync(source, lines, null, CancellationToken.None)).Clean);
        Assert.True((await CompileCheck.RunAsync(source, Replaced(lines, 14, "        int sum = 0 * 1;"), null, CancellationToken.None)).Clean);
        if (!server.Trust.Trusted) return;

        var insidePrices = Replaced(lines, 14, "        int sum = 0 + 0;");
        var insideShop = Replaced(lines, 6, "        System.out.println(total + 1);");

        Assert.True(await CompilesOnceReadyAsync(source, insidePrices));
        Assert.True((await CompileCheck.RunAsync(source, insidePrices, null, CancellationToken.None)).Clean);
        Assert.True(await OneTypeCompile.CompilesAsync(source, insideShop, CancellationToken.None));
        Assert.True((await CompileCheck.RunAsync(source, insideShop, null, CancellationToken.None)).Clean);

        // Prices alone still compiles with total giving back a long, but Shop, which keeps it in an int, then does not.
        var widened = Replaced(lines, 13, "    static long total(List<Integer> prices) {");
        Assert.False(await OneTypeCompile.CompilesAsync(source, widened, CancellationToken.None));
        Assert.False((await CompileCheck.RunAsync(source, widened, null, CancellationToken.None)).Clean);

        var broken = Replaced(lines, 16, "        return sum + \"\";");
        Assert.False(await OneTypeCompile.CompilesAsync(source, broken, CancellationToken.None));

        // A change that ends the type early is never taken for one inside it.
        var endedEarly = Replaced(lines, 16, "        return sum; } }");
        Assert.False(await OneTypeCompile.CompilesAsync(source, endedEarly, CancellationToken.None));
    }
}
