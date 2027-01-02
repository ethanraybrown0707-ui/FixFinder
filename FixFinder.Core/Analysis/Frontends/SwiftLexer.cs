using System.Globalization;
using System.Text;

namespace FixFinder.Core.Analysis.Frontends;

internal enum SwiftTokenKind { Name, Whole, Real, Text, Pattern, Sign, Directive, End }

/// <summary>
/// One piece of Swift source. <paramref name="Text"/> is the sign, the name or the number as written; <paramref name="Value"/> is
/// what a literal stands for.
/// </summary>
/// <param name="OnNewLine">Whether it is the first on its line.</param>
/// <param name="LeftBound">Whether it stands against something on its left, by which Swift tells count! from !found, and a - b from a -b.</param>
/// <param name="RightBound">Whether it stands against something on its right.</param>
internal sealed record SwiftToken(SwiftTokenKind Kind, string Text, int Line, int Column, int EndLine, int EndColumn, bool OnNewLine, bool LeftBound, bool RightBound, object? Value = null)
{
    /// <summary>Whether it is a name written between backquotes, which is never a keyword: `default`.</summary>
    public bool IsQuoted { get; init; }

    /// <summary>For a text, the pieces it is made of: what is written, and the tokens of what is put into it.</summary>
    public IReadOnlyList<(string Text, IReadOnlyList<SwiftToken>? Put)> Pieces { get; init; } = [];

    /// <summary>Whether it is a sign between two values: with space on both sides of it, or on neither.</summary>
    public bool IsBetween => LeftBound == RightBound;
}

/// <summary>
/// Turns Swift source into tokens: signs of any length, which Swift lets a program make up, nested comments, texts of one line or
/// several with what is put into them by \( ), texts written raw between #s, and patterns between #/ and /#.
/// </summary>
internal sealed class SwiftLexer
{
    /// <summary>How deep texts may stand inside one another: past it the file is refused rather than the stack overflowed.</summary>
    private const int DeepestTexts = 40;

    private readonly string _source;
    private readonly int _end;
    private readonly int _textsOpen;
    private int _at;
    private int _line;
    private int _lineStart;
    private int _lastLine;

    public SwiftLexer(string source) : this(source, 0, source.Length, 1, 0, 0) => _lastLine = 0;

    private SwiftLexer(string source, int from, int to, int line, int lineStart, int textsOpen)
    {
        (_source, _at, _end, _line, _lineStart, _textsOpen) = (source, from, to, line, lineStart, textsOpen);
        _lastLine = line;
    }

    /// <summary>Why the source could not be turned into tokens, or null when all of it was.</summary>
    public string? Problem { get; private set; }

    public List<SwiftToken> Tokens()
    {
        if (_at == 0 && _source.StartsWith("#!", StringComparison.Ordinal)) SkipLine();

        var tokens = new List<SwiftToken>();
        while (true)
        {
            var token = Next();
            tokens.Add(token);
            if (token.Kind == SwiftTokenKind.End || Problem is not null) return tokens;
        }
    }

    private int Column => _at - _lineStart;

    private char At(int ahead = 0) => _at + ahead < _end ? _source[_at + ahead] : '\0';

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_' || char.IsSurrogate(c) || c > 127 && !IsSignPart(c) && !char.IsWhiteSpace(c);

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_' || c > 127 && IsNameStart(c);

    private static bool IsSignPart(char c) =>
        c is '/' or '=' or '-' or '+' or '!' or '*' or '%' or '<' or '>' or '&' or '|' or '^' or '~' or '?' ||
        c > 127 && char.GetUnicodeCategory(c) is UnicodeCategory.MathSymbol or UnicodeCategory.OtherSymbol or UnicodeCategory.DashPunctuation or UnicodeCategory.OtherPunctuation;

    private SwiftToken Next()
    {
        SkipSpaceAndComments();

        var (start, line, column) = (_at, _line, Column);
        if (_at >= _end) return Made(SwiftTokenKind.End, "", start, line, column);

        var c = At();
        if (char.IsAsciiDigit(c)) return Number(start, line, column);
        if (c == '"') return Text(0, start, line, column);
        if (c == '#') return AfterAHash(start, line, column);
        if (c == '`') return QuotedName(start, line, column);
        if (c == '$' && (IsNamePart(At(1)) || char.IsAsciiDigit(At(1))) || IsNameStart(c))
        {
            _at++;
            while (IsNamePart(At())) _at++;
            return Made(SwiftTokenKind.Name, _source[start.._at], start, line, column);
        }

        if (c == '<' && At(1) == '#' && _source.IndexOf("#>", _at, _end - _at, StringComparison.Ordinal) is > 0 and var ends)
        {
            _at = ends + 2;
            return Made(SwiftTokenKind.Name, _source[start.._at], start, line, column);
        }

        // NIOSSL::Certificate, which names the module first.
        if (c == ':' && At(1) == ':' && _at > 0 && IsNamePart(_source[_at - 1]) && IsNameStart(At(2)))
        {
            _at += 2;
            return Made(SwiftTokenKind.Sign, "::", start, line, column);
        }

        if (c is '(' or ')' or '[' or ']' or '{' or '}' or ',' or ';' or ':' or '@' or '\\')
        {
            _at++;
            return Made(SwiftTokenKind.Sign, c.ToString(), start, line, column);
        }

        if (c == '.' || IsSignPart(c)) return Sign(start, line, column);

        Fail(line, $"Axiom does not know the character '{c}'");
        return Made(SwiftTokenKind.End, "", start, line, column);
    }

