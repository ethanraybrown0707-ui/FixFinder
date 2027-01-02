using FixFinder.Core.Engine;

namespace FixFinder.Presentation;

/// <summary>A kind of file a dialog offers: what it is called, and the endings of its files' names, as <c>.json</c>.</summary>
public sealed record FileKind(string Name, IReadOnlyList<string> Endings);

/// <summary>What the pages ask of the window they are shown in, and of the system it runs on.</summary>
public interface IDesktop
{
    /// <summary>The file chosen, or null when none was.</summary>
    Task<string?> ChooseFileAsync(string title, FileKind kind);

    Task<string?> ChooseFolderAsync(string title, string? startIn = null);

    /// <summary>Where to save a file, or null when nowhere was chosen. A file already there is asked about by the dialog itself.</summary>
    Task<string?> ChooseWhereToSaveAsync(string title, string suggestedName, FileKind kind, string? startIn = null);

    /// <summary>Whether the person pressed the button that says yes.</summary>
    Task<bool> AskAsync(string question, string yes, string no = "Cancel");

    Task TellAsync(string said);

    /// <summary>Whether the text is on the clipboard now.</summary>
    Task<bool> CopyAsync(string text);

    /// <summary>Opens an address, a file or a folder with what the system opens it with. Why it did not, or null.</summary>
    string? Open(string addressOrPath);

    /// <summary>Shows a file in its folder. Why it did not, or null.</summary>
    string? ShowInFolder(string path);

    /// <summary>Does something where the window is drawn, soon.</summary>
    void OnTheWindow(Action does);

    /// <summary>Repaints the window in the colours chosen.</summary>
    void Paint(AppearanceChoice appearance);
}
