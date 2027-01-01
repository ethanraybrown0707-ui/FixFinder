using System.Text;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// Which of a Kotlin line is code, and which is text or a comment, told a line at a time - so that a file Kotlin itself cannot read,
/// with a quote or a brace left open, can still be looked through.
/// </summary>
/// <remarks>
/// What a text puts in - <c>"Total: $total of ${marks.size}"</c> - is code, and stays: <c>"        total       marks.size "</c>. A
/// text inside that code is masked whole, quotes and all, so the quotes left on a line are those of the texts the line itself holds.
/// Comments hold others, each with an end of its own.
/// </remarks>
internal static class KotlinText
{
    private const string Prefix = "kotlin:";

    // What a line is inside, the outermost first: a comment, a text, a text in three quotes, the code ${ puts in one, and a block in that code.
    private const char Comment = 'c', Text = 'q', LongText = 't', PutIn = '$', Block = '{';

    /// <summary>
    /// The line with its text and its comments replaced by spaces. <paramref name="open"/> is what the line begins inside, and is
    /// left as what the next line begins inside.
    /// </summary>
    public static string Mask(string line, ref string? open)
    {
        var inside = new StringBuilder(open is { } carried && carried.StartsWith(Prefix, StringComparison.Ordinal) ? carried[Prefix.Length..] : "");
        var masked = Read(line, inside, out _);

        // Text in single quotes of three ends where its line does: a quote left open is a mistake on its own line.
        if (inside.Length > 0 && inside[^1] == Text)
        {
            var from = inside.ToString().LastIndexOf(PutIn);
            inside.Length = from < 0 ? 0 : from + 1;
        }

        open = inside.Length == 0 ? null : Prefix + inside;
        return masked;
    }

    /// <summary>Where the comment on a line starts, or null when it has none.</summary>
    public static int? CommentStart(string line)
    {
        Read(line, new StringBuilder(), out var comment);
        return comment;
    }

    private static string Read(string line, StringBuilder inside, out int? comment)
    {
        comment = null;
        var chars = line.ToCharArray();
        var at = 0;

        bool Next(string sign) => string.CompareOrdinal(line, at, sign, 0, sign.Length) == 0;

        void Blank(int count)
        {
            for (var end = Math.Min(at + count, chars.Length); at < end; at++) chars[at] = ' ';
        }

        // The quotes of a text inside another's code go with it.
        bool IsWithinText() => inside.ToString().Contains(PutIn);

        while (at < chars.Length)
        {
            switch (inside.Length == 0 ? '\0' : inside[^1])
            {
                case Comment:
                    if (Next("*/")) inside.Length--;
                    else if (Next("/*")) inside.Append(Comment);
                    Blank(Next("*/") || Next("/*") ? 2 : 1);
                    break;

                case Text when line[at] == '\\':
                    Blank(2);
                    break;

                case Text or LongText when Next("${"):
                    inside.Append(PutIn);
                    Blank(2);
                    break;

                case Text or LongText when line[at] == '$' && at + 1 < line.Length && (char.IsLetter(line[at + 1]) || line[at + 1] is '_' or '`'):
                    Blank(1);
                    while (at < line.Length && (char.IsLetterOrDigit(line[at]) || line[at] is '_' or '`')) at++;
                    break;

                case Text when line[at] == '"':
                    inside.Length--;
                    if (IsWithinText()) Blank(1);
                    else at++;
                    break;

                // The last three of the quotes there are end it: """"Yes"""" is "Yes" with its quotes.
                case LongText when Next("\"\"\"") && !(at + 3 < line.Length && line[at + 3] == '"'):
                    inside.Length--;
                    Blank(3);
                    break;

                case Text or LongText:
                    Blank(1);
                    break;

                default:
                    if (Next("//"))
                    {
                        comment ??= at;
                        Blank(chars.Length);
                    }
                    else if (Next("/*"))
                    {
                        comment ??= at;
                        inside.Append(Comment);
                        Blank(2);
                    }
                    else if (Next("\"\"\""))
                    {
                        Blank(3);
                        inside.Append(LongText);
                    }
                    else if (line[at] == '"')
                    {
                        if (IsWithinText()) Blank(1);
                        else at++;
                        inside.Append(Text);
                    }
                    else if (line[at] == '\'') Character();
                    else if (line[at] == '`') at = line.IndexOf('`', at + 1) is >= 0 and var end ? end + 1 : at + 1;
                    else
                    {
                        if (line[at] == '{' && inside.Length > 0) inside.Append(Block);
                        else if (line[at] == '}' && inside.Length > 0)
                        {
                            var endsWhatWasPutIn = inside[^1] == PutIn;
                            inside.Length--;
                            if (endsWhatWasPutIn) chars[at] = ' ';
                        }

                        at++;
                    }

                    break;
            }
        }

        return new string(chars);

        void Character()
        {
            var isWithin = IsWithinText();
            var end = at + 1;
            while (end < line.Length && line[end] != '\'') end += line[end] == '\\' ? 2 : 1;

            if (isWithin) Blank(1);
            else at++;
            Blank(Math.Min(end, line.Length) - at);
            if (at >= line.Length) return;
            if (isWithin) Blank(1);
            else at++;
        }
    }
}
