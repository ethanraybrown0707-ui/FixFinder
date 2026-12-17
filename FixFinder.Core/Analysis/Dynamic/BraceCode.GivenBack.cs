using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Analysis.Dynamic;

/// <summary>
/// One place a function gives something back: a return, or a last line whose value the language gives back without one.
/// </summary>
/// <param name="Line">The line the return, or the last line's value, starts on, 1-based.</param>
/// <param name="Column">Where on that line it starts.</param>
/// <param name="Value">What it gives back, where it starts and ends in the file - or null for a return alone.</param>
/// <param name="Missing">The word it gives back when that is all it gives: null, undefined, nil - what a return alone gives, for one; or null for a value.</param>
internal sealed record GivenBack(int Line, int Column, ValueWritten? Value, string? Missing);

/// <summary>A value as written: the line and column it starts at and the line and column just after it ends.</summary>
internal sealed record ValueWritten(int FirstLine, int FirstColumn, int LastLine, int AfterColumn);

/// <summary>What has to be known of a language to read every place a function gives something back.</summary>
/// <param name="MissingWords">The words for nothing a function can give back: null, undefined, None - as a whole value, Optional.empty() too.</param>
/// <param name="ReturnAloneGives">What a return with nothing after it gives back, or null where it gives nothing a caller can use.</param>
/// <param name="EndsTheValue">A word that ends a returned value on its line, as in Ruby's return member if found - or null.</param>
/// <param name="LastLineGivesBack">Whether a function gives back its last line's value without a return.</param>
/// <param name="ValueAlone">What a last line has to be to be read as one value, in a language that gives it back.</param>
/// <param name="NotOneValue">What a value that cannot be read as one starts with or holds: a block that ends on a later line, a list - or null.</param>
internal sealed record GivingBack(IReadOnlyList<string> MissingWords, string? ReturnAloneGives = null, Regex? EndsTheValue = null, bool LastLineGivesBack = false,
    Regex? ValueAlone = null, Regex? NotOneValue = null);

internal sealed partial class BraceCode
{
    /// <summary>
    /// A line whose code ends where a value goes on: after an operator, a comma, a dot or a word that joins two values - not a
    /// name of Ruby's that ends in ? or !, as empty? does.
    /// </summary>
    [GeneratedRegex(@"(?:[-+*/%&|^<>=:,.~\\]|(?<!\w)[?!]|\b(?:and|or|not|in|is|as|instanceof|typeof|new|await))$")]
    private static partial Regex GoesOnAfter();

    /// <summary>A line whose code starts in the middle of a value: with an operator, a dot or a word that joins two values.</summary>
    [GeneratedRegex(@"^(?:[.?:*/%&|^<>=,+-]|(?:and|or|instanceof)\b)")]
    private static partial Regex GoesOnFromAbove();

    [GeneratedRegex(@"\byield\s*$")]
    private static partial Regex Yielded();

    /// <summary>
    /// Every place the function gives something back, in the order they are written - or null when one of them cannot be read:
    /// a return that may belong to a function inside this one, one that gives back more than one value, a value whose end
    /// cannot be told, or a last line that gives back something other than one value. What is said of "the first of its calls
    /// to give something back" needs every one of them.
    /// </summary>
    public IReadOnlyList<GivenBack>? EveryPlaceGivenBack(BraceFunction function, GivingBack language)
    {
        var places = new List<GivenBack>();

        foreach (var line in OwnLines(function))
        {
            foreach (Match word in ReturnWord().Matches(masked[line - 1]))
            {
                var before = masked[line - 1][..word.Index];
                if (before.EndsWith('.') || before.EndsWith("->", StringComparison.Ordinal)) continue;
                if (Yielded().IsMatch(before)) return null;

                var from = ReturnsFrom(function, line, word.Index).From;
                if (from == ReturnFrom.AFunctionInside) continue;
                var (readable, value) = ValueAfter(line, word.Index + word.Length, function.End, language.EndsTheValue);
                if (from == ReturnFrom.Untold || !readable) return null;

                if (value is null ? language.ReturnAloneGives is null : language.NotOneValue?.IsMatch(Written(value)) == true) return null;
                places.Add(new GivenBack(line, word.Index, value, value is null ? language.ReturnAloneGives : MissingWord(value, language)));
            }
        }

        if (!language.LastLineGivesBack) return places;

        // A function that gives back its last line gives back a return's value when that is what its last line is.
        var last = Enumerable.Range(function.Header + 1, Math.Max(0, function.End - function.Header - 1)).LastOrDefault(line => masked[line - 1].Trim().Length > 0);
        if (last == 0 || masked[function.End - 1].Trim() != (dialect.BlocksEndWithAWord ? "end" : "}")) return null;

        var text = masked[last - 1];
        var start = text.Length - text.TrimStart().Length;
        if (places.Any(place => place.Line == last && place.Column == start && EndsItsLine(place))) return places;

        // A ; on a line of its own ends a statement above, which is what the function gives back.
        var written = new ValueWritten(last, start, last, text.TrimEnd().TrimEnd(';').TrimEnd().Length);
        if (written.AfterColumn <= start) return null;

        var missing = MissingWord(written, language);
        if (missing is null && (language.ValueAlone?.IsMatch(Written(written)) != true || !IsBalanced(Written(written)))) return null;

        if (OwnLines(function).LastOrDefault(line => line < last && masked[line - 1].Trim().Length > 0) is > 0 and var above && GoesOnAfter().IsMatch(masked[above - 1].TrimEnd())) return null;
        return [.. places, new GivenBack(last, start, written, missing)];
    }

