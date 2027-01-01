namespace FixFinder.Core.Sql;

/// <summary>Statements that change what a database holds: its rows, and the tables, views, indexes and triggers themselves.</summary>
internal sealed partial class SqlParser
{
    // ---- Rows ----

    private SqlInsert Insert(IReadOnlyList<SqlCommonTable> with)
    {
        var first = Take();
        var goesOn = first.Is("REPLACE");
        if (TakeWord("OR"))
        {
            Clue("INSERT OR", SqlDialect.Sqlite);
            goesOn |= Now.Is("IGNORE") || Now.Is("REPLACE");
            Take();
        }

        if (Now.Is("IGNORE") || Now.Is("LOW_PRIORITY") || Now.Is("DELAYED") || Now.Is("HIGH_PRIORITY"))
        {
            Clue($"INSERT {Now.Text.ToUpperInvariant()}", SqlDialect.MySql);
            goesOn |= Now.Is("IGNORE");
            Take();
            if (TakeWord("IGNORE")) goesOn = true;
        }

        if (!TakeWord("INTO"))
        {
            if (_dialect is not (SqlDialect.MySql or SqlDialect.SqlServer)) throw new CannotRead(Now, "INTO");
        }

        var table = InsertedInto();
        var columns = Now.IsSign("(") && !IsAQuerysFirstWord(Ahead()) ? ColumnsPutInto() : [];
        if (TakeWord("OVERRIDING"))
        {
            Clue("OVERRIDING", SqlDialect.PostgreSql);
            Take();
            ExpectWord("VALUE");
        }

        Output();
        SqlQuery? source = null;
        var changes = new List<SqlColumnChange>();
        if (TakeWord("DEFAULT"))
        {
            ExpectWord("VALUES");
        }
        else if (Now.Is("SET") && _dialect is SqlDialect.MySql or SqlDialect.Any)
        {
            Clue("INSERT ... SET", SqlDialect.MySql);
            Take();
            changes = Changes();
            var items = changes.Select(change => change.Value).ToList();
            var span = changes[0].Span.To(changes[^1].Span);
            source = new SqlQuery(span, [], false, new SqlRows(span, [new SqlRow(span, items)]), [], null, null);
            columns = [.. changes.SelectMany(change => change.Columns)];
        }
        else if (Now.Is("VALUE") && Ahead().IsSign("(") && _dialect == SqlDialect.MySql)
        {
            var rows = Rows();
            source = new SqlQuery(rows.Span, [], false, rows, [], null, null);
        }
        else if (Now.Is("EXEC") || Now.Is("EXECUTE"))
        {
            Other();
        }
        else if (StartsAQuery())
        {
            source = Query();
        }
        else
        {
            throw new CannotRead(Now, "VALUES");
        }

        if (_dialect == SqlDialect.MySql && TakeWord("AS"))
        {
            TakeName("a name for the new row");
            if (Now.IsSign("(")) SkipBrackets();
        }

        var clash = new List<SqlColumnChange>();
        while (TakeWord("ON"))
        {
            goesOn = true;
            if (TakeWord("DUPLICATE"))
            {
                Clue("ON DUPLICATE KEY UPDATE", SqlDialect.MySql);
                ExpectWord("KEY");
                ExpectWord("UPDATE");
                clash.AddRange(Changes());
                continue;
            }

            ExpectWord("CONFLICT");
            Clue("ON CONFLICT", SqlDialect.Sqlite, SqlDialect.PostgreSql);
            if (TakeWord("ON"))
            {
                ExpectWord("CONSTRAINT");
                TakeName("the name of a rule");
            }
            else if (Now.IsSign("("))
            {
                SkipBrackets();
                if (TakeWord("WHERE")) Expression();
            }

            ExpectWord("DO");
            if (TakeWord("NOTHING")) continue;
            ExpectWord("UPDATE");
            ExpectWord("SET");
            clash.AddRange(Changes());
            if (TakeWord("WHERE")) Expression();
        }

        return new SqlInsert(first.Span, table, columns, source) { With = with, OnConflict = clash, GoesOnPastAClash = goesOn, Returning = Returned(), Span = first.Span.To(Before.Span) };
    }

    /// <summary>The table rows are put in. Its alias needs AS: the word after it is otherwise VALUES, or what goes wrong.</summary>
    private SqlTable InsertedInto()
    {
        var start = Now.Span;
        TakeWord("TABLE");
        if (Now.Kind == SqlTokenKind.Parameter && _dialect == SqlDialect.SqlServer) return new SqlTable(start, null, Take().Text, null) { NameSpan = start };

        var (schema, name) = QualifiedName("the name of a table");
        var alias = TakeWord("AS") ? TakeName("a name for the table") : null;
        if (alias is null && _dialect == SqlDialect.Oracle && Now.Kind == SqlTokenKind.Word && !GoesOn.Contains(Now.Text)) alias = Take().Text;
        return new SqlTable(start.To(Before.Span), schema, name.Text, alias) { NameSpan = name.Span };
    }

    private List<string> ColumnsPutInto()
    {
        ExpectSign("(");
        var names = new List<string>();
        if (_dialect == SqlDialect.MySql && TakeSign(")")) return names;
        do
        {
            names.Add(TakeName("the name of a column"));
            while (Now.IsSign("[") || Now.IsSign(".")) IntoAPart();
        }
        while (TakeSign(","));
        ExpectSign(")");
        return names;
    }

    /// <summary>PostgreSQL's INSERT INTO t (marks[1], place.x): a part of a column.</summary>
    private void IntoAPart()
    {
        if (TakeSign("."))
        {
            TakeName("the name of a field");
            return;
        }

        ExpectSign("[");
        while (!Now.IsSign("]"))
        {
            if (!TakeSign(":")) Expression();
        }

        ExpectSign("]");
    }

    private SqlUpdate Update(IReadOnlyList<SqlCommonTable> with)
    {
        var first = Take();
        if (TakeWord("OR")) Take();
        while (_dialect == SqlDialect.MySql && (TakeWord("LOW_PRIORITY") || TakeWord("IGNORE"))) { }
        if (_dialect == SqlDialect.SqlServer && Now.Is("TOP")) SkipAWordAndBrackets();
        if (_dialect == SqlDialect.PostgreSql) TakeWord("ONLY");

        var target = _dialect == SqlDialect.MySql ? Sources() : Table();
        NamedWithNoAs(target);
        ExpectWord("SET");
        var changes = Changes();
        Output();
        var from = TakeWord("FROM") ? Sources() : null;
        var where = Condition();
        var table = target as SqlTable ?? FirstTable(target);
        if (target is not SqlTable) from = target;
        var returning = Returned();
        OrderAndLimit();
        return new SqlUpdate(first.Span.To(Before.Span), table, changes, from, where) { With = with, Returning = returning };
    }

