using FixFinder.Core.Checking;

namespace FixFinder.Core.Sql;

/// <summary>Mistakes with NULL, the value that is missing.</summary>
internal static partial class SqlChecks
{
    private static bool IsNull(SqlExpr expression) => expression is SqlConstant { Kind: SqlConstantKind.Null };

    /// <summary>Whether an expression is NULL for a row that has nothing in a table's columns.</summary>
    private static bool IsNullWithout(SqlExpr expression, Func<SqlColumn, bool> isMissing) => SqlConditions.MakingNull(expression).Any(isMissing);

    /// <summary>Whether a condition cannot be true for a row that has nothing in a table's columns. IS NOT NULL is left out: whoever writes it means it.</summary>
    private static bool NeedsARowOf(SqlExpr condition, Func<SqlColumn, bool> isMissing) => condition switch
    {
        SqlBinary { Sign: "AND" } both => NeedsARowOf(both.Left, isMissing) || NeedsARowOf(both.Right, isMissing),
        SqlBinary { Sign: "OR" } either => NeedsARowOf(either.Left, isMissing) && NeedsARowOf(either.Right, isMissing),
        SqlBinary { IsComparison: true } test => IsNullWithout(test.Left, isMissing) || IsNullWithout(test.Right, isMissing),
        SqlBetween between => IsNullWithout(between.Value, isMissing),
        SqlIn among => IsNullWithout(among.Value, isMissing),
        SqlLike like => IsNullWithout(like.Value, isMissing),
        _ => false,
    };

    private static IEnumerable<SqlClaim> EqualsNull(SqlCheckedPlace at)
    {
        foreach (var test in at.Place.Everything.OfType<SqlBinary>().Where(each => each.IsComparison))
        {
            var value = IsNull(test.Right) ? test.Left : IsNull(test.Left) ? test.Right : null;
            if (value is null || IsNull(value)) continue;

            var differs = test.Sign is "<>" or "!=";
            var isSame = test.Sign is "=" or "==";
            var found = (isSame || differs) && test == at.Select.Where && value is SqlColumn ? at.Rows.QuestionOf(at.Place, "COUNT(*)", $"{at.Written(value)} IS {(differs ? "NOT " : "")}NULL") : null;
            var left = found is null ? null : at.Rows.Number(found);
            yield return new SqlClaim("logic-sql-equals-null", test.Span,
                $"{at.Said(test)} is never true, not even where {at.Said(value)} is NULL: a comparison with NULL gives NULL, which is not true" +
                (left > 0 ? $". {SqlCheckedPlace.RowsOf(left.Value)} with {(differs ? "a value" : "NULL")} there {(left == 1 ? "is" : "are")} not found" : ""),
                isSame || differs
                    ? new SqlChange($"Ask with IS {(differs ? "NOT " : "")}NULL", "IS is the one test that NULL can pass.", new SqlEdit(test.Span, $"{at.Written(value)} IS {(differs ? "NOT " : "")}NULL"))
                    : null)
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }

        foreach (var among in at.Place.Everything.OfType<SqlIn>().Where(each => each is { Negated: false, Items: not null }))
        {
            if (among.Items!.FirstOrDefault(IsNull) is not { } missing || among.Items!.All(IsNull)) continue;
            yield return new SqlClaim("logic-sql-equals-null", missing.Span,
                $"The NULL in the list of {at.Said(among)} matches nothing: IN compares with =, and nothing is equal to NULL, not even a missing {at.Said(among.Value)}")
            {
                Confidence = Confidence.Certain,
            };
        }
    }

