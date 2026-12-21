using System.Security.Cryptography;
using System.Text;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Core.PreciseFixes.Intake;

/// <summary>Which of Axiom's engines found the problem a fix is asked for.</summary>
public enum FindingSource
{
    /// <summary>The compiler, or the language's own check of the code, refused it.</summary>
    CompilerError,

    /// <summary>The program stopped with an error when it was run.</summary>
    RuntimeError,

    /// <summary>A logic check recognised a shape of code that is a mistake wherever it appears.</summary>
    LogicCheck,

    /// <summary>The analyses that follow every value through the code found it, without running it.</summary>
    StaticAnalysis,

    /// <summary>The analyses found it and worked out inputs that make it happen.</summary>
    Counterexample,

    /// <summary>A contract or a stated property is broken.</summary>
    Contract,

    /// <summary>One of the program's own tests failed.</summary>
    FailedTest,

    /// <summary>A sort or search Axiom recognised gave a wrong answer when it was called.</summary>
    Algorithm,

    /// <summary>A check of a page's HTML, CSS or components.</summary>
    Frontend,

    /// <summary>Work the program does more times than it needs to.</summary>
    Performance,

    /// <summary>Anything else: a style suggestion, a warning.</summary>
    Other,
}

/// <summary>
/// Where a finding's code is, said so it can be found again when lines have been put in or taken out above it: its line as
/// written, less its spacing, and which of the lines that read the same it is, counted from the top.
/// </summary>
public sealed record SourceAnchor(string LineText, int Occurrence, int LineWhenFound)
{
    /// <summary>The line the anchored code is on now; null when no line, or not that many, reads that way any more.</summary>
    public int? FindIn(SourceFile source)
    {
        if (LineText.Length == 0) return null;

        var same = Enumerable.Range(1, source.Count).Where(number => Normalised(source.Line(number)) == LineText).ToList();
        if (same.Count == 0) return null;

        // As many as before: the same one of them. Otherwise the one nearest where it was, when only one is nearest.
        if (Occurrence <= same.Count && same.Count == CountWhenFound) return same[Occurrence - 1];
        var nearest = same.OrderBy(number => Math.Abs(number - LineWhenFound)).ToList();
        return nearest.Count == 1 || Math.Abs(nearest[0] - LineWhenFound) != Math.Abs(nearest[1] - LineWhenFound) ? nearest[0] : null;
    }

    /// <summary>How many lines read the same when the anchor was made.</summary>
    public int CountWhenFound { get; init; } = 1;

    public static string Normalised(string? line) => string.Join(' ', (line ?? "").Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries));

    public static SourceAnchor? Of(SourceFile source, int line)
    {
        if (source.Line(line) is not { } text || Normalised(text) is not { Length: > 0 } normalised) return null;

        var same = Enumerable.Range(1, source.Count).Where(number => Normalised(source.Line(number)) == normalised).ToList();
        return new SourceAnchor(normalised, same.IndexOf(line) + 1, line) { CountWhenFound = same.Count };
    }
}

/// <summary>
/// What the fix engine is asked to fix: a finding of any of Axiom's engines, said the same way whatever found it - its rule,
/// language, file, exact place, what it says, the function it is in, and the evidence it rests on.
/// </summary>
/// <param name="FindingId">The finding as the report names it.</param>
/// <param name="StartOffset">Where its code starts in the file's text, after the line's spacing.</param>
/// <param name="EndOffset">Where its code ends, before any spacing at the end of the line.</param>
/// <param name="SymbolId">The function it is in, as the program names it; null when it is outside every function, or that is not known.</param>
/// <param name="EvidenceId">The register's id for what it rests on - EV-3 - when the report has given it one.</param>
public sealed record FixRequest(
    string FindingId, string RuleId, string Language, string FilePath, int StartOffset, int EndOffset, string Description, string? SymbolId, string? EvidenceId)
{
    public required FindingSource Source { get; init; }

    /// <summary>The line the finding is on, as it was found.</summary>
    public int? Line { get; init; }

    /// <summary>Where its code is, to find it again when lines move: null when it has no line.</summary>
    public SourceAnchor? Anchor { get; init; }

    /// <summary>
    /// An id that stays the same when lines are put in above the finding: its rule, file, function, the line as written and
    /// which of the lines that read that way it is - a short SHA-256 of them, not its line number.
    /// </summary>
    public string StableId => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{RuleId}|{Path.GetFileName(FilePath).ToUpperInvariant()}|{SymbolId}|{Anchor?.LineText}|{Anchor?.Occurrence}")))[..16];
}

