using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Analysis.Frontends;

internal enum CTokenKind { Identifier, Keyword, Number, Text, Character, Punctuator, End }

internal sealed record CToken(CTokenKind Kind, string Text, int Line, int Column, int EndLine, int EndColumn, object? Value = null);

/// <summary>
/// Turns C or C++ source into tokens, and deals with the preprocessor as far as reading the code needs: comments and
/// line continuations go, <c>#define NAME 10</c> stands for its value wherever the name is used, and only the first
/// branch of an <c>#if</c> is read - the code FixFinder checks is the code as one build of it sees it.
/// </summary>
/// <param name="onlyC">Whether the code can only be C, where class, new and delete are names like any other. A header may be of either.</param>
internal sealed partial class CLexer(string source, bool cpp, bool onlyC = false)
{
    /// <summary>
    /// The most tokens a file is read as - 20 million, past the largest file Axiom reads, so only a file of nothing but
    /// macros expanding into more of themselves reaches it.
    /// </summary>
    private const int MostTokens = 20_000_000;

    private static readonly string[] Punctuators =
    [
        "<<=", ">>=", "...", "->*", ".*", "::", "->", "++", "--", "<<", ">>", "<=", ">=", "==", "!=", "&&", "||", "+=", "-=", "*=", "/=",
        "%=", "&=", "|=", "^=", "#", "{", "}", "(", ")", "[", "]", ";", ",", ":", "?", ".", "+", "-", "*", "/", "%", "&", "|", "^", "~",
        "!", "<", ">", "=",
    ];

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "auto", "break", "case", "char", "const", "continue", "default", "do", "double", "else", "enum", "extern", "float", "for", "goto",
        "if", "inline", "int", "long", "register", "restrict", "return", "short", "signed", "sizeof", "static", "struct", "switch",
        "typedef", "union", "unsigned", "void", "volatile", "while", "_Bool", "_Atomic", "_Thread_local", "alignas", "alignof",
        "bool", "true", "false", "nullptr", "class", "public", "private", "protected", "virtual", "override", "final", "new", "delete",
        "this", "namespace", "using", "template", "typename", "operator", "try", "catch", "throw", "friend", "explicit", "mutable",
        "constexpr", "noexcept", "static_cast", "dynamic_cast", "const_cast", "reinterpret_cast", "decltype", "nullptr_t", "NULL",
    };

    /// <summary>The keywords C++ has and C has not.</summary>
    private static readonly HashSet<string> OnlyInCpp = new(StringComparer.Ordinal)
    {
        "class", "public", "private", "protected", "virtual", "override", "final", "new", "delete", "this", "namespace", "using", "template", "typename",
        "operator", "try", "catch", "throw", "friend", "explicit", "mutable", "noexcept", "static_cast", "dynamic_cast", "const_cast", "reinterpret_cast", "decltype",
    };

    /// <summary>The operators C++ has a word for as well, and C with its iso646.h.</summary>
    private static readonly Dictionary<string, string> OperatorsInWords = new(StringComparer.Ordinal)
    {
        ["and"] = "&&", ["or"] = "||", ["not"] = "!", ["not_eq"] = "!=", ["bitand"] = "&", ["bitor"] = "|", ["xor"] = "^", ["compl"] = "~",
        ["and_eq"] = "&=", ["or_eq"] = "|=", ["xor_eq"] = "^=",
    };

    private readonly bool _hasOperatorsInWords = cpp && !onlyC || source.Contains("<iso646.h>", StringComparison.Ordinal);

    /// <summary>What is written straight before a text or a letter to say how it is kept: L"wide", u8"utf-8", R"(raw)".</summary>
    private static readonly HashSet<string> PrefixesOfText = new(StringComparer.Ordinal) { "L", "u", "U", "u8", "R", "LR", "uR", "UR", "u8R" };

    private readonly Dictionary<string, CToken> _macros = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ofTwoValues = new(StringComparer.Ordinal);
    private int _at;
    private int _line = 1;
    private int _lineStart;

    public string? Problem { get; private set; }

    /// <summary>The macros the file defines that are more than a constant.</summary>
    public CMacros Macros { get; } = new(cpp);

    /// <summary>The code of the ways through an #if that are not read, in the order it is written; none of what no way of building the file takes.</summary>
    public List<IReadOnlyList<CToken>> LeftOut { get; } = [];

    /// <summary>The code of the ways that are read though the file does not say they are taken: built another way, the program has none of it.</summary>
    public List<IReadOnlyList<CToken>> Assumed { get; } = [];

    /// <summary>One way through an #if: whether it is taken - null where that is for whoever builds the file to say - and its code.</summary>
    private sealed record Way(bool? Taken, List<CToken> Code);

    /// <summary>The names the file has given a meaning by here, whichever way it is built.</summary>
    private readonly HashSet<string> _given = new(StringComparer.Ordinal);

    /// <summary>The names given a meaning on one way through an #if only, for each that has not ended.</summary>
    private readonly Stack<List<string>> _givenInside = new();

    public List<CToken> Tokens()
    {
        var tokens = new List<CToken>();
        var choices = new Stack<(List<CToken> Around, List<Way> Ways)>();
        var held = 0;

        while (true)
        {
            SkipSpace();
            if (_at >= source.Length) break;

            // Of the ways through an #if one is read: the one the file itself says is taken, and otherwise the first.
            var isNeverTaken = choices.Any(choice => choice.Ways[^1].Taken == false);
            if (At() == '#' && StartOfLine())
            {
                var directive = Directive();
                switch (directive.Name)
                {
                    case "if" or "ifdef" or "ifndef":
                        choices.Push((tokens, [new Way(IsTaken(directive.Name, directive.Tail), [])]));
                        _givenInside.Push([]);
                        tokens = choices.Peek().Ways[^1].Code;
                        break;
                    case "else" or "elif" when choices.Count > 0:
                        var ways = choices.Peek().Ways;
                        var isTaken = ways.Any(way => way.Taken == true) ? false : directive.Name == "elif" ? IsTaken("if", directive.Tail) : ways.All(way => way.Taken == false) ? true : (bool?)null;
                        ways.Add(new Way(isTaken, []));
                        tokens = ways[^1].Code;
                        break;
                    case "endif" when choices.Count > 0:
                        tokens = Joined(choices.Pop());
                        break;
                    case "define" when !isNeverTaken:
                        Define(directive.Tail);
                        break;
                    case "undef" when !isNeverTaken:
                        _given.Remove(directive.Tail.Trim());
                        break;
                }

                continue;
            }

            var token = Next();
            if (token.Kind == CTokenKind.End) break;
            if (isNeverTaken) continue;

            if (token.Kind == CTokenKind.Identifier && token.Text is "__attribute__" or "__extension__" or "__asm__" or "__declspec")
            {
                SkipSpace();
                if (At() == '(') Balanced();
                continue;
            }

            if (token.Kind == CTokenKind.Identifier && _macros.TryGetValue(token.Text, out var stood))
                token = stood with { Line = token.Line, Column = token.Column, EndLine = token.EndLine, EndColumn = token.EndColumn };

            tokens.Add(token);
            if (++held > MostTokens)
            {
                Problem = "the file is too large to read";
                break;
            }
        }

        while (choices.Count > 0) tokens = Joined(choices.Pop());
        tokens.Add(new CToken(CTokenKind.End, "", _line, Column, _line, Column));
        return tokens;
    }

    /// <summary>The code around an #if with that of the way through it that is read, and the others put by.</summary>
    private List<CToken> Joined((List<CToken> Around, List<Way> Ways) choice)
    {
        var (around, ways) = choice;
        var isOneLeftOpen = ways.All(way => way.Taken != true);
        var read = ways.FirstOrDefault(way => way.Taken == true) ??
                   ways.FirstOrDefault(way => way.Taken is null && !AlwaysLeaves(way.Code)) ??
                   (ways.Count == 1 ? null : ways.FirstOrDefault(way => way.Taken is null));
        foreach (var way in ways.Where(way => way != read && way is { Taken: not false, Code.Count: > 0 })) LeftOut.Add(way.Code);
        if (read is not null) around.AddRange(read.Code);
        if (read is { Taken: null, Code.Count: > 0 }) Assumed.Add(read.Code);

        foreach (var name in _givenInside.Pop())
        {
            if (isOneLeftOpen) _given.Remove(name);
            if (_givenInside.Count > 0) _givenInside.Peek().Add(name);
        }

        return around;
    }

    /// <summary>
    /// Whether the code of one way through an #if never goes on to what is written after it: #ifdef FAST, return quick(n);, #endif. Read, it
    /// would make the rest of the function code that never runs, when it does wherever FAST is not defined.
    /// </summary>
    private static bool AlwaysLeaves(IReadOnlyList<CToken> code)
    {
        var depth = 0;
        for (var at = 0; at < code.Count; at++)
        {
            if (code[at].Kind == CTokenKind.Punctuator && code[at].Text is "{" or "(" or "[") depth++;
            else if (code[at].Kind == CTokenKind.Punctuator && code[at].Text is "}" or ")" or "]") depth--;
            else if (depth == 0 && (at == 0 || code[at - 1].Text is ";" or "}") && code[at].Text is "return" or "goto" or "break" or "continue" or "throw" or "exit" or "abort") return true;
        }

        return false;
    }

    /// <summary>Whether a way through an #if is taken, as far as the file says: it defines the name asked for, or is C and asked whether it is C++.</summary>
    private bool? IsTaken(string directive, string test)
    {
        var asked = test.Trim();
        if (directive == "if")
        {
            if (asked.Length > 0 && asked.All(char.IsAsciiDigit)) return asked.Any(digit => digit != '0');
            if (!cpp && asked.StartsWith("__cplusplus", StringComparison.Ordinal)) return false;
            if (AskedIfDefined().Match(asked) is not { Success: true } defined) return null;
            (directive, asked) = (defined.Groups[1].Length > 0 ? "ifndef" : "ifdef", defined.Groups[2].Value);
        }

        bool? isDefined = asked == "__cplusplus" ? cpp : _given.Contains(asked) ? true : null;
        return directive == "ifndef" ? !isDefined : isDefined;
    }

    [GeneratedRegex(@"^(!?)\s*defined\s*\(?\s*(\w+)\s*\)?$")]
    private static partial Regex AskedIfDefined();

    private int Column => _at - _lineStart;

    private char At(int ahead = 0) => _at + ahead < source.Length ? source[_at + ahead] : '\0';

    private bool StartOfLine() => source[.._at].AsSpan().TrimEnd(' ').TrimEnd('\t').Length == _lineStart || AllSpaceBefore();

    private bool AllSpaceBefore()
    {
        for (var i = _lineStart; i < _at; i++)
            if (!char.IsWhiteSpace(source[i])) return false;
        return true;
    }

    private (string Name, string Tail) Directive()
    {
        _at++;
        while (_at < source.Length && (At() == ' ' || At() == '\t')) _at++;

        var start = _at;
        while (_at < source.Length && char.IsLetter(At())) _at++;
        var name = source[start.._at];

        var rest = new StringBuilder();
        while (_at < source.Length && At() != '\n')
        {
            if (At() == '\\' && (At(1) == '\n' || At(1) == '\r'))
            {
                while (_at < source.Length && At() != '\n') _at++;
                _at++;
                _line++;
                _lineStart = _at;
                continue;
            }

            if (At() == '/' && At(1) == '/')
            {
                while (_at < source.Length && At() != '\n') _at++;
                break;
            }

            if (At() == '/' && At(1) == '*')
            {
                var closing = source.IndexOf("*/", _at + 2, StringComparison.Ordinal);
                var end = closing < 0 ? source.Length : closing + 2;
                for (; _at < end; _at++)
                {
                    if (At() != '\n') continue;
                    _line++;
                    _lineStart = _at + 1;
                }

                rest.Append(' ');
                continue;
            }

            // "http://" holds no comment.
            if (At() is '"' or '\'' && LengthOfQuoted() is var length)
            {
                rest.Append(source, _at, length);
                _at += length;
                continue;
            }

            rest.Append(source[_at++]);
        }

        return (name, rest.ToString());
    }

    /// <summary>How far what is quoted here goes, with its quotes: to the quote that closes it, or to the line's end where none does.</summary>
    private int LengthOfQuoted()
    {
        for (var at = _at + 1; at < source.Length && source[at] is not ('\n' or '\r'); at++)
        {
            if (source[at] == '\\' && at + 1 < source.Length && source[at + 1] is not ('\n' or '\r')) at++;
            else if (source[at] == source[_at]) return at + 1 - _at;
        }

        return 1;
    }

    /// <summary>A name that stands for one number, character or text keeps its value; what any other does is read from what it is written as.</summary>
    private void Define(string rest)
    {
        var text = rest.Trim();
        var space = text.IndexOfAny([' ', '\t', '(']);
        if ((space < 0 ? text : text[..space]) is { Length: > 0 } given && _given.Add(given) && _givenInside.Count > 0) _givenInside.Peek().Add(given);
        if (space <= 0) return;
        if (text[space] == '(')
        {
            var closing = text.IndexOf(')');
            if (closing > 0)
                Macros.Define(text[..space], text[(space + 1)..closing].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), Read(text[(closing + 1)..]));
            return;
        }

        var name = text[..space];
        var value = text[space..].Trim();
        if (value.Length == 0) return;

        var tokens = Read(value);
        if (tokens is not [{ Kind: CTokenKind.Number or CTokenKind.Text or CTokenKind.Character }]) Macros.Define(name, [], tokens);

        // One that is given another value on another way through an #if has the one or the other.
        else if (_givenInside.Count > 0 && (_ofTwoValues.Contains(name) || _macros.TryGetValue(name, out var other) && other.Text != tokens[0].Text))
        {
            _ofTwoValues.Add(name);
            _macros.Remove(name);
        }
        else _macros[name] = tokens[0];
    }

    private List<CToken> Read(string body) => new CLexer(body, cpp, onlyC).Tokens() is { Count: > 0 } tokens ? tokens[..^1] : [];

    private void SkipSpace()
    {
        while (_at < source.Length)
        {
            var c = At();

            if (c == '\n')
            {
                _at++;
                _line++;
                _lineStart = _at;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                _at++;
                continue;
            }

            if (c == '\\' && (At(1) == '\n' || At(1) == '\r' && At(2) == '\n'))
            {
                _at += At(1) == '\n' ? 2 : 3;
                _line++;
                _lineStart = _at;
                continue;
            }

            if (c == '/' && At(1) == '/')
            {
                while (_at < source.Length && At() != '\n')
                {
                    if (At() == '\\' && At(1) == '\n')
                    {
                        _at++;
                        _line++;
                    }

                    _at++;
                }

                continue;
            }

            if (c == '/' && At(1) == '*')
            {
                _at += 2;
                while (_at < source.Length && !(At() == '*' && At(1) == '/'))
                {
                    if (At() == '\n')
                    {
                        _line++;
                        _lineStart = _at + 1;
                    }

                    _at++;
                }

                _at += 2;
                continue;
            }

            break;
        }
    }

    private CToken Next()
    {
        var line = _line;
        var column = Column;

        if (_at >= source.Length) return new CToken(CTokenKind.End, "", line, column, line, column);

        var c = At();

        if (char.IsDigit(c) || c == '.' && char.IsDigit(At(1))) return Number(line, column);
        if (c is '"') return Text(line, column);
        if (c is '\'') return Character(line, column);
        if (char.IsLetter(c) || c is '_' or '$') return Word(line, column);

        foreach (var punctuator in Punctuators)
        {
            if (_at + punctuator.Length > source.Length || string.CompareOrdinal(source, _at, punctuator, 0, punctuator.Length) != 0) continue;
            if (punctuator == "::" && !cpp) continue;

            _at += punctuator.Length;
            return new CToken(CTokenKind.Punctuator, punctuator, line, column, _line, Column);
        }

        Problem ??= $"line {line}: Axiom cannot read the character '{c}'";
        _at++;
        return new CToken(CTokenKind.Punctuator, c.ToString(), line, column, _line, Column);
    }

    /// <summary>Skips a bracketed group, brackets inside it and all: what __attribute__ and its like are given.</summary>
    private void Balanced()
    {
        var depth = 0;
        while (_at < source.Length)
        {
            if (At() == '(') depth++;
            else if (At() == ')')
            {
                depth--;
                _at++;
                if (depth == 0) return;
                continue;
            }
            else if (At() == '\n')
            {
                _line++;
                _lineStart = _at + 1;
            }

            _at++;
        }
    }

    private CToken Word(int line, int column)
    {
        var start = _at;
        while (_at < source.Length && (char.IsLetterOrDigit(At()) || At() is '_' or '$')) _at++;
        var text = source[start.._at];
        if (At() is '"' or '\'' && PrefixesOfText.Contains(text))
            return At() == '\'' ? Character(line, column) : text[^1] == 'R' ? RawText(line, column) : Text(line, column);
        if (_hasOperatorsInWords && OperatorsInWords.TryGetValue(text, out var symbol)) return new CToken(CTokenKind.Punctuator, symbol, line, column, _line, Column);

        return new CToken(Keywords.Contains(text) && !(onlyC && OnlyInCpp.Contains(text)) ? CTokenKind.Keyword : CTokenKind.Identifier, text, line, column, _line, Column);
    }

    private CToken Number(int line, int column)
    {
        var start = _at;
        var hex = At() == '0' && char.ToLowerInvariant(At(1)) == 'x';
        var binary = At() == '0' && char.ToLowerInvariant(At(1)) == 'b';
        if (hex || binary) _at += 2;

        while (_at < source.Length && (char.IsLetterOrDigit(At()) || At() == '\'' && char.IsLetterOrDigit(At(1)) ||
                                       At() == '.' || (At() is '+' or '-') && char.ToLowerInvariant(At(-1)) is 'e' or 'p'))
            _at++;

        var text = source[start.._at];
        // An f at the end of 0x1F is one of its digits, where the one at the end of 1.5f says it is a float.
        var cleaned = text.Replace("'", "").TrimEnd(hex ? ['u', 'U', 'l', 'L'] : ['u', 'U', 'l', 'L', 'f', 'F']);
        object? value = null;

        try
        {
            if (hex) value = Convert.ToInt64(cleaned[2..], 16);
            else if (binary) value = Convert.ToInt64(cleaned[2..], 2);
            else if (cleaned.Length > 1 && cleaned[0] == '0' && cleaned.All(char.IsDigit)) value = Convert.ToInt64(cleaned, 8);
            else if (long.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole)) value = whole;
            else if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var real)) value = real;
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            value = null;
        }

        // Past what a signed number of 64 bits holds, the digits are read as one below 0, which no number written in C is.
        return new CToken(CTokenKind.Number, text, line, column, _line, Column, value is < 0L ? null : value);
    }

    /// <summary>C++'s R"(a "text" as it is written)", or R"end( ... )end": nothing in it stands for anything else.</summary>
    private CToken RawText(int line, int column)
    {
        var opening = source.IndexOf('(', _at);
        if (opening < 0) return Text(line, column);

        var closing = source.IndexOf($"){source[(_at + 1)..opening]}\"", opening, StringComparison.Ordinal);
        var end = closing < 0 ? source.Length : closing + opening - _at + 1;
        var value = source[(opening + 1)..(closing < 0 ? end : closing)];
        var from = _at;
        for (; _at < end; _at++)
        {
            if (At() != '\n') continue;
            _line++;
            _lineStart = _at + 1;
        }

        return new CToken(CTokenKind.Text, source[from..end], line, column, _line, Column, value.ReplaceLineEndings("\n"));
    }

    private CToken Text(int line, int column)
    {
        var start = _at++;
        var value = new StringBuilder();

        while (_at < source.Length && At() != '"')
        {
            if (At() == '\\')
            {
                Escape(value);
                continue;
            }

            if (At() == '\n')
            {
                _line++;
                _lineStart = _at + 1;
            }

            value.Append(source[_at++]);
        }

        _at++;

        // Texts written next to each other are one text.
        var text = source[start..Math.Min(_at, source.Length)];
        return new CToken(CTokenKind.Text, text, line, column, _line, Column, value.ToString());
    }

    private CToken Character(int line, int column)
    {
        var start = _at++;
        var value = new StringBuilder();

        while (_at < source.Length && At() != '\'')
        {
            if (At() == '\\') Escape(value);
            else value.Append(source[_at++]);
        }

        _at++;
        var text = source[start..Math.Min(_at, source.Length)];
        return new CToken(CTokenKind.Character, text, line, column, _line, Column, value.Length > 0 ? (long)value[0] : 0L);
    }

    private void Escape(StringBuilder value)
    {
        _at++;
        var c = At();
        _at++;

        switch (c)
        {
            case 'n': value.Append('\n'); break;
            case 't': value.Append('\t'); break;
            case 'r': value.Append('\r'); break;
            case '0': value.Append('\0'); break;
            case 'a': value.Append('\a'); break;
            case 'b': value.Append('\b'); break;
            case 'f': value.Append('\f'); break;
            case 'v': value.Append('\v'); break;
            case '\n':
                _line++;
                _lineStart = _at;
                break;
            case 'x' when _at + 1 < source.Length:
                var hex = 0;
                while (_at < source.Length && Uri.IsHexDigit(At()))
                {
                    hex = hex * 16 + Convert.ToInt32(At().ToString(), 16);
                    _at++;
                }

                value.Append((char)hex);
                break;
            default:
                value.Append(c);
                break;
        }
    }
}
