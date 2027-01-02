using FixFinder.Core;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>Saying which language a program is in: what it narrows, and what it must never lose.</summary>
public class CodeLanguageTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void EveryRuleBelongsToAtLeastOneLanguage()
    {
        var unreached = LocalFixEngine.Rules
            .Where(rule => !CodeLanguage.All.Where(l => !l.IsAny).Any(l => l.Reads(rule)))
            .Select(rule => rule.Id)
            .ToList();

        Assert.Empty(unreached);
    }

    [Theory]
    [InlineData("Python", "python-", "java-")]
    [InlineData("Java", "java-", "js-")]
    [InlineData("C#", "csharp-", "c-")]
    [InlineData("C", "c-", "csharp-")]
    [InlineData("C++", "cpp-", "go-")]
    [InlineData("JavaScript", "js-", "java-")]
    [InlineData("Go", "go-", "python-")]
    [InlineData("Scala", "scala-", "java-")]
    [InlineData("OCaml", "ocaml-", "scala-")]
    [InlineData("Rust", "rust-", "go-")]
    [InlineData("Ruby", "ruby-", "rust-")]
    [InlineData("PHP", "php-", "ruby-")]
    [InlineData("Lua", "lua-", "php-")]
    [InlineData("Perl", "perl-", "php-")]
    [InlineData("Dart", "dart-", "perl-")]
    [InlineData("Fortran", "fortran-", "dart-")]
    [InlineData("PowerShell", "powershell-", "fortran-")]
    [InlineData("Bash", "bash-", "powershell-")]
    [InlineData("Kotlin", "kotlin-", "scala-")]
    [InlineData("Swift", "swift-", "kotlin-")]
    [InlineData("Elixir", "elixir-", "powershell-")]
    [InlineData("Erlang", "erlang-", "elixir-")]
    [InlineData("F#", "fsharp-", "erlang-")]
    // TypeScript reads JavaScript's rules too: once its types are stripped, it is JavaScript.
    [InlineData("TypeScript", "ts-", "fsharp-")]
    [InlineData("TypeScript", "js-", "python-")]
    public void ALanguageKeepsItsOwnRulesAndNoOthers(string name, string own, string other)
    {
        var language = CodeLanguage.All.Single(l => l.Name == name);
        var kept = LocalFixEngine.Rules.Where(language.Reads).ToList();

        Assert.NotEmpty(kept);
        Assert.Equal(LocalFixEngine.Rules.Count(r => r.Id.StartsWith(own, StringComparison.Ordinal)),
            kept.Count(r => r.Id.StartsWith(own, StringComparison.Ordinal)));
        Assert.DoesNotContain(kept, r => r.Id.StartsWith(other, StringComparison.Ordinal));
    }

    [Fact]
    public void AnyLanguageKeepsEverything()
    {
        Assert.All(LocalFixEngine.Rules, rule => Assert.True(CodeLanguage.Any.Reads(rule)));
        Assert.Equal(new Core.Parsing.ParserRegistry().Parsers.Count, CodeLanguage.Any.Parsers().Parsers.Count);
    }

    [Theory]
    [InlineData("Python", new[] { "python", "generic" })]
    [InlineData("Java", new[] { "java", "generic" })]
    [InlineData("C#", new[] { "csharp", "msvc", "generic" })]
    [InlineData("C", new[] { "gcc", "msvc", "c-assert", "generic" })]
    [InlineData("C++", new[] { "gcc", "msvc", "c-assert", "generic" })]
    [InlineData("JavaScript", new[] { "node", "generic" })]
    [InlineData("Go", new[] { "go", "generic" })]
    public void ALanguageReadsOutputWithItsOwnParsersAndTheGenericOne(string name, string[] parsers)
    {
        var language = CodeLanguage.All.Single(l => l.Name == name);

        Assert.Equal(parsers.Order(), language.Parsers().Parsers.Select(p => p.LanguageId).Distinct().Order());
    }

    [Theory]
    [InlineData("app.py", "Python")]
    [InlineData("Main.java", "Java")]
    [InlineData("Program.cs", "C#")]
    [InlineData("main.cpp", "C++")]
    [InlineData("main.c", "C")]
    [InlineData("index.mjs", "JavaScript")]
    [InlineData("main.go", "Go")]
    [InlineData("index.html", "HTML")]
    [InlineData("about.htm", "HTML")]
    [InlineData("site.css", "CSS")]
    public void ASourceFileIsKnownByItsExtension(string file, string language) =>
        Assert.Equal(language, CodeLanguage.Of(file)?.Name);

    [Fact]
    public void AFileOfAnotherLanguageIsRefusedButAnExecutableIsNot()
    {
        Assert.Contains("is a Python file, but Java is selected", CodeLanguage.Java.Refuses(@"C:\work\app.py"));
        Assert.Null(CodeLanguage.Java.Refuses(@"C:\work\Main.java"));
        Assert.Null(CodeLanguage.Java.Refuses(@"C:\work\built.exe"));
        Assert.Null(CodeLanguage.Any.Refuses(@"C:\work\app.py"));
    }

    [Fact]
    public void ThePickerOffersTheLanguagesFilesFirst()
    {
        var filter = CodeLanguage.Go.FileDialogFilter("Everything (*.*)|*.*");

        Assert.StartsWith("Go files (*.go)|*.go|", filter);
        Assert.EndsWith("Everything (*.*)|*.*", filter);
        Assert.Equal("Everything (*.*)|*.*", CodeLanguage.Any.FileDialogFilter("Everything (*.*)|*.*"));
    }

    [Fact]
    public async Task APythonProgramGetsTheSameAnswerWithPythonChosenAsWithAnyLanguage()
    {
        if (TargetFactory.FindOnPath("python") is null && TargetFactory.FindOnPath("py") is null) return;

        var file = Path.Combine(_temp.Path, "app.py");
        await File.WriteAllTextAsync(file, "count = 3\nif count > 2\n    print(count)\n");

        async Task<SessionOutcome> Run(CodeLanguage language)
        {
            using var http = new FixFinderHttpClient();
            var session = new FixFinderSession(http, new FixSourceRegistry()) { Language = language };

            return await session.RunAsync(TargetFactory.FromFile(file), new SearchBudget(Cache: CacheMode.CacheOnly), CancellationToken.None);
        }

        var any = await Run(CodeLanguage.Any);
        var python = await Run(CodeLanguage.Python);

        Assert.Equal(any.Result, python.Result);
        Assert.Equal(any.Headline, python.Headline);
        Assert.Equal(any.Error?.Summary, python.Error?.Summary);
        Assert.Equal(any.Best?.Id, python.Best?.Id);
        Assert.Equal("local:python-expected-colon", python.Best?.Id);
    }
}
