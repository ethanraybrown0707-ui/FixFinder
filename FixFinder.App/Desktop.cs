using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FixFinder.Core.Engine;
using FixFinder.Presentation;

namespace FixFinder.App;

/// <summary>What the pages ask of the window and the system, done by Avalonia the same way on each.</summary>
public sealed class Desktop(Window window) : IDesktop
{
    private static FilePickerFileType TypeOf(FileKind kind) => new(kind.Name) { Patterns = [.. kind.Endings.Select(ending => "*" + ending)] };

    private async Task<IStorageFolder?> FolderAsync(string? path) =>
        path is { Length: > 0 } && Directory.Exists(path) ? await window.StorageProvider.TryGetFolderFromPathAsync(path) : null;

    public async Task<string?> ChooseFileAsync(string title, FileKind kind)
    {
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = [TypeOf(kind), FilePickerFileTypes.All] });
        return chosen.Count > 0 ? chosen[0].TryGetLocalPath() : null;
    }

    public async Task<string?> ChooseFolderAsync(string title, string? startIn = null)
    {
        var chosen = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = await FolderAsync(startIn) });
        return chosen.Count > 0 ? chosen[0].TryGetLocalPath() : null;
    }

    public async Task<string?> ChooseWhereToSaveAsync(string title, string suggestedName, FileKind kind, string? startIn = null)
    {
        var chosen = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, SuggestedFileName = suggestedName, DefaultExtension = kind.Endings[0].TrimStart('.'), FileTypeChoices = [TypeOf(kind)], ShowOverwritePrompt = true,
            SuggestedStartLocation = await FolderAsync(startIn ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
        });
        return chosen?.TryGetLocalPath();
    }

    public Task<bool> AskAsync(string question, string yes, string no = "Cancel") => new Message(question, yes, no).ShowDialog<bool>(window);

    public Task TellAsync(string said) => new Message(said, "Close", null).ShowDialog<bool>(window);

    public async Task<bool> CopyAsync(string text)
    {
        try
        {
            if (window.Clipboard is not { } clipboard) return false;
            await clipboard.SetTextAsync(text);
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or TimeoutException)
        {
            await TellAsync("It could not be copied: another program is holding the clipboard. Try again in a moment.");
            return false;
        }
    }

    public string? Open(string addressOrPath) => Started(new ProcessStartInfo(addressOrPath) { UseShellExecute = true });

    public string? ShowInFolder(string path) =>
        OperatingSystem.IsWindows() ? Started(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""))
        : OperatingSystem.IsMacOS() ? Started(new ProcessStartInfo("open", ["-R", path]))
        : Open(Path.GetDirectoryName(path) ?? path);

    private static string? Started(ProcessStartInfo start)
    {
        try
        {
            Process.Start(start)?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            return $"It could not be opened: {ex.Message}";
        }
    }

    public void OnTheWindow(Action does) => Dispatcher.UIThread.Post(does);

    public void Paint(AppearanceChoice appearance) => App.Paint(appearance);
}
