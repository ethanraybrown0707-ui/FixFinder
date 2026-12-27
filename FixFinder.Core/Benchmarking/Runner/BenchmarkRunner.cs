using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Benchmarking.GroundTruth;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Benchmarking.Matching;
using FixFinder.Core.Benchmarking.Metrics;
using FixFinder.Core.Benchmarking.RepairValidation;
using FixFinder.Core.Benchmarking.Reporting;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Reporting;
using FixFinder.Core.Sources;

namespace FixFinder.Core.Benchmarking.Runner;

/// <summary>
/// Runs a benchmark dataset through Axiom exactly as a check of each program would - the same checker, the same depth - in a
/// copy of its programs made for the run, which holds neither the answer key nor any corrected version, so no check can read
/// them. It then pairs the findings with the known mistakes, scores them, and checks some fixes again on their own.
/// </summary>
public sealed class BenchmarkRunner(FixFinderHttpClient http)
{
    /// <summary>The depth to check at in place of the manifest's, when given.</summary>
    public CheckDepth? Depth { get; init; }

    /// <summary>What a large file's checks may spend.</summary>
    public LargeFileBudget Budget { get; init; } = LargeFileBudget.Default;

    /// <summary>The folder a dataset outside the repository is in, for a manifest that needs one.</summary>
    public string? DatasetRoot { get; init; }

    /// <summary>Told what the run is doing, a line at a time.</summary>
    public event Action<string>? Progress;

    /// <summary>Handed each program's checker before its check starts, so what the check is doing can be followed - as --progress does.</summary>
    public Action<ProgramChecker>? WatchEachCheck { get; init; }

