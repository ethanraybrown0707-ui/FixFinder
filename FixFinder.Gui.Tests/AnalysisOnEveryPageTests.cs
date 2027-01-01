using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using FixFinder.Core.Progress;
using Xunit;

namespace FixFinder.Gui.Tests;

/// <summary>
/// The analysis running is the one every page shows, whichever page it was started from: the Dashboard names it at once, can
/// be left and returned to while it goes on, and shows what it found when it ends.
/// </summary>
public sealed class AnalysisOnEveryPageTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("axiom-analysed-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>A program that divides by zero after running for a while, so an analysis of it lasts long enough to move about in.</summary>
    private string Program(string name, double runsFor)
    {
        var file = Path.Combine(_folder, name);
        File.WriteAllText(file, $"import time\n\ntime.sleep({runsFor.ToString(System.Globalization.CultureInfo.InvariantCulture)})\nprint(10 // 0)\n");
        return file;
    }

    /// <summary>A program of many small functions, which takes time to read and none to run.</summary>
    private string ManyFunctions(string name, int functions)
    {
        var code = new StringBuilder();
        for (var function = 0; function < functions; function++)
            code.Append($"def share{function}(total, people):\n    if people > {function % 7}:\n        return total // people\n    return total\n\n\n");
        var file = Path.Combine(_folder, name);
        File.WriteAllText(file, code.ToString());
        return file;
    }

    private static Task EndedAsync(MainWindow window) =>
        OpenWindow.UntilAsync(() => !window._activity.Now.IsRunning && window.StopButton.Visibility != Visibility.Visible, "the analysis to end");

    private static void DashboardNames(MainWindow window, string program)
    {
        Assert.Equal("Being analysed now", window.LatestCheckHeading.Text);
        Assert.Equal(program, window.LatestCheckTitle.Text);
        Assert.Equal(Visibility.Visible, window.FollowAnalysisButton.Visibility);
        Assert.Equal(Visibility.Collapsed, window.OpenLatestFindingsButton.Visibility);
    }

    [Fact]
    public Task StartedFromAnyPageTheDashboardShowsItAndCanBeReturnedTo() => OpenWindow.WithAsync(async window =>
    {
        var rail = new Rail(window);
        for (var from = 0; from < rail.Items.Length; from++)
        {
            var name = $"started_from_{from}.py";
            OpenWindow.Press(rail.Items[from]);
            window.Choose(Program(name, 1.5));
            OpenWindow.Press(window.DashboardNav);
            rail.Shows(Rail.Dashboard);
            DashboardNames(window, name);

            // Away to every other page and back, while it runs.
            for (var away = 1; away < rail.Items.Length; away++)
            {
                OpenWindow.Press(rail.Items[away]);
                rail.Shows(away);
                OpenWindow.Press(window.DashboardNav);
                rail.Shows(Rail.Dashboard);
                DashboardNames(window, name);
            }

            Assert.True(window._activity.Now.IsRunning, "the analysis was over before the pages had been gone through");
            await EndedAsync(window);
            rail.Shows(Rail.Dashboard);
            Assert.Equal("Latest analysis", window.LatestCheckHeading.Text);
            Assert.Equal(name, window.LatestCheckTitle.Text);
            Assert.Equal(Visibility.Visible, window.OpenLatestFindingsButton.Visibility);
            Assert.Equal(Visibility.Collapsed, window.FollowAnalysisButton.Visibility);
        }
    });

    [Fact]
    public Task AnAnalysisStoppedIsSaidToBeAndTheNextOneStartsAfresh() => OpenWindow.WithAsync(async window =>
    {
        // Stopped while only the code was being read: there is no report, and the Dashboard says so of this program.
        window._preferences.Depth = Core.Checking.CheckDepth.Quick;
        window.Choose(ManyFunctions("stopped.py", 1_500));
        OpenWindow.Press(window.DashboardNav);
        OpenWindow.Press(window.StopButton);
        await EndedAsync(window);
        Assert.Equal(("stopped.py", "Latest analysis"), (window.LatestCheckTitle.Text, window.LatestCheckHeading.Text));
        Assert.StartsWith("Stopped.", window.LatestCheckSaid.Text, StringComparison.Ordinal);
        window._preferences.Depth = Core.Checking.CheckDepth.Standard;

        // Stopped while the program ran: what was found by then is its report.
        window.Choose(Program("run_stopped.py", 30));
        await OpenWindow.UntilAsync(() => window._activity.Now.Found > 0 && window._activity.Now.Took.TotalSeconds > 3, "it to run");
        OpenWindow.Press(window.DashboardNav);
        OpenWindow.Press(window.StopButton);
        await EndedAsync(window);
        Assert.StartsWith("Stopped after ", window.AnalysisStageText.Text, StringComparison.Ordinal);
        Assert.Equal("run_stopped.py", window.LatestCheckTitle.Text);

        window.Choose(Program("next.py", 1));
        OpenWindow.Press(window.DashboardNav);
        DashboardNames(window, "next.py");
        Assert.Equal("0", window.AnalysisFoundText.Text);
        Assert.Contains("0 s so far", window.AnalysisStageText.Text, StringComparison.Ordinal);
        await EndedAsync(window);
        Assert.Equal("next.py", window.LatestCheckTitle.Text);
    });

    [Fact]
    public Task AFoldersProgramsAreEachShownAsTheyAreAnalysed() => OpenWindow.WithAsync(async window =>
    {
        Program("first.py", 1.5);
        Program("second.py", 1.5);
        var analysing = window.CheckFolderAsync(_folder);
        OpenWindow.Press(window.DashboardNav);
        foreach (var name in new[] { "first.py", "second.py" })
        {
            await OpenWindow.UntilAsync(() => window._activity.Now is { IsRunning: true } now && now.File.EndsWith(name, StringComparison.Ordinal), name);
            Assert.Equal("Being analysed now", window.LatestCheckHeading.Text);
            Assert.Equal(window._activity.Now.Name, window.LatestCheckTitle.Text);
        }

        await analysing;
        Assert.Equal("Latest analysis", window.LatestCheckHeading.Text);
        Assert.Contains("second", window.LatestCheckTitle.Text, StringComparison.Ordinal);
    });

    /// <summary>
    /// The speed and time left on screen, read while pages are changed, against the counts the test wrote down with a clock of its own.
    /// </summary>
    [Theory]
    [InlineData(5_000, 1_000)] // read whole
    [InlineData(15_000, 1)]    // read in parts
    public Task TheSpeedOnScreenIsTheOneMeasured(int functions, int inPartsFromMB) => OpenWindow.WithAsync(async window =>
    {
        window._preferences.LargeFiles = new() { Profile = Core.Analysis.ResourceBudgets.ResourceProfile.Custom, ReadPythonInPartsFromMB = inPartsFromMB, LinesPerPart = 3_000, PartsAtOnce = 2 };
        var file = ManyFunctions($"shares{inPartsFromMB}.py", functions);

        var clock = Stopwatch.StartNew();
        var counts = new List<(double At, CountedWork Work)>();
        var speedsSeen = 0;
        var page = 0;
        window.Choose(file);
        Assert.Equal(PaceWords.Unavailable, window.AnalysisSpeedText.Text);
        while (window._activity.Now is { IsRunning: true } now)
        {
            if (now.Work is { } work && (counts.Count == 0 || counts[^1].Work != work)) counts.Add((clock.Elapsed.TotalSeconds, work));
            if (++page % 40 == 0) OpenWindow.Press(new Rail(window).Items[page / 40 % 6]);

            var speed = window.AnalysisSpeedText.Text;
            if (speed.Any(char.IsDigit))
            {
                speedsSeen++;
                Assert.Matches(@"^[\d.,]+ \w+ a (second|minute)$", speed);
                Assert.Contains(counts, count => speed.Contains(count.Work.Many, StringComparison.Ordinal));
                Assert.Matches("^(about |under a second)", window.AnalysisTimeLeftText.Text);

                var shown = double.Parse(speed.Split(' ')[0], System.Globalization.NumberStyles.Number) / (speed.EndsWith("minute", StringComparison.Ordinal) ? 60 : 1);
                var fastest = counts.GroupBy(count => count.Work.Step).Where(step => speed.Contains(step.First().Work.Many, StringComparison.Ordinal))
                    .Max(step => step.Zip(step.Skip(1), (before, after) => (after.Work.Done - before.Work.Done) / (after.At - before.At)).DefaultIfEmpty(double.MaxValue).Max());
                Assert.InRange(shown, 0, fastest * 1.5);
            }

            await Task.Delay(20);
        }

        await EndedAsync(window);
        Assert.Equal(Visibility.Collapsed, window.AnalysisSpeedPanel.Visibility);
        Assert.Equal(Visibility.Collapsed, window.AnalysisTimeLeftPanel.Visibility);
        Assert.StartsWith("Finished in ", window.AnalysisStageText.Text, StringComparison.Ordinal);

        // Read whole, each step this file's functions are counted in is over in under a second: too soon for a speed, and none is made up.
        if (inPartsFromMB == 1) Assert.True(speedsSeen > 0, "no speed was ever shown");
    });
}
