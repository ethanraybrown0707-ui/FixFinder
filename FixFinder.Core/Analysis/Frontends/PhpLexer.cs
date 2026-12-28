using System.Globalization;
using System.Text;

namespace FixFinder.Core.Analysis.Frontends;

internal enum PhpTokenKind { Html, Variable, Name, Number, Text, Template, Shell, Cast, Sign, End }

/// <summary>
/// One piece of PHP source: a variable without its <c>$</c>, a name with every backslash of its path, a number or a text with
/// its value, or a sign. A keyword is a name too, as PHP lets a method or a constant be called by one.
/// </summary>
internal sealed record PhpToken(PhpTokenKind Kind, string Text, int Line, int Column, int EndLine, int EndColumn, object? Value = null)
{
    /// <summary>What a text in double quotes is put together from.</summary>
    public IReadOnlyList<PhpPiece> Pieces { get; init; } = [];
}

/// <summary>A part of a text in double quotes: words as they are, or the tokens of what is worked out there.</summary>
internal sealed record PhpPiece(string Words, IReadOnlyList<PhpToken>? Code);

/// <summary>
/// Turns PHP source into tokens. Everything outside <c>&lt;?php ... ?&gt;</c> is text the program prints; the end of such a part
/// ends the statement before it, and one newline straight after it is not printed.
/// </summary>
internal sealed class PhpLexer(string source)
{
    private static readonly string[] Signs =
    [
        "<<<", "...", "===", "!==", "<=>", "**=", "<<=", ">>=", "??=", "?->",
        "=>", "->", "::", "==", "!=", "<>", "<=", ">=", "&&", "||", "??", "++", "--", "+=", "-=", "*=", "/=", ".=", "%=", "&=", "|=", "^=", "<<", ">>", "**", "|>", "#[",
        "{", "}", "(", ")", "[", "]", ";", ",", "\\", "<", ">", "+", "-", "*", "/", "%", ".", "&", "|", "^", "!", "~", "?", ":", "=", "@", "$",
    ];

