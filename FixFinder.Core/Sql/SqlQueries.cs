namespace FixFinder.Core.Sql;

/// <summary>A table a query reads, under the name the query has for it.</summary>
/// <param name="Name">Its alias, or its own name where it has none; null for a query in brackets that was given none.</param>
/// <param name="MayHaveNoRow">Whether an outer join puts NULL in all its columns where it has no row that fits.</param>
internal sealed record SqlVisible(string? Name, SqlRelation Relation, SqlSource Source, bool MayHaveNoRow);

/// <summary>A column a name stands for.</summary>
/// <param name="Levels">How many queries out it was found: 0 for the query the name is written in.</param>
/// <param name="Of">The table it is a column of, or null for a name given to a result.</param>
internal sealed record SqlFound(SqlVisible? Of, SqlKnownColumn Column, int Levels);

/// <summary>What the names in a query can stand for: the columns of its tables, and past those what the query around it can see.</summary>
internal sealed class SqlScope(SqlScope? around)
{
    public SqlScope? Around => around;

    public List<SqlVisible> Tables { get; } = [];

    /// <summary>The queries WITH gives a name.</summary>
    public Dictionary<string, SqlRelation> Named { get; } = new(StringComparer.OrdinalIgnoreCase);

    public SqlRelation? Common(string name) => Named.GetValueOrDefault(name) ?? around?.Common(name);

    /// <summary>The columns a name can stand for in the nearest query that has any. None where a table it may be of is not known in full.</summary>
    public IReadOnlyList<SqlFound> Find(string? table, string column)
    {
        var levels = 0;
        for (var scope = this; scope is not null; scope = scope.Around, levels++)
        {
            var among = table is null ? scope.Tables : [.. scope.Tables.Where(visible => table.Equals(visible.Name, StringComparison.OrdinalIgnoreCase))];
            var found = among.Where(visible => visible.Relation.Column(column) is not null).Select(visible => new SqlFound(visible, scope.Seen(visible, visible.Relation.Column(column)!), levels)).ToList();
            if (found.Count > 0) return found;
            if (among.Any(visible => !visible.Relation.InFull)) return [];
        }

        return [];
    }

    /// <summary>The one column a name stands for, or null where there is none, or more than one, or it cannot be told.</summary>
    public SqlFound? One(SqlColumn column) => Find(column.Table, column.Name) is [var only] ? only : null;

    /// <summary>The table a name is a column of, and how many queries out. A name with a table written before it says so even where its columns are not known.</summary>
    public (SqlVisible Table, int Levels)? TableOf(SqlColumn column)
    {
        if (column.Table is null) return One(column) is { Of: { } of, Levels: var found } ? (of, found) : null;

        var levels = 0;
        for (var scope = this; scope is not null; scope = scope.Around, levels++)
        {
            var named = scope.Tables.Where(visible => column.Table.Equals(visible.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count > 0) return named.Count == 1 ? (named[0], levels) : null;
        }

        return null;
    }

    /// <summary>Whether every table a name could be a column of is known in full, here and in the queries around.</summary>
    public bool IsKnownInFull(string? table)
    {
        for (var scope = this; scope is not null; scope = scope.Around)
        {
            var among = table is null ? scope.Tables : [.. scope.Tables.Where(visible => table.Equals(visible.Name, StringComparison.OrdinalIgnoreCase))];
            if (among.Any(visible => !visible.Relation.InFull)) return false;
        }

        return true;
    }

    private readonly Dictionary<SqlVisible, HashSet<string>> _held = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether its rows are put into groups, each of which has a row in it: SUM of no row at all is NULL, and none of these is that.</summary>
    public bool IsInGroups { get; init; }

    /// <summary>Takes in that every row passes a condition, so that what the condition leaves out is missing in none of them.</summary>
    public void Passes(SqlExpr condition)
    {
        foreach (var column in SqlConditions.HeldWhere(condition))
        {
            if (TableOf(column) is { Levels: 0, Table: var table }) Holds(table, column.Name);
        }
    }

    public void Holds(SqlVisible table, string column)
    {
        if (!_held.TryGetValue(table, out var held)) _held[table] = held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        held.Add(column);
    }

    /// <summary>A column of a table as it is in the rows of this query. A table of which any column holds something has a row there.</summary>
    public SqlKnownColumn Seen(SqlVisible visible, SqlKnownColumn column)
    {
        var held = _held.GetValueOrDefault(visible);
        return held?.Contains(column.Name) == true ? column with { Facts = column.Facts with { MayBeMissing = false } }
            : held is null && visible.MayHaveNoRow ? column with { Facts = column.Facts with { MayBeMissing = true } }
            : column;
    }
}

/// <summary>Works out what the queries of a script see and give: which column each name is, what sort of value, and whether it can be NULL.</summary>
internal sealed class SqlQueries(SqlCatalog catalog)
{
    private static readonly HashSet<string> Aggregates = new(StringComparer.Ordinal)
    {
        "count", "sum", "avg", "min", "max", "total", "group_concat", "string_agg", "array_agg", "json_group_array", "json_group_object", "json_agg", "jsonb_agg", "listagg", "stddev", "stddev_pop", "stddev_samp",
        "variance", "var_pop", "var_samp", "bool_and", "bool_or", "every", "bit_and", "bit_or", "median", "percentile_cont", "percentile_disc", "mode", "count_big", "stdev", "var", "json_arrayagg", "json_objectagg", "any_value",
        "corr", "covar_pop", "covar_samp", "regr_slope", "regr_intercept", "regr_r2", "regr_count", "xmlagg", "bit_xor", "std", "approx_count_distinct", "json_object_agg", "jsonb_object_agg", "checksum_agg", "grouping",
    };

