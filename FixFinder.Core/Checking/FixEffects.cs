using FixFinder.Core.Analysis.ResourceBudgets;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Core.Checking;

/// <summary>A mistake the code-reading checks find, as a file is compared before and after a fix: the check that finds it, and its line.</summary>
public readonly record struct CodeFindingPlace(string RuleId, int Line);

/// <summary>What the code-reading checks found in one file read on its own.</summary>
/// <param name="Found">Each mistake found, by its check and its line.</param>
/// <param name="AnalysesRead">
/// Whether the file's language could be read for the analyses that follow every value through it; when it could not, only
/// its logic patterns were checked, and nothing follows about an analysis's findings.
/// </param>
/// <param name="PartsNotRead">How many parts of the file its language's parser could not read, and so were not checked.</param>
public sealed record CodeReading(IReadOnlySet<CodeFindingPlace> Found, bool AnalysesRead, int PartsNotRead = 0)
{
    /// <summary>What each mistake found says, by its check and its line - the first said, when a check finds two on one line.</summary>
    public IReadOnlyDictionary<CodeFindingPlace, string> Said { get; init; } = new Dictionary<CodeFindingPlace, string>();

    /// <summary>
    /// The McCabe complexity of each function in the file, in the order the analyses read them; empty when they could not
    /// read its language.
    /// </summary>
    public IReadOnlyList<FunctionComplexity> Complexity { get; init; } = [];
}

/// <summary>A function's McCabe complexity in one reading of a file: the function, as the pages name it, and where it starts.</summary>
public readonly record struct FunctionComplexity(string Function, int Line, int Value);

/// <summary>A problem found in a file with a fix made that was not found in it as it is: its check, its line with the fix made, and what it says.</summary>
public sealed record ProblemBrought(string RuleId, int Line, string Said);

/// <summary>A function whose McCabe complexity a fix changes: its complexity as it is, and with the fix made.</summary>
public sealed record ComplexityChange(string Function, int AsItIs, int WithTheFix);

/// <summary>
/// What a fix was measured to do to its file, besides the findings it removes: the file read again with the fix made, in a
/// copy, beside a copy as it is, by the same code-reading checks.
/// </summary>
/// <param name="Brought">Each problem found with the fix made that was not found as it is, by its line with the fix made.</param>
/// <param name="ComplexityChanged">Each function whose McCabe complexity the fix changes, in the order they are written.</param>
/// <param name="ComplexityMeasured">Whether the analyses read both copies, so that each function's complexity could be compared.</param>
/// <param name="ReadsLessWell">
/// Whether the file read less well with the fix made - its parser could no longer read it, or read less of it - so that
/// nothing in the two readings could be compared.
/// </param>
public sealed record FixImpact(IReadOnlyList<ProblemBrought> Brought, IReadOnlyList<ComplexityChange> ComplexityChanged, bool ComplexityMeasured, bool ReadsLessWell);

/// <summary>
/// What making a finding's fix does to the other findings in its file. The file is read again by the same code-reading
/// checks - its logic patterns and the analyses that follow every value through it - from a copy with the fix made, and
/// from a copy as it is; each mistake they find in the copy as it is, and no longer find in the copy with the fix, is one
/// the fix removes too.
/// </summary>
/// <remarks>
/// Both copies are read on their own and the same way, so the fix is the only difference between them: a finding the
/// check of the whole program made only through another of its files is found in neither copy, and is never said to be
/// removed. A finding on a line the fix changes is left out, since that line is no longer there to be checked as it
/// was. Nothing is run: the copies are only read, in a folder of their own under the temporary directory, deleted
/// afterwards, and the program's own files are never written to.
/// </remarks>
public static class FixEffects
{
    private static string Root => Path.Combine(Path.GetTempPath(), "FixFinder-effects");

