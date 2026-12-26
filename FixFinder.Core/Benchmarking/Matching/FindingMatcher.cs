using FixFinder.Core.Benchmarking.GroundTruth;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Benchmarking.Reporting;

namespace FixFinder.Core.Benchmarking.Matching;

/// <summary>What pairing the findings with the known mistakes came to: the pairs, the mistakes left, and the findings left with what each is taken as.</summary>
public sealed record MatchOutcome(IReadOnlyList<DefectMatch> Matches, IReadOnlyList<ExpectedDefect> Missed, IReadOnlyList<UnmatchedFinding> Unmatched);

/// <summary>
/// Pairs each known mistake with at most one finding, and each finding with at most one mistake, in three stages: first a
/// finding alone on a mistake's own line, of a check that counts as finding its kind; then the rest by the pairing that
/// is worth the most in all - a maximum-weight bipartite matching, by the Hungarian method - where a check of the right
/// kind is worth more than one of another, and a nearer line more than a farther; what is left is unmatched. A finding of
/// the right kind beside a mistake already paired is a duplicate, never a false positive.
/// </summary>
public static class FindingMatcher
{
    public static MatchOutcome Match(IReadOnlyList<ExpectedDefect> defects, IReadOnlyList<BenchmarkFinding> findings, BenchmarkManifest manifest)
    {
        var tolerance = manifest.LineTolerance;
        var edges = new List<(int Defect, int Finding, double Weight, bool Accepted, int Distance)>();

        // The findings by their lines, so each mistake is weighed against those within the tolerance of it alone - not every
        // finding of a run, which for 100,000 mistakes and as many findings would be ten billion pairs.
        var findingsAtLine = new Dictionary<int, List<int>>();
        for (var findingIndex = 0; findingIndex < findings.Count; findingIndex++)
        {
            if (findings[findingIndex].Line is not { } line) continue;
            if (!findingsAtLine.TryGetValue(line, out var atTheLine)) findingsAtLine[line] = atTheLine = [];
            atTheLine.Add(findingIndex);
        }

        for (var defectIndex = 0; defectIndex < defects.Count; defectIndex++)
        {
            var defect = defects[defectIndex];
            var near = new List<int>();
            for (var line = defect.Line - tolerance; line <= defect.Line + tolerance; line++)
                if (findingsAtLine.TryGetValue(line, out var atTheLine)) near.AddRange(atTheLine);
            near.Sort();

            foreach (var findingIndex in near)
            {
                var finding = findings[findingIndex];
                if (!SameFile(defect.File, finding.File)) continue;

                var distance = Math.Abs(finding.Line!.Value - defect.Line);
                var accepted = Accepts(defect.AcceptedRules, finding.Rule);
                edges.Add((defectIndex, findingIndex, (accepted ? 2.0 : 1.0) + 1.0 - (double)distance / (tolerance + 1), accepted, distance));
            }
        }

        var findingOfDefect = new int[defects.Count];
        var defectOfFinding = new int[findings.Count];
        Array.Fill(findingOfDefect, -1);
        Array.Fill(defectOfFinding, -1);
        var stageOf = new Dictionary<int, MatchStage>();

        // Stage one: a mistake with exactly one finding on its own line of an accepted check, that finding on no other
        // mistake's line - paired outright, as no weighing could pair them otherwise.
        var exactOnTheDefect = new Dictionary<int, int>();
        var exactOfTheFinding = new Dictionary<int, int>();
        foreach (var edge in edges.Where(edge => edge.Accepted && edge.Distance == 0))
        {
            exactOnTheDefect[edge.Defect] = exactOnTheDefect.GetValueOrDefault(edge.Defect) + 1;
            exactOfTheFinding[edge.Finding] = exactOfTheFinding.GetValueOrDefault(edge.Finding) + 1;
        }

        foreach (var edge in edges.Where(edge => edge.Accepted && edge.Distance == 0))
        {
            if (exactOnTheDefect[edge.Defect] != 1 || exactOfTheFinding[edge.Finding] != 1) continue;
            findingOfDefect[edge.Defect] = edge.Finding;
            defectOfFinding[edge.Finding] = edge.Defect;
            stageOf[edge.Defect] = MatchStage.Exact;
        }

        // Stages two and three: the rest weighed together, a group of mistakes and findings that touch at a time.
        var open = edges.Where(edge => findingOfDefect[edge.Defect] < 0 && defectOfFinding[edge.Finding] < 0).ToList();
        foreach (var group in Groups(open))
        {
            var groupDefects = group.Select(edge => edge.Defect).Distinct().Order().ToList();
            var groupFindings = group.Select(edge => edge.Finding).Distinct().Order().ToList();
            var rowOf = groupDefects.Select((defect, row) => (defect, row)).ToDictionary(entry => entry.defect, entry => entry.row);
            var columnOf = groupFindings.Select((finding, column) => (finding, column)).ToDictionary(entry => entry.finding, entry => entry.column);
            var weights = new double[groupDefects.Count, groupFindings.Count];
            foreach (var edge in group) weights[rowOf[edge.Defect], columnOf[edge.Finding]] = edge.Weight;

            foreach (var (row, column) in Hungarian.MostWeight(weights))
            {
                if (weights[row, column] <= 0) continue;
                var edge = group.First(each => each.Defect == groupDefects[row] && each.Finding == groupFindings[column]);
                findingOfDefect[edge.Defect] = edge.Finding;
                defectOfFinding[edge.Finding] = edge.Defect;
                stageOf[edge.Defect] = !edge.Accepted ? MatchStage.PlaceOnly : edge.Distance == 0 ? MatchStage.Exact : MatchStage.Nearby;
            }
        }

        var matches = new List<DefectMatch>();
        var missed = new List<ExpectedDefect>();
        for (var defectIndex = 0; defectIndex < defects.Count; defectIndex++)
        {
            var defect = defects[defectIndex];
            if (findingOfDefect[defectIndex] is var findingIndex and >= 0)
            {
                var finding = findings[findingIndex];
                matches.Add(new DefectMatch(defect.Id, defect.Defect, defect.File, defect.Line, finding.Id, finding.Rule, finding.Line ?? 0, stageOf[defectIndex],
                    defect.Severity, defect.Class, defect.Category));
            }
            else missed.Add(defect);
        }

        var unmatched = new List<UnmatchedFinding>();
        var edgesOfFinding = edges.ToLookup(edge => edge.Finding);
        for (var findingIndex = 0; findingIndex < findings.Count; findingIndex++)
        {
            if (defectOfFinding[findingIndex] >= 0) continue;
            unmatched.Add(Verdict(findings[findingIndex], edgesOfFinding[findingIndex], findingOfDefect, defects, manifest));
        }

        return new MatchOutcome(matches, missed, unmatched);
    }

