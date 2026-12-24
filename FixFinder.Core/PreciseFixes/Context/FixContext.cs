using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.PreciseFixes.Intake;

namespace FixFinder.Core.PreciseFixes.Context;

/// <summary>
/// How a file is written, so that a change keeps to it: its line endings, byte order mark and last line ending, whether it
/// indents with tabs or spaces and how wide, and the line the finding is on - its spacing and any comment at its end.
/// </summary>
public sealed record SourcePreservation(
    string LineEnding, bool ByteOrderMark, bool EndsWithNewline, bool IndentsWithTabs, int IndentWidth, string LineIndentation, string? TrailingComment)
{
    /// <summary>One level of indentation as the file writes it: a tab, or its width of spaces.</summary>
    public string OneLevel => IndentsWithTabs ? "\t" : new string(' ', IndentWidth);

    /// <summary>How the file is written, read from the file and from the finding's line.</summary>
    public static SourcePreservation Of(SourceFile source, int? line)
    {
        var indented = source.Lines.Select(CodeText.Indentation).Where(indent => indent.Length > 0).ToList();
        var tabs = indented.Count(indent => indent.StartsWith('\t'));
        var spaces = indented.Where(indent => indent.StartsWith(' ')).Select(indent => indent.Length).ToList();

        // The width is the smallest step between one line's spaces and the next's - the indentation a block adds.
        var steps = spaces.Distinct().Order().ToList();
        var width = steps.Count == 0 ? 4 : steps.Zip(steps.Skip(1), (first, second) => second - first).Prepend(steps[0]).Where(step => step > 0).DefaultIfEmpty(4).Min();

        var text = line is { } at ? source.Line(at) ?? "" : "";

        // The whole file is masked, so a line inside a comment that started on a line above is read as one.
        var masked = line is { } number && number >= 1 && number <= source.Count
            ? CodeText.MaskAll(source.Lines, Path.GetExtension(source.Path).ToLowerInvariant() is ".py" or ".pyw" ? Syntax.Python : Syntax.CLike)[number - 1]
            : text;
        var commentAt = CommentStart(text, masked);

        return new SourcePreservation(source.LineEnding, source.HasByteOrderMark, source.EndsWithNewline, tabs > spaces.Count,
            Math.Clamp(width, 1, 8), CodeText.Indentation(text), commentAt is { } at2 ? text[at2..].Trim() : null);
    }

    /// <summary>
    /// Where a comment that ends the line starts: the first # or // whose characters, and every one after them, masking blanks.
    /// Masking blanks the inside of a string too, but leaves the quote that closes it, so a # in a string is never taken for one.
    /// </summary>
    private static int? CommentStart(string text, string masked)
    {
        if (masked.Length != text.Length) return null;
        for (var index = 0; index < text.Length; index++)
        {
            var starts = text[index] == '#' || text[index] == '/' && index + 1 < text.Length && text[index + 1] == '/';
            if (starts && string.IsNullOrWhiteSpace(masked[index..])) return index;
        }

        return null;
    }
}

/// <summary>A name the finding's line uses, and what the program's reading knows of it.</summary>
/// <param name="Role">Where it comes from: "a parameter of `mean`", "given a value on line 4", "not given a value in this function".</param>
/// <param name="Type">Its type, where the code declares one; null where it does not.</param>
public sealed record NameSeen(string Name, string Role, string? Type);

/// <summary>
/// Everything a rule may look at besides the finding: the code round it - its statement, function and class - the names
/// it uses and what is known of them, what the analyses found about its values, how the file is written, and the rest of
/// the program the change may touch.
/// </summary>
public sealed class FixContext
{
    public required FixRequest Request { get; init; }

    public required Finding Finding { get; init; }

    public required SourceFile Source { get; init; }

    /// <summary>The program as its language's reader read it; null for a language Axiom does not read that way.</summary>
    public IrProgram? Program { get; init; }

    /// <summary>The function the finding is in; null outside every function, or when the program was not read.</summary>
    public IrFunction? Function { get; init; }

    /// <summary>The innermost statement of <see cref="Function"/> that starts on the finding's line.</summary>
    public Stmt? Statement { get; init; }

    public required SourcePreservation Preservation { get; init; }

    public IReadOnlyList<NameSeen> Names { get; init; } = [];

    /// <summary>The program's other files, which a change to the names this file shares may have to reach too.</summary>
    public IReadOnlyList<string> OtherFiles { get; init; } = [];

    /// <summary>
    /// The lines of the file the context was read from - the function's, else the finding's own and the two either side -
    /// said for the evidence of what was looked at.
    /// </summary>
    public (int First, int Last) LinesExamined
    {
        get
        {
            if (Function is { } function) return (function.Span.Line, IrFunctions.LastLine(function));
            var line = Request.Line ?? 1;
            return (Math.Max(1, line - 2), Math.Min(Source.Count, line + 2));
        }
    }

    /// <summary>The context of a finding, read from its file, the program's reading and the program's files.</summary>
    public static FixContext Of(FixRequest request, Finding finding, SourceFile source, IrProgram? program, IReadOnlyList<string>? programFiles = null)
    {
        // The function round the line, or for a script's own lines outside every function, the file's top-level code.
        var function = program is not null && request.Line is { } line
            ? IrFunctions.Around(program, source.Path, line) ?? IrFunctions.TopLevelHolding(program, source.Path, line)
            : null;
        var statement = function is not null && request.Line is { } at
            ? IrWalk.Statements(function.Body).Where(candidate => candidate.Span.Line == at).LastOrDefault()
            : null;

        return new FixContext
        {
            Request = request,
            Finding = finding,
            Source = source,
            Program = program,
            Function = function,
            Statement = statement,
            Preservation = SourcePreservation.Of(source, request.Line),
            Names = function is not null && statement is not null ? NamesOf(function, statement) : [],
            OtherFiles = [.. (programFiles ?? []).Where(file => !string.Equals(Path.GetFullPath(file), source.Path, StringComparison.OrdinalIgnoreCase))],
        };
    }

    /// <summary>Each name the statement uses, with where in its function it comes from and its declared type.</summary>
    private static IReadOnlyList<NameSeen> NamesOf(IrFunction function, Stmt statement)
    {
        var seen = new List<NameSeen>();
        foreach (var name in IrWalk.Expressions(statement).SelectMany(IrWalk.Names).Distinct(StringComparer.Ordinal))
        {
            var shown = IrText.AsWritten(name);
            if (function.Parameters.FirstOrDefault(parameter => parameter.Name == name) is { } parameter)
            {
                seen.Add(new NameSeen(shown, $"a parameter of `{IrText.AsWritten(function.FullName)}`", parameter.Type.IsUnknown ? null : parameter.Type.Name));
                continue;
            }

            var givenOn = IrWalk.Statements(function.Body)
                .OfType<Assign>()
                .Where(assign => assign.Span.Line < statement.Span.Line && IrWalk.Binds(assign.Target, name))
                .Select(assign => assign.Span.Line)
                .ToList();
            seen.Add(new NameSeen(shown, givenOn.Count > 0 ? $"given a value on line {givenOn[^1]}" : "not given a value in this function before here", null));
        }

        return seen;
    }
}
