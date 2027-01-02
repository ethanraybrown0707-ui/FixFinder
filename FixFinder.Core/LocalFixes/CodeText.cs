using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.LocalFixes;

/// <summary>Which comment and string rules a line of code follows.</summary>
public enum Syntax
{
    Python,

    CLike,

    /// <summary>C's comments, and Scala's triple-quoted strings, which run on over as many lines as they need.</summary>
    Scala,

    /// <summary>
    /// OCaml's: comments between (* and *), and no comment to the end of a line. A quote is a character only as 'a' or
    /// '\n' - 'a on its own is a type variable, and x' is a name, as OCaml lets a name end in a quote.
    /// </summary>
    OCaml,

    /// <summary>
    /// Lua's: -- to the end of a line, and --[[ ]] comments and [[ ]] strings - with as many = between the brackets as they
    /// like, [==[ ]==] - that run on over as many lines as they need.
    /// </summary>
    Lua,

    /// <summary>Perl's: # to the end of a line - but not the # of $#marks, the last position of @marks.</summary>
    Perl,

    /// <summary>Fortran's: ! to the end of a line - which is why if (mark != 40) is read as if (mark, and a comment.</summary>
    Fortran,

    /// <summary>
    /// Erlang's: % to the end of a line, text in double quotes and atoms in single ones - but $% and $" are characters, and code.
    /// </summary>
    Erlang,

    /// <summary>
    /// F#'s: OCaml's comments between (* and *) and its quotes - 'a' is a character, 'a a type variable and x' a name - and
    /// also // to the end of a line, text in """ that runs on over as many lines as it needs, and verbatim text, @"C:\marks",
    /// whose backslashes are only backslashes. (*) is the multiplication operator, not the start of a comment.
    /// </summary>
    FSharp,

    /// <summary>
    /// PowerShell's: # to the end of a line and &lt;# #&gt; comments over as many lines as they need; text in single quotes, where
    /// '' is a quote, and in double quotes, where a backtick escapes the next character and $( ) holds code with quotes of its
    /// own; and here-strings, @" or @' ending a line, which run on until "@ or '@ starts one.
    /// </summary>
    PowerShell,

    /// <summary>
    /// Bash's: # to the end of a line, where a word could start; text in single quotes, which nothing escapes, and in double, whose
    /// $( ) holds code, both running on over as many lines as they need; and here-documents, from &lt;&lt;END to END.
    /// </summary>
    Bash,

    /// <summary>Kotlin's: C's comments, which hold others, text that puts in values, "$total of ${marks.size}", and """ over several lines.</summary>
    Kotlin,

    /// <summary>Swift's: C's comments, which hold others, text that puts in values, "\(total) of \(marks.count)", """ over several lines, and #"..."#.</summary>
    Swift,
}

/// <summary>What the text between two backticks is in a language written as C is.</summary>
public enum Backticks
{
    /// <summary>Nothing of its own: most languages write nothing between backticks.</summary>
    NotText,

    /// <summary>JavaScript's and TypeScript's template string, over as many lines as it needs, with code in each ${...}.</summary>
    TemplateStrings,

    /// <summary>Go's raw string, over as many lines as it needs, in which a backslash is a backslash.</summary>
    RawStrings,
}

/// <summary>Small, exact readings of source lines, shared by every rule.</summary>
public static partial class CodeText
{
    [GeneratedRegex(@"[A-Za-z_$][A-Za-z0-9_$]*")]
    private static partial Regex WordPattern();

    public static string Indentation(string line) => line[..(line.Length - line.TrimStart().Length)];

