using System.Diagnostics;

namespace FixFinder.Core.Web.Rendering;

/// <summary>
/// The browser a page is drawn in: Microsoft Edge, which Windows 10 and 11 come with, or Google Chrome or Chromium - each
/// built on Chromium, whose DevTools protocol draws and measures a page without a window. Nothing is downloaded: when none
/// is installed, pages are not drawn, and the report says so.
/// </summary>
public static class Browsers
{
    /// <summary>The environment variable that names another Chromium browser to draw pages in.</summary>
    public const string Setting = "AXIOM_BROWSER";

    /// <summary>Where each browser is installed, in the order they are looked for.</summary>
    private static IEnumerable<string> PlacesInstalled()
    {
        if (OperatingSystem.IsMacOS())
        {
            foreach (var application in new[] { "Google Chrome", "Microsoft Edge", "Chromium" })
                yield return $"/Applications/{application}.app/Contents/MacOS/{application}";
            yield break;
        }

        if (!OperatingSystem.IsWindows())
        {
            foreach (var name in new[] { "google-chrome", "google-chrome-stable", "microsoft-edge", "microsoft-edge-stable", "chromium", "chromium-browser" })
                if (Execution.TargetFactory.FindOnPath(name) is { } browser) yield return browser;
            yield break;
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        foreach (var folder in new[] { programFilesX86, programFiles }.Where(folder => folder.Length > 0).Distinct())
            yield return Path.Combine(folder, "Microsoft", "Edge", "Application", "msedge.exe");
        foreach (var folder in new[] { programFiles, programFilesX86, localApplicationData }.Where(folder => folder.Length > 0).Distinct())
            yield return Path.Combine(folder, "Google", "Chrome", "Application", "chrome.exe");
        if (localApplicationData.Length > 0) yield return Path.Combine(localApplicationData, "Chromium", "Application", "chrome.exe");
    }

    /// <summary>The browser to draw pages in - the one <see cref="Setting"/> names when it is there, or else the first installed - or null when there is none.</summary>
    public static string? Find()
    {
        if (Environment.GetEnvironmentVariable(Setting) is { Length: > 0 } chosen) return File.Exists(chosen) ? Path.GetFullPath(chosen) : null;
        return PlacesInstalled().FirstOrDefault(File.Exists);
    }

    /// <summary>A browser's name and version as its file gives them - "Microsoft Edge 159.0.4402.55" - or its file name when it gives none.</summary>
    public static string NameOf(string browser)
    {
        var version = FileVersionInfo.GetVersionInfo(browser);
        var name = version.ProductName is { Length: > 0 } product ? product : Path.GetFileNameWithoutExtension(browser);
        return version.ProductVersion is { Length: > 0 } number ? $"{name} {number}" : name;
    }
}
