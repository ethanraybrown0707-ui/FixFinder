using FixFinder.Core;
using FixFinder.Core.Analysis.Measures;
using FixFinder.Core.Analysis.Recognition;
using FixFinder.Core.Checking;
using FixFinder.Core.Engine;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Reporting;

namespace FixFinder.Presentation;

/// <summary>A fact or a measure of the program open, with what it is of, or why it is not there.</summary>
public sealed record ProgramFact(string Name, string Value, string Note = "");

/// <summary>A part of a report: its name, what its lines are out of, and the lines.</summary>
public sealed record ReportPart(string Title, IReadOnlyList<string> Lines, string Note = "");

/// <summary>The program open itself: its measures, what the analysis said of it, what it printed, and its code.</summary>
public sealed class ProgramPage : PageModel
{
    /// <summary>
    /// The largest file shown whole, in bytes. Past it the lines around the one asked for are shown, as laying out a whole file of hundreds
    /// of thousands of lines would hold the window up.
    /// </summary>
    private const long LargestShownWhole = 2_000_000;

    private const int LinesShownOfALargeFile = 4_000;

    private readonly IDesktop _desktop;
    private string? _exploredFolder;

    public ProgramPage(AnalysisSession session, IDesktop desktop) : base(session)
    {
        _desktop = desktop;
        OpenLog = new Press(() =>
        {
            if (Session.LogPath is { } log && _desktop.Open(log) is { } problem) _ = _desktop.TellAsync(problem);
        });
    }

    public Press OpenLog { get; }

    private string? File => Session.OpenFile;

    private HeldAnalysis? Held => Session.OpenReport;

    private CheckRecord? Record => Held?.Record ?? (File is { } file ? Session.History.LastTime(file) : null);

    public bool HasProgram => File is not null;

    public bool HasNoProgram => !HasProgram;

    public string Name => Session.NameOf(File);

    public string Place => File is null ? "" : Session.IsPasted(File) ? $"Saved as {File} to be analysed" : File;

    /// <summary>What <see cref="Measures"/>, <see cref="Facts"/> and <see cref="Parts"/> were written from: they are written again only when it is another.</summary>
    private (string? File, HeldAnalysis? Held, CheckRecord? Record) _described;

    public IReadOnlyList<ProgramFact> Measures { get; private set; } = [];

    public IReadOnlyList<ProgramFact> Facts { get; private set; } = [];

    /// <summary>Everything else the analysis said of the program, each part only where it has something to say.</summary>
    public IReadOnlyList<ReportPart> Parts { get; private set; } = [];

    private void Describe()
    {
        var now = (File, Held, Record);
        if (now == _described) return;
        _described = now;
        Measures = MeasuresOf(Record);
        Facts = File is { } file ? FactsOf(file) : [];
        Parts = Held is { Report: var report } ? [.. AllPartsOf(report).Where(part => part.Lines.Count > 0)] : [];
    }

    private static IReadOnlyList<ProgramFact> MeasuresOf(CheckRecord? record)
    {
        const string notYet = "Not analysed yet";
        var size = record?.Size;
        var noSize = record is null ? notYet : record.Depth is null ? "Analysed before Axiom kept its size" : "Its code could not be read";
        string Count(int? count) => count?.ToString("N0") ?? Shown.NotKept;
        return
        [
            new("Health", Count(record?.Health), record is null ? notYet : record.Health is null ? "Analysed before Axiom kept a health score"
                : record.Depth == CheckDepth.Quick ? "Out of 100, from reading the code only" : "Out of 100"),
            new("Findings", record is null ? Shown.NotKept : Count(record.Errors + record.Warnings + record.Suggestions), record is null ? notYet
                : $"{Shown.Counted(record.Errors, "error", "errors")}, {Shown.Counted(record.Warnings, "warning", "warnings")}, {Shown.Counted(record.Suggestions, "suggestion", "suggestions")}"),
            new("Actions", Count(record?.Actions), record is null ? notYet : record.Actions is null ? "Analysed before Axiom counted actions" : "Each one fix for every finding one rule made"),
            new("Files", Count(size?.Files), size is null ? noSize : "Its own files Axiom read"),
            new("Lines of code", Count(size?.Lines), size is null ? noSize : "Lines that are not blank"),
            new("Classes", Count(size?.Classes), size is null ? noSize : size.Classes is null ? "Not measured for this language" : "As Axiom reads them"),
            new("Functions", Count(size?.Functions), size is null ? noSize : size.Functions is null ? "Not measured for this language" : "Named functions and methods"),
        ];
    }

