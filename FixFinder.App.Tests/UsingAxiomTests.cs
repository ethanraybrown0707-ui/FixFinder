using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Presentation;

namespace FixFinder.App.Tests;

/// <summary>What a person does with Axiom from end to end, by the window's own buttons and boxes.</summary>
public sealed class UsingAxiomTests : Programs
{
    private const string Average = "def average(marks):\n    return sum(marks) / len(marks)\n\n\nprint(average([]))\n";

    private static async Task Type(MainWindow window, string id, string text)
    {
        window.Find<TextBox>(id).Text = text;
        await OpenWindow.Drawn();
    }

    [Fact]
    public Task AFixShownToWorkIsAppliedAndUndone() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        window.Shell.Session.Preferences.Mode = WorkingMode.Learn;
        var file = Written("average.py", Average);
        await window.ClickAsync("Analyse");
        await Type(window, "ExpectedOutput", "0");
        ((Asked)window.Desktop).File = file;
        await window.ClickAsync("OpenFile");
        await window.EndedAsync();

        // The finding, then its fix: kept back while learning, shown when asked for, and written into the file by one press.
        await window.ClickAsync("Findings");
        await window.ClickAsync("OpenInFixStudio");
        Assert.Equal("Fix Studio", window.Reads("PageTitle"));
        Assert.False(window.IsShown("CodeComparison"));
        await window.ClickAsync("ShowCorrection");
        Assert.True(window.IsShown("CodeComparison"));
        await window.ClickAsync("Apply");
        await window.EndedAsync();
        Assert.Contains("if", await File.ReadAllTextAsync(file), StringComparison.Ordinal);

