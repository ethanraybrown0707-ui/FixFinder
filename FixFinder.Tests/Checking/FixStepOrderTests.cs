using System.Collections.Concurrent;
using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Sources;

namespace FixFinder.Tests;

/// <summary>
/// Which fixes a check compares, runs in a copy and reads again with them made, when it has more fixes than each step's
/// limit: the first in the order the report lists their findings, chosen once every finding is in - never the first whose
/// check happened to finish, as the checks run side by side and finish in any order.
/// </summary>
public class FixStepOrderTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    private static Finding Found(Severity severity, string file, int line, string rule, string fixedTo) => new()
    {
        Kind = FindingKind.Logic,
        Severity = severity,
        Confidence = Confidence.Likely,
        File = file,
        Line = line,
        Title = rule,
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = rule,
        Fix = new LocalFix
        {
            RuleId = rule, Title = "Change it", Explanation = "", File = file, StartLine = line, RemoveCount = 1, NewLines = [fixedTo],
        },
    };

    private static IEnumerable<IReadOnlyList<T>> EveryOrderOf<T>(IReadOnlyList<T> items) =>
        items.Count <= 1 ? [items]
        : items.SelectMany((first, index) => EveryOrderOf([.. items.Where((_, other) => other != index)]).Select(rest => (IReadOnlyList<T>)[first, .. rest]));

    /// <summary>
    /// Six findings in every one of the 720 orders they could come in: an error first, then the rest by file and line, two
    /// of one line by rule, and two of one rule and one line by the fix itself - the same order every time.
    /// </summary>
    [Fact]
    public void FindingsAreGivenTheirFixesStepsInOneOrderWhateverOrderTheyCameIn()
    {
        var error = Found(Severity.Error, @"C:\work\b.py", 9, "logic-python-b", "b");
        var firstOfA = Found(Severity.Warning, @"C:\work\a.py", 7, "logic-python-a", "a");
        var secondRuleOfTheLine = Found(Severity.Warning, @"C:\work\a.py", 7, "logic-python-c", "c");
        var otherFixOfTheRule = Found(Severity.Warning, @"C:\work\a.py", 7, "logic-python-c", "d");
        var laterInA = Found(Severity.Warning, @"C:\Work\A.py", 20, "logic-python-a", "a");
        var suggestion = Found(Severity.Suggestion, @"C:\work\a.py", 1, "logic-python-a", "a");
        Finding[] expected = [error, firstOfA, secondRuleOfTheLine, otherFixOfTheRule, laterInA, suggestion];

        var orders = EveryOrderOf(expected).ToList();

        Assert.Equal(720, orders.Count);
        foreach (var cameIn in orders) Assert.Equal(expected, ProgramChecker.InFixOrder(cameIn));
    }

    /// <summary>
    /// Four functions with a list as a default, each a finding with a fix, and a check allowed to compare one fix and read
    /// one again: the fix of the first function is the one, whichever finding's check is made to finish last - its finding
    /// held back, as it comes in, until the other three are in - or when none is held back.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(6)]
    [InlineData(16)]
    public async Task TheFixComparedAndReadAgainIsTheFirstInTheReportWhicheverFindingCameInLast(int heldBackLine)
    {
        if (PythonFrontend.FindInterpreter() is null) return;

        int[] functionLines = [1, 6, 11, 16];
        var path = Path.Combine(_temp.Path, "marks.py");
        await File.WriteAllTextAsync(path,
            string.Concat(new[] { "a", "b", "c", "d" }.Select(name => $"def add_{name}(mark, marks=[]):\n    marks.append(mark)\n    return marks\n\n\n")) +
            "print(add_a(1), add_b(2), add_c(3), add_d(4))\n");

        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(path)!,
            Limits = CheckLimits.Standard with { FixesCompared = 1, FixesFollowed = 1 },
        };

        // Fired as each finding comes in, on the thread that found it: holding it there holds that finding back, while
        // the others' checks go on and come in.
        using var othersIn = new ManualResetEventSlim();
        var heldBack = 0;
        bool? cameInLast = null;
        checker.FindingsChanged += findings =>
        {
            var lines = findings.Where(finding => finding.RuleId == "logic-python-mutable-default").Select(finding => finding.Line ?? 0).ToHashSet();
            if (functionLines.Where(line => line != heldBackLine).All(lines.Contains)) othersIn.Set();
            if (lines.Contains(heldBackLine) && Interlocked.Exchange(ref heldBack, 1) == 0) cameInLast = othersIn.Wait(TimeSpan.FromSeconds(60));
        };

        var report = await checker.CheckCodeAsync(launch);

        if (heldBackLine != 0) Assert.True(cameInLast, $"The finding on line {heldBackLine} was not held back until the other three came in.");
        Assert.Equal(functionLines, report.Findings.Where(finding => finding.RuleId == "logic-python-mutable-default").Select(finding => finding.Line ?? 0));
        Assert.Equal([1], report.Findings.Where(finding => finding.FixImpact is not null).Select(finding => finding.Line ?? 0));
        Assert.DoesNotContain(report.Findings, finding => finding.FixChanges is not null && finding.Line != 1);
    }

    private const string OverflowAndTextWithoutDollar =
        "using System;\n\nclass Program\n{\n    static int Ratio()\n    {\n        int zero = 0;\n        return 10 / zero;\n    }\n\n" +
        "    static long Millis()\n    {\n        int days = 365;\n        long millis = days * 24 * 60 * 60 * 1000;\n        return millis;\n    }\n\n" +
        "    static string Greet(string name)\n    {\n        return \"Hello {name}\";\n    }\n\n" +
        "    static void Main()\n    {\n        Console.WriteLine(Ratio());\n        Console.WriteLine(Millis());\n        Console.WriteLine(Greet(\"Ann\"));\n    }\n}\n";

    /// <summary>
    /// A C# program with a sum past what an int holds on line 14 - an error the analysis finds, with a fix - and text on line
    /// 20 with a {name} but no $ - a warning a logic pattern finds, with a fix - checked with one fix compared and one read
    /// again. The analysis's findings are held back, as the division by zero on line 8 comes in before the sum, until a first
    /// choice of the fixes to try is made: that choice starts the warning's fix, the only one in; the last, with every finding
    /// in, chooses the error's and stops the warning's; and only the error's is reported.
    /// </summary>
    [Fact]
    public async Task AFixAFirstChoiceStartedIsStoppedAndLeftOutWhenTheLastChoiceIsAnother()
    {
        var path = Path.Combine(_temp.Path, "Program.cs");
        await File.WriteAllTextAsync(path, OverflowAndTextWithoutDollar);

        using var http = new FixFinderHttpClient();
        var launch = TargetFactory.FromFile(path);
        Assert.True(launch.Ok, launch.Problem);
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(path)!,
            Limits = CheckLimits.Standard with { FixesCompared = 1, FixesFollowed = 1 },
        };

        using var firstChoice = new ManualResetEventSlim();
        var choices = new ConcurrentQueue<string>();
        checker.Log += said =>
        {
            if (!said.StartsWith("Fixes chosen to try", StringComparison.Ordinal)) return;
            choices.Enqueue(said);
            firstChoice.Set();
        };

        var heldBack = 0;
        bool? heldUntilChosen = null;
        checker.FindingsChanged += findings =>
        {
            if (findings.Any(finding => finding.RuleId == "analysis-division-by-zero") && Interlocked.Exchange(ref heldBack, 1) == 0)
                heldUntilChosen = firstChoice.Wait(TimeSpan.FromSeconds(60));
        };

        var report = await checker.CheckCodeAsync(launch);

        Assert.True(heldUntilChosen, "The analysis's findings were not held back until a first choice of the fixes to try was made.");
        Assert.Equal([(8, "analysis-division-by-zero", false), (14, "analysis-integer-overflow", true), (20, "logic-csharp-text-without-dollar", true)],
                     report.Findings.Select(finding => (finding.Line ?? 0, finding.RuleId, finding.Fix is not null)));
        Assert.Equal([14], report.Findings.Where(finding => finding.FixImpact is not null).Select(finding => finding.Line ?? 0));
        Assert.DoesNotContain(report.Findings, finding => finding.FixChanges is not null && finding.Line != 14);

        // The first choice is made with the warning in, and the division by zero if the analysis got that far.
        string[] said = [.. choices];
        Assert.Equal(2, said.Length);
        Assert.Matches(@"^Fixes chosen to try, with [12] findings? in so far: 1 to compare, 0 to run in a copy, 1 to read again\.$", said[0]);
        Assert.Equal("Fixes chosen to try, with 3 findings in so far: 1 to compare, 0 to run in a copy, 1 to read again; " +
                     "2 started before stopped, as no longer among the first.", said[1]);
    }
}
