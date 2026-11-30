using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Tests;

/// <summary>
/// How suspicious each function looks - the V8 plan's suspicion engine: the plan's signals, each from what Axiom found, with
/// the plan's points, added up and kept from 0 to 100. A failing input worked out is a proof candidate, +30; a run that broke
/// as worked out, a trial's wrong answer or the program's own run stopping is proof of incorrectness, +100; a run with every
/// value worked out that went to its end is a proof failure, -15; a trial right in every answer is verified safe behaviour,
/// -20; code nested more than 3 deep is deep nesting, +10; a problem in a function named for money a potential financial
/// error, +40.
/// </summary>
public class SuspicionTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Code = """
        def average(values):
            total = sum(values)
            count = len(values)
            return total / count


        def grade(score):
            if score > 0:
                if score > 10:
                    if score > 20:
                        if score > 30:
                            return "high"
            return "low"


        def label(score):
            if score > 90:
                return "A"
            elif score > 80:
                return "B"
            elif score > 70:
                return "C"
            elif score > 60:
                return "D"
            return "F"


        def pay_salary(hours, rate):
            return hours * rate


        def ascending(items):
            return sorted(items)
        """;

    private async Task<(IrProgram Program, string Path)?> ReadAsync()
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, "marks.py");
        await File.WriteAllTextAsync(path, Code.ReplaceLineEndings("\n"));
        return (await PythonFrontend.ReadAsync([path], python), path);
    }

    private static Finding Found(string path, int line, string rule, Severity severity = Severity.Error) => new()
    {
        Kind = FindingKind.Runtime,
        Severity = severity,
        Confidence = Confidence.Likely,
        File = path,
        Line = line,
        Title = "Title",
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = rule,
    };

    [Fact]
    public async Task EachSignalAFindingShowsIsAddedWithThePlansPoints()
    {
        if (await ReadAsync() is not var (program, path)) return;

        var division = Found(path, 4, "analysis-division-by-zero") with { Witness = "`values` is empty" };
        var average = Assert.Single(Suspicion.Of(program, path, [division], []), each => each.Function.Name == "average");

        Assert.Equal(45, average.Score);
        Assert.Equal("`average` on line 1: 45 of 100 - proof candidate on line 4 (+30), abnormal dataflow on line 4 (+15)", average.Said);
    }

    [Fact]
    public async Task AFailureARunShowedIsProofOfIncorrectnessAndARunThatWentToItsEndAProofFailure()
    {
        if (await ReadAsync() is not var (program, path)) return;

        var confirmed = Found(path, 4, "analysis-division-by-zero") with
        {
            Witness = "`values` is empty",
            Confirmation = "Running `average(values=[])` stopped with ZeroDivisionError: division by zero on line 4.",
        };
        var proved = Suspicion.Of(program, path, [confirmed], []).Single(each => each.Function.Name == "average");
        Assert.Equal(100, proved.Score);
        Assert.Contains(new SuspicionSignal("proof of incorrectness, a run broke as worked out", 4, 100), proved.Signals);

        var contested = Found(path, 4, "analysis-division-by-zero") with
        {
            Witness = "`values` is empty",
            Contested = "Running `average(values=[0])`, with every value it was worked out to fail with, went to its end without stopping.",
        };
        var measured = Suspicion.Measured(program, [contested], []).Single(each => each.Function.Name == "average");
        Assert.Equal(0, measured.Score);
        Assert.Equal(["proof failure, a run with every value worked out went to its end on line 4 (-15)", "abnormal dataflow on line 4 (+15)"],
            measured.Signals.Select(signal => signal.Said));
        Assert.DoesNotContain(Suspicion.Of(program, path, [contested], []), each => each.Function.Name == "average");
    }

    [Fact]
    public async Task CodeNestedMoreThanThreeDeepIsDeepNestingAndAnElseIfChainIsNot()
    {
        if (await ReadAsync() is not var (program, path)) return;

        var measured = Suspicion.Measured(program, [], []);
        Assert.Equal("`grade` on line 7: 10 of 100 - deep nesting, 4 levels (+10)", measured.Single(each => each.Function.Name == "grade").Said);
        Assert.Equal(0, measured.Single(each => each.Function.Name == "label").Score);
        Assert.Equal(1, Suspicion.DeepestNesting(program.AllFunctions.Single(function => function.Name == "label").Body));
    }

    [Fact]
    public async Task AProblemInAFunctionNamedForMoneyIsAPotentialFinancialError()
    {
        if (await ReadAsync() is not var (program, path)) return;

        var rounding = Found(path, 29, "logic-python-float-equality", Severity.Warning);
        var pay = Suspicion.Of(program, path, [rounding], []).Single(each => each.Function.Name == "pay_salary");
        Assert.Equal("`pay_salary` on line 28: 40 of 100 - potential financial error, its names say money (`pay_salary`) on line 29 (+40)", pay.Said);
    }

    [Fact]
    public async Task AnAlgorithmItsTrialFoundRightIsVerifiedSafeAndOneFoundWrongProvedWrong()
    {
        if (await ReadAsync() is not var (program, path)) return;

        var sort = new AlgorithmSeen(path, 33, "ascending", "a sort", "", "") { Tried = "Called with 10 lists of Axiom's own, it gave each back in order." };
        var copied = Found(path, 33, "logic-python-copied-line", Severity.Warning);
        var safe = Suspicion.Measured(program, [copied], [sort]).Single(each => each.Function.Name == "ascending");
        Assert.Equal(0, safe.Score);
        Assert.Contains(new SuspicionSignal("verified safe behaviour, its trial right in every answer", null, -20), safe.Signals);

        var wrong = Found(path, 33, "algorithm-sort-wrong") with { Kind = FindingKind.Logic };
        var proved = Suspicion.Of(program, path, [wrong], [sort]).Single(each => each.Function.Name == "ascending");
        Assert.Equal(100, proved.Score);
        Assert.DoesNotContain(proved.Signals, signal => signal.Points < 0);
    }

    [Fact]
    public async Task ACompilersRefusalIsNotSuspicion()
    {
        if (await ReadAsync() is not var (program, path)) return;

        Assert.DoesNotContain(Suspicion.Of(program, path, [Found(path, 4, "python-expected-colon") with { Kind = FindingKind.Syntax }], []),
            each => each.Function.Name == "average");
    }

    /// <summary>A program whose own run stops on a line: its function is proved wrong there, through the whole check.</summary>
    [Fact]
    public async Task TheCommandLineSaysWhichFunctionsLookSuspicious()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "share.py");
        await File.WriteAllTextAsync(file, "def share(prize, winners):\n    return prize / winners\n\n\nprint(share(120, 0))\n");
        var errors = new StringWriter();

        await CommandLine.RunAsync([file], new StringWriter(), errors);

        var suspicion = Assert.Single(errors.ToString().Split('\n').Select(line => line.TrimEnd('\r')), line => line.StartsWith("suspicion: ", StringComparison.Ordinal));
        Assert.StartsWith("suspicion: `share` on line 1: 100 of 100 - ", suspicion, StringComparison.Ordinal);
        Assert.Contains("proof of incorrectness, the program's run stopped here on line 2 (+100)", suspicion, StringComparison.Ordinal);
    }
}
