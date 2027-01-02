using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using FixFinder.Presentation;

namespace FixFinder.App.Controls;

/// <summary>A line of code, each piece in the colour of what it is.</summary>
public sealed class CodeText : SelectableTextBlock
{
    public static readonly StyledProperty<IReadOnlyList<CodePiece>?> PiecesProperty = AvaloniaProperty.Register<CodeText, IReadOnlyList<CodePiece>?>(nameof(Pieces));

    public CodeText() => Classes.Add("code");

    public IReadOnlyList<CodePiece>? Pieces { get => GetValue(PiecesProperty); set => SetValue(PiecesProperty, value); }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PiecesProperty) return;
        Inlines!.Clear();
        foreach (var piece in Pieces ?? [])
        {
            var run = new Run(piece.Text);
            if (piece.Part != CodePart.Plain) run.Classes.Add(piece.Part.ToString().ToLowerInvariant());
            Inlines.Add(run);
        }
    }
}