    /// <summary>
    /// The statements written on one masked line of a language with braces, each with where it starts on the line: the
    /// pieces between the line's ends and each <c>;</c>, <c>{</c> or <c>}</c> outside brackets, a piece keeping the
    /// <c>;</c> that ends it. So a check of one statement finds it on a line holding several - <c>String s = " hi ";
    /// s.trim(); print(s);</c> - and a line of one statement is one piece, the whole line. A <c>for</c> header's
    /// <c>;</c> are inside its brackets and end nothing; a piece of nothing but spaces is left out.
    /// </summary>
    public static IEnumerable<(int Start, string Text)> Statements(string maskedLine)
    {
        var depth = 0;
        var start = 0;
        for (var at = 0; at < maskedLine.Length; at++)
        {
            var character = maskedLine[at];
            if (character is '(' or '[') depth++;
            else if (character is ')' or ']') depth = Math.Max(0, depth - 1);
            else if (depth == 0 && character is ';' or '{' or '}')
            {
                var end = character == ';' ? at + 1 : at;
                if (maskedLine.AsSpan(start, end - start).Trim().Length > 0) yield return (start, maskedLine[start..end]);
                start = at + 1;
            }
        }

        if (maskedLine.AsSpan(start).Trim().Length > 0) yield return (start, maskedLine[start..]);
    }

    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    public static string Mask(string line, Syntax syntax, ref string? open)
    {
        if (syntax == Syntax.Bash) return BashText.Mask(line, ref open);
        if (syntax == Syntax.Kotlin) return KotlinText.Mask(line, ref open);
        if (syntax == Syntax.Swift) return SwiftText.Mask(line, ref open);

        var chars = line.ToCharArray();
        var i = 0;

        while (i < chars.Length)
        {
            if (open is { } delimiter)
            {
                // A PowerShell here-string ends only where "@ or '@ starts a line.
                if (delimiter is "@\"" or "@'")
                {
                    var hereStringEnds = i == 0 && line.StartsWith(delimiter[1] + "@", StringComparison.Ordinal);
                    var hereStringStop = hereStringEnds ? 2 : chars.Length;
                    for (var k = i; k < hereStringStop; k++) chars[k] = ' ';

                    if (hereStringEnds) open = null;
                    i = hereStringStop;
                    continue;
                }

                // OCaml's and F#'s comments can hold others, each with a *) of its own: one (* is kept for each that is open.
                if (delimiter.StartsWith("(*", StringComparison.Ordinal))
                {
                    var closes = line.IndexOf("*)", i, StringComparison.Ordinal) is var closing and >= 0 ? closing : chars.Length;
                    var opens = line.IndexOf("(*", i, StringComparison.Ordinal) is var opening and >= 0 ? opening : chars.Length;
                    var commentStop = Math.Min(chars.Length, Math.Min(closes, opens) + 2);
                    for (var k = i; k < commentStop; k++) chars[k] = ' ';

                    if (opens < closes && OpensMLComment(line, opens, syntax)) open = delimiter + "(*";
                    else if (closes < opens) open = delimiter.Length > 2 ? delimiter[2..] : null;
                    i = commentStop;
                    continue;
                }

                var close = delimiter switch { "/*" => "*/", "<#" => "#>", _ => delimiter };
                var at = delimiter.Length == 1 ? QuoteEnd(line, i, delimiter[0])
                    : syntax == Syntax.Python ? TripleQuoteEnd(line, i, close) : line.IndexOf(close, i, StringComparison.Ordinal);
                var stop = at < 0 ? chars.Length : at + close.Length;

                for (var k = i; k < stop; k++) chars[k] = ' ';

                // The quotes of text carried over lines are left, as they are for text on one line.
                if (at >= 0 && delimiter.Length == 1) chars[at] = delimiter[0];

                // Python carries text between single quotes to the next line only past a backslash at the line's end.
                if (at >= 0 || delimiter.Length == 1 && syntax == Syntax.Python && !EndsInABackslashOfItsOwn(line)) open = null;
                i = stop;
                continue;
            }

            var c = line[i];
            var next = i + 1 < line.Length ? line[i + 1] : '\0';
            var commentsLikeC = syntax is Syntax.CLike or Syntax.Scala;

            if (syntax == Syntax.Lua && (c == '[' || (c == '-' && next == '-')))
            {
                var bracketAt = c == '-' ? i + 2 : i;

                if (LuaLongBracket(line, bracketAt) is { } longBracket)
                {
                    var openingEnd = bracketAt + longBracket.OpeningLength;
                    for (var k = i; k < openingEnd; k++) chars[k] = ' ';

                    open = longBracket.Closing;
                    i = openingEnd;
                    continue;
                }

                if (c == '-')
                {
                    for (var k = i; k < chars.Length; k++) chars[k] = ' ';
                    break;
                }
            }

            if (syntax == Syntax.PowerShell)
            {
                if (PowerShellCommentOrText(line, i) is not { } part)
                {
                    // A backtick outside text escapes the character after it, which is then code: `" is a quote, not text.
                    i += c == '`' ? 2 : 1;
                    continue;
                }

                for (var k = part.Start; k < Math.Min(part.End, chars.Length); k++) chars[k] = ' ';

                open = part.OpensOver;
                i = Math.Min(part.End + (part.Kind == PowerShellPart.Text ? 1 : 0), chars.Length);
                continue;
            }

            // An Erlang character - $a, $%, $", $\n - is code, whatever character it is.
            if (syntax == Syntax.Erlang && c == '$')
            {
                i += next == '\\' ? 3 : 2;
                continue;
            }

            if ((syntax == Syntax.Python && c == '#') || (syntax == Syntax.Perl && IsPerlComment(line, i)) || (syntax == Syntax.Fortran && c == '!') ||
                (syntax == Syntax.Erlang && c == '%') || ((commentsLikeC || syntax == Syntax.FSharp) && c == '/' && next == '/'))
            {
                for (var k = i; k < chars.Length; k++) chars[k] = ' ';
                break;
            }

            if ((commentsLikeC && c == '/' && next == '*') || OpensMLComment(line, i, syntax))
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                open = syntax is Syntax.OCaml or Syntax.FSharp ? "(*" : "/*";
                i += 2;
                continue;
            }

            // F#'s verbatim text, @"C:\marks": a backslash is a backslash, and "" is a quote inside it.
            if (syntax == Syntax.FSharp && c == '@' && next == '"')
            {
                var j = i + 2;

                while (j < line.Length && (line[j] != '"' || (j + 1 < line.Length && line[j + 1] == '"')))
                    j += line[j] == '"' ? 2 : 1;

                for (var k = i + 2; k < Math.Min(j, chars.Length); k++) chars[k] = ' ';

                i = Math.Min(j + 1, chars.Length);
                continue;
            }

            // From Erlang/OTP 27, """ opens text over several lines when it is the last thing on its line: """a""" is three texts.
            var tripleQuoted = syntax == Syntax.Python ? c is '"' or '\''
                : c == '"' && (syntax is Syntax.Scala or Syntax.FSharp || syntax == Syntax.Erlang && i + 3 == line.TrimEnd().Length);

            if (tripleQuoted && i + 2 < line.Length && line[i + 1] == c && line[i + 2] == c)
            {
                chars[i] = ' ';
                chars[i + 1] = ' ';
                chars[i + 2] = ' ';
                open = new string(c, 3);
                i += 3;
                continue;
            }

            if (syntax is Syntax.OCaml or Syntax.FSharp && c == '\'')
            {
                // A character between quotes is masked; a quote that ends a name, or starts a type variable, is code.
                var characterEnd = i > 0 && IsWordChar(line[i - 1]) ? -1 : OCamlCharacterEnd(line, i);

                if (characterEnd > i)
                {
                    for (var k = i + 1; k < characterEnd; k++) chars[k] = ' ';
                    i = characterEnd + 1;
                }
                else
                {
                    i++;
                }

                continue;
            }

            if (c is '"' or '\'')
            {
                var j = i + 1;

                while (j < line.Length && line[j] != c)
                {
                    if (line[j] == '\\') j++;
                    j++;
                }

                for (var k = i + 1; k < Math.Min(j, chars.Length); k++) chars[k] = ' ';

                // A backslash at the end of a line carries Python's, OCaml's and F#'s text on to the next.
                if ((c == '"' && syntax is Syntax.OCaml or Syntax.FSharp || syntax == Syntax.Python) && QuoteEnd(line, i + 1, c) < 0 && EndsInABackslashOfItsOwn(line))
                    open = c.ToString();

                i = Math.Min(j + 1, chars.Length);
                continue;
            }

            i++;
        }

