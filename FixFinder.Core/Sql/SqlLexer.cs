using System.Text;

namespace FixFinder.Core.Sql;

internal enum SqlTokenKind
{
    /// <summary>A name or a word of SQL's own: which of the two is settled by where it stands.</summary>
    Word,

    /// <summary>A name in quotes of any kind: "first name", `name`, [name].</summary>
    Name,

    Text,
    Number,
    Parameter,
    Sign,

    /// <summary>What ends a statement: a ;, or what DELIMITER put in its place.</summary>
    StatementEnd,

    /// <summary>A whole line meant for the program that sends the script: .mode csv, \c shop, GO.</summary>
    ClientLine,

    /// <summary>A quote or a comment that is opened and never closed.</summary>
    Unclosed,

    End,
}

/// <param name="Text">A word as written; a name or a text without its quotes; a sign; the quote that was never closed.</param>
internal readonly record struct SqlToken(SqlTokenKind Kind, string Text, int Start, int End)
{
    public SqlSpan Span => new(Start, End);

    /// <summary>The quote a name or a text stands in, or a null character for none.</summary>
    public char Quote { get; init; }

    public bool Is(string word) => Kind == SqlTokenKind.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);

    public bool IsSign(string sign) => Kind == SqlTokenKind.Sign && Text == sign;
}

/// <summary>
/// Takes a script apart into words, names, texts, numbers and signs. Databases disagree on what some characters open - # a comment in
/// MySQL, [ a name in SQL Server and SQLite - and each is read as the database the script is written for reads it.
/// </summary>
internal sealed class SqlLexer(string text, SqlDialect dialect)
{
    private const string SignsOfAnOperator = "+-*/<>=~!@#%^&|`?";

    private static readonly string[] LongSigns = ["!~~*", "<=>", "->>", "#>>", "!~*", "~~*", "!~~", "**=", "<>", "<=", ">=", "!=", "==", "||", "->", "::", ":=", "<<", ">>", "&&",
        "!~", "~*", "~~", "@>", "<@", "?|", "?&", "#>", "@@", "**", "!<", "!>", "+=", "-=", "*=", "/=", "%=", "=>"];

    private readonly List<SqlToken> _tokens = [];
    private string _delimiter = ";";
    private int _at;

    public static IReadOnlyList<SqlToken> Read(string text, SqlDialect dialect) => new SqlLexer(text, dialect).ReadAll();

    private char Here => _at < text.Length ? text[_at] : '\0';

    private char Next => _at + 1 < text.Length ? text[_at + 1] : '\0';

    private bool StartsAStatement => _tokens.Count == 0 || _tokens[^1].Kind is SqlTokenKind.StatementEnd or SqlTokenKind.ClientLine;

    private IReadOnlyList<SqlToken> ReadAll()
    {
        while (_at < text.Length)
        {
            if (char.IsWhiteSpace(Here) || Here == '﻿') _at++;
            else if (!SkipComment() && !TakeClientLine() && !TakeStatementEnd()) TakeToken();
        }

        _tokens.Add(new SqlToken(SqlTokenKind.End, "", text.Length, text.Length));
        return _tokens;
    }

    // ---- Comments and lines for the client ----

    private bool SkipComment()
    {
        // MySQL takes -- for a comment only with a space after it: 5--3 is 8 there.
        var opensALine = Here == '-' && Next == '-' && (dialect != SqlDialect.MySql || _at + 2 >= text.Length || char.IsWhiteSpace(text[_at + 2]));
        if (opensALine || Here == '#' && dialect == SqlDialect.MySql)
        {
            _at = EndOfLine(_at);
            return true;
        }

        if (Here != '/' || Next != '*') return false;

        var opened = _at;
        var depth = 0;
        while (_at < text.Length)
        {
            if (Here == '/' && Next == '*' && (depth == 0 || dialect is SqlDialect.PostgreSql or SqlDialect.SqlServer))
            {
                depth++;
                _at += 2;
            }
            else if (Here == '*' && Next == '/')
            {
                _at += 2;
                if (--depth == 0) return true;
            }
            else
            {
                _at++;
            }
        }

        // SQLite reads a comment that is never closed to the script's end without a word.
        if (dialect is not (SqlDialect.Any or SqlDialect.Sqlite)) _tokens.Add(new SqlToken(SqlTokenKind.Unclosed, "/*", opened, text.Length));
        return true;
    }

