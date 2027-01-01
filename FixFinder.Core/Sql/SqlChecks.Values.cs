using System.Text.RegularExpressions;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Sql;

/// <summary>Values that come out as something other than they seem to ask for.</summary>
internal static partial class SqlChecks
{
    /// <summary>A share or an average whose fraction is dropped, as both of its numbers are whole.</summary>
    private static IEnumerable<SqlClaim> FractionLost(SqlCheckedPlace at)
    {
        if (at.Dialect is SqlDialect.MySql or SqlDialect.Oracle) yield break;

        foreach (var division in at.Place.Everything.OfType<SqlBinary>().Where(each => each.Sign == "/"))
        {
            if (at.Place.FactsOf(division.Left).Kind != SqlKind.Whole || at.Place.FactsOf(division.Right).Kind != SqlKind.Whole) continue;
            var (top, bottom) = (Counted(at, division.Left), Counted(at, division.Right));
            var around = at.Place.Everything.FirstOrDefault(each => SqlWalk.PartsOf(each).Contains(division));
            var isPercent = around is SqlBinary { Sign: "*" } times && SqlTest.ValueOf(times.Left == division ? times.Right : times.Left) is 100.0;
            var isRounded = around is SqlCall { Name: "round", Arguments: [_, _] } || around is SqlCast cast && SqlCatalog.KindOf(cast.Type) is SqlKind.Fraction or SqlKind.Decimal;

            // A hundred times as much first, and the whole number it gives is a percentage as it is.
            var isScaled = SqlWalk.Within(division.Left, intoQueries: false).Any(part => SqlTest.ValueOf(part) is 100.0);
            if (!isPercent && !isRounded && (top is null || bottom is null || isScaled)) continue;

            var shown = at.Place.Query is not null && !at.Place.IsGrouped || at.Select.GroupBy.Count == 0
                ? at.Rows.QuestionOf(at.Place, $"{at.Written(division.Left)}, {at.Written(division.Right)}, {at.Script.Written(division.Span)}") is { } asked ? at.Rows.Ask(asked, 1) : null
                : null;
            var example = shown is [[long one, long other, long whole]] && other != 0 && one % other != 0 ? $": here {one} / {other} gives {whole}" : "";
            var why = isPercent ? "the share is 0 until it reaches the whole, and only then is it multiplied by 100" : isRounded ? "there is nothing left to round" : "the part after the point is gone";
            yield return new SqlClaim("logic-sql-fraction-lost", division.Span,
                $"{at.Said(division)} divides one whole number by another, which gives a whole number in {(at.Dialect is SqlDialect.Any ? "SQLite, PostgreSQL and SQL Server" : SqlScript.NameOf(at.Dialect))}, so {why}{example}",
                new SqlChange("Make one of the numbers a decimal first", "Once one of the two has a point, the answer keeps its fraction.", SqlEdit.Before(division.Left.Whole, "1.0 * ")))
            {
                Severity = isPercent || isRounded ? Severity.Error : Severity.Warning,
                Confidence = isPercent || isRounded ? Confidence.Certain : Confidence.Likely,
            };
        }
    }

