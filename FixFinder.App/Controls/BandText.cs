using Avalonia;
using Avalonia.Controls;

namespace FixFinder.App.Controls;

/// <summary>A health score in the colour of its band: Good, Fair or Poor.</summary>
public sealed class BandText : TextBlock
{
    private static readonly string[] Bands = ["Good", "Fair", "Poor"];

    public static readonly StyledProperty<string?> BandProperty = AvaloniaProperty.Register<BandText, string?>(nameof(Band));

    public string? Band { get => GetValue(BandProperty); set => SetValue(BandProperty, value); }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != BandProperty) return;
        foreach (var band in Bands) Classes.Set(band, band == Band);
    }
}