    private static SqlTable FirstTable(SqlSource source) => source switch
    {
        SqlTable table => table,
        SqlJoin join => FirstTable(join.Left),
        _ => new SqlTable(source.Span, null, "", null),
    };

    private List<SqlColumnChange> Changes()
    {
        var changes = new List<SqlColumnChange>();
        do
        {
            var start = Now.Span;
            List<string> columns;
            if (Now.IsSign("("))
            {
                columns = ColumnsPutInto();
            }
            else
            {
                columns = [Now.Kind == SqlTokenKind.Parameter && _dialect == SqlDialect.SqlServer ? Take().Text : QualifiedName("the name of a column").Name.Text];
                while (Now.IsSign("[") || Now.IsSign(".")) IntoAPart();
            }

            if (_dialect == SqlDialect.SqlServer && Now.Kind == SqlTokenKind.Sign && Now.Text is "+=" or "-=" or "*=" or "/=") Take();
            else if (_dialect != SqlDialect.MySql || !TakeSign(":=")) ExpectSign("=");
            var value = ExpressionOrQuery();
            changes.Add(new SqlColumnChange(start.To(value.Whole), columns, value));
        }
        while (TakeSign(","));
        return changes;
    }

    private SqlDelete Delete(IReadOnlyList<SqlCommonTable> with)
    {
        var first = Take();
        while (_dialect == SqlDialect.MySql && (TakeWord("LOW_PRIORITY") || TakeWord("QUICK") || TakeWord("IGNORE"))) { }
        if (_dialect == SqlDialect.SqlServer && Now.Is("TOP")) SkipAWordAndBrackets();

        // DELETE marks FROM marks JOIN ...: MySQL and SQL Server name the table first, and then where its rows are looked for.
        SqlTable? named = null;
        if (!TakeWord("FROM"))
        {
            if (_dialect is not (SqlDialect.MySql or SqlDialect.SqlServer or SqlDialect.Oracle)) throw new CannotRead(Now, "FROM");
            named = Table();
            while (TakeSign(",")) Table();
            Output();
            if (!TakeWord("FROM")) return new SqlDelete(first.Span, named, null, Condition()) { With = with, Returning = Returned(), Span = first.Span.To(Before.Span) };
        }

        if (_dialect == SqlDialect.PostgreSql) TakeWord("ONLY");
        var source = named is null && _dialect is not SqlDialect.MySql ? Table() : Sources();
        if (named is null) NamedWithNoAs(source);
        Output();
        var more = TakeWord("USING") || _dialect == SqlDialect.SqlServer && TakeWord("FROM") ? Sources() : null;
        if (more is not null) Clue("DELETE ... USING", SqlDialect.PostgreSql, SqlDialect.MySql);
        var where = Condition();
        var returning = Returned();
        OrderAndLimit();
        return new SqlDelete(first.Span.To(Before.Span), named ?? FirstTable(source), more ?? (source is SqlTable ? null : source), where) { With = with, Returning = returning };
    }

    /// <summary>UPDATE facilities f SET: SQLite wants the word AS there, though it does not in a query.</summary>
    private void NamedWithNoAs(SqlSource changed)
    {
        if (changed is SqlTable { Alias: { } alias } table && !SqlLexer.Read(Written(table.Span), _dialect).Any(token => token.Is("AS")))
            _clues.Add(new SqlClue($"{alias}, a name for {table.Name} with no AS,", [SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle], table.Span.Start));
    }

    private SqlExpr? Condition()
    {
        if (!TakeWord("WHERE")) return null;
        if (!Now.Is("CURRENT") || !Ahead().Is("OF")) return Expression();

        // WHERE CURRENT OF reader: the row a cursor is at.
        var first = Take();
        Take();
        TakeName("the name of a cursor");
        return new SqlConstant(first.Span.To(Before.Span), SqlConstantKind.Other, null, Written(first.Span.To(Before.Span)));
    }

    /// <summary>MySQL, and SQLite where it was built to, take an order and a number of rows after UPDATE and DELETE.</summary>
    private void OrderAndLimit()
    {
        if (TakeWords("ORDER", "BY")) Orders();
        if (TakeWord("LIMIT")) Expression();
    }

    private List<SqlResult> Returned()
    {
        if (!TakeWord("RETURNING")) return [];
        Clue("RETURNING", SqlDialect.Sqlite, SqlDialect.PostgreSql, SqlDialect.Oracle);
        var results = new List<SqlResult>();
        if (Now.Is("WITH") && Ahead().IsSign("(")) SkipAWordAndBrackets();
        do results.Add(Result());
        while (TakeSign(","));
        if (TakeWord("INTO")) Into();
        return results;
    }

    private void Output()
    {
        if (_dialect != SqlDialect.SqlServer || !TakeWord("OUTPUT")) return;
        do Result();
        while (TakeSign(","));
        if (TakeWord("INTO"))
        {
            Table();
            if (Now.IsSign("(")) SkipBrackets();
        }
    }

    // ---- Tables ----

