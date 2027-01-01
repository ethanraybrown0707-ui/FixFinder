using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Sql;

/// <summary>The changes for a statement SQLite can read and not run: a name nothing has, a function in the wrong place, rows a table does not take.</summary>
internal static partial class SqlRepairs
{
    [GeneratedRegex(@"^no such table: (?:(?<schema>\w+)\.)?(?<name>\S+)$")]
    private static partial Regex NoTable();

    [GeneratedRegex(@"^no such column: ""?(?:(?<table>[^."" ]+)\.)?(?<name>[^."" ]+)""?(?: - .*)?$")]
    private static partial Regex NoColumn();

    [GeneratedRegex(@"^table (?<table>\S+) has no column named (?<name>\S+)$|^unknown column ""(?<name>[^""]+)"" in foreign key definition$")]
    private static partial Regex NoColumnInTable();

    [GeneratedRegex(@"^no such function: (?<name>\S+)$")]
    private static partial Regex NoFunction();

    [GeneratedRegex(@"^ambiguous column name: (?<name>\S+)$")]
    private static partial Regex Ambiguous();

    [GeneratedRegex(@"^table (?<table>\S+) has (?<columns>\d+) columns? but (?<values>\d+) values? (?:was|were) supplied$")]
    private static partial Regex WrongCount();

    [GeneratedRegex(@"^(?<values>\d+) values for (?<columns>\d+) columns$")]
    private static partial Regex NotAsNamed();

    [GeneratedRegex(@"^UNIQUE constraint failed: (?<table>[^.]+)\.(?<column>[^,.]+)$")]
    private static partial Regex NotUnique();

