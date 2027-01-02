using Avalonia;
using Avalonia.Controls;

namespace FixFinder.App.Views;

/// <summary>A function on the map of what matters most, in the colour of its band: critical, high, standard or low.</summary>
public sealed class HeatChip : Border
{
    public static readonly StyledProperty<string?> BandProperty = AvaloniaProperty.Register<HeatChip, string?>(nameof(Band));

    public string? Band { get => GetValue(BandProperty); set => SetValue(BandProperty, value); }

    protected override Type StyleKeyOverride => typeof(Border);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != BandProperty) return;
        Classes.Set("error", Band == "critical");
        Classes.Set("warning", Band == "high");
        Classes.Set("suggestion", Band == "standard");
    }
}
