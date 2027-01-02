using System.Runtime.CompilerServices;
using FixFinder.Core.Engine;

namespace FixFinder.Tests;

/// <summary>
/// The tests keep what Axiom keeps in a folder of their own, set before any of Axiom's code runs: what they build - thousands of
/// programs in a whole run - was otherwise kept among the builds of the person running them.
/// </summary>
internal static class TestsOwnDataFolder
{
    private static readonly string AllRuns = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Axiom-tests");

    [ModuleInitializer]
    internal static void Choose()
    {
        if (Environment.GetEnvironmentVariable(DataFolder.Setting) is { Length: > 0 }) return;

        var ofThisRun = System.IO.Path.Combine(AllRuns, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(ofThisRun);
        Environment.SetEnvironmentVariable(DataFolder.Setting, ofThisRun);

        AppDomain.CurrentDomain.ProcessExit += (_, _) => Delete(ofThisRun);
        foreach (var stopped in Directory.EnumerateDirectories(AllRuns))
            if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(stopped) > TimeSpan.FromDays(1)) Delete(stopped);
    }

    private static void Delete(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception held) when (held is IOException or UnauthorizedAccessException) { }
    }
}
