using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Benchmarking.Manifests;

/// <summary>What kind of code a dataset holds, which says what its numbers can and cannot show.</summary>
public enum DatasetKind
{
    /// <summary>Programs written to hold known mistakes at known lines.</summary>
    Synthetic,

    /// <summary>Real programs with mistakes found in them by people.</summary>
    RealWorld,

    /// <summary>Correct programs changed one operator at a time, each change kept only when it changes what the program prints.</summary>
    Mutation,

    /// <summary>Correct programs: every finding on one is a false positive.</summary>
    Clean,

    /// <summary>Correct programs written to look like common mistakes: every finding on one is a false positive.</summary>
    Adversarial,

    /// <summary>Programs in several languages, each checked in its own.</summary>
    MultiLanguage,

    /// <summary>Each program twice, wrong and corrected: the lines that differ are where its mistake is.</summary>
    Pairs,
}

/// <summary>How a known mistake is known to be one - which says how much a check could be expected to find it.</summary>
public enum TruthClass
{
    /// <summary>Wrong from the code alone - a division by zero, an index past the end - whatever the program was meant to do.</summary>
    Provable,

    /// <summary>Wrong only against what the program is meant to do - its tests, its expected output, a corrected version.</summary>
    ContractDependent,

    /// <summary>Very likely wrong, but correct in some program - a comparison that may be meant, a result that may be thrown away on purpose.</summary>
    Heuristic,
}

/// <summary>What was decided about a finding no known mistake explains, after a person looked at it.</summary>
public enum ReviewVerdict
{
    /// <summary>Nothing is wrong there.</summary>
    FalsePositive,

    /// <summary>Something is wrong there, though it is not one of the mistakes the dataset was given.</summary>
    RealButNotInTheKey,
}

/// <summary>One file of the dataset: the name it is checked under, and the name it was supplied under when that differs.</summary>
/// <param name="File">The path it is checked under, from the dataset's folder - AxiomMegaStressTest.java.</param>
public sealed record BenchmarkSource(string File)
{
    /// <summary>The name it was supplied under, when a setup step renames it: "Download AxiomMegaStressTest.java".</summary>
    public string? SuppliedAs { get; init; }

    /// <summary>Why it is renamed: a setup step, never one of the dataset's mistakes.</summary>
    public string? Why { get; init; }

    /// <summary>
    /// Where the dataset keeps it, when not under the name it was supplied under: compressed with gzip when the name ends
    /// in .gz - "Download AxiomMonster1500000.java.gz", 2.1 MB for the 31.8 MB file - and unpacked into the copy first.
    /// </summary>
    public string? StoredAs { get; init; }

    /// <summary>The SHA-256 of the file as supplied, in hex; when given, a file whose bytes differ is refused rather than checked.</summary>
    public string? Sha256 { get; init; }

    /// <summary>The file's bytes as supplied: read from where the dataset keeps it, and unpacked when it is kept compressed with gzip.</summary>
    /// <param name="storedPath">Where it is kept: <see cref="BenchmarkManifest.StoredPath"/>.</param>
    public static byte[] ReadAsSupplied(string storedPath)
    {
        if (!storedPath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) return System.IO.File.ReadAllBytes(storedPath);

        using var packed = System.IO.File.OpenRead(storedPath);
        using var unpacking = new GZipStream(packed, CompressionMode.Decompress);
        using var unpacked = new MemoryStream();
        unpacking.CopyTo(unpacked);
        return unpacked.ToArray();
    }
}

/// <summary>
/// One kind of known mistake, as the answer key names it, with the checks whose finding counts as finding it - its rule ids,
/// a trailing * for every rule starting so, or * alone for any check.
/// </summary>
public sealed record DefectFamily(string Defect)
{
    public TruthClass Class { get; init; } = TruthClass.Provable;

    public IReadOnlyList<string> AcceptedRules { get; init; } = [];

    /// <summary>A broader kind the results are also counted by - arithmetic, arrays, strings.</summary>
    public string Category { get; init; } = "";
}

/// <summary>A finding no known mistake explains, as a person reviewed it: where it is, which check, and what was decided, with why.</summary>
/// <param name="Rule">The finding's rule id, or * for a finding of any rule on that line.</param>
public sealed record ReviewedFinding(string File, int Line, string Rule, ReviewVerdict Verdict, string Why);

/// <summary>Where a pairs dataset's wrong and corrected programs are, and which files are its programs.</summary>
/// <param name="Buggy">The folder of the programs as they are, mistakes and all; checked, and copied with them.</param>
/// <param name="Correct">The folder of the corrected programs, by the same names; read for the answer key only, never copied.</param>
/// <param name="Pattern">Which files are programs: *.py.</param>
public sealed record PairsSpec(string Buggy, string Correct, string Pattern = "*");

/// <summary>Which correct programs a mutation dataset changes, how many changes each, and the seed that picks them.</summary>
public sealed record MutationSpec(IReadOnlyList<string> From, int MostPerFile = 4, int Seed = 1);