    /// <summary>Whether a call works out one value from a group's rows. In SQLite, min and max of several values are not one of these.</summary>
    public static bool IsAnAggregate(SqlExpr expression) =>
        expression is SqlCall { Over: null } call && (Aggregates.Contains(call.Name) && !(call.Name is "min" or "max" && call.Arguments.Count > 1) || call.OrderBy.Count > 0 || call.Filter is not null);

    /// <summary>The query's own aggregates: those not inside a query in brackets.</summary>
    public static IEnumerable<SqlCall> AggregatesIn(SqlExpr? expression) =>
        expression is null ? [] : SqlWalk.Within(expression, intoQueries: false).OfType<SqlCall>().Where(IsAnAggregate);

    // ---- Tables ----

    /// <summary>What the names in a select can stand for, in the rows that it gives.</summary>
    public SqlScope ScopeOf(SqlSelect select, SqlScope? around)
    {
        var scope = new SqlScope(around) { IsInGroups = select.GroupBy.Count > 0 && !select.HasGroupingSets };
        if (select.From is { } from) AddTables(from, scope, mayHaveNoRow: false);
        if (select.Where is { } where) scope.Passes(where);
        if (select.Having is { } having) scope.Passes(having);
        return scope;
    }

    public void AddTables(SqlSource source, SqlScope scope, bool mayHaveNoRow)
    {
        switch (source)
        {
            case SqlTable table:
                scope.Tables.Add(new SqlVisible(table.Alias ?? table.Name, RelationNamed(table, scope), table, mayHaveNoRow));
                break;
            case SqlQuerySource query:
                var given = RelationOf(query.Query, scope);
                scope.Tables.Add(new SqlVisible(query.Alias, query.Columns.Count > 0 ? Renamed(given, query.Columns) : given, query, mayHaveNoRow));
                break;
            case SqlFunctionSource call:
                scope.Tables.Add(new SqlVisible(call.Alias ?? call.Call.Name, SqlRelation.NotKnown(call.Alias), call, mayHaveNoRow));
                break;
            case SqlJoin join:
                var before = scope.Tables.Count;
                AddTables(join.Left, scope, mayHaveNoRow || join.Kind is SqlJoinKind.Right or SqlJoinKind.Full);
                AddTables(join.Right, scope, mayHaveNoRow || join.Kind is SqlJoinKind.Left or SqlJoinKind.Full);
                if (mayHaveNoRow || join.Kind is not (SqlJoinKind.Inner or SqlJoinKind.Comma or SqlJoinKind.Cross)) break;

                // Every row of this join has passed what it is joined by, and a name in USING is equal on both sides.
                if (join.On is { } on) scope.Passes(on);
                foreach (var table in scope.Tables.Skip(before).Where(visible => !visible.MayHaveNoRow))
                    foreach (var name in join.Using.Where(name => table.Relation.Column(name) is not null)) scope.Holds(table, name);
                break;
        }
    }

