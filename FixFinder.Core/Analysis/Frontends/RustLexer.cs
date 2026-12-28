using System.Globalization;
using System.Text;

namespace FixFinder.Core.Analysis.Frontends;

internal enum RustTokenKind { Name, Lifetime, Whole, Real, Text, ByteText, Character, Byte, Sign, End }

/// <summary>
/// One piece of Rust source. <paramref name="Text"/> is the sign, the name or the number as written; <paramref name="Value"/> is
/// what a literal stands for, and <paramref name="Suffix"/> the type written on the end of a number, as in 5u8.
/// </summary>
internal sealed record RustToken(
    RustTokenKind Kind,
    string Text,
    int Line,
    int Column,
    int EndLine,
    int EndColumn,
    object? Value = null,
    string? Suffix = null);

/// <summary>
/// Turns Rust source into tokens: nested comments, raw strings with any number of #s, and the two things a ' can start - a
/// character, 'a', and a lifetime, 'a. A number after a dot is a tuple's place, so pair.0.1 is two places and not 0.1.
/// </summary>
internal sealed class RustLexer(string source)
{
    private static readonly string[] Signs =
    [
        "<<=", ">>=", "...", "..=",
        "::", "->", "=>", "==", "!=", "<=", ">=", "&&", "||", "+=", "-=", "*=", "/=", "%=", "^=", "&=", "|=", "<<", ">>", "..",
        "{", "}", "(", ")", "[", "]", ";", ",", "<", ">", "+", "-", "*", "/", "%", "&", "|", "^", "!", "?", ":", "=", ".", "#", "@", "$", "~",
    ];

    private static readonly HashSet<string> NumberSuffixes = new(StringComparer.Ordinal)
    {
        "i8", "i16", "i32", "i64", "i128", "isize", "u8", "u16", "u32", "u64", "u128", "usize", "f32", "f64",
    };

    private int _at;
    private int _line = 1;
    private int _lineStart;
    private RustToken? _previous;

    /// <summary>Why the source could not be turned into tokens, or null when all of it was.</summary>
    public string? Problem { get; private set; }

    public List<RustToken> Tokens()
    {
        // A first line for the shell, #!/usr/bin/env, is not Rust; #![allow(...)] is.
        if (source.StartsWith("#!", StringComparison.Ordinal) && source.AsSpan(2).TrimStart() is not ['[', ..]) SkipLine();

        var tokens = new List<RustToken>();
        while (true)
        {
            var token = Next();
            tokens.Add(token);
            if (token.Kind == RustTokenKind.End || Problem is not null) return tokens;
        }
    }

    private int Column => _at - _lineStart;

    private char At(int ahead = 0) => _at + ahead < source.Length ? source[_at + ahead] : '\0';

    private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

    private RustToken Next()
    {
        SkipSpaceAndComments();

        var (line, column) = (_line, Column);
        if (_at >= source.Length) return Made(RustTokenKind.End, "", line, column);

        var c = At();
        if (char.IsAsciiDigit(c)) return Number(line, column);
        if (c == '"') return Text(line, column, RustTokenKind.Text);
        if (c == '\'') return CharacterOrLifetime(line, column);
        if (IsNameStart(c)) return PrefixedText(line, column) ?? Word(line, column);

        foreach (var sign in Signs)
        {
            if (string.CompareOrdinal(source, _at, sign, 0, sign.Length) != 0) continue;
            _at += sign.Length;
            return Made(RustTokenKind.Sign, sign, line, column);
        }

        return Fail(line, column, $"line {line}: Axiom cannot read the character '{c}'");
    }

    private RustToken Made(RustTokenKind kind, string text, int line, int column, object? value = null, string? suffix = null) =>
        _previous = new RustToken(kind, text, line, column, _line, Column, value, suffix);

