using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace FixFinder.Presentation;

/// <summary>Something a view is bound to, which says when what it shows has changed.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Keeps a value, and says so where it is another than before.</summary>
    protected bool Set<T>(ref T kept, T given, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(kept, given)) return false;
        kept = given;
        Changed(property);
        return true;
    }

    protected void Changed([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    /// <summary>Everything shown is to be read again.</summary>
    protected void AllChanged() => Changed(null);
}

/// <summary>What a button does, and whether it can be pressed now.</summary>
public sealed class Press(Action<object?> does, Func<bool>? canBePressed = null) : ICommand
{
    public Press(Action does, Func<bool>? canBePressed = null) : this(_ => does(), canBePressed)
    {
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => canBePressed?.Invoke() ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter)) does(parameter);
    }

    /// <summary>Has the buttons ask again whether they can be pressed.</summary>
    public void AskAgain() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
