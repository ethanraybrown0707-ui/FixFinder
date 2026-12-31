using System.Text.RegularExpressions;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// Which of a Bash line is code, and which is text or a comment, told a line at a time - so that a script Bash itself cannot read,
/// with a quote or a block left open, can still be looked through.
/// </summary>
internal static partial class BashText
{
    /// <summary>&lt;&lt;END, &lt;&lt;-END or &lt;&lt;'END' - but not &lt;&lt;&lt;, which gives a command one piece of text.</summary>
    [GeneratedRegex(@"(?<!<)<<(?<tabs>-?)(?!<)[ \t]*(?:'(?<end>[^'\s]+)'|""(?<end>[^""\s]+)""|\\?(?<end>[A-Za-z_]\w*))")]
    private static partial Regex HereDocument();

    private const string HereDocumentOpen = "<<";

    /// <summary>
    /// The line with its text and its comment replaced by spaces, quotes kept. <paramref name="open"/> is what the line begins
    /// inside - a quote, or a here-document until its end - and is left as what the next line begins inside.
    /// </summary>
    public static string Mask(string line, ref string? open)
    {
        if (open is { } hereDocument && hereDocument.StartsWith(HereDocumentOpen, StringComparison.Ordinal))
        {
            var tabsAllowed = hereDocument[HereDocumentOpen.Length] == '-';
            if ((tabsAllowed ? line.TrimStart('\t') : line) == hereDocument[(HereDocumentOpen.Length + 1)..]) open = null;
            return new string(' ', line.Length);
        }

        var chars = line.ToCharArray();
        var at = 0;

        if (open is { } quote)
        {
            at = TextEnd(line, 0, quote[0]);
            Blank(chars, 0, at);
            if (at >= line.Length) return new string(chars);

            open = null;
            at++;
        }

        for (; at < line.Length; at++)
        {
            switch (line[at])
            {
                case '\\':
                    at++;
                    continue;

                case '#' when StartsAComment(line, at):
                    Blank(chars, at, line.Length);
                    at = line.Length;
                    continue;

                case '"' or '\'':
                {
                    var end = TextEnd(line, at + 1, line[at]);
                    Blank(chars, at + 1, end);
                    if (end >= line.Length) open = line[at].ToString();
                    at = end;
                    continue;
                }
            }
        }

        var masked = new string(chars);
        if (open is null && masked.Contains(HereDocumentOpen, StringComparison.Ordinal) && !masked.Contains("((", StringComparison.Ordinal) &&
            HereDocument().Matches(line).FirstOrDefault(started => masked[started.Index] == '<') is { } opened)
        {
            open = HereDocumentOpen + (opened.Groups["tabs"].Length > 0 ? "-" : " ") + opened.Groups["end"].Value;
        }

        return masked;
    }

    /// <summary>Where the comment on a line starts, or null when it has none.</summary>
    public static int? CommentStart(string line)
    {
        for (var at = 0; at < line.Length; at++)
        {
            if (line[at] == '\\') at++;
            else if (line[at] is '"' or '\'') at = TextEnd(line, at + 1, line[at]);
            else if (line[at] == '#' && StartsAComment(line, at)) return at;
        }

        return null;
    }

    /// <summary>A # starts a comment only where a word would start: not in $#, ${#name} or a#b.</summary>
    private static bool StartsAComment(string line, int at) => at == 0 || line[at - 1] is ' ' or '\t' or ';' or '&' or '|' or '(' or ')';

    /// <summary>
    /// Where text that begins at <paramref name="from"/> ends: at its closing quote, or at the line's end when it goes on. Nothing
    /// escapes the quote of '...'; in "...", a backslash does, and $( ... ) holds code, whose own quotes do not end the text.
    /// </summary>
    private static int TextEnd(string line, int from, char quote)
    {
        if (quote == '\'') return line.IndexOf('\'', from) is var closing and >= 0 ? closing : line.Length;

        for (var at = from; at < line.Length; at++)
        {
            if (line[at] == '\\') at++;
            else if (line[at] == '"') return at;
            else if (line[at] == '$' && at + 1 < line.Length && line[at + 1] == '(' && CommandEnd(line, at + 2) is { } end) at = end;
        }

        return line.Length;
    }

    /// <summary>Where the ) that closes a $( is, or null when it is not on the line.</summary>
    private static int? CommandEnd(string line, int from)
    {
        var depth = 1;
        for (var at = from; at < line.Length; at++)
        {
            switch (line[at])
            {
                case '\\':
                    at++;
                    break;
                case '"' or '\'':
                    at = TextEnd(line, at + 1, line[at]);
                    break;
                case '(':
                    depth++;
                    break;
                case ')' when --depth == 0:
                    return at;
            }
        }

        return null;
    }

    private static void Blank(char[] chars, int from, int to)
    {
        for (var at = from; at < Math.Min(to, chars.Length); at++) chars[at] = ' ';
    }
}
