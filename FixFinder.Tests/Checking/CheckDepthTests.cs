using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Tests;

/// <summary>
/// The three depths of check: quick reads the code and runs nothing; standard takes each costly step as often as a check
/// always has; deep four times as often - so seven failing inputs worked out are all run, where standard runs six - and
/// counts each function's calls in a run of a copy of a Python program. And the size of a program, counted from its files
/// and its code as read.
/// </summary>
public class CheckDepthTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Seven functions dividing by the length of the list they are given: seven failing inputs to work out.</summary>
    private static readonly string SevenDivisions =
        string.Concat(new[] { "first", "second", "third", "fourth", "fifth", "sixth", "seventh" }.Select(name => $"def {name}(values):\n    return sum(values) / len(values)\n\n\n")) +
        "print(first([1]))\n";

    private string Written(string name, string code)
    {
        var path = Path.Combine(_temp.Path, name);
        File.WriteAllText(path, code);
        return path;
    }

    [Fact]
    public void DeepTakesEachStepFourTimesAsOftenAsStandard()
    {
        Assert.Equal(new CheckLimits(FailingInputsRun: 6, FixesVerified: 3, FixesCompared: 5, FixesFollowed: 3), CheckLimits.Standard);
        Assert.Equal(new CheckLimits(FailingInputsRun: 24, FixesVerified: 12, FixesCompared: 20, FixesFollowed: 12) { CountsCalls = true }, CheckLimits.Deep);
        Assert.False(CheckLimits.Standard.CountsCalls);
        Assert.Same(CheckLimits.Standard, CheckLimits.For(CheckDepth.Standard));
        Assert.Same(CheckLimits.Standard, CheckLimits.For(CheckDepth.Quick));
        Assert.Same(CheckLimits.Deep, CheckLimits.For(CheckDepth.Deep));

        // What each depth is said to do is the limits themselves, not a claim about how long it takes.
        Assert.Contains("up to 6 failing inputs", CheckLimits.Said(CheckDepth.Standard), StringComparison.Ordinal);
        Assert.Contains("up to 24 failing inputs run, 12 fixes run in a copy, 20 compared and 12 followed", CheckLimits.Said(CheckDepth.Deep), StringComparison.Ordinal);
        Assert.Contains("A Python program is also run once more, in a copy, with each function's calls counted", CheckLimits.Said(CheckDepth.Deep), StringComparison.Ordinal);
        Assert.Contains("Nothing is built or run", CheckLimits.Said(CheckDepth.Quick), StringComparison.Ordinal);
        Assert.Equal(Confirmation.MostRuns, CheckLimits.Standard.FailingInputsRun);
    }

    /// <summary>All seven failing inputs are run with a deep check's limit; the standard one runs six.</summary>
    [Fact]
    public async Task ADeepCheckRunsEveryFailingInputUpToItsLimit()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return;

        var path = Written("divisions.py", SevenDivisions);
        var program = await PythonFrontend.ReadAsync([path], python);
        var findings = AbstractChecks.Run(program, new SourceText());
        Assert.Equal(7, findings.Count(Confirmation.Runnable));

        var standard = await Confirmation.ConfirmAsync(findings, python, CancellationToken.None);
        Assert.Equal(6, standard.Count(finding => finding.Confirmation is not null));

        var deep = await Confirmation.ConfirmAsync(findings, python, CancellationToken.None, mostRuns: CheckLimits.Deep.FailingInputsRun);
        Assert.Equal(7, deep.Count(finding => finding.Confirmation is not null));
    }

    /// <summary>From the command line: deep leaves no failing input unrun, standard says it left one, and quick runs nothing.</summary>
    [Fact]
    public async Task TheCommandLineChecksAtTheDepthAskedFor()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var path = Written("divisions.py", SevenDivisions);

        async Task<IReadOnlyList<string>> ErrorsOfAsync(string depth)
        {
            var errors = new StringWriter();
            await CommandLine.RunAsync([path, "--depth", depth], new StringWriter(), errors);
            return [.. errors.ToString().Split('\n').Select(line => line.TrimEnd('\r'))];
        }

        var leftOut = "note: 7 failing inputs were worked out, more than the 6 a check runs";
        Assert.Contains((await ErrorsOfAsync("standard")), line => line.StartsWith(leftOut, StringComparison.Ordinal));
        Assert.DoesNotContain((await ErrorsOfAsync("deep")), line => line.StartsWith("note: 7 failing inputs", StringComparison.Ordinal));

        var quick = await ErrorsOfAsync("quick");
        Assert.Contains(quick, line => line.StartsWith("not looked for: Building and running it", StringComparison.Ordinal));
        Assert.Contains("size: 1 file, 15 lines, 0 classes, 7 functions", quick);
    }

    [Fact]
    public async Task ADepthWithNoNameIsRefused()
    {
        var errors = new StringWriter();
        Assert.Equal(CommandLine.CouldNotCheck, await CommandLine.RunAsync([Written("a.py", "print(1)\n"), "--depth", "1"], new StringWriter(), errors));
        Assert.Contains("'1' is not a depth of check - use quick, standard or deep", errors.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A class with two methods and a function using a lambda: 1 class, and 3 functions - not the file's top level, and not
    /// the lambda, which the code gives no name. Blank lines are not counted.
    /// </summary>
    [Fact]
    public async Task AProgramsSizeIsCountedFromItsFilesAndItsCode()
    {
        var path = Written("marks.py", """
            class Marks:
                def __init__(self, values):
                    self.values = values

                def average(self):
                    return sum(self.values) / len(self.values)


            def best(values):
                return max(values, key=lambda value: value)


            print(Marks([1, 2]).average(), best([3, 4]))

            """);

        Assert.Equal(new ProgramSize(Files: 1, Lines: 8, Classes: null, Functions: null), ProgramSize.Of([path], null));
        Assert.Null(ProgramSize.Of([], null));

        if (PythonFrontend.FindInterpreter() is not { } python) return;
        var program = await PythonFrontend.ReadAsync([path], python);
        Assert.Equal(new ProgramSize(Files: 1, Lines: 8, Classes: 1, Functions: 3), ProgramSize.Of([path], program));
    }
}
