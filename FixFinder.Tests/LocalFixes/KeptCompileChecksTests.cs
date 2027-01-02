using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;

namespace FixFinder.Tests.LocalFixes;

/// <summary>
/// Compiles of fixes' copies kept between checks: read back as the compiler said them, with their errors parsed again; a
/// different check whenever the compiler beside them changed; never used once they are not what their name says; kept
/// only for the languages whose check reads nothing the key does not list; and a warm check the same as a cold one.
/// </summary>
public class KeptCompileChecksTests
{
    private static readonly IReadOnlyList<CapturedLine> JavacSaid =
    [
        new(1, StreamKind.StdErr, @"C:\work\shop\Prices.java:5: error: cannot find symbol", TimeSpan.FromMilliseconds(410)),
        new(2, StreamKind.StdErr, "        return totl;", TimeSpan.FromMilliseconds(411)),
        new(3, StreamKind.StdErr, "               ^", TimeSpan.FromMilliseconds(411)),
        new(4, StreamKind.StdErr, "  symbol:   variable totl", TimeSpan.FromMilliseconds(412)),
        new(5, StreamKind.StdErr, "  location: class Prices", TimeSpan.FromMilliseconds(412)),
        new(6, StreamKind.StdErr, "1 error", TimeSpan.FromMilliseconds(413)),
    ];

    private static string Key(char filling) => new(filling, 64);

    [Fact]
    public void ACheckKeptIsReadBackAsTheCompilerSaidItWithItsErrorsParsedAgain()
    {
        using var folder = new TempFolder();
        using var _ = KeptCompileChecks.KeepHere(folder.Path);
        var compiled = new CheckResult(true, 1, JavacSaid, CompileCheck.ErrorsIn(new ParserRegistry(), JavacSaid));
        Assert.NotEmpty(compiled.Errors);

        KeptCompileChecks.Write(Key('A'), compiled);
        var kept = KeptCompileChecks.Read(Key('A'));

        Assert.NotNull(kept);
        Assert.True(kept.Ran);
        Assert.Equal(compiled.ExitCode, kept.ExitCode);
        Assert.Equal(compiled.Lines, kept.Lines);
        Assert.Equal(compiled.Errors.Select(Described), kept.Errors.Select(Described));
        Assert.Equal(1, KeptCompileChecks.Count(folder.Path));
    }

    private static string Described(ParsedError error) =>
        $"{error.LanguageId}|{error.Confidence}|{error.ErrorCode}|{error.ExceptionType}|{error.Message}|{error.FirstLineSequence}|" +
        $"{string.Join(";", error.Frames.Select(frame => $"{frame.File}:{frame.Line}"))}|{error.CulpritFrame?.Location}|{error.Summary}";

    [Fact]
    public void NothingIsKeptOrReadWhereNoFolderIsChosen()
    {
        using var folder = new TempFolder();
        using (KeptCompileChecks.KeepHere(folder.Path)) KeptCompileChecks.Write(Key('B'), new CheckResult(true, 0, [], []));

        using var _ = KeptCompileChecks.KeepHere(null);

        Assert.Null(KeptCompileChecks.Folder);
        Assert.Null(KeptCompileChecks.Read(Key('B')));
        Assert.Null(KeptCompileChecks.KeyFor("remembered", new TargetSpec { ExecutablePath = Environment.ProcessPath!, WorkingDirectory = folder.Path }, "check.py"));
        KeptCompileChecks.Write(Key('C'), new CheckResult(true, 0, [], []));
        Assert.Equal(1, KeptCompileChecks.Count(folder.Path));
    }

    [Fact]
    public void ACompilerReplacedWhereItWasOrGivenAFileBesideItIsADifferentCheck()
    {
        using var toolchain = new TempFolder();
        var compiler = Path.Combine(toolchain.Path, "compiler.exe");
        File.WriteAllText(compiler, "the first compiler");

        var first = KeptCompileChecks.KeyFor("remembered", compiler, @"C:\work\check.py");
        Assert.NotNull(first);
        Assert.Equal(first, KeptCompileChecks.KeyFor("remembered", compiler, @"C:\work\check.py"));
        Assert.NotEqual(first, KeptCompileChecks.KeyFor("remembered differently", compiler, @"C:\work\check.py"));

        File.WriteAllText(compiler, "the compiler, upgraded in place");
        var replaced = KeptCompileChecks.KeyFor("remembered", compiler, @"C:\work\check.py");
        Assert.NotEqual(first, replaced);

        File.WriteAllText(Path.Combine(toolchain.Path, "runtime.dll"), "a library the compiler loads");
        Assert.NotEqual(replaced, KeptCompileChecks.KeyFor("remembered", compiler, @"C:\work\check.py"));

        Assert.Null(KeptCompileChecks.KeyFor("remembered", "python", @"C:\work\check.py"));
        Assert.Null(KeptCompileChecks.KeyFor("remembered", Path.Combine(toolchain.Path, "not-there.exe"), @"C:\work\check.py"));
    }

