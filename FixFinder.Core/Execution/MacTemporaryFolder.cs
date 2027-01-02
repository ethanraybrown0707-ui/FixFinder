using System.Runtime.CompilerServices;

namespace FixFinder.Core.Execution;

/// <summary>
/// macOS names its temporary folder /var/folders/..., where /var is a link to /private/var. A program started there is often told the
/// second name, and names its files by it when it stops, so a copy of a program would not be known by the name Axiom gave it. Axiom,
/// and what it starts, use the folder's own name from the beginning.
/// </summary>
internal static class MacTemporaryFolder
{
    private const string Given = "/var/";

#pragma warning disable CA2255 // Every way into Axiom needs it done before the first temporary file is named.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void UseItsOwnName()
    {
        if (!OperatingSystem.IsMacOS()) return;

        var folder = Path.GetTempPath();
        if (folder.StartsWith(Given, StringComparison.Ordinal) && Directory.Exists("/private" + folder)) Environment.SetEnvironmentVariable("TMPDIR", "/private" + folder);
    }
}
