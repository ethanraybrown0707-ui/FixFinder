using Avalonia.Controls;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Presentation;

namespace FixFinder.App.Tests;

/// <summary>The boxes above the findings and the recommended actions list only the rows that say what is chosen, and go when there is nothing to choose between.</summary>
public sealed class NarrowingListsTests : Programs
{
    private const string TwoMistakes = "def average(marks):\n    return sum(marks) / len(marks)\n\n\nprint(average([]))\nfor place in range(len([1, 2])):\n    print([1, 2][place])\n";

    /// <summary>An error, a warning and a suggestion, which have different impacts and are not all as certain.</summary>
    private const string MistakesOfEachKind = """
        def average(marks):
            total = 0
            for mark in marks:
                total += mark
            return total / len(marks)


        def highest(marks):
            best = 0
            for place in range(len(marks)):
                if marks[place] > best:
                    best = marks[place]
            return best


        print("Average:", average([]))
        print("Highest:", highest([60, 72, 58]))
        """;

    private static async Task AnalyseAsync(MainWindow window, string file)
    {
        window.Shell.Session.Preferences.Depth = CheckDepth.Standard;
        window.Take(file);
        await OpenWindow.UntilAsync(() => window.Shell.Session.IsBusy, "the analysis to start");
        await window.EndedAsync();
    }

    [Fact]
    public Task FindingsAreListedByWhereTheyStandSinceTheAnalysisBefore() => OpenWindow.WithAsync(async window =>
    {
        // Analysed once, every finding stands the same, so there is nothing to choose between.
        var file = Written("narrowed.py", TwoMistakes);
        await AnalyseAsync(window, file);
        await window.ClickAsync("Findings");
        Assert.False(window.IsShown("FindingsStatus"));
        var found = window.Shell.Findings.Listed.Count;

        await File.WriteAllTextAsync(file, TwoMistakes + "best = 0\nfor mark in [3, 4]:\n    if mark > best:\n        best = mark\nprint(best / (best - best))\n");
        await window.ClickAsync("Analyse");
        await window.ClickAsync("AnalyseAgain");
        await window.EndedAsync();
        await window.ClickAsync("Findings");
        var listed = window.Shell.Findings.Listed.ToList();
        Assert.True(listed.Count > found, $"{listed.Count} findings, {found} before");

        foreach (var status in new[] { "New", "Still there" })
        {
            window.Find<ComboBox>("FindingsStatus").SelectedItem = status;
            await OpenWindow.Drawn();
            Assert.NotEmpty(window.Shell.Findings.Listed);
            Assert.Equal(listed.Where(row => row.StatusText == status).Select(row => row.Key), window.Shell.Findings.Listed.Select(row => row.Key));
        }

        window.Find<ComboBox>("FindingsStatus").SelectedIndex = 0;
        await OpenWindow.Drawn();
        Assert.Equal(listed.Count, window.Shell.Findings.Listed.Count);
    });

    [Fact]
    public Task ActionsAreListedByProgramImpactAndConfidence() => OpenWindow.WithAsync(async window =>
    {
        await AnalyseAsync(window, Written("first_program.py", MistakesOfEachKind));
        await AnalyseAsync(window, Written("second_program.py", MistakesOfEachKind));
        await window.ClickAsync("Fix Studio");
        await window.ClickAsync("ActionsTab");
        var actions = window.Shell.Actions;
        var all = actions.Actions.ToList();

        await ChooseEach("ActionsProgram", row => row.Project);
        await ChooseEach("ActionsImpact", row => row.Impact);
        await ChooseEach("ActionsConfidence", row => row.Confidence);

        async Task ChooseEach(string box, Func<ActionRow, string> says)
        {
            foreach (var choice in all.Select(says).Distinct().ToList())
            {
                window.Find<ComboBox>(box).SelectedItem = choice;
                await OpenWindow.Drawn();
                Assert.Equal(all.Where(row => says(row) == choice).Select(row => row.Title), actions.Actions.Select(row => row.Title));
                Assert.Contains(actions.Chosen, actions.Actions);
            }

            window.Find<ComboBox>(box).SelectedIndex = 0;
            await OpenWindow.Drawn();
            Assert.Equal(all.Count, actions.Actions.Count);
        }
    });
}
