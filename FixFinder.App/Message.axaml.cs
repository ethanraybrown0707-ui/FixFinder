using Avalonia.Controls;

namespace FixFinder.App;

/// <summary>Something said or asked in a small window over Axiom's: with one button to close it, or two to answer with.</summary>
public partial class Message : Window
{
    public Message() : this("", "Close", null)
    {
    }

    public Message(string said, string yes, string? no)
    {
        InitializeComponent();
        Said.Text = said;
        Yes.Content = yes;
        Yes.Click += (_, _) => Close(true);
        No.Content = no;
        No.Click += (_, _) => Close(false);

        // With nothing to refuse, Escape closes it as its one button does.
        No.IsVisible = no is not null;
        Yes.IsCancel = no is null;
    }
}
