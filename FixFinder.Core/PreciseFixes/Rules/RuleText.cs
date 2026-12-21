using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.PreciseFixes.Rules;

/// <summary>
/// What the fix engine's rules read of a line: the code an expression of the program's reading covers, exactly as it is
/// written, and whether a piece of code closes every bracket it opens - so a rule rewrites only what it read, and never
/// part of something it could not see the whole of.
/// </summary>
public static class RuleText
{
    /// <summary>The code a span covers on the line, when the span says exactly where it starts and ends and both are on this line.</summary>
    public static string? Slice(string text, SourceSpan span, int line) =>
        span.Line == line && (span.EndLine == 0 || span.EndLine == line) && span.EndColumn > span.Column && span.EndColumn <= text.Length
            ? text[span.Column..span.EndColumn]
            : null;

    /// <summary>Whether every bracket the code opens it closes, in order.</summary>
    public static bool Balanced(string code)
    {
        var open = new Stack<char>();
        foreach (var character in code)
        {
            if (character is '(' or '[' or '{') open.Push(character);
            else if (character is ')' or ']' or '}')
            {
                if (open.Count == 0) return false;
                var opened = open.Pop();
                if (opened == '(' && character != ')' || opened == '[' && character != ']' || opened == '{' && character != '}') return false;
            }
        }

        return open.Count == 0;
    }

    /// <summary>The line with the code from <paramref name="start"/> to <paramref name="end"/> written as <paramref name="replacement"/>.</summary>
    public static string Replaced(string text, int start, int end, string replacement) => text[..start] + replacement + text[end..];

    /// <summary>Where one piece of text is found in a stretch of the line, when it is found there exactly once.</summary>
    public static int? OnlyPlaceOf(string text, string piece, int from, int to)
    {
        if (from < 0 || to > text.Length || from >= to) return null;
        var stretch = text[from..to];
        var first = stretch.IndexOf(piece, StringComparison.Ordinal);
        if (first < 0 || stretch.IndexOf(piece, first + 1, StringComparison.Ordinal) >= 0) return null;
        return from + first;
    }

    /// <summary>The loops of a function, the innermost last, whose bodies hold a statement on the line.</summary>
    public static IReadOnlyList<Stmt> LoopsAround(IrFunction function, int line) =>
    [
        .. IrWalk.Statements(function.Body)
            .Where(statement => statement switch
            {
                For loop => IrWalk.Statements(loop.Body).Any(inner => inner.Span.Line == line),
                ForEach loop => IrWalk.Statements(loop.Body).Any(inner => inner.Span.Line == line),
                While loop => IrWalk.Statements(loop.Body).Any(inner => inner.Span.Line == line),
                _ => false,
            })
            .OrderBy(loop => loop.Span.Line),
    ];
}
