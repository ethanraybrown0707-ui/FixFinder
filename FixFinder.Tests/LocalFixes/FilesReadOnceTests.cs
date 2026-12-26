using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Teaching;

namespace FixFinder.Tests.LocalFixes;

/// <summary>
/// A report that explains many findings reads each file once for them all: one piece of work sees one reading of a file,
/// and the next, with a reader of its own, reads it afresh. The explanations are the same either way.
/// </summary>
public class FilesReadOnceTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private string Program(string name, params string[] lines)
    {
        var path = Path.Combine(_temp.Path, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    private static Finding Found(string file, int? line, string title) => new()
    {
        Kind = FindingKind.Logic,
        Severity = Severity.Warning,
        Confidence = Confidence.Likely,
        File = file,
        Line = line,
        Title = title,
        Explanation = "What is wrong.",
        WhyItMatters = "Why it matters.",
        SuggestedFix = "How to fix it.",
        CorrectedExample = "",
        RuleId = "rule",
    };

    [Fact]
    public void AFileIsReadOnceForOnePieceOfWorkAndAfreshForTheNext()
    {
        var marks = Program("Marks.java", "class Marks {", "    int total = 0;", "}");
        var report = new FilesReadOnce();

        var first = report.Read(marks);
        File.WriteAllLines(marks, ["class Marks {", "    int total = 1;", "    int count = 2;", "}"]);
        var again = report.Read(marks);
        var nextReport = new FilesReadOnce().Read(marks);

        Assert.NotNull(first);
        Assert.Same(first, again);
        Assert.Equal("    int total = 0;", first.Line(2));
        Assert.NotNull(nextReport);
        Assert.Equal("    int total = 1;", nextReport.Line(2));
        Assert.Equal(4, nextReport.Count);
    }

    [Fact]
    public void AFileThatCannotBeReadIsNullEachTime()
    {
        var report = new FilesReadOnce();

        Assert.Null(report.Read(Path.Combine(_temp.Path, "NotThere.java")));
        Assert.Null(report.Read(Path.Combine(_temp.Path, "NotThere.java")));
        Assert.Null(report.Read(""));
        Assert.Null(report.Read(null));
    }

    [Fact]
    public void TheStepsAreTheSameWithOneReadingForAllTheFindings()
    {
        var marks = Program("Marks.java", "class Marks {", "    int total = 0;", "    int average = total / count;", "}");
        var other = Program("Other.java", "class Other {", "    String name = `quoted`;", "}");
        var findings = new[]
        {
            Found(marks, 3, "Division"), Found(marks, 2, "Total"), Found(other, 2, "Backticks"), Found(marks, 9, "Past the end"),
            Found(marks, null, "Whole file"), Found(Path.Combine(_temp.Path, "NotThere.java"), 1, "Not there"),
        };
        var report = new FilesReadOnce();

        foreach (var finding in findings)
            Assert.Equal(StepByStep.For(finding), StepByStep.For(finding, report));

        Assert.Contains(StepByStep.For(findings[0], report), step => step.Contains("it reads `int average = total / count;`", StringComparison.Ordinal));
    }
}
