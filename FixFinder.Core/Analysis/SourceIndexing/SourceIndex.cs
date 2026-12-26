using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Analysis.SourceIndexing;

/// <summary>What kind of code one analysis unit is.</summary>
public enum UnitKind
{
    /// <summary>A method of a class.</summary>
    Method,

    /// <summary>A constructor of a class.</summary>
    Constructor,

    /// <summary>A function outside any class, or one written inside another.</summary>
    Function,

    /// <summary>The code at the top of a file, outside every function: a script's own lines.</summary>
    TopLevel,
}

/// <summary>
/// One function, method, constructor or file's top-level code, as the analyses read it: the unit each is read in, with
/// where it is in its file - by lines and by offsets - and the hash of its own text, which changes only when it does.
/// </summary>
/// <param name="UnitId">The file's name and the symbol: grades.py#Grades.average.</param>
/// <param name="SymbolId">The function's name as the program writes it, its class first: Grades.average.</param>
/// <param name="StartOffset">Where its first line starts, as <see cref="SourceIndex"/> counts offsets.</param>
/// <param name="EndOffset">Where its last line ends, before that line's ending.</param>
public sealed record AnalysisUnit(string UnitId, string File, string Language, string SymbolId, UnitKind Kind, int StartLine, int EndLine,
    long StartOffset, long EndOffset, string ContentHash)
{
    /// <summary>How many lines it spans.</summary>
    public int Lines => EndLine - StartLine + 1;
}

/// <summary>
/// One file's index: its hash, encoding, line ending, where each line starts, and the analysis units in it - so that a
/// function or a finding's place is found without reading the whole file again.
/// </summary>
/// <remarks>
/// Positions are in one coordinate system, the one Axiom's fixes use: lines from 1; columns from 0, in UTF-16 code units,
/// as .NET strings count them; offsets in UTF-16 code units from the start of the file's text after any byte-order mark,
/// each line ending counted as the file's own - two for \r\n, one for \n. They are not byte offsets: a character outside
/// ASCII is one or two code units here and two to four bytes in the file, which <see cref="ByteLength"/> counts.
/// </remarks>
public sealed class SourceIndex
{
    private readonly int[] _lineStarts;
    private readonly int _lineEndingLength;

    private SourceIndex(string file, string contentHash, string encoding, string lineEnding, long byteLength, int[] lineStarts, long textLength)
    {
        File = file;
        ContentHash = contentHash;
        Encoding = encoding;
        LineEnding = lineEnding;
        ByteLength = byteLength;
        _lineStarts = lineStarts;
        _lineEndingLength = lineEnding.Length;
        TextLength = textLength;
    }

    public string File { get; }

    /// <summary>The SHA-256 of the file's bytes, in hex.</summary>
    public string ContentHash { get; }

    /// <summary>How the file is written: UTF-8, with or without a byte-order mark - the only encoding Axiom reads code in.</summary>
    public string Encoding { get; }

    /// <summary>The file's line ending: \r\n or \n.</summary>
    public string LineEnding { get; }

    /// <summary>How many bytes the file is.</summary>
    public long ByteLength { get; }

    /// <summary>How many UTF-16 code units its text is, line endings counted as its own.</summary>
    public long TextLength { get; }

    /// <summary>How many lines it has.</summary>
    public int LineCount => _lineStarts.Length;

    /// <summary>The analysis units in the file, in the order they start; one written inside another comes after it.</summary>
    public IReadOnlyList<AnalysisUnit> Units { get; private init; } = [];

    /// <summary>The offset of a line and column, clamped to the file; -1 for a line it does not have.</summary>
    public long OffsetOf(int line, int column = 0) =>
        line >= 1 && line <= _lineStarts.Length ? _lineStarts[line - 1] + Math.Max(0, column) : -1;

    /// <summary>The line and column at an offset, or null for one outside the file's text.</summary>
    public (int Line, int Column)? PositionOf(long offset)
    {
        if (offset < 0 || offset > TextLength) return null;
        var at = Array.BinarySearch(_lineStarts, (int)Math.Min(offset, int.MaxValue));
        var lineIndex = at >= 0 ? at : ~at - 1;
        return (lineIndex + 1, (int)(offset - _lineStarts[lineIndex]));
    }

    /// <summary>The innermost unit the line is in - a function written inside another rather than the one around it - or null.</summary>
    public AnalysisUnit? UnitAt(int line) =>
        Units.Where(unit => unit.StartLine <= line && line <= unit.EndLine).OrderBy(unit => unit.Lines).FirstOrDefault();

    /// <summary>
    /// The index of a file as read, with the units <paramref name="program"/> reads in it - its functions, methods,
    /// constructors and top-level code - or none when the program was not read.
    /// </summary>
    public static SourceIndex Of(SourceFile source, IrProgram? program = null)
    {
        var lineEnding = source.LineEnding;
        var starts = new int[source.Count];
        long offset = 0;
        for (var lineIndex = 0; lineIndex < source.Count; lineIndex++)
        {
            starts[lineIndex] = (int)Math.Min(offset, int.MaxValue);
            offset += source.Lines[lineIndex].Length + lineEnding.Length;
        }

        var textLength = source.Count == 0 ? 0 : offset - (source.EndsWithNewline ? 0 : lineEnding.Length);
        var hash = source.ContentHash ?? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source.Render(source.Lines)));
        var fileIndex = new SourceIndex(source.Path, hash, source.HasByteOrderMark ? "UTF-8 with a byte-order mark" : "UTF-8", lineEnding,
            source.ByteLength, starts, textLength);
        return program is null ? fileIndex : new SourceIndex(source.Path, hash, fileIndex.Encoding, lineEnding, source.ByteLength, starts, textLength)
        {
            Units = UnitsOf(program, source, fileIndex),
        };
    }

    /// <summary>The program's functions in this file as units, in the order they start.</summary>
    private static List<AnalysisUnit> UnitsOf(IrProgram program, SourceFile source, SourceIndex index)
    {
        var fileName = System.IO.Path.GetFileName(source.Path);
        var units = new List<AnalysisUnit>();
        foreach (var function in program.AllFunctions)
        {
            if (!string.Equals(System.IO.Path.GetFullPath(function.Span.File), source.Path, StringComparison.OrdinalIgnoreCase)) continue;

            var start = Math.Clamp(function.Span.Line, 1, Math.Max(1, source.Count));
            var end = Math.Clamp(Math.Max(function.Span.EndLine, PreciseFixes.Intake.IrFunctions.LastLine(function)), start, Math.Max(1, source.Count));
            if (function.Name == IrFunction.ModuleBody)
            {
                start = 1;
                end = Math.Max(1, source.Count);
            }

            var kind = function.Name == IrFunction.ModuleBody ? UnitKind.TopLevel
                : function.IsConstructor ? UnitKind.Constructor
                : function.Owner is not null ? UnitKind.Method
                : UnitKind.Function;
            var symbol = function.Name == IrFunction.ModuleBody ? "(top-level code)" : IrText.AsWritten(function.FullName);
            var endOffset = index.OffsetOf(end) + (source.Count >= end ? source.Lines[end - 1].Length : 0);
            var ownText = string.Join("\n", Enumerable.Range(start, end - start + 1).Select(line => source.Lines[line - 1]));
            units.Add(new AnalysisUnit($"{fileName}#{symbol}", source.Path, program.Language.ToString(), symbol, kind, start, end,
                index.OffsetOf(start), endOffset, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ownText)))));
        }

        return [.. units.OrderBy(unit => unit.StartLine).ThenByDescending(unit => unit.Lines)];
    }
}
