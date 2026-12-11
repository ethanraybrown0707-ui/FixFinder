using System.Text.RegularExpressions;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>
/// <c>Program received signal SIGFPE</c> - a whole number divided by zero - at the line the program's backtrace names.
/// Fortran has no ?:, so the statement is put inside an if: when the divisor is zero it runs with 0 in the division's place,
/// and as it was otherwise. Only a statement that is the whole line - an assignment, a print, a write or a call - and that
/// divides once, by a name, an array's element, a call or a bracketed sum, is changed. A line that also takes a remainder
/// with mod or modulo is left as it is, as that stops a program with SIGFPE too.
/// </summary>
public sealed partial class FortranDivisionGuard : ILocalFixRule
{
    public string Id => "fortran-division-guard";

    private const string Title = "Give an answer for when the divisor is zero";

    private const string Explanation =
        "Dividing a whole number by zero has no answer, so the program stopped with SIGFPE. Fortran has no ?:, so an if checks the " +
        "divisor first and uses 0 in the division's place in that case, which keeps the program going - change the 0 to whatever an " +
        "empty case should give.";

    /// <summary>
    /// A statement the line holds whole: <c>average = total / count</c>, <c>marks(i) = ...</c>, <c>print *, ...</c>,
    /// <c>write (*, *) ...</c>, <c>call show(...)</c> - not an if, a do, a declaration or a numbered line.
    /// </summary>
    [GeneratedRegex(@"^\s*(?:(?:print|write|call)\b|[A-Za-z]\w*(?:\s*%\s*[A-Za-z]\w*|\s*\([^=]*\))*\s*=(?![=>]))", RegexOptions.IgnoreCase)]
    private static partial Regex WholeStatement();