    private SwiftToken Made(SwiftTokenKind kind, string text, int start, int line, int column, object? value = null)
    {
        var onNewLine = line != _lastLine;
        _lastLine = _line;
        return new SwiftToken(kind, text, line, column, _line, Column, onNewLine, IsLeftBound(start), IsRightBound(_at, IsLeftBound(start)), value);
    }

    private bool IsLeftBound(int start) => start > 0 && _source[start - 1] is not (' ' or '\n' or '\r' or '\t' or '(' or '[' or '{' or ',' or ';' or ':' or '\0') &&
        !(start > 1 && _source[start - 1] == '/' && _source[start - 2] == '*');

    private bool IsRightBound(int end, bool isLeftBound) => end < _end && _source[end] switch
    {
        ' ' or '\n' or '\r' or '\t' or ')' or ']' or '}' or ',' or ';' or ':' or '\0' => false,
        '.' => !isLeftBound,
        '/' => end + 1 >= _end || _source[end + 1] is not ('/' or '*'),
        _ => true,
    };

    private void Fail(int line, string what) => Problem ??= $"line {line}: {what}";

    private void NewLine()
    {
        _line++;
        _lineStart = _at;
    }

    private void SkipLine()
    {
        while (_at < _end && _source[_at] != '\n') _at++;
    }

    private void SkipSpaceAndComments()
    {
        while (_at < _end)
        {
            var c = _source[_at];
            if (c == '\n')
            {
                _at++;
                NewLine();
            }
            else if (char.IsWhiteSpace(c) || c is '\0' or '\uFEFF') _at++;
            else if (c == '/' && At(1) == '/') SkipLine();
            else if (c == '/' && At(1) == '*') SkipComment();
            else return;
        }
    }

    private void SkipComment()
    {
        var (line, open) = (_line, 0);
        do
        {
            if (_at >= _end)
            {
                Fail(line, "the comment that starts here is never closed");
                return;
            }

            if (At() == '/' && At(1) == '*') (open, _at) = (open + 1, _at + 2);
            else if (At() == '*' && At(1) == '/') (open, _at) = (open - 1, _at + 2);
            else if (_source[_at++] == '\n') NewLine();
        }
        while (open > 0);
    }

    private SwiftToken QuotedName(int start, int line, int column)
    {
        var ends = _source.IndexOf('`', _at + 1);
        if (ends < 0 || ends >= _end || _source.IndexOf('\n', _at, ends - _at) >= 0)
        {
            // Swift has operators with a backquote in none of them, so one by itself is a name never closed.
            Fail(line, "the name that starts here with ` is never closed");
            return Made(SwiftTokenKind.End, "", start, line, column);
        }

        _at = ends + 1;
        return Made(SwiftTokenKind.Name, _source[(start + 1)..ends], start, line, column) with { IsQuoted = true };
    }

    private SwiftToken Sign(int start, int line, int column)
    {
        var c = At();

        // A ! or a ? against what is on its left is by itself, whatever follows: name!.count, name?.count.
        if (c is '!' or '?' && IsLeftBound(start))
        {
            _at++;
            return Made(SwiftTokenKind.Sign, c.ToString(), start, line, column);
        }

        var mayHoldDots = c == '.';
        while (_at < _end && (IsSignPart(At()) || mayHoldDots && At() == '.'))
        {
            if (At() == '/' && At(1) is '/' or '*' && _at > start) break;
            _at++;
        }

        return Made(SwiftTokenKind.Sign, _source[start.._at], start, line, column);
    }

    // ---- Numbers ----