        await window.ClickAsync("Undo");
        await window.EndedAsync();
        Assert.Equal(Average, (await File.ReadAllTextAsync(file)).ReplaceLineEndings("\n"));
    });

    [Fact]
    public Task AFixThatIsNotCertainSaysWhyItIsLeftToThePerson() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        window.Take(Written("average.py", Average));
        await OpenWindow.UntilAsync(() => window.Shell.Session.IsBusy, "the analysis to start");
        await window.EndedAsync();
        await window.ClickAsync("Fix Studio");
        Assert.False(window.IsShown("Apply"));
        Assert.True(window.IsShown("WhyNotApplied"));
    });

    [Fact]
    public Task PastedCodeIsAnalysedAndItsLanguageWorkedOut() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        await window.ClickAsync("Analyse");
        await Type(window, "PastedCode", Average);
        await window.ClickAsync("AnalysePasted");
        await window.EndedAsync();
        await OpenWindow.Drawn();
        Assert.Equal(CodeLanguage.Python, window.Shell.Session.WorkedOutLanguage);
        Assert.Contains(window.Shell.Session.Findings, finding => finding.Title.Contains("ZeroDivisionError", StringComparison.Ordinal));
    });

    [Fact]
    public Task AnIssueIgnoredLeavesTheListAndComesBack() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        window.Take(Written("ignored.py", Average));
        await OpenWindow.UntilAsync(() => window.Shell.Session.IsBusy, "the analysis to start");
        await window.EndedAsync();
        await window.ClickAsync("Findings");
        var listed = window.Shell.Findings.Listed.Count;
        await window.ClickAsync("Ignore");
        Assert.Equal(listed - 1, window.Shell.Findings.Listed.Count);

        await window.ClickAsync(nameof(FindingsShown.Ignored));
        Assert.Single(window.Shell.Findings.Listed);
        await window.ClickAsync("Ignore");
        await window.ClickAsync(nameof(FindingsShown.All));
        Assert.Equal(listed, window.Shell.Findings.Listed.Count);
    });

    [Fact]
    public Task TheSearchFindsAProgramAndEnterOpensIt() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Quick;
        window.Take(Written("searched_for.py", Average));
        await OpenWindow.UntilAsync(() => window.Shell.Session.IsBusy, "the analysis to start");
        await window.EndedAsync();
        await window.ClickAsync("Settings");
        await window.PressAsync(PhysicalKey.K, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
        await Type(window, "Search", "searched_for");
        Assert.NotEmpty(window.Shell.Matches);
        await window.PressAsync(PhysicalKey.Enter);
        Assert.Equal("Findings", window.Reads("PageTitle"));
        Assert.Equal("", window.Shell.Search);
    });

    /// <summary>Settings says how much is kept to save doing it again, in measured bytes, and clears all of it and nothing of the person's own.</summary>
    [Fact]
    public Task SettingsSaysWhatIsKeptAndClearsIt() => OpenWindow.WithAsync(async window =>
    {
        var builds = Path.Combine(Core.Engine.DataFolder.Root, "build");
        var build = Directory.CreateDirectory(Path.Combine(builds, "kept_program-0a1b2c3d")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(build, "kept_program.exe"), new byte[3 << 20]);
        var own = Path.Combine(Core.Engine.DataFolder.Root, "backups", "fixes", "before.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        await File.WriteAllTextAsync(own, "as it was");

        await window.ClickAsync("Settings");
        await OpenWindow.UntilAsync(() => window.Shell.Settings.ClearKept.CanExecute(null), "what is kept to be added up");
        Assert.Matches(@"^Cache size: [\d.,]+ [MG]B$", window.Shell.Settings.CacheSize);
        Assert.Contains("built (", window.Shell.Settings.CacheHolds, StringComparison.Ordinal);

        window.Shell.Settings.ClearKept.Execute(null);
        await OpenWindow.UntilAsync(() => !Directory.Exists(build) && !window.Shell.Settings.CacheSize.Contains("working", StringComparison.Ordinal), "what is kept to be cleared");
        Assert.DoesNotContain("programs built", window.Shell.Settings.CacheHolds, StringComparison.Ordinal);
        Assert.Equal("as it was", await File.ReadAllTextAsync(own));
    });

    [Fact]
    public Task TheKeysScrollAPageToItsEndAndBack() => OpenWindow.WithAsync(async window =>
    {
        await window.ClickAsync("Settings");
        var page = window.PageShown.GetVisualDescendants().OfType<ScrollViewer>().First(area => area.IsEffectivelyVisible);
        await window.PressAsync(PhysicalKey.End);
        await OpenWindow.UntilAsync(() => MovedOn() && page.Offset.Y >= page.Extent.Height - page.Viewport.Height - 1, "the page to reach its end", 20);
        await window.PressAsync(PhysicalKey.Home);
        await OpenWindow.UntilAsync(() => MovedOn() && page.Offset.Y == 0, "the page to reach its top", 20);

        static bool MovedOn()
        {
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            return true;
        }
    }, height: 600);

    [Fact]
    public Task AReportIsSavedEachWayAndASettingIsKept() => OpenWindow.WithAsync(async window =>
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Quick;
        window.Take(Written("reported.py", Average));
        await OpenWindow.UntilAsync(() => window.Shell.Session.IsBusy, "the analysis to start");
        await window.EndedAsync();
        await window.ClickAsync("History");
        await window.ClickAsync("ReportsTab");
        foreach (var (button, begins) in new[] { ("SaveWebPage", "<!"), ("SavePdf", "%PDF"), ("SaveJson", "{") })
        {
            var saved = ((Asked)window.Desktop).SaveTo = Path.Combine(Folder, button);
            await window.ClickAsync(button);
            await OpenWindow.UntilAsync(() => File.Exists(saved) && new FileInfo(saved).Length > 0, button, 30);
            Assert.StartsWith(begins, await File.ReadAllTextAsync(saved), StringComparison.Ordinal);
        }

        await window.ClickAsync("CopyReport");
        Assert.Contains("reported.py", ((Asked)window.Desktop).Copied, StringComparison.Ordinal);

        await window.ClickAsync("Settings");
        window.Find<Slider>("ChecksAtOnce").Value = 1;
        await OpenWindow.Drawn();
        Assert.Equal(1, Preferences.Load().LargeFiles.MaxConcurrentUnits);
    });
}
