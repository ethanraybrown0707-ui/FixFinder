using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace FixFinder.App.Tests;

/// <summary>Every text can be read on what it is drawn on: at least 4.5 to 1, as WCAG's level AA asks, in the dark and the light colours.</summary>
public class ColourTests
{
    private const double LeastContrast = 4.5;

    private static readonly (string Text, string[] On)[] Pairs =
    [
        ("TextBrush", ["WindowBrush", "RailBrush", "CardBrush", "RaisedBrush", "HoverBrush"]),
        ("QuietBrush", ["WindowBrush", "RailBrush", "CardBrush", "RaisedBrush"]),
        ("FaintBrush", ["CardBrush", "CodeBrush"]),
        ("AccentBrush", ["WindowBrush", "CardBrush", "AccentSoftBrush"]),
        ("OnAccentBrush", ["AccentFillBrush", "AccentFillHoverBrush"]),
        ("ErrorBrush", ["CardBrush", "ErrorSoftBrush"]),
        ("WarningBrush", ["CardBrush", "WarningSoftBrush"]),
        ("SuggestionBrush", ["CardBrush", "SuggestionSoftBrush"]),
        ("GoodBrush", ["CardBrush", "GoodSoftBrush"]),
        ("CodeTextBrush", ["CodeBrush", "CardBrush", "AddedBrush", "RemovedBrush"]),
        ("CodeKeywordBrush", ["CodeBrush", "CardBrush", "AddedBrush", "RemovedBrush"]),
        ("CodeStringBrush", ["CodeBrush", "CardBrush", "AddedBrush", "RemovedBrush"]),
        ("CodeNumberBrush", ["CodeBrush", "CardBrush", "AddedBrush", "RemovedBrush"]),
        ("CodeCommentBrush", ["CodeBrush", "CardBrush", "AddedBrush", "RemovedBrush"]),
        ("CodeCalledBrush", ["CodeBrush", "CardBrush", "AddedBrush", "RemovedBrush"]),
    ];

    private static double Light(Color colour)
    {
        static double Part(byte part) => part / 255.0 is var share && share <= 0.04045 ? share / 12.92 : Math.Pow((share + 0.055) / 1.055, 2.4);
        return 0.2126 * Part(colour.R) + 0.7152 * Part(colour.G) + 0.0722 * Part(colour.B);
    }

    [Fact]
    public Task EveryTextCanBeRead() => OpenWindow.WithAsync(_ =>
    {
        foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            foreach (var (text, on) in Pairs)
                foreach (var behind in on)
                {
                    var (first, second) = (Light(Named(text, theme)), Light(Named(behind, theme)));
                    var contrast = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
                    Assert.True(contrast >= LeastContrast, $"{text} on {behind} in {theme}: {contrast:0.00} to 1");
                }

        return Task.CompletedTask;
    });

    private static Color Named(string brush, ThemeVariant theme) =>
        Application.Current!.TryGetResource(brush, theme, out var found) && found is ISolidColorBrush { Color: var colour } ? colour
        : throw new InvalidOperationException($"There is no {brush} in {theme}.");
}