    /// <summary>Every function of the file the language's reader finds, in the order they are written.</summary>
    public IReadOnlyList<BraceFunction> Functions => _all;

    /// <summary>The value's text with its strings and comments blanked, its lines joined by a space.</summary>
    public string Written(ValueWritten value) => value.FirstLine == value.LastLine
        ? masked[value.FirstLine - 1][value.FirstColumn..value.AfterColumn]
        : string.Join(" ", Enumerable.Range(value.FirstLine, value.LastLine - value.FirstLine + 1).Select(line =>
            line == value.FirstLine ? masked[line - 1][value.FirstColumn..] : line == value.LastLine ? masked[line - 1][..value.AfterColumn] : masked[line - 1]));

    /// <summary>The missing word a value is, when it is nothing else, or null.</summary>
    private string? MissingWord(ValueWritten value, GivingBack language)
    {
        var written = Written(value).Trim();
        while (written.StartsWith('(') && Brackets.ClosingParenthesis(written, 0) == written.Length - 1) written = written[1..^1].Trim();

        return language.MissingWords.FirstOrDefault(word => string.Equals(written, word, StringComparison.Ordinal));
    }

    /// <summary>Whether nothing but a semicolon follows a return on its line: one a condition after it decides may not run.</summary>
    private bool EndsItsLine(GivenBack place)
    {
        var (line, after) = place.Value is { } value ? (value.LastLine, value.AfterColumn) : (place.Line, place.Column + "return".Length);
        return masked[line - 1][after..].Trim() is "" or ";";
    }

    private static bool IsBalanced(string text) =>
        text.Count(c => c == '(') == text.Count(c => c == ')') && text.Count(c => c == '[') == text.Count(c => c == ']') && text.Count(c => c == '{') == text.Count(c => c == '}');

