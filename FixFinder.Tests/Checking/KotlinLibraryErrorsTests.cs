using FixFinder.Core.Checking;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Tests;

/// <summary>
/// A Kotlin program that uses a library this computer does not have: the errors that may be there only because of it are set aside and
/// the library is named, and the program's own mistakes stay. Each program in <c>Fixtures/Kotlin/Libraries</c> has what Kotlin 2.5.0
/// said of it beside it.
/// </summary>
public class KotlinLibraryErrorsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static LibraryErrors.Sorted Sorted(string name)
    {
        var folder = Path.Combine(KotlinSamples.Root, "Libraries", name);
        var said = Fixtures.FromText(File.ReadAllText(Path.Combine(folder, "said.txt")).TrimEnd());
        return KotlinLibraryErrors.Sort(new KotlinCompileParser().ParseAll(said), Path.Combine(folder, name + ".kt"));
    }

    private static IEnumerable<int?> Lines(IEnumerable<ParsedError> errors) => errors.Select(error => error.CulpritFrame?.Line);

    /// <summary>A number given a text is a mistake whether or not the coroutines are there.</summary>
    [Fact]
    public void WhatALibraryDoesNotExplainStays()
    {
        var sorted = Sorted("coroutines");

        Assert.Equal([12], Lines(sorted.CodeErrors));
        Assert.Equal(10, sorted.FromLibraries);
        Assert.Contains("kotlinx.coroutines", sorted.Note, StringComparison.Ordinal);
        Assert.Contains("the 10 errors Kotlin gave that may be there only because of it are not shown as mistakes", sorted.Note, StringComparison.Ordinal);
    }

    /// <summary>A package of Kotlin's, Java's or the program's own, misspelt, is the program's mistake and not a library that is missing.</summary>
    [Fact]
    public void AMisspeltPackageOfKotlinsOrTheProgramsOwnIsAMistake()
    {
        var sorted = Sorted("gson");

        Assert.Equal([5, 7, 8, 9, 20], Lines(sorted.CodeErrors));
        Assert.Contains("com.google.gson", sorted.Note, StringComparison.Ordinal);
        Assert.Contains("kotlin.test", sorted.Note, StringComparison.Ordinal);
        Assert.DoesNotContain("java.utl", sorted.Note, StringComparison.Ordinal);
    }

    /// <summary>What a class built on a library's has, and what is asked of it, may all come from the library.</summary>
    [Fact]
    public void WhatAClassTakesFromALibrarysIsNotAMistake()
    {
        var sorted = Sorted("extends");

        Assert.Empty(sorted.CodeErrors);
        foreach (var package in new[] { "org.springframework", "org.junit.jupiter.api", "javafx" }) Assert.Contains(package, sorted.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void WithNoLibraryMissingEveryErrorIsKept()
    {
        var file = Path.Combine(KotlinSamples.FolderOf("Mistakes", "UnknownName"), "UnknownName.kt");
        var errors = new KotlinCompileParser().ParseAll(KotlinSamples.Said("UnknownName"));

        var sorted = KotlinLibraryErrors.Sort(errors, file);

        Assert.Equal(errors, sorted.CodeErrors);
        Assert.Null(sorted.Note);
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_temp.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static ParsedError Javac(string message, int line) => new()
    {
        LanguageId = "java", Confidence = 90, RawText = message, FirstLineSequence = 0, Message = message, ExceptionType = "compile error",
        Frames = [new ErrorFrame { Order = 0, File = "Report.java", Line = line, RawLine = "" }],
    };

    /// <summary>A Java file built without its project's Kotlin does not find a class that is written there: that is how it was built, and not a mistake in it.</summary>
    [Fact]
    public void AClassOfTheProjectsKotlinIsNotAMistakeInItsJava()
    {
        var report = Write(Path.Combine("src", "main", "java", "app", "Report.java"), "package app;\n\npublic class Report {\n    String of(int mark) { return MainKt.label(mark) + Marsk.best(); }\n}\n");
        Write(Path.Combine("src", "main", "kotlin", "app", "Main.kt"), "package app\n\nclass Marks\n\nfun label(mark: Int) = \"$mark\"\n");
        ParsedError[] errors = [Javac("cannot find symbol (symbol: variable MainKt; location: class Report)", 4), Javac("cannot find symbol (symbol: variable Marsk; location: class Report)", 4)];

        var (ofKotlin, note) = KotlinLibraryErrors.OfItsKotlin(errors, report);

        Assert.Equal([errors[0]], ofKotlin);
        Assert.StartsWith("MainKt is in the project's Kotlin, which Report.java was built without", note, StringComparison.Ordinal);
        Assert.EndsWith("So the error javac gave because of it is not shown as a mistake in the code.", note, StringComparison.Ordinal);
    }

    [Fact]
    public void AJavaProjectWithNoKotlinKeepsEveryError()
    {
        var report = Write(Path.Combine("src", "main", "java", "app", "Report.java"), "package app;\n\npublic class Report { }\n");

        Assert.Equal(([], null), KotlinLibraryErrors.OfItsKotlin([Javac("cannot find symbol (symbol: variable MainKt; location: class Report)", 4)], report));
    }
}
