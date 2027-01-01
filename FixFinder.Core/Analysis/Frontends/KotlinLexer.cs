using System.Globalization;
using System.Text;

namespace FixFinder.Core.Analysis.Frontends;

internal enum KotlinTokenKind { Name, Whole, Real, Text, Character, Sign, End }

/// <summary>
/// One piece of Kotlin source. <paramref name="Text"/> is the sign, the name or the number as written; <paramref name="Value"/> is
/// what a literal stands for.
/// </summary>
/// <param name="OnNewLine">Whether it is the first on its line, which ends a statement where nothing holds it open.</param>
/// <param name="Touches">Whether it stands right after the one before it, with no space between: the @ of loop@.</param>
internal sealed record KotlinToken(KotlinTokenKind Kind, string Text, int Line, int Column, int EndLine, int EndColumn, bool OnNewLine, bool Touches, object? Value = null)
{
    /// <summary>Whether it is a name written between backquotes, which is never a keyword: `when`.</summary>
    public bool IsQuoted { get; init; }

    /// <summary>For a text, the pieces it is made of: what is written, and the tokens of what is put into it.</summary>
    public IReadOnlyList<(string Text, IReadOnlyList<KotlinToken>? Put)> Pieces { get; init; } = [];
}

/// <summary>
/// Turns Kotlin source into tokens: nested comments, names between backquotes, and texts, whose $name and ${...} are read into tokens
/// of their own, as a text may stand inside another one.
/// </summary>
internal sealed class KotlinLexer(string source)
{
    private static readonly string[] Signs =
    [
        "===", "!==", "..<", "...",
        "?.", "?:", "!!", "::", "->", "..", "==", "!=", "<=", ">=", "&&", "||", "+=", "-=", "*=", "/=", "%=", "++", "--",
        "{", "}", "(", ")", "[", "]", ";", ",", "<", ">", "+", "-", "*", "/", "%", "!", "?", ":", "=", ".", "@", "&",
    ];

    /// <summary>How deep texts may stand inside one another: past it the file is refused rather than the stack overflowed.</summary>
    private const int DeepestTexts = 40;

    private int _at;
    private int _line = 1;
    private int _lineStart;
    private int _textsOpen;
    private int _lastEnd = -1;
    private int _lastLine;

    /// <summary>Why the source could not be turned into tokens, or null when all of it was.</summary>
    public string? Problem { get; private set; }

    public List<KotlinToken> Tokens()
    {
        if (source.StartsWith("#!", StringComparison.Ordinal)) SkipLine();

        var tokens = new List<KotlinToken>();
        while (true)
        {
            var token = Next();
            tokens.Add(token);
            if (token.Kind == KotlinTokenKind.End || Problem is not null) return tokens;
        }
    }

    private int Column => _at - _lineStart;

    private char At(int ahead = 0) => _at + ahead < source.Length ? source[_at + ahead] : '\0';

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private KotlinToken Next()
    {
        SkipSpaceAndComments();

        var (start, line, column) = (_at, _line, Column);
        if (_at >= source.Length) return Made(KotlinTokenKind.End, "", start, line, column);

        var c = At();
        if (char.IsAsciiDigit(c) || c == '.' && char.IsAsciiDigit(At(1))) return Number(start, line, column);
        if (c == '"' || c == '$' && OpensAText()) return Text(start, line, column);
        if (c == '\'') return Character(start, line, column);
        if (c == '`') return QuotedName(start, line, column);
        if (IsNameStart(c))
        {
            while (IsNamePart(At())) _at++;
            return Made(KotlinTokenKind.Name, source[start.._at], start, line, column);
        }

        // !in and !is are one sign each, and a ! before any other name is not.
        if (c == '!' && At(1) == 'i' && At(2) is 'n' or 's' && !IsNamePart(At(3))) return Sign(3, start, line, column);

        // String?::length is a ? and a ::, and a ?: b one sign.
        if (c == '?' && At(1) == ':' && At(2) == ':') return Sign(1, start, line, column);

        foreach (var sign in Signs)
        {
            if (string.CompareOrdinal(source, _at, sign, 0, sign.Length) == 0) return Sign(sign.Length, start, line, column);
        }

        return Fail(line, column, $"line {line}: Axiom cannot read the character '{c}'");
    }

    private KotlinToken Sign(int length, int start, int line, int column)
    {
        _at += length;
        return Made(KotlinTokenKind.Sign, source[start.._at], start, line, column);
    }