    /// <summary>
    /// The one value written after a return, from just after the word to where it ends: at a ;, at a bracket it did not open, at
    /// a word that ends it, or - where statements need no ; - at the end of a line no value goes on from, as a statement below a
    /// return in its block would never run. Not readable when it is more than one value, or does not end before the function does.
    /// </summary>
    private (bool Readable, ValueWritten? Value) ValueAfter(int line, int column, int lastLine, Regex? endsTheValue)
    {
        (int Line, int Column)? start = null;
        var (depth, after) = (0, (Line: line, Column: column));
        var goesOnFrom = after;

        for (var at = line; at <= lastLine; at++)
        {
            // Text between backticks that ended on a line below: what is between here and there is in it.
            if (at < goesOnFrom.Line) continue;

            var text = masked[at - 1];
            var from = at == goesOnFrom.Line ? goesOnFrom.Column : 0;
            var wordEnd = depth == 0 ? FirstEndingWord(endsTheValue, text, from) : null;

            for (var index = from; index < text.Length; index++)
            {
                var letter = text[index];
                if (char.IsWhiteSpace(letter))
                {
                    var written = index < lines[at - 1].Length ? lines[at - 1][index] : ' ';
                    if (char.IsWhiteSpace(written)) continue;
                    if (StartsAComment(lines[at - 1], index)) break;
                    if (TextEnd(lines[at - 1], index) is not { } textEnd) return (false, null);

                    start ??= (at, index);
                    after = (at, textEnd);
                    index = textEnd - 1;
                    continue;
                }

                if (depth == 0 && (letter is ';' or ')' or ']' or '}' || index == wordEnd)) return (true, Value());
                if (depth == 0 && letter == ',') return (false, null);

                start ??= (at, index);

                if (letter == '`')
                {
                    if (AfterBackticks(at, index, lastLine) is not { } textEnd) return (false, null);
                    goesOnFrom = after = textEnd;
                    if (textEnd.Line > at) break;
                    index = textEnd.Column - 1;
                    continue;
                }

                // Text whose quotes the blanked line keeps: what is between them is blank, so the next quote of its kind ends it.
                if (letter is '"' or '\'')
                {
                    if (text.IndexOf(letter, index + 1) is not (> 0 and var closing)) return (false, null);
                    index = closing;
                }

                after = (at, index + 1);
                if (letter is '(' or '[' or '{') depth++;
                else if (letter is ')' or ']' or '}' && --depth == 0) wordEnd = FirstEndingWord(endsTheValue, text, index + 1);
            }

            // A return on a line of its own gives back nothing where a line's end ends it; where only a ; does, its value is below.
            if (dialect.StatementsEndInSemicolons || depth > 0 || goesOnFrom.Line > at) continue;
            if (start is null) return (true, null);

            var below = Enumerable.Range(at + 1, Math.Max(0, lastLine - at)).Select(next => masked[next - 1].Trim()).FirstOrDefault(next => next.Length > 0) ?? "";
            if (!GoesOnAfter().IsMatch(text.TrimEnd()) && !GoesOnFromAbove().IsMatch(below)) return (true, Value());
        }

        return (false, null);

        ValueWritten? Value() => start is var (firstLine, firstColumn) ? new ValueWritten(firstLine, firstColumn, after.Line, after.Column) : null;
    }

    /// <summary>
    /// Just after the backtick that ends the text one opens at a column: a template string of JavaScript's, past the code in
    /// each ${...} and any text between backticks in that, or a raw string of Go's - or null when none ends it.
    /// </summary>
    private (int Line, int Column)? AfterBackticks(int line, int column, int lastLine)
    {
        const int InText = -1;
        // One entry for each text open: InText, or how many braces deep the code of its ${...} is.
        var open = new Stack<int>([InText]);

        for (var at = line; at <= lastLine; at++)
        {
            var text = masked[at - 1];

            for (var index = at == line ? column + 1 : 0; index < text.Length; index++)
            {
                var (letter, depth) = (text[index], open.Peek());

                if (depth == InText)
                {
                    if (letter == '`') open.Pop();
                    else if (letter == '$' && index + 1 < text.Length && text[index + 1] == '{')
                    {
                        open.Push(0);
                        index++;
                    }

                    if (open.Count == 0) return (at, index + 1);
                }
                else if (letter == '`') open.Push(InText);
                else if (letter is '{' or '}')
                {
                    open.Pop();
                    if (letter == '{' || depth > 0) open.Push(letter == '{' ? depth + 1 : depth - 1);
                }
            }
        }

        return null;
    }

    /// <summary>Whether a comment that runs to the line's end starts at a column the blanked line has nothing at.</summary>
    private static bool StartsAComment(string line, int at) =>
        line[at] == '#' || string.CompareOrdinal(line, at, "//", 0, 2) == 0 || string.CompareOrdinal(line, at, "--", 0, 2) == 0;

    /// <summary>Where the text in quotes that starts at a column ends, past its closing quote - or null when it is not one, or goes on to another line.</summary>
    private static int? TextEnd(string line, int at)
    {
        if (line[at] is not ('"' or '\'' or '`')) return null;

        for (var index = at + 1; index < line.Length; index++)
        {
            if (line[index] == '\\') index++;
            else if (line[index] == line[at]) return index + 1;
        }

        return null;
    }

    /// <summary>Where the first word that ends a value starts on the line, outside brackets, from a column on - or null.</summary>
    private static int? FirstEndingWord(Regex? endsTheValue, string text, int from)
    {
        if (endsTheValue is null) return null;

        foreach (Match word in endsTheValue.Matches(text, Math.Min(from, text.Length)))
        {
            var between = text[from..word.Index];
            if (IsBalanced(between)) return word.Index;
        }

        return null;
    }
}