    /// <summary>The run, or why it could not be made.</summary>
    public async Task<(BenchmarkResult? Result, string? Problem)> RunAsync(BenchmarkManifest manifest, CancellationToken cancellationToken = default)
    {
        if (manifest.NeedsDatasetRoot && DatasetRoot is not { Length: > 0 })
            return (null, $"{manifest.Id} is outside the repository: give the folder it is in with --dataset-root");

        var depth = Depth ?? manifest.Depth;

        // A benchmark measures a check from cold, as its numbers have always been: no compile kept from an earlier check is
        // used, nor any kept from this one.
        using var keptChecks = KeptCompileChecks.KeepHere(null);
        _checkedInPlace.Clear();
        _hashedInPlace.Clear();
        var copyFolder = Path.Combine(Path.GetTempPath(), "axiom-benchmark", $"{manifest.Id}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(copyFolder);
        try
        {
            var prepared = await PrepareAsync(manifest, copyFolder, cancellationToken);
            if (prepared.Problem is { } problem) return (null, problem);

            var environment = new BenchmarkEnvironment(AxiomVersion, RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
                Environment.ProcessorCount, Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"), GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
                Toolchains.Describe(), DateTime.UtcNow, depth, Budget);

            using var memory = new PeakMemory();
            var clock = Stopwatch.StartNew();
            var findings = new List<BenchmarkFinding>();
            var actions = new List<BenchmarkAction>();
            var entries = new List<EntryResult>();
            var heldFindings = new Dictionary<string, (Finding Finding, string EntryPath)>();
            foreach (var entry in prepared.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entryPath = _checkedInPlace.TryGetValue(entry, out var inPlace) ? inPlace : Path.Combine(copyFolder, entry.Replace('/', Path.DirectorySeparatorChar));
                Progress?.Invoke($"Checking {entry} ({entries.Count + 1} of {prepared.Entries.Count}) at {depth.ToString().ToLowerInvariant()} depth...");
                entries.Add(await CheckEntryAsync(entry, entryPath, copyFolder, depth, findings, actions, heldFindings, cancellationToken));
            }

            clock.Stop();
            Progress?.Invoke("Pairing the findings with the known mistakes...");
            var outcome = FindingMatcher.Match(prepared.Key.Defects, findings, manifest);
            var fixes = BenchmarkScoring.Fixes(outcome, findings);
            if (manifest.RecheckFixes > 0) fixes = fixes with { Rechecks = await RecheckAsync(manifest, outcome, heldFindings, copyFolder, depth, cancellationToken) };

            var result = new BenchmarkResult
            {
                DatasetId = manifest.Id, Title = manifest.Title, Kind = manifest.Kind, AnswerKeyHash = prepared.Key.Hash,
                SourceHashes = prepared.Entries.ToDictionary(entry => entry,
                    entry => _checkedInPlace.TryGetValue(entry, out var inPlace) ? _hashedInPlace[inPlace] : HashOf(Path.Combine(copyFolder, entry))),
                Setup = prepared.Setup, KeyProblems = prepared.Key.Problems, KeyCheck = prepared.KeyCheck, Environment = environment, Entries = entries,
                Seconds = clock.Elapsed.TotalSeconds, PeakWorkingSetBytes = memory.Peak,
                Score = BenchmarkScoring.Score(prepared.Key.Defects, outcome), Matches = outcome.Matches, Missed = outcome.Missed, Unmatched = outcome.Unmatched,
                Fixes = fixes, Actions = BenchmarkScoring.Actions(actions, outcome, findings.Count), Findings = findings,
            };
            return (result, null);
        }
        finally
        {
            try { Directory.Delete(copyFolder, recursive: true); }
            catch (Exception cleanupFailure) when (cleanupFailure is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The dataset's programs copied for the run, with the answer key read and checked against them.</summary>
    private async Task<(IReadOnlyList<string> Entries, AnswerKey Key, KeyCheck KeyCheck, IReadOnlyList<string> Setup, string? Problem)> PrepareAsync(
        BenchmarkManifest manifest, string copyFolder, CancellationToken cancellationToken)
    {
        var setup = new List<string>();
        var suppliedLines = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<string>();

        foreach (var support in manifest.Support)
        {
            var from = manifest.Resolve(support, DatasetRoot);
            if (Directory.Exists(from)) CopyFolder(from, Path.Combine(copyFolder, support));
            else if (File.Exists(from)) CopyFile(from, Path.Combine(copyFolder, support));
            else return ([], AnswerKey.None, KeyCheck.NothingToCheck, setup, $"the support path {support} is not there");
        }

        foreach (var source in manifest.Sources)
        {
            var keptAs = source.StoredAs ?? source.SuppliedAs ?? source.File;
            var from = manifest.StoredPath(source, DatasetRoot);
            if (!File.Exists(from)) return ([], AnswerKey.None, KeyCheck.NothingToCheck, setup, $"{keptAs} is not there");

            // A source too large to read whole is checked where it is: copying it, or holding it in memory, is what reading
            // it in parts is there to avoid. Its hash is worked out as it streams past.
            var size = new FileInfo(from).Length;
            if (!from.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && size > LocalFixes.SourceFile.LargestRead)
            {
                Progress?.Invoke($"Working out the SHA-256 of {keptAs}, {size / 1073741824.0:N1} GB, where it is...");
                var hashed = await StreamedHashAsync(from, cancellationToken);
                if (source.Sha256 is { } wantedHash && !hashed.Equals(wantedHash, StringComparison.OrdinalIgnoreCase))
                    return ([], AnswerKey.None, KeyCheck.NothingToCheck, setup,
                        $"{keptAs} is not the file the dataset was made from: its SHA-256 differs from the one the manifest gives");

                _checkedInPlace[AnswerKey.Normalised(source.File)] = Path.GetFullPath(from);
                _hashedInPlace[Path.GetFullPath(from)] = hashed;
                setup.Add($"\"{keptAs}\" is {size / 1073741824.0:N1} GB, more than Axiom reads whole, so it was checked where it is rather than copied" +
                          $"{(source.Sha256 is not null ? ", and its SHA-256 is the one the manifest gives" : "")}. This is a setup step, not one of the dataset's mistakes.");
                continue;
            }

            var supplied = BenchmarkSource.ReadAsSupplied(from);
            if (source.Sha256 is { } madeFrom && !Convert.ToHexString(SHA256.HashData(supplied)).Equals(madeFrom, StringComparison.OrdinalIgnoreCase))
                return ([], AnswerKey.None, KeyCheck.NothingToCheck, setup,
                    $"{keptAs} is not the file the dataset was made from: its SHA-256 differs from the one the manifest gives");

            var copied = Path.Combine(copyFolder, source.File);
            Directory.CreateDirectory(Path.GetDirectoryName(copied)!);
            File.WriteAllBytes(copied, supplied);
            suppliedLines[AnswerKey.Normalised(source.File)] = File.ReadAllLines(copied);
            if (source.StoredAs is { } storedAs && storedAs.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
                setup.Add($"\"{storedAs}\" was unpacked with gzip, as the dataset keeps it compressed{(source.Sha256 is not null ? ", and its SHA-256 is the one the manifest gives" : "")}. " +
                          "This is a setup step, not one of the dataset's mistakes.");
            if (source.SuppliedAs is { } suppliedAs && suppliedAs != source.File)
                setup.Add($"\"{suppliedAs}\" was copied as \"{source.File}\"{(source.Why is { } why ? $": {why}" : "")}. This is a setup step, not one of the dataset's mistakes.");
        }

        entries.AddRange(manifest.Entries.Count > 0 ? manifest.Entries.Select(AnswerKey.Normalised) : manifest.Sources.Select(source => AnswerKey.Normalised(source.File)));

        var key = AnswerKey.None;
        if (manifest.Pairs is { } pairs)
        {
            var buggyFolder = manifest.Resolve(pairs.Buggy, DatasetRoot);
            var correctFolder = manifest.Resolve(pairs.Correct, DatasetRoot);
            if (!Directory.Exists(buggyFolder) || !Directory.Exists(correctFolder))
                return ([], AnswerKey.None, KeyCheck.NothingToCheck, setup, $"the pairs folders {pairs.Buggy} and {pairs.Correct} are not both there");

            CopyFolder(buggyFolder, Path.Combine(copyFolder, pairs.Buggy));
            var found = Directory.EnumerateFiles(buggyFolder, pairs.Pattern).Order(StringComparer.OrdinalIgnoreCase)
                .Where(buggy => File.Exists(Path.Combine(correctFolder, Path.GetFileName(buggy))))
                .Select(buggy => (Program: AnswerKey.Normalised(Path.Combine(pairs.Buggy, Path.GetFileName(buggy))), Buggy: buggy, Correct: Path.Combine(correctFolder, Path.GetFileName(buggy))))
                .ToList();
            key = AnswerKey.FromPairs(found, manifest);
            var differing = key.Defects.Select(defect => defect.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in found) suppliedLines[pair.Program] = File.ReadAllLines(pair.Buggy);
            entries.AddRange(found.Select(pair => pair.Program).Where(differing.Contains));
            var same = found.Count - differing.Count;
            setup.Add($"{found.Count} programs have a corrected version; {differing.Count} differ from it and are checked{(same > 0 ? $", {same} are the same and are not" : "")}. " +
                      "The corrected versions are read for the answer key only and are not copied.");
        }
        else if (manifest.Mutation is { } mutation)
        {
            var mutants = new List<Mutant>();
            foreach (var from in mutation.From)
            {
                var path = manifest.Resolve(from, DatasetRoot);
                if (!File.Exists(path)) return ([], AnswerKey.None, KeyCheck.NothingToCheck, setup, $"the correct program {from} is not there");
                mutants.AddRange(MutationGenerator.Of(Path.GetFileName(from), File.ReadAllLines(path), mutation.MostPerFile * 3, mutation.Seed));
            }

            Progress?.Invoke($"Running {mutants.Count} mutants beside their correct programs, to keep those that print something different...");
            var (kept, said) = await MutantRuns.KeepThoseThatDifferAsync(mutants,
                fromFile => manifest.Resolve(mutation.From.First(from => Path.GetFileName(from) == fromFile), DatasetRoot), copyFolder, mutation.MostPerFile, cancellationToken);
            setup.AddRange(said);
            foreach (var mutant in kept)
            {
                var path = Path.Combine(copyFolder, mutant.Program);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllLinesAsync(path, mutant.Lines, cancellationToken);
                suppliedLines[mutant.Program] = [.. mutant.Lines];
                entries.Add(mutant.Program);
            }

            Directory.Delete(Path.Combine(copyFolder, "mutant-runs"), recursive: true);
            var family = manifest.Families.FirstOrDefault();
            key = new AnswerKey([.. kept.Select(mutant => new ExpectedDefect(mutant.Program, mutant.Program, mutant.Line, family?.Defect ?? "mutation", "", mutant.After,
                    $"{mutant.Operator}: `{mutant.Before}` became `{mutant.After}`; it prints something different from {mutant.FromFile}",
                    family?.Class ?? TruthClass.ContractDependent, family?.AcceptedRules ?? ["*"], mutant.Operator.Split(':')[0]))],
                Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", kept.Select(mutant => $"{mutant.Program}|{mutant.Line}|{mutant.After}")))))
                , []);
        }

        if (manifest.AnswerKey is { } answerKey)
        {
            var keyPath = manifest.Resolve(answerKey, DatasetRoot);
            if (!File.Exists(keyPath)) return ([], AnswerKey.None, KeyCheck.NothingToCheck, setup, $"the answer key {answerKey} is not there");
            key = AnswerKey.ReadCsv(keyPath, manifest);
        }

        // A source checked where it is is streamed past once, keeping only the lines the key names and those beside them.
        foreach (var (entry, inPlace) in _checkedInPlace)
        {
            var named = key.Defects.Where(defect => string.Equals(AnswerKey.Normalised(defect.File), entry, StringComparison.OrdinalIgnoreCase))
                .SelectMany(defect => Enumerable.Range(defect.Line - manifest.LineTolerance, 2 * manifest.LineTolerance + 1)).ToHashSet();
            Progress?.Invoke($"Reading the {named.Count:N0} lines of {entry} the answer key names...");
            suppliedLines[entry] = await PickedLines.ReadAsync(inPlace, named, cancellationToken);
        }

        var keyCheck = key.CheckAgainst(file => suppliedLines.TryGetValue(AnswerKey.Normalised(file), out var lines) ? lines : null, manifest.LineTolerance);
        if (entries.Count == 0) return ([], key, keyCheck, setup, "no programs are left to check");
        return (entries.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), key, keyCheck, setup, null);
    }

    /// <summary>One program checked, its findings and actions added to the run's with ids of their own.</summary>
    private async Task<EntryResult> CheckEntryAsync(string entry, string entryPath, string copyFolder, CheckDepth depth, List<BenchmarkFinding> findings,
        List<BenchmarkAction> actions, Dictionary<string, (Finding Finding, string EntryPath)> heldFindings, CancellationToken cancellationToken)
    {
        var bytes = new FileInfo(entryPath).Length;
        var lines = File.ReadLines(entryPath).Count();
        var launch = TargetFactory.FromFile(entryPath);
        if (!launch.Ok)
            return new EntryResult(entry, lines, bytes, 0, 0, null, [], [], [], launch.Problem ?? "it cannot be checked here");

        var checker = NewChecker(entryPath, depth);
        WatchEachCheck?.Invoke(checker);
        var clock = Stopwatch.StartNew();
        var report = depth == CheckDepth.Quick ? await checker.CheckCodeAsync(launch, cancellationToken) : await checker.CheckAsync(launch, cancellationToken);
        clock.Stop();

        var idOf = new Dictionary<Finding, string>(ReferenceEqualityComparer.Instance);
        foreach (var (finding, number) in report.Findings.Select((finding, index) => (finding, index + 1)))
        {
            var id = $"{entry}#{number}";
            idOf[finding] = id;
            heldFindings[id] = (finding, entryPath);
            var best = finding.Precise?.OwnFix ?? finding.Precise?.Best;
            var findingFile = string.Equals(Path.GetFullPath(finding.File), Path.GetFullPath(entryPath), StringComparison.OrdinalIgnoreCase)
                ? entry
                : AnswerKey.Normalised(Path.GetRelativePath(copyFolder, finding.File));
            findings.Add(new BenchmarkFinding(id, findingFile, finding.Line, finding.RuleId, finding.Title,
                finding.Severity.ToString(), finding.Confidence.ToString(), best?.Status.ToString(), finding.Fix is not null || best is not null));
        }

        foreach (var action in RecommendedActions.Of(report.Findings, entryPath))
            actions.Add(new BenchmarkAction(entry, action.Title, [.. action.Issues.Where(idOf.ContainsKey).Select(issue => idOf[issue])]));

        return new EntryResult(entry, lines, bytes, clock.Elapsed.TotalSeconds, report.Findings.Count, report.Reach,
            report.Coverage.LookedFor, report.Coverage.NotLookedFor, report.Notes, null);
    }

    /// <summary>The first found mistakes with a fix, up to the manifest's number, each fix applied in a copy and checked again.</summary>
    private async Task<IReadOnlyList<FixRecheck>> RecheckAsync(BenchmarkManifest manifest, MatchOutcome outcome,
        Dictionary<string, (Finding Finding, string EntryPath)> heldFindings, string copyFolder, CheckDepth depth, CancellationToken cancellationToken)
    {
        var rechecker = new FixRechecker(() => NewChecker(copyFolder, CheckDepth.Quick));
        var rechecks = new List<FixRecheck>();
        foreach (var match in outcome.Matches.Where(match => match.Stage != MatchStage.PlaceOnly))
        {
            if (rechecks.Count >= manifest.RecheckFixes) break;
            var (finding, entryPath) = heldFindings[match.FindingId];
            if (finding.Fix is null && finding.Precise?.Best is null) continue;

            Progress?.Invoke($"Applying the fix for {match.DefectId} in a copy and checking it again ({rechecks.Count + 1} of at most {manifest.RecheckFixes})...");
            rechecks.Add(await rechecker.RecheckAsync(copyFolder, entryPath, finding, match.DefectId, manifest.LineTolerance, cancellationToken));
        }

        return rechecks;
    }

    /// <summary>A checker as the command line makes one: no fixes searched for online, nothing written to the history.</summary>
    private ProgramChecker NewChecker(string file, CheckDepth depth) => new(http, new FixSourceRegistry())
    {
        Language = CodeLanguage.Of(file) ?? CodeLanguage.Any, Limits = CheckLimits.For(depth), LargeFiles = Budget,
    };

    private static string AxiomVersion =>
        typeof(BenchmarkRunner).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";

    private static string HashOf(string path) => File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "";

    /// <summary>The sources too large to copy, by their entries, and where each is checked.</summary>
    private readonly Dictionary<string, string> _checkedInPlace = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The SHA-256 of each source checked where it is, worked out once as it streamed past.</summary>
    private readonly Dictionary<string, string> _hashedInPlace = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A file's SHA-256, read a megabyte at a time, never held whole.</summary>
    private static async Task<string> StreamedHashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan | FileOptions.Asynchronous);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));
    }

    private static void CopyFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(from, to, overwrite: true);
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var folder in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
    }

    /// <summary>The most memory Axiom's own process holds while it is kept, sampled four times a second.</summary>
    private sealed class PeakMemory : IDisposable
    {
        private readonly Timer _sampler;
        private long _peak;

        public PeakMemory()
        {
            Sample(null);
            _sampler = new Timer(Sample, null, TimeSpan.FromMilliseconds(250), TimeSpan.FromMilliseconds(250));
        }

        public long Peak
        {
            get
            {
                Sample(null);
                return Interlocked.Read(ref _peak);
            }
        }

        private void Sample(object? state)
        {
            using var self = Process.GetCurrentProcess();
            var now = self.WorkingSet64;
            long before;
            do before = Interlocked.Read(ref _peak);
            while (now > before && Interlocked.CompareExchange(ref _peak, now, before) != before);
        }

        public void Dispose() => _sampler.Dispose();
    }
}