/// <summary>
/// What a run must reach to pass, for the regression gates: each limit left out is not checked. The drop is measured against
/// the run compared with, when there is one.
/// </summary>
public sealed record BenchmarkGate
{
    public double? LeastStrictRecall { get; init; }

    public double? LeastValidatedPrecision { get; init; }

    public int? MostValidatedFalsePositives { get; init; }

    public double? MostSeconds { get; init; }

    /// <summary>How far the strict recall may fall below the run compared with: 0 for no fall at all.</summary>
    public double? MostRecallDrop { get; init; }
}

/// <summary>
/// A benchmark dataset: its programs, the answer key of the mistakes they hold, which checks count as finding each kind, how
/// deep they are checked, and what a run must reach. Read from a JSON file; its paths are from the file's own folder, or
/// from the dataset folder given when <see cref="NeedsDatasetRoot"/> says its programs live outside the repository.
/// </summary>
public sealed record BenchmarkManifest(string Id, string Title)
{
    public DatasetKind Kind { get; init; } = DatasetKind.Synthetic;

    public IReadOnlyList<BenchmarkSource> Sources { get; init; } = [];

    /// <summary>Files and folders copied beside the programs as they are - tests, helpers - and never checked themselves.</summary>
    public IReadOnlyList<string> Support { get; init; } = [];

    /// <summary>The programs checked, each on its own; every source when none are named.</summary>
    public IReadOnlyList<string> Entries { get; init; } = [];

    /// <summary>The answer key, a CSV file: case_id, defect, line_near and, when they are there, file, severity, injected_statement and note.</summary>
    public string? AnswerKey { get; init; }

    /// <summary>The file the answer key's lines are in, when it has no file column.</summary>
    public string? AnswerKeyFile { get; init; }

    public IReadOnlyList<DefectFamily> Families { get; init; } = [];

    /// <summary>How many lines from a known mistake a finding may be and still be taken as about it.</summary>
    public int LineTolerance { get; init; } = 2;

    public CheckDepth Depth { get; init; } = CheckDepth.Standard;

    /// <summary>Whether the programs are known to be correct, so every finding on them is a false positive.</summary>
    public bool ExpectNoDefects { get; init; }

    public IReadOnlyList<ReviewedFinding> Reviewed { get; init; } = [];

    /// <summary>How many found mistakes' fixes are applied in a copy and checked again, to see the finding go and nothing new come.</summary>
    public int RecheckFixes { get; init; }

    public PairsSpec? Pairs { get; init; }

    public MutationSpec? Mutation { get; init; }

    public BenchmarkGate? Gate { get; init; }

    /// <summary>Whether the programs are outside the repository - QuixBugs, a project of somebody's - so a dataset folder must be given.</summary>
    public bool NeedsDatasetRoot { get; init; }

    /// <summary>Where the manifest was read from: its paths start here unless a dataset folder is given.</summary>
    [JsonIgnore]
    public string Folder { get; init; } = "";

    /// <summary>How manifests and results are written: names in camelCase, choices by name, comments allowed in a manifest.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The manifest in a file, or why it cannot be used.</summary>
    public static (BenchmarkManifest? Manifest, string? Problem) Load(string path)
    {
        try
        {
            var read = JsonSerializer.Deserialize<BenchmarkManifest>(File.ReadAllText(path), Json);
            if (read is null) return (null, $"{Path.GetFileName(path)} holds no manifest");
            if (string.IsNullOrWhiteSpace(read.Id)) return (null, $"{Path.GetFileName(path)} gives the dataset no id");
            if (read.Sources.Count == 0 && read.Pairs is null && read.Mutation is null)
                return (null, $"{Path.GetFileName(path)} names no programs: give sources, pairs or mutation");
            if (read.LineTolerance is < 0 or > 50) return (null, $"{Path.GetFileName(path)}: a line tolerance of {read.LineTolerance} is outside 0 to 50");
            return (read with { Folder = Path.GetDirectoryName(Path.GetFullPath(path))! }, null);
        }
        catch (Exception manifestFailure) when (manifestFailure is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return (null, $"{Path.GetFileName(path)} could not be read: {manifestFailure.Message}");
        }
    }

    /// <summary>A path of the manifest's, from the dataset folder when one is given, else from the manifest's own folder.</summary>
    public string Resolve(string relative, string? datasetRoot) =>
        Path.GetFullPath(Path.Combine(datasetRoot is { Length: > 0 } && NeedsDatasetRoot ? datasetRoot : Folder, relative));

    /// <summary>Where the dataset keeps a source: as stored, else under the name it was supplied under, else under its own.</summary>
    public string StoredPath(BenchmarkSource source, string? datasetRoot) => Resolve(source.StoredAs ?? source.SuppliedAs ?? source.File, datasetRoot);

    /// <summary>The family the answer key's defect name belongs to, matched without regard to case; null when the manifest gives none.</summary>
    public DefectFamily? FamilyOf(string defect) =>
        Families.FirstOrDefault(family => string.Equals(family.Defect.Trim(), defect.Trim(), StringComparison.OrdinalIgnoreCase));
}
