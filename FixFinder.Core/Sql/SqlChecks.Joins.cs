using FixFinder.Core.Checking;

namespace FixFinder.Core.Sql;

/// <summary>Mistakes in how tables are put together.</summary>
internal static partial class SqlChecks
{
    /// <param name="Child">The table whose column refers to the other.</param>
    private sealed record Link(SqlVisible Child, string Column, SqlVisible Parent, string Key);

    /// <summary>The columns of one of two tables that refer to the other, as CREATE TABLE says.</summary>
    private static IEnumerable<Link> LinksBetween(SqlVisible one, SqlVisible other)
    {
        foreach (var (child, parent) in new[] { (one, other), (other, one) })
        {
            foreach (var reference in child.Relation.References.Where(each => each.Columns.Count == 1 && parent.Source is SqlTable table && each.Table.Equals(table.Name, StringComparison.OrdinalIgnoreCase)))
            {
                if ((reference.Referred.Count == 1 ? reference.Referred[0] : parent.Relation.PrimaryKey is [var only] ? only : null) is { } key) yield return new Link(child, reference.Columns[0], parent, key);
            }
        }
    }

    private static string Written(SqlCheckedPlace at, Link link) => $"{at.NameFor(link.Child, link.Column)} = {at.NameFor(link.Parent, link.Key)}";

    private static string NameOf(SqlVisible table) => table.Source is SqlTable named ? named.Name : table.Name ?? "the query in brackets";

    private static IEnumerable<SqlClaim> JoinedByNothing(SqlCheckedPlace at)
    {
        var tables = at.Place.Scope.Tables;
        if (at.Place.Statement is SqlUpdate or SqlDelete || tables.Count < 2 || at.Place.Joins.Any(join => join.Natural)) yield break;

        // Tables are in one group where a condition names both, and the last place is for values that are not a table's.
        var group = Enumerable.Range(0, tables.Count + 1).ToArray();
        void Together(int one, int other)
        {
            var (from, to) = (group[one], group[other]);
            for (var at = 0; at < group.Length; at++)
            {
                if (group[at] == from) group[at] = to;
            }
        }

        int IndexOf(SqlSource source) => Enumerable.Range(0, tables.Count).First(index => tables[index].Source == source);

        foreach (var join in at.Place.Joins)
        {
            // CROSS JOIN asks for every pair, and USING says what joins them.
            if (join.Kind is SqlJoinKind.Cross || join.Using.Count > 0) Together(IndexOf(SqlWalk.TablesOf(join.Left).Last()), IndexOf(SqlWalk.TablesOf(join.Right).First()));
        }

        foreach (var part in at.Place.Joins.Select(join => join.On).Append(at.Select.Where).Where(each => each is not null).SelectMany(each => SqlQueries.Ands(each!)))
        {
            var named = new HashSet<int>();
            foreach (var column in SqlWalk.Within(part, intoQueries: true).OfType<SqlColumn>())
            {
                // A name whose table cannot be told may be what joins them.
                if (at.Place.Scope.TableOf(column) is not { } of)
                {
                    if (SqlWalk.Within(part, intoQueries: false).Contains(column)) yield break;
                    continue;
                }

                if (of.Levels == 0) named.Add(tables.IndexOf(of.Table));
            }

            foreach (var index in named) Together(index, named.First());
            if (named.Count == 1 && part is SqlBinary { Sign: "=" or "==" } or SqlIn { Negated: false }) Together(named.First(), tables.Count);
        }

        // One row beside every other adds no rows, a function of rows reads the table beside it, and what a query in brackets or WITH makes is often made to be paired with everything.
        bool IsForAll(int index) => tables[index].Relation.IsOneRow || tables[index].Source is not SqlTable || tables[index].Relation is { IsTable: false, InFull: true };

        foreach (var join in at.Place.Joins.Where(each => each.Kind is SqlJoinKind.Comma || each is { Kind: SqlJoinKind.Inner, On: null, Using.Count: 0 }))
        {
            var left = SqlWalk.TablesOf(join.Left).Select(IndexOf).Where(index => !IsForAll(index)).ToList();
            var right = SqlWalk.TablesOf(join.Right).Select(IndexOf).Where(index => !IsForAll(index)).ToList();
            if (left.Count == 0 || right.Count == 0 || left.Any(one => right.Any(other => group[one] == group[other]))) continue;

            var links = left.SelectMany(one => right.SelectMany(other => LinksBetween(tables[one], tables[other]))).ToList();
            var (first, second) = (tables[left[^1]], tables[right[0]]);
            var change = links is [var link]
                ? new SqlChange($"Join them by `{link.Column}`", $"`{NameOf(link.Child)}.{link.Column}` holds the `{link.Key}` of the row of `{NameOf(link.Parent)}` it belongs to, as CREATE TABLE says.",
                    join.Kind == SqlJoinKind.Comma ? at.AndAlso(at.Select, Written(at, link)) : [SqlEdit.After(join.Right.Span, $" ON {Written(at, link)}")])
                : null;
            var rows = tables.Count == 2 ? at.Rows.Ask($"{at.Rows.Names(at.Place)}SELECT (SELECT COUNT(*) FROM {at.Script.Written(first.Source.Span)}), (SELECT COUNT(*) FROM {at.Script.Written(second.Source.Span)})", 1) : null;
            var isSure = links.Count > 0 || join.Kind != SqlJoinKind.Comma;
            yield return new SqlClaim("logic-sql-join-without-condition", join.WordSpan is { End: > 0 } word ? new SqlSpan(word.Start, join.Right.Span.End) : join.Right.Span,
                $"Nothing says which row of `{NameOf(second)}` belongs to which of `{NameOf(first)}`, so each row of one is put beside every row of the other" +
                (rows is [[long one1, long other1]] && one1 > 1 && other1 > 1 ? $": {one1} and {other1} rows make {one1 * other1} pairs" : ""), change)
            {
                Severity = isSure ? Severity.Error : Severity.Warning,
                Confidence = isSure ? Confidence.Likely : Confidence.Possible,
            };
            yield break;
        }
    }

