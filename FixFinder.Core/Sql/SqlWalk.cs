namespace FixFinder.Core.Sql;

/// <summary>Goes through the parts of a statement.</summary>
internal static class SqlWalk
{
    /// <summary>An expression and everything in it.</summary>
    /// <param name="intoQueries">Whether the queries in brackets are gone into as well.</param>
    public static IEnumerable<SqlExpr> Within(SqlExpr expression, bool intoQueries)
    {
        var waiting = new Stack<SqlExpr>();
        waiting.Push(expression);
        while (waiting.TryPop(out var next))
        {
            yield return next;
            foreach (var part in PartsOf(next)) waiting.Push(part);
            if (!intoQueries) continue;
            foreach (var query in QueriesOf(next))
            {
                foreach (var part in ValuesOf(query)) waiting.Push(part);
            }
        }
    }

    /// <summary>The expressions written right inside another.</summary>
    public static IEnumerable<SqlExpr> PartsOf(SqlExpr expression)
    {
        IEnumerable<SqlExpr?> parts = expression switch
        {
            SqlUnary unary => [unary.Operand],
            SqlBinary binary => [binary.Left, binary.Right],
            SqlBetween between => [between.Value, between.Low, between.High],
            SqlIn among => [among.Value, .. among.Items ?? []],
            SqlLike like => [like.Value, like.Pattern, like.Escape],
            SqlIsNull missing => [missing.Value],
            SqlIs same => [same.Left, same.Right],
            SqlCase choice => [choice.Value, .. choice.Branches.SelectMany(branch => new[] { branch.Condition, branch.Result }), choice.Else],
            SqlCast cast => [cast.Value],
            SqlCollate collated => [collated.Value],
            SqlCall call => [.. call.Arguments, .. call.OrderBy.Select(order => order.Value), call.Filter, .. call.Over?.PartitionBy ?? [], .. call.Over?.OrderBy.Select(order => order.Value) ?? []],
            SqlQuantified many => [many.Left, many.Of],
            SqlRow row => row.Items,
            SqlForm form => form.Parts,
            _ => [],
        };
        return parts.Where(part => part is not null)!;
    }

    /// <summary>The queries written in brackets right inside an expression.</summary>
    public static IEnumerable<SqlQuery> QueriesOf(SqlExpr expression) => expression switch
    {
        SqlScalar scalar => [scalar.Query],
        SqlExists exists => [exists.Query],
        SqlIn { Query: { } query } => [query],
        SqlQuantified { Query: { } query } => [query],
        _ => [],
    };

    /// <summary>Every expression that stands at the top of some part of a query: its results, conditions, groups and orders, and those of the queries it reads.</summary>
    public static IEnumerable<SqlExpr> ValuesOf(SqlQuery query)
    {
        IEnumerable<SqlExpr?> own = [.. query.OrderBy.Select(order => order.Value), query.Limit, query.Offset];
        return own.Where(each => each is not null).Select(each => each!).Concat(query.With.Select(common => common.Body).OfType<SqlQuery>().SelectMany(ValuesOf)).Concat(ValuesOf(query.Body));
    }

    /// <summary>Every expression that stands at the top of some part of a statement.</summary>
    public static IEnumerable<SqlExpr> ValuesOf(SqlStatement statement) => statement switch
    {
        SqlQueryStatement asked => ValuesOf(asked.Query),
        SqlInsert put => [.. put.Source is { } source ? ValuesOf(source) : [], .. put.OnConflict.Select(change => change.Value), .. put.Returning.Select(result => result.Value), .. ValuesOf(put.With)],
        SqlUpdate update => [.. update.Changes.Select(change => change.Value), .. update.From is { } from ? ValuesOf(from) : [], .. Present(update.Where), .. update.Returning.Select(result => result.Value), .. ValuesOf(update.With)],
        SqlDelete delete => [.. delete.Using is { } others ? ValuesOf(others) : [], .. Present(delete.Where), .. delete.Returning.Select(result => result.Value), .. ValuesOf(delete.With)],
        SqlCreateTable table =>
            [.. table.Columns.SelectMany(column => Present(column.Default).Concat(Present(column.Check))), .. table.Rules.SelectMany(rule => Present(rule.Check)), .. table.As is { } made ? ValuesOf(made) : []],
        SqlCreateView view => ValuesOf(view.Query),
        SqlCreateIndex index => [.. index.Columns, .. Present(index.Where)],
        SqlCreateTrigger trigger => [.. Present(trigger.When), .. trigger.Body.SelectMany(ValuesOf)],
        _ => [],
    };

    private static IEnumerable<SqlExpr> ValuesOf(IReadOnlyList<SqlCommonTable> with) => with.Select(common => common.Body).OfType<SqlQuery>().SelectMany(ValuesOf);

    private static IEnumerable<SqlExpr> ValuesOf(SqlQueryBody body) => body switch
    {
        SqlSelect select => [.. select.Results.Select(result => result.Value), .. select.DistinctOn, .. Present(select.Where), .. select.GroupBy, .. Present(select.Having), .. select.From is { } from ? ValuesOf(from) : []],
        SqlCompound compound => ValuesOf(compound.Left).Concat(ValuesOf(compound.Right)),
        SqlRows rows => rows.Rows,
        SqlNested nested => ValuesOf(nested.Query),
        _ => [],
    };

    private static IEnumerable<SqlExpr> ValuesOf(SqlSource source) => source switch
    {
        SqlJoin join => [.. ValuesOf(join.Left), .. ValuesOf(join.Right), .. Present(join.On)],
        SqlQuerySource query => ValuesOf(query.Query),
        SqlFunctionSource call => [call.Call],
        _ => [],
    };

    private static IEnumerable<SqlExpr> Present(SqlExpr? expression) => expression is null ? [] : [expression];

    /// <summary>The selects of a body, with UNION and the like between them taken apart.</summary>
    public static IEnumerable<SqlSelect> SelectsOf(SqlQueryBody body) => body switch
    {
        SqlSelect select => [select],
        SqlCompound compound => SelectsOf(compound.Left).Concat(SelectsOf(compound.Right)),
        SqlNested nested => SelectsOf(nested.Query.Body),
        _ => [],
    };

    /// <summary>The joins of a source, the innermost first.</summary>
    public static IEnumerable<SqlJoin> JoinsOf(SqlSource? source) => source is SqlJoin join ? [.. JoinsOf(join.Left), .. JoinsOf(join.Right), join] : [];

    public static IEnumerable<SqlSource> TablesOf(SqlSource? source) => source switch
    {
        null => [],
        SqlJoin join => TablesOf(join.Left).Concat(TablesOf(join.Right)),
        _ => [source],
    };
}
