namespace FixFinder.Core.Sql;

/// <summary>Something in a script that only some databases have, and so says which the script is written for.</summary>
/// <param name="Word">What it is, as the script writes it or near to it: AUTO_INCREMENT, ::, EXTRACT.</param>
internal sealed record SqlClue(string Word, IReadOnlyList<SqlDialect> Of, int At);

/// <summary>
/// Reads a script into its statements. A statement it cannot read is kept as one that was not read, with the token it stopped at, and
/// the next is read as if nothing had happened. Held against PostgreSQL's own parser, and against SQLite, which reads what it is given.
/// </summary>
internal sealed partial class SqlParser
{
    private const int DeepestNesting = 400;

    private sealed class CannotRead(SqlToken at, string? expected) : Exception
    {
        public SqlToken At { get; } = at;

        public string? Expected { get; } = expected;
    }

    private readonly string _text;
    private readonly SqlDialect _dialect;
    private readonly IReadOnlyList<SqlToken> _tokens;
    private readonly List<SqlClue> _clues = [];
    private int _at;
    private int _depth;

    /// <summary>Whether what is being read stands between a function's brackets.</summary>
    private bool _isAnArgument;

    public SqlParser(string text, SqlDialect dialect)
    {
        _text = text;
        _dialect = dialect;
        _tokens = SqlLexer.Read(text, dialect);
    }

    /// <summary>What was met that only some databases have.</summary>
    public IReadOnlyList<SqlClue> Clues => _clues;

