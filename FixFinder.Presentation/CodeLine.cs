using System.Text.RegularExpressions;
using FixFinder.Core;

namespace FixFinder.Presentation;

/// <summary>What a piece of a line of code is, which its colour shows.</summary>
public enum CodePart
{
    Plain,
    Keyword,
    Text,
    Number,
    Comment,
    Called,
}

/// <summary>A piece of a line of code, and what it is.</summary>
public sealed record CodePiece(string Text, CodePart Part);

/// <summary>
/// A line of code as it is shown: its number, and its pieces with what each is. The pieces are told apart a line at a time, for their
/// colours alone: nothing Axiom finds rests on them, and a text or a comment running over several lines is coloured only on its first.
/// </summary>
public sealed partial record CodeLine(int Number, IReadOnlyList<CodePiece> Pieces, bool IsMarked = false)
{
    public string NumberText => Number > 0 ? Number.ToString() : "";

    public string Text => string.Concat(Pieces.Select(piece => piece.Text));

    /// <summary>Lines of a file, numbered from <paramref name="first"/>, with the one numbered <paramref name="marked"/> marked.</summary>
    public static IReadOnlyList<CodeLine> Of(IReadOnlyList<string> lines, string file, int first = 1, int? marked = null)
    {
        var comments = CommentsBeginWith(Path.GetExtension(file).ToLowerInvariant());
        return [.. lines.Select((line, index) => new CodeLine(first + index, PiecesOf(line, comments), first + index == marked))];
    }

    public static IReadOnlyList<CodePiece> PiecesOf(string line, string file) => PiecesOf(line, CommentsBeginWith(Path.GetExtension(file).ToLowerInvariant()));

    private static IReadOnlyList<CodePiece> PiecesOf(string line, IReadOnlyList<string> comments)
    {
        var pieces = new List<CodePiece>();
        void Add(string text, CodePart part)
        {
            if (text.Length == 0) return;
            if (pieces.Count > 0 && pieces[^1].Part == part) pieces[^1] = pieces[^1] with { Text = pieces[^1].Text + text };
            else pieces.Add(new CodePiece(text, part));
        }

        var reached = 0;
        foreach (Match token in Token().Matches(line))
        {
            if (token.Index < reached) continue;
            Add(line[reached..token.Index], CodePart.Plain);
            reached = token.Index + token.Length;
            if (comments.Any(mark => string.CompareOrdinal(line, token.Index, mark, 0, mark.Length) == 0))
            {
                Add(line[token.Index..], CodePart.Comment);
                return pieces;
            }

            Add(token.Value, token.Groups["text"].Success ? CodePart.Text
                : token.Groups["number"].Success ? CodePart.Number
                : !token.Groups["word"].Success ? CodePart.Plain
                : Keywords.Contains(token.Value) ? CodePart.Keyword
                : IsCalled(line, reached) ? CodePart.Called : CodePart.Plain);
        }

        Add(line[reached..], CodePart.Plain);
        return pieces;
    }

    private static bool IsCalled(string line, int after)
    {
        while (after < line.Length && line[after] == ' ') after++;
        return after < line.Length && line[after] == '(';
    }

    private static IReadOnlyList<string> CommentsBeginWith(string extension) => extension switch
    {
        ".py" or ".rb" or ".pl" or ".pm" or ".sh" or ".bash" or ".ps1" or ".psm1" or ".ex" or ".exs" or ".r" => ["#"],
        ".lua" => ["--"],
        ".sql" => ["--", "/*"],
        ".erl" => ["%"],
        ".f90" or ".f95" or ".f03" or ".f08" => ["!"],
        ".ml" => ["(*"],
        ".fs" or ".fsx" => ["//", "(*"],
        ".php" => ["//", "#", "/*"],
        ".html" or ".htm" => ["<!--"],
        ".css" => ["/*"],
        _ => ["//", "/*"],
    };

    /// <summary>The words the languages Axiom reads keep for themselves, taken together.</summary>
    private static readonly HashSet<string> Keywords = new(
        """
        abstract and as assert async await begin bool boolean break byte case catch char class const constructor continue data def default defer del
        delete do double elif else elsif end enum except export extends extension extern false False final finally float fn for foreach from fun func
        function global go goto guard if impl implements import in include init inline instanceof int interface internal is lambda let long loop local
        match module mut mutable namespace new nil None nonlocal not null object of open operator or out override package pass private protected
        protocol pub public raise range readonly rec ref repeat return sealed select self short signed sizeof static string String struct super switch
        then this throw throws trait true True try type typedef typeof union unless unsafe unsigned until use using val var virtual void volatile when
        where while with yield
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    [GeneratedRegex("""(?<text>"(?:[^"\\]|\\.)*"?|'(?:[^'\\]|\\.)*'|`[^`]*`)|(?<number>(?<![\w.])\d[\w.]*)|(?<word>[A-Za-z_]\w*)|[#/%!(<-][-/*!]*""")]
    private static partial Regex Token();
}
