using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using Xunit;

namespace FixFinder.Tests.Checking;

/// <summary>
/// The twin of a finding looked for by line gives the very finding going through every finding kept in order would: the
/// many findings of a file read in parts are joined with their twins as one finding at a time always was.
/// </summary>
public sealed class FindingsByLineTests
{
    private static Finding Found(string file, int? line, string family, int? fixStartingOn = null, int[]? crashedThrough = null) => new()
    {
        Kind = crashedThrough is null ? FindingKind.Logic : FindingKind.Runtime,
        Severity = Severity.Error,
        Confidence = Confidence.Likely,
        File = file,
        Line = line,
        Title = $"{family} at {line}",
        Explanation = "",
        WhyItMatters = "",
        SuggestedFix = "",
        CorrectedExample = "",
        RuleId = $"analysis-{family}",
        Family = family,
        Fix = fixStartingOn is { } start
            ? new LocalFix { RuleId = "fix", Title = "fix", Explanation = "", File = file, StartLine = start, RemoveCount = 1, NewLines = ["sink += 1;"] }
            : null,
        Error = crashedThrough is null
            ? null
            : new ParsedError
            {
                LanguageId = "java", Confidence = 90, RawText = "", FirstLineSequence = 0, ExceptionType = "java.lang.ArithmeticException",
                Frames = [.. crashedThrough.Select((frameLine, order) => new ErrorFrame { Order = order, RawLine = "", File = file, Line = frameLine })],
            },
    };

    private static Finding? FirstGoingThroughEvery(IEnumerable<Finding> kept, Finding arriving) =>
        kept.FirstOrDefault(each => ProgramChecker.IsTwin(each, arriving));

    [Fact]
    public void EachWayAFindingCanBeATwinIsFoundAsGoingThroughEveryFindingFindsIt()
    {
        var onLineTen = Found("Orders.java", 10, "division-by-zero");
        var otherFamilyOnLineTen = Found("Orders.java", 10, "null-used");
        var sameFileOtherCase = Found("orders.java", 10, "division-by-zero");
        var fixOnThirty = Found("Orders.java", 20, "division-by-zero", fixStartingOn: 30);
        var noLine = Found("Orders.java", null, "division-by-zero");
        var crashThroughForty = Found("Orders.java", 99, "division-by-zero", crashedThrough: [99, 40]);
        var onLineForty = Found("Orders.java", 40, "division-by-zero");
        var otherFile = Found("Prices.java", 10, "division-by-zero");
        List<Finding> kept = [onLineTen, otherFamilyOnLineTen, sameFileOtherCase, fixOnThirty, noLine, crashThroughForty, onLineForty, otherFile];
        var byLine = new FindingsByLine(kept);

        (Finding Arriving, Finding? Twin)[] cases =
        [
            (Found("Orders.java", 10, "division-by-zero"), onLineTen),
            (Found("Orders.java", 55, "null-used", fixStartingOn: 30), fixOnThirty),
            (Found("Orders.java", null, "division-by-zero"), noLine),
            (Found("Orders.java", 40, "division-by-zero"), crashThroughForty),
            (Found("Orders.java", 77, "division-by-zero", crashedThrough: [77, 10]), onLineTen),
            (Found("Prices.java", 11, "division-by-zero"), null),
        ];

        foreach (var (arriving, twin) in cases)
        {
            Assert.Same(twin, byLine.FirstTwinOf(arriving, ProgramChecker.IsTwin));
            Assert.Same(FirstGoingThroughEvery(kept, arriving), byLine.FirstTwinOf(arriving, ProgramChecker.IsTwin));
        }

        byLine.Remove(onLineTen);
        Assert.Same(sameFileOtherCase, byLine.FirstTwinOf(Found("Orders.java", 10, "division-by-zero"), ProgramChecker.IsTwin));
    }

    /// <summary>
    /// Thousands of findings of every kind - lines, no lines, fixes, crashes - in three files, kept and taken away and
    /// added again as joining twins does: at every step the twin found by line is the one going through every finding finds.
    /// </summary>
    [Fact]
    public void ManyFindingsAddedAndJoinedGiveTheSameTwinsAsGoingThroughEvery()
    {
        var chooser = new Random(20261221);
        string[] files = ["Orders.java", "Prices.java", "orders.java"];
        string[] families = ["division-by-zero", "null-used", "index-out-of-range"];

        Finding Any() => Found(
            files[chooser.Next(files.Length)],
            chooser.Next(10) == 0 ? null : chooser.Next(1, 60),
            families[chooser.Next(families.Length)],
            chooser.Next(4) == 0 ? chooser.Next(1, 60) : null,
            chooser.Next(8) == 0 ? [chooser.Next(1, 60), chooser.Next(1, 60)] : null);

        var kept = new List<Finding>();
        var byLine = new FindingsByLine([]);
        for (var arrivals = 0; arrivals < 3_000; arrivals++)
        {
            var arriving = Any();
            var twin = byLine.FirstTwinOf(arriving, ProgramChecker.IsTwin);
            Assert.Same(FirstGoingThroughEvery(kept, arriving), twin);

            if (twin is not null)
            {
                kept.RemoveAt(kept.FindIndex(each => ReferenceEquals(each, twin)));
                byLine.Remove(twin);
            }

            kept.Add(arriving);
            byLine.Add(arriving);
        }

        Assert.True(kept.SequenceEqual(byLine.InOrder(), ReferenceEqualityComparer.Instance));
    }
}