    private bool TakeClientLine()
    {
        var startsTheLine = text.AsSpan(StartOfLine(_at), _at - StartOfLine(_at)).IsWhiteSpace();
        var line = text.AsSpan(_at, EndOfLine(_at) - _at).TrimEnd();

        var isForTheClient = Here switch
        {
            '.' => startsTheLine && StartsAStatement && char.IsAsciiLetter(Next),
            '\\' => true,
            '/' => startsTheLine && line.Length == 1,
            'G' or 'g' => startsTheLine && (line.Equals("GO", StringComparison.OrdinalIgnoreCase) || line.StartsWith("GO ", StringComparison.OrdinalIgnoreCase) && int.TryParse(line[3..], out _)),
            'D' or 'd' => startsTheLine && StartsAStatement && line.StartsWith("DELIMITER ", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
        if (!isForTheClient) return false;

        var written = line.ToString();
        if (Here is 'D' or 'd') _delimiter = written["DELIMITER ".Length..].Trim();
        _tokens.Add(new SqlToken(SqlTokenKind.ClientLine, written, _at, _at + written.Length));
        _at += line.Length;
        return true;
    }

    private bool TakeStatementEnd()
    {
        if (string.CompareOrdinal(text, _at, _delimiter, 0, _delimiter.Length) != 0) return false;

        _tokens.Add(new SqlToken(SqlTokenKind.StatementEnd, _delimiter, _at, _at + _delimiter.Length));
        _at += _delimiter.Length;
        if (dialect == SqlDialect.PostgreSql && IsCopyFromTheScript()) SkipCopiedRows();
        return true;
    }

    /// <summary>Whether the statement just ended is PostgreSQL's COPY marks FROM STDIN, whose rows are the lines after it.</summary>
    private bool IsCopyFromTheScript()
    {
        var first = _tokens.Count - 2;
        while (first > 0 && _tokens[first - 1].Kind is not (SqlTokenKind.StatementEnd or SqlTokenKind.ClientLine)) first--;
        return first >= 0 && _tokens[first].Is("COPY") && Enumerable.Range(first, _tokens.Count - 1 - first).Any(at => _tokens[at].Is("FROM") && _tokens[at + 1].Is("STDIN"));
    }

    private void SkipCopiedRows()
    {
        var end = text.IndexOf("\n\\.", _at, StringComparison.Ordinal);
        _at = end < 0 ? text.Length : EndOfLine(end + 1);
    }

    private int StartOfLine(int at) => at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;

    private int EndOfLine(int at) => text.IndexOf('\n', at) is var end and >= 0 ? end : text.Length;

    // ---- Words, texts, numbers and signs ----

    private void TakeToken()
    {
        var start = _at;
        var letter = Here;
        if (letter == '\'') TakeQuoted(SqlTokenKind.Text, start, EscapesWithABackslash);
        else if (letter == '"') TakeQuoted(dialect == SqlDialect.MySql ? SqlTokenKind.Text : SqlTokenKind.Name, start, dialect == SqlDialect.MySql);
        else if (letter == '`') TakeQuoted(SqlTokenKind.Name, start, escapes: false);
        else if (letter == '[' && OpensAName()) TakeBracketed(start);
        else if (char.IsAsciiDigit(letter) || letter == '.' && char.IsAsciiDigit(Next)) TakeNumber(start);
        else if (letter == '$' && TakeDollars(start)) return;
        else if (char.IsLetter(letter) || letter == '_') TakeWord(start);
        else if (IsAParameter()) TakeParameter(start);
        else TakeSign(start);
    }

    private bool EscapesWithABackslash => dialect == SqlDialect.MySql;

    /// <summary>A [ right after a name or a ] is a place in an array, as PostgreSQL writes one; anywhere else it opens a name.</summary>
    private bool OpensAName() => dialect != SqlDialect.PostgreSql && (_at == 0 || !(char.IsLetterOrDigit(text[_at - 1]) || text[_at - 1] is '_' or ']' or ')' or '"'));

    /// <param name="start">Where the token starts, which is before the quote for N'...' and E'...'.</param>
    private void TakeQuoted(SqlTokenKind kind, int start, bool escapes)
    {
        var quote = Here;
        var held = new StringBuilder();
        for (_at++; _at < text.Length; _at++)
        {
            if (escapes && Here == '\\' && _at + 1 < text.Length)
            {
                held.Append(Next switch { 'n' => '\n', 't' => '\t', 'r' => '\r', '0' => '\0', var other => other });
                _at++;
            }
            else if (Here != quote)
            {
                held.Append(Here);
            }
            else if (Next == quote)
            {
                held.Append(quote);
                _at++;
            }
            else
            {
                _at++;
                _tokens.Add(new SqlToken(kind, held.ToString(), start, _at) { Quote = quote });
                return;
            }
        }

        _tokens.Add(new SqlToken(SqlTokenKind.Unclosed, quote.ToString(), start, text.Length));
    }

    private void TakeBracketed(int start)
    {
        var end = text.IndexOf(']', _at);
        _at = end < 0 ? text.Length : end + 1;
        _tokens.Add(end < 0 ? new SqlToken(SqlTokenKind.Unclosed, "[", start, _at) : new SqlToken(SqlTokenKind.Name, text[(start + 1)..end], start, _at) { Quote = '[' });
    }

    private void TakeNumber(int start)
    {
        if (Here == '0' && Next is 'x' or 'X' && char.IsAsciiHexDigit(_at + 2 < text.Length ? text[_at + 2] : ' '))
        {
            _at += 2;
            while (char.IsAsciiHexDigit(Here) || Here == '_') _at++;
        }
        else
        {
            while (char.IsAsciiDigit(Here) || Here == '_' && char.IsAsciiDigit(Next)) _at++;
            if (Here == '.' && Next != '.') _at++;
            while (char.IsAsciiDigit(Here) || Here == '_' && char.IsAsciiDigit(Next)) _at++;
            if (Here is 'e' or 'E' && (char.IsAsciiDigit(Next) || Next is '+' or '-' && _at + 2 < text.Length && char.IsAsciiDigit(text[_at + 2])))
            {
                _at += 2;
                while (char.IsAsciiDigit(Here)) _at++;
            }
        }

        _tokens.Add(new SqlToken(SqlTokenKind.Number, text[start.._at], start, _at));
    }

    /// <summary>PostgreSQL's $1, and its texts between $$ and $$ or between $body$ and $body$.</summary>
    private bool TakeDollars(int start)
    {
        if (char.IsAsciiDigit(Next))
        {
            for (_at++; char.IsAsciiDigit(Here);) _at++;
            _tokens.Add(new SqlToken(SqlTokenKind.Parameter, text[start.._at], start, _at));
            return true;
        }

        var tagEnd = _at + 1;
        while (tagEnd < text.Length && (char.IsLetterOrDigit(text[tagEnd]) || text[tagEnd] == '_')) tagEnd++;
        if (tagEnd >= text.Length || text[tagEnd] != '$')
        {
            if (!char.IsLetter(Next)) return false;
            _at = tagEnd;
            _tokens.Add(new SqlToken(SqlTokenKind.Parameter, text[start.._at], start, _at));
            return true;
        }

        var tag = text[start..(tagEnd + 1)];
        var end = text.IndexOf(tag, tagEnd + 1, StringComparison.Ordinal);
        _at = end < 0 ? text.Length : end + tag.Length;
        _tokens.Add(end < 0 ? new SqlToken(SqlTokenKind.Unclosed, tag, start, _at) : new SqlToken(SqlTokenKind.Text, text[(tagEnd + 1)..end], start, _at) { Quote = '$' });
        return true;
    }

    private void TakeWord(int start)
    {
        while (char.IsLetterOrDigit(Here) || Here is '_' or '$' || Here == '#' && dialect is SqlDialect.SqlServer or SqlDialect.Oracle) _at++;
        var word = text[start.._at];

        // N'...', E'...', x'...' and _utf8'...' are texts with a letter before the quote that says which kind.
        if (Here == '\'' && (word.Length == 1 && "nebxNEBX".Contains(word[0]) || word[0] == '_' && dialect == SqlDialect.MySql))
        {
            var isNumberInDisguise = word is "x" or "X" or "b" or "B";
            TakeQuoted(SqlTokenKind.Text, start, word is "e" or "E" || EscapesWithABackslash);
            if (isNumberInDisguise && _tokens[^1].Kind == SqlTokenKind.Text) _tokens[^1] = _tokens[^1] with { Quote = 'x' };
            return;
        }

        _tokens.Add(new SqlToken(SqlTokenKind.Word, word, start, _at));
    }

    private bool IsAParameter() => Here switch
    {
        '?' => dialect != SqlDialect.PostgreSql,
        ':' => (char.IsLetter(Next) || Next == '_') && !(dialect == SqlDialect.PostgreSql && _at > 0 && char.IsLetterOrDigit(text[_at - 1])),
        '@' => dialect != SqlDialect.PostgreSql && (char.IsLetter(Next) || Next is '_' or '@'),
        '#' => dialect == SqlDialect.SqlServer && (char.IsLetter(Next) || Next == '#'),
        _ => false,
    };

    private void TakeParameter(int start)
    {
        _at++;
        while (char.IsLetterOrDigit(Here) || Here is '_' or '@' or '$' || Here == '#' && dialect == SqlDialect.SqlServer) _at++;

        // #marks is a table SQL Server keeps for the time being, so it is a name and not a value given from outside.
        _tokens.Add(new SqlToken(text[start] == '#' ? SqlTokenKind.Name : SqlTokenKind.Parameter, text[start.._at], start, _at));
    }

    private void TakeSign(int start)
    {
        if (dialect == SqlDialect.PostgreSql && SignsOfAnOperator.Contains(Here))
        {
            TakeOperatorAsPostgreSqlDoes(start);
            return;
        }

        var sign = LongSigns.FirstOrDefault(each => string.CompareOrdinal(text, start, each, 0, each.Length) == 0) ?? Here.ToString();
        _at += sign.Length;
        _tokens.Add(new SqlToken(SqlTokenKind.Sign, sign, start, _at));
    }

    /// <summary>PostgreSQL takes as many signs as there are for one operator, but one that ends in + or - only where it holds a sign arithmetic has not.</summary>
    private void TakeOperatorAsPostgreSqlDoes(int start)
    {
        while (SignsOfAnOperator.Contains(Here) && Here != '\0' && !(Here == '/' && Next == '*' && _at > start) && !(Here == '-' && Next == '-' && _at > start)) _at++;
        while (_at - start > 1 && text[_at - 1] is '+' or '-' && !text.AsSpan(start, _at - start).ContainsAny("~!@#%^&|`?")) _at--;
        _tokens.Add(new SqlToken(SqlTokenKind.Sign, text[start.._at], start, _at));
    }
}
