using FixFinder.Core.Benchmarking.GroundTruth;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Benchmarking.Matching;
using FixFinder.Core.Benchmarking.Metrics;
using FixFinder.Core.Benchmarking.Reporting;
using Xunit;

namespace FixFinder.Tests.Benchmarking;

/// <summary>Reading an answer key, pairing findings with it and the numbers worked out from the pairs - each on hand-made data.</summary>
public sealed class BenchmarkScoringTests
{
    private static readonly BenchmarkManifest Manifest = new("test", "Test")
    {
        Sources = [new BenchmarkSource("app.py")],
        LineTolerance = 2,
        Families =
        [
            new DefectFamily("division by zero") { AcceptedRules = ["analysis-division-by-zero"] },
            new DefectFamily("off by one") { AcceptedRules = ["logic-off-by-one*"], Class = TruthClass.Heuristic },
        ],
    };

    private static ExpectedDefect Defect(string id, int line, string defect = "division by zero") =>
        new(id, "app.py", line, defect, "HIGH", null, null, Manifest.FamilyOf(defect)?.Class ?? TruthClass.Heuristic, Manifest.FamilyOf(defect)?.AcceptedRules ?? [], "");

    private static BenchmarkFinding Finding(string id, int line, string rule = "analysis-division-by-zero", string file = "app.py") =>
        new(id, file, line, rule, rule, "Error", "Likely", null, false);

    /// <summary>
    /// Pairing goes line by line, so 20,000 mistakes - a billion-line key has 100,000 - are paired as a handful are: each
    /// with the finding on its own line, or the one beside it, and a finding far from any mistake left over.
    /// </summary>
    [Fact]
    public void ManyMistakesArePairedAsAFewAre()
    {
        const int mistakes = 20_000;
        var defects = Enumerable.Range(0, mistakes).Select(index => Defect($"d{index}", 10 + index * 10)).ToList();
        var findings = Enumerable.Range(0, mistakes).Select(index => Finding($"f{index}", 10 + index * 10 + index % 2))
            .Append(Finding("far", 5)).ToList();

        var outcome = FindingMatcher.Match(defects, findings, Manifest);

        Assert.Equal(mistakes, outcome.Matches.Count);
        Assert.All(outcome.Matches, match => Assert.Equal(int.Parse(match.DefectId[1..]) % 2 == 0 ? MatchStage.Exact : MatchStage.Nearby, match.Stage));
        Assert.All(outcome.Matches, match => Assert.Equal(match.DefectId[1..], match.FindingId[1..]));
        Assert.Equal("far", Assert.Single(outcome.Unmatched).Finding.Id);
    }