    private RustToken Fail(int line, int column, string problem)
    {
        Problem ??= problem;
        _at = source.Length;
        return Made(RustTokenKind.End, "", line, column);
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

    private RustToken Word(int line, int column)
    {
        // r#type is the name type, written so that it is not taken for the keyword.
        if (At() == 'r' && At(1) == '#' && IsNameStart(At(2))) _at += 2;

        var start = _at;
        while (IsNamePart(At())) _at++;
        return Made(RustTokenKind.Name, source[start.._at], line, column);
    }

    /// <summary>A text or a character with letters before it: b"bytes", b'x', c"text", r"raw", r#"raw"# and br"raw bytes".</summary>
    private RustToken? PrefixedText(int line, int column)
    {
        var letters = At() is 'b' or 'c' && At(1) == 'r' ? 2 : At() is 'b' or 'c' or 'r' ? 1 : 0;
        if (letters == 0) return null;

        var bytes = At() == 'b';
        var raw = At(letters - 1) == 'r';
        var kind = bytes ? RustTokenKind.ByteText : RustTokenKind.Text;

        if (!raw)
        {
            if (bytes && At(1) == '\'')
            {
                _at++;
                return Character(line, column, RustTokenKind.Byte);
            }

            if (At(1) != '"') return null;
            _at++;
            return Text(line, column, kind);
        }

        var hashes = 0;
        while (At(letters + hashes) == '#') hashes++;
        if (At(letters + hashes) != '"') return null;

        _at += letters + hashes + 1;
        var closing = "\"" + new string('#', hashes);
        var start = _at;
        while (_at < source.Length && string.CompareOrdinal(source, _at, closing, 0, closing.Length) != 0) Step();
        if (_at >= source.Length) return Fail(line, column, $"line {line}: this text is never closed");

        var text = source[start.._at].Replace("\r\n", "\n");
        _at += closing.Length;
        return Made(kind, text, line, column, text);
    }

    private RustToken Text(int line, int column, RustTokenKind kind)
    {
        _at++;
        var text = new StringBuilder();
        while (_at < source.Length && At() != '"')
        {
            if (At() == '\\') Escape(text);
            else
            {
                if (At() != '\r' || At(1) != '\n') text.Append(At());
                Step();
            }
        }

        if (_at >= source.Length) return Fail(line, column, $"line {line}: this text is never closed");
        _at++;
        return Made(kind, text.ToString(), line, column, text.ToString());
    }

    private RustToken CharacterOrLifetime(int line, int column)
    {
        // 'a' is a character, and 'a with no quote after its one letter a lifetime. One character can take two places in the text.
        var width = char.IsHighSurrogate(At(1)) ? 2 : 1;
        if (At(1) == '\\' || At(1 + width) == '\'') return Character(line, column, RustTokenKind.Character);
        if (!IsNameStart(At(1))) return Fail(line, column, $"line {line}: Axiom cannot read what this ' starts");

        var start = _at++;
        while (IsNamePart(At())) _at++;
        return Made(RustTokenKind.Lifetime, source[start.._at], line, column);
    }

    private RustToken Character(int line, int column, RustTokenKind kind)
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
        return Made(kind, text.ToString(), line, column, (long)char.ConvertToUtf32(text.ToString(), 0));
    }

    /// <summary>What a backslash and the letters after it stand for, added to the text; one at a line's end joins it to the next.</summary>
    private void Escape(StringBuilder text)
    {
        _at++;
        var escaped = At();
        if (escaped is '\r' or '\n')
        {
            while (_at < source.Length && char.IsWhiteSpace(At())) Step();
            return;
        }

        _at++;
        switch (escaped)
        {
            case 'n': text.Append('\n'); break;
            case 'r': text.Append('\r'); break;
            case 't': text.Append('\t'); break;
            case '0': text.Append('\0'); break;
            case 'x' when int.TryParse(source.AsSpan(_at, Math.Min(2, source.Length - _at)), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code):
                text.Append((char)code);
                _at += 2;
                break;
            case 'u' when At() == '{' && source.IndexOf('}', _at) is var closed && closed > _at &&
                          int.TryParse(source[(_at + 1)..closed].Replace("_", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var point) &&
                          point is >= 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF):
                text.Append(char.ConvertFromUtf32(point));
                _at = closed + 1;
                break;
            default: text.Append(escaped); break;
        }
    }

    private RustToken Number(int line, int column)
    {
        var start = _at;

        if (_previous is { Kind: RustTokenKind.Sign, Text: "." })
        {
            while (char.IsAsciiDigit(At())) _at++;
            return Made(RustTokenKind.Whole, source[start.._at], line, column, WholeNumber(source[start.._at], 10));
        }

        var radix = At() != '0' ? 10 : At(1) switch { 'x' => 16, 'o' => 8, 'b' => 2, _ => 10 };
        if (radix != 10)
        {
            _at += 2;
            var digits = _at;
            while (char.IsAsciiHexDigit(At()) && !(radix != 16 && At() > '9') || At() == '_') _at++;
            var written = source[digits.._at];
            return Made(RustTokenKind.Whole, source[start.._at], line, column, WholeNumber(written, radix), Suffix());
        }

        Digits();
        var real = false;

        // 1..5 is a range from 1, 1.max(2) a method called on 1, and 1. the number 1.0.
        if (At() == '.' && At(1) != '.' && !IsNameStart(At(1)))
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
        var suffix = Suffix();
        if (!real && suffix is not ("f32" or "f64")) return Made(RustTokenKind.Whole, number, line, column, WholeNumber(number, 10), suffix);

        object? value = double.TryParse(number.Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        return Made(RustTokenKind.Real, number, line, column, value, suffix);
    }

    private void Digits()
    {
        while (char.IsAsciiDigit(At()) || At() == '_') _at++;
    }

    private string? Suffix()
    {
        if (!IsNameStart(At())) return null;

        var end = _at;
        while (end < source.Length && IsNamePart(source[end])) end++;
        var suffix = source[_at..end].TrimStart('_');
        if (!NumberSuffixes.Contains(suffix)) return null;

        _at = end;
        return suffix;
    }

    /// <summary>The number the digits stand for, or null when it is more than a long holds.</summary>
    private static object? WholeNumber(string digits, int radix)
    {
        var written = digits.Replace("_", "");
        if (written.Length == 0) return null;

        var value = System.Numerics.BigInteger.Zero;
        foreach (var digit in written) value = value * radix + Convert.ToInt32(digit.ToString(), 16);
        return value <= long.MaxValue ? (long)value : null;
    }
}
