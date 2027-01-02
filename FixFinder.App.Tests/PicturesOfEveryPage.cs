using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using FixFinder.Presentation;

namespace FixFinder.App.Tests;

/// <summary>
/// Every page is drawn with an analysis in it, in both colours and at a small size, with no binding left unanswered. The pictures
/// are kept where AXIOM_PICTURES says, when it says anything.
/// </summary>
public class PicturesOfEveryPage
{
    private const string Marks = """
        def average(marks):
            total = 0
            for mark in marks:
                total += mark
            return total / len(marks)


        def highest(marks):
            best = 0
            for place in range(len(marks) + 1):
                if marks[place] > best:
                    best = marks[place]
            return best


        print("Average:", average([]))
        print("Highest:", highest([60, 72, 58]))
        """;

    [Theory]
    [InlineData("dark", 1280, 800)]
    [InlineData("light", 1280, 800)]
    [InlineData("small", 860, 600)]
    public async Task EveryPageIsDrawnWithAnAnalysisInIt(string name, double width, double height)
    {
        var folder = Directory.CreateTempSubdirectory("axiom-drawn-").FullName;
        try
        {
            var file = Path.Combine(folder, "marks.py");
            await File.WriteAllTextAsync(file, Marks);
            await OpenWindow.WithAsync(async window =>
            {
                Avalonia.Application.Current!.RequestedThemeVariant = name == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
                window.Take(file);
                await OpenWindow.UntilAsync(() => window.Shell.Session.IsBusy, "the analysis to start");
                await window.EndedAsync();

                // Analysed again with one mistake put right, so there is progress to show and a comparison to make.
                await File.WriteAllTextAsync(file, Marks.Replace("len(marks) + 1", "len(marks)", StringComparison.Ordinal));
                await window.ClickAsync("Analyse");
                await window.ClickAsync("AnalyseAgain");
                await Picture(window, name, "Analysing");
                await window.EndedAsync();
                Assert.NotEmpty(window.Shell.Session.Findings);
                foreach (var place in Enum.GetValues<AppPlace>())
                {
                    window.Shell.Show(place);
                    Assert.Equal(place, window.Shell.Place);
                    await Picture(window, name, place.ToString());
                }

                window.Shell.Show(AppPlace.Fix);
                await OpenWindow.Drawn();
                await window.ClickAsync("Fix");
                await Picture(window, name, "Corrected");
            }, width, height);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static async Task Picture(MainWindow window, string name, string of)
    {
        await OpenWindow.Drawn();
        var picture = window.CaptureRenderedFrame();
        Assert.NotNull(picture);
        if (Environment.GetEnvironmentVariable("AXIOM_PICTURES") is { Length: > 0 } kept) picture.Save(Path.Combine(kept, $"{name}-{of}.png"), new PngBitmapEncoderOptions());
    }
}
