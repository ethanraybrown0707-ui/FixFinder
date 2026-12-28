using FixFinder.Core.Analysis.Diffing;
using FixFinder.Core.Analysis.Dynamic;
using FixFinder.Core.Analysis.Partitioning;
using FixFinder.Core.Checking;

namespace FixFinder.Core;

/// <summary>
/// What Axiom does for each language it reads, worked out from the code that does it. Each column asks the part of Axiom it
/// describes, through the same test that part makes before it starts, about a file of each of the language's kinds - so the
/// table says neither more nor less than Axiom does. Where only some of a language's kinds are covered, the cell names them.
/// </summary>
public static class LanguageCapabilities
{
    /// <summary>A column: its heading, what a "yes" in it says of a language, and how a language's cell is worked out.</summary>
    public sealed record Column(string Heading, string Meaning, Func<CodeLanguage, string> CellOf);

    /// <summary>One language's row: its name, and its cells in the order of <see cref="Columns"/>.</summary>
    public sealed record Row(string Language, IReadOnlyList<string> Cells)
    {
        /// <summary>The cell under a heading of <see cref="Columns"/>.</summary>
        public string CellUnder(string heading) => Cells[Columns.TakeWhile(column => column.Heading != heading).Count()];
    }

    /// <summary>The heading of the column of the languages whose every value is followed.</summary>
    public const string OwnForm = "Axiom's own form";

    /// <summary>What a cell says of a language none of whose files a step covers.</summary>
    public const string NotCovered = "no";

    /// <summary>
    /// The extensions that are a way in to a language's files rather than one of them - a project, a solution, an archive, a
    /// notebook - which no column asks about.
    /// </summary>
    private static readonly IReadOnlySet<string> WaysIn = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jar", ".csproj", ".sln", ".ipynb" };

    public static IReadOnlyList<Column> Columns { get; } =
    [
        new("Built and run", "the program is built where it has to be and run, and its crashes and what it printed are read - " +
                             "otherwise it is only read, as saved",
            language => language.IsOnlyRead ? NotCovered : "yes"),
        new(OwnForm, "read by its language's parser into Axiom's own form, where every value is followed, paths are " +
                                "searched for an input that breaks a line, and proofs are made",
            language => Covered(language, file => ProgramChecker.ReadIntoAxiomsFormAs(file) is not null)),
        new("Shown by running", "a failing input worked out by reading the code is run, to show the mistake happens",
            language => RunCovered(language, file => Confirmation.RunsIn(file) || JavaConfirmation.RunsIn(file) || GoConfirmation.RunsIn(file) ||
                                                     JavaScriptConfirmation.RunsIn(file) || PowerShellConfirmation.RunsIn(file) ||
                                                     RustConfirmation.RunsIn(file))),
        new("Missing value followed back", "after a crash on a missing value - None, null, nil, undefined - a second run follows " +
                                           "it back to the line that gave it",
            language => RunCovered(language, file => language.ParserIds.Any(parser => ProgramChecker.FollowsMissingValueIn(parser, file)))),
        new("What if nothing", "a copy in which a function gives back nothing is run, to say what the program does with it",
            language => RunCovered(language, file => WhatIfMissing.CanAsk(file) ||
                                                     ProgramChecker.ReadIntoAxiomsFormAs(file) is { } read && WhatIfNone.CanAsk(read))),
        new("Fix's effect", "what a fix changes in what the program does is worked out, by reading the file before and after it",
            language => Covered(language, FixDiffs.Supports)),
        new("Read in parts", "a file too large to read whole on the computer checking it is read in parts, every line of it",
            language => Covered(language, PartitionedAnalysis.CanReadInParts)),
    ];

    /// <summary>Every language Axiom reads, each with its cells.</summary>
    public static IReadOnlyList<Row> Rows() =>
    [
        .. CodeLanguage.All.Where(language => !language.IsAny)
            .Select(language => new Row(language.Name, [.. Columns.Select(column => column.CellOf(language))])),
    ];

    /// <summary>The table as Markdown, as the README shows it.</summary>
    public static IReadOnlyList<string> MarkdownTable()
    {
        var lines = new List<string>
        {
            "| Language | " + string.Join(" | ", Columns.Select(column => column.Heading)) + " |",
            "|---|" + string.Concat(Columns.Select(_ => "---|")),
        };
        lines.AddRange(Rows().Select(row => "| " + row.Language + " | " + string.Join(" | ", row.Cells) + " |"));
        return lines;
    }

    /// <summary>
    /// The table as `axiom --languages` prints it: one line for each language, in columns as wide as their widest cell, and
    /// what each column says beneath.
    /// </summary>
    public static IReadOnlyList<string> Said()
    {
        var rows = Rows();
        var headings = new List<string> { "Language" };
        headings.AddRange(Columns.Select(column => column.Heading));
        var widths = headings.Select((heading, index) =>
            Math.Max(heading.Length, rows.Max(row => (index == 0 ? row.Language : row.Cells[index - 1]).Length))).ToList();

        string Line(IReadOnlyList<string> cells) => string.Join("  ", cells.Select((cell, index) => cell.PadRight(widths[index]))).TrimEnd();

        var lines = new List<string>
        {
            $"What Axiom does for each of the {rows.Count} languages it reads, worked out from the code that does it:",
            "",
            Line(headings),
        };
        lines.AddRange(rows.Select(row => Line([row.Language, .. row.Cells])));
        lines.Add("");
        lines.Add("A cell that names extensions covers files of those kinds alone. What each column says:");
        lines.AddRange(Columns.Select(column => $"  {column.Heading}: {column.Meaning}."));
        lines.Add("");
        lines.AddRange(LanguageInventory.Said());
        return lines;
    }

    /// <summary>
    /// Whether a part of Axiom covers the language: "yes" when it covers a file of every one of its kinds, "no" when none, and
    /// otherwise the kinds it covers - a way in to files of the language left out of the asking.
    /// </summary>
    private static string Covered(CodeLanguage language, Func<string, bool> covers)
    {
        var kinds = language.Extensions.Where(extension => !WaysIn.Contains(extension)).ToList();
        var covered = kinds.Where(extension => covers("program" + extension)).ToList();
        return covered.Count == 0 ? NotCovered : covered.Count == kinds.Count ? "yes" : string.Join(", ", covered);
    }

    /// <summary>As <see cref="Covered"/>, for a part of Axiom that runs the program: a language that is only read has none.</summary>
    private static string RunCovered(CodeLanguage language, Func<string, bool> covers) => language.IsOnlyRead ? NotCovered : Covered(language, covers);
}