    private static IEnumerable<SqlClaim> NaturalJoinOfOtherColumns(SqlCheckedPlace at)
    {
        foreach (var join in at.Place.Joins.Where(each => each.Natural))
        {
            var left = at.Place.Scope.Tables.Where(table => SqlWalk.TablesOf(join.Left).Contains(table.Source)).ToList();
            if (at.Place.Scope.Tables.FirstOrDefault(table => table.Source == join.Right) is not { Relation.InFull: true } right || left.Any(table => !table.Relation.InFull)) continue;

            var shared = right.Relation.Columns.Where(column => left.Any(table => table.Relation.Column(column.Name) is not null)).Select(column => column.Name).ToList();
            var links = left.SelectMany(table => LinksBetween(table, right)).ToList();
            if (shared.Count > 0 && (links.Count == 0 || links.Any(link => link.Column.Equals(link.Key, StringComparison.OrdinalIgnoreCase) && shared is [var only] && only.Equals(link.Key, StringComparison.OrdinalIgnoreCase)))) continue;

            var word = at.Script.Text.LastIndexOf("NATURAL", join.Right.Span.Start, StringComparison.OrdinalIgnoreCase);
            var change = links is [var link] && word >= 0
                ? new SqlChange($"Say that `{link.Column}` joins them", "ON names the columns, so a column added to a table later changes nothing.",
                    new SqlEdit(new SqlSpan(word, SkipSpace(at.Script.Text, word + "NATURAL".Length)), ""), SqlEdit.After(join.Right.Span, $" ON {Written(at, link)}"))
                : null;
            yield return new SqlClaim("logic-sql-natural-join", join.Right.Span,
                shared.Count == 0
                    ? $"NATURAL JOIN joins by the columns both tables have, and these have none of the same name, so each row of one is put beside every row of the other"
                    : $"NATURAL JOIN joins by every column both tables have, which here {(shared.Count == 1 ? "is" : "are")} {string.Join(", ", shared.Select(name => $"`{name}`"))}, and not by `{links[0].Column}`, which says whose row it is", change)
            {
                Severity = Severity.Error,
                Confidence = Confidence.Likely,
            };
        }
    }