    [Fact]
    public void AKeptCheckThatIsNotWhatItsNameSaysOrCannotBeReadIsDeletedAndNotUsed()
    {
        using var folder = new TempFolder();
        using var _ = KeptCompileChecks.KeepHere(folder.Path);
        KeptCompileChecks.Write(Key('D'), new CheckResult(true, 0, [], []));

        var misnamed = Path.Combine(folder.Path, Key('E') + ".json");
        File.Copy(Path.Combine(folder.Path, Key('D') + ".json"), misnamed);
        var broken = Path.Combine(folder.Path, Key('F') + ".json");
        File.WriteAllText(broken, "{\"Format\":1,\"Key\":");

        Assert.Null(KeptCompileChecks.Read(Key('E')));
        Assert.Null(KeptCompileChecks.Read(Key('F')));
        Assert.False(File.Exists(misnamed));
        Assert.False(File.Exists(broken));
        Assert.NotNull(KeptCompileChecks.Read(Key('D')));
    }

    [Theory]
    [InlineData("check.py", true)]
    [InlineData("Check.java", true)]
    [InlineData("check.js", true)]
    [InlineData("check.ts", true)]
    [InlineData("check.rb", true)]
    [InlineData("check.php", true)]
    [InlineData("check.lua", true)]
    [InlineData("check.dart", true)]
    [InlineData("check.ps1", true)]
    [InlineData("check.sh", true)]
    [InlineData("check.bash", true)]
    [InlineData("Check.cs", false)]
    [InlineData("check.fsx", false)]
    [InlineData("check.c", false)]
    [InlineData("check.cpp", false)]
    [InlineData("check.go", false)]
    [InlineData("check.rs", false)]
    [InlineData("check.pl", false)]
    [InlineData("check.ex", false)]
    [InlineData("check.ml", false)]
    [InlineData("check.scala", false)]
    [InlineData("check.kt", false)]
    [InlineData("check.swift", false)]
    public void OnlyTheLanguagesWhoseCheckReadsNothingTheKeyDoesNotListAreKept(string file, bool kept) =>
        Assert.Equal(kept, KeptCompileChecks.KeptFor(file));

    /// <summary>
    /// A check that finds the copy compiled by an earlier Axiom - the in-process memory forgotten, as a new one starts -
    /// uses what it kept, and says the same as a check that compiles it afresh, with nothing kept.
    /// </summary>
    [Fact]
    public async Task ALaterAxiomUsesTheCompileAnEarlierOneKeptAndSaysWhatACompileAfreshSays()
    {
        if (TargetFactory.FindOnPath("python") is null && TargetFactory.FindOnPath("py") is null) return;

        using var program = new TempFolder();
        using var kept = new TempFolder();
        var file = Path.Combine(program.Path, "kept_check.py");
        File.WriteAllText(file, "print('hello')\n");
        var source = SourceFile.Read(file)!;
        IReadOnlyList<string> broken = ["def broken(:", $"    return '{Guid.NewGuid():N}'"];

        CheckResult first, warm, cold;
        long usedBefore;
        using (KeptCompileChecks.KeepHere(kept.Path))
        {
            first = await CompileCheck.RunAsync(source, broken, null, CancellationToken.None);
            CompileCheck.ForgetRemembered();
            usedBefore = KeptCompileChecks.Used;
            warm = await CompileCheck.RunAsync(source, broken, null, CancellationToken.None);
        }

        var used = KeptCompileChecks.Used - usedBefore;
        using (KeptCompileChecks.KeepHere(null))
        {
            CompileCheck.ForgetRemembered();
            cold = await CompileCheck.RunAsync(source, broken, null, CancellationToken.None);
        }

        Assert.True(first.Ran);
        Assert.NotEmpty(first.Errors);
        Assert.Equal(1, KeptCompileChecks.Count(kept.Path));
        Assert.True(used >= 1, $"{used} kept compiles used");
        Assert.NotSame(first, warm);
        Assert.Equal(first.Lines.Select(line => line.Text), warm.Lines.Select(line => line.Text));
        Assert.Equal(first.ExitCode, warm.ExitCode);
        Assert.Equal(first.Errors.Select(Described), warm.Errors.Select(Described));

        // A copy compiled afresh is written to a folder of its own, named afresh, so only its path differs from the kept one's.
        Assert.Equal(cold.ExitCode, warm.ExitCode);
        Assert.Equal(cold.Errors.Select(error => $"{error.LanguageId}|{error.ExceptionType}|{error.Message}|{error.CulpritFrame?.Line}"),
            warm.Errors.Select(error => $"{error.LanguageId}|{error.ExceptionType}|{error.Message}|{error.CulpritFrame?.Line}"));
    }
}