    internal static string? Near(string written, IEnumerable<string?> names)
    {
        var all = names.OfType<string>().Where(name => !IsNamedAfter(name, written)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var nearest = CodeText.Nearest(written.ToLowerInvariant(), all.Select(name => name.ToLowerInvariant()));

        // customer for customers, order for orders: two letters apart in a short name is too far for a slip of the keys, and not for an s left out.
        nearest ??= all.Where(name => name.Equals($"{written}s", StringComparison.OrdinalIgnoreCase) || written.Equals($"{name}s", StringComparison.OrdinalIgnoreCase)).Select(name => name.ToLowerInvariant()).SingleOrDefaultOfMany();
        return nearest is null ? null : all.First(name => name.Equals(nearest, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether one of two names is the other with more before or after it, as UkOrders is Orders: that is no slip of the keys.</summary>
    private static bool IsNamedAfter(string one, string other)
    {
        var (whole, part) = one.Length >= other.Length ? (one, other) : (other, one);
        return whole.Length - part.Length >= 2 && !whole.Equals($"{part}es", StringComparison.OrdinalIgnoreCase)
            && (whole.StartsWith(part, StringComparison.OrdinalIgnoreCase) || whole.EndsWith(part, StringComparison.OrdinalIgnoreCase));
    }

    private static string? SingleOrDefaultOfMany(this IEnumerable<string> names) => names.Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;

    /// <summary>The place a name is written in the statement at the error, or the first place it is.</summary>
    private static SqlToken? Of(SqlRefused at, string name)
    {
        bool IsIt(SqlToken token) => token.Kind is SqlTokenKind.Word or SqlTokenKind.Name && token.Text.Equals(name, StringComparison.OrdinalIgnoreCase);
        for (var ahead = 0; ahead <= 2; ahead++)
        {
            if (IsIt(at.Token(ahead))) return at.Token(ahead);
        }

        return at.Tokens.Where(IsIt).Select(token => (SqlToken?)token).FirstOrDefault();
    }

    /// <summary>The tables a statement reads, each under the name it goes by there.</summary>
    private static IReadOnlyList<(string Name, SqlRelation Table)> TablesIn(SqlRefused at) =>
    [
        .. new SqlPlaces(at.Catalog).Of(at.Statement).SelectMany(place => place.Scope.Tables).Where(table => table.Name is not null).Select(table => (table.Name!, table.Relation)).DistinctBy(each => each.Item1.ToLowerInvariant()),
    ];

    public static SqlChange? NearestTable(SqlRefused at)
    {
        if (NoTable().Match(at.Message) is not { Success: true } said || Of(at, said.Groups["name"].Value) is not { } token) return null;
        return Near(token.Text, at.Catalog.Relations.Select(table => table.Name)) is { } near
            ? TakenWithTheRest(at, new SqlChange($"Write {near}", $"No table or view is named {token.Text}, and {near} is the nearest there is.", new SqlEdit(token.Span, near)))
            : null;
    }

    public static SqlChange? NearestColumn(SqlRefused at)
    {
        if (NoColumnInTable().Match(at.Message) is { Success: true } missing && Of(at, missing.Groups["name"].Value) is { } written)
        {
            var table = missing.Groups["table"].Success ? at.Catalog.Find(missing.Groups["table"].Value) : null;
            var columns = table?.Columns.Select(column => column.Name) ?? at.Tokens.Where(IsAWord).Select(token => token.Text).Where(name => !name.Equals(written.Text, StringComparison.OrdinalIgnoreCase));
            return Near(written.Text, columns) is { } nearest
                ? TakenWithTheRest(at, new SqlChange($"Write {nearest}", $"{(table is null ? "The table" : table.Name)} has no column named {written.Text}, and {nearest} is the nearest it has.", new SqlEdit(written.Span, nearest)))
                : null;
        }

        if (NoColumn().Match(at.Message) is not { Success: true } said || Of(at, said.Groups["name"].Value) is not { } token) return null;
        var tables = TablesIn(at);
        if (said.Groups["table"] is { Success: true, Value: var of })
        {
            if (tables.FirstOrDefault(each => each.Name.Equals(of, StringComparison.OrdinalIgnoreCase)) is not { Table: { } named }) return null;
            tables = [(of, named)];
        }

        return Near(token.Text, tables.SelectMany(each => each.Table.Columns).Select(column => column.Name).Concat(AlteredTable(at))) is { } near
            ? TakenWithTheRest(at, new SqlChange($"Write {near}", $"No column here is named {token.Text}, and {near} is the nearest there is.", new SqlEdit(token.Span, near)))
            : null;
    }

    private static IEnumerable<string?> AlteredTable(SqlRefused at) => at.Statement is SqlAlterTable altered && at.Catalog.Find(altered.Table) is { } table ? table.Columns.Select(column => column.Name) : [];

    /// <summary>customers.name where customers goes by the name c: the table's own name is not known there.</summary>
    public static SqlChange? NameTheTableGoesBy(SqlRefused at)
    {
        if (NoColumn().Match(at.Message) is not { Success: true } said || said.Groups["table"] is not { Success: true, Value: var of } || Of(at, of) is not { } token) return null;
        var tables = TablesIn(at);
        if (tables.Any(each => each.Name.Equals(of, StringComparison.OrdinalIgnoreCase))) return null;
        var column = said.Groups["name"].Value;
        var meant = tables.Where(each => of.Equals(each.Table.Name, StringComparison.OrdinalIgnoreCase)).ToList() is { Count: > 0 } renamed ? renamed : [.. tables.Where(each => each.Table.Column(column) is not null)];
        return meant is [var only]
            ? TakenWithTheRest(at, new SqlChange($"Write {only.Name}.{column}", of.Equals(only.Table.Name, StringComparison.OrdinalIgnoreCase)
                ? $"{of} goes by the name {only.Name} in this statement, and by no other."
                : $"No table here goes by the name {of}, and only {only.Name} has a column named {column}.", new SqlEdit(token.Span, only.Name)))
            : null;
    }

    /// <summary>WHERE city = Leeds: a word with no quotes is a name, and no column has it.</summary>
    public static SqlChange? TextInQuotes(SqlRefused at)
    {
        if (NoColumn().Match(at.Message) is not { Success: true } said || said.Groups["table"].Success || Of(at, said.Groups["name"].Value) is not { Kind: SqlTokenKind.Word } token) return null;
        var index = at.Tokens.ToList().FindIndex(each => each.Start == token.Start);
        var isGiven = at.Statement is SqlInsert && !at.Tokens.Take(index).Any(each => each.Is("SELECT"));
        if (index < 1 || !isGiven && !at.Tokens[index - 1].IsSign("=") && !at.Tokens[index - 1].IsSign("<>") && !at.Tokens[index - 1].IsSign("!=") && !at.Tokens[index - 1].Is("LIKE")) return null;

        // New York: the words up to the next sign or word of SQL's own are one text.
        var last = index;
        while (last + 1 < at.Tokens.Count && IsAWord(at.Tokens[last + 1]) && !IsKeyword(at.Tokens[last + 1])) last++;
        return TakenWithTheRest(at, new SqlChange("Put the text in single quotes", $"Without quotes {token.Text} is the name of a column, and no table here has one named so.",
            new SqlEdit(new SqlSpan(token.Start, token.Start), "'"), new SqlEdit(new SqlSpan(at.Tokens[last].End, at.Tokens[last].End), "'")));
    }

    /// <summary>SELECT name customers: with no FROM, no table is read, and name is a column of none.</summary>
    public static SqlChange? FromLeftOut(SqlRefused at)
    {
        if (!NoColumn().IsMatch(at.Message) || at.Tokens.Count < 3 || !at.Tokens[0].Is("SELECT") || at.Tokens.Any(token => token.Is("FROM"))) return null;
        return at.Tokens.Skip(2).FirstOrDefault(token => IsAWord(token) && at.Catalog.Find(token.Text) is not null) is { Text.Length: > 0 } table
            ? Taken(at, new SqlChange("Put FROM in", $"With no FROM the query reads no table, and {table.Text} is taken for another name of the column before it.", new SqlEdit(new SqlSpan(table.Start, table.Start), "FROM ")))
            : null;
    }

    public static SqlChange? NearestFunction(SqlRefused at)
    {
        if (NoFunction().Match(at.Message) is not { Success: true } said || Of(at, said.Groups["name"].Value) is not { } token) return null;
        var functions = at.Ask("SELECT DISTINCT name FROM pragma_function_list")?.Select(row => row[0] as string).Where(name => name is not null && Regex.IsMatch(name, @"^[a-z]\w*$")) ?? [];
        return Near(token.Text, functions) is { } near
            ? TakenWithTheRest(at, new SqlChange($"Write {(token.Text.Any(char.IsUpper) ? near.ToUpperInvariant() : near)}", $"SQLite has no function named {token.Text}, and {near} is the nearest it has.",
                new SqlEdit(token.Span, token.Text.Any(char.IsUpper) ? near.ToUpperInvariant() : near)))
            : null;
    }

    /// <summary>A column several of the tables have: it is written with the table it is of.</summary>
    public static SqlChange? SayWhoseColumn(SqlRefused at)
    {
        if (Ambiguous().Match(at.Message) is not { Success: true } said || Of(at, said.Groups["name"].Value) is not { } token) return null;
        var having = TablesIn(at).Where(each => each.Table.Column(token.Text) is not null).ToList();
        if (having.Count < 2) return null;
        return TakenWithTheRest(at, new SqlChange($"Write {having[0].Name}.{token.Text}", $"{SqlProgram.Listed(having.Select(each => each.Name))} each have a column named {token.Text}, so it has to be said whose is meant. " +
            $"{having[0].Name} is the first the query reads; write {having[1].Name}.{token.Text} where that one is meant.", new SqlEdit(new SqlSpan(token.Start, token.Start), $"{having[0].Name}.")));
    }

    /// <summary>WHERE COUNT(*) > 1: WHERE picks rows before they are counted. What is asked of a group stands in HAVING.</summary>
    public static SqlChange? AggregateInHaving(SqlRefused at)
    {
        if (!at.Message.StartsWith("misuse of aggregate", StringComparison.Ordinal) || at.Statement is not SqlQueryStatement { Query.Body: SqlSelect { Where: { } where, GroupBy: { Count: > 0 } groups, Having: null } select }) return null;
        var counted = SqlQueries.Ands(where).Where(each => SqlQueries.AggregatesIn(each).Any()).ToList();
        var others = SqlQueries.Ands(where).Except(counted).ToList();
        if (counted.Count == 0) return null;

        var word = at.Tokens.Last(token => token.End <= where.Whole.Start && token.Is("WHERE"));
        var next = at.Tokens.First(token => token.Start >= where.Whole.End);
        string Written(SqlExpr expression) => at.Script.Written(expression.Whole);
        return Taken(at, new SqlChange("Ask it of the groups, in HAVING", "WHERE picks rows before the groups are made, so nothing is counted yet. HAVING picks groups.",
            others.Count == 0 ? new SqlEdit(new SqlSpan(word.Start, next.Start), "") : new SqlEdit(where.Whole, string.Join(" AND ", others.Select(Written))),
            new SqlEdit(new SqlSpan(groups[^1].Whole.End, groups[^1].Whole.End), $" HAVING {string.Join(" AND ", counted.Select(Written))}")));
    }

    /// <summary>HAVING with no groups: what it asks of a row stands in WHERE.</summary>
    public static SqlChange? HavingWithoutGroups(SqlRefused at)
    {
        if (at.Message is not ("HAVING clause on a non-aggregate query" or "a GROUP BY clause is required before HAVING") || at.Tokens.Where(token => token.Is("HAVING")).ToList() is not [var having]) return null;
        var where = at.Tokens.Any(token => token.Is("WHERE"));
        return Taken(at, new SqlChange(where ? "Write AND" : "Write WHERE", "HAVING picks groups, and the query makes none. What is asked of each row stands in WHERE.", new SqlEdit(having.Span, where ? "AND" : "WHERE")));
    }

    /// <summary>Fewer values than the table has columns: the columns they are for are named, where their kinds fit the first ones and the others may be left out.</summary>
    public static SqlChange? ColumnsNamed(SqlRefused at)
    {
        if (WrongCount().Match(at.Message) is not { Success: true } said || at.Statement is not SqlInsert { Columns.Count: 0, Source.Body: SqlRows values } insert || at.Catalog.Find(insert.Table.Name) is not { InFull: true } table) return null;
        var given = int.Parse(said.Groups["values"].Value, CultureInfo.InvariantCulture);
        if (given >= table.Columns.Count || values.Rows.Any(row => row.Items.Count != given)) return null;

        // The id a table numbers itself may be what was left out, and otherwise the last columns are.
        var choices = new[] { table.Columns.Skip(table.Columns.Count - given).ToList(), [.. table.Columns.Take(given)] }.Where(columns => Fits(at, values, columns)).ToList();
        foreach (var columns in choices)
        {
            var left = table.Columns.Except(columns).Select(column => column.Name);
            if (Taken(at, new SqlChange("Name the columns the values are for", $"{table.Name} has {table.Columns.Count} columns and {given} values are given. With the columns named, {SqlProgram.Listed(left)} {(left.Count() == 1 ? "is" : "are")} left out, and SQLite takes the row.",
                new SqlEdit(new SqlSpan(insert.Table.NameSpan.End, insert.Table.NameSpan.End), $" ({string.Join(", ", columns.Select(column => column.Name))})"))) is { } change) return change;
        }

        return null;
    }

    /// <summary>More or fewer values than the columns named: one more of the table's columns is named, or the last one named is left out.</summary>
    public static SqlChange? AsManyColumnsAsValues(SqlRefused at)
    {
        if (NotAsNamed().Match(at.Message) is not { Success: true } said || at.Statement is not SqlInsert { Columns.Count: > 0, Source.Body: SqlRows values } insert || at.Catalog.Find(insert.Table.Name) is not { InFull: true } table) return null;
        var given = int.Parse(said.Groups["values"].Value, CultureInfo.InvariantCulture);
        if (values.Rows.Any(row => row.Items.Count != given)) return null;

        var open = at.Tokens.ToList().FindIndex(token => token.Start >= insert.Table.NameSpan.End && token.IsSign("("));
        var close = at.Tokens.ToList().FindIndex(Math.Max(open, 0), token => token.IsSign(")"));
        if (open < 0 || close < open) return null;
        if (given < insert.Columns.Count)
        {
            var left = insert.Columns.Skip(given).ToList();
            var from = at.Tokens.Skip(open).Where(token => token.IsSign(",")).ElementAt(given - 1);
            if (!Fits(at, values, [.. insert.Columns.Take(given).Select(table.Column).OfType<SqlKnownColumn>()])) return null;
            return Taken(at, new SqlChange($"Leave {SqlProgram.Listed(left)} out of the list", $"{insert.Columns.Count} columns are named and {given} values given. A column that is not named gets its DEFAULT, or NULL. If it has a value, write that one instead.",
                new SqlEdit(new SqlSpan(from.Start, at.Tokens[close].Start), "")));
        }

        var others = table.Columns.Where(column => !insert.Columns.Contains(column.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (others.Count != given - insert.Columns.Count || !Fits(at, values, [.. insert.Columns.Select(table.Column).OfType<SqlKnownColumn>(), .. others])) return null;
        var missing = others.Select(column => column.Name).ToList();
        return Taken(at, new SqlChange($"Name {SqlProgram.Listed(missing)} too", $"{given} values are given and {insert.Columns.Count} columns named. {SqlProgram.Listed(missing)} {(missing.Count == 1 ? "is the one" : "are the ones")} of {table.Name} that {(missing.Count == 1 ? "is" : "are")} not named.",
            new SqlEdit(new SqlSpan(at.Tokens[close].Start, at.Tokens[close].Start), $", {string.Join(", ", missing)}")));
    }

    /// <summary>Whether the values of every row are of the kinds the columns are for, as far as that is known.</summary>
    private static bool Fits(SqlRefused at, SqlRows values, IReadOnlyList<SqlKnownColumn> columns)
    {
        var queries = new SqlQueries(at.Catalog);
        return values.Rows.All(row => row.Items.Zip(columns).All(pair =>
            queries.FactsOf(pair.First, new SqlScope(null)) is var facts && (facts.Kind == SqlKind.Unknown || pair.Second.Facts.Kind == SqlKind.Unknown || (facts.Kind == SqlKind.Text) != pair.Second.Facts.IsNumber)));
    }

    /// <summary>id IN (SELECT id, customer_id FROM orders): of the columns shown, the one that refers to the table the value is of is the one to compare with.</summary>
    public static SqlChange? OneColumnOfTheQuery(SqlRefused at)
    {
        if (!at.Message.StartsWith("sub-select returns ", StringComparison.Ordinal) && at.Message != "row value misused") return null;
        foreach (var place in new SqlPlaces(at.Catalog).Of(at.Statement))
        {
            var pairs = place.Everything.Select(value => value switch
            {
                SqlIn { Query.Body: SqlSelect inside } each => (Value: each.Value, Inside: inside),
                SqlBinary { IsComparison: true, Right: SqlScalar { Query.Body: SqlSelect inside } } each => (Value: each.Left, Inside: inside),
                _ => default((SqlExpr Value, SqlSelect Inside)?),
            }).OfType<(SqlExpr Value, SqlSelect Inside)>();
            foreach (var (value, inside) in pairs.Where(each => each.Value is SqlColumn && each.Inside.Results.Count > 1))
            {
                var outer = place.Scope.TableOf((SqlColumn)value)?.Table.Relation;
                var scope = new SqlQueries(at.Catalog).ScopeOf(inside, place.Scope);
                var meant = inside.Results.Where(shown => shown.Value is SqlColumn column && outer?.Name is { } name &&
                    scope.TableOf(column)?.Table.Relation.References.Any(reference => reference.Columns is [var refers] && refers.Equals(column.Name, StringComparison.OrdinalIgnoreCase) && reference.Table.Equals(name, StringComparison.OrdinalIgnoreCase)) == true).ToList();
                if (meant.Count != 1) meant = [.. inside.Results.Where(shown => shown.Value is SqlColumn column && column.Name.Equals(((SqlColumn)value).Name, StringComparison.OrdinalIgnoreCase))];
                if (meant is not [{ Value: SqlColumn only }]) continue;
                return Taken(at, new SqlChange($"Show only {only.Name}", $"`{at.Script.Written(value.Whole)}` is one value, and is compared with one column. {only.Name} is the one of them that holds the same.",
                    new SqlEdit(new SqlSpan(inside.Results[0].Span.Start, inside.Results[^1].Span.End), at.Script.Written(only.Whole))));
            }
        }

        return null;
    }

    /// <summary>A number that is another row's key already: the next that is free.</summary>
    public static SqlChange? NextFreeKey(SqlRefused at)
    {
        if (NotUnique().Match(at.Message) is not { Success: true } said || at.Statement is not SqlInsert { Source.Body: SqlRows values } insert || at.Catalog.Find(insert.Table.Name) is not { } table) return null;
        var column = said.Groups["column"].Value;
        if (table.PrimaryKey is not [var key] || !key.Equals(column, StringComparison.OrdinalIgnoreCase) || table.Column(column)?.Facts.IsNumber != true) return null;
        var place = insert.Columns.Count > 0 ? insert.Columns.ToList().FindIndex(name => name.Equals(column, StringComparison.OrdinalIgnoreCase)) : table.Columns.ToList().FindIndex(each => each.Name.Equals(column, StringComparison.OrdinalIgnoreCase));
        if (place < 0 || values.Rows.Any(row => row.Items.Count <= place || row.Items[place] is not SqlConstant { Value: double })) return null;

        var row = values.Rows.FirstOrDefault(each => each.Span.Start >= at.At) ?? values.Rows[0];
        var held = at.Ask($"SELECT MAX({column}) FROM {insert.Table.Name}") is [[long highest]] ? highest : 0;
        var next = Math.Max(held, (long)values.Rows.Max(each => (double)((SqlConstant)each.Items[place]).Value!)) + 1;
        var taken = at.Script.Written(row.Items[place].Span);
        return Taken(at, new SqlChange($"Give the row {column} {next}", $"{taken} is another row's {column} already, and {next} is the next that is free.", new SqlEdit(row.Items[place].Span, next.ToString(CultureInfo.InvariantCulture))));
    }

    /// <summary>DROP TABLE suppliers, where there is none: with IF EXISTS it is dropped only where there is one.</summary>
    public static SqlChange? DropWhereThereIsOne(SqlRefused at)
    {
        if (at.Statement is not SqlDrop { IfExists: false } || at.Tokens.Count < 3 || !at.Message.StartsWith("no such ", StringComparison.Ordinal)) return null;
        return Taken(at, new SqlChange("Write IF EXISTS", $"There is none to drop yet. With IF EXISTS, {at.Tokens[0].Text.ToUpperInvariant()} does nothing where there is none.", new SqlEdit(new SqlSpan(at.Tokens[1].End, at.Tokens[1].End), " IF EXISTS")));
    }

    /// <summary>INT PRIMARY KEY AUTOINCREMENT: SQLite numbers the rows of a column made INTEGER PRIMARY KEY, in those words and that order.</summary>
    public static SqlChange? NumberedByItself(SqlRefused at)
    {
        if (at.Message != "AUTOINCREMENT is only allowed on an INTEGER PRIMARY KEY" && !(at.IsSyntax && at.Token().Is("AUTOINCREMENT"))) return null;
        var numbered = at.Tokens.ToList().FindIndex(token => token.Is("AUTOINCREMENT"));
        var start = numbered;
        while (start > 0 && !at.Tokens[start - 1].IsSign("(") && !at.Tokens[start - 1].IsSign(",")) start--;
        var end = numbered;
        while (end + 1 < at.Tokens.Count && !at.Tokens[end + 1].IsSign(",") && !at.Tokens[end + 1].IsSign(")")) end++;
        if (numbered < 1 || start + 1 > end) return null;
        return Taken(at, new SqlChange("Make it INTEGER PRIMARY KEY AUTOINCREMENT", "SQLite numbers the rows itself only in a column whose type is written INTEGER, in full, with AUTOINCREMENT after PRIMARY KEY.",
            new SqlEdit(new SqlSpan(at.Tokens[start].End, at.Tokens[end].End), " INTEGER PRIMARY KEY AUTOINCREMENT")));
    }
}
