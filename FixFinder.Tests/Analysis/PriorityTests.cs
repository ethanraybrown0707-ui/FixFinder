using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Reporting;

namespace FixFinder.Tests;

/// <summary>
/// Which functions to look at first - the V8 plan's priority: 0.45 of a function's criticality, 0.35 of its suspicion, 0.10
/// of its file's historical risk and 0.10 of its verification impact, out of the weights of those measured, each score
/// worked out by hand. The verification impact is the plan's for the worst failure a run showed in it: 100 for a security
/// issue, data corruption or a financial error, 85 for state corruption, 70 for a value that was not there being used, and
/// the plan's lowest, 70, for a failure of a kind it gives none for.
/// </summary>
public class PriorityTests : IDisposable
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

    private static Finding Found(string path, int line, string rule) => new()
    {
        Kind = FindingKind.Runtime,
        Severity = Severity.Error,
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

    /// <summary>A finding whose failure a run of the input worked out for it showed.</summary>
    private static Finding Confirmed(string path, int line, string rule) =>
        Found(path, line, rule) with { Witness = "`values` is empty", Confirmation = "Running it stopped on the line worked out." };

    private static IrFunction FunctionNamed(IrProgram program, string name) => program.AllFunctions.Single(function => function.Name == name);

    [Fact]
    public async Task AFailureARunShowedWeighsWhatThePlanGivesItsKind()
    {
        if (await ReadAsync() is not var (program, path)) return;

        VerificationImpact ImpactOf(string function, Finding finding) => Priority.VerificationImpactOf(program, FunctionNamed(program, function), [finding]);

        Assert.Equal(new VerificationImpact(70, "a value that was not there being used", "shown by a run of what was worked out", 4),
            ImpactOf("average", Confirmed(path, 4, "analysis-null-used")));
        Assert.Equal(new VerificationImpact(100, "a security issue", "shown by a run of what was worked out", 4),
            ImpactOf("average", Confirmed(path, 4, "analysis-command-injection")));
        Assert.Equal(new VerificationImpact(100, "data corruption", "shown by a run of what was worked out", 4),
            ImpactOf("average", Confirmed(path, 4, "analysis-data-race")));
        Assert.Equal(new VerificationImpact(85, "state corruption", "shown by a run of what was worked out", 4),
            ImpactOf("average", Confirmed(path, 4, "analysis-overwritten-before-read")));

        // A failure in a function whose names say money is a financial error, whatever its kind.
        Assert.Equal(new VerificationImpact(100, "a financial error, as its names say money (`pay_salary`)", "shown by a run of what was worked out", 29),
            ImpactOf("pay_salary", Confirmed(path, 29, "analysis-null-used")));

        // Dividing by zero and a trial's wrong answer are kinds the plan gives no impact for: they are counted at its lowest, 70.
        const string noImpactGiven = "a failure of a kind the plan gives no impact for, counted at the lowest it gives";
        Assert.Equal(new VerificationImpact(70, noImpactGiven, "shown by a run of what was worked out", 4),
            ImpactOf("average", Confirmed(path, 4, "analysis-division-by-zero")));
        Assert.Equal(new VerificationImpact(70, noImpactGiven, "shown by a trial's wrong answer", 33),
            ImpactOf("ascending", Found(path, 33, "algorithm-sort-wrong") with { Kind = FindingKind.Logic }));
    }

    [Fact]
    public async Task OnlyAFailureARunShowedCountsAndTheWorstIsTaken()
    {
        if (await ReadAsync() is not var (program, path)) return;

        var average = FunctionNamed(program, "average");
        var workedOutOnly = Found(path, 4, "analysis-division-by-zero") with { Witness = "`values` is empty" };
        Assert.Equal(VerificationImpact.NoneShown, Priority.VerificationImpactOf(program, average, [workedOutOnly]));
        Assert.Equal(", as no run showed a failure in it", VerificationImpact.NoneShown.Why);

        var worst = Priority.VerificationImpactOf(program, average, [Confirmed(path, 4, "analysis-division-by-zero"), Confirmed(path, 3, "analysis-command-injection")]);
        Assert.Equal(100, worst.Score);
        Assert.Equal(" for a security issue, shown by a run of what was worked out on line 3", worst.Why);
    }

    /// <summary>
    /// 45 x 31, 35 x 75, 10 x 48 and 10 x 70 make 5,200 of 100, 52; without the historical risk and the verification impact,
    /// 4,020 of 80, 50.25, 50; with no failure shown, 4,020 of 90, 44.7, 45; and 45 x 19 alone of 90 is 9.5, 10.
    /// </summary>
    [Fact]
    public async Task EachPartIsWeighedOutOfTheWeightsOfThoseMeasured()
    {
        if (await ReadAsync() is not var (program, _)) return;

        var average = FunctionNamed(program, "average");
        var nullUsed = new VerificationImpact(70, "a value that was not there being used", "shown by a run of what was worked out", 4);

        var whole = Priority.Weighed(average, 31, 75, 48, nullUsed);
        Assert.Equal(52, whole.Score);
        Assert.Equal("`average` on line 1: priority 52 of 100 - criticality 31 (weighed 45), suspicion 75 (weighed 35), historical risk 48 (weighed 10), " +
                     "verification impact 70 (weighed 10) for a value that was not there being used, shown by a run of what was worked out on line 4", whole.Said);

        Assert.Equal(50, Priority.Weighed(average, 31, 75, null, null).Score);
        Assert.Equal("`average` on line 1: priority 50 of 100 - criticality 31 (weighed 45), suspicion 75 (weighed 35)", Priority.Weighed(average, 31, 75, null, null).Said);
        Assert.Equal(45, Priority.Weighed(average, 31, 75, null, VerificationImpact.NoneShown).Score);
        Assert.Equal(10, Priority.Weighed(average, 19, 0, null, VerificationImpact.NoneShown).Score);
    }

    [Fact]
    public async Task TheVerificationImpactIsMeasuredWhenSomethingRanThatCouldShowAFailure()
    {
        if (await ReadAsync() is not var (_, path)) return;

        var workedOutOnly = Found(path, 4, "analysis-division-by-zero") with { Witness = "`values` is empty" };
        Assert.False(Priority.VerificationMeasured([workedOutOnly], [], programRan: false));
        Assert.True(Priority.VerificationMeasured([], [], programRan: true));
        Assert.True(Priority.VerificationMeasured([workedOutOnly with { Contested = "Running it went to its end." }], [], programRan: false));
        Assert.True(Priority.VerificationMeasured([], [new AlgorithmSeen(path, 33, "ascending", "a sort", "", "") { Tried = "Called with 10 lists, it gave each back in order." }],
            programRan: false));
    }

    [Fact]
    public void WhatThePrioritiesAreOutOfSaysWhatWasNotMeasured()
    {
        const string weighed = "Each priority is the function's criticality, suspicion, historical risk and verification impact, each out of 100, weighed 45, 35, 10 " +
                               "and 10 as the V8 plan gives them, out of the ";
        Assert.Equal($"{weighed}100 of those weights that could be measured, as a score out of 100.", Priority.OutOfSaid(historicalRiskMeasured: true, verificationMeasured: true));
        Assert.Equal($"{weighed}80 of those weights that could be measured, as a score out of 100 - its historical risk was not measured, as the program has " +
                     "neither git history nor an earlier check, and its verification impact was not measured, as no run in this check gave an answer - neither " +
                     "the program's own, one of a failing input worked out, nor a trial.", Priority.OutOfSaid(historicalRiskMeasured: false, verificationMeasured: false));
    }

    /// <summary>
    /// No function of marks.py calls another, so each one's criticality is its complexity and its names, out of 85. average,
    /// its division by zero shown by a run: criticality 0, suspicion 100 - proof +100 and abnormal dataflow +15, kept to 100
    /// - and verification impact 70, 4,200 of 90, 47. grade: complexity 5, 4 of 85, 5; deep nesting, 10; 575 of 90, 6.
    /// label: complexity 5 too, 5; 225 of 90, 3. pay_salary: money, 2 of 85, 2; 90 of 90, 1. ascending scores nothing.
    /// </summary>
    [Fact]
    public async Task TheFunctionsToLookAtFirstComeFirst()
    {
        if (await ReadAsync() is not var (program, path)) return;

        var prioritised = Priority.Of(program, CallGraph.Of(program), path, [Confirmed(path, 4, "analysis-division-by-zero")], [], _ => null, programRan: false);

        Assert.Equal(["average", "grade", "label", "pay_salary"], prioritised.Select(each => each.Function.Name));
        Assert.Equal([47, 6, 3, 1], prioritised.Select(each => each.Score));
        Assert.Equal((0, 100, 70), (prioritised[0].Criticality, prioritised[0].Suspicion, prioritised[0].Verification!.Score));
        Assert.Equal((5, 10, 0), (prioritised[1].Criticality, prioritised[1].Suspicion, prioritised[1].Verification!.Score));
    }

    /// <summary>
    /// A whole check: mark_of picks a field out of what find_student gave back, None, and the program's own run stops there.
    /// mark_of: called from 1 place, 3; connected to 2 functions, 6; reached by the top of the file, 4 - 13 of 85, 15; proof
    /// +100 and a root cause +25, kept to 100; a value that was not there being used, 70 - 4,875 of 90, 54. find_student:
    /// 3, 3, 8 and complexity 3, 2 - 16 of 85, 19; nothing suspicious and no failure in it - 855 of 90, 9.5, 10.
    /// </summary>
    [Fact]
    public async Task TheCommandLineSaysWhichFunctionsToLookAtFirst()
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        var file = Path.Combine(_temp.Path, "grades.py");
        await File.WriteAllTextAsync(file, "def find_student(students, name):\n    for student in students:\n        if student[\"name\"] == name:\n" +
                                           "            return student\n    return None\n\n\ndef mark_of(students, name):\n    return find_student(students, name)[\"mark\"]\n\n\n" +
                                           "print(mark_of([{\"name\": \"ada\", \"mark\": 70}], \"alan\"))\n");
        var errors = new StringWriter();

        await CommandLine.RunAsync([file], new StringWriter(), errors);

        Assert.Equal([
            "priority: `mark_of` on line 8: priority 54 of 100 - criticality 15 (weighed 45), suspicion 100 (weighed 35), verification impact 70 (weighed 10) " +
            "for a value that was not there being used, shown by the program's own run on line 9",
            "priority: `find_student` on line 1: priority 10 of 100 - criticality 19 (weighed 45), suspicion 0 (weighed 35), verification impact 0 (weighed 10), " +
            "as no run showed a failure in it",
            $"priority: {Priority.OutOfSaid(historicalRiskMeasured: false, verificationMeasured: true)}",
        ], errors.ToString().Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.StartsWith("priority: ", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheSavedPageListsThemWithWhatTheyAreOutOf()
    {
        var page = new ReportPage
        {
            Program = "grades.py", Language = "Python", CheckedAt = DateTimeOffset.Now, SyntaxSummary = "No syntax errors", LogicSummary = "No logic mistakes found in the code",
            Findings = [], Priority = ["`mark_of` on line 8: priority 54 of 100 - criticality 15 (weighed 45)"],
            PriorityOutOf = Priority.OutOfSaid(historicalRiskMeasured: false, verificationMeasured: true),
        }.ToHtml();

        Assert.Contains("<h2>Which functions to look at first</h2>", page, StringComparison.Ordinal);
        Assert.Contains("<li><code>mark_of</code> on line 8: priority 54 of 100 - criticality 15 (weighed 45)</li>", page, StringComparison.Ordinal);
        Assert.Contains("out of the 90 of those weights that could be measured", page, StringComparison.Ordinal);
    }
}