    private SwiftToken Number(int start, int line, int column)
    {
        var followsADot = start > 0 && _source[start - 1] == '.' && !(start > 1 && _source[start - 2] == '.');
        var radix = At() != '0' ? 10 : At(1) switch { 'x' => 16, 'b' => 2, 'o' => 8, _ => 10 };
        if (radix != 10) _at += 2;

        bool IsDigit(char c) => c == '_' || (radix == 16 ? char.IsAsciiHexDigit(c) : char.IsAsciiDigit(c));
        while (IsDigit(At())) _at++;

        // pair.0.1 asks twice by place, where 0.1 by itself is a number.
        var isReal = false;
        if (!followsADot && radix is 10 or 16 && At() == '.' && (radix == 10 ? char.IsAsciiDigit(At(1)) : HasAPowerAhead()))
        {
            isReal = true;
            _at++;
            while (IsDigit(At())) _at++;
        }

        if (!followsADot && (radix == 10 && At() is 'e' or 'E' || radix == 16 && At() is 'p' or 'P') && (char.IsAsciiDigit(At(1)) || At(1) is '+' or '-' && char.IsAsciiDigit(At(2))))
        {
            isReal = true;
            _at += 2;
            while (char.IsAsciiDigit(At()) || At() == '_') _at++;
        }

        var written = _source[start.._at];
        if (IsNameStart(At()))
        {
            while (IsNamePart(At())) _at++;
            Fail(line, $"'{_source[start.._at]}' is not a number Swift can read");
            return Made(SwiftTokenKind.End, "", start, line, column);
        }

        return Made(isReal ? SwiftTokenKind.Real : SwiftTokenKind.Whole, written, start, line, column, isReal ? RealValue(written, radix) : WholeValue(written, radix));
    }

    private bool HasAPowerAhead()
    {
        var at = _at + 1;
        while (at < _end && (char.IsAsciiHexDigit(_source[at]) || _source[at] == '_')) at++;
        return at > _at + 1 && at < _end && _source[at] is 'p' or 'P';
    }