/// <summary>Turns a finding, whichever engine found it, into a <see cref="FixRequest"/>.</summary>
public static class FixIntake
{
    /// <summary>
    /// The request for a finding, with its exact place in <paramref name="source"/> - the file it is in, read when it was
    /// checked - and the function it is in, from the program's reading when there is one.
    /// </summary>
    public static FixRequest From(Finding finding, SourceFile? source, IrProgram? program = null, string? evidenceId = null)
    {
        var (start, end) = source is not null && finding.Line is { } line ? OffsetsOf(source, line) : (0, 0);
        var language = CodeLanguage.Of(finding.File)?.Name ?? Path.GetExtension(finding.File).TrimStart('.');

        return new FixRequest(finding.Id, finding.RuleId, language, finding.File, start, end, finding.Title,
            FunctionAt(finding, source, program), evidenceId)
        {
            Source = SourceOf(finding),
            Line = finding.Line,
            Anchor = source is not null && finding.Line is { } at ? SourceAnchor.Of(source, at) : null,
        };
    }

    /// <summary>Which engine found a finding, read from its rule and what it holds.</summary>
    public static FindingSource SourceOf(Finding finding) => finding switch
    {
        { RuleId: "test-failed" } => FindingSource.FailedTest,
        { RuleId: "analysis-contract-broken" or "analysis-property-broken" or "analysis-type-hint-broken" } => FindingSource.Contract,
        { RuleId: var id, Witness: not null } when id.StartsWith("analysis-", StringComparison.Ordinal) => FindingSource.Counterexample,
        { RuleId: var id } when id.StartsWith("analysis-", StringComparison.Ordinal) => FindingSource.StaticAnalysis,
        { RuleId: var id } when id.StartsWith("algorithm-", StringComparison.Ordinal) => FindingSource.Algorithm,
        { Kind: FindingKind.Performance } => FindingSource.Performance,
        { RuleId: var id } when FrontendPrefixes.Any(prefix => id.StartsWith(prefix, StringComparison.Ordinal)) => FindingSource.Frontend,
        { Error: not null, Kind: FindingKind.Syntax } => FindingSource.CompilerError,
        { Error: not null } => FindingSource.RuntimeError,
        { RuleId: var id } when id.StartsWith("logic-", StringComparison.Ordinal) => FindingSource.LogicCheck,
        { Kind: FindingKind.Syntax } => FindingSource.CompilerError,
        _ => FindingSource.Other,
    };

    private static readonly string[] FrontendPrefixes = ["css-", "html-", "scss-", "react-", "jsx-", "vue-", "angular-", "visual-", "site-"];

    /// <summary>Where a line's code starts and ends in the file's text: after its spacing, and before any at its end.</summary>
    public static (int Start, int End) OffsetsOf(SourceFile source, int line)
    {
        if (line < 1 || line > source.Count) return (0, 0);

        var offset = 0;
        for (var index = 0; index < line - 1; index++) offset += source.Lines[index].Length + source.LineEnding.Length;

        var text = source.Lines[line - 1];
        var code = text.TrimStart();
        var start = offset + (text.Length - code.Length);
        return (start, start + code.TrimEnd().Length);
    }

    /// <summary>
    /// The function a finding is in: the innermost the program's reading has round its line; else, for Python, Java and
    /// JavaScript, the one their definitions put round it; null outside every function.
    /// </summary>
    private static string? FunctionAt(Finding finding, SourceFile? source, IrProgram? program)
    {
        if (finding.Line is not { } line) return null;

        if (program is not null && IrFunctions.Around(program, finding.File, line) is { } function)
            return function.Name == IrFunction.ModuleBody ? null : IrText.AsWritten(function.FullName);

        if (source is null || line > source.Count) return null;
        try
        {
            return TestRepair.FunctionOfEachLine(source)[line - 1];
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>Finding the function round a line in the program's reading.</summary>
public static class IrFunctions
{
    /// <summary>The innermost function of the file whose lines hold <paramref name="line"/>; null when none does.</summary>
    public static IrFunction? Around(IrProgram program, string file, int line) =>
        program.AllFunctions
            .Where(function => function.Name != IrFunction.ModuleBody && SameFile(function.Span.File, file) &&
                               function.Span.Line <= line && LastLine(function) >= line)
            .OrderByDescending(function => function.Span.Line)
            .FirstOrDefault();

    /// <summary>
    /// The code at the top of the file - a script's own lines, outside every function - when one of its statements is on
    /// <paramref name="line"/>; null otherwise.
    /// </summary>
    public static IrFunction? TopLevelHolding(IrProgram program, string file, int line) =>
        program.AllFunctions.FirstOrDefault(function => function.Name == IrFunction.ModuleBody && SameFile(function.Span.File, file) &&
                                                        IrWalk.Statements(function.Body).Any(statement => statement.Span.Line == line));

    /// <summary>The last line a function's code is on: its span's end, or the last line any of its statements is on.</summary>
    public static int LastLine(IrFunction function)
    {
        var last = Math.Max(function.Span.Line, function.Span.EndLine);
        foreach (var statement in IrWalk.Statements(function.Body)) last = Math.Max(last, Math.Max(statement.Span.Line, statement.Span.EndLine));
        return last;
    }

    private static bool SameFile(string first, string second) =>
        first.Length > 0 && string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
}
