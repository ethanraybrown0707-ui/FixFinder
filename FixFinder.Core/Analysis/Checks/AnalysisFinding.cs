using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Analysis.Symbolic;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Analysis.Checks;

/// <summary>A mistake one of the analyses proved, or showed is possible, with the technique that found it.</summary>
public sealed record AnalysisFinding(
    string CheckId, SourceSpan Span, string Message, Severity Severity, Confidence Confidence, FindingKind Kind, string FoundBy)
{
    /// <summary>Inputs that make the line fail, when symbolic execution found some: "`values` is empty".</summary>
    public string? Witness { get; init; }

    /// <summary>The lines that decide the value that goes wrong, found by slicing the function backwards from it.</summary>
    public IReadOnlyList<int>? Slice { get; init; }

    /// <summary>The witness as values precise enough to run the code with.</summary>
    public IReadOnlyList<WitnessValue>? WitnessValues { get; init; }

    /// <summary>
    /// Whether <see cref="WitnessValues"/> are every value the failing way turns on, so that a run given them goes that way -
    /// see <see cref="Symbolic.Witness.IsComplete"/>.
    /// </summary>
    public bool WitnessIsComplete { get; init; }

    /// <summary>The function the finding is in, as the IR names it; <c>&lt;module&gt;</c> for top-level code.</summary>
    public string? Function { get; init; }

    /// <summary>What running the code with the witness showed, when it failed just as predicted.</summary>
    public string? Confirmation { get; init; }

    /// <summary>
    /// What a run given every value of a complete witness did, when it went to its end without stopping: the failure was
    /// predicted for those values, and with them it did not happen.
    /// </summary>
    public string? Contested { get; init; }

    /// <summary>What the variables held each time the line ran, recorded during the run that confirmed it.</summary>
    public StateTrace? State { get; init; }

    /// <summary>
    /// The names the finding turns on that no code read gives a value, so that what they hold could not be told: read in a
    /// part of a file, ones that another part may give it.
    /// </summary>
    public IReadOnlyList<string> GivenNoValueHere { get; init; } = [];

    /// <summary>A change to the program that removes what was found, when one can be written that changes nothing else.</summary>
    public LocalFixes.LocalFix? Fix { get; init; }

    /// <summary>
    /// The exception the failure raises, when the check that found it knows it better than the failing line shows - a
    /// call that breaks a contract raises whatever the called function's own guard raises.
    /// </summary>
    public IReadOnlyList<string>? Raises { get; init; }

    /// <summary>
    /// For an update two threads can lose: an order the two threads' steps can run in that loses one, step by step, found by
    /// trying every order - with how many of them lose one. Null for any other finding.
    /// </summary>
    public IReadOnlyList<string>? Schedule { get; init; }
}

/// <summary>The program's own lines, for quoting the exact code a finding is about.</summary>
public sealed class SourceText
{
    private readonly Dictionary<string, IReadOnlyList<string>> _lines = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gives the lines of a file that are to be read in place of the file itself - a part's own lines, at their numbers in a
    /// file too large to read whole.
    /// </summary>
    public void Hold(string file, IReadOnlyList<string> lines) => _lines[file] = lines;

    public string Of(SourceSpan span)
    {
        var line = Line(span.File, span.Line);
        if (line is null) return "";

        if (span.EndLine == span.Line && span.EndColumn > span.Column && span.EndColumn <= line.Length)
            return line[span.Column..span.EndColumn];

        return line.Trim();
    }

    /// <summary>
    /// All of the code a span covers, as the program writes it, each line of several joined to the next by a space. Null when
    /// its place is not known, or it may have a comment among it.
    /// </summary>
    public string? Whole(SourceSpan span)
    {
        if (span.EndLine < span.Line || span.EndLine == span.Line && span.EndColumn <= span.Column) return null;

        var covered = new List<string>();
        for (var number = span.Line; number <= span.EndLine; number++)
        {
            if (Line(span.File, number) is not { } line) return null;
            var (from, to) = (number == span.Line ? span.Column : 0, number == span.EndLine ? span.EndColumn : line.Length);
            if (from > to || to > line.Length) return null;
            covered.Add(line[from..to].Trim());
        }

        var hasAComment = covered.Count > 1 && covered.Any(line => line.Contains("//", StringComparison.Ordinal) || line.Contains('#') || line.Contains("/*", StringComparison.Ordinal));
        return hasAComment ? null : string.Join(' ', covered.Where(line => line.Length > 0));
    }

    public string? Line(string file, int number)
    {
        var lines = Lines(file);
        return number >= 1 && number <= lines.Count ? lines[number - 1] : null;
    }

    /// <summary>
    /// Every line of the file, or none when it cannot be read - nor when it is larger than Axiom reads whole, which is read in
    /// parts, each given here by <see cref="Hold"/>.
    /// </summary>
    public IReadOnlyList<string> Lines(string file)
    {
        if (!_lines.TryGetValue(file, out var lines))
        {
            try { lines = new FileInfo(file).Length > LocalFixes.SourceFile.LargestRead ? [] : File.ReadAllLines(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { lines = []; }
            _lines[file] = lines;
        }

        return lines;
    }
}
