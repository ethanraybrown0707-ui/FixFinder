using System.Collections.Concurrent;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Proofs;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing;
using FixFinder.Core.Logic;
using FixFinder.Core.PreciseFixes.Context;
using FixFinder.Core.PreciseFixes.Evidence;
using FixFinder.Core.PreciseFixes.Generation;
using FixFinder.Core.PreciseFixes.Intake;
using FixFinder.Core.PreciseFixes.Ranking;
using FixFinder.Core.PreciseFixes.Rules;
using FixFinder.Core.PreciseFixes.Transformations;
using FixFinder.Core.PreciseFixes.Verification;

namespace FixFinder.Core.PreciseFixes;

/// <summary>
/// What the fix engine found for one finding: its request, every fix considered - each with what checked it and the status
/// that comes to, the best first - and the record of why each was proposed.
/// </summary>
public sealed record PreciseFix(FixRequest Request, IReadOnlyList<FixEvidence> Candidates, FixEvidenceRecord Evidence)
{
    /// <summary>The finding's own fix, as the checks found it; null when it had none.</summary>
    public FixEvidence? OwnFix => Candidates.FirstOrDefault(candidate => candidate.IsTheFindingsOwn);

    /// <summary>The fix with the strongest evidence that no check rejected; null when every one was rejected.</summary>
    public FixEvidence? Best => Candidates.FirstOrDefault(candidate => candidate.Status != FixStatus.Rejected);

    /// <summary>Every fix considered besides the one the report shows - the finding's own when it has one, else the best.</summary>
    public IReadOnlyList<FixEvidence> Others => [.. Candidates.Where(candidate => !ReferenceEquals(candidate, OwnFix ?? Best))];
}

/// <summary>
/// What the fix engine is given by the check it runs in: the findings, the program's reading and files, how it is run and
/// what it should print, what this check's runs kept, and the check's own ways of reading and compiling a file - so nothing
/// is read, run or compiled a second way.
/// </summary>
public sealed class PreciseFixInputs
{
    /// <summary>The findings, in the order the costly steps are given to them - the report's.</summary>
    public required IReadOnlyList<Finding> Findings { get; init; }

    public IrProgram? Program { get; init; }

    /// <summary>
    /// The reading of the code round a finding where the whole program has none - a file read in parts, whose part's reading
    /// of the finding's method was kept - or null, when <see cref="Program"/> is the one to use.
    /// </summary>
    public Func<Finding, IrProgram?>? CodeAround { get; init; }

    public IReadOnlyList<string> ProgramFiles { get; init; } = [];

    /// <summary>The file the program is run from; null when the check runs nothing.</summary>
    public string? RunFrom { get; init; }

    public string? Typed { get; init; }

    public ExpectedBehaviour? Expected { get; init; }

    /// <summary>Whether the check only reads the code, and runs nothing.</summary>
    public bool CodeOnly { get; init; }

    /// <summary>Reads files with their language's parser, as the check does; null for a language it cannot.</summary>
    public Func<IReadOnlyList<string>, CancellationToken, Task<IrProgram>?>? ReadProgram { get; init; }

    /// <summary>The check's own reading of a file as it is, read once for every fix in it.</summary>
    public Func<SourceFile, Task<CodeReading?>>? ReadAsItIs { get; init; }

    /// <summary>What a large file's reading with a fix made waits for: the check's own reading of the program.</summary>
    public Task? LargeReadingsWaitFor { get; init; }

    /// <summary>Compiles a copy of a file with a change, as the check compiles a logic check's fix.</summary>
    public Func<SourceFile, LocalFix, ParsedError?, CancellationToken, Task<Checking.Verification>>? Compile { get; init; }

    /// <summary>The file a fix is in, read once for every fix in it, as the check reads it.</summary>
    public Func<string, SourceFile?> FileOf { get; init; } = SourceFile.Read;

    public string? PythonInterpreter { get; init; }

    /// <summary>The calls this check made with values worked out to break the code, that failed.</summary>
    public IReadOnlyList<KeptFailure> FailedNow { get; init; } = [];

    /// <summary>
    /// The findings of a Java, Go or JavaScript program this check made certain by calling their function with the values
    /// worked out to break it, and seeing it fail as predicted: those calls are made again with a fix.
    /// </summary>
    public IReadOnlyList<Analysis.Checks.AnalysisFinding> ConfirmedByRunning { get; init; } = [];

    /// <summary>
    /// Makes a confirmed finding's call again in a copy of its file with the changes given written in, with the language's own
    /// tools as the check found them; null when the check runs nothing or has no tools for the language.
    /// </summary>
    public Func<Analysis.Checks.AnalysisFinding, IReadOnlyList<LocalFix>, CancellationToken, Task<Analysis.Dynamic.CalledAgain?>>? CallAgain { get; init; }

    /// <summary>What this check proved, broke or could not settle of the properties the code states.</summary>
    public IReadOnlyList<PropertyProof> Proofs { get; init; } = [];

    /// <summary>What runs a recognised sort or search on Axiom's own lists: Python, Node or javac; null when none.</summary>
    public string? AlgorithmRuntime { get; init; }

    public string? Java { get; init; }

    /// <summary>The most findings given the fix engine's steps.</summary>
    public int MostFindings { get; init; } = 3;

    /// <summary>The most runs of a copy the fix engine makes in one check: a run of a new fix, its tests, or its breaking calls.</summary>
    public int MostRuns { get; init; } = 3;