    /// <summary>A remainder taken, which stops a program dividing by zero just as a division does.</summary>
    [GeneratedRegex(@"\bmod(?:ulo)?\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex RemainderTaken();

    public LocalFix? Propose(LocalFixContext context)
    {
        if (context.Error.ExceptionType != "SIGFPE" || FortranCode.Locate(context) is not { } at) return null;

        var masked = CodeText.Mask(at.Line, Syntax.Fortran);
        var code = masked.TrimEnd();
        if (!WholeStatement().IsMatch(code) || RemainderTaken().IsMatch(code) || code.Contains(';') || code.EndsWith('&')) return null;
        if (at.Number > 1 && CodeText.Mask(at.Source.Line(at.Number - 1) ?? "", Syntax.Fortran).TrimEnd().EndsWith('&')) return null;

        if (OneDivision(code) is not { } division) return null;
        var (start, slash, end) = division;
        var divisor = at.Line[(slash + 1)..end].Trim();

        var indent = CodeText.Indentation(at.Line);
        var inside = indent + Step(at.Source.Lines);
        var withZero = at.Line[..start] + "0" + at.Line[end..code.Length];

        return new LocalFix
        {
            RuleId = Id, Title = Title, Explanation = Explanation, File = at.Source.Path,
            StartLine = at.Number, RemoveCount = 1,
            NewLines =
            [
                $"{indent}if ({divisor} == 0) then",
                inside + withZero.TrimStart(),
                $"{indent}else",
                inside + at.Line.TrimStart(),
                $"{indent}end if",
            ],
        };
    }

    /// <summary>
    /// The one division on the line: the start of its dividend, its slash and the end of its divisor - null when it divides by
    /// nothing, more than once, by a number written out, or by a power (<c>total / 2 ** n</c>). A slash that joins text (//),
    /// says "is not equal to" (/=) or opens or closes a list of values - <c>(/ 1, 2 /)</c> - is not a division.
    /// </summary>
    public static (int Start, int Slash, int End)? OneDivision(string code)
    {
        var slashes = Enumerable.Range(0, code.Length).Where(position => IsDivision(code, position)).ToList();
        if (slashes.Count != 1) return null;

        var slash = slashes[0];
        var start = TermStart(code, slash);
        var end = DivisorEnd(code, slash);
        if (start < 0 || end < 0) return null;

        var divisor = code[(slash + 1)..end].Trim();
        if (Regex.IsMatch(divisor, @"^[\d.]+(?:_\w+)?$")) return null;

        var after = end;
        while (after < code.Length && code[after] == ' ') after++;
        if (code.AsSpan(after).StartsWith("**")) return null;

        return (start, slash, end);
    }

    private static bool IsDivision(string code, int position)
    {
        if (code[position] != '/') return false;
        if (position > 0 && code[position - 1] == '/' || position + 1 < code.Length && code[position + 1] is '/' or '=') return false;

        var before = position - 1;
        while (before >= 0 && code[before] == ' ') before--;
        var after = position + 1;
        while (after < code.Length && code[after] == ' ') after++;

        return before >= 0 && code[before] != '(' && after < code.Length && code[after] != ')';
    }

    /// <summary>
    /// Where the division's term starts: its dividend, with what it is multiplied by or raised to before it -
    /// <c>2 * total / count</c> divides <c>2 * total</c> - and a sign written on its front. -1 when there is no dividend.
    /// </summary>
    private static int TermStart(string code, int slash)
    {
        var start = OperandStart(code, slash - 1);
        if (start < 0) return -1;

        while (true)
        {
            var before = start - 1;
            while (before >= 0 && code[before] == ' ') before--;
            if (before < 0 || code[before] != '*') break;

            while (before >= 0 && code[before] == '*') before--;
            var operandStart = OperandStart(code, before);
            if (operandStart < 0) return -1;
            start = operandStart;
        }

        // -total / count is -(total / count) in Fortran, so a sign before the term goes with it, when it is a sign and not a minus between two values.
        var sign = start - 1;
        while (sign >= 0 && code[sign] == ' ') sign--;
        if (sign >= 0 && code[sign] is '-' or '+')
        {
            var beforeSign = sign - 1;
            while (beforeSign >= 0 && code[beforeSign] == ' ') beforeSign--;
            if (beforeSign < 0 || code[beforeSign] is '=' or ',' or '(') start = sign;
        }

        return start;
    }

    /// <summary>
    /// The start of the value that ends at or before <paramref name="from"/>: a name, a number, an element or a call, a
    /// component (<c>shop%total</c>), or a bracketed sum. -1 when there is none.
    /// </summary>
    private static int OperandStart(string code, int from)
    {
        var at = from;
        while (at >= 0 && code[at] == ' ') at--;
        var end = at;

        while (at >= 0)
        {
            if (code[at] == ')')
            {
                var open = MatchingOpen(code, at);
                if (open < 0) return -1;
                at = open - 1;
                continue;
            }

            if (CodeText.IsWordChar(code[at]) || code[at] == '%' || code[at] == '.' && NextToDigit(code, at))
            {
                at--;
                continue;
            }

            break;
        }

        return at == end ? -1 : at + 1;
    }

    /// <summary>Where the divisor ends: a bracketed sum, or a name with its elements, calls and components. -1 when there is none.</summary>
    private static int DivisorEnd(string code, int slash)
    {
        var at = slash + 1;
        while (at < code.Length && code[at] == ' ') at++;
        var start = at;

        while (at < code.Length)
        {
            if (code[at] == '(' && (at == start || CodeText.IsWordChar(code[at - 1]) || code[at - 1] == ')'))
            {
                var close = MatchingClose(code, at);
                if (close < 0) return -1;
                at = close + 1;
                continue;
            }

            if (CodeText.IsWordChar(code[at]) || code[at] == '%' || code[at] == '.' && NextToDigit(code, at))
            {
                at++;
                continue;
            }

            break;
        }

        return at == start ? -1 : at;
    }

    private static bool NextToDigit(string code, int position) =>
        position > 0 && char.IsDigit(code[position - 1]) || position + 1 < code.Length && char.IsDigit(code[position + 1]);

    private static int MatchingOpen(string code, int close)
    {
        var depth = 0;
        for (var at = close; at >= 0; at--)
        {
            if (code[at] == ')') depth++;
            else if (code[at] == '(' && --depth == 0) return at;
        }

        return -1;
    }

    private static int MatchingClose(string code, int open)
    {
        var depth = 0;
        for (var at = open; at < code.Length; at++)
        {
            if (code[at] == '(') depth++;
            else if (code[at] == ')' && --depth == 0) return at;
        }

        return -1;
    }

    /// <summary>How far in the file steps each block: the least indentation any of its lines has, 2 spaces when none has any.</summary>
    private static string Step(IReadOnlyList<string> lines)
    {
        var steps = lines.Where(line => line.Trim().Length > 0 && line.StartsWith(' '))
            .Select(line => line.Length - line.TrimStart(' ').Length).Where(width => width is > 0 and <= 8).ToList();

        return new string(' ', steps.Count > 0 ? steps.Min() : 2);
    }
}
