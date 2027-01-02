using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Tests;

/// <summary>
/// Swift programs kept in Fixtures/Swift. <c>Mistakes</c> holds one for each thing the compiler or a crash can say, with what Swift 6.4.4
/// said of it, and the file it saved its suggestions in. <c>Followed</c> and <c>Logic</c> hold pairs that differ in one thing: the wrong one
/// has the mistake a check is about, and the right one is put right. In Followed each line with a mistake ends in what it does, as it was
/// seen to: <c>// stops: division-by-zero</c>, <c>// endless: loop-never-ends</c>, or <c>// found: value-never-read</c> where the program goes on.
/// </summary>
internal static partial class SwiftSamples
{
    public static string Root => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Swift");

    public static string MistakeFolder(string name) => Path.Combine(Root, "Mistakes", name);

    /// <summary>A program of a pair. Each is in a folder of its own, as a Swift program starts in a file called main.swift.</summary>
    public static string FileOf(string set, string name, string kind) => Path.Combine(Root, set, name, kind, "main.swift");

    public static IReadOnlyList<string> NamesIn(string set) => [.. Directory.EnumerateDirectories(Path.Combine(Root, set)).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

    public static TheoryData<string> Names(string set) => [.. NamesIn(set)];

    [GeneratedRegex(@"// (?<does>stops|endless|found): (?<check>[\w-]+)\s*$")]
    private static partial Regex Marked();

    /// <summary>Each line marked as having a mistake: what the mistake does, the check that is about it, and its line.</summary>
    public static IReadOnlyList<(string Does, string Check, int Line)> MarkedIn(string file) =>
        [.. File.ReadAllLines(file).Select((line, at) => (Mark: Marked().Match(line), Line: at + 1)).Where(each => each.Mark.Success).Select(each => (each.Mark.Groups["does"].Value, each.Mark.Groups["check"].Value, each.Line))];

    /// <summary>What Swift said, as a run's standard error has it. A crash names the program's folder, which is this one's.</summary>
    public static IReadOnlyList<CapturedLine> Said(string name) =>
        Fixtures.FromText(File.ReadAllText(Path.Combine(MistakeFolder(name), "said.txt")).Replace("{folder}", MistakeFolder(name), StringComparison.Ordinal).TrimEnd());
}