    private SqlStatement Create()
    {
        var first = Now;
        var ahead = 1;
        if (Ahead(ahead).Is("OR") && Ahead(ahead + 1).Is("REPLACE") || Ahead(ahead).Is("OR") && Ahead(ahead + 1).Is("ALTER")) ahead += 2;
        while (Ahead(ahead).Is("GLOBAL") || Ahead(ahead).Is("LOCAL") || Ahead(ahead).Is("TEMP") || Ahead(ahead).Is("TEMPORARY") || Ahead(ahead).Is("UNLOGGED") || Ahead(ahead).Is("FORCE") || Ahead(ahead).Is("PRIVATE") ||
               Ahead(ahead).Is("EDITIONABLE") || Ahead(ahead).Is("RECURSIVE")) ahead++;

        // CREATE DEFINER=`root`@`localhost` FUNCTION ... and CREATE ALGORITHM=UNDEFINED VIEW ... are MySQL's.
        if (Ahead(ahead).Is("DEFINER") || Ahead(ahead).Is("ALGORITHM"))
        {
            while (!(Ahead(ahead).Is("PROCEDURE") || Ahead(ahead).Is("FUNCTION") || Ahead(ahead).Is("TRIGGER") || Ahead(ahead).Is("VIEW") || Ahead(ahead).Is("EVENT")))
            {
                if (Ahead(ahead).Kind is SqlTokenKind.End or SqlTokenKind.StatementEnd) throw new CannotRead(Ahead(ahead), "PROCEDURE, FUNCTION, TRIGGER or VIEW");
                ahead++;
            }

            Clue(Ahead(1).Text.ToUpperInvariant(), SqlDialect.MySql);
        }

        switch (Ahead(ahead).Text.ToUpperInvariant())
        {
            case "TABLE":
                _at += ahead + 1;
                return CreateTable(first);
            case "VIEW":
                _at += ahead + 1;
                return CreateView(first);
            case "UNIQUE" or "INDEX" or "CLUSTERED" or "NONCLUSTERED":
                _at += ahead;
                return CreateIndex(first);
            case "TRIGGER" or "CONSTRAINT":
                return CreateTrigger(first, ahead);
            case "PROCEDURE" or "PROC":
                return Routine("CREATE PROCEDURE", SqlDialect.MySql, SqlDialect.PostgreSql, SqlDialect.SqlServer, SqlDialect.Oracle);
            case "FUNCTION":
                return Routine("CREATE FUNCTION", SqlDialect.MySql, SqlDialect.PostgreSql, SqlDialect.SqlServer, SqlDialect.Oracle);
            case "PACKAGE":
                return Routine("CREATE PACKAGE", SqlDialect.Oracle);
            case "EVENT" when Ahead(ahead + 1).Is("TRIGGER") is false:
                return Routine("CREATE EVENT", SqlDialect.MySql);
            case "VIRTUAL":
                Clue("CREATE VIRTUAL TABLE", SqlDialect.Sqlite);
                return Other();
            case "MATERIALIZED" or "EXTENSION" or "AGGREGATE" or "OPERATOR" or "RULE" or "CAST" or "COLLATION" or "CONVERSION" or "PUBLICATION" or "SUBSCRIPTION" or "POLICY" or "TEXT" or "SERVER" or "FOREIGN" or
                "TRANSFORM" or "ACCESS" or "STATISTICS" or "LANGUAGE" or "EVENT" or "TRUSTED" or "PROCEDURAL":
                Clue($"CREATE {Ahead(ahead).Text.ToUpperInvariant()}", SqlDialect.PostgreSql, SqlDialect.Oracle);
                return Other();
            case "DATABASE" or "SCHEMA" or "USER" or "ROLE" or "SEQUENCE" or "TYPE" or "DOMAIN" or "GROUP" or "TABLESPACE" or "SYNONYM" or "LOGIN" or "PUBLIC" or "DIRECTORY" or "FULLTEXT" or "SPATIAL" or "BITMAP" or
                "ASSEMBLY" or "DEFAULT" or "XML" or "PARTITION":
                Clue($"CREATE {Ahead(ahead).Text.ToUpperInvariant()}", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.SqlServer, SqlDialect.Oracle);
                return Other();
            default:
                throw new CannotRead(Ahead(ahead), "TABLE, VIEW, INDEX or TRIGGER");
        }
    }

    private bool IfNotExists()
    {
        if (!Now.Is("IF") || !Ahead().Is("NOT")) return false;
        Take();
        Take();
        ExpectWord("EXISTS");
        return true;
    }

    private SqlStatement CreateTable(SqlToken first)
    {
        var ifNotExists = IfNotExists();
        var (_, name) = QualifiedName("the name of the table");
        var columns = new List<SqlColumnMade>();
        var rules = new List<SqlRule>();
        SqlQuery? made = null;

        if (Now.Is("PARTITION") && Ahead().Is("OF") || Now.Is("OF") || Now.Is("LIKE"))
        {
            // A table that takes its columns from another: what they are is not written here.
            Clue($"CREATE TABLE ... {Now.Text.ToUpperInvariant()}", Now.Is("LIKE") ? [SqlDialect.MySql] : [SqlDialect.PostgreSql]);
            return PassedOver(first, $"CREATE TABLE {name.Text}");
        }

        if (Now.IsSign("(") && !IsAQuerysFirstWord(Ahead()))
        {
            Take();
            if (_dialect == SqlDialect.PostgreSql && Now.IsSign(")")) Take();
            else
            {
                do TableItem(columns, rules);
                while (TakeSign(",") && !(_dialect == SqlDialect.SqlServer && Now.IsSign(")")));
                ExpectSign(")");
            }
        }

        var isStrict = TableOptions();
        if (TakeWord("AS") || Now.Is("SELECT") || Now.IsSign("(") && IsAQuerysFirstWord(Ahead()))
        {
            if (Now.Is("EXECUTE")) return Other();
            made = Query();
            if (TakeWord("WITH"))
            {
                TakeWord("NO");
                ExpectWord("DATA");
            }
        }

        if (columns.Count == 0 && made is null && _dialect != SqlDialect.PostgreSql) throw new CannotRead(Now, "a bracket, and then the columns");
        return new SqlCreateTable(first.Span.To(Before.Span), name.Text, columns, rules, made, ifNotExists) { NameSpan = name.Span, IsStrict = isStrict };
    }