    private static object? RealValue(string written, int radix) =>
        radix == 10 && double.TryParse(written.Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>A whole number as a long, or as what an unsigned 64-bit one is; null for one that no type of Swift's own holds.</summary>
    private static object? WholeValue(string written, int radix)
    {
        var digits = written.Replace("_", "");
        if (radix != 10) digits = digits[2..];

        ulong value = 0;
        foreach (var digit in digits)
        {
            var worth = (ulong)Convert.ToInt32(digit.ToString(), 16);
            if (value > (ulong.MaxValue - worth) / (ulong)radix) return null;
            value = value * (ulong)radix + worth;
        }

        return value <= long.MaxValue ? (long)value : value;
    }

    // ---- What starts with # ----

    private SwiftToken AfterAHash(int start, int line, int column)
    {
        var hashes = 0;
        while (At(hashes) == '#') hashes++;
        if (At(hashes) == '"')
        {
            _at += hashes;
            return Text(hashes, start, line, column);
        }

        if (At(hashes) == '/')
        {
            var closes = "/" + new string('#', hashes);
            var ends = _source.IndexOf(closes, _at + hashes + 1, _end - _at - hashes - 1, StringComparison.Ordinal);
            if (ends >= 0)
            {
                while (_at < ends + closes.Length)
                    if (_source[_at++] == '\n') NewLine();
                return Made(SwiftTokenKind.Pattern, _source[start.._at], start, line, column);
            }
        }

        _at++;
        while (IsNamePart(At())) _at++;
        var word = _source[start.._at];
        return Made(word is "#if" or "#elseif" or "#else" or "#endif" or "#sourceLocation" or "#warning" or "#error" ? SwiftTokenKind.Directive : SwiftTokenKind.Sign, word, start, line, column);
    }

    // ---- Texts ----

    private SwiftToken Text(int hashes, int start, int line, int column)
    {
        var isLong = At(1) == '"' && At(2) == '"';
        _at += isLong ? 3 : 1;

        var closes = (isLong ? "\"\"\"" : "\"") + new string('#', hashes);
        var opensAPut = "\\" + new string('#', hashes);
        var pieces = new List<(string Text, IReadOnlyList<SwiftToken>? Put)>();
        var written = new StringBuilder();

        while (true)
        {
            if (_at >= _end || !isLong && At() == '\n')
            {
                Fail(line, "the text that starts here is never closed");
                break;
            }

            if (Stands(closes) && !(hashes == 0 && isLong && At(3) == '"'))
            {
                _at += closes.Length;
                break;
            }

            if (Stands(opensAPut))
            {
                _at += opensAPut.Length;
                if (At() == '(')
                {
                    if (written.Length > 0) pieces.Add((written.ToString(), null));
                    written.Clear();
                    pieces.Add(("", Put(line)));
                    if (Problem is not null) break;
                }
                else Escaped(written, isLong, line);
                continue;
            }

            var c = _source[_at++];
            written.Append(c);
            if (c == '\n') NewLine();
        }

        if (written.Length > 0 || pieces.Count == 0) pieces.Add((written.ToString(), null));
        if (isLong) pieces = WithoutTheIndent(pieces, closes);
        return Made(SwiftTokenKind.Text, _source[start.._at], start, line, column, pieces is [(var only, null)] ? only : null) with { Pieces = pieces };
    }

    private bool Stands(string sign) => _at + sign.Length <= _end && string.CompareOrdinal(_source, _at, sign, 0, sign.Length) == 0;

    /// <summary>What \( ) puts into a text, as tokens of its own: brackets and texts inside it are its own too.</summary>
    private List<SwiftToken>? Put(int line)
    {
        if (_textsOpen > DeepestTexts)
        {
            Fail(line, "texts stand too deep inside one another here for Axiom to read");
            return null;
        }

        // The end is found by reading: a ) inside a text or a comment closes nothing.
        var inner = new SwiftLexer(_source, _at + 1, _end, _line, _lineStart, _textsOpen + 1);
        var tokens = new List<SwiftToken>();
        var open = 1;
        while (true)
        {
            var token = inner.Next();
            if (inner.Problem is not null || token.Kind == SwiftTokenKind.End)
            {
                Fail(line, inner.Problem is null ? "what is put into the text that starts here is never closed" : inner.Problem[(inner.Problem.IndexOf(": ", StringComparison.Ordinal) + 2)..]);
                return null;
            }

            if (token is { Kind: SwiftTokenKind.Sign, Text: "(" or "[" or "{" }) open++;
            else if (token is { Kind: SwiftTokenKind.Sign, Text: ")" or "]" or "}" }) open--;
            if (open == 0)
            {
                tokens.Add(token with { Kind = SwiftTokenKind.End, Text = "" });
                (_at, _line, _lineStart) = (inner._at, inner._line, inner._lineStart);
                return tokens;
            }

            tokens.Add(token);
        }
    }

    private void Escaped(StringBuilder written, bool isLong, int line)
    {
        var c = At();
        _at++;
        switch (c)
        {
            case 'n': written.Append('\n'); return;
            case 't': written.Append('\t'); return;
            case 'r': written.Append('\r'); return;
            case '0': written.Append('\0'); return;
            case '\\' or '"' or '\'': written.Append(c); return;

            case 'u' when At() == '{':
                var ends = _source.IndexOf('}', _at);
                if (ends > 0 && int.TryParse(_source[(_at + 1)..ends], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code) && code is >= 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF))
                {
                    written.Append(char.ConvertFromUtf32(code));
                    _at = ends + 1;
                    return;
                }

                break;

            // A \ at a line's end, in a text of several lines, goes on with the line below as if it were the same.
            case ' ' or '\t' or '\n' when isLong:
                _at--;
                while (At() is ' ' or '\t') _at++;
                if (At() == '\n')
                {
                    _at++;
                    NewLine();
                    written.Append(GoesOnBelow);
                    return;
                }

                break;
        }

        Fail(line, "a \\ in the text here is followed by something Swift does not know");
    }

    /// <summary>Stands for a line's end that is not one of the text's, until the spaces before its lines are taken off.</summary>
    private const char GoesOnBelow = '\uE000';

    /// <summary>A text of several lines without its first and last line's end, and without the spaces its closing line starts with.</summary>
    private List<(string Text, IReadOnlyList<SwiftToken>? Put)> WithoutTheIndent(List<(string Text, IReadOnlyList<SwiftToken>? Put)> pieces, string closes)
    {
        var closingLine = _source.LastIndexOf('\n', Math.Max(_at - closes.Length - 1, 0));
        var indent = closingLine < 0 ? "" : _source[(closingLine + 1)..Math.Max(_at - closes.Length, closingLine + 1)];
        if (indent.Trim().Length > 0) indent = "";

        var read = new List<(string Text, IReadOnlyList<SwiftToken>? Put)>();
        for (var i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Put is not null)
            {
                read.Add(pieces[i]);
                continue;
            }

            var text = pieces[i].Text;
            if (indent.Length > 0) text = text.Replace("\n" + indent, "\n").Replace(GoesOnBelow + indent, GoesOnBelow.ToString());
            if (i == 0 && text.StartsWith('\n')) text = text[1..];
            if (i == pieces.Count - 1 && text.LastIndexOf('\n') is >= 0 and var last && text[last..].Trim().Length == 0) text = text[..last];
            else if (i == 0 && i == pieces.Count - 1 && text.Trim().Length == 0) text = "";
            text = text.Replace(GoesOnBelow.ToString(), "");
            if (text.Length > 0 || pieces.Count == 1) read.Add((text, null));
        }

        return read.Count > 0 ? read : [("", null)];
    }
}