    private static IEnumerable<SqlClaim> CaseWhenNull(SqlCheckedPlace at)
    {
        foreach (var choice in at.Place.Everything.OfType<SqlCase>().Where(each => each.Value is not null))
        {
            if (choice.Branches.FirstOrDefault(branch => IsNull(branch.Condition)) is not { } never) continue;

            // CASE city WHEN 'x' ... asks city = 'x' each time, so each can be asked in full, and the NULL one with IS.
            var value = at.Written(choice.Value!);
            var edits = new List<SqlEdit> { new(new SqlSpan(choice.Value!.Whole.Start, SkipSpace(at.Script.Text, choice.Value.Whole.End)), "") };
            edits.AddRange(choice.Branches.Select(branch => IsNull(branch.Condition) ? new SqlEdit(branch.Condition.Whole, $"{value} IS NULL") : SqlEdit.Before(branch.Condition.Whole, $"{value} = ")));
            yield return new SqlClaim("logic-sql-case-when-null", never.Condition.Span,
                $"`WHEN NULL` is never chosen: CASE {value} compares {at.Said(choice.Value)} with each value as = does, and nothing is equal to NULL",
                choice.Value is SqlColumn ? new SqlChange("Ask each WHEN in full, and the missing one with IS NULL", "A CASE with no value after it takes any condition, IS NULL among them.", edits) : null)
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    private static int SkipSpace(string text, int from)
    {
        while (from < text.Length && char.IsWhiteSpace(text[from])) from++;
        return from;
    }

    private static IEnumerable<SqlClaim> NotInWithNull(SqlCheckedPlace at)
    {
        foreach (var among in at.Place.Everything.OfType<SqlIn>().Where(each => each.Negated))
        {
            if (among.Items is { } items)
            {
                if (items.FirstOrDefault(IsNull) is { } missing)
                {
                    yield return new SqlClaim("logic-sql-not-in-null", missing.Span,
                        $"{at.Said(among)} is never true: the list holds NULL, and whether a value differs from NULL is not known, so NOT IN never says yes")
                    {
                        Severity = Severity.Error,
                        Confidence = Confidence.Certain,
                    };
                }

                continue;
            }

            if (among.Query is not { } query || at.Place.Queries.RelationOf(query, at.Place.Scope) is not { Columns: [var given] } || given.Facts.MayBeMissing != true) continue;

            var asked = at.Script.Written(query.Span);
            var all = at.Rows.Number($"{at.Rows.Names(at.Place)}SELECT COUNT(*) FROM ({asked})");
            var empty = all is null ? null : at.Rows.Number($"{at.Rows.Names(at.Place)}SELECT COUNT(*) FROM (WITH given (value) AS ({asked}) SELECT value FROM given) WHERE value IS NULL");

            // The rows are there and none of them is NULL: what the query gives today is right, and nothing says it will not stay so.
            if (all > 0 && empty == 0) continue;

            var of = query.Body as SqlSelect;
            var change = query is { Body: SqlSelect { Results: [{ Value: SqlColumn column }], From: not null } select }
                ? new SqlChange("Leave the missing values out of the list", "With no NULL in it, NOT IN can tell a value that is not there.", at.AndAlso(select, $"{at.Written(column)} IS NOT NULL"))
                : null;
            var what = of?.Results is [var only] ? at.Said(only.Value) : "a value";
            yield return empty > 0
                ? new SqlClaim("logic-sql-not-in-null", among.Span,
                    $"{what} is NULL in {(all == 1 ? "the one row" : empty == all ? $"all {all} rows" : $"{empty} of the {SqlCheckedPlace.RowsOf(all!.Value)}")} the query in brackets gives, so NOT IN is never true here: whether a value differs from NULL is not known", change)
                {
                    Severity = Severity.Error,
                    Confidence = Confidence.Certain,
                }
                : new SqlClaim("logic-sql-not-in-null", among.Span, $"{what} can be NULL, and with one NULL among the rows the query in brackets gives, NOT IN is never true", change)
                {
                    Confidence = Confidence.Possible,
                };
        }
    }

    private static string ColumnNamed(string name) => $"\"{name.Replace("\"", "\"\"")}\"";

