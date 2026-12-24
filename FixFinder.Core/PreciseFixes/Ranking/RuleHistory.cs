using System.Text.Json;
using FixFinder.Core.Engine;

namespace FixFinder.Core.PreciseFixes.Ranking;

/// <summary>How one rule's fixes did in the checks made on this computer: how many were tried, and how many passed or were rejected.</summary>
public sealed record RuleRecord(string RuleId, int Tried, int Passed, int Rejected)
{
    /// <summary>The share of its tried fixes that passed - validated or verified; never said with fewer than <see cref="FewestToSay"/> tried.</summary>
    public double ShareThatWorked => Tried == 0 ? 0 : (double)Passed / Tried;

    public const int FewestToSay = 3;

    /// <summary>"4 of 5 earlier fixes by this rule passed their checks."</summary>
    public string Said => $"{Passed} of {Tried} earlier fixes by this rule passed their checks on this computer";
}

/// <summary>
/// The record of how each rule's fixes did, kept in Axiom's data folder beside the history of checks: a fix counts as passed
/// when it was validated or verified, and as rejected when a check showed it was not the fix. Counted, never guessed: a rule
/// with fewer than three fixes tried says nothing.
/// </summary>
public sealed class RuleHistory
{
    public static readonly string FilePath = Path.Combine(DataFolder.Root, "fix-rules.json");

    public Dictionary<string, RuleRecord> Rules { get; set; } = new(StringComparer.Ordinal);

    private static readonly object Writing = new();

    public static RuleHistory Load(string? path = null)
    {
        try
        {
            var file = path ?? FilePath;
            if (!File.Exists(file)) return new RuleHistory();
            var loaded = JsonSerializer.Deserialize<RuleHistory>(File.ReadAllText(file), JsonOptions.Default) ?? new RuleHistory();
            loaded.Rules = new Dictionary<string, RuleRecord>(loaded.Rules, StringComparer.Ordinal);
            return loaded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new RuleHistory();
        }
    }

    /// <summary>A rule's record, when it has enough fixes tried to say anything; null otherwise.</summary>
    public RuleRecord? RecordOf(string ruleId) =>
        Rules.TryGetValue(ruleId, out var record) && record.Tried >= RuleRecord.FewestToSay ? record : null;

    /// <summary>
    /// Counts what each tried fix came to - a fix whose stages were only "patch applies" was not tried, and is not counted -
    /// and writes the record down, unless <paramref name="save"/> is false, as when the person turned saving history off.
    /// </summary>
    public bool Count(IEnumerable<FixEvidence> tried, string? path = null, bool save = true)
    {
        foreach (var evidence in tried)
        {
            if (!evidence.Verification.Ran.Any(stage => stage.Stage != Verification.FixStage.PatchApplies)) continue;
            var ruleId = evidence.Candidate.RuleId;
            var before = Rules.TryGetValue(ruleId, out var record) ? record : new RuleRecord(ruleId, 0, 0, 0);
            var passed = evidence.Status is FixStatus.Validated or FixStatus.VerifiedAgainstAvailableRequirements ? 1 : 0;
            var rejected = evidence.Status == FixStatus.Rejected ? 1 : 0;
            Rules[ruleId] = before with { Tried = before.Tried + 1, Passed = before.Passed + passed, Rejected = before.Rejected + rejected };
        }

        if (!save) return true;

        try
        {
            lock (Writing)
            {
                var file = path ?? FilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, JsonSerializer.Serialize(this, JsonOptions.Default));
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