    private KotlinToken Made(KotlinTokenKind kind, string text, int start, int line, int column, object? value = null)
    {
        var token = new KotlinToken(kind, text, line, column, _line, Column, line != _lastLine, start == _lastEnd, value);
        (_lastEnd, _lastLine) = (_at, _line);
        return token;
    }

    private KotlinToken Fail(int line, int column, string problem)
    {
        Problem ??= problem;
        _at = source.Length;
        return Made(KotlinTokenKind.End, "", _at, line, column);
    }

    /// <summary>Goes past one character, keeping count of the lines.</summary>
    private void Step()
    {
        if (At() == '\n')
        {
            _line++;
            _lineStart = _at + 1;
        }

        _at++;
    }

    private void SkipLine()
    {
        while (_at < source.Length && At() != '\n') _at++;
    }

    private void SkipSpaceAndComments()
    {
        while (_at < source.Length)
        {
            if (char.IsWhiteSpace(At()) || At() == '\uFEFF')
            {
                Step();
            }
            else if (At() == '/' && At(1) == '/')
            {
                SkipLine();
            }
            else if (At() == '/' && At(1) == '*')
            {
                var (opened, depth) = (_line, 0);
                do
                {
                    if (At() == '/' && At(1) == '*') (depth, _at) = (depth + 1, _at + 2);
                    else if (At() == '*' && At(1) == '/') (depth, _at) = (depth - 1, _at + 2);
                    else Step();
                }
                while (depth > 0 && _at < source.Length);

                if (depth > 0) Problem ??= $"line {opened}: this comment is never closed";
            }
            else
            {
                return;
            }
        }
    }

    private KotlinToken QuotedName(int start, int line, int column)
    {
        var closing = source.IndexOf('`', _at + 1);
        var ending = source.IndexOf('\n', _at);
        if (closing < 0 || ending >= 0 && ending < closing || closing == _at + 1) return Fail(line, column, $"line {line}: this name between backquotes is never closed");

        _at = closing + 1;
        return Made(KotlinTokenKind.Name, source[(start + 1)..closing], start, line, column) with { IsQuoted = true };
    }

    // ---- Texts ----

    /// <summary>Whether the $s here open a text in which it takes as many of them to put a value in: $$"costs $5, $$name".</summary>
    private bool OpensAText()
    {
        var ahead = 0;
        while (At(ahead) == '$') ahead++;
        return At(ahead) == '"';
    }

    private KotlinToken Text(int start, int line, int column)
    {
        // The tokens put into a text are read on the way, and are not what stands before it.
        var (onNewLine, touches) = (line != _lastLine, start == _lastEnd);
        var signs = 0;
        while (At() == '$') (_at, signs) = (_at + 1, signs + 1);
        if (signs == 0) signs = 1;

        if (++_textsOpen > DeepestTexts) return Fail(line, column, $"line {line}: the texts inside one another here are too many for Axiom to read");

        var isRaw = At(1) == '"' && At(2) == '"';
        _at += isRaw ? 3 : 1;

        var pieces = new List<(string Text, IReadOnlyList<KotlinToken>? Put)>();
        var written = new StringBuilder();
        void Put(IReadOnlyList<KotlinToken> tokens)
        {
            if (written.Length > 0) pieces.Add((written.ToString(), null));
            written.Clear();
            pieces.Add(("", tokens));
        }

        while (true)
        {
            if (_at >= source.Length || !isRaw && At() == '\n') return Fail(line, column, $"line {line}: this text is never closed");

            if (At() == '"' && (!isRaw || At(1) == '"' && At(2) == '"'))
            {
                // """" at the end of a raw text is a quote of its own, and then the three that close it.
                while (isRaw && At(3) == '"') written.Append(source[_at++]);
                _at += isRaw ? 3 : 1;
                break;
            }

            if (At() == '\\' && !isRaw)
            {
                Escape(written);
            }
            else if (At() == '$' && SignsHere() is var here && here >= signs && (At(here) == '{' || At(here) == '`' || IsNameStart(At(here))))
            {
                written.Append('$', here - signs);
                _at += here;
                if (At() == '{')
                {
                    if (Inside() is not { } inside) return Fail(line, column, $"line {line}: what this text puts into itself is never closed");
                    Put(inside);
                }
                else
                {
                    var (nameStart, nameLine, nameColumn) = (_at, _line, Column);
                    if (At() == '`')
                    {
                        Put([QuotedName(nameStart, nameLine, nameColumn)]);
                        if (Problem is not null) return Made(KotlinTokenKind.End, "", _at, line, column);
                    }
                    else
                    {
                        while (IsNamePart(At())) _at++;
                        Put([Made(KotlinTokenKind.Name, source[nameStart.._at], nameStart, nameLine, nameColumn)]);
                    }
                }
            }
            else
            {
                if (At() != '\r' || At(1) != '\n') written.Append(At());
                Step();
            }
        }

        if (written.Length > 0) pieces.Add((written.ToString(), null));
        _textsOpen--;
        return Made(KotlinTokenKind.Text, source[start.._at], start, line, column) with { Pieces = pieces, OnNewLine = onNewLine, Touches = touches };
    }