    public SqlRelation RelationNamed(SqlTable table, SqlScope? scope) =>
        (table.Schema is null ? scope?.Common(table.Name) : null) ?? catalog.Find(table.Name) ?? SqlRelation.NotKnown(table.Name);

    public static SqlRelation Renamed(SqlRelation relation, IReadOnlyList<string> names) => relation with
    {
        Columns = [.. names.Select((name, at) => at < relation.Columns.Count ? relation.Columns[at] with { Name = name } : new SqlKnownColumn(name, SqlFacts.Unknown))],
        InFull = true,
        Keys = [],
    };

    // ---- What a query gives ----

    public SqlRelation RelationOf(SqlQuery query, SqlScope? around)
    {
        var scope = WithNames(query, around);
        var given = RelationOf(query.Body, scope);
        var isOneRow = given.IsOneRow || query.Limit is SqlConstant { Value: 1.0 };
        return isOneRow == given.IsOneRow ? given : given with { IsOneRow = isOneRow };
    }

    /// <summary>A scope that holds what the query's WITH names, each seen by those after it, and by itself where it is recursive.</summary>
    public SqlScope WithNames(SqlQuery query, SqlScope? around)
    {
        var scope = new SqlScope(around);
        foreach (var common in query.With)
        {
            if (common.Body is not SqlQuery body)
            {
                scope.Named[common.Name] = SqlRelation.NotKnown(common.Name);
                continue;
            }

            // What a recursive table holds is settled by its first part; while that is worked out, it is not known.
            if (query.Recursive || catalog.Dialect is SqlDialect.SqlServer or SqlDialect.Oracle or SqlDialect.Any or SqlDialect.Sqlite && body.Body is SqlCompound)
                scope.Named[common.Name] = common.Columns.Count > 0 ? Renamed(SqlRelation.NotKnown(common.Name), common.Columns) : SqlRelation.NotKnown(common.Name);
            var given = RelationOf(body, scope);
            if (body.Body is SqlCompound) given = given with { Columns = [.. given.Columns.Select(column => column with { Facts = column.Facts with { MayBeMissing = null } })], IsOneRow = false };
            scope.Named[common.Name] = (common.Columns.Count > 0 ? Renamed(given, common.Columns) : given) with { Name = common.Name };
        }

        return scope;
    }

    private SqlRelation RelationOf(SqlQueryBody body, SqlScope scope)
    {
        switch (body)
        {
            case SqlSelect select:
                return RelationOf(select, scope);
            case SqlNested nested:
                return RelationOf(nested.Query, scope);
            case SqlRows rows:
                var width = rows.Rows.Count > 0 ? rows.Rows[0].Items.Count : 0;
                return new SqlRelation(null, [.. Enumerable.Range(1, width).Select(at => new SqlKnownColumn($"column{at}", Together([.. rows.Rows.Where(row => row.Items.Count >= at).Select(row => FactsOf(row.Items[at - 1], scope))])))], true)
                {
                    IsOneRow = rows.Rows.Count == 1,
                };
            case SqlCompound compound:
                var (left, right) = (RelationOf(compound.Left, scope), RelationOf(compound.Right, scope));
                return left with
                {
                    Name = null,
                    Keys = [],
                    IsOneRow = false,
                    Columns = [.. left.Columns.Select((column, at) => column with { Facts = at < right.Columns.Count ? Together([column.Facts, right.Columns[at].Facts]) : SqlFacts.Unknown })],
                };
            default:
                return SqlRelation.NotKnown(null);
        }
    }