    /// <summary>
    /// The lines a key names are picked from a file as it streams past: each line asked for holds its own text, every other
    /// line up to the last asked for reads as empty, and nothing past that last line is read.
    /// </summary>
    [Fact]
    public async Task OnlyTheLinesAKeyNamesAreKept()
    {
        var path = Path.Combine(Path.GetTempPath(), $"axiom-picked-{Guid.NewGuid():N}.txt");
        await File.WriteAllLinesAsync(path, Enumerable.Range(1, 10).Select(line => $"line {line}"));
        try
        {
            var picked = await PickedLines.ReadAsync(path, new HashSet<int> { 2, 5 }, CancellationToken.None);

            Assert.Equal(5, picked.Count);
            Assert.Equal("line 2", picked[1]);
            Assert.Equal("line 5", picked[4]);
            Assert.Equal("", picked[2]);
            Assert.Equal(["line 2", "line 5"], picked);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ACsvCellInQuotesKeepsItsCommasQuotesAndLineBreaks()
    {
        var rows = Csv.Rows("a,b,c\n1,\"x, \"\"y\"\"\",\"two\nlines\"\r\n2,,last");

        Assert.Equal(3, rows.Count);
        Assert.Equal(["1", "x, \"y\"", "two\nlines"], rows[1]);
        Assert.Equal(["2", "", "last"], rows[2]);
    }

    [Fact]
    public void AnAnswerKeyIsReadWithEachMistakesFamily()
    {
        var path = Path.Combine(Path.GetTempPath(), $"axiom-key-{Guid.NewGuid():N}.csv");
        File.WriteAllText(path, "case_id,severity,defect,line_near,injected_statement,note\n0,HIGH,division by zero,12,x = 1 / 0,seeded\n1,LOW,unknown kind,30,,\n2,LOW,off by one,oops,,\n");
        try
        {
            var key = AnswerKey.ReadCsv(path, Manifest);

            Assert.Equal(2, key.Defects.Count);
            Assert.Equal(("0", "app.py", 12, TruthClass.Provable), (key.Defects[0].Id, key.Defects[0].File, key.Defects[0].Line, key.Defects[0].Class));
            Assert.Equal(["analysis-division-by-zero"], key.Defects[0].AcceptedRules);
            Assert.Empty(key.Defects[1].AcceptedRules);
            Assert.Contains(key.Problems, problem => problem.Contains("\"unknown kind\" has no family", StringComparison.Ordinal));
            Assert.Contains(key.Problems, problem => problem.StartsWith("row 4:", StringComparison.Ordinal));
            Assert.Equal(64, key.Hash.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheKeyIsCheckedAgainstTheCodeItSaysWasPutThere()
    {
        var key = new AnswerKey([
            Defect("on", 2) with { Statement = "x = 1 / 0" },
            Defect("near", 4) with { Statement = "y = 2 / 0" },
            Defect("absent", 9) with { Statement = "z = 3 / 0" },
        ], "", []);
        string[] lines = ["a = 1", "x = 1/0", "b = 2", "c = 3", "    y = 2 / 0", "", "", "", ""];

        var check = key.CheckAgainst(_ => lines, tolerance: 1);

        Assert.Equal((3, 1, 1), (check.Checked, check.AtTheLine, check.Nearby));
        Assert.Equal(["absent"], check.NotFound);
    }

    [Fact]
    public void AFindingAloneOnTheMistakesLineIsPairedExactly()
    {
        var outcome = FindingMatcher.Match([Defect("d1", 10)], [Finding("f1", 10)], Manifest);

        var match = Assert.Single(outcome.Matches);
        Assert.Equal((MatchStage.Exact, "f1"), (match.Stage, match.FindingId));
        Assert.Empty(outcome.Missed);
        Assert.Empty(outcome.Unmatched);
    }

    [Fact]
    public void AFindingWithinTheToleranceIsPairedNearby()
    {
        var outcome = FindingMatcher.Match([Defect("d1", 10)], [Finding("f1", 12)], Manifest);

        Assert.Equal(MatchStage.Nearby, Assert.Single(outcome.Matches).Stage);
    }

    [Fact]
    public void AFindingPastTheToleranceIsNotPaired()
    {
        var outcome = FindingMatcher.Match([Defect("d1", 10)], [Finding("f1", 13)], Manifest);

        Assert.Empty(outcome.Matches);
        Assert.Single(outcome.Missed);
        Assert.Equal(UnmatchedVerdict.NeedsReview, Assert.Single(outcome.Unmatched).Verdict);
    }

    [Fact]
    public void AFindingOfAnotherKindAtThePlaceIsPairedByPlaceOnly()
    {
        var outcome = FindingMatcher.Match([Defect("d1", 10)], [Finding("f1", 10, "analysis-null-used")], Manifest);

        Assert.Equal(MatchStage.PlaceOnly, Assert.Single(outcome.Matches).Stage);
    }

    [Fact]
    public void ARuleEndingInAStarAcceptsEveryRuleStartingSo()
    {
        Assert.True(FindingMatcher.Accepts(["logic-off-by-one*"], "logic-off-by-one-length"));
        Assert.False(FindingMatcher.Accepts(["logic-off-by-one*"], "logic-off-by-two"));
        Assert.True(FindingMatcher.Accepts(["*"], "anything"));
    }

    [Fact]
    public void ASecondFindingOfTheRightKindIsADuplicateNotAFalsePositive()
    {
        var outcome = FindingMatcher.Match([Defect("d1", 10)], [Finding("f1", 10), Finding("f2", 11)], Manifest);

        Assert.Equal("f1", Assert.Single(outcome.Matches).FindingId);
        var duplicate = Assert.Single(outcome.Unmatched);
        Assert.Equal((UnmatchedVerdict.Duplicate, "f2"), (duplicate.Verdict, duplicate.Finding.Id));
    }

    [Fact]
    public void TwoMistakesAndTwoFindingsArePairedSoTheMostIsFound()
    {
        // f1 is nearest d2 but is the only finding near d1; pairing f1 with d2 first would leave d1 missed.
        var outcome = FindingMatcher.Match([Defect("d1", 10), Defect("d2", 12)], [Finding("f1", 11), Finding("f2", 13)], Manifest);

        Assert.Equal([("d1", "f1"), ("d2", "f2")], outcome.Matches.Select(match => (match.DefectId, match.FindingId)));
    }

    [Fact]
    public void AFindingInAnotherFileIsNotPaired()
    {
        var outcome = FindingMatcher.Match([Defect("d1", 10)], [Finding("f1", 10, file: "other.py")], Manifest);

        Assert.Empty(outcome.Matches);
    }

    [Fact]
    public void AReviewedFindingIsTakenAsItWasDecided()
    {
        var reviewed = Manifest with { Reviewed = [new ReviewedFinding("app.py", 40, "*", ReviewVerdict.FalsePositive, "the divisor is checked above")] };

        var outcome = FindingMatcher.Match([], [Finding("f1", 40)], reviewed);

        var unmatched = Assert.Single(outcome.Unmatched);
        Assert.Equal(UnmatchedVerdict.FalsePositive, unmatched.Verdict);
        Assert.Equal("reviewed: the divisor is checked above", unmatched.Why);
    }

    [Fact]
    public void EveryFindingOnAProgramKnownCorrectIsAFalsePositive()
    {
        var outcome = FindingMatcher.Match([], [Finding("f1", 3), Finding("f2", 9)], Manifest with { ExpectNoDefects = true });

        Assert.All(outcome.Unmatched, unmatched => Assert.Equal(UnmatchedVerdict.FalsePositive, unmatched.Verdict));
    }

    [Fact]
    public void TheHungarianMethodFindsTheHeaviestPairingAsTryingEveryOneWould()
    {
        var random = new Random(7);
        for (var trial = 0; trial < 400; trial++)
        {
            var rows = random.Next(1, 6);
            var columns = random.Next(1, 6);
            var weights = new double[rows, columns];
            for (var row = 0; row < rows; row++)
                for (var column = 0; column < columns; column++)
                    weights[row, column] = random.Next(3) == 0 ? 0 : Math.Round(random.NextDouble() * 3, 2);

            var pairs = Hungarian.MostWeight(weights);

            Assert.Equal(pairs.Count, pairs.Select(pair => pair.Row).Distinct().Count());
            Assert.Equal(pairs.Count, pairs.Select(pair => pair.Column).Distinct().Count());
            Assert.Equal(Heaviest(weights), pairs.Sum(pair => weights[pair.Row, pair.Column]), 6);
        }
    }

    /// <summary>The heaviest pairing by trying every one: each row given each column not yet used, or none.</summary>
    private static double Heaviest(double[,] weights)
    {
        var rows = weights.GetLength(0);
        var columns = weights.GetLength(1);
        double Best(int row, int usedColumns)
        {
            if (row == rows) return 0;
            var best = Best(row + 1, usedColumns);
            for (var column = 0; column < columns; column++)
                if ((usedColumns & (1 << column)) == 0) best = Math.Max(best, weights[row, column] + Best(row + 1, usedColumns | (1 << column)));
            return best;
        }

        return Best(0, 0);
    }

    [Fact]
    public void TheScoreCountsOnlyTheRightKindAsFoundAndLeavesUnreviewedFindingsOutOfPrecision()
    {
        var defects = new[] { Defect("d1", 10), Defect("d2", 20), Defect("d3", 30), Defect("d4", 40, "off by one") };
        var findings = new[] { Finding("f1", 10), Finding("f2", 21), Finding("f3", 30, "analysis-null-used"), Finding("f4", 80) };
        var outcome = FindingMatcher.Match(defects, findings, Manifest);

        var score = BenchmarkScoring.Score(defects, outcome);

        Assert.Equal((4, 2, 1, 1), (score.Expected, score.Found, score.PlaceOnly, score.Missed));
        Assert.Equal(1, score.NeedsReview);
        Assert.Equal(0.5, score.StrictRecall);
        Assert.Equal(0.75, score.PlaceRecall);
        Assert.Equal(1.0, score.ValidatedPrecision);
        Assert.Equal(0.5, score.LeastPrecision);
        Assert.Equal(0.5, score.ExactLineShare);
        Assert.Equal(0.5, score.MeanLineDistance);
        Assert.Equal(2.0 / 3, score.CategoryAccuracy!.Value, 6);
        var byKind = score.ByDefect.ToDictionary(group => group.Group);
        Assert.Equal((3, 2, 1, 0), (byKind["division by zero"].Expected, byKind["division by zero"].Found, byKind["division by zero"].PlaceOnly, byKind["division by zero"].Missed));
        Assert.Equal(1, byKind["off by one"].Missed);
    }

    [Fact]
    public void ActionsAreMeasuredApartFromTheMistakesFound()
    {
        var defects = new[] { Defect("d1", 10), Defect("d2", 20), Defect("d3", 30, "off by one") };
        var findings = new[] { Finding("f1", 10), Finding("f2", 20), Finding("f3", 30, "logic-off-by-one-length") };
        var outcome = FindingMatcher.Match(defects, findings, Manifest);
        BenchmarkAction[] actions = [new("app.py", "Guard the divisions", ["f1", "f2"]), new("app.py", "Mixed", ["f3", "f1"])];

        var score = BenchmarkScoring.Actions(actions, outcome, findings.Length);

        Assert.Equal((3, 2, 3), (score.Findings, score.Actions, score.DefectsCovered));
        Assert.Equal(1, score.ActionsMixingKinds);
        Assert.Equal(1, score.DefectsSplitAcrossActions);
    }

    [Fact]
    public void TheFirstChangedLineIsWhereTheCorrectionStarts()
    {
        Assert.Equal(2, LineDiff.FirstChangedLine(["a", "b", "c"], ["a", "B", "c"]));
        Assert.Equal(3, LineDiff.FirstChangedLine(["a", "b", "c"], ["a", "b"]));
        Assert.Equal(2, LineDiff.FirstChangedLine(["a", "b"], ["a", "b", "c"]));
        Assert.Null(LineDiff.FirstChangedLine(["a", "b  "], ["a", "b"]));
    }

    [Fact]
    public void MutantsAreTheSameForTheSameSeedAndNeverInATextOrAComment()
    {
        string[] lines = ["def f(a, b):", "    # a < b here", "    if a < b and b > 0:", "        return \"a < b\"", "    return a + b"];

        var first = MutationGenerator.Of("f.py", lines, 10, seed: 3);
        var again = MutationGenerator.Of("f.py", lines, 10, seed: 3);

        Assert.Equal(first.Select(mutant => (mutant.Line, mutant.After)), again.Select(mutant => (mutant.Line, mutant.After)));
        Assert.DoesNotContain(first, mutant => mutant.Line is 2 or 4);
        Assert.All(first, mutant => Assert.NotEqual(mutant.Before, mutant.After));
        Assert.Equal(first.Count, first.Select(mutant => mutant.Line).Distinct().Count());
    }

    [Fact]
    public void ANumberThatIsOnlyDataIsNeverChanged()
    {
        string[] lines = ["marks = [72, 58, 64]", "print(perimeter(3, 4))", "if mark >= 40:", "    total = total + 1"];

        var mutants = MutationGenerator.Of("m.py", lines, 20, seed: 1).Where(mutant => mutant.Operator.StartsWith("constant", StringComparison.Ordinal)).ToList();

        Assert.DoesNotContain(mutants, mutant => mutant.Line is 1 or 2);
    }

    private static BenchmarkResult Result(double recall, int falsePositives, string[] found, double seconds = 10) => new()
    {
        DatasetId = "test", Title = "Test", AnswerKeyHash = "key",
        Environment = new BenchmarkEnvironment("6.5.0", ".NET", "Windows", 4, null, 1, [], DateTime.UtcNow, FixFinder.Core.Checking.CheckDepth.Quick,
            FixFinder.Core.Analysis.ResourceBudgets.LargeFileBudget.Default),
        Score = new BenchmarkScore(4, found.Length, 0, 4 - found.Length, 0, falsePositives, 0, 0, recall, recall, 1, 1, 1, 1, null, null, null, [], [], [], []),
        Matches = [.. found.Select(id => new DefectMatch(id, "kind", "app.py", 1, $"f{id}", "rule", 1, MatchStage.Exact, "", TruthClass.Provable, ""))],
        Fixes = new FixScore(0, 0, 0, 0, 0, 0, 0, []),
        Actions = new ActionScore(0, 0, 0, 0, 0),
        Seconds = seconds,
    };

    [Fact]
    public void AComparisonNamesTheMistakesFoundAndMissedSince()
    {
        var before = Result(0.5, 0, ["1", "2"]);
        var now = Result(0.5, 0, ["2", "3"]);

        var comparison = now.ComparedWith(before)!;

        Assert.Equal(["3"], comparison.NewlyFound);
        Assert.Equal(["1"], comparison.NewlyMissed);
        Assert.Null(now.ComparedWith(before with { AnswerKeyHash = "another key" }));
    }

    [Fact]
    public void TheGateFailsOnAFallInRecallOrTooManyFalsePositives()
    {
        var before = Result(0.75, 0, ["1", "2", "3"]);
        var now = Result(0.5, 2, ["1", "2"]);
        now = now with { Comparison = now.ComparedWith(before) };

        var gate = now.Checked(new BenchmarkGate { LeastStrictRecall = 0.5, MostValidatedFalsePositives = 0, MostRecallDrop = 0, MostSeconds = 60 });

        Assert.False(gate.Passed);
        Assert.Equal(2, gate.Failed.Count);
        Assert.Contains(gate.Failed, failed => failed.Contains("missed now: 3", StringComparison.Ordinal));
        Assert.Contains(gate.Met, met => met.StartsWith("recall 50%", StringComparison.Ordinal));
    }
}