    private IReadOnlyList<ProgramFact> FactsOf(string file)
    {
        var record = Record;
        var launch = TargetFactory.FromFile(file);
        var managers = ProjectFolder.PackageManagersOf(file);
        return
        [
            new("Language", Held?.LanguageSaid ?? CodeLanguage.Of(file)?.Name ?? "Worked out from the code when it is analysed"),
            new("How it runs", launch.Ok ? launch.Explanation : launch.Problem ?? "It cannot be run."),
            new("Package managers", managers.Count == 0 ? "None found beside it" : string.Join(", ", managers.Select(seen => seen.Said))),
            new("Last analysed", record is null ? "Not yet" : record.When.ToLocalTime().ToString("d MMMM yyyy, HH:mm")),
            new("Depth", record is null ? "Not yet" : Shown.DepthOf(record.Depth)),
            new("Analyses kept", Session.History.ChecksOf(file).Count.ToString("N0")),
        ];
    }

    public bool HasReport => Held is not null;

    public string SyntaxSaid => Held?.Report.SyntaxSummary ?? "Not analysed in this session";

    public string LogicSaid => Held?.Report.LogicSummary ?? "Not analysed in this session";

    public string HealthSaid => Held?.HealthSaid is { } health ? $"Health {health}" : "";

    public bool HasHealthSaid => HealthSaid.Length > 0;

    public string SinceLastSaid => Held?.SinceLastSaid ?? "";

    public bool HasSinceLast => SinceLastSaid.Length > 0;

    /// <summary>The findings the last analysis made and this one did not, where that one was made in this session and so has their names.</summary>
    public IReadOnlyList<string> FixedSinceLast => [.. (Held?.Comparison?.Fixed ?? []).Select(finding => $"Fixed: {finding.Title} ({FindingText.Location(finding)})")];

    public IReadOnlyList<string> Recurring => Held?.Recurring ?? [];

    public IReadOnlyList<string> Notes => [.. Session.SaidOfTheFix, .. Held?.Notes ?? []];

    public bool HasNotes => Notes.Count > 0;

    public IReadOnlyList<HeatOfFile> CriticalityMap => Held?.Report.CriticalityMap ?? [];

    public bool HasCriticalityMap => CriticalityMap.Count > 0;

    private static IEnumerable<ReportPart> AllPartsOf(CheckReport report) =>
    [
        new("What was looked for", report.Coverage.LookedFor),
        new("What was not looked for", report.Coverage.NotLookedFor),
        new("Evidence", [.. EvidenceRegister.Of(report.Findings, report.Recognised, report.Tried).Observations.Select(FindingText.Observed)]),
        new("Which functions to look at first", report.Priority, report.PriorityOutOf ?? ""),
        new("How critical each function is", [.. report.Criticality, .. report.CriticalityByFile.Select(file => $"By file: {file}"), .. report.HistoricalRisk is { } risk ? [risk] : Array.Empty<string>()],
            report.CriticalityOutOf ?? ""),
        new("How suspicious each function looks", report.Suspicion),
        new("How far each function's analysis goes", report.Escalation),
        new("How complex each function is", report.Complexity),
        new("What the rest relies on most", report.ReliedOn),
        new("How the files use each other", report.FileMap),
        new("How often its files have changed", report.OftenChanged),
        new("The algorithms recognised in it", [.. report.Recognised.Select(SaidOf)]),
        new("Properties checked", [.. report.Proofs.Select(proof => new ProofRow(proof)).Select(SaidOf)]),
        new("Inputs to try, one for each way through the program", [.. report.Tried.Select(tried => new TriedInputRow(tried)).Select(tried => $"Typing {tried.TypedSaid}\n{tried.PrintedText}")]),
        new("Failing inputs kept from earlier analyses", report.RanAgain),
        new("What if a function gave back nothing", report.WhatIf),
        new("How the pages look since the last analysis", report.VisualChanges),
    ];

    private static string SaidOf(AlgorithmSeen seen)
    {
        var row = new AlgorithmSeenRow(seen);
        return string.Join("\n", new[] { row.Title, row.HowItWorks, row.WhatToKnow, row.Tried }.Where(said => said.Length > 0));
    }

    private static string SaidOf(ProofRow proof) =>
        string.Join("\n", new[] { proof.Said, proof.WayText, proof.RestsOnText, proof.SolversSaid, proof.QuestionsText }.Where(said => said.Length > 0));

    public IReadOnlyList<OutputRow> Output => Session.Output;