    /// <summary>
    /// What a finding left over is taken as: a duplicate when it is of an accepted check beside a mistake already paired;
    /// otherwise what a person decided about it; otherwise a false positive when the programs are known correct; else it
    /// needs review.
    /// </summary>
    private static UnmatchedFinding Verdict(BenchmarkFinding finding, IEnumerable<(int Defect, int Finding, double Weight, bool Accepted, int Distance)> edgesOfTheFinding,
        int[] findingOfDefect, IReadOnlyList<ExpectedDefect> defects, BenchmarkManifest manifest)
    {
        // Only an accepted edge can match, so an empty answer - the default, not accepted - says there was none.
        var besidePaired = edgesOfTheFinding.FirstOrDefault(edge => edge.Accepted && findingOfDefect[edge.Defect] >= 0);
        if (besidePaired.Accepted)
            return new UnmatchedFinding(finding, UnmatchedVerdict.Duplicate, $"another finding about {defects[besidePaired.Defect].Id}, already paired");

        var reviewed = manifest.Reviewed.FirstOrDefault(review => SameFile(review.File, finding.File) && review.Line == finding.Line &&
                                                                  (review.Rule == "*" || string.Equals(review.Rule, finding.Rule, StringComparison.OrdinalIgnoreCase)));
        if (reviewed is not null)
            return new UnmatchedFinding(finding, reviewed.Verdict == ReviewVerdict.FalsePositive ? UnmatchedVerdict.FalsePositive : UnmatchedVerdict.RealButNotInTheKey,
                $"reviewed: {reviewed.Why}");

        return manifest.ExpectNoDefects
            ? new UnmatchedFinding(finding, UnmatchedVerdict.FalsePositive, "the program is known to be correct")
            : new UnmatchedFinding(finding, UnmatchedVerdict.NeedsReview, "no known mistake within the line tolerance, and nobody has reviewed it");
    }

