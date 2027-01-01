using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Reporting;

namespace FixFinder.Core.Checking;

/// <summary>One thing a check saw, under the id the findings that rest on it cite.</summary>
/// <param name="Id">EV-1, EV-2 and on, in the order the findings resting on them come, then what no finding rests on.</param>
/// <param name="Source">What saw it: the compiler, the program's own run, a call with the values worked out, a trial...</param>
/// <param name="Said">What it saw, as the check recorded it.</param>
/// <param name="Against">Whether it goes against the finding that cites it: a call given every value worked out that went to its end.</param>
public sealed record EvidenceSeen(string Id, string Source, string Said, bool Against = false);

/// <summary>
/// Everything a check saw that a finding can rest on - each compiler message, run, call with the values worked out, trial,
/// value worked out from the code, run that followed a value back and copy with a fix - numbered once, so that each finding
/// cites what it rests on by id, and two findings resting on the same thing cite the same id.
/// </summary>
/// <remarks>
/// Only what ran, or was worked out as values to run with, is here: a finding resting on nothing but the way its code is
/// written cites nothing, and says so, rather than citing its own words back. Every text is one the check recorded - the
/// register numbers it and says where it came from, and adds nothing to it.
/// </remarks>
public sealed class EvidenceRegister
{
    public const string FromTheCompiler = "the compiler";
    public const string FromTheProgramsRun = "the program's own run";
    public const string FromTheTests = "the tests, run on a changed copy";
    public const string FromATrial = "a trial of a recognised algorithm";
    public const string FromCountedCalls = "calls counted, as it is and with each answer kept";
    public const string FromACall = "a run with the values worked out";
    public const string FromTheCode = "worked out from the code";
    public const string FromASecondRun = "a second run, following the value back";
    public const string FromACopyWithTheFix = "a copy with the fix";
    public const string FromAnInputTried = "a run typing an input worked out for each way";

    private readonly List<EvidenceSeen> _observations = [];
    private readonly Dictionary<(string Source, string Said), EvidenceSeen> _bySaying = [];
    private readonly Dictionary<Finding, IReadOnlyList<EvidenceSeen>> _citedBy = new(ReferenceEqualityComparer.Instance);

    private EvidenceRegister() { }

    /// <summary>Every observation, in the order of its id.</summary>
    public IReadOnlyList<EvidenceSeen> Observations => _observations;

    /// <summary>What one finding rests on, in the order it was seen; nothing for a finding of the way its code is written alone.</summary>
    public IReadOnlyList<EvidenceSeen> CitedBy(Finding finding) => _citedBy.GetValueOrDefault(finding) ?? [];

    /// <summary>"EV-2, EV-5", or null for a finding that rests on nothing that ran.</summary>
    public string? IdsOf(Finding finding) => CitedBy(finding) is { Count: > 0 } cited ? string.Join(", ", cited.Select(seen => seen.Id)) : null;

    /// <summary>The register of a check: its findings' observations in their order, then the trials and inputs tried that no finding rests on.</summary>
    public static EvidenceRegister Of(IReadOnlyList<Finding> findings, IReadOnlyList<AlgorithmSeen> recognised, IReadOnlyList<InputTried> tried)
    {
        var register = new EvidenceRegister();

        foreach (var finding in findings)
            register._citedBy[finding] = SeenFor(finding).Select(seen => register.Numbered(seen.Source, seen.Said, seen.Against)).Distinct().ToList();

        foreach (var trial in recognised.Where(seen => seen.Tried is { Length: > 0 })) register.Numbered(FromATrial, trial.Tried!, against: false);
        foreach (var input in tried) register.Numbered(FromAnInputTried, InputSaid(input), against: false);

        return register;
    }

    private EvidenceSeen Numbered(string source, string said, bool against)
    {
        if (_bySaying.TryGetValue((source, said), out var known)) return known;

        var observation = new EvidenceSeen($"EV-{_observations.Count + 1}", source, said, against);
        _observations.Add(observation);
        _bySaying[(source, said)] = observation;
        return observation;
    }

    /// <summary>What one finding rests on, in the order it was seen: what stopped or refused it, the runs of its values, the run that followed it back, and its fix tried.</summary>
    private static IEnumerable<(string Source, string Said, bool Against)> SeenFor(Finding finding)
    {
        if (FindingLayout.ErrorSeen(finding) is { } stopped) yield return (finding.Kind == FindingKind.Syntax && finding.Error?.LanguageId != Parsing.Parsers.SqlErrorParser.Id ? FromTheCompiler : FromTheProgramsRun, stopped, false);

        switch (finding.RuleId)
        {
            case "wrong-output" or "stopped-before-expected-output":
                yield return (FromTheProgramsRun, FindingLayout.Cause(finding), false);
                break;
            case "tests-miss-change":
                yield return (FromTheTests, FindingLayout.Cause(finding), false);
                break;
            case { } rule when rule.StartsWith("algorithm-", StringComparison.Ordinal) && rule.EndsWith("-wrong", StringComparison.Ordinal) && finding.Found is { Length: > 0 } trial:
                yield return (FromATrial, trial, false);
                break;
            case Analysis.Recognition.AlgorithmTrial.RepeatedCallsRule when finding.Found is { Length: > 0 } counted:
                yield return (FromCountedCalls, counted, false);
                break;
        }

        if (FindingText.Witness(finding) is { } worked) yield return (FromTheCode, worked + ".", false);
        if (finding.Confirmation is { Length: > 0 } confirmed) yield return (FromACall, confirmed, false);
        if (finding.Contested is { Length: > 0 } wentToItsEnd) yield return (FromACall, wentToItsEnd, true);

        foreach (var recorded in finding.RootCause?.Evidence ?? []) yield return (FromASecondRun, recorded, false);

        if (finding.Fix is not null && finding.Verified.WasTested)
            foreach (var step in finding.Verified.Steps.Where(step => step.Result != StageResult.Skipped).OrderBy(step => step.Stage))
                yield return (FromACopyWithTheFix, step.Detail, false);
    }

    /// <summary>An input tried as the command line says it: typing 70 printed "Pass", and stopped with ... when it did.</summary>
    private static string InputSaid(InputTried input) =>
        $"Typing {input.TypedSaid} printed \"{string.Join(" / ", input.Printed)}\"" + (input.StoppedWith is { } stopped ? $" and stopped with {stopped}." : ".");
}
