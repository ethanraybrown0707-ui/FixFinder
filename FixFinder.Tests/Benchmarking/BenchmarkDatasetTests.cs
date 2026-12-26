using System.Security.Cryptography;
using System.Text;
using FixFinder.Core.Benchmarking.GroundTruth;
using FixFinder.Core.Benchmarking.Manifests;
using FixFinder.Core.Benchmarking.Runner;
using FixFinder.Core.Checking;
using FixFinder.Core.Http;
using Xunit;

namespace FixFinder.Tests.Benchmarking;

/// <summary>
/// The datasets in the repository's benchmarks folder: each loads, each answer key says what is on its lines, the checks
/// never name a dataset - so a score cannot be made by recognising one - and the small datasets still meet their gates.
/// </summary>
public sealed class BenchmarkDatasetTests
{
    /// <summary>The repository the tests were built from: the first folder above them holding benchmarks and FixFinder.Core.</summary>
    private static string Repository()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (Directory.Exists(Path.Combine(folder.FullName, "benchmarks")) && Directory.Exists(Path.Combine(folder.FullName, "FixFinder.Core")))
                return folder.FullName;
        throw new DirectoryNotFoundException("No benchmarks folder above " + AppContext.BaseDirectory);
    }

    public static TheoryData<string> Datasets()
    {
        var datasets = new TheoryData<string>();
        foreach (var manifest in Directory.EnumerateFiles(Path.Combine(Repository(), "benchmarks"), "manifest.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            datasets.Add(Path.GetFileName(Path.GetDirectoryName(manifest))!);
        return datasets;
    }

    private static BenchmarkManifest Load(string dataset)
    {
        var (manifest, problem) = BenchmarkManifest.Load(Path.Combine(Repository(), "benchmarks", dataset, "manifest.json"));
        Assert.True(manifest is not null, problem);
        return manifest;
    }

    /// <summary>Where a source is in the dataset's folder: under the name it was supplied as, when a setup step renames it.</summary>
    private static string OnDisk(BenchmarkManifest manifest, BenchmarkSource source) => manifest.StoredPath(source, null);

    /// <summary>A source's lines as supplied, unpacked when the dataset keeps it compressed.</summary>
    private static string[] LinesOf(string storedPath) =>
        Encoding.UTF8.GetString(BenchmarkSource.ReadAsSupplied(storedPath)).TrimStart('\uFEFF').Split('\n').Select(line => line.TrimEnd('\r')).ToArray();

    [Theory]
    [MemberData(nameof(Datasets))]
    public void EachDatasetLoadsAndEveryFileItNamesIsThere(string dataset)
    {
        var manifest = Load(dataset);

        Assert.Equal(dataset, manifest.Id);
        if (manifest.NeedsDatasetRoot) return;
        foreach (var source in manifest.Sources)
        {
            Assert.True(File.Exists(OnDisk(manifest, source)), $"{dataset}: {source.StoredAs ?? source.SuppliedAs ?? source.File} is not there");
            if (source.Sha256 is { } madeFrom)
                Assert.Equal(madeFrom, Convert.ToHexString(SHA256.HashData(BenchmarkSource.ReadAsSupplied(OnDisk(manifest, source)))), ignoreCase: true);
        }
        if (manifest.Mutation is { } mutation)
            foreach (var from in mutation.From) Assert.True(File.Exists(manifest.Resolve(from, null)), $"{dataset}: {from} is not there");
    }

    [Theory]
    [MemberData(nameof(Datasets))]
    public void EachAnswerKeyHasAFamilyForEveryMistakeAndTheCodeOnEveryLine(string dataset)
    {
        var manifest = Load(dataset);

        // A dataset kept outside the repository - the billion-line file - has its answer key beside it, out of the repository too.
        if (manifest.AnswerKey is null || manifest.NeedsDatasetRoot) return;

        var key = AnswerKey.ReadCsv(manifest.Resolve(manifest.AnswerKey, null), manifest);
        var sourceOf = manifest.Sources.ToDictionary(source => AnswerKey.Normalised(source.File), source => OnDisk(manifest, source), StringComparer.OrdinalIgnoreCase);
        var check = key.CheckAgainst(file => sourceOf.TryGetValue(AnswerKey.Normalised(file), out var path) ? LinesOf(path) : null, manifest.LineTolerance);

        Assert.Empty(key.Problems);
        Assert.NotEmpty(key.Defects);
        Assert.Empty(check.NotFound);
        Assert.Equal(check.Checked, check.AtTheLine);
    }

    /// <summary>
    /// No code that finds mistakes names a dataset's file or holds the code a key says was put in one: Axiom has to find a
    /// seeded mistake by reading the code, as it would anyone's. Comments are left out of the search.
    /// </summary>
    [Fact]
    public void NoCheckNamesADatasetOrHoldsItsSeededCode()
    {
        var repository = Repository();
        var giveaways = new List<string>();
        var datasets = Directory.EnumerateDirectories(Path.Combine(repository, "benchmarks")).Where(folder => File.Exists(Path.Combine(folder, "manifest.json")))
            .Select(folder => Path.GetFileName(folder)!);
        foreach (var dataset in datasets)
        {
            var manifest = Load(dataset);
            giveaways.AddRange(manifest.Sources.Select(source => Path.GetFileName(source.File)));
            if (manifest.AnswerKey is null || manifest.NeedsDatasetRoot) continue;
            giveaways.AddRange(AnswerKey.ReadCsv(manifest.Resolve(manifest.AnswerKey, null), manifest).Defects
                .Select(defect => defect.Statement?.Trim()).OfType<string>().Where(statement => statement.Length >= 24));
        }

        var checkingCode = Directory.EnumerateFiles(Path.Combine(repository, "FixFinder.Core"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}Benchmarking{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                           !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
        var found = new List<string>();
        foreach (var path in checkingCode)
        {
            // A comment cannot recognise anything; doc comments name grades.py and stats.py as everyday examples.
            var code = string.Join("\n", File.ReadLines(path).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            found.AddRange(giveaways.Distinct().Where(giveaway => code.Contains(giveaway, StringComparison.Ordinal)).Select(giveaway => $"{Path.GetFileName(path)}: {giveaway}"));
        }

        Assert.Empty(found);
    }

    /// <summary>
    /// Each program's checker is handed over before its check starts - each one once, a checker of its own - so the command
    /// line's --progress can say what a long benchmark is doing.
    /// </summary>
    [Fact]
    public async Task EachProgramsCheckerIsHandedOverBeforeItsCheckStarts()
    {
        var manifest = Load("clean");
        var watched = new List<ProgramChecker>();
        using var http = new FixFinderHttpClient();

        var (result, problem) = await new BenchmarkRunner(http) { Depth = CheckDepth.Quick, WatchEachCheck = watched.Add }.RunAsync(manifest);

        Assert.True(result is not null, problem);
        Assert.Equal(result.Entries.Count(entry => entry.CouldNotCheck is null), watched.Count);
        Assert.Equal(watched.Count, watched.Distinct(ReferenceEqualityComparer.Instance).Count());
        Assert.NotEmpty(watched);
    }

    /// <summary>
    /// The small datasets, run as a benchmark is run, still meet the gates their manifests set: the seeded mistakes found
    /// as often as they were when the gate was set, and no finding on programs known to be correct.
    /// </summary>
    [Theory]
    [InlineData("seeded-multi-language")]
    [InlineData("clean")]
    [InlineData("adversarial")]
    public async Task ASmallDatasetStillMeetsItsGate(string dataset)
    {
        var manifest = Load(dataset);
        Assert.NotNull(manifest.Gate);
        using var http = new FixFinderHttpClient();

        var (result, problem) = await new BenchmarkRunner(http).RunAsync(manifest);

        Assert.True(result is not null, problem);
        var gate = result.Checked(manifest.Gate);
        Assert.True(gate.Passed, string.Join("; ", gate.Failed) + Environment.NewLine +
                                 string.Join(Environment.NewLine, result.Unmatched.Select(unmatched => $"{unmatched.Verdict}: {unmatched.Finding.Rule} {unmatched.Finding.File}:{unmatched.Finding.Line}")) +
                                 Environment.NewLine + "missed: " + string.Join(", ", result.Missed.Select(missed => missed.Id)));
    }
}
