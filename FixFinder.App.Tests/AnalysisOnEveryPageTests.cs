using System.Diagnostics;
using System.Globalization;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Checking;
using FixFinder.Core.Progress;
using FixFinder.Presentation;

namespace FixFinder.App.Tests;

/// <summary>
/// The analysis running is the one every page shows, whichever page it was started from: the Dashboard names it at once, can be left and
/// returned to while it goes on, and shows what it found when it ends.
/// </summary>
public sealed class AnalysisOnEveryPageTests : Programs
{
    private static readonly string[] Destinations = ["Dashboard", "Analyse", "Findings", "Fix Studio", "History", "Settings"];

    private static void DashboardFollows(MainWindow window, string program)
    {
        Assert.Equal("Dashboard", window.Reads("PageTitle"));
        Assert.Equal(program, window.Reads("DashboardCheckTitle"));
        Assert.Equal("Being analysed now", window.Shell.Dashboard.CheckHeading);
        Assert.StartsWith("Analysing " + program, window.Shell.Progress.Status, StringComparison.Ordinal);
    }

    [Fact]
    public Task StartedFromAnyPageTheDashboardShowsItAndCanBeReturnedTo() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        foreach (var from in Destinations)
        {
            var name = $"from_{from.Replace(' ', '_').ToLowerInvariant()}.py";
            await window.ClickAsync(from);
            window.Take(DividesAfter(name, 2.5));
            await window.ClickAsync("Dashboard");
            DashboardFollows(window, name);

            // Away to every other page and back, while it runs.
            foreach (var away in Destinations.Skip(1))
            {
                await window.ClickAsync(away);
                Assert.Equal(away, window.Reads("PageTitle"));
                await window.ClickAsync("Dashboard");
                DashboardFollows(window, name);
            }

            Assert.True(window.Shell.Session.IsBusy, "the analysis was over before the pages had been gone through");
            await window.EndedAsync();
            await OpenWindow.Drawn();
            Assert.Equal("Dashboard", window.Reads("PageTitle"));
            Assert.Equal("Latest analysis", window.Shell.Dashboard.CheckHeading);
            Assert.Equal(name, window.Reads("DashboardCheckTitle"));
            Assert.Contains("1 error", window.Reads("DashboardCheckSaid"), StringComparison.Ordinal);

            await window.ClickAsync("DashboardCheckLink");
            Assert.Equal("Findings", window.Reads("PageTitle"));
            Assert.Equal(name, window.Shell.Findings.Program?.Name);
        }
    });

    [Fact]
    public Task AnAnalysisWatchedInAnalyseEndsAtItsFindingsAndOneNotWatchedMovesNothing() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        window.Take(DividesAfter("watched.py", 0.5));
        Assert.Equal("Analyse", window.Reads("PageTitle"));
        await window.EndedAsync();
        await OpenWindow.Drawn();
        Assert.Equal("Findings", window.Reads("PageTitle"));
        Assert.Equal("watched.py", window.Shell.Findings.Program?.Name);

        window.Take(DividesAfter("left.py", 0.5));
        await window.ClickAsync("Settings");
        await window.EndedAsync();
        await OpenWindow.Drawn();
        Assert.Equal("Settings", window.Reads("PageTitle"));
    });

    [Fact]
    public Task AnAnalysisStoppedIsSaidToBeAndTheNextOneStartsAfresh() => OpenWindow.WithAsync(async window =>
    {
        // Stopped before anything was found there is no report, and the Dashboard says so of this program; after that, what was found is its report.
        window.Shell.Session.Preferences.Depth = CheckDepth.Quick;
        window.Take(ManyFunctions("stopped.py", 8_000));
        await window.ClickAsync("Stop");
        await window.EndedAsync();
        await window.ClickAsync("Dashboard");
        Assert.Equal("stopped.py", window.Reads("DashboardCheckTitle"));
        Assert.Equal("Latest analysis", window.Shell.Dashboard.CheckHeading);
        Assert.StartsWith("Stopped", window.Shell.Session.Activity.Now.Stage, StringComparison.Ordinal);
        if (window.Shell.Session.OpenReport is null) Assert.StartsWith("Stopped.", window.Reads("DashboardCheckSaid"), StringComparison.Ordinal);

        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        window.Take(DividesAfter("next.py", 1));
        await window.ClickAsync("Dashboard");
        DashboardFollows(window, "next.py");
        Assert.InRange(window.Shell.Session.Activity.Now.Found, 0, 1);
        await window.EndedAsync();
        await OpenWindow.Drawn();
        Assert.Equal("next.py", window.Reads("DashboardCheckTitle"));
    });

    [Fact]
    public Task AFoldersProgramsAreEachShownAsTheyAreAnalysed() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        DividesAfter("first.py", 1.5);
        DividesAfter("second.py", 1.5);
        window.Take(Folder);
        await window.ClickAsync("Dashboard");
        foreach (var name in new[] { "first.py", "second.py" })
        {
            await OpenWindow.UntilAsync(() => window.Shell.Session.Activity.Now is { IsRunning: true } now && now.File.EndsWith(name, StringComparison.Ordinal), name);
            await OpenWindow.Drawn();
            Assert.Equal("Being analysed now", window.Shell.Dashboard.CheckHeading);
            Assert.Equal(window.Shell.Session.Activity.Now.Name, window.Reads("DashboardCheckTitle"));
        }

        await window.EndedAsync();
        await window.ClickAsync("Analyse");
        Assert.Equal(["first.py", "second.py"], window.Shell.Analyse.FolderPrograms.Select(program => program.Name).Order());
        Assert.All(window.Shell.Analyse.FolderPrograms, program => Assert.Equal("1 problem", program.StatusText));
    });

    /// <summary>
    /// The speed and time left on screen, read while pages are changed, against the counts the test wrote down with a clock of its own.
    /// </summary>
    [Theory]
    [InlineData(5_000, 1_000)] // read whole
    [InlineData(15_000, 1)]    // read in parts
    public Task TheSpeedOnScreenIsTheOneMeasured(int functions, int inPartsFromMB) => OpenWindow.WithAsync(async window =>
    {
        var session = window.Shell.Session;
        session.Preferences.Depth = CheckDepth.Quick;
        session.Preferences.LargeFiles = new() { Profile = ResourceProfile.Custom, ReadPythonInPartsFromMB = inPartsFromMB, LinesPerPart = 3_000, PartsAtOnce = 2 };
        var file = ManyFunctions($"shares{inPartsFromMB}.py", functions);

        var clock = Stopwatch.StartNew();
        var counts = new List<(double At, CountedWork Work)>();
        var speedsSeen = 0;
        var page = 0;
        window.Take(file);
        await OpenWindow.UntilAsync(() => session.Activity.Now.IsRunning, "the analysis to start");
        while (session.Activity.Now is { IsRunning: true } now)
        {
            if (now.Work is { } work && (counts.Count == 0 || counts[^1].Work != work)) counts.Add((clock.Elapsed.TotalSeconds, work));
            if (++page % 40 == 0) window.Shell.Show(((AppDestination)(page / 40 % 6)).FirstPlaceOf());

            var speed = window.Shell.Progress.Speed;
            if (speed.Any(char.IsDigit))
            {
                speedsSeen++;
                Assert.Matches(@"^[\d.,]+ \w+ a (second|minute)$", speed);
                Assert.Contains(counts, count => speed.Contains(count.Work.Many, StringComparison.Ordinal));
                Assert.Matches("^(about |under a second)", window.Shell.Progress.TimeLeft);

                var shown = double.Parse(speed.Split(' ')[0], NumberStyles.Number, CultureInfo.CurrentCulture) / (speed.EndsWith("minute", StringComparison.Ordinal) ? 60 : 1);
                var fastest = counts.GroupBy(count => count.Work.Step).Where(step => speed.Contains(step.First().Work.Many, StringComparison.Ordinal))
                    .Max(step => step.Zip(step.Skip(1), (before, after) => (after.Work.Done - before.Work.Done) / (after.At - before.At)).DefaultIfEmpty(double.MaxValue).Max());
                Assert.InRange(shown, 0, fastest * 1.5);
            }

            await Task.Delay(20);
        }

        await window.EndedAsync();
        Assert.Equal("Ready", window.Shell.Progress.Status);

        // Read whole, each step this file's functions are counted in is over in under a second: too soon for a speed, and none is made up.
        if (inPartsFromMB == 1) Assert.True(speedsSeen > 0, "no speed was ever shown");
    });
}