    private static SqlFacts Together(IReadOnlyList<SqlFacts> all) => all.Count == 0
        ? SqlFacts.Unknown
        : new SqlFacts(all.Select(facts => facts.Kind).Distinct().Count() == 1 ? all[0].Kind : SqlKind.Unknown,
            all.Any(facts => facts.MayBeMissing == true) ? true : all.Any(facts => facts.MayBeMissing is null) ? null : false);

    private SqlRelation RelationOf(SqlSelect select, SqlScope around)
    {
        var scope = ScopeOf(select, around);
        var columns = new List<SqlKnownColumn>();
        var inFull = true;
        foreach (var result in select.Results)
        {
            if (result.Value is not SqlStar star)
            {
                columns.Add(new SqlKnownColumn(result.Name ?? (result.Value as SqlColumn)?.Name ?? "", FactsOf(result.Value, scope)));
                continue;
            }

            foreach (var table in scope.Tables.Where(visible => star.Table is null || star.Table.Equals(visible.Name, StringComparison.OrdinalIgnoreCase)))
            {
                inFull &= table.Relation.InFull;
                columns.AddRange(table.Relation.Columns.Select(column => new SqlKnownColumn(column.Name, scope.Seen(table, column).Facts)));
            }
        }

        var groupsAll = select.GroupBy.Count == 0 && !select.HasGroupingSets;
        return new SqlRelation(null, columns, inFull)
        {
            Keys = KeysOf(select, scope, columns),
            IsOneRow = groupsAll && select.Results.Any(result => AggregatesIn(result.Value).Any()) || IsOneRow(select, scope),
        };
    }

    private static IReadOnlyList<IReadOnlyList<string>> KeysOf(SqlSelect select, SqlScope scope, List<SqlKnownColumn> columns)
    {
        bool AreGiven(IReadOnlyList<string> key) => key.Count > 0 && key.All(name => columns.Any(column => column.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));

        // A group has one row, so what it is grouped by tells the rows apart.
        if (select.GroupBy.Count > 0 && !select.HasGroupingSets)
        {
            var groups = select.GroupBy.Select(each => (each as SqlColumn)?.Name).ToList();
            return groups.All(name => name is not null) && AreGiven([.. groups.Select(name => name!)]) ? [[.. groups.Select(name => name!)]] : [];
        }

        return scope.Tables is [var only] ? [.. only.Relation.Keys.Where(AreGiven)] : [];
    }

    /// <summary>Whether what a select asks for fits one row at most: a key given one value each, of the one table it reads.</summary>
    private static bool IsOneRow(SqlSelect select, SqlScope scope)
    {
        if (select.GroupBy.Count > 0) return false;
        if (scope.Tables.Count == 0) return true;
        return scope.Tables is [var only] && (only.Relation.IsOneRow || select.Where is not null && SettlesAKey(select.Where, only, scope));
    }

    /// <summary>Whether a condition gives every column of one of a table's keys one value: id = 3, id = customers.id.</summary>
    public static bool SettlesAKey(SqlExpr condition, SqlVisible table, SqlScope scope)
    {
        var settled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var each in Ands(condition))
        {
            if (each is not SqlBinary { Sign: "=" or "==" } same) continue;
            foreach (var (one, other) in new[] { (same.Left, same.Right), (same.Right, same.Left) })
            {
                if (one is SqlColumn column && scope.One(column) is { Levels: 0 } found && found.Of == table && !SqlWalk.Within(other, intoQueries: true).OfType<SqlColumn>().Any(used => scope.One(used) is not { } at || at.Levels == 0 && at.Of == table))
                    settled.Add(column.Name);
            }
        }

        return table.Relation.Keys.Any(key => key.Count > 0 && key.All(settled.Contains));
    }

    /// <summary>The conditions that must all hold.</summary>
    public static IEnumerable<SqlExpr> Ands(SqlExpr condition) =>
        condition is SqlBinary { Sign: "AND" } both ? Ands(both.Left).Concat(Ands(both.Right)) : [condition];