    /// <summary>
    /// Reads <paramref name="lines"/> - the file as it is, or with a fix made - from a copy of <paramref name="source"/>
    /// under its own name, with its logic patterns and, when <paramref name="readProgram"/> can read its language, its
    /// analyses. Null when the copy could not be made.
    /// </summary>
    /// <param name="readProgram">Reads files with their own language's parser; null when that language cannot be read.</param>
    /// <param name="notBefore">
    /// For a large file, what has to finish before it is read - the check's own reading of the program - so the two are
    /// never held at once; a large file is also read only in its turn, <see cref="LargeFileTurns"/>.
    /// </param>
    public static async Task<CodeReading?> ReadAsync(SourceFile source, IReadOnlyList<string> lines, Func<IReadOnlyList<string>, Task<IrProgram>?> readProgram,
        CancellationToken cancellationToken, Task? notBefore = null)
    {
        var folder = Path.Combine(Root, Guid.NewGuid().ToString("N")[..12]);
        using var largeFileTurn = source.IsLarge ? await LargeFileTurns.TakeAsync(notBefore, cancellationToken) : null;

        try
        {
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, Path.GetFileName(source.Path));
            await File.WriteAllBytesAsync(copy, source.Render(lines), cancellationToken);
            if (SourceFile.Read(copy) is not { } copied) return null;

            var found = new HashSet<CodeFindingPlace>();
            var said = new Dictionary<CodeFindingPlace, string>();
            var complexity = new List<FunctionComplexity>();
            var analysesRead = false;
            var partsNotRead = 0;

            void Keep(CodeFindingPlace place, string message)
            {
                found.Add(place);
                said.TryAdd(place, message);
            }

            foreach (var pattern in LogicPatterns.Scan(copied)) Keep(new CodeFindingPlace(pattern.PatternId, pattern.Line), pattern.Message);

            if (readProgram([copy]) is { } reading && await reading is { NotRead: null } program)
            {
                analysesRead = true;
                partsNotRead = program.Problems.Count;
                foreach (var analysed in AbstractChecks.Run(program, new SourceText()))
                {
                    if (SamePath(analysed.Span.File, copy)) Keep(new CodeFindingPlace(analysed.CheckId, analysed.Span.Line), analysed.Message);
                }

                complexity.AddRange(program.AllFunctions
                    .Where(function => function.Span.File is { Length: > 0 } written && SamePath(written, copy))
                    .Select(function => new FunctionComplexity(NameOf(function), function.Span.Line, Analysis.Measures.Complexity.Of(function).Value)));
            }

            return new CodeReading(found, analysesRead, partsNotRead) { Said = said, Complexity = complexity };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The mistakes found in the file as it is that are no longer found with <paramref name="fix"/> made, each on its line
    /// as the file has it now, in the order of their lines. One on a line the fix changes is never among them, and an
    /// analysis's finding is only when both readings could follow the values. A fix after which the file reads less well
    /// than it did - its parser could no longer read it, or read less of it - removes nothing: the checks could not see
    /// what they saw before, which says nothing about the mistakes there.
    /// </summary>
    public static IReadOnlyList<CodeFindingPlace> RemovedBy(LocalFix fix, SourceFile source, CodeReading asItIs, CodeReading withTheFix)
    {
        if (ReadsLessWell(asItIs, withTheFix)) return [];

        var (firstChanged, lastChanged, shift) = ChangedLines(fix, source);
        var analysesCompared = asItIs.AnalysesRead && withTheFix.AnalysesRead;
        var removed = new List<CodeFindingPlace>();

        foreach (var place in asItIs.Found)
        {
            if (IsAnalysis(place) && !analysesCompared) continue;
            if (place.Line >= firstChanged && place.Line <= lastChanged) continue;

            var lineWithTheFix = place.Line < firstChanged ? place.Line : place.Line + shift;
            if (!withTheFix.Found.Contains(place with { Line = lineWithTheFix })) removed.Add(place);
        }

        return [.. removed.OrderBy(place => place.Line).ThenBy(place => place.RuleId, StringComparer.Ordinal)];
    }

    /// <summary>
    /// What <paramref name="fix"/> was measured to do to its file besides what it removes: each problem found with it made
    /// that was not found as it is, and each function whose complexity it changes.
    /// </summary>
    /// <remarks>
    /// A problem on a line the fix leaves as it was is new when the same check did not find it on that line as it is. One on
    /// a line the fix writes is new when that check found nothing on the lines the fix replaces, as no line written can be
    /// matched to one replaced. An analysis's problem is compared only when the analyses read both copies. A function is
    /// matched by its name and, for two of one name, by which of them it is; one only in either copy is not compared. A fix
    /// after which the file reads less well than it did is measured as doing nothing, and says so.
    /// </remarks>
    public static FixImpact ImpactOf(LocalFix fix, SourceFile source, CodeReading asItIs, CodeReading withTheFix)
    {
        if (ReadsLessWell(asItIs, withTheFix)) return new FixImpact([], [], ComplexityMeasured: false, ReadsLessWell: true);

        var (firstChanged, lastChanged, shift) = ChangedLines(fix, source);
        var lastWritten = lastChanged + shift;
        var analysesCompared = asItIs.AnalysesRead && withTheFix.AnalysesRead;
        var checksOnTheReplacedLines = asItIs.Found
            .Where(place => place.Line >= firstChanged && place.Line <= lastChanged)
            .Select(place => place.RuleId)
            .ToHashSet(StringComparer.Ordinal);

        var brought = new List<ProblemBrought>();
        foreach (var place in withTheFix.Found)
        {
            if (IsAnalysis(place) && !analysesCompared) continue;

            var foundAsItIs = place.Line >= firstChanged && place.Line <= lastWritten
                ? checksOnTheReplacedLines.Contains(place.RuleId)
                : asItIs.Found.Contains(place with { Line = place.Line < firstChanged ? place.Line : place.Line - shift });
            if (!foundAsItIs) brought.Add(new ProblemBrought(place.RuleId, place.Line, withTheFix.Said.GetValueOrDefault(place, "")));
        }

        var complexityAsItIs = ByNameAndTurn(asItIs.Complexity);
        var complexityChanged = ByNameAndTurn(withTheFix.Complexity)
            .Where(function => complexityAsItIs.TryGetValue(function.Key, out var before) && before.Value != function.Value.Value)
            .Select(function => new ComplexityChange(function.Key.Function, complexityAsItIs[function.Key].Value, function.Value.Value))
            .ToList();

        return new FixImpact(
            [.. brought.OrderBy(problem => problem.Line).ThenBy(problem => problem.RuleId, StringComparer.Ordinal)],
            complexityChanged, ComplexityMeasured: analysesCompared, ReadsLessWell: false);
    }

    /// <summary>
    /// The lines of the file a fix really changes - its own lines, less those it keeps as they were at either end - and how
    /// many lines further down the lines after them are with the fix made. A fix that only adds lines changes none of the
    /// file's lines: the first changed is then one past the last.
    /// </summary>
    public static (int FirstChanged, int LastChanged, int Shift) ChangedLines(LocalFix fix, SourceFile source)
    {
        var replaced = source.Lines.Skip(fix.StartLine - 1).Take(fix.RemoveCount).ToList();
        var written = fix.NewLines;

        var keptAtTheStart = 0;
        while (keptAtTheStart < replaced.Count && keptAtTheStart < written.Count && replaced[keptAtTheStart] == written[keptAtTheStart]) keptAtTheStart++;

        var keptAtTheEnd = 0;
        while (keptAtTheEnd < replaced.Count - keptAtTheStart && keptAtTheEnd < written.Count - keptAtTheStart &&
               replaced[replaced.Count - 1 - keptAtTheEnd] == written[written.Count - 1 - keptAtTheEnd]) keptAtTheEnd++;

        var firstChanged = fix.StartLine + keptAtTheStart;
        var lastChanged = fix.StartLine + replaced.Count - keptAtTheEnd - 1;
        return (firstChanged, lastChanged, written.Count - replaced.Count);
    }

    /// <summary>
    /// Whether the file read less well with the fix made than as it is: its parser could no longer read it for the
    /// analyses, or read less of it. The checks could not then see what they saw before.
    /// </summary>
    private static bool ReadsLessWell(CodeReading asItIs, CodeReading withTheFix) =>
        asItIs.AnalysesRead && !withTheFix.AnalysesRead || withTheFix.PartsNotRead > asItIs.PartsNotRead;

    /// <summary>Whether the mistake was found by one of the analyses that follow every value, rather than a logic pattern.</summary>
    private static bool IsAnalysis(CodeFindingPlace place) => place.RuleId.StartsWith("analysis-", StringComparison.Ordinal);

    /// <summary>Each function's complexity by its name and which of the functions of that name it is, first written first.</summary>
    private static Dictionary<(string Function, int Turn), FunctionComplexity> ByNameAndTurn(IReadOnlyList<FunctionComplexity> functions)
    {
        var byNameAndTurn = new Dictionary<(string Function, int Turn), FunctionComplexity>();
        var seenOfName = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var function in functions)
        {
            var turn = seenOfName.GetValueOrDefault(function.Function);
            seenOfName[function.Function] = turn + 1;
            byNameAndTurn[(function.Function, turn)] = function;
        }

        return byNameAndTurn;
    }

    /// <summary>A function as the pages name it: `Owner.name`, `name`, or the code outside any function.</summary>
    private static string NameOf(IrFunction function) => function.Name == IrFunction.ModuleBody
        ? "the code outside any function"
        : $"`{(function.Owner is { } owner ? $"{owner}.{function.Name}" : function.Name)}`";

    private static bool SamePath(string first, string second) =>
        string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
}
