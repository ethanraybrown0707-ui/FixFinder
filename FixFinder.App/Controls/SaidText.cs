using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace FixFinder.App.Controls;

/// <summary>A text whose `names between marks` are shown in the code's letters, without the marks. It can be selected and copied.</summary>
public sealed class SaidText : SelectableTextBlock
{
    public static readonly StyledProperty<string?> SaidProperty = AvaloniaProperty.Register<SaidText, string?>(nameof(Said));

    static SaidText() => TextWrappingProperty.OverrideDefaultValue<SaidText>(TextWrapping.Wrap);

    public string? Said { get => GetValue(SaidProperty); set => SetValue(SaidProperty, value); }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SaidProperty) return;

        var parts = (Said ?? "").Split('`');

        // A mark with no other to close it is a mark the text itself has, and is shown.
        if (parts.Length % 2 == 0) parts = [Said!];
        Inlines!.Clear();
        for (var index = 0; index < parts.Length; index++)
        {
            if (parts[index].Length == 0) continue;
            var run = new Run(parts[index]);
            if (index % 2 == 1) run.Classes.Add("code");
            Inlines.Add(run);
        }
    }
}