    /// <summary>The conditions one of which must hold.</summary>
    public static IEnumerable<SqlExpr> Ors(SqlExpr condition) =>
        condition is SqlBinary { Sign: "OR" } either ? Ors(either.Left).Concat(Ors(either.Right)) : [condition];

    // ---- Values ----

    public SqlFacts FactsOf(SqlExpr expression, SqlScope scope)
    {
        switch (expression)
        {
            case SqlConstant constant:
                return constant.Kind switch
                {
                    SqlConstantKind.Null => new SqlFacts(SqlKind.Unknown, true),
                    SqlConstantKind.Number => new SqlFacts(constant.IsWhole ? SqlKind.Whole : SqlKind.Fraction, false),
                    SqlConstantKind.Text => new SqlFacts(SqlKind.Text, false),
                    SqlConstantKind.True or SqlConstantKind.False => new SqlFacts(SqlKind.Truth, false),
                    _ => SqlFacts.Unknown,
                };
            case SqlColumn column:
                return scope.One(column)?.Column.Facts ?? SqlFacts.Unknown;
            case SqlUnary { Sign: "-" or "+" } signed:
                return FactsOf(signed.Operand, scope);
            case SqlUnary { Sign: "NOT" } denied:
                return new SqlFacts(SqlKind.Truth, FactsOf(denied.Operand, scope).MayBeMissing);
            case SqlBinary binary:
                return FactsOf(binary, FactsOf(binary.Left, scope), FactsOf(binary.Right, scope));
            case SqlIsNull or SqlExists:
                return new SqlFacts(SqlKind.Truth, false);
            case SqlBetween or SqlIn or SqlLike or SqlIs or SqlQuantified:
                return new SqlFacts(SqlKind.Truth, null);
            case SqlCollate collated:
                return FactsOf(collated.Value, scope);
            case SqlCast cast:
                return new SqlFacts(cast.Type.Name is "SIGNED" ? SqlKind.Whole : SqlCatalog.KindOf(cast.Type), FactsOf(cast.Value, scope).MayBeMissing);
            case SqlCase choice:
                var ways = choice.Branches.Select(branch => FactsOf(branch.Result, scope)).ToList();
                ways.Add(choice.Else is { } otherwise ? FactsOf(otherwise, scope) : new SqlFacts(ways[0].Kind, true));
                return OfOneOf(ways, [.. choice.Branches.Select(branch => branch.Result), choice.Else]);
            case SqlScalar scalar:
                var given = RelationOf(scalar.Query, scope);

                // A query in brackets that finds no row stands for NULL, and only one that works out an aggregate always has a row.
                var always = scalar.Query is { Body: SqlSelect { GroupBy.Count: 0, Having: null } of } && of.Results.Any(result => AggregatesIn(result.Value).Any());
                return given.Columns is [var only] ? new SqlFacts(only.Facts.Kind, always ? only.Facts.MayBeMissing : true) : SqlFacts.Unknown;
            case SqlCall call:
                return FactsOf(call, scope);
            default:
                return SqlFacts.Unknown;
        }
    }

    /// <summary>One of several values: NULL is written for none of them, and says nothing of what sort the others are.</summary>
    private static SqlFacts OfOneOf(IReadOnlyList<SqlFacts> ways, IReadOnlyList<SqlExpr?> written)
    {
        var kinds = ways.Where((_, at) => written[at] is not (null or SqlConstant { Kind: SqlConstantKind.Null })).Select(way => way.Kind).Distinct().ToList();
        return new SqlFacts(kinds.Count == 1 ? kinds[0] : SqlKind.Unknown, ways.Any(way => way.MayBeMissing == true) ? true : ways.Any(way => way.MayBeMissing is null) ? null : false);
    }