        return new string(chars);
    }

    /// <summary>Where the quote that ends text begun before <paramref name="from"/> is - not one a backslash is before - or -1 when it is not on the line.</summary>
    private static int QuoteEnd(string line, int from, char quote)
    {
        for (var at = from; at < line.Length; at += line[at] == '\\' ? 2 : 1)
            if (line[at] == quote) return at;

        return -1;
    }

    /// <summary>Where the three quotes that end Python's text are: past every quote with a backslash before it, as in \""".</summary>
    private static int TripleQuoteEnd(string line, int from, string quotes)
    {
        for (var at = from; at < line.Length; at += line[at] == '\\' ? 2 : 1)
            if (string.CompareOrdinal(line, at, quotes, 0, quotes.Length) == 0) return at;

        return -1;
    }

    /// <summary>Whether a line ends in a backslash that is not itself written after one: \ and not \\.</summary>
    private static bool EndsInABackslashOfItsOwn(string line) => (line.Length - line.AsSpan().TrimEnd('\\').Length) % 2 == 1;

    /// <summary>
    /// Where the closing quote of an OCaml character starting at <paramref name="start"/> is - 'a', '\n', '\'', '\065',
    /// '\x41' - or -1 when the quote starts no character, as in the type variable 'a, or a line ends straight after '\.
    /// </summary>
    private static int OCamlCharacterEnd(string line, int start)
    {
        if (start + 2 < line.Length && line[start + 1] != '\\' && line[start + 2] == '\'') return start + 2;
        if (start + 1 >= line.Length || line[start + 1] != '\\' || start + 3 > line.Length) return -1;

        var closing = line.IndexOf('\'', start + 3);
        return closing > start && closing - start <= 5 ? closing : -1;
    }

    /// <summary>
    /// The Lua long bracket that opens at <paramref name="start"/> - [[, or [ with = signs and another [ - as how many
    /// characters it takes and what closes it: ]] or ] with as many = and another ]. Null when no long bracket opens there.
    /// </summary>
    private static (int OpeningLength, string Closing)? LuaLongBracket(string line, int start)
    {
        if (start >= line.Length || line[start] != '[') return null;

        var equalsSigns = 0;
        while (start + 1 + equalsSigns < line.Length && line[start + 1 + equalsSigns] == '=') equalsSigns++;

        var secondBracket = start + 1 + equalsSigns;
        if (secondBracket >= line.Length || line[secondBracket] != '[') return null;

        return (equalsSigns + 2, "]" + new string('=', equalsSigns) + "]");
    }

    /// <summary>Whether (* at <paramref name="at"/> opens an OCaml or F# comment - in F#, (*) is the multiplication operator.</summary>
    private static bool OpensMLComment(string line, int at, Syntax syntax) =>
        syntax is Syntax.OCaml or Syntax.FSharp && line[at] == '(' && at + 1 < line.Length && line[at + 1] == '*' &&
        !(syntax == Syntax.FSharp && at + 2 < line.Length && line[at + 2] == ')');

    private enum PowerShellPart
    {
        Comment,
        Text,
    }

    /// <summary>
    /// The PowerShell comment or text that starts at <paramref name="at"/>, as where it is blanked from and to - its quotes
    /// left - and, for one that runs on to the next line, what opens it: &lt;# or a here-string's @" or @'. Null when neither
    /// starts there.
    /// </summary>
    private static (PowerShellPart Kind, int Start, int End, string? OpensOver)? PowerShellCommentOrText(string line, int at)
    {
        var c = line[at];
        var next = at + 1 < line.Length ? line[at + 1] : '\0';

        if (c == '<' && next == '#')
        {
            var closing = line.IndexOf("#>", at + 2, StringComparison.Ordinal);
            return closing < 0 ? (PowerShellPart.Comment, at, line.Length, "<#") : (PowerShellPart.Comment, at, closing + 2, null);
        }

        // A # starts a comment where a word cannot go on through it: Write-Output a#b prints a#b.
        if (c == '#' && (at == 0 || char.IsWhiteSpace(line[at - 1]) || line[at - 1] is ';' or '{' or '}' or '(' or ')' or '|' or '=' or ','))
            return (PowerShellPart.Comment, at, line.Length, null);

        if (c == '@' && next is '"' or '\'' && line[(at + 2)..].Trim().Length == 0)
            return (PowerShellPart.Text, at + 2, line.Length, "@" + next);

        if (c == '\'')
        {
            var end = at + 1;
            while (end < line.Length && !(line[end] == '\'' && (end + 1 >= line.Length || line[end + 1] != '\''))) end += line[end] == '\'' ? 2 : 1;
            return (PowerShellPart.Text, at + 1, end, null);
        }

        if (c == '"')
        {
            var (end, depth) = (at + 1, 0);
            while (end < line.Length)
            {
                var inside = line[end];
                if (inside == '`')
                {
                    end += 2;
                    continue;
                }

                if (depth == 0 && inside == '"')
                {
                    if (end + 1 < line.Length && line[end + 1] == '"')
                    {
                        end += 2;
                        continue;
                    }

                    break;
                }

                if (inside == '$' && end + 1 < line.Length && line[end + 1] == '(') (depth, end) = (depth + 1, end + 1);
                else if (depth > 0 && inside == '(') depth++;
                else if (depth > 0 && inside == ')') depth--;
                end++;
            }

            return (PowerShellPart.Text, at + 1, end, null);
        }

        return null;
    }

    /// <summary>Whether the # at <paramref name="at"/> starts a Perl comment, rather than being the # of $#marks.</summary>
    private static bool IsPerlComment(string line, int at) => line[at] == '#' && (at == 0 || line[at - 1] != '$');

    public static string Mask(string line, Syntax syntax)
    {
        string? open = null;
        return Mask(line, syntax, ref open);
    }

    /// <param name="backticks">
    /// What text between backticks is in the lines' language. In JavaScript and TypeScript a template string is text, but for the
    /// code in each ${...} in it - and so is a regular expression, between its slashes; in Go a raw string is, all of it.
    /// </param>
    public static IReadOnlyList<string> MaskAll(IReadOnlyList<string> lines, Syntax syntax, Backticks backticks) => MaskAll(backticks switch
    {
        Backticks.TemplateStrings when syntax == Syntax.CLike && lines.Any(line => line.Contains('`') || line.Contains('/')) => WithTemplatesAndPatternsBlanked(lines),
        Backticks.RawStrings when lines.Any(line => line.Contains('`')) => WithRawStringsBlanked(lines),
        _ => lines,
    }, syntax);

    /// <summary>
    /// The lines with the text of every raw string of Go's replaced by spaces, its backticks kept, so a quote or the start of a
    /// comment written in one - the /* of a pattern such as `^/[/*]` - is not read as code. A backtick in a comment, or between
    /// quotes, starts nothing.
    /// </summary>
    private static IReadOnlyList<string> WithRawStringsBlanked(IReadOnlyList<string> lines)
    {
        var (inRawString, inBlockComment) = (false, false);
        var blanked = new string[lines.Count];

        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var characters = line.ToCharArray();

            for (var at = 0; at < line.Length; at++)
            {
                if (inRawString)
                {
                    if (line[at] == '`') inRawString = false;
                    else characters[at] = ' ';
                }
                else if (inBlockComment)
                {
                    if (string.CompareOrdinal(line, at, "*/", 0, 2) != 0) continue;
                    inBlockComment = false;
                    at++;
                }
                else if (string.CompareOrdinal(line, at, "//", 0, 2) == 0) break;
                else if (string.CompareOrdinal(line, at, "/*", 0, 2) == 0)
                {
                    inBlockComment = true;
                    at++;
                }
                else if (line[at] is '"' or '\'')
                {
                    var quote = line[at];
                    for (at++; at < line.Length && line[at] != quote; at++)
                        if (line[at] == '\\') at++;
                }
                else inRawString = line[at] == '`';
            }

            blanked[lineIndex] = new string(characters);
        }

        return blanked;
    }

    /// <summary>What JavaScript writes before a value: after one of these words a / starts a regular expression, and after any other it divides.</summary>
    [GeneratedRegex(@"(?<![\w$.])(?:return|typeof|case|in|of|do|else|void|delete|throw|new|instanceof|yield|await)$")]
    private static partial Regex WordBeforeAValue();

    /// <summary>
    /// Where the regular expression starting at a / ends - past its closing / and its flags - or null when the / divides: the code
    /// before it, which ends at <paramref name="codeEnd"/> in a line, ends with a value, or no / closes it on its line.
    /// </summary>
    private static int? PatternEnd(string line, int start, string lineBefore, int codeEnd)
    {
        // The longest of the words, instanceof, and the character before it: all that is read of a line that may be a whole program.
        const int ReadBefore = 12;
        var before = lineBefore.AsSpan(Math.Max(0, codeEnd - ReadBefore), Math.Min(codeEnd, ReadBefore));
        var valueIsDue = before.Length == 0 || before.EndsWith("=>") || WordBeforeAValue().IsMatch(before) ||
                         before[^1] is '(' or ',' or '=' or ':' or '[' or '!' or '&' or '|' or '?' or '{' or ';' or '~' or '%' or '^' or '*' ||
                         before[^1] is '+' or '-' && !(before.Length > 1 && before[^2] == before[^1]);
        if (!valueIsDue) return null;

        var inBrackets = false;
        for (var at = start + 1; at < line.Length; at++)
        {
            if (line[at] == '\\') at++;
            else if (line[at] == '[') inBrackets = true;
            else if (line[at] == ']') inBrackets = false;
            else if (line[at] == '/' && !inBrackets)
            {
                at++;
                while (at < line.Length && char.IsAsciiLetter(line[at])) at++;
                return at;
            }
        }

        return null;
    }

    /// <summary>
    /// The lines with the text of every JavaScript template string replaced by spaces - its backticks and the ${ and } around the
    /// code in it kept, and the code itself - and that of every regular expression, its slashes kept, so a quote, a // or a word
    /// written in either is not read as code. A backtick in a comment or between quotes starts nothing.
    /// </summary>
    private static IReadOnlyList<string> WithTemplatesAndPatternsBlanked(IReadOnlyList<string> lines)
    {
        // The last line before this one with code on it, up to where its code ends: what a / starting a line comes after.
        var (lineAbove, codeAboveEnd) = ("", 0);
        const int InTemplateText = -1;
        // One entry for each template open: InTemplateText, or how many braces deep the code of its ${...} is.
        var openTemplates = new Stack<int>();
        var inBlockComment = false;
        var blanked = new string[lines.Count];

        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var line = lines[lineIndex];
            var characters = line.ToCharArray();
            var at = 0;
            var codeEnd = 0;

            while (at < line.Length)
            {
                var character = line[at];
                var next = at + 1 < line.Length ? line[at + 1] : '\0';

                if (inBlockComment)
                {
                    var commentEnd = line.IndexOf("*/", at, StringComparison.Ordinal);
                    if (commentEnd < 0) break;
                    inBlockComment = false;
                    at = commentEnd + 2;
                    continue;
                }

                if (openTemplates.TryPeek(out var innermost) && innermost == InTemplateText)
                {
                    if (character == '`')
                    {
                        openTemplates.Pop();
                        codeEnd = ++at;
                    }
                    else if (character == '$' && next == '{')
                    {
                        openTemplates.Pop();
                        openTemplates.Push(0);
                        codeEnd = at += 2;
                    }
                    else
                    {
                        // A backslash escapes what follows it - \` is a backtick in the text - and both are text.
                        var textLength = character == '\\' && at + 1 < line.Length ? 2 : 1;
                        for (var blank = at; blank < at + textLength; blank++) characters[blank] = ' ';
                        at += textLength;
                    }

                    continue;
                }

                if (character == '/' && next == '/') break;
                if (character == '/' && next == '*')
                {
                    inBlockComment = true;
                    at += 2;
                    continue;
                }

                if (character is '"' or '\'')
                {
                    var closing = at + 1;
                    while (closing < line.Length && line[closing] != character) closing += line[closing] == '\\' ? 2 : 1;
                    at = closing + 1;
                    codeEnd = Math.Min(at, line.Length);
                    continue;
                }

                if (character == '/' && (codeEnd > 0 ? PatternEnd(line, at, line, codeEnd) : PatternEnd(line, at, lineAbove, codeAboveEnd)) is { } patternEnd)
                {
                    var closingSlash = line.LastIndexOf('/', patternEnd - 1);
                    for (var blank = at + 1; blank < patternEnd; blank++)
                        if (blank != closingSlash) characters[blank] = ' ';
                    codeEnd = at = patternEnd;
                    continue;
                }

                if (character == '`') openTemplates.Push(InTemplateText);
                else if (character == '{' && openTemplates.Count > 0) openTemplates.Push(openTemplates.Pop() + 1);
                else if (character == '}' && openTemplates.Count > 0)
                {
                    var depth = openTemplates.Pop();
                    openTemplates.Push(depth == 0 ? InTemplateText : depth - 1);
                }

                at++;
                if (!char.IsWhiteSpace(character)) codeEnd = at;
            }

            if (codeEnd > 0) (lineAbove, codeAboveEnd) = (line, codeEnd);
            blanked[lineIndex] = new string(characters);
        }

        return blanked;
    }

    /// <summary>
    /// Whether a masked line ends a block indented by <paramref name="indent"/>: code indented no more than what heads it. A
    /// blank line does not, nor a comment, nor one that goes on with a statement of the block's.
    /// </summary>
    public static bool EndsBlock(string maskedLine, int indent)
    {
        var code = maskedLine.AsSpan().TrimStart();
        return code.Length > 0 && maskedLine.Length - code.Length <= indent && !GoesOnWithAStatement(code);
    }

    /// <summary>
    /// Whether a masked line's code can only go on with a statement begun above it, however it is indented: a ) or ] closing
    /// what is open, a comma, or - after a text of many lines, whose own lines and quotes are blank - .format(...) or % (...).
    /// </summary>
    public static bool GoesOnWithAStatement(ReadOnlySpan<char> code) =>
        code.Length > 0 && (code[0] is ')' or ']' or ',' ||
                            code.Length > 1 && (code[0] == '.' && char.IsAsciiLetterLower(code[1]) || code[0] == '%' && code[1] is ' ' or '('));

    public static IReadOnlyList<string> MaskAll(IReadOnlyList<string> lines, Syntax syntax)
    {
        string? open = null;
        var masked = new string[lines.Count];

        for (var i = 0; i < lines.Count; i++) masked[i] = Mask(lines[i], syntax, ref open);

        return masked;
    }

    public static (string Code, string Tail) SplitComment(string line, Syntax syntax)
    {
        var end = CommentStart(line, syntax) ?? line.Length;
        var code = line[..end].TrimEnd();

        return (code, line[code.Length..]);
    }

    private static int? CommentStart(string line, Syntax syntax)
    {
        if (syntax == Syntax.Bash) return BashText.CommentStart(line);
        if (syntax == Syntax.Kotlin) return KotlinText.CommentStart(line);
        if (syntax == Syntax.Swift) return SwiftText.CommentStart(line);

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (syntax == Syntax.PowerShell)
            {
                if (PowerShellCommentOrText(line, i) is not { } part)
                {
                    if (c == '`') i++;
                    continue;
                }

                if (part.Kind == PowerShellPart.Comment) return i;
                i = part.End;
                continue;
            }

            if (syntax is Syntax.OCaml or Syntax.FSharp && c == '\'')
            {
                var characterEnd = i > 0 && IsWordChar(line[i - 1]) ? -1 : OCamlCharacterEnd(line, i);
                if (characterEnd > i) i = characterEnd;
                continue;
            }

            if (syntax == Syntax.Erlang && c == '$')
            {
                i += i + 1 < line.Length && line[i + 1] == '\\' ? 2 : 1;
                continue;
            }

            if (c is '"' or '\'')
            {
                var j = i + 1;

                while (j < line.Length && line[j] != c)
                {
                    if (line[j] == '\\') j++;
                    j++;
                }

                i = j;
                continue;
            }

            if (syntax == Syntax.Python && c == '#') return i;
            if (syntax is Syntax.CLike or Syntax.Scala && c == '/' && i + 1 < line.Length && line[i + 1] is '/' or '*') return i;
            if (OpensMLComment(line, i, syntax)) return i;
            if (syntax == Syntax.FSharp && c == '/' && i + 1 < line.Length && line[i + 1] == '/') return i;
            if (syntax == Syntax.Lua && c == '-' && i + 1 < line.Length && line[i + 1] == '-') return i;
            if (syntax == Syntax.Perl && IsPerlComment(line, i)) return i;
            if (syntax == Syntax.Fortran && c == '!') return i;
            if (syntax == Syntax.Erlang && c == '%') return i;
        }

        return null;
    }

    public static HashSet<string> Identifiers(IEnumerable<string> maskedLines)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in maskedLines)
            foreach (Match match in WordPattern().Matches(line))
                if (match.Index == 0 || !char.IsDigit(line[match.Index - 1]))
                    words.Add(match.Value);

        return words;
    }

    public static int Distance(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal)) return 0;
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return 1;

        var d = new int[a.Length + 1, b.Length + 1];

        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;

                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }

        return d[a.Length, b.Length];
    }

    public static string? Nearest(string wrong, IEnumerable<string> candidates, IReadOnlyList<string>? preferred = null)
    {
        if (wrong.Length < 3) return null;

        var limit = wrong.Length <= 4 ? 1 : 2;

        var closest = new List<string>();
        var bestDistance = int.MaxValue;

        foreach (var candidate in candidates.Distinct(StringComparer.Ordinal))
        {
            if (candidate == wrong || Math.Abs(candidate.Length - wrong.Length) > limit) continue;

            var distance = Distance(wrong, candidate);
            if (distance > limit) continue;

            if (distance < bestDistance)
            {
                closest = [candidate];
                bestDistance = distance;
            }
            else if (distance == bestDistance)
            {
                closest.Add(candidate);
            }
        }

        if (closest.Count == 1) return closest[0];

        return preferred?.FirstOrDefault(closest.Contains);
    }

    public static string? ReplaceWord(string line, string word, string replacement, Syntax syntax, int? nearColumn = null)
    {
        var masked = Mask(line, syntax);
        var hits = new List<int>();

        for (var at = masked.IndexOf(word, StringComparison.Ordinal); at >= 0;
             at = masked.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var before = at > 0 ? masked[at - 1] : ' ';
            var after = at + word.Length < masked.Length ? masked[at + word.Length] : ' ';

            if (!IsWordChar(before) && !IsWordChar(after)) hits.Add(at);
        }

        int chosen;

        if (hits.Count == 1)
        {
            chosen = hits[0];
        }
        else if (hits.Count > 1 && nearColumn is { } column)
        {
            var near = hits.Where(h => h >= column - 1 && h <= column + 1).ToList();
            if (near.Count != 1) return null;
            chosen = near[0];
        }
        else
        {
            return null;
        }

        return line[..chosen] + replacement + line[(chosen + word.Length)..];
    }

    public static (string Echo, int Column)? Caret(IReadOnlyList<CapturedLine> output, ParsedError error)
    {
        var index = -1;

        for (var i = 0; i < output.Count; i++)
        {
            if (output[i].Sequence != error.FirstLineSequence) continue;

            index = i;
            break;
        }

        if (index < 0 || index + 2 >= output.Count) return null;

        var caret = output[index + 2].Text.TrimEnd();
        if (caret.Trim() != "^") return null;

        return (output[index + 1].Text, caret.Length - 1);
    }
}