    /// <summary>Whether a rule id is one of those accepted: named exactly, matched by a trailing *, or any rule for * alone.</summary>
    public static bool Accepts(IReadOnlyList<string> acceptedRules, string rule) =>
        acceptedRules.Any(accepted => accepted == "*" ||
                                      (accepted.EndsWith('*') && rule.StartsWith(accepted[..^1], StringComparison.OrdinalIgnoreCase)) ||
                                      string.Equals(accepted, rule, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether two dataset paths are the same file: compared from the end, so a path and its file name alone agree.</summary>
    public static bool SameFile(string first, string second)
    {
        var one = AnswerKey.Normalised(first);
        var other = AnswerKey.Normalised(second);
        return string.Equals(one, other, StringComparison.OrdinalIgnoreCase) ||
               one.EndsWith("/" + other, StringComparison.OrdinalIgnoreCase) || other.EndsWith("/" + one, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The edges split into groups no edge joins, so each is weighed on its own - a handful of rows, not every mistake by every finding.</summary>
    private static IEnumerable<List<(int Defect, int Finding, double Weight, bool Accepted, int Distance)>> Groups(
        List<(int Defect, int Finding, double Weight, bool Accepted, int Distance)> edges)
    {
        var groupOfDefect = new Dictionary<int, int>();
        var groupOfFinding = new Dictionary<int, int>();
        var parent = new List<int>();
        int Root(int group) => parent[group] == group ? group : parent[group] = Root(parent[group]);

        foreach (var edge in edges)
        {
            var hasDefect = groupOfDefect.TryGetValue(edge.Defect, out var defectGroup);
            var hasFinding = groupOfFinding.TryGetValue(edge.Finding, out var findingGroup);
            if (!hasDefect && !hasFinding)
            {
                parent.Add(parent.Count);
                groupOfDefect[edge.Defect] = groupOfFinding[edge.Finding] = parent.Count - 1;
            }
            else if (hasDefect && !hasFinding) groupOfFinding[edge.Finding] = defectGroup;
            else if (!hasDefect) groupOfDefect[edge.Defect] = findingGroup;
            else parent[Root(defectGroup)] = Root(findingGroup);
        }

        return edges.GroupBy(edge => Root(groupOfDefect[edge.Defect])).Select(group => group.ToList());
    }
}

/// <summary>The Hungarian method: the pairing of rows with columns, each used at most once, whose weights add up to the most.</summary>
public static class Hungarian
{
    /// <summary>The pairs of the heaviest pairing; a pair of weight 0 means the row is in effect left unpaired.</summary>
    public static IReadOnlyList<(int Row, int Column)> MostWeight(double[,] weights)
    {
        var rows = weights.GetLength(0);
        var columns = weights.GetLength(1);
        var transposed = rows > columns;
        var size = (Rows: transposed ? columns : rows, Columns: transposed ? rows : columns);
        var most = 0.0;
        foreach (var weight in weights) most = Math.Max(most, weight);

        // As a least-cost assignment of every row of the smaller side: cost = most - weight, rows 1-based as the method is written.
        double Cost(int row, int column) => most - (transposed ? weights[column - 1, row - 1] : weights[row - 1, column - 1]);
        var rowPotential = new double[size.Rows + 1];
        var columnPotential = new double[size.Columns + 1];
        var rowOfColumn = new int[size.Columns + 1];
        var way = new int[size.Columns + 1];
        for (var row = 1; row <= size.Rows; row++)
        {
            rowOfColumn[0] = row;
            var column0 = 0;
            var least = new double[size.Columns + 1];
            var used = new bool[size.Columns + 1];
            Array.Fill(least, double.PositiveInfinity);
            do
            {
                used[column0] = true;
                var row0 = rowOfColumn[column0];
                var delta = double.PositiveInfinity;
                var column1 = 0;
                for (var column = 1; column <= size.Columns; column++)
                {
                    if (used[column]) continue;
                    var reduced = Cost(row0, column) - rowPotential[row0] - columnPotential[column];
                    if (reduced < least[column])
                    {
                        least[column] = reduced;
                        way[column] = column0;
                    }

                    if (least[column] < delta)
                    {
                        delta = least[column];
                        column1 = column;
                    }
                }

                for (var column = 0; column <= size.Columns; column++)
                {
                    if (used[column])
                    {
                        rowPotential[rowOfColumn[column]] += delta;
                        columnPotential[column] -= delta;
                    }
                    else least[column] -= delta;
                }

                column0 = column1;
            }
            while (rowOfColumn[column0] != 0);

            do
            {
                var column1 = way[column0];
                rowOfColumn[column0] = rowOfColumn[column1];
                column0 = column1;
            }
            while (column0 != 0);
        }

        var pairs = new List<(int Row, int Column)>();
        for (var column = 1; column <= size.Columns; column++)
        {
            if (rowOfColumn[column] == 0) continue;
            pairs.Add(transposed ? (column - 1, rowOfColumn[column] - 1) : (rowOfColumn[column] - 1, column - 1));
        }

        return pairs;
    }
}
