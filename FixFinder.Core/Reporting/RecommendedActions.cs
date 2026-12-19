using FixFinder.Core.Checking;

namespace FixFinder.Core.Reporting;

/// <summary>
/// One thing to do to a program: every finding one rule made - the same mistake wherever it is - with the findings shown
/// to follow from one of them, fixed together; with what doing it would take and give, as far as the check measured it.
/// </summary>
/// <param name="Key">What the action is known by: the rule its findings share, or the title of a finding no rule names.</param>
/// <param name="Title">The first of its findings' titles, by where it is.</param>
/// <param name="Impact">The most severe of its findings.</param>
/// <param name="Confidence">The least sure Axiom is of any of its findings - an action is no surer than its weakest part.</param>
/// <param name="Issues">Its findings, by file and line, those that follow from another last.</param>
public sealed record RecommendedAction(string Key, string Title, Severity Impact, Confidence Confidence, IReadOnlyList<Finding> Issues)
{
    /// <summary>
    /// The points of the health score fixing all of its findings would give back, if nothing else changed: the score
    /// without them less the score with them.
    /// </summary>
    public int HealthGain { get; init; }

    /// <summary>For a web page, each part of its health fixing all of its findings would raise, from what it is to what it would be.</summary>
    public IReadOnlyList<AreaGain> AreaGains { get; init; } = [];

    /// <summary>
    /// The lines the fixes of its findings change, counted from each fix's change - a line replaced is one line - over the
    /// findings whose fix is written as a change; null when none is.
    /// </summary>
    public int? LinesToChange { get; init; }

    /// <summary>How many of its findings have a fix written as a change, which <see cref="LinesToChange"/> counts.</summary>
    public int ChangesCounted { get; init; }

    /// <summary>How many of its findings are shown to follow from another of them, and go when that one is fixed.</summary>
    public int FollowingFromAnother { get; init; }

    /// <summary>The files its findings are in, in the order its findings are.</summary>
    public IReadOnlyList<string> Files =>
        [.. Issues.Select(issue => issue.InNotebook?.Notebook ?? issue.File).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>How many of its findings' fixes were run in a copy of the program and stopped the failure.</summary>
    public int FixesShownToWork => Issues.Count(issue => issue.Verified.IsVerified);

    /// <summary>How many of its findings have a fix at all.</summary>
    public int FixesWritten => Issues.Count(issue => issue.Fix is not null);

    /// <summary>
    /// How many of its findings' fixes were made in a copy and their file read again, beside a copy as it is - what
    /// <see cref="ProblemsBrought"/> and <see cref="ComplexityChanged"/> are measured over.
    /// </summary>
    public int FixesReadAgain => Issues.Count(issue => issue.FixImpact is not null);

    /// <summary>How many of the fixes read again left their file reading less well, so that nothing about them could be compared.</summary>
    public int FixesReadLessWell => Issues.Count(issue => issue.FixImpact is { ReadsLessWell: true });

    /// <summary>Whether the analyses read both copies of any fix's file, so that its functions' complexity was compared.</summary>
    public bool ComplexityCompared => Issues.Any(issue => issue.FixImpact is { ComplexityMeasured: true });

    /// <summary>
    /// The problems found with its fixes made, each in a copy read again, that were not found as the file is - each once,
    /// by its file and its line with the fix made.
    /// </summary>
    public IReadOnlyList<ProblemBroughtBy> ProblemsBrought =>
        [.. Issues
            .Where(issue => issue is { FixImpact: not null, Fix: not null })
            .SelectMany(issue => issue.FixImpact!.Brought.Select(problem => new ProblemBroughtBy(issue.Fix!.File, problem)))
            .DistinctBy(brought => (Path.GetFullPath(brought.File).ToUpperInvariant(), brought.Problem.RuleId, brought.Problem.Line))];

    /// <summary>Each function whose McCabe complexity one of its fixes changes, with the line that fix starts on - each fix once.</summary>
    public IReadOnlyList<ComplexityChangedBy> ComplexityChanged =>
        [.. Issues
            .Where(issue => issue is { FixImpact: not null, Fix: not null })
            .SelectMany(issue => issue.FixImpact!.ComplexityChanged.Select(change => (Fix: issue.Fix!, Change: change)))
            .DistinctBy(changed => (Path.GetFullPath(changed.Fix.File).ToUpperInvariant(), changed.Fix.StartLine, changed.Change))
            .Select(changed => new ComplexityChangedBy(changed.Fix.StartLine, changed.Change))];

    /// <summary>
    /// What calls the functions its findings are in, nearest first, each once - the code that relies on what its fixes
    /// change, and so the code a change there could affect.
    /// </summary>
    public IReadOnlyList<string> CalledBy => [.. Issues.SelectMany(issue => issue.CalledBy).Distinct(StringComparer.Ordinal)];

    /// <summary>Its impact in the words the window uses: an error is high, a warning medium, and a suggestion low.</summary>
    public string ImpactSaid => RecommendedActions.ImpactOf(Impact);

    /// <summary>What it would take, from the lines counted: "3 lines", or "3 lines, for 2 of its 4 findings", or not measured.</summary>
    public string EffortSaid => LinesToChange is not { } lines
        ? RecommendedActions.NotMeasured
        : ChangesCounted == Issues.Count
            ? Lines(lines)
            : $"{Lines(lines)}, for {ChangesCounted} of its {Issues.Count} findings";

    private static string Lines(int count) => count == 1 ? "1 line" : $"{count} lines";
}

/// <summary>A problem one of an action's fixes brings: the file it is in, and the problem, by its line with the fix made.</summary>
public sealed record ProblemBroughtBy(string File, ProblemBrought Problem);

/// <summary>A change one of an action's fixes makes to how complex a function is: the line the fix starts on, and the change.</summary>
public sealed record ComplexityChangedBy(int FixLine, ComplexityChange Change);

/// <summary>Turns what a check found into the actions that would fix it, the one that gives most back first.</summary>
public static class RecommendedActions
{
    /// <summary>What the window says where Axiom has nothing to count.</summary>
    public const string NotMeasured = "not measured";

