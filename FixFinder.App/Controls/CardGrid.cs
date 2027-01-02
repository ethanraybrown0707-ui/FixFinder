using Avalonia;
using Avalonia.Controls;

namespace FixFinder.App.Controls;

/// <summary>Cards two to a row where there is room for two, and one below the other where there is not; those of a row are as tall as its tallest.</summary>
public sealed class CardGrid : Panel
{
    public static readonly StyledProperty<double> NarrowestCardProperty = AvaloniaProperty.Register<CardGrid, double>(nameof(NarrowestCard), 380);

    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<CardGrid, double>(nameof(Gap), 18);

    static CardGrid() => AffectsMeasure<CardGrid>(NarrowestCardProperty, GapProperty);

    public double NarrowestCard { get => GetValue(NarrowestCardProperty); set => SetValue(NarrowestCardProperty, value); }

    public double Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }

    private (int Across, double Width) Columns(double width) =>
        double.IsInfinity(width) ? (2, NarrowestCard) : width >= NarrowestCard * 2 + Gap ? (2, (width - Gap) / 2) : (1, width);

    private List<List<Control>> Rows(int across) => [.. Children.Where(card => card.IsVisible).Chunk(across).Select(row => row.ToList())];

    protected override Size MeasureOverride(Size availableSize)
    {
        var (across, width) = Columns(availableSize.Width);
        foreach (var card in Children) card.Measure(new Size(width, double.PositiveInfinity));
        var rows = Rows(across);
        return new Size(across * width + (across - 1) * Gap, rows.Sum(row => row.Max(card => card.DesiredSize.Height)) + Math.Max(0, rows.Count - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (across, width) = Columns(finalSize.Width);
        var top = 0.0;
        foreach (var row in Rows(across))
        {
            var height = row.Max(card => card.DesiredSize.Height);
            for (var column = 0; column < row.Count; column++) row[column].Arrange(new Rect(column * (width + Gap), top, width, height));
            top += height + Gap;
        }

        return finalSize;
    }
}