    /// <summary>What may follow a table's columns. Gives whether SQLite's STRICT is there.</summary>
    private bool TableOptions()
    {
        var isStrict = false;
        while (Now.Kind is not (SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine) && !Now.Is("AS") && !Now.Is("SELECT") && !(Now.IsSign("(") && IsAQuerysFirstWord(Ahead())))
        {
            if (TakeWord("STRICT"))
            {
                Clue("STRICT", SqlDialect.Sqlite);
                isStrict = true;
                TakeSign(",");
            }
            else if (TakeWords("WITHOUT", "ROWID"))
            {
                Clue("WITHOUT ROWID", SqlDialect.Sqlite);
                TakeSign(",");
            }
            else if (Now.Is("ENGINE") || Now.Is("AUTO_INCREMENT") || Now.Is("CHARSET") || Now.Is("CHARACTER") || Now.Is("COMMENT") || Now.Is("COLLATE") || Now.Is("ROW_FORMAT") || Now.Is("DEFAULT") || Now.Is("PACK_KEYS") ||
                     Now.Is("KEY_BLOCK_SIZE") || Now.Is("CHECKSUM") || Now.Is("MAX_ROWS") || Now.Is("AVG_ROW_LENGTH") || Now.Is("MIN_ROWS") || Now.Is("DATA") || Now.Is("STATS_PERSISTENT"))
            {
                Clue(Now.Text.ToUpperInvariant(), SqlDialect.MySql);
                if (TakeWord("DEFAULT") && !Now.Is("CHARSET") && !Now.Is("CHARACTER") && !Now.Is("COLLATE")) throw new CannotRead(Now, "CHARSET");
                if (Take().Is("CHARACTER")) ExpectWord("SET");
                TakeSign("=");
                Take();
                TakeSign(",");
            }
            else if (Now.Is("INHERITS") || Now.Is("PARTITION") || Now.Is("WITH") || Now.Is("TABLESPACE") || Now.Is("USING") || Now.Is("ON") || Now.Is("WITHOUT") || Now.Is("TEXTIMAGE_ON") || Now.Is("STORAGE") ||
                     Now.Is("PCTFREE") || Now.Is("LOGGING") || Now.Is("ORGANIZATION") || Now.Is("SEGMENT") || Now.Is("SERVER"))
            {
                Clue(Now.Text.ToUpperInvariant(), SqlDialect.PostgreSql, SqlDialect.SqlServer, SqlDialect.Oracle, SqlDialect.MySql);
                Take();
                while (Now.Kind is not (SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine) && !Now.Is("AS"))
                {
                    if (Now.IsSign("(")) SkipBrackets();
                    else if (_dialect == SqlDialect.SqlServer && StartsAStatement.Contains(Now.Text)) break;
                    else Take();
                }
            }
            else
            {
                break;
            }
        }

        return isStrict;
    }

    private void TableItem(List<SqlColumnMade> columns, List<SqlRule> rules)
    {
        var start = Now.Span;
        if (Now.Is("LIKE") && _dialect is SqlDialect.PostgreSql or SqlDialect.Any)
        {
            Clue("LIKE", SqlDialect.PostgreSql);
            Take();
            QualifiedName("the name of a table");
            while (TakeWord("INCLUDING") || TakeWord("EXCLUDING")) Take();
            return;
        }

        if (TakeWord("CONSTRAINT") && !IsARule(Now)) TakeName("the name of a rule");
        if (!IsARule(Now))
        {
            columns.Add(Column());
            return;
        }

        rules.AddRange(Rule(start));
    }

    private bool IsARule(SqlToken token)
    {
        if (token.Is("PRIMARY") || token.Is("FOREIGN") && Ahead().Is("KEY")) return true;
        if (token.Is("UNIQUE") || token.Is("CHECK") || token.Is("EXCLUDE") && _dialect == SqlDialect.PostgreSql) return true;
        if (token.Is("NOT") && Ahead().Is("NULL")) return true;
        if (_dialect is not (SqlDialect.MySql or SqlDialect.Any) || !(token.Is("KEY") || token.Is("INDEX") || token.Is("FULLTEXT") || token.Is("SPATIAL"))) return false;
        return Ahead().IsSign("(") || Ahead(2).IsSign("(") && !IsAType(Ahead().Text) || Ahead().Is("KEY") || Ahead().Is("INDEX");
    }

    private static bool IsAType(string word) => word.ToUpperInvariant() is "VARCHAR" or "CHAR" or "DECIMAL" or "NUMERIC" or "INT" or "INTEGER" or "TEXT" or "NVARCHAR" or "VARCHAR2" or "NUMBER" or "FLOAT" or "BIGINT";

    private IEnumerable<SqlRule> Rule(SqlSpan start)
    {
        if (TakeWord("PRIMARY"))
        {
            ExpectWord("KEY");
            if (Now.Is("CLUSTERED") || Now.Is("NONCLUSTERED")) Take();
            if (Now.Is("USING")) UsingAMethod();
            var columns = KeyColumns();
            AfterAKey();
            return [new SqlRule(start.To(Before.Span), SqlRuleKind.PrimaryKey, columns, null, null)];
        }

        if (TakeWord("UNIQUE"))
        {
            if (Now.Is("CLUSTERED") || Now.Is("NONCLUSTERED") || Now.Is("KEY") || Now.Is("INDEX")) Take();
            if (TakeWord("NULLS"))
            {
                TakeWord("NOT");
                ExpectWord("DISTINCT");
            }

            if (!Now.IsSign("(")) TakeName("the name of a rule");
            var columns = KeyColumns();
            AfterAKey();
            return [new SqlRule(start.To(Before.Span), SqlRuleKind.Unique, columns, null, null)];
        }

        if (TakeWord("FOREIGN"))
        {
            ExpectWord("KEY");
            if (!Now.IsSign("(")) TakeName("the name of a rule");
            var columns = NamesInBrackets();
            var refers = Reference();
            return [new SqlRule(start.To(Before.Span), SqlRuleKind.ForeignKey, columns, refers, null)];
        }

        if (TakeWord("CHECK"))
        {
            TakeWords("NOT", "FOR");
            ExpectSign("(");
            var check = Expression();
            ExpectSign(")");
            AfterARule();
            return [new SqlRule(start.To(Before.Span), SqlRuleKind.Check, [], null, check)];
        }

        if (TakeWords("NOT", "NULL"))
        {
            TakeName("the name of a column");
            AfterARule();
            return [];
        }

        if (Now.Is("EXCLUDE"))
        {
            Take();
            if (Now.Is("USING")) UsingAMethod();
            SkipBrackets();
            AfterAKey();
            return [];
        }

        // MySQL's KEY name (columns): an index, which rules nothing.
        Clue(Now.Text.ToUpperInvariant(), SqlDialect.MySql);
        while (!Now.IsSign("("))
        {
            if (Now.Kind is not (SqlTokenKind.Word or SqlTokenKind.Name)) throw new CannotRead(Now, "a bracket, and then the columns");
            Take();
        }

        SkipBrackets();
        AfterAKey();
        return [];
    }

    private void UsingAMethod()
    {
        Take();
        TakeName("the name of a kind of index");
    }