    private static readonly Dictionary<string, string> Casts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["int"] = "int", ["integer"] = "int", ["bool"] = "bool", ["boolean"] = "bool", ["float"] = "float", ["double"] = "float",
        ["string"] = "string", ["binary"] = "string", ["array"] = "array", ["object"] = "object", ["void"] = "void",
    };

    private int _at;
    private int _line = 1;
    private int _lineStart;

    public string? Problem { get; private set; }

    public List<PhpToken> Tokens()
    {
        var tokens = new List<PhpToken>();
        if (source.StartsWith("#!", StringComparison.Ordinal)) SkipTo(IndexOrEnd('\n', 0) + 1);

        while (Problem is null && _at < source.Length)
        {
            Outside(tokens);
            Inside(tokens, stopsAtBrace: false);
        }

        tokens.Add(Made(PhpTokenKind.End, "", Here()));
        return tokens;
    }

    // ---- Where the reader is ----

    private readonly record struct Place(int At, int Line, int Column);

    private Place Here() => new(_at, _line, _at - _lineStart);

    private char Now => _at < source.Length ? source[_at] : '\0';

    private char Ahead(int by) => _at + by < source.Length ? source[_at + by] : '\0';

    private bool Meets(string text) => string.CompareOrdinal(source, _at, text, 0, text.Length) == 0;

    private void SkipTo(int place)
    {
        for (place = Math.Min(place, source.Length); _at < place; _at++)
        {
            if (source[_at] != '\n') continue;
            _line++;
            _lineStart = _at + 1;
        }
    }

    private int IndexOrEnd(char sought, int from) => source.IndexOf(sought, Math.Min(from, source.Length)) is >= 0 and var found ? found : source.Length;

    private int IndexOrEnd(string sought, int from) => source.IndexOf(sought, Math.Min(from, source.Length), StringComparison.Ordinal) is >= 0 and var found ? found : source.Length;

    private PhpToken Made(PhpTokenKind kind, string text, Place from, object? value = null) =>
        new(kind, text, from.Line, from.Column, _line, _at - _lineStart, value);

    private void Refuse(string why, Place at) => Problem ??= $"line {at.Line}: {why}";

    // ---- Outside and inside of <?php ----

    private void Outside(List<PhpToken> tokens)
    {
        var from = Here();
        var opening = _at;
        while (true)
        {
            opening = IndexOrEnd("<?", opening);
            if (opening >= source.Length || OpensCode(opening)) break;
            opening += 2;
        }

        SkipTo(opening);
        if (_at > from.At) tokens.Add(Made(PhpTokenKind.Html, source[from.At.._at], from));
        if (_at >= source.Length) return;

        var opens = Here();
        if (Meets("<?="))
        {
            SkipTo(_at + 3);
            tokens.Add(Made(PhpTokenKind.Name, "echo", opens));
        }
        else SkipTo(_at + 5);
    }

    private bool OpensCode(int at) =>
        string.CompareOrdinal(source, at, "<?=", 0, 3) == 0 ||
        string.Compare(source, at, "<?php", 0, 5, StringComparison.OrdinalIgnoreCase) == 0 && (at + 5 >= source.Length || char.IsWhiteSpace(source[at + 5]));

    /// <summary>Reads code up to its end - or, inside a text in double quotes, up to the brace that closes <c>{$...}</c>.</summary>
    private void Inside(List<PhpToken> tokens, bool stopsAtBrace)
    {
        var open = 0;
        while (Problem is null)
        {
            SkipBlanks();
            if (_at >= source.Length) return;
            var from = Here();

            if (Meets("?>"))
            {
                SkipTo(_at + 2);
                tokens.Add(Made(PhpTokenKind.Sign, ";", from));
                if (Now == '\r' && Ahead(1) == '\n') SkipTo(_at + 2);
                else if (Now == '\n') SkipTo(_at + 1);
                return;
            }

            if (stopsAtBrace && Now == '}' && open == 0) return;
            if (Now == '{') open++;
            if (Now == '}') open--;

            var token = Next(from);
            tokens.Add(token);
            if (token.Kind == PhpTokenKind.Name && token.Text.Equals("__halt_compiler", StringComparison.OrdinalIgnoreCase))
            {
                tokens.Add(Made(PhpTokenKind.Sign, ";", from));
                SkipTo(source.Length);
                return;
            }
        }
    }

    private void SkipBlanks()
    {
        while (_at < source.Length)
        {
            if (char.IsWhiteSpace(Now)) SkipTo(_at + 1);
            else if (Meets("/*")) SkipTo(IndexOrEnd("*/", _at + 2) + 2);
            else if (Meets("//") || Now == '#' && Ahead(1) != '[') SkipTo(Math.Min(IndexOrEnd('\n', _at), IndexOrEnd("?>", _at)));
            else return;
        }
    }

    // ---- One token ----

    private PhpToken Next(Place from)
    {
        if (Now == '$' && StartsAName(Ahead(1)))
        {
            SkipTo(EndOfName(_at + 1));
            return Made(PhpTokenKind.Variable, source[(from.At + 1).._at], from);
        }

        if (Now is 'b' or 'B' && (Ahead(1) is '\'' or '"' || string.CompareOrdinal(source, _at + 1, "<<<", 0, 3) == 0)) SkipTo(_at + 1);
        if (StartsAName(Now) || Now == '\\' && StartsAName(Ahead(1))) return Path(from);
        if (char.IsAsciiDigit(Now) || Now == '.' && char.IsAsciiDigit(Ahead(1))) return Number(from);
        if (Now == '\'') return Single(from);
        if (Now is '"' or '`') return Double(from, Now);
        if (Meets("<<<") && Heredoc(from) is { } block) return block;
        if (Now == '(' && CastHere() is var (type, end))
        {
            SkipTo(end);
            return Made(PhpTokenKind.Cast, type, from);
        }

        foreach (var sign in Signs)
        {
            if (sign == "<<<" || !Meets(sign)) continue;
            SkipTo(_at + sign.Length);
            return Made(PhpTokenKind.Sign, sign, from);
        }

        Refuse($"Axiom cannot read {Now}", from);
        SkipTo(_at + 1);
        return Made(PhpTokenKind.Sign, ";", from);
    }

    private static bool StartsAName(char letter) => char.IsAsciiLetter(letter) || letter == '_' || letter >= 0x80;

    private static bool ContinuesAName(char letter) => StartsAName(letter) || char.IsAsciiDigit(letter);

    private int EndOfName(int at)
    {
        while (at < source.Length && ContinuesAName(source[at])) at++;
        return at;
    }

    private PhpToken Path(Place from)
    {
        var end = _at;
        if (source[end] == '\\') end++;
        end = EndOfName(end);
        while (end + 1 < source.Length && source[end] == '\\' && StartsAName(source[end + 1])) end = EndOfName(end + 1);
        SkipTo(end);
        return Made(PhpTokenKind.Name, source[from.At.._at], from);
    }

    private (string Type, int End)? CastHere()
    {
        var at = _at + 1;
        while (at < source.Length && source[at] is ' ' or '\t') at++;
        var starts = at;
        while (at < source.Length && char.IsAsciiLetter(source[at])) at++;
        if (!Casts.TryGetValue(source[starts..at], out var type)) return null;
        while (at < source.Length && source[at] is ' ' or '\t') at++;
        return at < source.Length && source[at] == ')' ? (type, at + 1) : null;
    }

    /// <summary>A whole number too large for PHP's int is a float, as PHP reads it.</summary>
    private PhpToken Number(Place from)
    {
        var (digits, numberBase) = (Now, char.ToLowerInvariant(Ahead(1))) switch
        {
            ('0', 'x') => ("0123456789abcdefABCDEF_", 16),
            ('0', 'b') => ("01_", 2),
            ('0', 'o') => ("01234567_", 8),
            _ => ("0123456789_", 10),
        };

        var at = numberBase == 10 ? _at : _at + 2;
        while (at < source.Length && digits.Contains(source[at])) at++;

        var isReal = false;
        if (numberBase == 10)
        {
            if (at < source.Length && source[at] == '.' && !(at + 1 < source.Length && source[at + 1] is '.' or '='))
            {
                isReal = true;
                for (at++; at < source.Length && (char.IsAsciiDigit(source[at]) || source[at] == '_' && char.IsAsciiDigit(source[at - 1])); at++) { }
            }

            if (at < source.Length && source[at] is 'e' or 'E')
            {
                var power = at + 1;
                if (power < source.Length && source[power] is '+' or '-') power++;
                if (power < source.Length && char.IsAsciiDigit(source[power]))
                {
                    isReal = true;
                    for (at = power; at < source.Length && (char.IsAsciiDigit(source[at]) || source[at] == '_'); at++) { }
                }
            }
        }

        SkipTo(at);
        var written = source[from.At.._at].Replace("_", "");
        if (isReal) return Made(PhpTokenKind.Number, written, from, double.Parse(written, NumberStyles.Float, CultureInfo.InvariantCulture));

        var figures = numberBase != 10 ? written[2..] : written.Length > 1 && written[0] == '0' ? written[1..] : written;
        if (numberBase == 10 && written.Length > 1 && written[0] == '0') numberBase = 8;

        System.Numerics.BigInteger value = 0;
        foreach (var figure in figures)
        {
            var worth = char.IsAsciiDigit(figure) ? figure - '0' : char.ToLowerInvariant(figure) - 'a' + 10;
            if (worth >= numberBase) Refuse($"{written} is not a number PHP reads", from);
            value = value * numberBase + worth;
        }

        return Made(PhpTokenKind.Number, written, from, value <= long.MaxValue ? (object)(long)value : (double)value);
    }

    // ---- Texts ----

    private PhpToken Single(Place from)
    {
        var words = new StringBuilder();
        var at = _at + 1;
        while (at < source.Length && source[at] != '\'')
        {
            if (source[at] == '\\' && at + 1 < source.Length && source[at + 1] is '\\' or '\'') at++;
            words.Append(source[at++]);
        }

        if (at >= source.Length) Refuse("a text is opened with ' and never closed", from);
        SkipTo(at + 1);
        return Made(PhpTokenKind.Text, "", from, words.ToString());
    }

    private PhpToken Double(Place from, char quote)
    {
        SkipTo(_at + 1);
        var pieces = Pieces(source.Length, quote, indent: 0);
        if (Now != quote) Refuse($"a text is opened with {quote} and never closed", from);
        SkipTo(_at + 1);
        return Put(pieces, from, quote == '`' ? PhpTokenKind.Shell : PhpTokenKind.Template);
    }

    private PhpToken Put(IReadOnlyList<PhpPiece> pieces, Place from, PhpTokenKind kind) =>
        kind == PhpTokenKind.Template && pieces.All(piece => piece.Code is null)
            ? Made(PhpTokenKind.Text, "", from, string.Concat(pieces.Select(piece => piece.Words)))
            : Made(kind, "", from) with { Pieces = pieces };

    /// <summary><c>&lt;&lt;&lt;END ... END</c>: as many blanks as stand before the closing word are taken from the start of every line.</summary>
    private PhpToken? Heredoc(Place from)
    {
        var at = _at + 3;
        while (at < source.Length && source[at] is ' ' or '\t') at++;
        var quote = at < source.Length && source[at] is '\'' or '"' ? source[at] : '\0';
        if (quote != '\0') at++;
        if (at >= source.Length || !StartsAName(source[at])) return null;

        var wordEnd = EndOfName(at);
        var word = source[at..wordEnd];
        if (quote != '\0' && (wordEnd >= source.Length || source[wordEnd] != quote)) return null;
        var bodyStarts = IndexOrEnd('\n', wordEnd) + 1;

        for (var line = bodyStarts; line < source.Length; line = IndexOrEnd('\n', line) + 1)
        {
            var first = line;
            while (first < source.Length && source[first] is ' ' or '\t') first++;
            if (string.CompareOrdinal(source, first, word, 0, word.Length) != 0 || first + word.Length < source.Length && ContinuesAName(source[first + word.Length])) continue;

            var bodyEnds = Math.Max(bodyStarts, line - 1);
            if (bodyEnds > bodyStarts && source[bodyEnds - 1] == '\r') bodyEnds--;
            SkipTo(bodyStarts);
            var pieces = quote == '\'' ? [new PhpPiece(WithoutIndent(source[bodyStarts..bodyEnds], first - line), null)] : Pieces(bodyEnds, '\0', first - line);
            SkipTo(first + word.Length);
            return Put(pieces, from, PhpTokenKind.Template);
        }

        Refuse($"a text is opened with <<<{word} and never closed", from);
        SkipTo(source.Length);
        return Made(PhpTokenKind.Text, "", from, "");
    }

    private static string WithoutIndent(string body, int indent) =>
        indent == 0 ? body : string.Join('\n', body.Split('\n').Select(line => line[Math.Min(indent, line.Length - line.TrimStart(' ', '\t').Length)..]));

    /// <summary>The words and the worked out parts of a text in double quotes, up to its closing quote or the end of its block.</summary>
    private List<PhpPiece> Pieces(int end, char quote, int indent)
    {
        var pieces = new List<PhpPiece>();
        var words = new StringBuilder();
        var startsLine = indent > 0;

        while (_at < end && Problem is null && !(quote != '\0' && Now == quote))
        {
            if (startsLine)
            {
                for (var skipped = 0; skipped < indent && _at < end && Now is ' ' or '\t'; skipped++) SkipTo(_at + 1);
                startsLine = false;
                continue;
            }

            if (Now == '\\')
            {
                Escaped(words, quote);
                continue;
            }

            if (Worked() is { } code)
            {
                if (words.Length > 0) pieces.Add(new PhpPiece(words.ToString(), null));
                words.Clear();
                pieces.Add(new PhpPiece("", code));
                continue;
            }

            startsLine = indent > 0 && Now == '\n';
            words.Append(Now);
            SkipTo(_at + 1);
        }

        if (words.Length > 0 || pieces.Count == 0) pieces.Add(new PhpPiece(words.ToString(), null));
        return pieces;
    }

    private void Escaped(StringBuilder words, char quote)
    {
        var next = Ahead(1);
        if ("ntrvef\\$".IndexOf(next) is >= 0 and var known && next != '\0')
        {
            words.Append("\n\t\r\v\u001b\f\\$"[known]);
            SkipTo(_at + 2);
        }
        else if (next == quote && quote != '\0')
        {
            words.Append(quote);
            SkipTo(_at + 2);
        }
        else if (next is >= '0' and <= '7') Coded(words, _at + 1, 3, 8);
        else if (next == 'x' && char.IsAsciiHexDigit(Ahead(2))) Coded(words, _at + 2, 2, 16);
        else if (next == 'u' && Ahead(2) == '{')
        {
            var closes = IndexOrEnd('}', _at);
            if (int.TryParse(source.AsSpan(_at + 3, Math.Max(0, closes - _at - 3)), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var point) && Rune.IsValid(point)) words.Append(new Rune(point).ToString());
            else Refuse("\\u{...} does not hold a letter's number", Here());
            SkipTo(closes + 1);
        }
        else
        {
            words.Append('\\');
            SkipTo(_at + 1);
            if (next is '\0' or '\n' or '\r') return;
            words.Append(next);
            SkipTo(_at + 1);
        }
    }

    private void Coded(StringBuilder words, int from, int most, int numberBase)
    {
        var (at, code) = (from, 0);
        for (; at < source.Length && at < from + most && (numberBase == 16 ? char.IsAsciiHexDigit(source[at]) : source[at] is >= '0' and <= '7'); at++)
            code = code * numberBase + Convert.ToInt32(source[at].ToString(), 16);
        words.Append((char)(code & 0xFF));
        SkipTo(at);
    }

    /// <summary>What is worked out here inside a text - <c>$name</c>, <c>$name[key]</c>, <c>$name-&gt;part</c>, <c>{$...}</c>, <c>${...}</c> - or null where the words go on.</summary>
    private List<PhpToken>? Worked()
    {
        var from = Here();
        var tokens = new List<PhpToken>();

        if (Now == '{' && Ahead(1) == '$')
        {
            SkipTo(_at + 1);
            Inside(tokens, stopsAtBrace: true);
            Close(from);
            return tokens;
        }

        if (Now == '$' && Ahead(1) == '{')
        {
            var nameEnds = EndOfName(_at + 2);
            var isAName = nameEnds > _at + 2 && nameEnds < source.Length && source[nameEnds] is '}' or '[';
            SkipTo(_at + 2);
            if (isAName)
            {
                var name = Here();
                SkipTo(nameEnds);
                tokens.Add(Made(PhpTokenKind.Variable, source[name.At.._at], name));
                Inside(tokens, stopsAtBrace: true);
            }
            else
            {
                tokens.Add(Made(PhpTokenKind.Sign, "$", from));
                tokens.Add(Made(PhpTokenKind.Sign, "{", from));
                Inside(tokens, stopsAtBrace: true);
                tokens.Add(Made(PhpTokenKind.Sign, "}", Here()));
            }

            Close(from);
            return tokens;
        }

        if (Now != '$' || !StartsAName(Ahead(1))) return null;
        tokens.Add(Next(from));

        if (Now == '[') KeyInWords(tokens);
        else if ((Meets("->") && StartsAName(Ahead(2))) || (Meets("?->") && StartsAName(Ahead(3))))
        {
            var arrow = Here();
            SkipTo(_at + (Now == '?' ? 3 : 2));
            tokens.Add(Made(PhpTokenKind.Sign, source[arrow.At.._at], arrow));
            var name = Here();
            SkipTo(EndOfName(_at));
            tokens.Add(Made(PhpTokenKind.Name, source[name.At.._at], name));
        }

        return tokens;
    }

    private void Close(Place opened)
    {
        if (Now != '}') Refuse("a { in a text is never closed", opened);
        SkipTo(_at + 1);
    }

    /// <summary>The key in <c>"$row[name]"</c>, where a word needs no quotes, and a whole number written plainly is a number.</summary>
    private void KeyInWords(List<PhpToken> tokens)
    {
        var opens = Here();
        SkipTo(_at + 1);
        tokens.Add(Made(PhpTokenKind.Sign, "[", opens));

        var key = Here();
        if (Now == '$') tokens.Add(Next(key));
        else
        {
            SkipTo(IndexOrEnd(']', _at));
            var written = source[key.At.._at];
            var isPlain = long.TryParse(written, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) && number.ToString(CultureInfo.InvariantCulture) == written;
            tokens.Add(isPlain ? Made(PhpTokenKind.Number, written, key, number) : Made(PhpTokenKind.Text, "", key, written));
        }

        if (Now != ']') Refuse("a [ in a text is never closed", opens);
        var closes = Here();
        SkipTo(_at + 1);
        tokens.Add(Made(PhpTokenKind.Sign, "]", closes));
    }
}
