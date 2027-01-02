using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Swift programs read by Axiom's own reader and followed value by value: the wrong one of each pair draws exactly what its lines are
/// marked with, and the right one nothing. <see cref="SwiftLiveTests"/> runs the same programs and sees each do what it is marked as doing.
/// </summary>
public class SwiftAnalysisTests(ITestOutputHelper output)
{
    public static TheoryData<string> Pairs => SwiftSamples.Names("Followed");

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task OnlyWhatIsMarkedIsFound(string name)
    {
        foreach (var kind in new[] { "wrong", "right" })
        {
            var file = SwiftSamples.FileOf("Followed", name, kind);
            var program = await SwiftFrontend.ReadAsync([file]);
            Assert.Empty(program.Problems);

            var findings = AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line).ToList();
            foreach (var finding in findings) output.WriteLine($"{kind} line {finding.Span.Line}: {finding.CheckId}: {finding.Message}");

            Assert.Equal(SwiftSamples.MarkedIn(file).Select(mark => $"{mark.Check} at {mark.Line}"), findings.Select(finding => $"{finding.CheckId["analysis-".Length..]} at {finding.Span.Line}"));
        }
    }

    [Fact]
    public void EveryWrongProgramIsMarkedAndNoRightOneIs()
    {
        foreach (var name in SwiftSamples.NamesIn("Followed"))
        {
            Assert.NotEmpty(SwiftSamples.MarkedIn(SwiftSamples.FileOf("Followed", name, "wrong")));
            Assert.Empty(SwiftSamples.MarkedIn(SwiftSamples.FileOf("Followed", name, "right")));
        }
    }
}
