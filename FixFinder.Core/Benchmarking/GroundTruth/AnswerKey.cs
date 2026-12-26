using System.Security.Cryptography;
using System.Text;
using FixFinder.Core.Benchmarking.Manifests;

namespace FixFinder.Core.Benchmarking.GroundTruth;

/// <summary>
/// One known mistake: where it is, what kind, how sure it is to be one, and which checks count as finding it.
/// </summary>
/// <param name="Id">The answer key's own id for it: its case_id.</param>
/// <param name="File">The file it is in, from the dataset's folder, with forward slashes.</param>
/// <param name="Statement">The code the answer key says was put there, when it says.</param>
public sealed record ExpectedDefect(string Id, string File, int Line, string Defect, string Severity, string? Statement, string? Note,
    TruthClass Class, IReadOnlyList<string> AcceptedRules, string Category);

/// <summary>Whether the answer key's lines hold what it says was put there - a key a line out would score every check wrong.</summary>
/// <param name="Checked">How many of its mistakes say what code was put there, and so could be checked.</param>
/// <param name="AtTheLine">Of those, how many hold it on exactly the line the key gives.</param>
/// <param name="Nearby">How many hold it within the line tolerance, not on the line.</param>
/// <param name="NotFound">The ids of those whose code is not within the tolerance at all.</param>
public sealed record KeyCheck(int Checked, int AtTheLine, int Nearby, IReadOnlyList<string> NotFound)
{
    public static readonly KeyCheck NothingToCheck = new(0, 0, 0, []);
}

/// <summary>
/// The answer key of a dataset: every known mistake in it, the SHA-256 of what it was read from, and what could not be used.
/// </summary>
public sealed record AnswerKey(IReadOnlyList<ExpectedDefect> Defects, string Hash, IReadOnlyList<string> Problems)
{
    public static readonly AnswerKey None = new([], "", []);