    /// <summary>The words no database takes for the name of a column or a table unless it stands in quotes.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALL", "AND", "AS", "BETWEEN", "BY", "CASE", "CHECK", "COLLATE", "CREATE", "CROSS", "DEFAULT", "DELETE", "DISTINCT", "DROP", "ELSE", "EXCEPT", "EXISTS", "FROM", "FULL", "GROUP",
        "HAVING", "IN", "INNER", "INSERT", "INTERSECT", "INTO", "IS", "JOIN", "LEFT", "LIKE", "LIMIT", "NATURAL", "NOT", "NULL", "ON", "OR", "ORDER", "PRIMARY", "REFERENCES", "RIGHT",
        "SELECT", "SET", "TABLE", "THEN", "UNION", "UNIQUE", "UPDATE", "USING", "VALUES", "WHEN", "WHERE",
    };

    /// <summary>What goes on with a statement after a value or a table, and so is not the name given to it.</summary>
    private static readonly HashSet<string> GoesOn = new(Reserved, StringComparer.OrdinalIgnoreCase)
    {
        "END", "WITH", "FOR", "OFFSET", "FETCH", "WINDOW", "RETURNING", "OUTER", "MINUS", "XOR", "DIV", "ESCAPE", "ISNULL", "NOTNULL", "GLOB", "REGEXP", "RLIKE", "ILIKE", "SIMILAR", "MATCH", "DESC", "ASC",
        "STRAIGHT_JOIN", "CONNECT", "START", "QUALIFY", "TABLESAMPLE", "FORCE", "IGNORE", "USE", "PARTITION", "DO", "OVERLAPS", "SEPARATOR", "OUTPUT", "OPTION", "INDEXED", "PIVOT", "UNPIVOT", "GO",
    };

    private static readonly HashSet<string> StartsAStatement = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "INSERT", "UPDATE", "DELETE", "CREATE", "DROP", "ALTER", "WITH", "BEGIN", "COMMIT", "ROLLBACK", "DECLARE", "SET", "EXEC", "EXECUTE", "PRINT", "IF", "WHILE", "USE", "TRUNCATE", "GRANT",
        "REVOKE", "MERGE", "PRAGMA", "RETURN", "REPLACE", "EXPLAIN", "SHOW", "GO", "RAISERROR", "THROW", "FETCH", "OPEN", "CLOSE", "DEALLOCATE", "CALL",
    };

    // ---- Tokens ----

    private SqlToken Now => _tokens[_at];

    private SqlToken Before => _tokens[Math.Max(_at - 1, 0)];

    private SqlToken Ahead(int by = 1) => _tokens[Math.Min(_at + by, _tokens.Count - 1)];

    private SqlToken Take() => _tokens[_at < _tokens.Count - 1 ? _at++ : _at];

    private bool TakeWord(string word)
    {
        if (!Now.Is(word)) return false;
        _at++;
        return true;
    }

    private bool TakeWords(string first, string second)
    {
        if (!Now.Is(first) || !Ahead().Is(second)) return false;
        _at += 2;
        return true;
    }

    private bool TakeSign(string sign)
    {
        if (!Now.IsSign(sign)) return false;
        _at++;
        return true;
    }

    private void ExpectWord(string word)
    {
        if (!TakeWord(word)) throw new CannotRead(Now, word);
    }

    private void ExpectSign(string sign, string? expected = null)
    {
        if (!TakeSign(sign)) throw new CannotRead(Now, expected ?? sign);
    }

    private static bool IsReserved(SqlToken token) => token.Kind == SqlTokenKind.Word && Reserved.Contains(token.Text);

    /// <summary>A name, quoted or not. SQLite takes one in single quotes as well.</summary>
    private string TakeName(string expected) => NameToken(expected).Text;

    private SqlToken NameToken(string expected)
    {
        if (Now.Kind == SqlTokenKind.Name || Now.Kind == SqlTokenKind.Word && !IsReserved(Now)) return Take();
        if (Now.Kind == SqlTokenKind.Text && _dialect is SqlDialect.Sqlite or SqlDialect.Any or SqlDialect.MySql) return Take();
        throw new CannotRead(Now, expected);
    }

    private string Written(SqlSpan span) => _text[span.Start..span.End];

    private void Clue(string word, params SqlDialect[] of) => _clues.Add(new SqlClue(word, of, Now.Start));

    private void SkipBrackets()
    {
        ExpectSign("(");
        for (var open = 1; open > 0;)
        {
            if (Now.Kind is SqlTokenKind.End or SqlTokenKind.StatementEnd or SqlTokenKind.Unclosed) throw new CannotRead(Now, "a closing bracket");
            var token = Take();
            if (token.IsSign("(")) open++;
            else if (token.IsSign(")")) open--;
        }
    }

    // ---- The script ----

    public IReadOnlyList<SqlStatement> ReadAll()
    {
        var statements = new List<SqlStatement>();
        while (Now.Kind != SqlTokenKind.End)
        {
            if (Now.Kind == SqlTokenKind.StatementEnd)
            {
                _at++;
                continue;
            }

            if (Now.Kind == SqlTokenKind.ClientLine)
            {
                var line = Take();
                ClueOfAClientLine(line);
                statements.Add(new SqlClientLine(line.Span, line.Text));
                continue;
            }

            var start = _at;
            statements.Add(One());
            if (_at == start) _at++;
        }

        return statements;
    }

    private void ClueOfAClientLine(SqlToken line)
    {
        var of = line.Text[0] switch
        {
            '.' => SqlDialect.Sqlite,
            '\\' => SqlDialect.PostgreSql,
            '/' => SqlDialect.Oracle,
            'G' or 'g' => SqlDialect.SqlServer,
            _ => SqlDialect.MySql,
        };
        _clues.Add(new SqlClue(line.Text, [of], line.Start));
    }

    private SqlStatement One()
    {
        var start = _at;
        var clues = _clues.Count;
        _depth = 0;
        _isAnArgument = false;
        try
        {
            var statement = Statement();
            if (Now.Kind is SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine) return statement;

            // SQL Server needs no ; between statements.
            if (_dialect == SqlDialect.SqlServer && Now.Kind == SqlTokenKind.Word && (StartsAStatement.Contains(Now.Text) || Now.Is("END"))) return statement;
            throw new CannotRead(Now, Now.Kind == SqlTokenKind.Word && StartsAStatement.Contains(Now.Text) ? ";" : null);
        }
        catch (CannotRead cannot)
        {
            // What was met on the way is no clue: the statement may have been read wrongly up to there.
            _clues.RemoveRange(clues, _clues.Count - clues);
            while (Now.Kind is not (SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine)) _at++;
            return new SqlUnread(_tokens[start].Span.To(Before.Span), cannot.At, cannot.Expected);
        }
    }

    private SqlStatement Statement()
    {
        var first = Now;
        if (first.Kind != SqlTokenKind.Word && !first.IsSign("(")) throw new CannotRead(first, "a statement");
        if (first.IsSign("(")) return QueryStatement([]);

        switch (first.Text.ToUpperInvariant())
        {
            case "SELECT" or "VALUES":
                return QueryStatement([]);
            case "WITH":
                return AfterWith();
            case "INSERT":
                return Insert([]);
            case "REPLACE" when Ahead().Is("INTO") || _dialect == SqlDialect.MySql:
                Clue("REPLACE INTO", SqlDialect.Sqlite, SqlDialect.MySql);
                return Insert([]);
            case "UPDATE":
                return Update([]);
            case "DELETE":
                return Delete([]);
            case "CREATE":
                return Create();
            case "DROP":
                return Drop();
            case "ALTER" when Ahead().Is("TABLE"):
                return AlterTable();
            default:
                return Other();
        }
    }

    /// <summary>A statement known for what it is by its first words, and passed over to its end.</summary>
    private SqlOtherStatement Other(string? words = null)
    {
        var first = Now;
        switch (first.Text.ToUpperInvariant())
        {
            case "PRAGMA" or "ATTACH" or "DETACH":
                Clue(first.Text.ToUpperInvariant(), SqlDialect.Sqlite);
                break;
            case "SHOW" or "DESCRIBE" or "USE" or "LOCK" or "UNLOCK" or "SOURCE":
                Clue(first.Text.ToUpperInvariant(), first.Is("USE") ? [SqlDialect.MySql, SqlDialect.SqlServer] : first.Is("SHOW") ? [SqlDialect.MySql, SqlDialect.PostgreSql] : [SqlDialect.MySql]);
                break;
            case "EXEC" or "PRINT" or "WHILE" or "RAISERROR" or "THROW" or "IF":
                Clue(first.Text.ToUpperInvariant(), SqlDialect.SqlServer);
                break;
            case "DECLARE":
                Clue("DECLARE", Ahead().Kind == SqlTokenKind.Parameter ? [SqlDialect.SqlServer] : [SqlDialect.Oracle, SqlDialect.PostgreSql, SqlDialect.MySql]);
                break;
            case "PROMPT" or "SPOOL" or "COLUMN" or "ACCEPT" or "WHENEVER" or "CONNECT" or "EXIT" or "QUIT" or "DEFINE" or "UNDEFINE":
                Clue(first.Text.ToUpperInvariant(), SqlDialect.Oracle);
                break;
            case "COPY" or "LISTEN" or "NOTIFY" or "DO":
                Clue(first.Text.ToUpperInvariant(), SqlDialect.PostgreSql);
                break;
            case "GRANT" or "REVOKE" or "TRUNCATE" or "MERGE" or "CALL" or "COMMENT" or "SET":
                Clue(first.Text.ToUpperInvariant(), SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.SqlServer, SqlDialect.Oracle);
                break;
            case "BEGIN" or "COMMIT" or "ROLLBACK" or "SAVEPOINT" or "RELEASE" or "END" or "START" or "ANALYZE" or "EXPLAIN" or "VACUUM" or "REINDEX" or "ALTER" or "CREATE" or "DROP" or "EXECUTE" or "PREPARE" or
                "DEALLOCATE" or "ABORT" or "RESET" or "CLUSTER" or "CHECKPOINT" or "DISCARD" or "LOAD" or "REFRESH" or "REASSIGN" or "SECURITY" or "IMPORT" or "FETCH" or "MOVE" or "CLOSE" or "OPEN" or "TABLE" or
                "UNLISTEN" or "DENY" or "HANDLER" or "OPTIMIZE" or "RENAME" or "DESC" or "FLUSH" or "KILL" or "RETURN" or "BACKUP" or "RESTORE" or "DBCC" or "BULK" or "PURGE" or "AUDIT" or "FLASHBACK" or "SIGNAL" or
                "DELIMITER" or "WAIT":
                break;
            default:
                // SELCT name FROM marks: no database has a statement that starts so.
                throw new CannotRead(first, "a statement");
        }

        return PassedOver(first, words);
    }

    private SqlOtherStatement PassedOver(SqlToken first, string? words)
    {
        var start = _at;
        var open = 0;
        while (Now.Kind is not (SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine))
        {
            if (Now.Kind == SqlTokenKind.Unclosed) throw new CannotRead(Now, null);
            if (_dialect == SqlDialect.SqlServer && open == 0 && _at > start && Now.Kind == SqlTokenKind.Word && StartsAStatement.Contains(Now.Text) && !Before.Is("FOR") && !Before.Is("AS") &&
                Now.Start > 0 && StartsItsLine(Now)) break;
            if (Now.IsSign("(")) open++;
            if (Now.IsSign(")")) open--;
            _at++;
        }

        var named = words ?? string.Join(' ', _tokens.Skip(start).Take(Math.Min(3, _at - start)).TakeWhile(token => token.Kind == SqlTokenKind.Word).Select(token => token.Text.ToUpperInvariant()));
        return new SqlOtherStatement(first.Span.To(Before.Span), named);
    }

    private bool StartsItsLine(SqlToken token) =>
        _text.AsSpan(_text.LastIndexOf('\n', token.Start - 1) + 1, token.Start - _text.LastIndexOf('\n', token.Start - 1) - 1).IsWhiteSpace();

    /// <summary>A function or a procedure, whose own statements are in the language its database has for them, passed over to where it ends.</summary>
    private SqlOtherStatement Routine(string words, params SqlDialect[] of)
    {
        var first = Now;
        Clue(words, of);
        var blocks = 0;
        while (Now.Kind != SqlTokenKind.End)
        {
            if (Now.Kind == SqlTokenKind.ClientLine && Now.Text is ['/'] or ['G' or 'g', 'O' or 'o', ..]) break;
            if (Now.Kind == SqlTokenKind.Word)
            {
                if (Now.Is("BEGIN") || Now.Is("CASE") || Now.Is("LOOP") && !Before.Is("END") || Now.Is("IF") && !Before.Is("END") && !Ahead().Is("EXISTS") && !Ahead().Is("NOT") && blocks > 0) blocks++;
                else if (Now.Is("END")) blocks--;
            }

            // MySQL ends one at what DELIMITER named; the others at a ; no block is open around.
            if (Now.Kind == SqlTokenKind.StatementEnd && (Now.Text != ";" || blocks <= 0 && _dialect is not (SqlDialect.Oracle or SqlDialect.SqlServer))) break;
            _at++;
        }

        return new SqlOtherStatement(first.Span.To(Before.Span), words);
    }

    // ---- Queries ----

    private static bool IsAQuerysFirstWord(SqlToken token) => token.Is("SELECT") || token.Is("WITH") || token.Is("VALUES");

    private bool StartsAQuery()
    {
        if (IsAQuerysFirstWord(Now)) return !(Now.Is("VALUES") && _dialect == SqlDialect.MySql && Ahead().IsSign("(") && _isAnArgument);
        if (Now.Is("TABLE") && _dialect is SqlDialect.PostgreSql or SqlDialect.MySql) return true;
        if (!Now.IsSign("(")) return false;

        var ahead = 1;
        while (Ahead(ahead).IsSign("(")) ahead++;
        return IsAQuerysFirstWord(Ahead(ahead));
    }

    private SqlQueryStatement QueryStatement(IReadOnlyList<SqlCommonTable> with)
    {
        var start = Now.Span;
        var query = Query(with);
        return new SqlQueryStatement(start.To(Before.Span), query);
    }

    private SqlStatement AfterWith()
    {
        var first = Now.Span;
        var (with, recursive) = With();
        SqlStatement statement = Now.Text.ToUpperInvariant() switch
        {
            "INSERT" or "REPLACE" => Insert(with),
            "UPDATE" => Update(with),
            "DELETE" => Delete(with),
            "MERGE" => Other("MERGE"),
            _ => QueryStatement(with),
        };
        if (statement is SqlQueryStatement read) return read with { Span = first.To(Before.Span), Query = read.Query with { Recursive = recursive } };
        return statement with { Span = first.To(Before.Span) };
    }

    private (IReadOnlyList<SqlCommonTable> Tables, bool Recursive) With()
    {
        ExpectWord("WITH");
        var recursive = TakeWord("RECURSIVE");
        var tables = new List<SqlCommonTable>();
        do
        {
            var name = NameToken("the name of what the brackets hold");
            var columns = Now.IsSign("(") ? NamesInBrackets() : [];
            ExpectWord("AS");
            if (TakeWord("NOT")) ExpectWord("MATERIALIZED");
            else TakeWord("MATERIALIZED");
            ExpectSign("(");
            SqlNode body = Now.Text.ToUpperInvariant() switch
            {
                "INSERT" => Insert([]),
                "UPDATE" => Update([]),
                "DELETE" => Delete([]),
                "MERGE" => MergeInside(),
                _ => Query(),
            };
            ExpectSign(")");
            SearchOrCycle();
            tables.Add(new SqlCommonTable(name.Span.To(Before.Span), name.Text, columns, body));
        }
        while (TakeSign(","));
        return (tables, recursive);
    }

    private SqlOtherStatement MergeInside()
    {
        var first = Now;
        for (var open = 0; !(open == 0 && Now.IsSign(")")); _at++)
        {
            if (Now.Kind is SqlTokenKind.End or SqlTokenKind.StatementEnd) throw new CannotRead(Now, "a closing bracket");
            if (Now.IsSign("(")) open++;
            if (Now.IsSign(")")) open--;
        }

        return new SqlOtherStatement(first.Span.To(Before.Span), "MERGE");
    }

    /// <summary>PostgreSQL's SEARCH DEPTH FIRST BY id SET place and CYCLE id SET seen USING path, after a recursive table.</summary>
    private void SearchOrCycle()
    {
        if (Now.Is("SEARCH") && (Ahead().Is("DEPTH") || Ahead().Is("BREADTH")))
        {
            Clue("SEARCH", SqlDialect.PostgreSql, SqlDialect.Oracle);
            Take();
            Take();
            ExpectWord("FIRST");
            ExpectWord("BY");
            Names();
            ExpectWord("SET");
            TakeName("the name of a column");
        }

        if (!Now.Is("CYCLE")) return;
        Clue("CYCLE", SqlDialect.PostgreSql, SqlDialect.Oracle);
        Take();
        Names();
        ExpectWord("SET");
        TakeName("the name of a column");
        if (TakeWord("TO"))
        {
            Expression(Holds.OtherSigns);
            ExpectWord("DEFAULT");
            Expression(Holds.OtherSigns);
        }

        if (TakeWord("USING")) TakeName("the name of a column");
    }

    private void Names()
    {
        do TakeName("the name of a column");
        while (TakeSign(","));
    }

    private SqlQuery Query(IReadOnlyList<SqlCommonTable>? with = null)
    {
        var start = Now.Span;
        var recursive = false;
        if (with is null)
        {
            with = [];
            if (Now.Is("WITH")) (with, recursive) = With();
        }

        var body = Compound();
        var order = TakeWords("ORDER", "BY") ? Orders() : [];
        if (Before.Is("SIBLINGS")) Clue("ORDER SIBLINGS BY", SqlDialect.Oracle);

        SqlExpr? limit = null, offset = null;
        for (var goesOn = true; goesOn;)
        {
            if (TakeWord("LIMIT"))
            {
                limit = TakeWord("ALL") ? null : Expression();
                if (TakeSign(","))
                {
                    Clue("LIMIT a, b", SqlDialect.MySql, SqlDialect.Sqlite);
                    offset = limit;
                    limit = Expression();
                }
            }
            else if (TakeWord("OFFSET"))
            {
                offset = Expression();
                if (Now.Is("ROWS") || Now.Is("ROW")) Take();
            }
            else if (TakeWord("FETCH"))
            {
                Clue("FETCH FIRST", SqlDialect.PostgreSql, SqlDialect.SqlServer, SqlDialect.Oracle);
                if (!TakeWord("FIRST")) ExpectWord("NEXT");
                limit = Now.Is("ROW") || Now.Is("ROWS") ? new SqlConstant(Now.Span, SqlConstantKind.Number, 1.0, "1") : Expression(Holds.Sum);
                TakeWord("PERCENT");
                if (!TakeWord("ROWS")) ExpectWord("ROW");
                if (!TakeWord("ONLY"))
                {
                    ExpectWord("WITH");
                    ExpectWord("TIES");
                }
            }
            else if (Now.Is("FOR") && (Ahead().Is("UPDATE") || Ahead().Is("SHARE") || Ahead().Is("NO") || Ahead().Is("KEY") || Ahead().Is("XML") || Ahead().Is("JSON") || Ahead().Is("READ")))
            {
                Clue($"FOR {Ahead().Text.ToUpperInvariant()}", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle, SqlDialect.SqlServer);
                while (!Now.IsSign(")") && Now.Kind is not (SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine or SqlTokenKind.Unclosed)) _at++;
            }
            else
            {
                goesOn = false;
            }
        }

        return new SqlQuery(start.To(Before.Span), with, recursive, body, order, limit, offset);
    }

    /// <summary>Selects with UNION, EXCEPT and INTERSECT between them. INTERSECT holds tighter than the others, except in SQLite, which takes them in turn.</summary>
    private SqlQueryBody Compound(bool onlyIntersect = false)
    {
        var left = onlyIntersect || _dialect is SqlDialect.Sqlite or SqlDialect.Any ? Body() : Compound(onlyIntersect: true);
        while (true)
        {
            var word = Now.Text.ToUpperInvariant();
            if (Now.Kind != SqlTokenKind.Word || word is not ("UNION" or "INTERSECT" or "EXCEPT" or "MINUS")) return left;
            if (onlyIntersect != (word == "INTERSECT") && _dialect is not (SqlDialect.Sqlite or SqlDialect.Any)) return left;

            if (word == "MINUS") Clue("MINUS", SqlDialect.Oracle);
            Take();
            var all = TakeWord("ALL");
            if (!all) TakeWord("DISTINCT");
            var right = onlyIntersect || _dialect is SqlDialect.Sqlite or SqlDialect.Any ? Body() : Compound(onlyIntersect: true);
            left = new SqlCompound(left.Span.To(right.Span), left, all ? $"{word} ALL" : word, right);
        }
    }

    private SqlQueryBody Body()
    {
        if (Now.IsSign("("))
        {
            var open = Take();
            var inner = Query();
            ExpectSign(")");
            return new SqlNested(open.Span.To(Before.Span), inner);
        }

        if (Now.Is("VALUES")) return Rows();
        if (Now.Is("TABLE") && _dialect is SqlDialect.PostgreSql or SqlDialect.MySql)
        {
            var word = Take();
            var table = Table();
            return new SqlSelect(word.Span.To(table.Span), false, [new SqlResult(table.Span, new SqlStar(table.Span, null), null, false)], table, null, [], null);
        }

        return Select();
    }

    private SqlRows Rows()
    {
        var opened = Take();
        var rows = new List<SqlRow>();
        do
        {
            // MySQL writes VALUES ROW(1, 2), ROW(3, 4) where the rows stand on their own.
            TakeWord("ROW");
            var start = Now.Span;
            ExpectSign("(");
            var items = Now.IsSign(")") ? [] : Expressions();
            ExpectSign(")");
            rows.Add(new SqlRow(start.To(Before.Span), items));
        }
        while (TakeSign(","));
        return new SqlRows(opened.Span.To(Before.Span), rows);
    }

    private SqlSelect Select()
    {
        var opened = Now.Span;
        ExpectWord("SELECT");
        var (distinct, distinctOn) = (TakeWord("DISTINCT"), new List<SqlExpr>());
        if (distinct && Now.Is("ON") && Ahead().IsSign("("))
        {
            Clue("DISTINCT ON", SqlDialect.PostgreSql);
            Take();
            Take();
            distinctOn = Expressions();
            ExpectSign(")");
        }

        if (!distinct) TakeWord("ALL");
        while (_dialect == SqlDialect.MySql && (Now.Is("SQL_CALC_FOUND_ROWS") || Now.Is("STRAIGHT_JOIN") || Now.Is("SQL_NO_CACHE") || Now.Is("HIGH_PRIORITY") || Now.Is("DISTINCTROW"))) Take();
        if (Now.Is("TOP") && (Ahead().Kind == SqlTokenKind.Number || Ahead().IsSign("(")) && _dialect is SqlDialect.SqlServer or SqlDialect.Any)
        {
            Clue("TOP", SqlDialect.SqlServer);
            Take();
            if (Now.IsSign("(")) SkipBrackets();
            else Take();
            TakeWord("PERCENT");
            TakeWords("WITH", "TIES");
        }

        // PostgreSQL takes a SELECT of nothing at all.
        var results = new List<SqlResult>();
        if (_dialect != SqlDialect.PostgreSql || !(Now.Is("FROM") || Now.Is("WHERE") || Now.Is("UNION") || Now.IsSign(")") || Now.Kind is SqlTokenKind.StatementEnd or SqlTokenKind.End))
        {
            do results.Add(Result());
            while (TakeSign(","));
        }

        if (TakeWord("INTO")) Into();
        var from = TakeWord("FROM") ? Sources() : null;
        var where = TakeWord("WHERE") ? Expression() : null;
        if (Now.Is("CONNECT") && Ahead().Is("BY") || Now.Is("START") && Ahead().Is("WITH")) ByItsParents();

        var (groups, groupSpan, hasSets) = (new List<SqlExpr>(), default(SqlSpan), false);
        if (Now.Is("GROUP"))
        {
            var word = Take();
            ExpectWord("BY");
            if (!TakeWord("DISTINCT")) TakeWord("ALL");
            (groups, hasSets) = Groups();
            groupSpan = word.Span.To(Before.Span);
        }

        if (TakeWords("WITH", "ROLLUP"))
        {
            Clue("WITH ROLLUP", SqlDialect.MySql, SqlDialect.SqlServer);
            hasSets = true;
        }

        var having = TakeWord("HAVING") ? Expression() : null;
        if (TakeWord("WINDOW"))
        {
            do
            {
                TakeName("the name of a window");
                ExpectWord("AS");
                WindowInBrackets(Before.Span);
            }
            while (TakeSign(","));
        }

        if (TakeWord("QUALIFY")) Expression();
        return new SqlSelect(opened.To(Before.Span), distinct, results, from, where, groups, having) { DistinctOn = distinctOn, GroupBySpan = groupSpan, HasGroupingSets = hasSets };
    }

    /// <summary>SELECT ... INTO kept FROM, which makes a table in SQL Server and PostgreSQL and fills variables in MySQL and Oracle.</summary>
    private void Into()
    {
        Clue("SELECT INTO", SqlDialect.SqlServer, SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle);
        if (!TakeWord("TEMPORARY") && !TakeWord("TEMP")) TakeWord("UNLOGGED");
        TakeWord("TABLE");
        do
        {
            if (Now.Kind == SqlTokenKind.Parameter) Take();
            else QualifiedName("the name of a table");
        }
        while (TakeSign(","));
    }

    private void ByItsParents()
    {
        Clue("CONNECT BY", SqlDialect.Oracle);
        while (TakeWords("START", "WITH") || TakeWords("CONNECT", "BY"))
        {
            TakeWord("NOCYCLE");
            Expression();
        }
    }

    private (List<SqlExpr> Groups, bool HasSets) Groups()
    {
        var (groups, hasSets) = (new List<SqlExpr>(), false);
        do
        {
            if (Now.Is("GROUPING") && Ahead().Is("SETS") || (Now.Is("ROLLUP") || Now.Is("CUBE")) && Ahead().IsSign("("))
            {
                Clue(Now.Text.ToUpperInvariant(), SqlDialect.PostgreSql, SqlDialect.SqlServer, SqlDialect.Oracle, SqlDialect.MySql);
                hasSets = true;
                if (Take().Is("GROUPING")) Take();
                SkipBrackets();
            }
            else if (Now.IsSign("(") && Ahead().IsSign(")"))
            {
                Take();
                Take();
            }
            else
            {
                groups.Add(Expression());
            }
        }
        while (TakeSign(","));
        return (groups, hasSets);
    }

    private SqlResult Result()
    {
        // total = price * 2 names a column in SQL Server, and is a question everywhere else.
        var named = _dialect == SqlDialect.SqlServer && Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name && !IsReserved(Now) && Ahead().IsSign("=") ? Take().Text : null;
        if (named is not null) Take();

        var value = Expression();
        if (value is SqlStar) return new SqlResult(value.Span, value, null, false);
        if (TakeWord("AS"))
        {
            // After AS, PostgreSQL takes any word for a name.
            var alias = Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name or SqlTokenKind.Text && (_dialect == SqlDialect.PostgreSql || !IsReserved(Now)) ? Take() : throw new CannotRead(Now, "a name for the column");
            return new SqlResult(value.Whole.To(alias.Span), value, alias.Text, true);
        }

        if (TakesAnAlias()) return new SqlResult(value.Whole.To(Now.Span), value, Take().Text, false);
        return new SqlResult(value.Span, value, named, named is not null);
    }

    private bool TakesAnAlias() => Now.Kind == SqlTokenKind.Name || Now.Kind == SqlTokenKind.Word && !GoesOn.Contains(Now.Text) ||
                                   Now.Kind == SqlTokenKind.Text && _dialect is SqlDialect.Sqlite or SqlDialect.Any or SqlDialect.MySql or SqlDialect.SqlServer && Now.Quote is '\'' or '"';

    // ---- Where the rows come from ----

    private SqlSource Sources()
    {
        var left = Joined();
        while (Now.IsSign(","))
        {
            var comma = Take();
            var right = Joined();
            left = new SqlJoin(left.Span.To(right.Span), left, right, SqlJoinKind.Comma, false, null, []) { WordSpan = comma.Span };
        }

        return left;
    }

    private SqlSource Joined()
    {
        var left = Source();
        while (JoinWord() is var (kind, natural, word))
        {
            var right = Source();

            // a JOIN b JOIN c ON ... ON ...: the second join is settled first.
            while (kind != SqlJoinKind.Cross && !natural && !Now.Is("ON") && !Now.Is("USING") && _dialect == SqlDialect.PostgreSql && JoinWord() is var (innerKind, innerNatural, innerWord))
            {
                right = Linked(right, Source(), innerKind, innerNatural, innerWord);
            }

            left = Linked(left, right, kind, natural, word);
        }

        return left;
    }

    private SqlJoin Linked(SqlSource left, SqlSource right, SqlJoinKind kind, bool natural, SqlSpan word)
    {
        SqlExpr? on = null;
        IReadOnlyList<string> shared = [];
        if (TakeWord("ON"))
        {
            on = Expression();
        }
        else if (TakeWord("USING"))
        {
            shared = NamesInBrackets();
            if (_dialect == SqlDialect.PostgreSql && TakeWord("AS")) TakeName("a name for what they share");
        }
        else if (!natural && kind != SqlJoinKind.Cross && _dialect is SqlDialect.PostgreSql or SqlDialect.SqlServer or SqlDialect.Oracle)
        {
            throw new CannotRead(Now, "ON");
        }

        return new SqlJoin(left.Span.To(Before.Span), left, right, kind, natural, on, shared) { WordSpan = word };
    }

    private (SqlJoinKind Kind, bool Natural, SqlSpan Word)? JoinWord()
    {
        var start = _at;
        var first = Now.Span;
        var natural = TakeWord("NATURAL");
        var kind = SqlJoinKind.Inner;
        if (TakeWord("LEFT")) kind = SqlJoinKind.Left;
        else if (TakeWord("RIGHT")) kind = SqlJoinKind.Right;
        else if (TakeWord("FULL")) kind = SqlJoinKind.Full;
        else if (TakeWord("CROSS")) kind = SqlJoinKind.Cross;
        else TakeWord("INNER");
        if (kind is SqlJoinKind.Left or SqlJoinKind.Right or SqlJoinKind.Full) TakeWord("OUTER");

        if (TakeWord("JOIN")) return (kind, natural, first.To(Before.Span));
        if (kind == SqlJoinKind.Inner && !natural && TakeWord("STRAIGHT_JOIN"))
        {
            Clue("STRAIGHT_JOIN", SqlDialect.MySql);
            return (kind, natural, first);
        }

        if ((kind == SqlJoinKind.Cross || Before.Is("OUTER")) && TakeWord("APPLY"))
        {
            Clue("APPLY", SqlDialect.SqlServer, SqlDialect.Oracle);
            return (SqlJoinKind.Cross, natural, first.To(Before.Span));
        }

        if (_at > start) throw new CannotRead(Now, "JOIN");
        return null;
    }

    private SqlSource Source()
    {
        var first = Now;
        if (TakeWord("LATERAL")) Clue("LATERAL", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle);
        if (Now.IsSign("("))
        {
            if (!StartsAQuery() || Now.IsSign("(") && Ahead().IsSign("(") && !QueryIsInside())
            {
                Take();
                var inside = Sources();
                ExpectSign(")");
                if (TakeWord("AS")) TakeName("a name for what the brackets hold");
                else if (_dialect == SqlDialect.PostgreSql && TakesAnAlias()) Take();
                return inside;
            }

            Take();
            var query = Query();
            ExpectSign(")");
            var (alias, columns) = AliasWithColumns();
            return new SqlQuerySource(first.Span.To(Before.Span), query, alias, columns);
        }

        if (Now.Is("ROWS") && Ahead().Is("FROM") && _dialect == SqlDialect.PostgreSql)
        {
            Take();
            Take();
            SkipBrackets();
            TakeWords("WITH", "ORDINALITY");
            var (rowsAlias, rowsColumns) = AliasWithColumns();
            return new SqlFunctionSource(first.Span.To(Before.Span), new SqlCall(first.Span, "rows from", [], false, false), rowsAlias, rowsColumns);
        }

        if (Now.Is("ONLY") && _dialect == SqlDialect.PostgreSql)
        {
            Take();
            if (TakeSign("("))
            {
                var only = Table();
                ExpectSign(")");
                return only;
            }
        }

        if (IsACallOfAFunction()) return RowsOfAFunction(first);
        return Table();
    }

    /// <summary>Whether a name with brackets after it gives rows: json_each(tags). Not orders (id, total), which no FROM holds.</summary>
    private bool IsACallOfAFunction()
    {
        if (Now.Kind is not (SqlTokenKind.Word or SqlTokenKind.Name) || IsReserved(Now)) return false;
        var ahead = 1;
        while (Ahead(ahead).IsSign(".")) ahead += 2;
        return Ahead(ahead).IsSign("(");
    }

    private SqlFunctionSource RowsOfAFunction(SqlToken first)
    {
        var made = Expression(Holds.OneValue);
        var call = made as SqlCall ?? new SqlCall(made.Span, "", [made], false, false);
        if (TakeWords("WITH", "ORDINALITY")) Clue("WITH ORDINALITY", SqlDialect.PostgreSql);
        var (alias, columns) = AliasWithColumns();
        return new SqlFunctionSource(first.Span.To(Before.Span), call, alias, columns);
    }

    private (string? Alias, IReadOnlyList<string> Columns) AliasWithColumns()
    {
        string? alias = null;
        if (TakeWord("AS")) alias = Now.IsSign("(") ? null : TakeName("a name for what the brackets hold");
        else if (TakesAnAlias()) alias = Take().Text;
        if (!Now.IsSign("(")) return (alias, []);

        // AS t (id, name), or with a type after each in PostgreSQL: AS t (id int, name text).
        Take();
        var columns = new List<string>();
        do
        {
            columns.Add(TakeName("the name of a column"));
            if (!Now.IsSign(",") && !Now.IsSign(")")) TypeName();
            if (TakeWord("COLLATE")) QualifiedName("the name of a collation");
        }
        while (TakeSign(","));
        ExpectSign(")");
        return (alias, columns);
    }

    private (string? Schema, SqlToken Name) QualifiedName(string expected)
    {
        string? schema = null;
        var name = NameToken(expected);
        while (TakeSign("."))
        {
            schema = name.Text;
            if (Now.IsSign(".")) Take();
            name = Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name ? Take() : throw new CannotRead(Now, expected);
        }

        return (schema, name);
    }

    private SqlTable Table()
    {
        var start = Now.Span;
        if (Now.Kind == SqlTokenKind.Parameter && _dialect == SqlDialect.SqlServer)
        {
            var variable = Take();
            var given = TakeWord("AS") || TakesAnAlias() ? TakeName("a name for the table") : null;
            return new SqlTable(start.To(Before.Span), null, variable.Text, given) { NameSpan = variable.Span };
        }

        var (schema, name) = QualifiedName("the name of a table");
        if (TakeSign("*") && _dialect != SqlDialect.PostgreSql) throw new CannotRead(Before, null);
        if (TakeSign("@")) TakeName("the name of a link");
        if (Now.Is("PARTITION") && Ahead().IsSign("(")) SkipAWordAndBrackets();

        string? alias = null;
        if (TakeWord("AS")) alias = TakeName("a name for the table");
        else if (TakesAnAlias() && Now.Kind != SqlTokenKind.Text) alias = Take().Text;
        if (alias is not null && _dialect == SqlDialect.PostgreSql && Now.IsSign("(")) SkipBrackets();

        Hints();
        return new SqlTable(start.To(Before.Span), schema, name.Text, alias) { NameSpan = name.Span };
    }

    private void SkipAWordAndBrackets()
    {
        Take();
        SkipBrackets();
    }

    /// <summary>What is said to a database about how to read a table, which changes nothing of what is read.</summary>
    private void Hints()
    {
        if (TakeWords("INDEXED", "BY"))
        {
            Clue("INDEXED BY", SqlDialect.Sqlite);
            TakeName("the name of an index");
        }
        else if (Now.Is("NOT") && Ahead().Is("INDEXED"))
        {
            Clue("NOT INDEXED", SqlDialect.Sqlite);
            Take();
            Take();
        }
        else if (Now.Is("WITH") && Ahead().IsSign("(") && _dialect == SqlDialect.SqlServer)
        {
            SkipAWordAndBrackets();
        }
        else if (Now.Is("TABLESAMPLE"))
        {
            Clue("TABLESAMPLE", SqlDialect.PostgreSql, SqlDialect.SqlServer);
            Take();
            if (!Now.IsSign("(")) TakeName("a way to pick rows");
            SkipBrackets();
            if (TakeWord("REPEATABLE")) SkipBrackets();
        }

        while ((Now.Is("USE") || Now.Is("FORCE") || Now.Is("IGNORE")) && (Ahead().Is("INDEX") || Ahead().Is("KEY")))
        {
            Clue($"{Now.Text.ToUpperInvariant()} INDEX", SqlDialect.MySql);
            Take();
            Take();
            SkipBrackets();
        }
    }

    private List<string> NamesInBrackets()
    {
        ExpectSign("(");
        var names = new List<string>();
        do
        {
            names.Add(TakeName("the name of a column"));
            if (Now.IsSign("(")) SkipBrackets();
            if (!TakeWord("DESC")) TakeWord("ASC");
        }
        while (TakeSign(","));
        ExpectSign(")");
        return names;
    }
}
