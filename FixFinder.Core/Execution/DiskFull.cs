using System.Text.RegularExpressions;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Execution;

/// <summary>
/// A disk with no room left, as a compiler or a linker says it in the system's own words - which says nothing of the code it was compiling.
/// </summary>
internal static partial class DiskFull
{
    /// <summary>Windows' words, those of Linux and macOS, and Microsoft's linker's (LNK1180).</summary>
    [GeneratedRegex(@"(?:There is not enough space on the disk|No space left on device|insufficient disk space to link)[.)'\s]*$", RegexOptions.IgnoreCase)]
    private static partial Regex Words();

    /// <summary>Whether a build that failed was stopped by the disk.</summary>
    public static bool Stopped(int? exitCode, IEnumerable<CapturedLine> lines) => exitCode != 0 && lines.Any(line => Words().IsMatch(line.Text));
}