    private List<string> KeyColumns()
    {
        ExpectSign("(", "a bracket, and then the columns");
        var names = new List<string>();
        do
        {
            names.Add(TakeName("the name of a column"));
            if (Now.IsSign("(")) SkipBrackets();
            if (TakeWord("COLLATE")) TakeName("the name of a collation");
            if (!TakeWord("DESC") && !TakeWord("ASC")) TakeWords("WITHOUT", "OVERLAPS");
            TakeWord("AUTOINCREMENT");
        }
        while (TakeSign(","));
        ExpectSign(")");
        return names;
    }

    private void AfterAKey()
    {
        while (true)
        {
            if (Now.Is("USING")) UsingAMethod();
            if (Now.Is("USING") || Now.Is("INCLUDE") || Now.Is("WITH") || Now.Is("WHERE"))
            {
                if (Now.Is("USING")) Take();
                Take();
                if (Before.Is("WHERE") || Now.IsSign("(")) SkipBrackets();
            }
            else if (TakeWord("TABLESPACE") || TakeWord("COMMENT"))
            {
                Take();
            }
            else if (Now.Is("ON") && _dialect == SqlDialect.SqlServer)
            {
                Take();
                Take();
            }
            else
            {
                break;
            }
        }

        AfterARule();
    }

    private void AfterARule()
    {
        while (true)
        {
            if (TakeWords("ON", "CONFLICT"))
            {
                Clue("ON CONFLICT", SqlDialect.Sqlite);
                Take();
            }
            else if (TakeWord("DEFERRABLE") || TakeWords("NOT", "DEFERRABLE") || TakeWords("NOT", "VALID") || TakeWords("NO", "INHERIT") || TakeWords("NOT", "ENFORCED") || TakeWord("ENFORCED") || TakeWord("ENABLE") ||
                     TakeWord("DISABLE") || TakeWord("NOVALIDATE"))
            {
            }
            else if (TakeWord("INITIALLY"))
            {
                Take();
            }
            else
            {
                return;
            }
        }
    }

    private SqlReference Reference()
    {
        var start = Now.Span;
        ExpectWord("REFERENCES");
        var (_, table) = QualifiedName("the name of a table");
        var columns = Now.IsSign("(") ? NamesInBrackets() : [];
        while (true)
        {
            if (TakeWord("MATCH"))
            {
                Take();
            }
            else if (Now.Is("ON") && (Ahead().Is("DELETE") || Ahead().Is("UPDATE")))
            {
                Take();
                Take();
                if (TakeWord("SET"))
                {
                    if (!TakeWord("NULL")) ExpectWord("DEFAULT");
                    if (Now.IsSign("(")) SkipBrackets();
                }
                else if (TakeWord("NO"))
                {
                    ExpectWord("ACTION");
                }
                else if (!TakeWord("CASCADE"))
                {
                    ExpectWord("RESTRICT");
                }
            }
            else
            {
                break;
            }
        }

        AfterARule();
        return new SqlReference(start.To(Before.Span), table.Text, columns);
    }

    private static readonly HashSet<string> EndsAType = new(StringComparer.OrdinalIgnoreCase)
    {
        "CONSTRAINT", "PRIMARY", "NOT", "NULL", "UNIQUE", "CHECK", "DEFAULT", "COLLATE", "REFERENCES", "GENERATED", "AS", "AUTO_INCREMENT", "AUTOINCREMENT", "IDENTITY", "COMMENT", "ON", "KEY", "STORAGE", "COMPRESSION",
        "FIRST", "AFTER", "DEFERRABLE", "INITIALLY", "STORED", "VIRTUAL", "ENABLE", "DISABLE", "INVISIBLE", "VISIBLE", "SPARSE", "ROWGUIDCOL", "OPTIONS", "USING", "FORMAT", "ENCODING", "WHERE",
    };

    private SqlColumnMade Column()
    {
        var name = NameToken("the name of a column");
        SqlType? type = null;
        if (Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name && !EndsAType.Contains(Now.Text) || Now.Is("SET") && Ahead().IsSign("(")) type = TypeName();

        var made = new SqlColumnMade(name.Span, name.Text, type);
        var isSerial = type?.Name is "SERIAL" or "BIGSERIAL" or "SMALLSERIAL" or "SERIAL4" or "SERIAL8" or "SERIAL2";
        if (isSerial) made = made with { IsGivenByTheDatabase = true, NotNull = true };
        while (ColumnRule(made) is { } ruled) made = ruled;
        return made with { Span = name.Span.To(Before.Span) };
    }