    private SqlFacts FactsOf(SqlBinary binary, SqlFacts left, SqlFacts right)
    {
        bool? either = left.MayBeMissing == true || right.MayBeMissing == true ? true : left.MayBeMissing is null || right.MayBeMissing is null ? null : false;
        switch (binary.Sign)
        {
            case "||":
                return new SqlFacts(SqlKind.Text, either);
            case "+" or "-" or "*" or "/" or "%" or "DIV" or "MOD":
                if (binary.Sign == "/" && catalog.Dialect is SqlDialect.MySql or SqlDialect.Oracle) return new SqlFacts(SqlKind.Decimal, either);
                var kind = (left.Kind, right.Kind) switch
                {
                    (SqlKind.Whole, SqlKind.Whole) => SqlKind.Whole,
                    (SqlKind.Fraction, SqlKind.Whole or SqlKind.Fraction or SqlKind.Decimal) or (SqlKind.Whole or SqlKind.Decimal, SqlKind.Fraction) => SqlKind.Fraction,
                    (SqlKind.Decimal, SqlKind.Whole or SqlKind.Decimal) or (SqlKind.Whole, SqlKind.Decimal) => SqlKind.Decimal,
                    _ => SqlKind.Unknown,
                };

                // In SQLite and MySQL, something divided by 0 is NULL.
                return new SqlFacts(kind, binary.Sign is "/" or "%" or "DIV" or "MOD" && either == false && binary.Right is not SqlConstant ? null : either);
            case "AND" or "OR" or "XOR":
                return new SqlFacts(SqlKind.Truth, either == false ? false : null);
            default:
                return new SqlFacts(binary.IsComparison ? SqlKind.Truth : SqlKind.Unknown, either);
        }
    }

    private SqlFacts FactsOf(SqlCall call, SqlScope scope)
    {
        var first = call.Arguments.Count > 0 ? FactsOf(call.Arguments[0], scope) : SqlFacts.Unknown;
        switch (call.Name)
        {
            case "count" or "count_big" or "row_number" or "rank" or "dense_rank":
                return new SqlFacts(SqlKind.Whole, false);

            case "sum":
                return new SqlFacts(first.Kind is SqlKind.Whole or SqlKind.Decimal or SqlKind.Fraction ? first.Kind : SqlKind.Unknown, MayBeOfNothing());
            case "avg":
                return new SqlFacts(catalog.Dialect == SqlDialect.SqlServer && first.Kind == SqlKind.Whole ? SqlKind.Whole : SqlKind.Fraction, MayBeOfNothing());
            case "min" or "max" when call.Arguments.Count == 1:
                return new SqlFacts(first.Kind, MayBeOfNothing());
            case "total":
                return new SqlFacts(SqlKind.Fraction, false);
            case "length" or "char_length" or "instr" or "unicode" or "ascii":
                return new SqlFacts(SqlKind.Whole, first.MayBeMissing);
            case "upper" or "lower" or "trim" or "ltrim" or "rtrim" or "replace" or "substr" or "substring" or "left" or "right" or "reverse":
                return new SqlFacts(SqlKind.Text, first.MayBeMissing);
            case "abs":
                return first;
            case "round" when call.Arguments.Count == 1 || catalog.Dialect is SqlDialect.Any or SqlDialect.Sqlite:
                return new SqlFacts(SqlKind.Fraction, first.MayBeMissing);
            case "coalesce" or "ifnull" or "nvl" or "isnull" when call.Arguments.Count > 1:
                var all = call.Arguments.Select(argument => FactsOf(argument, scope)).ToList();
                return new SqlFacts(all.Select(each => each.Kind).Distinct().Count() == 1 ? all[0].Kind : SqlKind.Unknown, all.Any(each => each.MayBeMissing == false) ? false : all.All(each => each.MayBeMissing == true) ? true : null);
            case "nullif":
                return new SqlFacts(first.Kind, true);
            case "iif" or "if" when call.Arguments.Count == 3:
                return OfOneOf([FactsOf(call.Arguments[1], scope), FactsOf(call.Arguments[2], scope)], [call.Arguments[1], call.Arguments[2]]);
            default:
                return SqlFacts.Unknown;
        }

        // Of no rows at all, or of rows with nothing in them, a sum is NULL. A group has a row, and a window's rows are not worked out.
        bool? MayBeOfNothing() => call.Over is not null ? null : scope.IsInGroups && call.Filter is null ? first.MayBeMissing : true;
    }
}
