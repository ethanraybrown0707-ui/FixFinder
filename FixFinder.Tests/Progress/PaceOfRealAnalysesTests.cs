using System.Diagnostics;
using System.Text;
using FixFinder.Core;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using FixFinder.Core.Progress;
using FixFinder.Core.Sources;
using Xunit;
using Xunit.Abstractions;

namespace FixFinder.Tests.Progress;

/// <summary>
/// What a real analysis counts of its own work, and the speed given of it, held against the time each count was written down
/// by the test: a file read whole, one read in parts, and one read in parts with a single part at a time.
/// </summary>
public class PaceOfRealAnalysesTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pace-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string ManyFunctions(int functions)
    {
        var code = new StringBuilder();
        for (var function = 0; function < functions; function++)
            code.Append($"def share{function}(total, people):\n    if people > {function % 7}:\n        return total // people\n    return total\n\n\n");
        return code.ToString();
    }

    [Theory]
    [InlineData(1_500, 1_000, 2, "functions")] // read whole
    [InlineData(15_000, 1, 2, "lines")]        // read in parts
    [InlineData(15_000, 1, 1, "lines")]        // read in parts, one at a time
    public async Task TheSpeedGivenIsTheWorkFinishedOverTheTimeItTook(int functions, int inPartsFromMB, int partsAtOnce, string counted)
    {
        if (PythonFrontend.FindInterpreter() is null) return;
        var file = Path.Combine(_folder, "shares.py");
        await File.WriteAllTextAsync(file, ManyFunctions(functions));

        using var http = new FixFinderHttpClient();
        var checker = new ProgramChecker(http, new FixSourceRegistry())
        {
            Language = CodeLanguage.Of(file)!,
            LargeFiles = new LargeFileBudget { Profile = ResourceProfile.Custom, ReadPythonInPartsFromMB = inPartsFromMB, LinesPerPart = 3_000, PartsAtOnce = partsAtOnce },
        };

        var clock = Stopwatch.StartNew();
        var activity = new AnalysisActivity();
        var analysis = activity.Begin(file, "shares.py", "Reading the code");
        var written = new List<(double At, CountedWork Work, PaceNow Pace)>();
        checker.WorkCounted += work =>
        {
            lock (written)
            {
                activity.Count(analysis, work);
                written.Add((clock.Elapsed.TotalSeconds, work, activity.Now.Work?.Step == work.Step ? activity.Now.Pace : PaceNow.NotCounted));
            }
        };
        await checker.CheckCodeAsync(TargetFactory.FromFile(file));
        activity.End(analysis, ActivityState.Finished, "Finished.");

        Assert.Contains(written, count => count.Work.Many == counted);
        foreach (var step in written.GroupBy(count => count.Work.Step))
        {
            var counts = step.ToList();
            output.WriteLine($"{step.Key}: {counts.Count} counts to {counts[^1].Work.Done} of {counts[^1].Work.Total} in {counts[^1].At - counts[0].At:0.00} s, " +
                             $"{counts.Count(count => count.Pace.State == PaceState.Measured)} with a speed");
            Assert.True(counts[^1].Work.IsFinished, $"{step.Key} never said it was done");
            Assert.Single(counts.Select(count => count.Work.Total).Distinct());
            for (var at = 1; at < counts.Count; at++) Assert.True(counts[at].Work.Done >= counts[at - 1].Work.Done, $"{step.Key} went back");

            // Each speed given lies between the slowest and the fastest stretch the test wrote down in the time it was measured over.
            foreach (var (now, work, pace) in counts.Where(count => count.Pace.State == PaceState.Measured))
            {
                var lately = counts.Where(count => count.At <= now && count.At >= now - 60).ToList();
                var average = (work.Done - lately[0].Work.Done) / (now - lately[0].At);
                Assert.InRange(pace.ASecond!.Value, average / 4, average * 4);
                Assert.Equal((work.Total - work.Done) / pace.ASecond.Value, pace.Left!.Value.TotalSeconds, 0.5);
            }
        }

        Assert.Equal((null, PaceNow.NotCounted), (activity.Now.Work, activity.Now.Pace));
    }
}