    /// <summary>A division by a 0 that is written there.</summary>
    private static IEnumerable<SqlClaim> DividedByZero(SqlCheckedPlace at)
    {
        foreach (var division in at.Place.Everything.OfType<SqlBinary>().Where(each => each.Sign is "/" or "%" && SqlTest.ValueOf(each.Right) is 0.0))
        {
            yield return new SqlClaim("logic-sql-divided-by-zero", division.Span, $"{at.Said(division)} divides by 0, and there is no such number. " +
                (at.Dialect switch
                {
                    SqlDialect.Any or SqlDialect.Sqlite => "SQLite gives NULL for it, in every row, and PostgreSQL stops with an error",
                    SqlDialect.PostgreSql => "PostgreSQL stops with an error at the first row",
                    _ => "No row gets a number from it",
                }))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    /// <summary>The count or the sum a side of a division is made of, the one in a query in brackets included.</summary>
    private static SqlCall? Counted(SqlCheckedPlace at, SqlExpr expression) => expression switch
    {
        SqlCall { Name: "count" or "sum", Over: null } call => call,
        SqlScalar { Query.Body: SqlSelect { Results: [var only] } } => Counted(at, only.Value),
        SqlBinary { Sign: "*" } product => Counted(at, product.Left) ?? Counted(at, product.Right),
        _ => null,
    };

    /// <summary>The column of an INT averaged by SQL Server, which gives a whole number.</summary>
    private static IEnumerable<SqlClaim> AverageOfWholes(SqlCheckedPlace at)
    {
        if (at.Dialect != SqlDialect.SqlServer) yield break;
        foreach (var average in at.Place.Everything.OfType<SqlCall>().Where(call => call is { Name: "avg", Arguments.Count: 1 } && at.Place.FactsOf(call.Arguments[0]).Kind == SqlKind.Whole))
        {
            yield return new SqlClaim("logic-sql-fraction-lost", average.Span, $"In SQL Server, AVG of whole numbers is a whole number, so {at.Said(average)} drops the part after the point",
                new SqlChange("Average decimals", "AVG keeps the fraction of numbers that have a point.", SqlEdit.Before(average.Arguments[0].Whole, "1.0 * ")))
            {
                Confidence = Confidence.Certain,
            };
        }
    }

    private static IEnumerable<SqlClaim> TextsAdded(SqlCheckedPlace at)
    {
        if (at.Dialect == SqlDialect.SqlServer) yield break;

        var sums = at.Place.Everything.OfType<SqlBinary>().Where(each => each.Sign == "+").ToList();
        var inner = sums.SelectMany(each => new[] { each.Left, each.Right }).ToHashSet();
        foreach (var sum in sums.Where(each => !inner.Contains(each)))
        {
            var parts = Chain(sum, ["+"]).ToList();
            if (!parts.Any(part => part is SqlConstant { Kind: SqlConstantKind.Text, Value: string text } && !Regex.IsMatch(text, @"^\s*[-+]?\d")) && parts.Count(part => at.Place.FactsOf(part).Kind == SqlKind.Text) < 2) continue;

            // A date moved on by a number of days, written as PostgreSQL and MySQL do, is no text.
            if (parts.Any(part => at.Place.FactsOf(part).Kind is SqlKind.Date or SqlKind.Whole or SqlKind.Fraction or SqlKind.Decimal)) continue;
            var signs = SqlWalk.Within(sum, intoQueries: false).OfType<SqlBinary>().Where(each => each.Sign == "+" && Chain(sum, ["+"]).Any(part => part == each.Right)).Select(at.SignOf).ToList();
            yield return new SqlClaim("logic-sql-texts-added", sum.Span,
                at.Dialect == SqlDialect.PostgreSql
                    ? $"{at.Said(sum)} adds texts with +, which PostgreSQL has for numbers only, and it stops there"
                    : $"{at.Said(sum)} adds texts as if they were numbers: {(at.Dialect == SqlDialect.MySql ? "MySQL" : "SQLite")} takes a text that does not start with a number for 0, so the answer is a number. Only SQL Server joins texts with +",
                at.Dialect == SqlDialect.MySql
                    ? new SqlChange("Join them with CONCAT", "CONCAT puts its texts one after another.", new SqlEdit(sum.Span, $"CONCAT({string.Join(", ", parts.Select(at.Written))})"))
                    : new SqlChange("Join them with ||", "|| puts one text after another, and gives NULL where one of them is NULL, as + does.", [.. signs.Select(sign => new SqlEdit(sign, "||"))]))
            {
                Severity = Severity.Error,
                Confidence = at.Dialect == SqlDialect.Any ? Confidence.Likely : Confidence.Certain,
            };
        }
    }

    /// <summary>A column shown, or asked about, of a group whose rows have different values in it.</summary>
    private static IEnumerable<SqlClaim> ColumnOfManyRows(SqlCheckedPlace at)
    {
        if (at.Select.HasGroupingSets || !at.Place.IsGrouped || at.Select.DistinctOn.Count > 0) yield break;
        var groups = at.Select.GroupBy;

        // SQLite takes the other columns from the row that holds the highest, or the lowest, where there is one MAX or MIN.
        var all = at.Select.Results.Select(result => result.Value).Append(at.Select.Having).Where(each => each is not null).SelectMany(each => SqlQueries.AggregatesIn(each)).ToList();
        if (at.MayBeSqlite && all is [{ Name: "min" or "max" }] || all.Count == 0 && groups.Count == 0) yield break;

        var named = groups.Select(group => NameOf(at, group is SqlConstant { IsWhole: true, Value: double place } && place >= 1 && place <= at.Select.Results.Count ? at.Select.Results[(int)place - 1].Value : group)).ToHashSet();
        var aliases = at.Select.Results.Where(result => result.Name is not null).GroupBy(result => result.Name!.ToLowerInvariant(), StringComparer.Ordinal).ToDictionary(same => same.Key, same => same.First().Value, StringComparer.Ordinal);
        foreach (var group in groups.OfType<SqlColumn>().Where(column => column.Table is null && aliases.ContainsKey(column.Name.ToLowerInvariant()))) named.Add(NameOf(at, aliases[group.Name.ToLowerInvariant()]));
        var settled = SettledBy(at, named);

        // Of a table the script does not make, what is grouped by may be the key, and then every column of it has one value. Grouped with nothing beside it, that is no likely thing to do.
        // Of one the script makes and then changes in a way that is not followed, the key may be one that was seen.
        bool IsToldApart(SqlVisible? table) => table is { Relation.InFull: true } || groups.Count == 0 || at.Place.Scope.Tables is [{ Relation: not { IsTable: true, InFull: false } }];

        foreach (var (top, where) in at.Select.Results.Select(result => (result.Value, "shown")).Concat(at.Select.Having is { } having ? [(having, "asked about in HAVING")] : []))
        {
            if (LooseColumns(at, top, named).FirstOrDefault(column => at.Place.Scope.TableOf(column) is { } of ? of.Levels == 0 && !settled.Contains(of.Table) && IsToldApart(of.Table) : at.Place.Around is null && IsToldApart(null)) is not { } loose) continue;
            if (loose.Table is null && aliases.TryGetValue(loose.Name.ToLowerInvariant(), out var standsFor) && standsFor != loose && where != "shown") continue;
            if (at.Place.Scope.TableOf(loose) is null && at.Place.Scope.IsKnownInFull(loose.Table) && loose.InDoubleQuotes) continue;

            // Where the rows are here, they say whether any group has more than one value.
            var groupText = groups.Count > 0 ? $"GROUP BY {string.Join(", ", groups.Select(at.Written))} " : "";
            var name = at.Written(loose);
            var question = at.Rows.QuestionOf(at.Place, $"COUNT(DISTINCT {name}) + (COUNT({name}) < COUNT(*)), MIN({name}), MAX({name}){(groups.Count > 0 ? ", " + at.Written(groups[0]) : "")}",
                after: $"{groupText}HAVING COUNT(DISTINCT {name}) + (COUNT({name}) < COUNT(*) AND COUNT({name}) > 0) > 1 ORDER BY 1 DESC");
            var worst = question is null ? null : at.Rows.Ask(question, 1);
            var showsNone = worst is { Count: 0 } && at.Rows.QuestionOf(at.Place, "COUNT(*)") is { } any && at.Rows.Number(any) > 0;

            // HAVING is for what is true of a group. What is true of a row goes into WHERE, and then the groups are made of the rows that pass.
            var isOfRows = where != "shown" && !SqlQueries.AggregatesIn(top).Any();
            if (showsNone && !isOfRows) continue;

            var refuses = at.Dialect is SqlDialect.PostgreSql or SqlDialect.SqlServer or SqlDialect.Oracle;
            var evidence = worst is [[long different, var low, var high, ..]] && !Equals(low, high)
                ? $": {(groups.Count > 0 ? $"where {at.Said(groups[0])} is {SqlCheckedPlace.Shown(worst[0][3])}" : "here")} it has {different} different values, {SqlCheckedPlace.Shown(low)} and {SqlCheckedPlace.Shown(high)} among them"
                : "";
            yield return new SqlClaim("logic-sql-column-of-many-rows", loose.Span,
                (groups.Count > 0
                    ? $"{at.Said(loose)} is {where} once for each group, and is neither grouped by nor put into a function such as MAX"
                    : $"{at.Said(loose)} is {where} beside {at.Said(all[0])}, which makes one row out of all of them") +
                (refuses ? $", so {SqlScript.NameOf(at.Dialect)} refuses the query" : $", so the value of one of its rows is taken, and which one is not settled{evidence}{(showsNone ? ". No group here has two values of it, so these rows do not show it" : "")}"),
                isOfRows ? AskedOfRows(at, top) : null)
            {
                Severity = showsNone ? Severity.Warning : Severity.Error,
                Confidence = refuses || worst is { Count: > 0 } ? Confidence.Certain : Confidence.Likely,
            };
            yield break;
        }
    }

    /// <summary>Moves HAVING's condition, where it asks nothing of a group, into WHERE.</summary>
    private static SqlChange? AskedOfRows(SqlCheckedPlace at, SqlExpr having)
    {
        if (at.Select.From is null) return null;
        var word = at.Script.Text.LastIndexOf("HAVING", having.Whole.Start, StringComparison.OrdinalIgnoreCase);
        if (word < 0) return null;
        while (word > 0 && char.IsWhiteSpace(at.Script.Text[word - 1])) word--;
        return new SqlChange("Ask it of the rows, in WHERE", "WHERE picks rows before the groups are made, and HAVING picks groups.", [.. at.AndAlso(at.Select, at.Written(having)), new SqlEdit(new SqlSpan(word, having.Whole.End), "")]);
    }

    /// <summary>The tables that have one row for each group: those whose key is grouped by, or given one value by a column that is.</summary>
    private static HashSet<SqlVisible> SettledBy(SqlCheckedPlace at, HashSet<string> named)
    {
        var settled = new HashSet<SqlVisible>();
        var known = new HashSet<string>(named, StringComparer.Ordinal);
        var same = at.Place.ConditionsOfARow.Concat(at.Place.Joins.Where(join => join is { Kind: SqlJoinKind.Left, On: not null }).SelectMany(join => SqlQueries.Ands(join.On!)))
            .OfType<SqlBinary>().Where(test => test.Sign is "=" or "==").ToList();
        for (var before = -1; before != known.Count + settled.Count;)
        {
            before = known.Count + settled.Count;
            foreach (var test in same)
            {
                foreach (var (one, other) in new[] { (test.Left, test.Right), (test.Right, test.Left) })
                {
                    if (one is SqlColumn && (SqlTest.ValueOf(other) is not null || known.Contains(NameOf(at, other)) || at.Place.Scope.TableOf(other as SqlColumn ?? new SqlColumn(default, "", "", false)) is { Levels: > 0 })) known.Add(NameOf(at, one));
                }
            }

            foreach (var table in at.Place.Scope.Tables)
            {
                string Named(string column) => $"0.{table.Name}.{column}".ToLowerInvariant();
                if (!table.Relation.IsOneRow && !table.Relation.Keys.Any(key => key.Count > 0 && key.All(column => known.Contains(Named(column))))) continue;
                settled.Add(table);
                known.UnionWith(table.Relation.Columns.Select(column => Named(column.Name)));
            }

            // USING joins by a column of both, which is one value however it is written.
            foreach (var join in at.Place.Joins.Where(each => each.Using.Count > 0))
            {
                foreach (var column in join.Using.Where(column => at.Place.Scope.Tables.Any(table => known.Contains($"0.{table.Name}.{column}".ToLowerInvariant())) || known.Contains(column.ToLowerInvariant())))
                {
                    known.Add(column.ToLowerInvariant());
                    known.UnionWith(at.Place.Scope.Tables.Select(table => $"0.{table.Name}.{column}".ToLowerInvariant()));
                }
            }
        }

        return settled;
    }

    /// <summary>The columns of an expression that stand in no aggregate and are not grouped by.</summary>
    private static IEnumerable<SqlColumn> LooseColumns(SqlCheckedPlace at, SqlExpr expression, HashSet<string> named)
    {
        if (named.Contains(NameOf(at, expression)) || SqlQueries.IsAnAggregate(expression) || expression is SqlCall { Over: null } call && !SqlFunctions.IsOfOneRow(call.Name)) return [];
        if (expression is SqlColumn column) return column.InDoubleQuotes && at.Place.Scope.One(column) is null ? [] : [column];
        return SqlWalk.PartsOf(expression).SelectMany(part => LooseColumns(at, part, named));
    }

    /// <summary>ORDER BY 'name' and GROUP BY 'name': a text, the same for every row.</summary>
    private static IEnumerable<SqlClaim> OrderedByAText(SqlCheckedPlace at)
    {
        foreach (var (value, word) in at.Place.OrderedBy.Select(order => (order.Value, "ORDER BY")).Concat(at.Select.GroupBy.Select(group => (group, "GROUP BY"))))
        {
            var text = value switch
            {
                SqlConstant { Kind: SqlConstantKind.Text, Value: string written } => written,
                SqlColumn { InDoubleQuotes: true, Table: null } quoted when at.Dialect is SqlDialect.Sqlite or SqlDialect.Any or SqlDialect.MySql && at.Place.Scope.Find(null, quoted.Name).Count == 0 && at.Place.Scope.IsKnownInFull(null) => quoted.Name,
                _ => null,
            };
            if (text is null || at.Place.Scope.Find(null, text).Count == 0 && !at.Select.Results.Any(result => text.Equals(result.Name, StringComparison.OrdinalIgnoreCase))) continue;
            yield return new SqlClaim("logic-sql-ordered-by-a-text", value.Span,
                $"{at.Said(value)} in quotes is the text itself, the same for every row, and not the column `{text}`, so " + (word == "ORDER BY" ? "the rows are put in no order" : "all the rows are one group"),
                new SqlChange("Take the quotes off", "A name without quotes is the column.", new SqlEdit(value.Span, text)))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    /// <summary>SELECT name city: with the comma gone, the second column is the name the first is shown under.</summary>
    private static IEnumerable<SqlClaim> CommaLeftOut(SqlCheckedPlace at)
    {
        foreach (var result in at.Select.Results)
        {
            if (result is not { HasAs: false, Name: { } alias, Value: SqlColumn { Table: null } column } || at.Place.Scope.One(column) is not { Levels: 0, Of: { } table } || table.Relation.Column(alias) is null || alias.Equals(column.Name, StringComparison.OrdinalIgnoreCase)) continue;
            if (at.Select.Results.Any(other => other != result && other.Value is SqlColumn shown && shown.Name.Equals(alias, StringComparison.OrdinalIgnoreCase))) continue;
            yield return new SqlClaim("logic-sql-comma-left-out", result.Span,
                $"With no comma between them, {at.Said(result.Span)} is one column: `{column.Name}`, shown under the name `{alias}`. `{alias}` is a column of `{NameOf(table)}` too, and it is not shown",
                new SqlChange("Put the comma in", $"`{alias}` is then a column of its own.", SqlEdit.After(column.Whole, ",")))
            {
                Severity = Severity.Error,
            };
        }
    }

    private static IEnumerable<SqlClaim> DistinctOfOneColumn(SqlCheckedPlace at)
    {
        if (at.Select is not { Distinct: true, DistinctOn.Count: 0, Results.Count: > 1 } || !at.Select.Results[0].Value.IsInBrackets) yield break;
        yield return new SqlClaim("logic-sql-distinct-of-one-column", at.Select.Results[0].Value.Whole,
            $"DISTINCT is not a function of {at.Said(at.Select.Results[0].Value.Span)}: it leaves out rows that are the same in every column, so rows that differ in {at.Said(at.Select.Results[1].Span)} all stay")
        {
            Confidence = Confidence.Likely,
        };
    }

    /// <summary>A query in brackets that stands for one value and gives several rows.</summary>
    private static IEnumerable<SqlClaim> OneOfManyRows(SqlCheckedPlace at)
    {
        foreach (var test in at.Place.Everything.OfType<SqlBinary>().Where(each => each.IsComparison && each.Right is SqlScalar))
        {
            var query = ((SqlScalar)test.Right).Query;
            if (at.Place.Queries.RelationOf(query, at.Place.Scope).IsOneRow || at.Rows.Ask($"{at.Rows.Names(at.Place)}SELECT COUNT(*) FROM ({at.Script.Written(query.Span)})", 1) is not [[long and > 1 and var rows]]) continue;

            var word = test.Sign switch { "=" or "==" => "IN", "<>" or "!=" => "NOT IN", _ => null };
            yield return new SqlClaim("logic-sql-one-of-many-rows", test.Right.Span,
                $"The query in brackets gives {rows} rows, and {at.Said(test.Left)} is compared with one value: SQLite takes the first of them and leaves the others, and PostgreSQL stops with an error",
                word is null ? null : new SqlChange($"Compare with all of them, with {word}", $"{word} takes any number of rows.", new SqlEdit(at.SignOf(test), word)))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    /// <summary>A name in a query in brackets that its own tables do not have, and the query around it does.</summary>
    private static IEnumerable<SqlClaim> ColumnFromOutside(SqlCheckedPlace at)
    {
        foreach (var among in at.Place.Everything.OfType<SqlIn>().Where(each => each.Query is { Body: SqlSelect { From: not null } }))
        {
            var select = (SqlSelect)among.Query!.Body;
            if (select.Results is not [{ Value: SqlColumn { Table: null } column }]) continue;
            var scope = at.Place.Queries.ScopeOf(select, at.Place.Queries.WithNames(among.Query, at.Place.Scope));
            if (scope.One(column) is not { Levels: > 0, Of: { } of } || scope.Tables is not [var inner]) continue;

            var key = LinksBetween(of, inner).Where(link => link.Child == of && link.Column.Equals(column.Name, StringComparison.OrdinalIgnoreCase)).Select(link => link.Key).FirstOrDefault();
            yield return new SqlClaim("logic-sql-column-from-outside", column.Span,
                $"`{NameOf(inner)}` has no column `{column.Name}`, so the name is taken from `{NameOf(of)}` in the query around it: each row is compared with its own value, and {(among.Negated ? "none passes" : "every one passes")} as long as the query in brackets finds a row",
                key is null ? null : new SqlChange($"Ask for `{key}`", $"`{NameOf(of)}.{column.Name}` refers to `{NameOf(inner)}.{key}`, as CREATE TABLE says.", new SqlEdit(column.Span, key)))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    /// <summary>Numbers kept as texts, which come in the order of their first letters: '10' before '9'.</summary>
    private static IEnumerable<SqlClaim> NumbersAsTexts(SqlCheckedPlace at)
    {
        bool IsAText(SqlExpr expression) => expression is SqlColumn column && at.Place.FactsOf(column).Kind == SqlKind.Text;
        static bool IsANumber(SqlExpr expression) => SqlTest.ValueOf(expression) is double || SqlTest.ValueOf(expression) is string text && Regex.IsMatch(text, @"^-?\d+(\.\d+)?$");

        IEnumerable<(SqlExpr Column, SqlExpr At, string What)> uses =
        [
            .. at.Place.Everything.OfType<SqlBinary>().Where(test => test.Sign is "<" or ">" or "<=" or ">=" && IsAText(test.Left) && IsANumber(test.Right)).Select(test => (test.Left, (SqlExpr)test, "compares")),
            .. at.Place.Everything.OfType<SqlBetween>().Where(test => IsAText(test.Value) && IsANumber(test.Low)).Select(test => (test.Value, (SqlExpr)test, "compares")),
            .. at.Place.Everything.OfType<SqlCall>().Where(call => call is { Name: "max" or "min", Arguments: [var only] } && IsAText(only)).Select(call => (call.Arguments[0], (SqlExpr)call, "picks from")),
            .. at.Place.OrderedBy.Where(order => IsAText(order.Value)).Select(order => (order.Value, order.Value, "sorts")),
        ];
        foreach (var (column, use, what) in uses)
        {
            // MySQL and SQL Server turn the text into a number where it is compared with one; PostgreSQL and Oracle have rules of their own.
            if (what == "compares" && !at.MayBeSqlite) continue;
            var name = at.Written(column);
            if (at.Rows.QuestionOf(at.Place, $"COUNT({name}), SUM({name} GLOB '[0-9]*' AND {name} NOT GLOB '*[^0-9.]*'), COUNT(DISTINCT length({name})), MAX({name}), MAX(CAST({name} AS REAL)), SUM(instr({name}, '.') > 0)", "") is not { } asked ||
                at.Rows.Ask(asked, 1) is not [[long all, long numbers, long lengths, string last, double highest, long fractions]] || all < 2 || numbers != all || lengths < 2) continue;

            var type = fractions > 0 ? "REAL" : "INTEGER";
            var comes = double.TryParse(last, System.Globalization.CultureInfo.InvariantCulture, out var asNumber) && asNumber != highest ? $": as texts the last of them is '{last}', and as numbers {highest.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : ", where '10' comes before '9'";
            yield return new SqlClaim("logic-sql-numbers-as-texts", use.Span,
                $"`{((SqlColumn)column).Name}` is made as a text, so {at.Said(use)} {what} its values letter by letter{comes}",
                new SqlChange("Take them for numbers", $"CAST makes a number of the text. Making the column {type} in CREATE TABLE puts it right everywhere.", new SqlEdit(column.Whole, $"CAST({name} AS {type})")))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    /// <summary>A page of rows taken from rows in no order.</summary>
    private static IEnumerable<SqlClaim> PageOfNoOrder(SqlCheckedPlace at)
    {
        if (at.Place.Query is not { Limit: not null, Offset: not null, OrderBy.Count: 0 } || at.Select.From is null || at.Place.Queries.RelationOf(at.Place.Query, null).IsOneRow) yield break;
        yield return new SqlClaim("logic-sql-page-of-no-order", at.Place.Query.Offset.Span,
            "OFFSET passes over rows, and with no ORDER BY the database may give them in any order, so a row can be on two pages or on none")
        {
            Severity = Severity.Suggestion,
            Confidence = Confidence.Likely,
        };
    }

    /// <summary>The first row of rows in no order.</summary>
    private static IEnumerable<SqlClaim> FirstOfNoOrder(SqlCheckedPlace at)
    {
        if (at.Place is not { Around: null, Query: { Limit: SqlConstant { Value: 1.0 }, Offset: null, OrderBy.Count: 0, Body: SqlSelect } query } || at.Select.From is null || at.Place.IsGrouped || at.Select.Results.Any(result => result.Value is SqlStar or SqlConstant)) yield break;
        if (at.Rows.QuestionOf(at.Place, "COUNT(*)") is not { } asked || at.Rows.Number(asked) is not (> 1 and var rows)) yield break;
        yield return new SqlClaim("logic-sql-first-of-no-order", query.Limit!.Span,
            $"{rows} rows pass here, and with no ORDER BY the database may give any of them first")
        {
            Severity = Severity.Suggestion,
            Confidence = Confidence.Likely,
        };
    }

    /// <summary>A text in double quotes, which are for names. SQLite takes it for a text where nothing has that name.</summary>
    private static IEnumerable<SqlClaim> TextInDoubleQuotes(SqlCheckedPlace at)
    {
        if (!at.MayBeSqlite) yield break;
        foreach (var name in at.Place.Everything.OfType<SqlColumn>().Where(column => column is { InDoubleQuotes: true, Table: null }))
        {
            if (at.Place.Scope.Find(null, name.Name).Count > 0 || !at.Place.Scope.IsKnownInFull(null) || at.Place.Scope.Tables.Count == 0 || at.Select.Results.Any(result => name.Name.Equals(result.Name, StringComparison.OrdinalIgnoreCase))) continue;
            yield return InDoubleQuotes(at.Script, name);
        }
    }

    private static SqlClaim InDoubleQuotes(SqlScript script, SqlColumn name) => new("logic-sql-text-in-double-quotes", name.Span,
        $"Double quotes are for names, and nothing here is named `{script.Written(name.Span)}`. SQLite then takes it for a text, and PostgreSQL stops with an error",
        new SqlChange("Write the text in single quotes", "Texts stand in single quotes.", new SqlEdit(name.Span, $"'{name.Name.Replace("'", "''")}'")))
    {
        Severity = Severity.Warning,
        Confidence = Confidence.Certain,
        OnceFor = "texts in double quotes",
        OfTheOthers = "texts of the script",
    };
}
