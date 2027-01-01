using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>What the Kotlin rules share: what Kotlin said, and the part of a line it was said of.</summary>
internal static partial class KotlinCode
{
    /// <summary>The part of a line an error is about: as many characters as the compiler put carets under, from the first of them.</summary>
    /// <param name="Start">Where the part starts, counted from 0.</param>
    public sealed record Place(SourceFile Source, int Number, string Line, int Start, int Length)
    {
        public string Before => Line[..Start];

        public string Marked => Line.Substring(Start, Length);

        public string After => Line[(Start + Length)..];

        public string Masked => CodeText.MaskAll(Source.Lines, Syntax.Kotlin)[Number - 1];

        /// <summary>The line with the marked part written another way.</summary>
        public string With(string marked) => Before + marked + After;
    }

    /// <summary>The types that hold numbers.</summary>
    public static readonly HashSet<string> NumberTypes = new(StringComparer.Ordinal) { "Int", "Long", "Short", "Byte", "Double", "Float" };

    [GeneratedRegex(@"(?m)^\s*(?<carets>\^+)\s*$")]
    private static partial Regex Carets();

    /// <summary>What a Kotlin compile error or warning says, when it matches.</summary>
    public static Match? Said(LocalFixContext context, Regex message) =>
        context.Error is { LanguageId: "kotlin", ExceptionType: KotlinCompileParser.CompileError or KotlinCompileParser.CompileWarning } error &&
        message.Match(error.Message ?? "") is { Success: true } match ? match : null;

    /// <summary>Whether a Kotlin program stopped with one of these: NumberFormatException, by its short name.</summary>
    public static bool Crashed(LocalFixContext context, params string[] types) =>
        context.Error is { LanguageId: "kotlin" } error && types.Contains(error.ShortExceptionType ?? "", StringComparer.Ordinal);

    /// <summary>The place in a Kotlin file the error is of, or null when there is none that can be read.</summary>
    public static Place? Where(LocalFixContext context)
    {
        if (context.Frame is not { Line: { } number } frame || context.Read(frame.File) is not { } source) return null;
        if (!KotlinProgram.IsKotlin(source.Path) || source.Line(number) is not { } line) return null;

        var start = Math.Clamp((frame.Column ?? 1) - 1, 0, line.Length);
        var marks = Carets().Match(context.Error.RawText.ReplaceLineEndings("\n")) is { Success: true } carets ? carets.Groups["carets"].Length : 0;
        return new Place(source, number, line, start, Math.Min(marks, line.Length - start));
    }

    /// <summary>Where the piece of a line that starts here ends: a name, a number, a text or something in brackets, with what is asked of it after dots.</summary>
    public static int EndOfValue(string masked, int start)
    {
        var at = start;
        while (true)
        {
            if (at < masked.Length && masked[at] is '(' or '[' or '{') at = Brackets.Closing(masked, at) is >= 0 and var close ? close + 1 : masked.Length;
            else if (at < masked.Length && masked[at] is '"' or '\'') at = masked.IndexOf(masked[at], at + 1) is >= 0 and var quote ? quote + 1 : masked.Length;
            else if (at < masked.Length && (char.IsLetterOrDigit(masked[at]) || masked[at] is '_' or '-' && at == start)) while (++at < masked.Length && (char.IsLetterOrDigit(masked[at]) || masked[at] == '_')) { }
            else return at;

            // Brackets come straight after what they are of, and a dot leads on to another part.
            if (at < masked.Length && masked[at] is '(' or '[') continue;
            if (at + 1 < masked.Length && masked[at] == '.' && (char.IsLetterOrDigit(masked[at + 1]) || masked[at + 1] == '_')) at++;
            else if (at + 2 < masked.Length && masked[at] == '?' && masked[at + 1] == '.') at += 2;
            else return at;
        }
    }

    /// <summary>Where the value that ends just before here starts, or -1 when what is there cannot be read as one.</summary>
    public static int StartOfValue(string masked, int end)
    {
        var at = end;
        while (true)
        {
            if (at > 0 && masked[at - 1] is ')' or ']')
            {
                at = Brackets.Opening(masked, at - 1);
                if (at < 0) return -1;
                if (at > 0 && (char.IsLetterOrDigit(masked[at - 1]) || masked[at - 1] is '_' or ')' or ']')) continue;
            }
            else if (at > 0 && masked[at - 1] == '"') return masked.LastIndexOf('"', at - 2);
            else if (at > 0 && (char.IsLetterOrDigit(masked[at - 1]) || masked[at - 1] == '_')) while (at > 0 && (char.IsLetterOrDigit(masked[at - 1]) || masked[at - 1] == '_')) at--;
            else return -1;

            if (at > 1 && masked[at - 1] == '.' && masked[at - 2] == '?') at -= 2;
            else if (at > 0 && masked[at - 1] == '.') at--;
            else return at;
        }
    }

    /// <summary>The line above this one that makes a variable of this name, nearest first, with where its val or var stands.</summary>
    public static (int Number, Group Keyword)? MadeAbove(IReadOnlyList<string> masked, string name, int number)
    {
        var makes = new Regex($@"\b(?<keyword>val|var)\s+{Regex.Escape(name)}(?!\w)");
        for (var index = Math.Min(number, masked.Count) - 1; index >= 0; index--)
            if (makes.Match(masked[index]) is { Success: true } made) return (index + 1, made.Groups["keyword"]);

        return null;
    }

    /// <summary>The heading of the function a line is in: the nearest above that starts one.</summary>
    [GeneratedRegex(@"^\s*(?:(?:private|public|internal|protected|override|open|final|abstract|inline|operator|infix|tailrec|suspend)\s+)*fun\s+(?:<[^>]*>\s*)?(?:[\w<>?, ]+\.)?(?<name>\w+)\s*(?<parameters>\([^()]*(?:\([^()]*\)[^()]*)*\))(?<after>.*)$")]
    public static partial Regex FunctionHeading();
}

/// <summary>
/// One rule of Kotlin's: the compiler's own words, and the change to make where it said them. Each is offered only once a copy of the
/// program with it builds.
/// </summary>
internal sealed class KotlinRule(string id, Regex said, Func<Match, KotlinCode.Place, KotlinRule.Change?> change) : ILocalFixRule
{
    /// <summary>What to do about it: a line written another way, or - with <paramref name="Insert"/> - put in before one.</summary>
    /// <param name="Line">The line as it should be - or, for <paramref name="Insert"/>, one line or more, parted by line ends.</param>
    /// <param name="Number">The line to change, or null for the one the compiler named.</param>
    public sealed record Change(string Title, string Why, string Line, int? Number = null, bool Insert = false, bool OnlyStops = false);

    public string Id => id;

    public LocalFix? Propose(LocalFixContext context)
    {
        if (KotlinCode.Said(context, said) is not { } message || KotlinCode.Where(context) is not { } place || change(message, place) is not { } made) return null;

        var number = made.Number ?? place.Number;
        if (made.Insert) return LocalFix.Insert(id, made.Title, made.Why, place.Source.Path, number, made.Line.Split('\n'));
        return made.Line == place.Source.Lines[number - 1] ? null : LocalFix.ReplaceLine(id, made.Title, made.Why, place.Source.Path, number, made.Line) with { NewLines = made.Line.Split('\n'), OnlyStopsTheFailure = made.OnlyStops };
    }
}