    /// <summary>A severity in the words the pages use for impact.</summary>
    public static string ImpactOf(Severity severity) => severity switch
    {
        Severity.Error => "High",
        Severity.Warning => "Medium",
        _ => "Low",
    };

    /// <summary>
    /// The actions that would fix these findings: one for each rule they were made by, each finding shown to follow from
    /// another found put with that one's action. Ordered by the health they give back, then by how severe they are, then
    /// by how many findings they fix, then by where the first of them is.
    /// </summary>
    /// <param name="chosenFile">The file checked, which says which parts of health a check measures - see <see cref="HealthScore.AreasMeasured"/>.</param>
    public static IReadOnlyList<RecommendedAction> Of(IReadOnlyList<Finding> findings, string? chosenFile = null)
    {
        if (findings.Count == 0) return [];

        var byId = findings.GroupBy(finding => finding.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        // A finding that follows from another found is fixed by fixing that one: it is part of that one's action.
        Finding FixedWith(Finding finding)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var cause = finding;
            while (cause.CausedBy is { } relation && byId.TryGetValue(relation.RootId, out var root) && seen.Add(root.Id)) cause = root;
            return cause;
        }

        var healthNow = HealthScore.Of(findings, chosenFile);

        return findings
            .GroupBy(finding => KeyOf(FixedWith(finding)), StringComparer.Ordinal)
            .Select(group =>
            {
                var issues = group
                    .OrderBy(issue => ReferenceEquals(FixedWith(issue), issue) ? 0 : 1)
                    .ThenBy(issue => issue.InNotebook?.Notebook ?? issue.File, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(issue => issue.Line ?? 0)
                    .ToList();
                var changes = issues.Where(issue => issue.Change is not null).Select(issue => issue.Change!).ToList();
                var inThisAction = new HashSet<Finding>(issues, ReferenceEqualityComparer.Instance);
                var others = findings.Where(finding => !inThisAction.Contains(finding)).ToList();

                return new RecommendedAction(
                    group.Key,
                    issues[0].Title,
                    issues.Min(issue => issue.Severity),
                    issues.Max(issue => issue.Confidence),
                    issues)
                {
                    HealthGain = HealthScore.Of(others, chosenFile).Score - healthNow.Score,
                    AreaGains = GainsOf(healthNow, HealthScore.Of(others, chosenFile)),
                    LinesToChange = changes.Count == 0 ? null : changes.Sum(change => Math.Max(change.RemovedCount, change.AddedCount)),
                    ChangesCounted = changes.Count,
                    FollowingFromAnother = issues.Count(issue => !ReferenceEquals(FixedWith(issue), issue)),
                };
            })
            .OrderByDescending(action => action.HealthGain)
            .ThenBy(action => action.Impact)
            .ThenByDescending(action => action.Issues.Count)
            .ThenBy(action => action.Issues[0].InNotebook?.Notebook ?? action.Issues[0].File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(action => action.Issues[0].Line ?? 0)
            .ToList();
    }

    /// <summary>The parts of a page's health that would rise from one health to another.</summary>
    private static IReadOnlyList<AreaGain> GainsOf(HealthScore.Health now, HealthScore.Health after) =>
        [.. now.Areas.Join(after.Areas, area => area.Area, area => area.Area, (before, then) => new AreaGain(before.Area, before.Health.Score, then.Health.Score))
            .Where(gain => gain.After > gain.Now)];

    /// <summary>What a finding's action is known by: its rule, or its title when no rule made it.</summary>
    private static string KeyOf(Finding finding) => finding.RuleId is { Length: > 0 } rule ? rule : finding.Title;
}