    /// <summary>How each rule's fixes did in earlier checks on this computer; null when no record is kept.</summary>
    public RuleHistory? History { get; init; }

    /// <summary>Whether what this check's fixes came to is added to <see cref="History"/> and written down.</summary>
    public bool SaveHistory { get; init; }

    public Action<string>? Log { get; init; }
}

/// <summary>
/// The fix engine: for the first findings in the report's order, it works out every candidate fix that applies - the
/// finding's own, the fix engine's rules', the own carried to other files, and small changes tried against the values that
/// broke the code - makes each exact, takes each through every check that applies, and puts them in order by the evidence.
/// Nothing is ever written to the program's files here: a fix is applied only when the person presses for it.
/// </summary>
public static class PreciseFixEngine
{
    /// <summary>Works out and checks the candidates for the first findings; gives back what it found by each finding's id.</summary>
    public static async Task<IReadOnlyDictionary<string, PreciseFix>> RunAsync(PreciseFixInputs inputs, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, PreciseFix>(StringComparer.Ordinal);
        var verifier = new FixVerifier(inputs);
        var examined = 0;

        foreach (var finding in inputs.Findings)
        {
            if (examined >= inputs.MostFindings) break;
            if (finding.Line is null || finding.InNotebook is not null || found.ContainsKey(finding.Id)) continue;
            if (inputs.FileOf(finding.File) is not { } source) continue;

            var program = inputs.CodeAround?.Invoke(finding) ?? inputs.Program;
            var request = FixIntake.From(finding, source, program);
            var preciseRules = FixRuleRegistry.RulesFor(request);
            var canSearch = !inputs.CodeOnly && finding.Fix is null && verifier.CanReplay(finding, request.Language);
            if (finding.Fix is null && preciseRules.Count == 0 && !canSearch && !RoslynCodeFixes.Applies(finding)) continue;
            examined++;

            try
            {
                var context = FixContext.Of(request, finding, source, program, inputs.ProgramFiles);
                var generated = CandidateGeneration.For(context).ToList();
                foreach (var offered in await RoslynFixesAsync(context, cancellationToken))
                    if (generated.All(existing => existing.CandidateId != offered.CandidateId)) generated.Add(offered);
                var candidates = generated.Select(candidate => LanguageFixAdapters.MadeExact(candidate, context)).ToList();
                var evidence = new List<FixEvidence>();
                foreach (var candidate in candidates)
                    evidence.Add(await verifier.CheckAsync(candidate, context, isTheFindingsOwn: finding.Fix is not null && ReferenceEquals(candidate, candidates[0]),
                        cancellationToken));

                // Changes to the line tried against the values that broke it: kept only when the calls end without the error.
                var triedAgainstInputs = 0;
                if (canSearch && evidence.All(candidate => candidate.Status is FixStatus.Rejected or FixStatus.Suggested or FixStatus.Inconclusive))
                {
                    foreach (var change in CandidateGeneration.ChangesToTryAgainstInputs(context))
                    {
                        if (!verifier.TakeRun()) break;
                        triedAgainstInputs++;
                        var made = LanguageFixAdapters.MadeExact(change, context);
                        if (await verifier.ReplayAsync(made, context, cancellationToken) is not { Status: VerificationStatus.Passed }) continue;
                        evidence.Add(await verifier.CheckAsync(made, context, isTheFindingsOwn: false, cancellationToken, replayAlreadyRun: true));
                        break;
                    }
                }

                var record = new FixEvidenceRecord(finding.Id, request.StableId, request.Source, ExaminedSaid(context),
                    [.. preciseRules.Select(rule => (rule.Id, candidates.Any(candidate => candidate.RuleId == rule.Id)))], triedAgainstInputs);
                found[finding.Id] = new PreciseFix(request, CandidateRanking.Ordered(evidence), record);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                inputs.Log?.Invoke($"Checking the fixes for {Path.GetFileName(finding.File)}:{finding.Line} stopped early: {ex.Message}");
            }
        }

        if (inputs.History is { } history && found.Count > 0)
            history.Count(found.Values.SelectMany(fix => fix.Candidates), save: inputs.SaveHistory);
        return found;

        // Roslyn's own fixes for a C# compile error: none when Roslyn's libraries cannot be loaded or a fix of its throws,
        // which leaves the finding's other candidates as they are.
        async Task<IReadOnlyList<RepairCandidate>> RoslynFixesAsync(FixContext context, CancellationToken stop)
        {
            if (!RoslynCodeFixes.Applies(context.Finding)) return [];
            try
            {
                return await RoslynCodeFixes.ForAsync(context, stop);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                inputs.Log?.Invoke($"Roslyn's fixes for {Path.GetFileName(context.Finding.File)}:{context.Finding.Line} could not be asked for: {ex.Message}");
                return [];
            }
        }
    }

    /// <summary>The code looked at, said for the evidence: "lines 4-12 of stats.py, the function `mean`".</summary>
    private static string ExaminedSaid(FixContext context)
    {
        var (first, last) = context.LinesExamined;
        var lines = first == last ? $"line {first}" : $"lines {first}-{last}";
        return $"{lines} of {Path.GetFileName(context.Source.Path)}" +
               (context.Function switch
               {
                   { Name: IrFunction.ModuleBody } => ", the file's top-level code",
                   { } function => $", the function `{IrText.AsWritten(function.FullName)}`",
                   null => "",
               }) +
               (context.Names.Count > 0 ? $", and what is known of {string.Join(", ", context.Names.Take(4).Select(name => $"`{name.Name}` ({name.Role})"))}" : "");
    }
}