    /// <summary>A column with what its next rule says of it, or null where no rule stands.</summary>
    private SqlColumnMade? ColumnRule(SqlColumnMade made)
    {
        if (TakeWord("CONSTRAINT")) TakeName("the name of a rule");
        if (TakeWords("NOT", "NULL"))
        {
            AfterARule();
            return made with { NotNull = true };
        }

        if (TakeWord("NULL")) return made;
        if (TakeWord("PRIMARY"))
        {
            ExpectWord("KEY");
            if (!TakeWord("DESC") && !TakeWord("ASC") && !TakeWord("CLUSTERED")) TakeWord("NONCLUSTERED");
            AfterAKey();
            return made with { IsPrimaryKey = true };
        }

        if (TakeWord("UNIQUE"))
        {
            if (!TakeWord("KEY") && !TakeWord("CLUSTERED")) TakeWord("NONCLUSTERED");
            if (TakeWord("NULLS"))
            {
                TakeWord("NOT");
                ExpectWord("DISTINCT");
            }

            AfterAKey();
            return made with { IsUnique = true };
        }

        if (Now.Is("KEY") && _dialect == SqlDialect.MySql)
        {
            Take();
            return made with { IsUnique = true };
        }

        if (Now.Is("AUTO_INCREMENT") || Now.Is("AUTOINCREMENT"))
        {
            Clue(Now.Text.ToUpperInvariant(), Now.Is("AUTOINCREMENT") ? SqlDialect.Sqlite : SqlDialect.MySql);
            Take();
            return made with { IsGivenByTheDatabase = true };
        }

        if (Now.Is("IDENTITY"))
        {
            Clue("IDENTITY", SqlDialect.SqlServer);
            Take();
            if (Now.IsSign("(")) SkipBrackets();
            if (TakeWord("NOT"))
            {
                if (TakeWord("NULL")) made = made with { NotNull = true };
                else
                {
                    ExpectWord("FOR");
                    ExpectWord("REPLICATION");
                }
            }

            return made with { IsGivenByTheDatabase = true };
        }

        if (TakeWord("DEFAULT"))
        {
            return made with { Default = Expression(Holds.OtherSigns) };
        }

        if (TakeWord("CHECK"))
        {
            ExpectSign("(");
            var check = Expression();
            ExpectSign(")");
            AfterARule();
            return made with { Check = check };
        }

        if (Now.Is("REFERENCES")) return made with { References = Reference() };
        if (TakeWord("COLLATE"))
        {
            var (_, collation) = QualifiedName("the name of a collation");
            return made with { Collation = collation.Text };
        }

        if (TakeWord("GENERATED"))
        {
            if (!TakeWord("ALWAYS"))
            {
                ExpectWord("BY");
                ExpectWord("DEFAULT");
                TakeWords("ON", "NULL");
            }

            ExpectWord("AS");
            if (TakeWord("IDENTITY"))
            {
                Clue("GENERATED AS IDENTITY", SqlDialect.PostgreSql, SqlDialect.Oracle);
                if (Now.IsSign("(")) SkipBrackets();
                return made with { IsGivenByTheDatabase = true, NotNull = true };
            }

            return Worked(made);
        }

        if (Now.Is("AS") && Ahead().IsSign("("))
        {
            Take();
            return Worked(made);
        }

        if (TakeWords("ON", "UPDATE"))
        {
            Clue("ON UPDATE", SqlDialect.MySql);
            Expression(Holds.OtherSigns);
            return made;
        }

        if (Now.Is("COMMENT") && Ahead().Kind == SqlTokenKind.Text)
        {
            Clue("COMMENT", SqlDialect.MySql);
            Take();
            Take();
            return made;
        }

        if ((Now.Is("STORAGE") || Now.Is("COMPRESSION")) && _dialect == SqlDialect.PostgreSql)
        {
            Take();
            Take();
            return made;
        }

        if (Now.Is("USING") && Ahead().Is("INDEX"))
        {
            Take();
            Take();
            TakeWord("TABLESPACE");
            Take();
            return made;
        }

        if (Now.Is("DEFERRABLE") || Now.Is("INITIALLY") || Now.Is("NOT") && Ahead().Is("DEFERRABLE") || Now.Is("ENABLE") || Now.Is("DISABLE"))
        {
            AfterARule();
            return made;
        }

        if (Now.Is("INVISIBLE") || Now.Is("VISIBLE") || Now.Is("SPARSE") || Now.Is("ROWGUIDCOL"))
        {
            Take();
            return made;
        }

        return null;
    }

    private SqlColumnMade Worked(SqlColumnMade made)
    {
        ExpectSign("(");
        Expression();
        ExpectSign(")");
        if (!TakeWord("STORED") && !TakeWord("VIRTUAL")) TakeWord("PERSISTED");
        return made with { IsGivenByTheDatabase = true };
    }

    /// <summary>A type: INTEGER, VARCHAR(20), DOUBLE PRECISION, TIMESTAMP WITH TIME ZONE, INT UNSIGNED, ENUM('a', 'b'), INTEGER[].</summary>
    private SqlType TypeName()
    {
        var start = Now.Span;
        if (TakeWord("SETOF")) Clue("SETOF", SqlDialect.PostgreSql);
        if (Now.Kind is not (SqlTokenKind.Word or SqlTokenKind.Name or SqlTokenKind.Text)) throw new CannotRead(Now, "a type");

        var words = new List<string>();
        var sizes = new List<int>();
        words.Add(Take().Text.ToUpperInvariant());
        while (TakeSign("."))
        {
            words.Clear();
            words.Add(TakeName("the name of a type").ToUpperInvariant());
        }

        if (words[0] is "ENUM" or "SET" && Now.IsSign("("))
        {
            Clue(words[0], SqlDialect.MySql);
            SkipBrackets();
        }

        if (TakeSign("%"))
        {
            Take();
            return new SqlType(start.To(Before.Span), words[0], []);
        }

        while (true)
        {
            if (Now.IsSign("(") && sizes.Count == 0 && words[0] is not ("ENUM" or "SET"))
            {
                sizes = Sizes();
            }
            else if (Now.Kind == SqlTokenKind.Word && !EndsAType.Contains(Now.Text) && !GoesOn.Contains(Now.Text) && (GoesOnWithAType(words) || _dialect is SqlDialect.Any or SqlDialect.Sqlite && sizes.Count == 0))
            {
                words.Add(Take().Text.ToUpperInvariant());
            }
            else if ((Now.Is("WITH") || Now.Is("WITHOUT")) && (Ahead().Is("TIME") || Ahead().Is("LOCAL") || Ahead().Is("TIMEZONE")))
            {
                words.Add(Take().Text.ToUpperInvariant());
                while (Now.Is("TIME") || Now.Is("LOCAL") || Now.Is("ZONE")) words.Add(Take().Text.ToUpperInvariant());
            }
            else if (Now.Is("CHARACTER") && Ahead().Is("SET"))
            {
                Take();
                Take();
                Take();
            }
            else
            {
                break;
            }
        }

        while (Now.IsSign("[") && _dialect is SqlDialect.PostgreSql or SqlDialect.Any || Now.Is("ARRAY") && _dialect == SqlDialect.PostgreSql)
        {
            Clue("[]", SqlDialect.PostgreSql);
            words[^1] += "[]";
            if (TakeWord("ARRAY") && !Now.IsSign("[")) break;
            ExpectSign("[");
            if (Now.Kind == SqlTokenKind.Number) Take();
            ExpectSign("]");
        }

        ClueOfAType(words);
        return new SqlType(start.To(Before.Span), string.Join(' ', words), sizes);
    }

    /// <summary>Whether the next word is more of the type. SQLite takes any words for a type's, as in id INTEGER name TEXT with its comma left out.</summary>
    private bool GoesOnWithAType(List<string> words) => Now.Text.ToUpperInvariant() switch
    {
        "PRECISION" => words[^1] == "DOUBLE",
        "VARYING" => words[^1] is "CHARACTER" or "CHAR" or "BIT" or "NCHAR",
        "LARGE" => words[^1] is "CHARACTER" or "CHAR" or "BINARY" or "NATIONAL",
        "OBJECT" => words[^1] == "LARGE",
        "CHARACTER" or "CHAR" or "VARCHAR" => words[^1] == "NATIONAL",
        "UNSIGNED" or "SIGNED" or "ZEROFILL" => true,
        "YEAR" or "MONTH" or "DAY" or "HOUR" or "MINUTE" or "SECOND" or "TO" => words[0] == "INTERVAL",
        "RAW" => words[^1] == "LONG",
        "INTEGER" or "INT" => words[^1] is "SIGNED" or "UNSIGNED" or "BIG" or "LONG",
        "BIG" => words[^1] == "UNSIGNED",
        "VARBINARY" => words[^1] == "LONG",
        "BINARY" => _dialect == SqlDialect.MySql,
        _ => _dialect == SqlDialect.Sqlite,
    };