    private static IEnumerable<SqlClaim> ExistsOfAnAggregate(SqlCheckedPlace at)
    {
        foreach (var exists in at.Place.Everything.OfType<SqlExists>())
        {
            if (exists.Query is not { Body: SqlSelect { GroupBy.Count: 0, Having: null, HasGroupingSets: false } select, Limit: null, Offset: null } || select.Results.SelectMany(result => SqlQueries.AggregatesIn(result.Value)).FirstOrDefault() is not { } counted) continue;
            yield return new SqlClaim("logic-sql-exists-count", exists.Span,
                $"The query inside EXISTS always gives one row, even where nothing is found - {at.Said(counted)} is then a row that holds {(counted.Name == "count" ? "0" : "NULL")} - so EXISTS is always true",
                new SqlChange("Ask for the rows themselves", "EXISTS then finds a row only where there is one.", new SqlEdit(new SqlSpan(select.Results[0].Span.Start, select.Results[^1].Span.End), "1")))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    // ---- What an outer join keeps ----

    private static IEnumerable<(SqlJoin Join, SqlVisible Table)> OuterTables(SqlCheckedPlace at) => at.Place.Joins.Where(join => join.Kind == SqlJoinKind.Left)
        .SelectMany(join => SqlWalk.TablesOf(join.Right).Select(source => (join, at.Place.Scope.Tables.FirstOrDefault(visible => visible.Source == source)))).Where(each => each.Item2 is not null)!;

    private static Func<SqlColumn, bool> IsOf(SqlCheckedPlace at, SqlVisible table) => column => at.Place.Scope.TableOf(column) is { Levels: 0 } found && found.Table == table;

    /// <summary>A column of a table that is NULL only where the table has no row: its key, or the one it is joined by.</summary>
    private static string? NeverMissingIn(SqlCheckedPlace at, SqlJoin join, SqlVisible table)
    {
        if (table.Relation.PrimaryKey is [var key]) return key;
        return (join.On is { } on ? SqlQueries.Ands(on) : []).OfType<SqlBinary>().Where(test => test.Sign is "=" or "==").SelectMany(test => new[] { test.Left, test.Right }).OfType<SqlColumn>()
            .FirstOrDefault(column => IsOf(at, table)(column))?.Name;
    }

    private static IEnumerable<SqlClaim> OuterJoinUndone(SqlCheckedPlace at)
    {
        if (at.Select.Where is not { } where) yield break;

        foreach (var (join, table) in OuterTables(at))
        {
            var isMissing = IsOf(at, table);
            if (SqlQueries.Ands(where).FirstOrDefault(part => NeedsARowOf(part, isMissing)) is not { } part) continue;

            var without = at.Without(where, part);
            var moved = join.On is { } on && without is not null
                ? new SqlChange("Move the condition into ON", $"ON says which rows of {at.Said(table.Source.Span)} fit, and the rows that none fits stay in the result.",
                    on is SqlBinary { Sign: "OR", IsInBrackets: false }
                        ? [SqlEdit.Before(on.Whole, "("), SqlEdit.After(on.Whole, $") AND {at.Written(part)}"), without]
                        : [SqlEdit.After(on.Whole, $" AND {at.Written(part)}"), without])
                : null;
            var key = NeverMissingIn(at, join, table);
            var lost = key is null ? null : at.Rows.QuestionOf(at.Place, "COUNT(*)", $"{at.NameFor(table, key)} IS NULL") is { } asked ? at.Rows.Number(asked) : null;
            yield return new SqlClaim("logic-sql-left-join-undone", part.Span,
                $"LEFT JOIN keeps the rows that have no {at.Said(table.Source.Span)}, with NULL in its columns, and {at.Said(part)} then drops every one of them, as it is never true of NULL" +
                (lost > 0 ? $": {SqlCheckedPlace.RowsOf(lost.Value)} here" : ""), moved)
            {
                Severity = lost == 0 ? Severity.Suggestion : Severity.Warning,
                Confidence = lost == 0 ? Confidence.Possible : Confidence.Likely,
            };
        }
    }

    private static IEnumerable<SqlClaim> EmptyRowCounted(SqlCheckedPlace at)
    {
        if (at.Select.GroupBy.Count == 0 || at.Select.HasGroupingSets || OuterTables(at).ToList() is not [var (join, table)]) yield break;
        var counted = at.Place.Everything.OfType<SqlCall>().Where(call => call is { Name: "count", IsOfEveryRow: true, Over: null, Filter: null }).ToList();
        if (counted.Count == 0) yield break;

        // Grouped by the joined table's own column, a group of its missing rows is one that was asked for.
        var isMissing = IsOf(at, table);
        if (at.Select.GroupBy.Any(group => SqlWalk.Within(group, intoQueries: false).OfType<SqlColumn>().Any(isMissing))) yield break;
        if (at.Select.Where is { } where && (SqlQueries.Ands(where).Any(part => NeedsARowOf(part, isMissing)) || SqlWalk.Within(where, intoQueries: false).OfType<SqlIsNull>().Any(test => test.Value is SqlColumn column && isMissing(column)))) yield break;
        if (at.Place.Everything.OfType<SqlCall>().Any(call => call is { Name: "count", IsOfEveryRow: false } && call.Arguments.OfType<SqlColumn>().Any(isMissing))) yield break;
        if (NeverMissingIn(at, join, table) is not { } key) yield break;

        var name = at.NameFor(table, key);
        var empty = at.Rows.QuestionOf(at.Place, "COUNT(*)", at.Select.Where is { } own ? $"({at.Written(own)}) AND {name} IS NULL" : $"{name} IS NULL") is { } asked ? at.Rows.Number(asked) : null;
        yield return new SqlClaim("logic-sql-count-star-left-join", counted[0].Span,
            $"COUNT(*) counts rows, and LEFT JOIN gives one row even where there is no {at.Said(table.Source.Span)}, so a group with none is counted as 1" +
            (empty > 0 ? $": {SqlCheckedPlace.RowsOf(empty.Value)} here {(empty == 1 ? "is" : "are")} counted that way" : ""),
            new SqlChange($"Count {table.Name}'s own rows", $"COUNT of a column leaves out the rows where it is NULL, and `{key}` is NULL only where there is no row.", [.. counted.Select(call => new SqlEdit(call.Span, $"COUNT({name})"))]))
        {
            Severity = empty == 0 ? Severity.Suggestion : Severity.Error,
            Confidence = empty == 0 ? Confidence.Possible : Confidence.Likely,
        };
    }

    /// <summary>A sum or a text that is NULL because a part of it is, in a row the query shows.</summary>
    private static IEnumerable<SqlClaim> MissingInASum(SqlCheckedPlace at)
    {
        if (at.Place is not { Around: null, Query: not null } || at.Place.IsGrouped) yield break;

        foreach (var result in at.Select.Results)
        {
            if (result.Value is not SqlBinary { Sign: "+" or "-" or "||" } sum || sum.Sign == "||" && at.Dialect == SqlDialect.Oracle) continue;
            var parts = Chain(sum, sum.Sign == "||" ? ["||"] : ["+", "-"]).ToList();
            var maybe = parts.OfType<SqlColumn>().Where(column => at.Place.FactsOf(column) is { MayBeMissing: true } facts && (sum.Sign == "||" ? facts.Kind is SqlKind.Text or SqlKind.Unknown : facts.IsNumber)).ToList();
            if (maybe.Count != 1 || parts.Count(part => at.Place.FactsOf(part).MayBeMissing != false) != 1) continue;

            var column = maybe[0];
            var empty = at.Rows.QuestionOf(at.Place, $"COUNT(*) - COUNT({at.Written(column)}), COUNT(*)") is { } asked ? at.Rows.Ask(asked, 1) : null;
            if (empty is not [[long and > 0 and var missing, long all]] || missing == all) continue;

            var instead = sum.Sign == "||" ? "''" : "0";
            yield return new SqlClaim("logic-sql-missing-in-a-sum", result.Value.Span,
                $"{at.Said(column)} is NULL in {missing} of the {SqlCheckedPlace.RowsOf(all)}, and {(sum.Sign == "||" ? "the whole text" : "the whole sum")} is NULL there, not the part that is known",
                new SqlChange($"Use {instead} where there is no value", $"COALESCE gives the first of its values that is not NULL. Where a missing `{column.Name}` means something else, leave the NULL.",
                    new SqlEdit(column.Whole, $"COALESCE({at.Written(column)}, {instead})")))
            {
                Severity = sum.Sign == "||" ? Severity.Warning : Severity.Suggestion,
                Confidence = Confidence.Possible,
            };
        }
    }

    /// <summary>The values put together by some signs: a, b and c of a + b - c.</summary>
    private static IEnumerable<SqlExpr> Chain(SqlExpr expression, IReadOnlyList<string> signs) =>
        expression is SqlBinary binary && signs.Contains(binary.Sign) ? Chain(binary.Left, signs).Concat(Chain(binary.Right, signs)) : [expression];
}
