namespace FixFinder.Core.Sql;

/// <summary>One SELECT of a script - or the rows an UPDATE or a DELETE picks, as the SELECT that would pick them.</summary>
/// <param name="Around">The query it is written inside of, whose columns it can use, or null.</param>
/// <param name="Query">The query it is the rows of, or null for an UPDATE or a DELETE.</param>
internal sealed record SqlPlace(SqlStatement Statement, SqlSelect Select, SqlScope Scope, SqlQuery? Query, SqlPlace? Around, SqlCatalog Catalog)
{
    public SqlDialect Dialect => Catalog.Dialect;

    public SqlQueries Queries { get; } = new(Catalog);

    /// <summary>The joins it reads its rows from, the innermost first.</summary>
    public IReadOnlyList<SqlJoin> Joins { get; } = [.. SqlWalk.JoinsOf(Select.From)];

    public SqlFacts FactsOf(SqlExpr expression) => Queries.FactsOf(expression, Scope);

    /// <summary>The conditions that a row must all pass: WHERE's, and ON's of the joins that leave out what does not fit.</summary>
    public IEnumerable<SqlExpr> ConditionsOfARow =>
        (Select.Where is { } where ? SqlQueries.Ands(where) : []).Concat(Joins.Where(join => join is { On: not null, Kind: SqlJoinKind.Inner or SqlJoinKind.Comma or SqlJoinKind.Cross }).SelectMany(join => SqlQueries.Ands(join.On!)));

    /// <summary>Every expression written in it, and not in a query inside it.</summary>
    public IEnumerable<SqlExpr> Everything => Tops.SelectMany(top => SqlWalk.Within(top, intoQueries: false));

    /// <summary>The expressions at the top of its parts.</summary>
    public IEnumerable<SqlExpr> Tops
    {
        get
        {
            IEnumerable<SqlExpr?> tops =
            [
                .. Select.Results.Select(result => result.Value), .. Joins.Select(join => join.On), Select.Where, .. Select.GroupBy, Select.Having, .. OrderedBy.Select(order => order.Value),
                .. Query is null && Statement is SqlUpdate update ? update.Changes.Select(change => change.Value) : [],
            ];
            return tops.Where(top => top is not null)!;
        }
    }

    /// <summary>What its rows are put in order by. That of a query made of several selects is none of theirs.</summary>
    public IReadOnlyList<SqlOrder> OrderedBy => Query is { Body: SqlSelect } ? Query.OrderBy : [];

    public bool IsGrouped => Select.GroupBy.Count > 0 || Select.Having is not null || Select.Results.Any(result => SqlQueries.AggregatesIn(result.Value).Any());
}

/// <summary>Finds the SELECTs of a statement, those inside others included, each with what its names can stand for.</summary>
internal sealed class SqlPlaces(SqlCatalog catalog)
{
    private readonly SqlQueries _queries = new(catalog);

    public IReadOnlyList<SqlPlace> Of(SqlStatement statement)
    {
        var found = new List<SqlPlace>();
        Visit(statement, null, found);
        return found;
    }

    private void Visit(SqlStatement statement, SqlScope? around, List<SqlPlace> found)
    {
        switch (statement)
        {
            case SqlQueryStatement asked:
                Visit(statement, asked.Query, around, null, found);
                break;
            case SqlInsert { Source: { } source } put:
                Visit(statement, source, WithNames(put.With, around, statement, found), null, found);
                break;
            case SqlUpdate update:
                Visit(statement, Picked(update.Span, update.Table, update.From, update.Where), null, WithNames(update.With, around, statement, found), null, found);
                break;
            case SqlDelete delete:
                Visit(statement, Picked(delete.Span, delete.Table, delete.Using, delete.Where), null, WithNames(delete.With, around, statement, found), null, found);
                break;
            case SqlCreateView view:
                Visit(statement, view.Query, around, null, found);
                break;
            case SqlCreateTable { As: { } made }:
                Visit(statement, made, around, null, found);
                break;
            case SqlCreateTrigger trigger:
                var row = new SqlScope(around);
                foreach (var name in new[] { "new", "old" })
                    row.Tables.Add(new SqlVisible(name, catalog.Find(trigger.Table) ?? SqlRelation.NotKnown(trigger.Table), new SqlTable(trigger.Span, null, trigger.Table, name), MayHaveNoRow: false));
                foreach (var inner in trigger.Body) Visit(inner, row, found);
                break;
        }
    }

    private static SqlSelect Picked(SqlSpan span, SqlTable table, SqlSource? more, SqlExpr? where) =>
        new(span, false, [], more is null ? table : new SqlJoin(span, table, more, SqlJoinKind.Comma, false, null, []), where, [], null);

    private SqlScope? WithNames(IReadOnlyList<SqlCommonTable> with, SqlScope? around, SqlStatement statement, List<SqlPlace> found)
    {
        if (with.Count == 0) return around;
        var naming = new SqlQuery(statement.Span, with, false, new SqlRows(statement.Span, []), [], null, null);
        var scope = _queries.WithNames(naming, around);
        foreach (var common in with)
        {
            if (common.Body is SqlQuery body) Visit(statement, body, scope, null, found);
        }

        return scope;
    }

    private void Visit(SqlStatement statement, SqlQuery query, SqlScope? around, SqlPlace? outer, List<SqlPlace> found)
    {
        var scope = _queries.WithNames(query, around);
        foreach (var common in query.With)
        {
            if (common.Body is SqlQuery body) Visit(statement, body, scope, outer, found);
        }

        Visit(statement, query.Body, query, scope, outer, found);
    }

    private void Visit(SqlStatement statement, SqlQueryBody body, SqlQuery? query, SqlScope? around, SqlPlace? outer, List<SqlPlace> found)
    {
        switch (body)
        {
            case SqlSelect select:
                var place = new SqlPlace(statement, select, _queries.ScopeOf(select, around), query, outer, catalog);
                found.Add(place);

                // A query in FROM cannot see the tables beside it. One in a condition or a result can.
                foreach (var source in SqlWalk.TablesOf(select.From).OfType<SqlQuerySource>()) Visit(statement, source.Query, around, outer, found);
                foreach (var inner in place.Everything.SelectMany(SqlWalk.QueriesOf)) Visit(statement, inner, place.Scope, place, found);
                break;
            case SqlCompound compound:
                Visit(statement, compound.Left, query, around, outer, found);
                Visit(statement, compound.Right, query, around, outer, found);
                break;
            case SqlNested nested:
                Visit(statement, nested.Query, around, outer, found);
                break;
        }
    }
}