    private void ClueOfAType(List<string> words)
    {
        SqlDialect[]? of = words[0] switch
        {
            "SERIAL" or "BIGSERIAL" or "SMALLSERIAL" or "TIMESTAMPTZ" or "TIMETZ" or "BYTEA" or "JSONB" or "INET" or "CIDR" or "TSVECTOR" or "INT4" or "INT8" or "FLOAT8" => [SqlDialect.PostgreSql],
            "VARCHAR2" or "NVARCHAR2" or "BINARY_DOUBLE" or "BINARY_FLOAT" => [SqlDialect.Oracle],
            "NUMBER" or "CLOB" => [SqlDialect.Oracle, SqlDialect.Sqlite],
            "TINYTEXT" or "MEDIUMTEXT" or "LONGTEXT" or "MEDIUMINT" or "TINYBLOB" or "MEDIUMBLOB" or "LONGBLOB" => [SqlDialect.MySql, SqlDialect.Sqlite],
            "UNIQUEIDENTIFIER" or "SMALLMONEY" or "DATETIME2" or "DATETIMEOFFSET" or "SMALLDATETIME" or "HIERARCHYID" or "ROWVERSION" => [SqlDialect.SqlServer, SqlDialect.Sqlite],
            _ => null,
        };
        if (of is not null) _clues.Add(new SqlClue(words[0], of, Before.Start));
        if (words.Contains("UNSIGNED") && !words.Contains("BIG")) _clues.Add(new SqlClue("UNSIGNED", [SqlDialect.MySql, SqlDialect.Sqlite], Before.Start));
    }

    private List<int> Sizes()
    {
        ExpectSign("(");
        var sizes = new List<int>();
        do
        {
            var token = Take();
            if (token.IsSign("-") || token.IsSign("+")) token = Take();
            if (token.Kind == SqlTokenKind.Number && int.TryParse(token.Text, out var size)) sizes.Add(size);
            else if (token.Kind is not (SqlTokenKind.Word or SqlTokenKind.Number or SqlTokenKind.Text or SqlTokenKind.Name) && !token.IsSign("*")) throw new CannotRead(token, "a number");
            if (Now.Is("CHAR") || Now.Is("BYTE")) Take();
        }
        while (TakeSign(","));
        ExpectSign(")");
        return sizes;
    }

    // ---- Views, indexes, triggers ----

    private SqlCreateView CreateView(SqlToken first)
    {
        IfNotExists();
        var (_, name) = QualifiedName("the name of the view");
        var columns = Now.IsSign("(") ? NamesInBrackets() : [];
        if (Now.Is("WITH")) SkipAWordAndBrackets();
        ExpectWord("AS");
        var query = Query();
        if (TakeWord("WITH"))
        {
            if (!TakeWord("CASCADED")) TakeWord("LOCAL");
            if (TakeWord("READ")) ExpectWord("ONLY");
            else
            {
                ExpectWord("CHECK");
                ExpectWord("OPTION");
            }
        }

        return new SqlCreateView(first.Span.To(Before.Span), name.Text, columns, query);
    }

    private SqlCreateIndex CreateIndex(SqlToken first)
    {
        var isUnique = TakeWord("UNIQUE");
        while (Now.Is("CLUSTERED") || Now.Is("NONCLUSTERED")) Take();
        ExpectWord("INDEX");
        if (TakeWord("CONCURRENTLY")) Clue("CONCURRENTLY", SqlDialect.PostgreSql);
        IfNotExists();
        var name = Now.Is("ON") ? null : QualifiedName("the name of the index").Name.Text;
        ExpectWord("ON");
        if (_dialect == SqlDialect.PostgreSql) TakeWord("ONLY");
        var (_, table) = QualifiedName("the name of a table");
        if (Now.Is("USING"))
        {
            Clue("USING", SqlDialect.PostgreSql, SqlDialect.MySql);
            UsingAMethod();
        }

        ExpectSign("(", "a bracket, and then the columns");
        var columns = new List<SqlExpr>();
        do
        {
            columns.Add(Expression());

            // PostgreSQL takes the way to compare after the column: name text_pattern_ops (siglen = 32).
            if (Now.Kind == SqlTokenKind.Word && !Now.Is("ASC") && !Now.Is("DESC") && !Now.Is("NULLS") && _dialect == SqlDialect.PostgreSql)
            {
                QualifiedName("a way to compare");
                if (Now.IsSign("(")) SkipBrackets();
            }

            if (!TakeWord("DESC")) TakeWord("ASC");
            if (TakeWord("NULLS") && !TakeWord("FIRST")) ExpectWord("LAST");
        }
        while (TakeSign(","));
        ExpectSign(")");

        SqlExpr? where = null;
        while (Now.Kind is SqlTokenKind.Word)
        {
            if (TakeWord("WHERE")) where = Expression();
            else if (Now.Is("INCLUDE") || Now.Is("WITH")) SkipAWordAndBrackets();
            else if (TakeWord("NULLS"))
            {
                TakeWord("NOT");
                ExpectWord("DISTINCT");
            }
            else if (TakeWord("TABLESPACE") || TakeWord("COMMENT") || TakeWord("ON")) Take();
            else if (Now.Is("USING")) UsingAMethod();
            else break;
        }

        return new SqlCreateIndex(first.Span.To(Before.Span), name, table.Text, columns, isUnique, where);
    }

