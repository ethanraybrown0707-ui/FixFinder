using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using FixFinder.Presentation;

namespace FixFinder.App.Controls;

/// <summary>
/// A program's last analyses: its health as a line from 0 to 100, and below it, on a scale of its own, how many issues each found. Each point
/// says its number, so neither line has to be read off an axis.
/// </summary>
public sealed class ProgressChart : Control
{
    private const double ShareOfHealth = 0.6, Below = 22, Above = 20, Sides = 34, PointSize = 4;

    public static readonly StyledProperty<IReadOnlyList<ProgressPoint>?> PointsProperty = AvaloniaProperty.Register<ProgressChart, IReadOnlyList<ProgressPoint>?>(nameof(Points));

    public static readonly StyledProperty<IBrush?> HealthBrushProperty = AvaloniaProperty.Register<ProgressChart, IBrush?>(nameof(HealthBrush));

    public static readonly StyledProperty<IBrush?> IssuesBrushProperty = AvaloniaProperty.Register<ProgressChart, IBrush?>(nameof(IssuesBrush));

    public static readonly StyledProperty<IBrush?> TextBrushProperty = AvaloniaProperty.Register<ProgressChart, IBrush?>(nameof(TextBrush));

    static ProgressChart() => AffectsRender<ProgressChart>(PointsProperty, HealthBrushProperty, IssuesBrushProperty, TextBrushProperty);

    public IReadOnlyList<ProgressPoint>? Points { get => GetValue(PointsProperty); set => SetValue(PointsProperty, value); }

    public IBrush? HealthBrush { get => GetValue(HealthBrushProperty); set => SetValue(HealthBrushProperty, value); }

    public IBrush? IssuesBrush { get => GetValue(IssuesBrushProperty); set => SetValue(IssuesBrushProperty, value); }

    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    /// <summary>What the chart says, for a screen reader.</summary>
    public string Spoken => string.Join("; ", (Points ?? []).Select(point => point.Spoken));

    protected override AutomationPeer OnCreateAutomationPeer() => new SpokenChart(this);

    public override void Render(DrawingContext context)
    {
        if (Points is not { Count: > 1 } points) return;
        double Across(int index) => Sides + index * (Bounds.Width - Sides * 2) / (points.Count - 1);
        var bottom = Bounds.Height - Below;
        var healthBottom = Above + (bottom - Above) * ShareOfHealth;

        // A missing health leaves a gap in the line rather than a point nobody measured.
        DrawLine(context, [.. points.Select((point, index) => point.Health is { } health ? (Point?)new Point(Across(index), healthBottom - (healthBottom - Above) * health / 100) : null)],
            [.. points.Select(point => point.Health?.ToString(CultureInfo.CurrentCulture) ?? "")], HealthBrush, dashed: false);

        var mostIssues = Math.Max(1, points.Max(point => point.Issues));
        var issuesTop = healthBottom + Above + 6;
        DrawLine(context, [.. points.Select((point, index) => (Point?)new Point(Across(index), bottom - 6 - (bottom - 6 - issuesTop) * point.Issues / mostIssues))],
            [.. points.Select(point => point.Issues.ToString(CultureInfo.CurrentCulture))], IssuesBrush, dashed: true);

        for (var index = 0; index < points.Count; index++) Write(context, points[index].When, new Point(Across(index), bottom + 5), TextBrush, above: false);
    }

    private void DrawLine(DrawingContext context, IReadOnlyList<Point?> places, IReadOnlyList<string> numbers, IBrush? brush, bool dashed)
    {
        var pen = new Pen(brush, 2, dashed ? new DashStyle([3, 3], 0) : null, PenLineCap.Round);
        for (var index = 1; index < places.Count; index++)
            if (places[index - 1] is { } from && places[index] is { } to) context.DrawLine(pen, from, to);

        for (var index = 0; index < places.Count; index++)
        {
            if (places[index] is not { } place) continue;
            context.DrawEllipse(brush, null, place, PointSize, PointSize);
            Write(context, numbers[index], new Point(place.X, place.Y - PointSize - 3), brush, above: true);
        }
    }

    private static void Write(DrawingContext context, string text, Point middle, IBrush? brush, bool above)
    {
        var written = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11.5, brush);
        context.DrawText(written, new Point(middle.X - written.Width / 2, above ? middle.Y - written.Height : middle.Y));
    }

    private sealed class SpokenChart(ProgressChart chart) : ControlAutomationPeer(chart)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetNameCore() => chart.Spoken;
    }
}
