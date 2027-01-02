using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace FixFinder.App.Controls;

/// <summary>An icon drawn in lines on a square of 24 by 24, in the colour of the text around it.</summary>
public sealed class LineIcon : Control
{
    private const double DrawnOn = 24;

    public static readonly StyledProperty<Geometry?> LinesProperty = AvaloniaProperty.Register<LineIcon, Geometry?>(nameof(Lines));

    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<LineIcon, double>(nameof(Size), 18);

    static LineIcon()
    {
        AffectsRender<LineIcon>(LinesProperty, TextElement.ForegroundProperty);
        AffectsMeasure<LineIcon>(SizeProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<LineIcon>(false);
    }

    public Geometry? Lines { get => GetValue(LinesProperty); set => SetValue(LinesProperty, value); }

    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Lines is null) return;
        var pen = new Pen(GetValue(TextElement.ForegroundProperty), 1.7, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(Size / DrawnOn, Size / DrawnOn) * Matrix.CreateTranslation((Bounds.Width - Size) / 2, (Bounds.Height - Size) / 2)))
            context.DrawGeometry(null, pen, Lines);
    }
}
