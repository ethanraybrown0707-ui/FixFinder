using FixFinder.Core.Analysis.Checks;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// One text asked whether it is two at once, which it never is, or whether it is not one or not the other, which it always is - and
/// tests that look alike but can go either way.
/// </summary>
public class TwoTextsAtOnceTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<IReadOnlyList<AnalysisFinding>?> FindAsync(string fileName, string code)
    {
        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code);
        if (await AnyReader.ReadAsync(path) is not { } program) return null;
        Assert.Empty(program.Problems);

        var findings = AbstractChecks.Run(program, new SourceText()).Where(finding => finding.CheckId is "analysis-never-true" or "analysis-always-true").OrderBy(finding => finding.Span.Line).ToList();
        foreach (var finding in findings) output.WriteLine($"line {finding.Span.Line}: {finding.CheckId}: {finding.Message}");
        return findings;
    }

    [Theory]
    [InlineData("both.py", "def weekend(day):\n    return day == \"Saturday\" and day == \"Sunday\"\n\n\ndef weekday(day):\n    return day != \"Saturday\" or day != \"Sunday\"\n", 2, 6, "or", "and")]
    [InlineData("Both.java", "class Both {\n    static boolean weekend(String day) { return day.equals(\"Saturday\") && day.equals(\"Sunday\"); }\n    static boolean weekday(String day) { return !day.equals(\"Saturday\") || !day.equals(\"Sunday\"); }\n}\n", 2, 3, "||", "&&")]
    [InlineData("both.js", "function weekend(day) { return day === \"Saturday\" && day === \"Sunday\"; }\nfunction weekday(day) { return day !== \"Saturday\" || day !== \"Sunday\"; }\n", 1, 2, "||", "&&")]
    [InlineData("Both.cs", "class Both {\n    static bool Weekend(string day) { return day == \"Saturday\" && day == \"Sunday\"; }\n    static bool Weekday(string day) { return day != \"Saturday\" || day != \"Sunday\"; }\n}\n", 2, 3, "||", "&&")]
    [InlineData("both.go", "package main\n\nfunc weekend(day string) bool { return day == \"Saturday\" && day == \"Sunday\" }\nfunc weekday(day string) bool { return day != \"Saturday\" || day != \"Sunday\" }\n", 3, 4, "||", "&&")]
    [InlineData("both.c", "#include <string.h>\nint weekend(const char *day) { return strcmp(day, \"Saturday\") == 0 && strcmp(day, \"Sunday\") == 0; }\nint weekday(const char *day) { return strcmp(day, \"Saturday\") != 0 || strcmp(day, \"Sunday\") != 0; }\n", 2, 3, "||", "&&")]
    [InlineData("both.cpp", "#include <string>\nbool weekend(std::string day) { return day == \"Saturday\" && day == \"Sunday\"; }\nbool weekday(std::string day) { return day != \"Saturday\" || day != \"Sunday\"; }\n", 2, 3, "||", "&&")]
    [InlineData("both.rs", "fn weekend(day: &str) -> bool { day == \"Saturday\" && day == \"Sunday\" }\nfn weekday(day: &str) -> bool { day != \"Saturday\" || day != \"Sunday\" }\n", 1, 2, "||", "&&")]
    [InlineData("both.kt", "fun weekend(day: String): Boolean = day == \"Saturday\" && day == \"Sunday\"\nfun weekday(day: String): Boolean = day != \"Saturday\" || day != \"Sunday\"\n", 1, 2, "||", "&&")]
    [InlineData("both.php", "<?php\nfunction weekend(string $day): bool { return $day == \"Saturday\" && $day == \"Sunday\"; }\nfunction weekday($day) { return $day !== \"Saturday\" || $day !== \"Sunday\"; }\n", 2, 3, "||", "&&")]
    public async Task NoTextIsTwoAtOnceAndEveryTextIsNotOneOfTwo(string fileName, string code, int never, int always, string either, string both)
    {
        if (await FindAsync(fileName, code) is not { } findings) return;

        Assert.Equal([("analysis-never-true", never), ("analysis-always-true", always)], findings.Select(finding => (finding.CheckId, finding.Span.Line)));
        Assert.EndsWith($"To ask whether it is one of the two, join them with {either}", findings[0].Message, StringComparison.Ordinal);
        Assert.EndsWith($"To ask that it is neither of the two, join them with {both}", findings[1].Message, StringComparison.Ordinal);
    }

    [Theory]
    // Joined the way that was meant, and about two different things.
    [InlineData("either.py", "def weekend(day):\n    return day == \"Saturday\" or day == \"Sunday\"\n\n\ndef weekday(day):\n    return day != \"Saturday\" and day != \"Sunday\"\n\n\ndef both(first, second):\n    return first == \"Saturday\" and second == \"Sunday\"\n")]
    // The same text twice, which can be.
    [InlineData("twice.js", "function same(day) { return day === \"Sunday\" && day === \"Sunday\"; }\n")]
    // What is asked about is read anew each time.
    [InlineData("read.py", "def both(lines):\n    return next(lines) == \"begin\" and next(lines) == \"end\"\n")]
    // JavaScript turns both of these into the number 1, and PHP turns true into whatever it is compared with.
    [InlineData("loose.js", "function one(value) { return value == \"1\" && value == \"1.0\"; }\n")]
    [InlineData("loose.php", "<?php\nfunction weekday($day) { return $day != \"Saturday\" || $day != \"Sunday\"; }\nfunction weekend($day) { return $day == \"Saturday\" && $day == \"Sunday\"; }\n")]
    // Two texts alike but for their capitals, where capitals do not count.
    [InlineData("Case.java", "class Case {\n    static boolean yes(String said) { return said.equalsIgnoreCase(\"yes\") && said.equalsIgnoreCase(\"YES\"); }\n}\n")]
    // Two addresses in C, which say nothing of what is written there.
    [InlineData("address.c", "int same(const char *day) { return day == \"Saturday\" && day == \"Sunday\"; }\n")]
    public async Task WhatCanGoEitherWayIsLeftAlone(string fileName, string code)
    {
        if (await FindAsync(fileName, code) is not { } findings) return;

        Assert.Empty(findings);
    }
}
