using FixFinder.Core;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// Reading the code alone, as FixFinder does after every save: it finds what the code shows, runs nothing and says
/// so, never passes quietly over code it could not read, and reuses what it found in functions that have not changed.
/// </summary>
public class CodeOnlyCheckTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Average = """
        def average(values):
            count = 0
            for value in values:
                count += 1
            return sum(values) / count


        print("starting")
        print(average([]))
        """;

    /// <summary>The report, and how many lines the program printed while it was made - null when Python is not installed.</summary>
    private async Task<(CheckReport Report, int LinesPrinted)?> CheckCodeAsync(string code, AnalysisCache? cache = null, string file = "average.py")
    {
        if (PythonFrontend.FindInterpreter() is null) return null;

        var path = Path.Combine(_temp.Path, file);
        await File.WriteAllTextAsync(path, code.ReplaceLineEndings("\n"));

        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);

        var checker = new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Of(path) ?? CodeLanguage.Any, Cache = cache };
        var printed = 0;
        checker.LineCaptured += _ => Interlocked.Increment(ref printed);

        var report = await checker.CheckCodeAsync(launch);
        return (report, printed);
    }

    [Fact]
    public async Task TheCodeIsReadButNothingRuns()
    {
        if (await CheckCodeAsync(Average) is not { } result) return;

        Assert.Contains(result.Report.Findings, f => f.RuleId == "analysis-division-by-zero");
        Assert.Equal(0, result.LinesPrinted);
        Assert.Null(result.Report.Run);
        Assert.StartsWith("Not compiled or run", result.Report.SyntaxSummary);
    }

    /// <summary>Code that does not read as Python would otherwise be reported as having no mistakes in it.</summary>
    [Fact]
    public async Task CodeThatCannotBeReadIsNotedRatherThanPassedOver()
    {
        if (await CheckCodeAsync("def broken(:\n    return 1\n") is not { } result) return;

        Assert.Contains(result.Report.Notes, note => note.StartsWith("Part of the code could not be read", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SavingAgainWithoutAChangeReusesWhatWasFound()
    {
        var cache = new AnalysisCache();
        if (await CheckCodeAsync(Average, cache) is not { } first) return;

        var again = (await CheckCodeAsync(Average, cache))!.Value;

        Assert.Contains("unchanged since the last check", again.Report.LogicSummary);
        Assert.Equal(
            first.Report.Findings.Select(f => (f.RuleId, f.Line, f.Explanation)),
            again.Report.Findings.Select(f => (f.RuleId, f.Line, f.Explanation)));
    }

    /// <summary>
    /// A file of more than 2 MB is read whole, as any file is: its mistake is found, and the report says the file is large,
    /// its logic checks each given a time of their own, and how many finished.
    /// </summary>
    [Fact]
    public async Task AFileOfMoreThan2MBIsReadWholeWithItsChecksTimed()
    {
        var comment = "# " + new string('-', 72) + "\n";
        if (await CheckCodeAsync(Average + "\n" + string.Concat(Enumerable.Repeat(comment, 30_000))) is not { } result) return;

        Assert.Contains(result.Report.Findings, finding => finding.RuleId == "analysis-division-by-zero" && finding.Line == 5);
        Assert.Contains(result.Report.Coverage.LookedFor, said => said.StartsWith("average.py is large (2.1 MB, 30,009 lines), so its ", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Report.Coverage.NotLookedFor, said => said.Contains("seconds ran out", StringComparison.Ordinal));
    }

    /// <summary>
    /// A file of more than 64 MB in a language that is not read in parts - data or a dump, as a rule - is not read for logic
    /// mistakes or fixes, and a report finding none in it would otherwise read as if it had been looked through: a note says so.
    /// </summary>
    [Fact]
    public async Task AFileTooLargeToReadIsNotedRatherThanPassedOver()
    {
        var result = await CheckMoreThanIsReadInOneFileAsync("average.rb", "puts 10 / 2\n");
        if (result is not { } report) return;

        Assert.Contains(report.Notes, note => note.StartsWith("average.rb is 64.0 MB, more than the 64 MB of code Axiom reads", StringComparison.Ordinal));
    }

    /// <summary>A Python file of more than 64 MB is read in parts: its mistake is found, and the report says it was read to its last line.</summary>
    [Fact]
    public async Task APythonFileOfMoreThan64MBIsReadInParts()
    {
        var result = await CheckMoreThanIsReadInOneFileAsync("average.py", Average + "\n");
        if (result is not { } report) return;

        Assert.Contains(report.Findings, finding => finding.RuleId == "analysis-division-by-zero" && finding.Line == 5);
        Assert.Contains(report.Notes, note => note.StartsWith("average.py was read in ", StringComparison.Ordinal) && note.Contains("every one of its ", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Notes, note => note.Contains("more than the 64 MB", StringComparison.Ordinal));
    }

    /// <summary>Checks code with lines of comment after it, just past the most that is read in one file.</summary>
    private async Task<CheckReport?> CheckMoreThanIsReadInOneFileAsync(string file, string code)
    {
        var comment = "# " + new string('-', 72) + "\n";
        var commentLines = (int)(SourceFile.LargestRead / comment.Length) + 1;
        return (await CheckCodeAsync(code + string.Concat(Enumerable.Repeat(comment, commentLines)), file: file))?.Report;
    }
}
