namespace FixFinder.Core.Sql;

/// <summary>Values and questions: what stands after SELECT, in WHERE, in CHECK and everywhere else something is worked out.</summary>
internal sealed partial class SqlParser
{
    /// <summary>How tightly the signs hold, loosest first. Where databases differ, the numbers do.</summary>
    private static class Holds
    {
        public const int Or = 10;
        public const int Xor = 15;
        public const int And = 20;
        public const int Not = 30;
        public const int Is = 40;
        public const int Equality = 50;
        public const int Order = 55;
        public const int Pattern = 58;
        public const int OtherSigns = 60;
        public const int Sum = 70;
        public const int Product = 80;
        public const int Power = 85;
        public const int Joined = 90;
        public const int Collation = 95;
        public const int OneValue = 100;
    }

    private static readonly HashSet<string> SignsOfComparison = new(StringComparer.Ordinal) { "=", "==", "<>", "!=", "<", ">", "<=", ">=", "!<", "!>" };

    private SqlExpr Expression(int least = 0)
    {
        if (++_depth > DeepestNesting) throw new CannotRead(Now, null);
        try
        {
            var left = Operand();
            while (Continued(left, least) is { } longer) left = longer;
            return left;
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>What a value is a part of, where the next token goes on with it and holds at least as tightly as asked; null where the value is whole.</summary>
    private SqlExpr? Continued(SqlExpr left, int least)
    {
        var token = Now;
        if (token.Kind == SqlTokenKind.Sign) return ContinuedBySign(left, token.Text, least);
        if (token.Kind != SqlTokenKind.Word) return null;

        switch (token.Text.ToUpperInvariant())
        {
            case "OR" when least <= Holds.Or:
                return Binary(left, "OR", Holds.Or);
            case "XOR" when least <= Holds.Xor && _dialect is SqlDialect.MySql or SqlDialect.Any:
                Clue("XOR", SqlDialect.MySql);
                return Binary(left, "XOR", Holds.Xor);
            case "AND" when least <= Holds.And:
                return Binary(left, "AND", Holds.And);
            case "IS" when least <= (_dialect == SqlDialect.PostgreSql ? Holds.Is : Holds.Equality):
                return AfterIs(left);
            case "ISNULL" or "NOTNULL" when least <= (_dialect == SqlDialect.PostgreSql ? Holds.Is : Holds.Equality):
                Take();
                return new SqlIsNull(left.Whole.To(token.Span), left, token.Is("NOTNULL"));
            case "NOT" when least <= ForPatterns && Ahead() is { Kind: SqlTokenKind.Word } after && after.Text.ToUpperInvariant() is "IN" or "LIKE" or "BETWEEN" or "ILIKE" or
                "GLOB" or "REGEXP" or "RLIKE" or "MATCH" or "SIMILAR" or "NULL":
                Take();
                if (TakeWord("NULL")) return new SqlIsNull(left.Whole.To(Before.Span), left, Negated: true);
                return Tested(left, negated: true) ?? throw new CannotRead(Now, null);
            case "IN" or "LIKE" or "BETWEEN" or "ILIKE" or "GLOB" or "REGEXP" or "RLIKE" or "MATCH" or "SIMILAR" when least <= ForPatterns:
                return Tested(left, negated: false);
            case "DIV" or "MOD" when least <= Holds.Product && _dialect is SqlDialect.MySql or SqlDialect.Any && Ahead().Kind != SqlTokenKind.Sign | Ahead().IsSign("("):
                Clue(token.Text.ToUpperInvariant(), SqlDialect.MySql);
                return Binary(left, token.Text.ToUpperInvariant(), Holds.Product);
            case "COLLATE" when least <= Holds.Collation:
                Take();
                var name = TakeName("the name of a collation");
                while (TakeSign(".")) name = TakeName("the name of a collation");
                return new SqlCollate(left.Whole.To(Before.Span), left, name);
            case "AT" when least <= Holds.Joined && Ahead().Is("TIME"):
                Take();
                Take();
                ExpectWord("ZONE");
                Clue("AT TIME ZONE", SqlDialect.PostgreSql, SqlDialect.SqlServer, SqlDialect.Oracle);
                var zone = Expression(Holds.Collation);
                return new SqlForm(left.Whole.To(zone.Whole), "AT TIME ZONE", [left, zone]);
            case "AT" when least <= Holds.Joined && Ahead().Is("LOCAL"):
                Take();
                Take();
                return new SqlForm(left.Whole.To(Before.Span), "AT LOCAL", [left]);
            case "OVERLAPS" when least <= ForPatterns:
                Clue("OVERLAPS", SqlDialect.PostgreSql, SqlDialect.Oracle);
                return Binary(left, "OVERLAPS", ForPatterns);
            default:
                return null;
        }
    }

    /// <summary>LIKE, IN and BETWEEN hold tighter than = in PostgreSQL, and as tightly elsewhere.</summary>
    private int ForPatterns => _dialect == SqlDialect.PostgreSql ? Holds.Pattern : Holds.Equality;

    private SqlExpr? ContinuedBySign(SqlExpr left, string sign, int least)
    {
        if (sign == "::")
        {
            Clue("::", SqlDialect.PostgreSql);
            Take();
            var type = TypeName();
            return new SqlCast(left.Whole.To(type.Span), left, type);
        }

        if (sign == "[" && _dialect is SqlDialect.PostgreSql or SqlDialect.Any)
        {
            Clue("[", SqlDialect.PostgreSql);
            return Place(left);
        }

        if (sign == "." && left is SqlForm or SqlRow or SqlScalar or SqlCast or SqlCall) return FieldsOf(left);

        // Oracle's old way of writing an outer join: orders.customer_id (+).
        if (sign == "(" && left is SqlColumn && Ahead().IsSign("+") && Ahead(2).IsSign(")"))
        {
            Clue("(+)", SqlDialect.Oracle);
            Take();
            Take();
            Take();
            return new SqlForm(left.Whole.To(Before.Span), "(+)", [left]);
        }

        if (sign == "<=>" && least <= Holds.Equality && _dialect is SqlDialect.MySql or SqlDialect.Any)
        {
            Clue("<=>", SqlDialect.MySql);
            Take();
            var same = Expression(Holds.Equality + 1);
            return new SqlIs(left.Whole.To(same.Whole), left, same, Negated: false);
        }

        if (sign is "~" or "~*" or "!~" or "!~*" && _dialect is SqlDialect.PostgreSql or SqlDialect.Any) Clue(sign, SqlDialect.PostgreSql);
        var holds = HowTightly(sign);
        if (holds is not { } tightly || tightly < least) return null;

        if (SignsOfComparison.Contains(sign) && Ahead() is { Kind: SqlTokenKind.Word } word && (word.Is("ALL") || word.Is("ANY") || word.Is("SOME")) && Ahead(2).IsSign("(")) return ComparedWithMany(left, sign);
        return Binary(left, sign switch { "&&" when _dialect == SqlDialect.MySql => "AND", "||" when _dialect == SqlDialect.MySql => "OR", _ => sign }, tightly);
    }

    private int? HowTightly(string sign) => sign switch
    {
        "=" or "==" or "<>" or "!=" => Holds.Equality,
        "<" or ">" or "<=" or ">=" or "!<" or "!>" => _dialect is SqlDialect.Sqlite or SqlDialect.Any ? Holds.Order : Holds.Equality,
        "+" or "-" => Holds.Sum,
        "*" or "/" or "%" => Holds.Product,
        "||" when _dialect == SqlDialect.MySql => Holds.Or,
        "||" or "->" or "->>" => _dialect is SqlDialect.Sqlite or SqlDialect.Any ? Holds.Joined : Holds.OtherSigns,
        "&&" when _dialect == SqlDialect.MySql => Holds.And,
        "^" when _dialect is SqlDialect.PostgreSql or SqlDialect.MySql => Holds.Power,
        "&" or "|" or "<<" or ">>" => Holds.OtherSigns,
        "~" or "~*" or "!~" or "!~*" when _dialect == SqlDialect.Any => Holds.OtherSigns,
        "," or ")" or "(" or "." or "]" or "[" or "::" or ":" or ":=" or "=>" or "{" or "}" => null,
        _ => _dialect == SqlDialect.PostgreSql ? Holds.OtherSigns : null,
    };

    private SqlBinary Binary(SqlExpr left, string sign, int tightly)
    {
        Take();
        var right = Expression(tightly + 1);
        return new SqlBinary(left.Whole.To(right.Whole), sign, left, right);
    }

    private SqlQuantified ComparedWithMany(SqlExpr left, string sign)
    {
        Take();
        var word = Take().Text.ToUpperInvariant();
        ExpectSign("(");
        var query = StartsAQuery() ? Query() : null;
        var of = query is null ? Expression() : null;
        ExpectSign(")");
        return new SqlQuantified(left.Whole.To(Before.Span), left, sign, word, query, of);
    }

    private SqlExpr AfterIs(SqlExpr left)
    {
        Take();
        var negated = TakeWord("NOT");
        if (TakeWord("NULL")) return new SqlIsNull(left.Whole.To(Before.Span), left, negated);

        if (TakeWord("DISTINCT"))
        {
            ExpectWord("FROM");
            var other = Expression(Holds.Equality + 1);
            return new SqlIs(left.Whole.To(other.Whole), left, other, !negated);
        }

        if (Now.Is("UNKNOWN") || Now.Is("DOCUMENT") || Now.Is("NORMALIZED") || Now.Is("JSON") || Now.Is("NFC") || Now.Is("NFD") || Now.Is("NFKC") || Now.Is("NFKD"))
        {
            var word = Take().Text.ToUpperInvariant();
            if (word.StartsWith("NF", StringComparison.Ordinal)) TakeWord("NORMALIZED");
            if (word == "JSON" && (Now.Is("VALUE") || Now.Is("ARRAY") || Now.Is("OBJECT") || Now.Is("SCALAR"))) Take();
            if (word == "JSON" && (TakeWord("WITH") || TakeWord("WITHOUT")))
            {
                TakeWord("UNIQUE");
                TakeWord("KEYS");
            }

            return new SqlForm(left.Whole.To(Before.Span), $"IS {word}", [left]);
        }

        var right = Expression(Holds.Equality + 1);
        return new SqlIs(left.Whole.To(right.Whole), left, right, negated);
    }

    private SqlExpr? Tested(SqlExpr left, bool negated)
    {
        var word = Take().Text.ToUpperInvariant();
        switch (word)
        {
            case "BETWEEN":
                var eitherWayRound = TakeWord("SYMMETRIC");
                if (eitherWayRound) Clue("BETWEEN SYMMETRIC", SqlDialect.PostgreSql);
                else TakeWord("ASYMMETRIC");
                var low = Expression(Holds.Equality + 1);
                ExpectWord("AND");
                var high = Expression(Holds.Equality + 1);
                return new SqlBetween(left.Whole.To(high.Whole), left, low, high, negated) { EitherWayRound = eitherWayRound };
            case "IN":
                return Among(left, negated);
            case "SIMILAR":
                ExpectWord("TO");
                Clue("SIMILAR TO", SqlDialect.PostgreSql);
                word = "SIMILAR TO";
                break;
            case "ILIKE":
                Clue("ILIKE", SqlDialect.PostgreSql);
                break;
            case "GLOB":
                Clue("GLOB", SqlDialect.Sqlite);
                break;
            case "RLIKE":
                Clue("RLIKE", SqlDialect.MySql);
                break;
            case "MATCH":
                Clue("MATCH", SqlDialect.Sqlite);
                break;
            case "REGEXP":
                Clue("REGEXP", SqlDialect.MySql, SqlDialect.Sqlite);
                break;
        }

        if (word is "LIKE" or "ILIKE" && (Now.Is("ANY") || Now.Is("ALL") || Now.Is("SOME")) && Ahead().IsSign("(")) return ManyPatterns(left, word);

        var pattern = Expression(ForPatterns + 1);
        var escape = TakeWord("ESCAPE") ? Expression(ForPatterns + 1) : null;
        return new SqlLike(left.Whole.To((escape ?? pattern).Whole), left, word, pattern, escape, negated);
    }

    private SqlQuantified ManyPatterns(SqlExpr left, string sign)
    {
        var word = Take().Text.ToUpperInvariant();
        ExpectSign("(");
        var query = StartsAQuery() ? Query() : null;
        var of = query is null ? Expression() : null;
        ExpectSign(")");
        return new SqlQuantified(left.Whole.To(Before.Span), left, sign, word, query, of);
    }

    private SqlIn Among(SqlExpr left, bool negated)
    {
        // SQLite also takes the name of a table: id IN chosen.
        if (Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name && !IsReserved(Now))
        {
            Clue("IN", SqlDialect.Sqlite);
            var table = Table();
            var all = new SqlSelect(table.Span, false, [new SqlResult(table.Span, new SqlStar(table.Span, null), null, false)], table, null, [], null);
            return new SqlIn(left.Whole.To(table.Span), left, null, new SqlQuery(table.Span, [], false, all, [], null, null), negated);
        }

        ExpectSign("(", "a bracket, and then the values to look for");
        if (StartsAQuery())
        {
            var query = Query();
            ExpectSign(")");
            return new SqlIn(left.Whole.To(Before.Span), left, null, query, negated);
        }

        var items = Now.IsSign(")") ? [] : Expressions();
        ExpectSign(")");
        return new SqlIn(left.Whole.To(Before.Span), left, items, null, negated);
    }

    // ---- One value ----

    private SqlExpr Operand()
    {
        var token = Now;
        switch (token.Kind)
        {
            case SqlTokenKind.Number:
                Take();
                return new SqlConstant(token.Span, SqlConstantKind.Number, NumberOf(token.Text), token.Text);
            case SqlTokenKind.Text:
                return Text();
            case SqlTokenKind.Parameter:
                Take();
                return new SqlParameter(token.Span, token.Text);
            case SqlTokenKind.Name:
                return NameOrCall();
            case SqlTokenKind.Sign:
                return OperandAfterASign(token);
            case SqlTokenKind.Word:
                return OperandAtAWord(token);
            default:
                throw new CannotRead(token, "a value");
        }
    }

    private static object? NumberOf(string written)
    {
        var digits = written.Replace("_", "");
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return ulong.TryParse(digits[2..], System.Globalization.NumberStyles.HexNumber, null, out var hex) ? (double)hex : null;
        return double.TryParse(digits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private SqlConstant Text()
    {
        var token = Take();
        var held = token.Text;
        var end = token.Span;

        // Texts one after the other are one text in MySQL, and in PostgreSQL where a line ends between them.
        while (Now.Kind == SqlTokenKind.Text && _dialect is SqlDialect.MySql or SqlDialect.PostgreSql)
        {
            end = Now.Span;
            held += Take().Text;
        }

        return new SqlConstant(token.Span.To(end), token.Quote == 'x' ? SqlConstantKind.Other : SqlConstantKind.Text, held, Written(token.Span.To(end)));
    }

    private SqlExpr OperandAfterASign(SqlToken token)
    {
        switch (token.Text)
        {
            case "(":
                return InBrackets();
            case "*":
                Take();
                return new SqlStar(token.Span, null);
            case "-" or "+" or "~" or "!":
                Take();
                var operand = Expression(Holds.OneValue);
                return new SqlUnary(token.Span.To(operand.Whole), token.Text == "!" ? "NOT" : token.Text, operand);
            case "@" or "|/" or "||/" or "!!" or "@-@" or "@@" or "#" or "?-" or "?|" when _dialect == SqlDialect.PostgreSql:
                Take();
                var of = Expression(Holds.OtherSigns + 1);
                return new SqlForm(token.Span.To(of.Whole), token.Text, [of]);
            case "{":
                // {d '2026-01-05'}, the way ODBC writes a date.
                Take();
                while (!Now.IsSign("}") && Now.Kind != SqlTokenKind.End) Take();
                ExpectSign("}");
                return new SqlConstant(token.Span.To(Before.Span), SqlConstantKind.Other, null, Written(token.Span.To(Before.Span)));
            default:
                throw new CannotRead(token, "a value");
        }
    }

    private SqlExpr InBrackets()
    {
        var open = Take();
        if (StartsAQuery() && !(Now.IsSign("(") && !QueryIsInside()))
        {
            var query = Query();
            ExpectSign(")");
            return new SqlScalar(open.Span.To(Before.Span), query);
        }

        var items = Expressions();
        ExpectSign(")");
        if (items.Count != 1) return new SqlRow(open.Span.To(Before.Span), items);

        // (place).street and (place).*: a field of a value made of several.
        if (!Now.IsSign(".") || _dialect is not (SqlDialect.PostgreSql or SqlDialect.Any)) return items[0] with { Whole = open.Span.To(Before.Span) };
        Clue("(...).", SqlDialect.PostgreSql);
        return FieldsOf(items[0]);
    }

    private SqlExpr FieldsOf(SqlExpr value)
    {
        while (TakeSign("."))
        {
            if (!TakeSign("*")) NameAfterAPoint("the name of a field");
            value = new SqlForm(value.Whole.To(Before.Span), ".", [value]);
        }

        return value;
    }

    /// <summary>After a point, any word is a name.</summary>
    private SqlToken NameAfterAPoint(string expected) => Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name ? Take() : throw new CannotRead(Now, expected);

    /// <summary>Whether brackets inside brackets come to a query before anything else: ((SELECT 1)).</summary>
    private bool QueryIsInside()
    {
        var ahead = 0;
        while (Ahead(ahead).IsSign("(")) ahead++;
        if (!IsAQuerysFirstWord(Ahead(ahead))) return false;

        // ((SELECT 1) + 2) is a sum of two values, and ((SELECT 1) UNION SELECT 2) a query: what follows the inner bracket says which.
        for (var (at, open) = (0, 0); ; at++)
        {
            var token = Ahead(at);
            if (token.Kind is SqlTokenKind.End or SqlTokenKind.StatementEnd) return false;
            if (token.IsSign("(")) open++;
            if (!token.IsSign(")") || --open > 0) continue;

            var after = Ahead(at + 1);
            return after.IsSign(")") || after.Is("UNION") || after.Is("INTERSECT") || after.Is("EXCEPT") || after.Is("ORDER") || after.Is("LIMIT") || after.Is("OFFSET") || after.Is("FETCH");
        }
    }

    private SqlExpr OperandAtAWord(SqlToken token)
    {
        var word = token.Text.ToUpperInvariant();
        var opensABracket = Ahead().IsSign("(");
        switch (word)
        {
            case "NULL":
                Take();
                return new SqlConstant(token.Span, SqlConstantKind.Null, null, token.Text);
            case "TRUE" or "FALSE":
                Take();
                return new SqlConstant(token.Span, word == "TRUE" ? SqlConstantKind.True : SqlConstantKind.False, null, token.Text);
            case "NOT":
                Take();
                var denied = Expression(Holds.Not);
                return new SqlUnary(token.Span.To(denied.Whole), "NOT", denied);
            case "CASE":
                return Case();
            case "CAST" or "TRY_CAST" or "SAFE_CAST" when opensABracket:
                return Cast();
            case "CONVERT" when opensABracket:
                return Convert();
            case "EXISTS" when opensABracket:
                Take();
                Take();
                var query = Query();
                ExpectSign(")");
                return new SqlExists(token.Span.To(Before.Span), query);
            case "CURRENT_DATE" or "CURRENT_TIME" or "CURRENT_TIMESTAMP" or "LOCALTIME" or "LOCALTIMESTAMP" or "CURRENT_USER" or "SESSION_USER" or "SYSDATE" or "SYSTIMESTAMP" or "USER"
                when !opensABracket || word is "CURRENT_TIMESTAMP" or "CURRENT_TIME" or "LOCALTIME" or "LOCALTIMESTAMP":
                Take();
                if (TakeSign("("))
                {
                    if (Now.Kind == SqlTokenKind.Number) Take();
                    ExpectSign(")");
                }

                if (word.StartsWith("SYS", StringComparison.Ordinal)) Clue(word, SqlDialect.Oracle);
                return new SqlConstant(token.Span.To(Before.Span), SqlConstantKind.Other, null, Written(token.Span.To(Before.Span)));
            case "DATE" or "TIME" or "TIMESTAMP" or "TIMESTAMPTZ" or "DATETIME" when Ahead().Kind == SqlTokenKind.Text:
                Clue($"{word} '...'", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle);
                Take();
                var at = Take();
                return new SqlConstant(token.Span.To(at.Span), SqlConstantKind.Other, at.Text, Written(token.Span.To(at.Span)));
            case "INTERVAL" when Ahead().Kind is SqlTokenKind.Text or SqlTokenKind.Number or SqlTokenKind.Parameter or SqlTokenKind.Word || Ahead().IsSign("(") || Ahead().IsSign("-"):
                return Interval();
            case "ARRAY" when Ahead().IsSign("[") || opensABracket:
                return Array();
            case "ROW" when opensABracket:
                Take();
                Take();
                var items = Now.IsSign(")") ? [] : Expressions();
                ExpectSign(")");
                return new SqlRow(token.Span.To(Before.Span), items);
            case "EXTRACT" when opensABracket && Ahead(3).Is("FROM"):
                return Extract();
            case "SUBSTRING" or "TRIM" or "POSITION" or "OVERLAY" when opensABracket:
                return WordsInsteadOfCommas(word);
            case "DISTINCT" or "ALL" when _isAnArgument:
                throw new CannotRead(token, "a value");
            case "BINARY" or "PRIOR" or "CONNECT_BY_ROOT" when Ahead().Kind is SqlTokenKind.Word or SqlTokenKind.Name or SqlTokenKind.Text && !IsReserved(Ahead()):
                Clue(word, word == "BINARY" ? SqlDialect.MySql : SqlDialect.Oracle);
                Take();
                var marked = Expression(Holds.OneValue);
                return new SqlForm(token.Span.To(marked.Whole), word, [marked]);
            case "RAISE" when opensABracket:
                Take();
                SkipBrackets();
                return new SqlConstant(token.Span.To(Before.Span), SqlConstantKind.Other, null, Written(token.Span.To(Before.Span)));
        }

        if (IsReserved(token) && !(opensABracket && IsAlsoAFunction(word))) throw new CannotRead(token, "a value");

        // date 'x' above is standard; PostgreSQL takes any type so: inet '10.0.0.1', point '(0,0)'.
        if (Ahead().Kind == SqlTokenKind.Text && Ahead().Quote == '\'' && _dialect == SqlDialect.PostgreSql)
        {
            Take();
            var held = Take();
            return new SqlConstant(token.Span.To(held.Span), SqlConstantKind.Other, held.Text, Written(token.Span.To(held.Span)));
        }

        return NameOrCall();
    }

    private static bool IsAlsoAFunction(string word) => word is "LEFT" or "RIGHT" or "REPLACE" or "IF" or "VALUES" or "GROUPING" or "INSERT" or "CHAR" or "MATCH" or "LIKE" or "GLOB" or
        "DATABASE" or "SCHEMA" or "USER" or "ANY" or "SOME" or "SET" or "TRUNCATE" or "COLLATE" or "FORMAT" or "REPEAT";

    private SqlExpr NameOrCall()
    {
        var first = Take();
        var parts = new List<SqlToken> { first };
        while (Now.IsSign(".") && (Ahead().Kind is SqlTokenKind.Word or SqlTokenKind.Name || Ahead().IsSign("*")))
        {
            Take();
            if (Now.IsSign("*"))
            {
                var star = Take();
                return new SqlStar(first.Span.To(star.Span), parts[^1].Text);
            }

            parts.Add(Take());
        }

        if (Now.IsSign("(") && !(Ahead().IsSign("+") && Ahead(2).IsSign(")"))) return Call(first, parts[^1]);

        if (parts.Count > 1 && parts[^1].Text.Equals("NEXTVAL", StringComparison.OrdinalIgnoreCase)) Clue("NEXTVAL", SqlDialect.Oracle);
        return new SqlColumn(first.Span.To(parts[^1].Span), parts.Count > 1 ? parts[^2].Text : null, parts[^1].Text, parts[^1].Quote == '"');
    }

    private SqlExpr Call(SqlToken first, SqlToken name)
    {
        ExpectSign("(");
        var distinct = TakeWord("DISTINCT");
        if (!distinct) TakeWord("ALL");

        var (arguments, ofEveryRow) = (new List<SqlExpr>(), false);
        if (Now.IsSign("*") && Ahead().IsSign(")"))
        {
            Take();
            ofEveryRow = true;
        }
        else if (!Now.IsSign(")"))
        {
            do arguments.Add(Argument());
            while (TakeSign(","));
        }

        var order = TakeWords("ORDER", "BY") ? Orders() : [];
        if (TakeWord("SEPARATOR"))
        {
            Clue("SEPARATOR", SqlDialect.MySql);
            arguments.Add(Expression());
        }

        if (Now.Is("USING") && _dialect is SqlDialect.MySql or SqlDialect.Any)
        {
            Take();
            TakeName("the name of a character set");
        }

        if (Now.Is("RETURNING") || Now.Is("NULL") || Now.Is("ABSENT") || Now.Is("WITH") || Now.Is("WITHOUT") || Now.Is("LIMIT") || Now.Is("DEFAULT") || Now.Is("ERROR") || Now.Is("PASSING") ||
            Now.Is("FORMAT") || Now.Is("COLUMNS") || Now.Is("KEEP") || Now.Is("OMIT") || Now.Is("EMPTY") || Now.Is("TRUE") || Now.Is("FALSE") || Now.Is("UNKNOWN") || Now.Is("ON"))
        {
            // The words JSON functions take after their values. They change how the answer is given, not what is asked.
            while (!Now.IsSign(")"))
            {
                if (Now.Kind is SqlTokenKind.End or SqlTokenKind.StatementEnd) throw new CannotRead(Now, "a closing bracket");
                if (Now.IsSign("(")) SkipBrackets();
                else Take();
            }
        }

        ExpectSign(")", "a closing bracket");
        var nulls = false;
        if ((Now.Is("RESPECT") || Now.Is("IGNORE")) && Ahead().Is("NULLS"))
        {
            Take();
            Take();
            nulls = true;
        }

        if (TakeWords("WITHIN", "GROUP"))
        {
            Clue("WITHIN GROUP", SqlDialect.PostgreSql, SqlDialect.Oracle, SqlDialect.SqlServer);
            ExpectSign("(");
            ExpectWord("ORDER");
            ExpectWord("BY");
            order = Orders();
            ExpectSign(")");
        }

        SqlExpr? filter = null;
        if (Now.Is("FILTER") && Ahead().IsSign("("))
        {
            Take();
            Take();
            ExpectWord("WHERE");
            filter = Expression();
            ExpectSign(")");
        }

        var over = Now.Is("OVER") ? Window() : null;
        if (nulls && over is null) throw new CannotRead(Now, "OVER");

        return new SqlCall(first.Span.To(Before.Span), name.Text.ToLowerInvariant(), arguments, distinct, ofEveryRow)
        {
            NameSpan = first.Span.To(name.Span),
            OrderBy = order,
            Filter = filter,
            Over = over,
        };
    }

    private SqlExpr Argument()
    {
        // step => 2 and step := 2 name what they give, as PostgreSQL, Oracle and SQL Server let a call do.
        if (Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name && (Ahead().IsSign("=>") || Ahead().IsSign(":=")))
        {
            Take();
            Take();
        }

        if (Now.Is("VARIADIC")) Take();
        if (StartsAQuery() && !Now.IsSign("(")) return QueryAsAValue();

        var held = _isAnArgument;
        _isAnArgument = true;
        try
        {
            var value = Expression();
            if (TakeWord("AS"))
            {
                // MySQL's GET_FORMAT and XML's own functions give a part a name or a type.
                if (Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name) TypeName();
            }
            else if (Now.IsSign(":") && _dialect is SqlDialect.PostgreSql or SqlDialect.Oracle || Now.Is("VALUE"))
            {
                Take();
                var given = Expression();
                return new SqlForm(value.Whole.To(given.Whole), ":", [value, given]);
            }

            return value;
        }
        finally
        {
            _isAnArgument = held;
        }
    }

    private SqlScalar QueryAsAValue()
    {
        var query = Query();
        return new SqlScalar(query.Span, query);
    }

    private SqlWindow Window()
    {
        var over = Take();
        if (!Now.IsSign("("))
        {
            var named = TakeName("the name of a window, or a bracket");
            return new SqlWindow(over.Span.To(Before.Span), named, [], [], false);
        }

        return WindowInBrackets(over.Span);
    }

    private SqlWindow WindowInBrackets(SqlSpan from)
    {
        ExpectSign("(");
        var named = Now.Kind is SqlTokenKind.Word or SqlTokenKind.Name && !Now.Is("PARTITION") && !Now.Is("ORDER") && !Now.Is("ROWS") && !Now.Is("RANGE") && !Now.Is("GROUPS") ? Take().Text : null;
        var parts = TakeWords("PARTITION", "BY") ? Expressions() : [];
        var order = TakeWords("ORDER", "BY") ? Orders() : [];
        var hasFrame = Now.Is("ROWS") || Now.Is("RANGE") || Now.Is("GROUPS");
        if (hasFrame)
        {
            Take();
            if (TakeWord("BETWEEN"))
            {
                FrameEnd();
                ExpectWord("AND");
            }

            FrameEnd();
            if (TakeWord("EXCLUDE"))
            {
                if (TakeWord("NO")) ExpectWord("OTHERS");
                else if (TakeWord("CURRENT")) ExpectWord("ROW");
                else if (!TakeWord("TIES")) ExpectWord("GROUP");
            }
        }

        ExpectSign(")");
        return new SqlWindow(from.To(Before.Span), named, parts, order, hasFrame);
    }

    private void FrameEnd()
    {
        if (TakeWord("CURRENT"))
        {
            ExpectWord("ROW");
            return;
        }

        if (!TakeWord("UNBOUNDED")) Expression(Holds.Equality + 1);
        if (!TakeWord("PRECEDING")) ExpectWord("FOLLOWING");
    }

    private SqlCase Case()
    {
        var opened = Take();
        var value = Now.Is("WHEN") ? null : Expression();
        var branches = new List<SqlWhen>();
        while (TakeWord("WHEN"))
        {
            var condition = Expression();
            ExpectWord("THEN");
            branches.Add(new SqlWhen(condition, Expression()));
        }

        if (branches.Count == 0) throw new CannotRead(Now, "WHEN");
        var otherwise = TakeWord("ELSE") ? Expression() : null;
        ExpectWord("END");
        return new SqlCase(opened.Span.To(Before.Span), value, branches, otherwise);
    }

    private SqlExpr Cast()
    {
        var opened = Take();
        ExpectSign("(");
        var value = Expression();
        ExpectWord("AS");
        var type = TypeName();
        if (TakeWord("FORMAT")) Expression();
        ExpectSign(")");
        return new SqlCast(opened.Span.To(Before.Span), value, type);
    }

    /// <summary>CONVERT(INT, price) in SQL Server, CONVERT(price, SIGNED) and CONVERT(name USING utf8mb4) in MySQL.</summary>
    private SqlExpr Convert()
    {
        var opened = Take();
        ExpectSign("(");
        Clue("CONVERT", SqlDialect.SqlServer, SqlDialect.MySql, SqlDialect.Oracle);
        if (_dialect == SqlDialect.SqlServer)
        {
            var type = TypeName();
            ExpectSign(",");
            var value = Expression();
            if (TakeSign(",")) Expression();
            ExpectSign(")");
            return new SqlCast(opened.Span.To(Before.Span), value, type);
        }

        var parts = new List<SqlExpr> { Expression() };
        if (TakeWord("USING"))
        {
            TakeName("the name of a character set");
        }
        else
        {
            ExpectSign(",");
            if (_dialect == SqlDialect.MySql)
            {
                var type = TypeName();
                ExpectSign(")");
                return new SqlCast(opened.Span.To(Before.Span), parts[0], type);
            }

            do parts.Add(Expression());
            while (TakeSign(","));
        }

        ExpectSign(")");
        return new SqlForm(opened.Span.To(Before.Span), "CONVERT", parts);
    }

    private SqlExpr Interval()
    {
        var opened = Take();
        if (Now.Kind == SqlTokenKind.Text)
        {
            var written = Take();
            TakeUnits();
            Clue("INTERVAL '...'", SqlDialect.PostgreSql, SqlDialect.Oracle, SqlDialect.MySql);
            return new SqlConstant(opened.Span.To(Before.Span), SqlConstantKind.Other, written.Text, Written(opened.Span.To(Before.Span)));
        }

        if (TakeSign("(") && Now.Kind == SqlTokenKind.Number && Ahead().IsSign(")") && Ahead(2).Kind == SqlTokenKind.Text)
        {
            Take();
            Take();
            var precise = Take();
            return new SqlConstant(opened.Span.To(precise.Span), SqlConstantKind.Other, precise.Text, Written(opened.Span.To(precise.Span)));
        }

        if (Before.IsSign("(")) _at--;
        Clue("INTERVAL 1 DAY", SqlDialect.MySql);
        var many = Expression(Holds.Sum);
        if (!TakeUnits()) throw new CannotRead(Now, "DAY, MONTH, YEAR or another unit of time");
        return new SqlForm(opened.Span.To(Before.Span), "INTERVAL", [many]);
    }

    private bool TakeUnits()
    {
        if (Now.Kind != SqlTokenKind.Word || !UnitsOfTime.Contains(Now.Text)) return false;
        Take();
        if (Now.IsSign("(")) SkipBrackets();
        if (TakeWord("TO"))
        {
            Take();
            if (Now.IsSign("(")) SkipBrackets();
        }

        return true;
    }

    private static readonly HashSet<string> UnitsOfTime = new(StringComparer.OrdinalIgnoreCase)
    {
        "MICROSECOND", "SECOND", "MINUTE", "HOUR", "DAY", "WEEK", "MONTH", "QUARTER", "YEAR", "SECOND_MICROSECOND", "MINUTE_MICROSECOND", "MINUTE_SECOND", "HOUR_MICROSECOND", "HOUR_SECOND",
        "HOUR_MINUTE", "DAY_MICROSECOND", "DAY_SECOND", "DAY_MINUTE", "DAY_HOUR", "YEAR_MONTH", "SECONDS", "MINUTES", "HOURS", "DAYS", "WEEKS", "MONTHS", "YEARS",
    };

    private SqlExpr Array()
    {
        var opened = Take();
        Clue("ARRAY", SqlDialect.PostgreSql);
        if (Now.IsSign("("))
        {
            Take();
            var query = Query();
            ExpectSign(")");
            return new SqlForm(opened.Span.To(Before.Span), "ARRAY", [new SqlScalar(query.Span, query)]);
        }

        return new SqlForm(opened.Span.To(Before.Span), "ARRAY", ArrayItems()) { Span = opened.Span.To(Before.Span) };
    }

    private List<SqlExpr> ArrayItems()
    {
        ExpectSign("[");
        var items = new List<SqlExpr>();
        if (!Now.IsSign("]"))
        {
            do
            {
                var start = Now.Span;
                if (Now.IsSign("[")) items.Add(new SqlForm(start, "ARRAY", ArrayItems()));
                else items.Add(Expression());
            }
            while (TakeSign(","));
        }

        ExpectSign("]");
        return items;
    }

    /// <summary>A place in an array or a stretch of one: marks[1], marks[1:3], marks[:2].</summary>
    private SqlExpr Place(SqlExpr of)
    {
        ExpectSign("[");
        var parts = new List<SqlExpr> { of };
        if (!Now.IsSign(":")) parts.Add(Expression());
        if (TakeSign(":") && !Now.IsSign("]")) parts.Add(Expression());
        ExpectSign("]");
        return new SqlForm(of.Whole.To(Before.Span), "[]", parts);
    }

    private SqlExpr Extract()
    {
        var opened = Take();
        ExpectSign("(");
        Clue("EXTRACT", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle);
        Take();
        ExpectWord("FROM");
        var value = Expression();
        ExpectSign(")");
        return new SqlForm(opened.Span.To(Before.Span), "EXTRACT", [value]);
    }

    /// <summary>SUBSTRING(name FROM 2 FOR 3), TRIM(BOTH ' ' FROM name), POSITION('a' IN name), or any of them written with commas.</summary>
    private SqlExpr WordsInsteadOfCommas(string word)
    {
        var name = Take();
        ExpectSign("(");
        var parts = new List<SqlExpr>();
        var hasWords = false;
        if (word == "TRIM" && (TakeWord("BOTH") || TakeWord("LEADING") || TakeWord("TRAILING"))) hasWords = true;
        while (!Now.IsSign(")"))
        {
            if (TakeWord("FROM") || TakeWord("FOR") || TakeWord("PLACING") || TakeWord("IN") || TakeWord("SIMILAR") || TakeWord("ESCAPE"))
            {
                hasWords = true;
                continue;
            }

            if (parts.Count > 0 && !hasWords && !TakeSign(",")) ExpectSign(")", "a closing bracket");
            else if (hasWords) TakeSign(",");
            parts.Add(Expression(word == "POSITION" ? Holds.Sum : 0));
        }

        ExpectSign(")");
        if (hasWords) Clue($"{word}({(word == "POSITION" ? "... IN ..." : "... FROM ...")})", SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.Oracle, SqlDialect.SqlServer);
        return new SqlCall(name.Span.To(Before.Span), word.ToLowerInvariant(), parts, false, false) { NameSpan = name.Span };
    }

    private List<SqlExpr> Expressions()
    {
        var all = new List<SqlExpr> { ExpressionOrQuery() };
        while (TakeSign(",")) all.Add(ExpressionOrQuery());
        return all;
    }

    private SqlExpr ExpressionOrQuery()
    {
        if (Now.Is("DEFAULT"))
        {
            var word = Take();
            return new SqlConstant(word.Span, SqlConstantKind.Other, null, word.Text);
        }

        return Expression();
    }

    private List<SqlOrder> Orders()
    {
        var all = new List<SqlOrder>();
        do
        {
            var value = Expression();
            var descending = TakeWord("DESC");
            if (!descending) TakeWord("ASC");
            if (TakeWord("USING")) Take();
            if (TakeWord("NULLS") && !TakeWord("FIRST")) ExpectWord("LAST");
            all.Add(new SqlOrder(value, descending));
        }
        while (TakeSign(","));
        return all;
    }
}