    /// <summary>Two tables joined by their own keys, where a column of one refers to the other.</summary>
    private static IEnumerable<SqlClaim> JoinedByTheWrongColumn(SqlCheckedPlace at)
    {
        foreach (var test in at.Place.Joins.Select(join => join.On).Append(at.Select.Where).Where(each => each is not null).SelectMany(each => SqlQueries.Ands(each!)).OfType<SqlBinary>())
        {
            if (test is not { Sign: "=" or "==", Left: SqlColumn left, Right: SqlColumn right } || at.Place.Scope.TableOf(left) is not { } one || at.Place.Scope.TableOf(right) is not { } other || one.Table == other.Table) continue;
            bool IsItsKey(SqlVisible table, SqlColumn column) => table.Relation.PrimaryKey is [var key] && key.Equals(column.Name, StringComparison.OrdinalIgnoreCase);
            if (!IsItsKey(one.Table, left) || !IsItsKey(other.Table, right) || LinksBetween(one.Table, other.Table).ToList() is not [var link] || link.Column.Equals(link.Child.Relation.PrimaryKey[0], StringComparison.OrdinalIgnoreCase)) continue;

            var wrong = link.Child == one.Table ? left : right;
            var named = at.Script.Written(wrong.Span);
            yield return new SqlClaim("logic-sql-join-on-wrong-column", test.Span,
                $"{at.Said(test)} puts a row of `{NameOf(link.Child)}` beside the row of `{NameOf(link.Parent)}` whose number happens to be the same. Whose it is stands in `{link.Column}`, which refers to `{NameOf(link.Parent)}`",
                new SqlChange($"Join by `{link.Column}`", $"CREATE TABLE says that `{link.Column}` holds the `{link.Key}` of a row of `{NameOf(link.Parent)}`.",
                    new SqlEdit(wrong.Span, $"{(wrong.Table is null ? "" : named[..(named.LastIndexOf('.') + 1)])}{link.Column}")))
            {
                Severity = Severity.Error,
            };
        }
    }

    /// <summary>Two tables joined to the same one, each with many rows for it: every row of one is met once for each row of the other.</summary>
    private static IEnumerable<SqlClaim> CountedManyTimes(SqlCheckedPlace at)
    {
        var children = ManyOfOne(at);
        foreach (var many in children.GroupBy(each => each.Parent).Where(group => group.Select(each => each.Child).Distinct().Count() > 1))
        {
            var tables = many.Select(each => each.Child).Distinct().ToList();
            var repeated = at.Place.Everything.OfType<SqlCall>().Where(call => call is { Name: "count" or "sum" or "total", Distinct: false, IsOfEveryRow: false, Over: null, Arguments.Count: 1 })
                .Select(call => (Call: call, Table: OnlyTableOf(at, call.Arguments[0]))).Where(each => each.Table is not null && tables.Contains(each.Table)).ToList();
            if (repeated.Count == 0) continue;

            var (first, of) = (repeated[0].Call, repeated[0].Table!);
            var other = tables.First(table => table != of);
            if (of.Relation.PrimaryKey is not [var key]) continue;

            var name = at.NameFor(of, key);
            var grouped = at.Select.GroupBy.Count > 0 ? $"GROUP BY {string.Join(", ", at.Select.GroupBy.Select(at.Written))} " : "";
            var worst = at.Rows.QuestionOf(at.Place, $"COUNT({name}), COUNT(DISTINCT {name})", after: $"{grouped}HAVING COUNT({name}) > COUNT(DISTINCT {name}) ORDER BY 1 DESC") is { } asked ? at.Rows.Ask(asked, 1) : null;
            if (worst is { Count: 0 }) continue;

            bool CanCountItsKey((SqlCall Call, SqlVisible? Table) each) =>
                each is { Call: { Name: "count", Arguments: [SqlColumn column] }, Table.Relation.PrimaryKey: [_] } && at.Place.Scope.One(column) is { Of: { } seen } && seen.Relation.Column(column.Name)?.Facts.MayBeMissing == false;
            yield return new SqlClaim("logic-sql-counted-many-times", first.Span,
                $"`{NameOf(of)}` and `{NameOf(other)}` are both joined to `{NameOf(many.Key)}`, so each row of `{NameOf(of)}` is met once for every row of `{NameOf(other)}`, and {at.Said(first)} takes it each time" +
                (worst is [[long met, long real]] ? $": {SqlCheckedPlace.RowsOf(real)} of `{NameOf(of)}` {(real == 1 ? "is" : "are")} met {met} times in all here" : ""),
                repeated.All(CanCountItsKey)
                    ? new SqlChange("Count each row once", "DISTINCT leaves out a key that was counted already.", [.. repeated.Select(each => new SqlEdit(each.Call.Span, $"COUNT(DISTINCT {at.NameFor(each.Table!, each.Table!.Relation.PrimaryKey[0])})"))])
                    : null)
            {
                Severity = worst is null ? Severity.Warning : Severity.Error,
                Confidence = worst is null ? Confidence.Likely : Confidence.Certain,
            };
        }
    }

