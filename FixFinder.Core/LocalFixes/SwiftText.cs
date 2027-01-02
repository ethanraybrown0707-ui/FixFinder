using System.Text;

namespace FixFinder.Core.LocalFixes;

/// <summary>
/// Which of a Swift line is code, and which is text or a comment, told a line at a time - so that a file Swift itself cannot read,
/// with a quote or a brace left open, can still be looked through.
/// </summary>
/// <remarks>
/// What a text puts in - <c>"Total: \(total) of \(marks.count)"</c> - is code, and stays: <c>"         total       marks.count "</c>.
/// A text inside that code is masked whole, quotes and all, so the quotes left on a line are those of the texts the line itself holds.
/// Comments hold others, each with an end of its own. A text begun <c>#"</c> ends <c>"#</c>, and puts values in with <c>\#(</c>.
/// </remarks>
internal static class SwiftText
{
    private const string Prefix = "swift:";

    // What a line is inside, the outermost first: a comment, a text, a text in three quotes, the code \( puts in one, and brackets in that code.
    private const char Comment = 'c', Text = 'q', LongText = 't', PutIn = '$', Brackets = '(';

    /// <summary>
    /// The line with its text and its comments replaced by spaces. <paramref name="open"/> is what the line begins inside, and is
    /// left as what the next line begins inside.
    /// </summary>
    public static string Mask(string line, ref string? open)
    {
        var inside = Restored(open);
        var masked = Read(line, inside, out _);

        // Text in single quotes ends where its line does: a quote left open is a mistake on its own line.
        var leftOpen = inside.FindIndex(each => each.Kind == Text);
        if (leftOpen >= 0) inside.RemoveRange(leftOpen, inside.Count - leftOpen);

        open = inside.Count == 0 ? null : Prefix + string.Concat(inside.Select(each => $"{each.Kind}{each.Hashes}"));
        return masked;
    }

    /// <summary>Where the comment on a line starts, or null when it has none.</summary>
    public static int? CommentStart(string line)
    {
        Read(line, [], out var comment);
        return comment;
    }

    /// <summary>One thing a line is inside, and how many # its text was begun with.</summary>
    private readonly record struct Inside(char Kind, int Hashes);

    private static List<Inside> Restored(string? open)
    {
        var inside = new List<Inside>();
        if (open is null || !open.StartsWith(Prefix, StringComparison.Ordinal)) return inside;

        for (var at = Prefix.Length; at + 1 < open.Length; at += 2) inside.Add(new Inside(open[at], open[at + 1] - '0'));
        return inside;
    }

    private static string Read(string line, List<Inside> inside, out int? comment)
    {
        comment = null;
        var chars = line.ToCharArray();
        var at = 0;

        bool Next(string sign) => string.CompareOrdinal(line, at, sign, 0, sign.Length) == 0;

        int HashesFrom(int start)
        {
            var end = start;
            while (end < line.Length && line[end] == '#' && end - start < 9) end++;
            return end - start;
        }

        void Blank(int count)
        {
            for (var end = Math.Min(at + count, chars.Length); at < end; at++) chars[at] = ' ';
        }

        // The quotes of a text inside another's code go with it.
        bool IsWithinText() => inside.Exists(each => each.Kind == PutIn);

        void Leave() => inside.RemoveAt(inside.Count - 1);

        while (at < chars.Length)
        {
            var (kind, hashes) = inside.Count == 0 ? default : inside[^1];

            if (kind == Comment)
            {
                var (ends, begins) = (Next("*/"), Next("/*"));
                if (ends) Leave();
                else if (begins) inside.Add(new Inside(Comment, 0));
                Blank(ends || begins ? 2 : 1);
            }
            else if (kind is Text or LongText)
            {
                if (line[at] == '\\' && HashesFrom(at + 1) >= hashes)
                {
                    var after = at + 1 + hashes;
                    var putsIn = after < line.Length && line[after] == '(';
                    Blank(hashes + 2);
                    if (putsIn) inside.Add(new Inside(PutIn, 0));
                }
                else if (line[at] == '"' && (kind == Text || Next("\"\"\"")) && HashesFrom(at + (kind == Text ? 1 : 3)) >= hashes)
                {
                    Leave();
                    if (kind == LongText) Blank(3);
                    else if (IsWithinText()) Blank(1);
                    else at++;
                    Blank(hashes);
                }
                else
                {
                    Blank(1);
                }
            }
            else if (Next("//"))
            {
                comment ??= at;
                Blank(chars.Length);
            }
            else if (Next("/*"))
            {
                comment ??= at;
                inside.Add(new Inside(Comment, 0));
                Blank(2);
            }
            else if (HashesFrom(at) is var begun && at + begun < line.Length && line[at + begun] == '"')
            {
                Blank(begun);
                var isLong = Next("\"\"\"");
                if (isLong) Blank(3);
                else if (IsWithinText()) Blank(1);
                else at++;
                inside.Add(new Inside(isLong ? LongText : Text, begun));
            }
            else if (line[at] == '(' && inside.Count > 0)
            {
                inside.Add(new Inside(Brackets, 0));
                at++;
            }
            else if (line[at] == ')' && inside.Count > 0)
            {
                Leave();
                if (kind == PutIn) Blank(1);
                else at++;
            }
            else
            {
                at++;
            }
        }

        return new string(chars);
    }
}
