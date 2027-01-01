using System.Text.RegularExpressions;
using FixFinder.Core.Logic;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>What the guard rules share: finding a division on a line, and the language's way of writing "if it is zero, use 0".</summary>
internal static partial class Guards
{
    [GeneratedRegex(@"(?<dividend>[A-Za-z_][\w.]*(?:\([^()]*\)|\[[^\]]*\])?|\d+(?:\.\d+)?|\))\s*(?<op>//|/|%)(?![/=*])\s*(?<divisor>[A-Za-z_][\w.]*(?:\(\s*[^()]*\)|\[[^\]]*\])?)")]
    private static partial Regex Division();

    /// <summary>
    /// What follows a divisor the pattern took only part of: a call or an index after it - <c>measure(rows(x))</c>,
    /// <c>rows[0].count</c>, <c>rows[0][1]</c> - or C++'s <c>static_cast&lt;int&gt;(...)</c>.
    /// </summary>
    [GeneratedRegex(@"^(?:[(\[.]|->|<[\w:\s*&,<>]*>\s*\()")]
    private static partial Regex RestOfTheDivisor();

    /// <summary>Words a bracket or an operator can follow that are not a value: <c>return(total)</c>, <c>return *sum</c>, <c>if (ready) total</c>.</summary>
    [GeneratedRegex(@"^(?:return|if|elif|while|for|foreach|switch|when|unless|until|case|yield|await|and|or|not|in|then|else|do)$")]
    private static partial Regex Keyword();

    /// <summary>The keywords whose bracket holds a condition, not a cast: <c>if (ready) total / n</c>.</summary>
    [GeneratedRegex(@"^(?:if|elif|while|for|foreach|switch|when|unless|until)$")]
    private static partial Regex Condition();

    /// <summary>
    /// Where the line divides, when it divides by one divisor only: the first division, from the start of its dividend to the
    /// end of its divisor, with the dividend and the divisor as written. Multiplying and dividing go left to right, so
    /// <c>total * 100 / count</c> divides <c>total * 100</c>: the dividend takes in what is multiplied or divided before it, a
    /// sign or pointer written on it, and a cast. Null when the line divides by nothing, by more than one divisor, or by one the
    /// pattern took only part of.
    /// </summary>
    public static (int Start, int End, string Dividend, string Divisor)? OneDivision(string line, Syntax syntax)
    {
        var masked = CodeText.Mask(line, syntax);
        var divisions = Division().Matches(masked).ToList();
        if (divisions.Count == 0 || divisions.Select(d => d.Groups["divisor"].Value).Distinct().Count() != 1) return null;

        var division = divisions[0];
        var dividendGroup = division.Groups["dividend"];
        var dividendEnd = dividendGroup.Index + dividendGroup.Length;
        var start = OperandStart(masked, dividendEnd - 1);
        if (start < 0 || (start = TakeInWhatComesBefore(masked, start)) < 0) return null;

        var divisorGroup = division.Groups["divisor"];
        var end = divisorGroup.Index + divisorGroup.Length;
        if (RestOfTheDivisor().IsMatch(masked[end..])) return null;

        return (start, end, line[start..dividendEnd], line.Substring(divisorGroup.Index, divisorGroup.Length));
    }

    /// <summary>
    /// The start of the dividend once what binds to it from the left is taken in: an operand multiplied or divided before it
    /// (<c>total * 100 / count</c>, <c>2 ** bits // count</c>), a sign or pointer written on it (<c>-b</c>, <c>*sum</c>), and
    /// a cast (<c>(double) total</c>). A bracket that closes a condition - <c>if (ready) total</c> - is not a cast. -1 when what
    /// comes before cannot be read.
    /// </summary>
    private static int TakeInWhatComesBefore(string masked, int start)
    {
        while (true)
        {
            var before = LastNonSpace(masked, start - 1);
            if (before < 0) return start;

            if (masked[before] is '*' or '/' or '%')
            {
                var operatorStart = before > 0 && masked[before - 1] == masked[before] ? before - 1 : before;
                var operandEnd = LastNonSpace(masked, operatorStart - 1);
                if (operandEnd >= 0 && masked[operandEnd] is '"' or '\'') return -1;

                if (operandEnd >= 0 && EndsAValue(masked[operandEnd]))
                {
                    var operandStart = OperandStart(masked, operandEnd);
                    if (operandStart < 0) return -1;

                    // return *sum: the word before is not a value, so the * is a pointer written on the dividend.
                    start = IsKeyword(masked, operandStart, operandEnd + 1) ? operatorStart : operandStart;
                    continue;
                }

                if (masked[before] != '*') return -1;
                start = before;
                continue;
            }

            if (masked[before] is '-' or '+' or '!' or '~' or '&')
            {
                // && and the -- or ++ that change a name join what is before less tightly than the division does.
                if (before > 0 && masked[before - 1] == masked[before] && masked[before] is '&' or '-' or '+') return start;

                var operandEnd = LastNonSpace(masked, before - 1);
                var signedValue = operandEnd < 0 || !EndsAValue(masked[operandEnd]) || IsKeyword(masked, OperandStart(masked, operandEnd), operandEnd + 1);
                if (!signedValue) return start;

                start = before;
                continue;
            }

            if (masked[before] == ')')
            {
                var open = Brackets.Opening(masked, before);
                if (open < 0) return -1;

                // A bracket after a value or after if, while and the like is not a cast; after return or = it is.
                var wordEnd = LastNonSpace(masked, open - 1);
                if (wordEnd >= 0 && EndsAValue(masked[wordEnd]))
                {
                    var wordStart = OperandStart(masked, wordEnd);
                    var word = wordStart >= 0 ? masked[wordStart..(wordEnd + 1)] : "";
                    if (!Keyword().IsMatch(word) || Condition().IsMatch(word)) return start;
                }

                start = open;
                continue;
            }

            return start;
        }
    }

