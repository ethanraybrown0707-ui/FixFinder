using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Tests;

/// <summary>
/// The V8 plan's proof prioritisation: a check runs at most 6 failing inputs worked out, and with more, those in the functions
/// to look at first before any run - by criticality and the suspicion the analysis's findings show - are run, not the first 6
/// found. Seven functions divide by the length of a list they are given; only average, the last, is called - five times.
/// </summary>
public class RunOrderTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly string Code =
        string.Concat(new[] { "first", "second", "third", "fourth", "fifth", "sixth" }.Select(name => $"def {name}(values):\n    return sum(values) / len(values)\n\n\n")) +
        "def average(marks):\n    return sum(marks) / len(marks)\n\n\nprint(average([1]), average([2]), average([3]), average([4]), average([5]))\n";

    private async Task<(string Python, string Path)?> WrittenAsync()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "marks.py");
        await File.WriteAllTextAsync(path, Code);
        return (python, path);
    }

    /// <summary>
    /// average: called from 5 places, 15; connected to the top of the file, 3; reached by it, 4 - 22 of 85, 26; a failing input
    /// worked out, +30, and a division by what can be 0, +15 - 45; 45 x 26 and 35 x 45 make 2,745 of 80, 34. Each of the
    /// other six is called by nothing, 0, and as suspicious, 45: 1,575 of 80, 20.
    /// </summary>
    [Fact]
    public async Task TheFunctionsToLookAtFirstHaveTheirFailingInputsRunFirst()
    {
        if (await WrittenAsync() is not var (python, path)) return;

        var program = await PythonFrontend.ReadAsync([path], python);
        var findings = AbstractChecks.Run(program, new SourceText());
        var runnable = findings.Where(Confirmation.Runnable).ToList();
        Assert.Equal(["first", "second", "third", "fourth", "fifth", "sixth", "average"], runnable.Select(finding => finding.Function));

        var priorityOf = Priority.BeforeAnyRun(program, CallGraph.Of(program), findings);
        Assert.Equal([20, 20, 20, 20, 20, 20, 34], runnable.Select(priorityOf));

        // In the order found, average's is the seventh, and is not run; by priority it is run first.
        var foundOrder = await Confirmation.ConfirmAsync(findings, python, CancellationToken.None);
        Assert.Null(foundOrder.Single(finding => finding.Function == "average" && Confirmation.Runnable(finding)).Confirmation);
        Assert.Equal(6, foundOrder.Count(finding => finding.Confirmation is not null));

        var priorityOrder = await Confirmation.ConfirmAsync(findings, python, CancellationToken.None, priorityOf);
        Assert.NotNull(priorityOrder.Single(finding => finding.Function == "average" && Confirmation.Runnable(finding)).Confirmation);
        Assert.Null(priorityOrder.Single(finding => finding.Function == "sixth" && Confirmation.Runnable(finding)).Confirmation);
        Assert.Equal(6, priorityOrder.Count(finding => finding.Confirmation is not null));
    }

    [Fact]
    public void AmongEqualsTheFirstFoundAreRun()
    {
        var findings = Enumerable.Range(1, 8).Select(line => new AnalysisFinding("analysis-division-by-zero", new("marks.py", line), "", Severity.Error,
            Confidence.Likely, FindingKind.Runtime, "")).ToList();

        Assert.Equal([2, 4, 0, 1, 3, 5], RunsChosen.Of(findings, _ => true, finding => finding.Span.Line is 3 or 5 ? 1 : 0, 6).Select(chosen => chosen.Index));
        Assert.Equal([0, 1, 2, 3, 4, 5], RunsChosen.Of(findings, _ => true, null, 6).Select(chosen => chosen.Index));
    }

    /// <summary>A whole check says how many failing inputs were left unrun, and average's division by zero is shown by a run.</summary>
    [Fact]
    public async Task ACheckSaysHowManyWereLeftUnrun()
    {
        if (await WrittenAsync() is not var (_, path)) return;

        var errors = new StringWriter();
        await CommandLine.RunAsync([path], new StringWriter(), errors);
        var lines = errors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.Contains("note: 7 failing inputs were worked out, more than the 6 a check runs, so the 6 in the functions to look at first - by their " +
                        "criticality and how suspicious the analysis found them, before any run - were run, and the other one was not.", lines);
        Assert.Contains(lines, line => line.StartsWith("priority: `average` on line 25: ", StringComparison.Ordinal) &&
                                       line.Contains("shown by a run of what was worked out on line 26", StringComparison.Ordinal));
    }
}
