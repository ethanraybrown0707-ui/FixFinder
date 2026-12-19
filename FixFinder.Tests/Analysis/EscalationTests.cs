using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;

namespace FixFinder.Tests;

/// <summary>
/// The V8 plan's escalation levels: a function's level from its suspicion - over 40 enhanced, over 60 deep, over 80 proof,
/// none at all a quick scan - the plan's emergencies forcing the proof level, verification that showed it safe lowering it,
/// and every failing input worked out in a function at the proof level before any run being run first, past the 6 a
/// check runs.
/// </summary>
public class EscalationTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static readonly IrFunction Average = new(new SourceSpan("marks.py", 1), "average", null, [], IrType.Unknown, []);

    private static FunctionSuspicion Suspected(params (string Signal, int Points)[] signals) =>
        new(Average, Math.Clamp(signals.Sum(signal => signal.Points), 0, 100), [.. signals.Select(signal => new SuspicionSignal(signal.Signal, 2, signal.Points))]);

    [Theory]
    [InlineData(0, EscalationLevel.QuickScan)]
    [InlineData(1, EscalationLevel.Standard)]
    [InlineData(40, EscalationLevel.Standard)]
    [InlineData(41, EscalationLevel.Enhanced)]
    [InlineData(60, EscalationLevel.Enhanced)]
    [InlineData(61, EscalationLevel.Deep)]
    [InlineData(80, EscalationLevel.Deep)]
    [InlineData(81, EscalationLevel.Proof)]
    [InlineData(100, EscalationLevel.Proof)]
    public void ASuspicionScoreGivesTheLevelThePlansLinesGive(int suspicion, EscalationLevel level)
    {
        Assert.Equal(level, Escalation.LevelOf(suspicion));
    }

    [Theory]
    [InlineData(Suspicion.SecuritySignal)]
    [InlineData(Suspicion.DataCorruptionSignal)]
    [InlineData("potential financial error, its names say money (`price`)")]
    [InlineData("proof of incorrectness, a run broke as worked out")]
    public void AnEmergencyForcesTheProofLevelWhateverTheScore(string emergency)
    {
        var escalated = Escalation.Escalated(Suspected((emergency, 40)));

        Assert.Equal(EscalationLevel.Proof, escalated.Level);
        Assert.Equal(emergency, escalated.ForcedBy);
        Assert.Equal($"`average` on line 1: level 4, proof - forced by {emergency}, suspicion 40", escalated.Said);
    }

    /// <summary>
    /// Two proof candidates and two divisions by what can be 0 make 90, the proof level; a run with every value worked out that
    /// went to its end takes 15 off, and 75 is deep - lowered from proof by what verification showed.
    /// </summary>
    [Fact]
    public void VerificationThatShowsAFunctionSafeLowersItsLevel()
    {
        var escalated = Escalation.Escalated(Suspected(("proof candidate", 30), ("abnormal dataflow", 15), ("proof candidate", 30),
            ("abnormal dataflow", 15), ("proof failure, a run with every value worked out went to its end", -15)));

        Assert.Equal(EscalationLevel.Deep, escalated.Level);
        Assert.Equal(EscalationLevel.Proof, escalated.LoweredFrom);
        Assert.Equal("`average` on line 1: level 3, deep - suspicion 75 - lowered by what verification showed, from level 4, proof", escalated.Said);
    }

    [Fact]
    public void OnlyFunctionsAtTheEnhancedLevelOrLoweredAreListedTheHighestFirst()
    {
        IrFunction Function(string name, int line) => new(new SourceSpan("marks.py", line), name, null, [], IrType.Unknown, []);
        FunctionSuspicion Scored(string name, int line, params (string Signal, int Points)[] signals) =>
            new(Function(name, line), Math.Clamp(signals.Sum(signal => signal.Points), 0, 100), [.. signals.Select(signal => new SuspicionSignal(signal.Signal, line, signal.Points))]);

        var listed = Escalation.Of(
        [
            Scored("plain", 1, ("dead branch", 8)),
            Scored("enhanced", 5, ("proof candidate", 30), ("abnormal dataflow", 15)),
            Scored("forced", 9, (Suspicion.SecuritySignal, 40)),
            Scored("lowered", 14, ("proof candidate", 30), ("abnormal dataflow", 15), ("verified safe behaviour, its trial right in every answer", -20)),
        ], "marks.py");

        Assert.Equal(["forced", "enhanced", "lowered"], listed.Select(escalated => escalated.Function.Name));
    }

    /// <summary>
    /// Two functions each divide by the lengths of four lists they are given: four failing inputs worked out and four divisions
    /// by what can be 0 in each, 180 before any run, the proof level. All eight are run, two past the 6 a check runs.
    /// </summary>
    private const string EightProofRuns =
        "def ratios(total, first_list, second_list, third_list, fourth_list):\n    first = total / len(first_list)\n    second = total / len(second_list)\n" +
        "    third = total / len(third_list)\n    fourth = total / len(fourth_list)\n    return first + second + third + fourth\n\n\n" +
        "def shares(amount, names, places, items, rows):\n    per_name = amount / len(names)\n    per_place = amount / len(places)\n" +
        "    per_item = amount / len(items)\n    per_row = amount / len(rows)\n    return per_name * per_place * per_item * per_row\n\n\n" +
        "print(ratios(10, [1], [2, 3], [4], [5]), shares(20, [\"a\"], [\"b\"], [\"c\"], [\"d\"]))\n";

    private async Task<(string Python, string Path)?> WrittenAsync(string fileName, string code)
    {
        if (PythonFrontend.FindInterpreter() is not { } python) return null;

        var path = Path.Combine(_temp.Path, fileName);
        await File.WriteAllTextAsync(path, code);
        return (python, path);
    }

    [Fact]
    public async Task EveryFailingInputInAFunctionAtTheProofLevelBeforeAnyRunIsFound()
    {
        if (await WrittenAsync("ratios.py", EightProofRuns) is not var (python, path)) return;

        var program = await PythonFrontend.ReadAsync([path], python);
        var findings = AbstractChecks.Run(program, new SourceText());
        var atProof = Escalation.AtProofBeforeAnyRun(program, findings);

        var runnable = findings.Where(Confirmation.Runnable).ToList();
        Assert.Equal(8, runnable.Count);
        Assert.All(runnable, finding => Assert.True(atProof(finding)));
    }

    [Fact]
    public async Task ACheckRunsEveryOneOfThemPastTheLimitAndSaysSo()
    {
        if (await WrittenAsync("ratios.py", EightProofRuns) is not var (_, path)) return;

        var errors = new StringWriter();
        await CommandLine.RunAsync([path], new StringWriter(), errors);
        var lines = errors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.Contains("note: 8 of the failing inputs worked out were in functions at the V8 plan's proof level before any run, so they were run first, " +
                        "every one of them - 2 more than the 6 a check runs.", lines);
        Assert.DoesNotContain(lines, line => line.Contains("were not.", StringComparison.Ordinal));
        // Each run is given, for the parameters its failing input leaves free, what the call on line 17 passes them, and
        // every one of the eight breaks as worked out, which forces both functions to the proof level.
        Assert.Equal(8, lines.Count(line => line.Contains(", as the call on line 17 gives them - stopped with ZeroDivisionError", StringComparison.Ordinal)));
        Assert.Contains("escalation: `ratios` on line 1: level 4, proof - forced by proof of incorrectness, a run broke as worked out, suspicion 100", lines);
        Assert.Contains("escalation: `shares` on line 9: level 4, proof - forced by proof of incorrectness, a run broke as worked out, suspicion 100", lines);
    }

    /// <summary>
    /// mean's failing input, an empty list, is run and breaks as worked out: a proof of incorrectness, which forces the proof
    /// level. ratio's needs a total as well, which the input worked out does not give: the run gives it the 4 the program's
    /// own call passes, and it breaks as worked out too.
    /// </summary>
    [Fact]
    public async Task AFailureARunShowedForcesTheProofLevel()
    {
        if (await WrittenAsync("confirm.py", "def mean(values):\n    return sum(values) / len(values)\n\n\ndef ratio(total, parts):\n    return total / len(parts)\n\n\n" +
                                             "print(mean([1, 2]), ratio(4, [1]))\n") is not var (_, path)) return;

        var errors = new StringWriter();
        await CommandLine.RunAsync([path], new StringWriter(), errors);
        var lines = errors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        Assert.Contains(lines, line => line.StartsWith("escalation: `mean` on line 1: level 4, proof - forced by proof of incorrectness, a run broke as worked out, suspicion ",
                                                       StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("escalation: `ratio` on line 5: level 4, proof - forced by proof of incorrectness, a run broke as worked out, suspicion ",
                                                       StringComparison.Ordinal));
    }
}