    /// <summary>
    /// The mistakes listed in a CSV answer key, each given its family's class and accepted checks from the manifest. A column
    /// may be named as the 150-defect key names it - case_id, line_near, injected_statement - or plainly: id, line, statement.
    /// </summary>
    public static AnswerKey ReadCsv(string path, BenchmarkManifest manifest)
    {
        var bytes = File.ReadAllBytes(path);
        var rows = Csv.Rows(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        var problems = new List<string>();
        if (rows.Count == 0) return new AnswerKey([], HashOf(bytes), [$"{Path.GetFileName(path)} is empty"]);

        var header = rows[0].Select(name => name.Trim().ToLowerInvariant()).ToList();
        int Column(params string[] names) => names.Select(name => header.IndexOf(name)).FirstOrDefault(index => index >= 0, -1);
        var idColumn = Column("case_id", "id", "case");
        var defectColumn = Column("defect", "defect_category", "category", "family", "kind");
        var lineColumn = Column("line_near", "line");
        var fileColumn = Column("file", "path");
        var severityColumn = Column("severity");
        var statementColumn = Column("injected_statement", "seeded_statement", "statement", "code");
        var noteColumn = Column("note", "notes", "qualification");
        if (idColumn < 0 || defectColumn < 0 || lineColumn < 0)
            return new AnswerKey([], HashOf(bytes), [$"{Path.GetFileName(path)} needs columns for the id, the defect and the line; it has {string.Join(", ", header)}"]);

        var defaultFile = manifest.AnswerKeyFile ?? (manifest.Entries.Count == 1 ? manifest.Entries[0] : manifest.Sources.Count == 1 ? manifest.Sources[0].File : null);
        var defects = new List<ExpectedDefect>();
        foreach (var (row, rowNumber) in rows.Skip(1).Select((row, index) => (row, index + 2)))
        {
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            string? Cell(int column) => column >= 0 && column < row.Count && row[column].Trim() is { Length: > 0 } cell ? cell : null;

            if (!int.TryParse(Cell(lineColumn), out var line) || line < 1)
            {
                problems.Add($"row {rowNumber}: its line, \"{Cell(lineColumn)}\", is not a line number, so it is left out");
                continue;
            }

            var file = Cell(fileColumn) ?? defaultFile;
            if (file is null)
            {
                problems.Add($"row {rowNumber}: it names no file, and the dataset has more than one, so it is left out");
                continue;
            }

            var defect = Cell(defectColumn) ?? "";
            var family = manifest.FamilyOf(defect);
            if (family is null && !problems.Any(problem => problem.Contains($"\"{defect}\"", StringComparison.Ordinal)))
                problems.Add($"the defect \"{defect}\" has no family in the manifest, so no check counts as finding it - only a finding on its line is counted, as a place matched");

            defects.Add(new ExpectedDefect(Cell(idColumn) ?? $"row {rowNumber}", Normalised(file), line, defect, Cell(severityColumn) ?? "", Cell(statementColumn), Cell(noteColumn),
                family?.Class ?? TruthClass.Heuristic, family?.AcceptedRules ?? [], family?.Category ?? ""));
        }

        var repeated = defects.GroupBy(defect => defect.Id).Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        if (repeated.Count > 0) problems.Add($"{repeated.Count} ids are used more than once: {string.Join(", ", repeated.Take(5))}");
        return new AnswerKey(defects, HashOf(bytes), problems);
    }

    /// <summary>
    /// The answer key of a pairs dataset: for each program whose corrected version differs from it, a mistake at the first of
    /// its lines the correction changes - or, when the correction only adds lines, at the line they are added after.
    /// </summary>
    public static AnswerKey FromPairs(IReadOnlyList<(string Program, string Buggy, string Correct)> pairs, BenchmarkManifest manifest)
    {
        var defects = new List<ExpectedDefect>();
        var hashed = new StringBuilder();
        foreach (var (program, buggyPath, correctPath) in pairs)
        {
            var buggy = File.ReadAllLines(buggyPath);
            var correct = File.ReadAllLines(correctPath);
            hashed.Append(program).Append('\n').Append(string.Join('\n', correct)).Append('\n');
            if (LineDiff.FirstChangedLine(buggy, correct) is not { } line) continue;

            var family = manifest.Families.FirstOrDefault();
            defects.Add(new ExpectedDefect(program, Normalised(program), line, family?.Defect ?? "differs from the corrected version", "",
                buggy.Length >= line ? buggy[line - 1].Trim() : null, $"the corrected version changes line {line}",
                family?.Class ?? TruthClass.ContractDependent, family?.AcceptedRules ?? ["*"], family?.Category ?? ""));
        }

        return new AnswerKey(defects, HashOf(Encoding.UTF8.GetBytes(hashed.ToString())), []);
    }

    /// <summary>
    /// Checks the key's lines against the programs as supplied: each mistake that says what code was put there should hold it
    /// on its line. Spacing is not compared, as a CSV cell rarely keeps a line's indentation.
    /// </summary>
    public KeyCheck CheckAgainst(Func<string, IReadOnlyList<string>?> linesOf, int tolerance)
    {
        var checkedCount = 0;
        var atTheLine = 0;
        var nearby = 0;
        var notFound = new List<string>();
        var read = new Dictionary<string, IReadOnlyList<string>?>(StringComparer.OrdinalIgnoreCase);
        foreach (var defect in Defects.Where(defect => defect.Statement is { Length: > 0 }))
        {
            if (!read.TryGetValue(defect.File, out var lines)) read[defect.File] = lines = linesOf(defect.File);
            if (lines is null) continue;

            checkedCount++;
            var wanted = Squeezed(defect.Statement!);
            bool Holds(int line) => line >= 1 && line <= lines.Count && Squeezed(lines[line - 1]).Contains(wanted, StringComparison.Ordinal);
            if (Holds(defect.Line)) atTheLine++;
            else if (Enumerable.Range(1, tolerance).Any(distance => Holds(defect.Line - distance) || Holds(defect.Line + distance))) nearby++;
            else notFound.Add(defect.Id);
        }

        return new KeyCheck(checkedCount, atTheLine, nearby, notFound);
    }

    private static string Squeezed(string code) => string.Concat(code.Where(character => !char.IsWhiteSpace(character)));

    /// <summary>A dataset path as the results write it: forward slashes, no leading ./.</summary>
    public static string Normalised(string path) => path.Replace('\\', '/').TrimStart('.', '/');

    private static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

/// <summary>Reads CSV as RFC 4180 writes it: commas between cells, a cell in double quotes may hold commas, line breaks and doubled quotes.</summary>
public static class Csv
{
    public static IReadOnlyList<IReadOnlyList<string>> Rows(string text)
    {
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;
        for (var position = 0; position < text.Length; position++)
        {
            var character = text[position];
            if (inQuotes)
            {
                if (character == '"' && position + 1 < text.Length && text[position + 1] == '"')
                {
                    cell.Append('"');
                    position++;
                }
                else if (character == '"') inQuotes = false;
                else cell.Append(character);
                continue;
            }

            switch (character)
            {
                case '"':
                    inQuotes = true;
                    break;
                case ',':
                    row.Add(cell.ToString());
                    cell.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(cell.ToString());
                    cell.Clear();
                    rows.Add(row);
                    row = [];
                    break;
                default:
                    cell.Append(character);
                    break;
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }
}

/// <summary>Where two versions of a file first differ, by the longest run of lines they share.</summary>
public static class LineDiff
{
    /// <summary>
    /// The first line of <paramref name="before"/> that <paramref name="after"/> changes or takes away; when it only adds
    /// lines, the line they come after (1 when they come first). Null when the two are the same, spacing at line ends aside.
    /// </summary>
    public static int? FirstChangedLine(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        var same = 0;
        while (same < before.Count && same < after.Count && before[same].TrimEnd() == after[same].TrimEnd()) same++;
        if (same == before.Count && same == after.Count) return null;

        var sameAtTheEnd = 0;
        while (sameAtTheEnd < before.Count - same && sameAtTheEnd < after.Count - same &&
               before[before.Count - 1 - sameAtTheEnd].TrimEnd() == after[after.Count - 1 - sameAtTheEnd].TrimEnd()) sameAtTheEnd++;

        var changedInBefore = before.Count - same - sameAtTheEnd;
        return changedInBefore > 0 ? same + 1 : Math.Max(1, same);
    }
}