    private SqlStatement CreateTrigger(SqlToken first, int ahead)
    {
        // Only SQLite keeps what a trigger does as plain statements; the others have a language for it.
        if (_dialect is not (SqlDialect.Sqlite or SqlDialect.Any)) return Routine("CREATE TRIGGER", _dialect);
        var start = _at;
        try
        {
            _at += ahead + 1;
            IfNotExists();
            var (_, name) = QualifiedName("the name of the trigger");
            if (!TakeWord("BEFORE") && !TakeWord("AFTER") && TakeWord("INSTEAD")) ExpectWord("OF");
            if (TakeWord("UPDATE"))
            {
                if (TakeWord("OF"))
                {
                    do TakeName("the name of a column");
                    while (TakeSign(","));
                }
            }
            else if (!TakeWord("INSERT"))
            {
                ExpectWord("DELETE");
            }

            ExpectWord("ON");
            var (_, table) = QualifiedName("the name of a table");
            if (TakeWord("FOR"))
            {
                ExpectWord("EACH");
                ExpectWord("ROW");
            }

            var when = TakeWord("WHEN") ? Expression() : null;
            ExpectWord("BEGIN");
            var body = new List<SqlStatement>();
            while (!TakeWord("END"))
            {
                body.Add(Statement());
                if (Now.Kind != SqlTokenKind.StatementEnd) throw new CannotRead(Now, ";");
                Take();
            }

            return new SqlCreateTrigger(first.Span.To(Before.Span), name.Text, table.Text, when, body);
        }
        catch (CannotRead) when (_dialect == SqlDialect.Any)
        {
            // Not as SQLite writes one: read over as the language of another database.
            _at = start;
            return Routine("CREATE TRIGGER", SqlDialect.MySql, SqlDialect.PostgreSql, SqlDialect.SqlServer, SqlDialect.Oracle);
        }
    }

    private SqlStatement Drop()
    {
        var first = Now;
        var kind = Ahead().Text.ToUpperInvariant();
        if (kind is not ("TABLE" or "VIEW" or "INDEX" or "TRIGGER")) return Other();

        Take();
        Take();
        TakeWord("CONCURRENTLY");
        var ifExists = TakeWords("IF", "EXISTS");
        var names = new List<string>();
        do names.Add(QualifiedName($"the name of the {kind.ToLowerInvariant()}").Name.Text);
        while (TakeSign(","));
        if (kind is "INDEX" or "TRIGGER" && TakeWord("ON")) QualifiedName("the name of a table");
        if (TakeWord("CASCADE"))
        {
            Clue("DROP ... CASCADE", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle);
            if (!TakeWord("CONSTRAINT")) TakeWord("CONSTRAINTS");
        }
        else
        {
            TakeWord("RESTRICT");
        }

        if (TakeWord("PURGE")) Clue("PURGE", SqlDialect.Oracle);
        return new SqlDrop(first.Span.To(Before.Span), kind, names, ifExists);
    }

    private SqlAlterTable AlterTable()
    {
        var first = Take();
        Take();
        TakeWords("IF", "EXISTS");
        if (_dialect == SqlDialect.PostgreSql) TakeWord("ONLY");
        var (_, table) = QualifiedName("the name of a table");
        var altered = Alteration(first, table.Text);
        if (Now.Kind is SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine) return altered with { Span = first.Span.To(Before.Span) };

        // Several changes at once, or one only some databases have.
        while (Now.Kind is not (SqlTokenKind.StatementEnd or SqlTokenKind.End or SqlTokenKind.ClientLine or SqlTokenKind.Unclosed))
        {
            if (_dialect == SqlDialect.SqlServer && StartsAStatement.Contains(Now.Text) && StartsItsLine(Now) && !Now.Is("DROP") && !Now.Is("ALTER")) break;
            _at++;
        }

        return new SqlAlterTable(first.Span.To(Before.Span), table.Text, SqlAlteration.Other);
    }

    private SqlAlterTable Alteration(SqlToken first, string table)
    {
        var start = _at;
        try
        {
            if (TakeWord("ADD"))
            {
                var from = Now.Span;
                if (Now.Is("CONSTRAINT") || IsARule(Now))
                {
                    var clue = Now.Start;
                    if (TakeWord("CONSTRAINT") && !IsARule(Now)) TakeName("the name of a rule");
                    if (!Now.Is("CHECK")) _clues.Add(new SqlClue("ADD CONSTRAINT", [SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.SqlServer, SqlDialect.Oracle], clue));
                    return new SqlAlterTable(first.Span, table, SqlAlteration.AddRule) { Rule = Rule(from).FirstOrDefault() };
                }

                TakeWord("COLUMN");
                IfNotExists();
                var column = Column();
                if (TakeWord("FIRST") || TakeWord("AFTER") && Take().Kind != SqlTokenKind.End) Clue("ADD COLUMN ... AFTER", SqlDialect.MySql);
                return new SqlAlterTable(first.Span, table, SqlAlteration.AddColumn) { Column = column };
            }

            if (Now.Is("DROP") && !Ahead().Is("CONSTRAINT") && !Ahead().Is("PRIMARY") && !Ahead().Is("FOREIGN") && !Ahead().Is("INDEX") && !Ahead().Is("KEY"))
            {
                Take();
                TakeWord("COLUMN");
                TakeWords("IF", "EXISTS");
                return new SqlAlterTable(first.Span, table, SqlAlteration.DropColumn) { From = TakeName("the name of a column") };
            }

            if (TakeWord("RENAME"))
            {
                if (TakeWord("TO")) return new SqlAlterTable(first.Span, table, SqlAlteration.RenameTable) { To = QualifiedName("a new name for the table").Name.Text };
                TakeWord("COLUMN");
                var from = TakeName("the name of a column");
                ExpectWord("TO");
                return new SqlAlterTable(first.Span, table, SqlAlteration.RenameColumn) { From = from, To = TakeName("a new name for the column") };
            }
        }
        catch (CannotRead) when (_dialect is not (SqlDialect.Any or SqlDialect.Sqlite))
        {
            _at = start;
        }

        // ALTER COLUMN, OWNER TO, DROP CONSTRAINT and the like. SQLite drops a rule by its name, and lets a column be NULL or not.
        if (Now.Kind != SqlTokenKind.Word) throw new CannotRead(Now, "ADD, DROP or RENAME");
        var ofAColumn = Now.Is("ALTER") ? Ahead().Is("COLUMN") ? 3 : 2 : 0;
        if (Now.Is("DROP") && Ahead().Is("CONSTRAINT") || ofAColumn > 0 && (Ahead(ofAColumn).Is("SET") || Ahead(ofAColumn).Is("DROP")) && Ahead(ofAColumn + 1).Is("NOT")) return new SqlAlterTable(first.Span, table, SqlAlteration.Other);
        Clue($"ALTER TABLE ... {Now.Text.ToUpperInvariant()}", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.SqlServer, SqlDialect.Oracle);
        return new SqlAlterTable(first.Span, table, SqlAlteration.Other);
    }
}