    private int SignsHere()
    {
        var count = 0;
        while (At(count) == '$') count++;
        return count;
    }

    /// <summary>The tokens between ${ and the } that closes it, or null where nothing does.</summary>
    private List<KotlinToken>? Inside()
    {
        _at++;
        var (tokens, depth) = (new List<KotlinToken>(), 0);
        while (true)
        {
            var token = Next();
            if (token.Kind == KotlinTokenKind.End) return null;

            if (token.Kind == KotlinTokenKind.Sign && token.Text == "{") depth++;
            else if (token.Kind == KotlinTokenKind.Sign && token.Text == "}" && depth-- == 0) return tokens;

            tokens.Add(token);
        }
    }

    private KotlinToken Character(int start, int line, int column)
    {
        _at++;
        var text = new StringBuilder();
        while (_at < source.Length && At() != '\'' && At() != '\n')
        {
            if (At() == '\\') Escape(text);
            else text.Append(source[_at++]);
        }

        if (At() != '\'' || text.Length == 0) return Fail(line, column, $"line {line}: this character is never closed");
        _at++;
        return Made(KotlinTokenKind.Character, source[start.._at], start, line, column, text.ToString());
    }

    /// <summary>What a backslash and the letters after it stand for, added to the text.</summary>
    private void Escape(StringBuilder text)
    {
        _at++;
        var escaped = At();
        if (escaped == '\n') return;

        _at++;
        switch (escaped)
        {
            case 'n': text.Append('\n'); break;
            case 'r': text.Append('\r'); break;
            case 't': text.Append('\t'); break;
            case 'b': text.Append('\b'); break;
            case 'u' when _at + 4 <= source.Length && ushort.TryParse(source.AsSpan(_at, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code):
                text.Append((char)code);
                _at += 4;
                break;
            default: text.Append(escaped); break;
        }
    }

    // ---- Numbers ----

    private KotlinToken Number(int start, int line, int column)
    {
        var radix = At() != '0' ? 10 : At(1) switch { 'x' or 'X' => 16, 'b' or 'B' => 2, _ => 10 };
        if (radix != 10)
        {
            _at += 2;
            var digits = _at;
            while (char.IsAsciiHexDigit(At()) && !(radix == 2 && At() > '1') || At() == '_') _at++;
            var whole = WholeNumber(source[digits.._at], radix);
            Endings();
            return Made(KotlinTokenKind.Whole, source[start.._at], start, line, column, whole);
        }

        Digits();
        var real = false;

        // 1..5 is a range from 1, 1.toString() asks something of 1, and 1.5 is a number.
        if (At() == '.' && char.IsAsciiDigit(At(1)))
        {
            real = true;
            _at++;
            Digits();
        }

        if (At() is 'e' or 'E' && (char.IsAsciiDigit(At(1)) || At(1) is '+' or '-' && char.IsAsciiDigit(At(2))))
        {
            real = true;
            _at += 2;
            Digits();
        }

        var number = source[start.._at];
        if (At() is 'f' or 'F')
        {
            real = true;
            _at++;
        }

        if (!real)
        {
            Endings();
            return Made(KotlinTokenKind.Whole, source[start.._at], start, line, column, WholeNumber(number, 10));
        }

        object? value = double.TryParse(number.Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        return Made(KotlinTokenKind.Real, source[start.._at], start, line, column, value);
    }

    /// <summary>The letters that say a whole number's type: 5L, 5u, 5UL.</summary>
    private void Endings()
    {
        if (At() is 'u' or 'U') _at++;
        if (At() == 'L') _at++;
    }

    private void Digits()
    {
        while (char.IsAsciiDigit(At()) || At() == '_') _at++;
    }

    private static object? WholeNumber(string written, int radix)
    {
        var number = System.Numerics.BigInteger.Zero;
        foreach (var digit in written.Where(digit => digit != '_')) number = number * radix + Convert.ToInt32(digit.ToString(), 16);
        return number <= long.MaxValue ? (long)number : null;
    }
}