    /// <summary>A number of one table added up after a join with a table that has many rows for it: each is added once for every one of those.</summary>
    private static IEnumerable<SqlClaim> AddedManyTimes(SqlCheckedPlace at)
    {
        // Only of the table the query starts with: the price of an order's product is rightly added once for each order.
        if (SqlWalk.TablesOf(at.Select.From).FirstOrDefault() is not { } starts || at.Place.Joins.Count == 0) yield break;
        var many = ManyOfOne(at);
        foreach (var sum in at.Place.Everything.OfType<SqlCall>().Where(call => call is { Name: "sum" or "total" or "avg", Distinct: false, IsOfEveryRow: false, Over: null, Arguments: [not SqlConstant] }))
        {
            if (OnlyTableOf(at, sum.Arguments[0]) is not { Relation.PrimaryKey: [var key] } of || of.Source != starts || many.FirstOrDefault(each => each.Parent == of) is not { Child: { } child }) continue;

            var name = at.NameFor(of, key);
            var grouped = at.Select.GroupBy.Count > 0 ? $"GROUP BY {string.Join(", ", at.Select.GroupBy.Select(at.Written))} " : "";
            if (at.Rows.QuestionOf(at.Place, $"COUNT({name}), COUNT(DISTINCT {name})", after: $"{grouped}HAVING COUNT({name}) > COUNT(DISTINCT {name}) ORDER BY 1 DESC") is not { } asked ||
                at.Rows.Ask(asked, 1) is not [[long met, long real]]) continue;
            yield return new SqlClaim("logic-sql-added-many-times", sum.Span,
                $"Each row of `{NameOf(of)}` is met once for every row of `{NameOf(child)}` that belongs to it, and {at.Said(sum)} takes its value each time: {SqlCheckedPlace.RowsOf(real)} of `{NameOf(of)}` {(real == 1 ? "is" : "are")} met {met} times in all here")
            {
                Severity = Severity.Warning,
                Confidence = Confidence.Possible,
            };
        }
    }

    /// <summary>The tables that can have many rows for one row of another they are joined to by its key.</summary>
    private static List<(SqlVisible Child, string Column, SqlVisible Parent, string Key)> ManyOfOne(SqlCheckedPlace at)
    {
        var tests = at.Place.Joins.Select(join => join.On).Append(at.Select.Where).Where(each => each is not null).SelectMany(each => SqlQueries.Ands(each!)).ToList();
        var children = new List<(SqlVisible Child, string Column, SqlVisible Parent, string Key)>();
        foreach (var test in tests.OfType<SqlBinary>().Where(each => each is { Sign: "=" or "==", Left: SqlColumn, Right: SqlColumn }))
        {
            foreach (var (one, other) in new[] { ((SqlColumn)test.Left, (SqlColumn)test.Right), ((SqlColumn)test.Right, (SqlColumn)test.Left) })
            {
                if (at.Place.Scope.TableOf(one) is not { Levels: 0 } child || at.Place.Scope.TableOf(other) is not { Levels: 0 } parent || child.Table == parent.Table) continue;
                if (child.Table.Relation is not { InFull: true } || IsAKey(child.Table, one.Name) || !IsAKey(parent.Table, other.Name)) continue;
                children.Add((child.Table, one.Name, parent.Table, other.Name));
            }
        }

        return children;
    }

    private static bool IsAKey(SqlVisible table, string column) => table.Relation.IsOneRow || table.Relation.Keys.Any(key => key is [var only] && only.Equals(column, StringComparison.OrdinalIgnoreCase));

    private static SqlVisible? OnlyTableOf(SqlCheckedPlace at, SqlExpr expression)
    {
        var tables = SqlWalk.Within(expression, intoQueries: true).OfType<SqlColumn>().Select(column => at.Place.Scope.TableOf(column)?.Table).Distinct().ToList();
        return tables is [var only] ? only : null;
    }
}
