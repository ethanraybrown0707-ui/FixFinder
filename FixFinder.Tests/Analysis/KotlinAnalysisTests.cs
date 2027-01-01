using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using Xunit.Abstractions;

namespace FixFinder.Tests;

/// <summary>
/// Kotlin programs read by Axiom's own reader and followed value by value: the wrong one of each pair draws exactly what its lines are
/// marked with, and the right one nothing. <see cref="KotlinLiveTests"/> runs the same programs and sees each do what it is marked as doing.
/// </summary>
public class KotlinAnalysisTests(ITestOutputHelper output)
{
    public static TheoryData<string> Pairs => KotlinSamples.Names("Followed");

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task OnlyWhatIsMarkedIsFound(string name)
    {
        foreach (var kind in new[] { "wrong", "right" })
        {
            var file = KotlinSamples.FileOf("Followed", name, kind);
            var program = await KotlinFrontend.ReadAsync([file]);
            Assert.Empty(program.Problems);

            var findings = AbstractChecks.Run(program, new SourceText()).OrderBy(finding => finding.Span.Line).ToList();
            foreach (var finding in findings) output.WriteLine($"{kind} line {finding.Span.Line}: {finding.CheckId}: {finding.Message}");

            Assert.Equal(KotlinSamples.MarkedIn(file).Select(mark => $"{mark.Check} at {mark.Line}"), findings.Select(finding => $"{finding.CheckId["analysis-".Length..]} at {finding.Span.Line}"));
        }
    }

    [Fact]
    public void EveryWrongProgramIsMarkedAndNoRightOneIs()
    {
        foreach (var name in KotlinSamples.NamesIn("Followed"))
        {
            Assert.NotEmpty(KotlinSamples.MarkedIn(KotlinSamples.FileOf("Followed", name, "wrong")));
            Assert.Empty(KotlinSamples.MarkedIn(KotlinSamples.FileOf("Followed", name, "right")));
        }
    }
}