    public bool HasOutput => Output.Count > 0;

    public bool HasNoOutput => !HasOutput;

    public string LogSaid => Session.LogPath is { } log ? log : "";

    public bool HasLog => LogSaid.Length > 0;

    /// <summary>The code in the program's folder, as a tree.</summary>
    public IReadOnlyList<ExplorerEntry> Folder { get; private set; } = [];

    public string FolderSaid { get; private set; } = "";

    /// <summary>The files of the program open the explorer lists, which the search finds too.</summary>
    public IReadOnlyList<string> Files { get; private set; } = [];

    public override void Refresh()
    {
        Describe();
        base.Refresh();
        if (File is { } file) _ = ExploreAsync(Path.GetDirectoryName(file) ?? file);
    }

    /// <summary>Lists the code in the program's folder, read away from the window, as a big folder takes a moment.</summary>
    private async Task ExploreAsync(string folder)
    {
        if (AnalysisSession.SameFile(folder, _exploredFolder)) return;
        _exploredFolder = folder;
        (Folder, Files, FolderSaid) = ([], [], "Reading the folder…");
        CloseCode();

        var explored = await Task.Run(() => ProjectFolder.Explore(folder));
        if (!AnalysisSession.SameFile(folder, _exploredFolder)) return;

        Folder = explored.Children;
        Files = [.. FilesOf(explored)];
        FolderSaid = Files.Count == 0
            ? "No file Axiom can analyse is in its folder."
            : $"{Shown.Counted(Files.Count, "file", "files")} Axiom can analyse in {explored.Name}" +
              (Files.Count >= ProjectFolder.MostEntries ? $", of which the first {ProjectFolder.MostEntries} are listed" : "") +
              ". Build output, dependencies and caches are left out.";
        AllChanged();
    }

    private static IEnumerable<string> FilesOf(ExplorerEntry entry) => entry.IsFolder ? entry.Children.SelectMany(FilesOf) : [entry.Path];

    private ExplorerEntry? _entry;

    /// <summary>The file or folder chosen in the tree; a file is shown beside it.</summary>
    public ExplorerEntry? Entry
    {
        get => _entry;
        set
        {
            if (Set(ref _entry, value) && value is { IsFolder: false }) ShowCode(value.Path, 0);
        }
    }

    public string CodeTitle { get; private set; } = "";

    public string CodeSaid { get; private set; } = "";

    public IReadOnlyList<CodeLine> Code { get; private set; } = [];

    /// <summary>The line asked for, among those shown, for the view to bring into sight; null where none was.</summary>
    public CodeLine? CodeLineAskedFor { get; private set; }

    public bool HasCode => CodeTitle.Length > 0;

    private void CloseCode() => (CodeTitle, CodeSaid, Code, CodeLineAskedFor) = ("", "", [], null);

    /// <summary>Shows a file of the program, with its lines numbered, and <paramref name="line"/> in sight when it is above 0.</summary>
    public void ShowCode(string path, int line)
    {
        CloseCode();
        CodeTitle = Path.GetFileName(path);
        try
        {
            var size = new FileInfo(path).Length;
            if (size > SourceFile.LargestRead)
                CodeSaid = $"It is larger than {SourceFile.LargestRead / 1048576} MB, the most Axiom reads whole, so it is not shown here. Open it in your editor.";
            else ShowLines(path, System.IO.File.ReadAllLines(path), size, line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            CodeSaid = $"It could not be read: {ex.Message}";
        }

        AllChanged();
    }

    private void ShowLines(string path, string[] lines, long size, int asked)
    {
        var (first, last) = (1, lines.Length);
        var isAsked = asked > 0 && asked <= lines.Length;
        if (size > LargestShownWhole && lines.Length > LinesShownOfALargeFile)
        {
            first = Math.Clamp((isAsked ? asked : 1) - LinesShownOfALargeFile / 2, 1, lines.Length - LinesShownOfALargeFile + 1);
            last = first + LinesShownOfALargeFile - 1;
        }

        Code = CodeLine.Of(lines[(first - 1)..last], path, first, isAsked ? asked : null);
        CodeLineAskedFor = Code.FirstOrDefault(shown => shown.IsMarked);
        var part = first == 1 && last == lines.Length ? "" : $", lines {first:N0} to {last:N0} shown as the file is large";
        CodeSaid = (isAsked ? $"Line {asked:N0} of {lines.Length:N0}" : Shown.Counted(lines.Length, "line", "lines")) + part;
    }
}