    /// <summary>
    /// The start of the value that ends at <paramref name="last"/>: a name, a number, a call, an index, or a chain of them such
    /// as <c>rows[i].total</c>, <c>shop-&gt;total</c> or <c>std::size(rows)</c>. A keyword the value starts with - <c>return(total)</c> -
    /// is not part of it.
    /// </summary>
    private static int OperandStart(string masked, int last)
    {
        var at = last;
        while (at >= 0)
        {
            if (masked[at] is ')' or ']')
            {
                var open = Brackets.Opening(masked, at);
                if (open < 0) return -1;
                at = open - 1;
            }
            else if (char.IsLetterOrDigit(masked[at]) || masked[at] is '_' or '.') at--;
            else if (at > 0 && ((masked[at] == '>' && masked[at - 1] == '-') || (masked[at] == ':' && masked[at - 1] == ':'))) at -= 2;
            else break;
        }

        var start = at + 1;
        var nameEnd = start;
        while (nameEnd <= last && (char.IsLetterOrDigit(masked[nameEnd]) || masked[nameEnd] == '_')) nameEnd++;
        return nameEnd <= last && masked[nameEnd] == '(' && IsKeyword(masked, start, nameEnd) ? nameEnd : start;
    }

    private static bool IsKeyword(string masked, int start, int end) => start >= 0 && end > start && Keyword().IsMatch(masked[start..end]);

    private static bool EndsAValue(char last) => char.IsLetterOrDigit(last) || last is '_' or ')' or ']';

    private static int LastNonSpace(string masked, int from)
    {
        var at = from;
        while (at >= 0 && char.IsWhiteSpace(masked[at])) at--;
        return at;
    }

    public static string? GuardDivision(string line, Syntax syntax, bool python)
    {
        if (OneDivision(line, syntax) is not { } division) return null;
        var (start, end, _, divisor) = division;
        var expression = line[start..end];

        // Scala and Kotlin have no ?: - their if is an expression of its own, with a value either way.
        var guarded = python ? $"({expression} if {divisor} else 0)"
            : syntax is Syntax.Scala or Syntax.Kotlin ? $"(if ({divisor} == 0) 0 else {expression})"
            : $"({divisor} == 0 ? 0 : {expression})";

        return line[..start] + guarded + line[end..];
    }

    private static readonly (string Wrong, string Right)[] Typography =
    [
        ("\u201C", "\""), ("\u201D", "\""), ("\u201E", "\""), ("\u2018", "'"), ("\u2019", "'"), ("\u201A", "'"),
        ("\u2013", "-"), ("\u2014", "-"), ("\u2212", "-"), ("\u2026", "..."), ("\u00A0", " "), ("\u200B", ""),
    ];

    public static string? StraightenTypography(string line)
    {
        var straightened = Typography.Aggregate(line, (text, pair) => text.Replace(pair.Wrong, pair.Right, StringComparison.Ordinal));
        return straightened == line ? null : straightened;
    }

    public static LocalFix? StraightenFix(string id, SourceFile source, int number) =>
        source.Line(number) is { } line && StraightenTypography(line) is { } straightened
            ? LocalFix.ReplaceLine(id, "Retype the curly quotes and dashes as plain ones",
                "The line has characters that a word processor or a web page put in - curly quotes, a long dash or a hidden space. They look " +
                "like code but are different characters, and no compiler reads them. The plain keyboard versions are.",
                source.Path, number, straightened)
            : null;
}

/// <summary>What the base-case rules share: a function that calls itself with its number one smaller, and never stops.</summary>
internal static partial class Recursion
{
    public static (int Header, string Parameter)? CountingDown(IReadOnlyList<string> masked, int errorLine, Regex header, bool python)
    {
        for (var k = errorLine - 1; k >= 0; k--)
        {
            if (header.Match(masked[k]) is not { Success: true } match) continue;

            var name = Regex.Escape(match.Groups["name"].Value);
            var parameters = match.Groups["parameters"].Value.Split(',').Select(p => Regex.Match(p.Split('=', ':')[0].Trim(), @"(?<name>[A-Za-z_]\w*)\s*$").Groups["name"].Value).ToList();

            var end = python ? PythonBlocks.Body(masked, k).End : Brackets.BlockEnd(masked, k) ?? masked.Count;
            var body = string.Join("\n", Enumerable.Range(k + 1, Math.Max(0, end - k - 1)).Select(i => masked[i]));

            if (Regex.IsMatch(body, python ? @"\breturn\s+\S" : @"\breturn\s+[^;\s]")) return null;
            if (Regex.IsMatch(body, @"(?:^|\n)\s*if\b")) return null;

            foreach (var parameter in parameters.Where(p => p.Length > 0))
            {
                if (Regex.IsMatch(body, $@"(?<![\w.]){name}\s*\((?:[^()]*,\s*)?{Regex.Escape(parameter)}\s*-\s*1\s*[,)]")) return (k, parameter);
            }

            return null;
        }

        return null;
    }
}
