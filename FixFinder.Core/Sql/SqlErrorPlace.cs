using System.Text.RegularExpressions;

namespace FixFinder.Core.Sql;

/// <summary>Where in a script an error of SQLite's is. SQLite often says it itself; otherwise its words, or trying the rows one at a time, do.</summary>
internal static partial class SqlErrorPlace
{
    /// <summary>The name a message is about: no such table: custmers, table orders has no column named totl, UNIQUE constraint failed: customers.id.</summary>
    [GeneratedRegex(@"(?:^no such (?:table|column|function|index|view|trigger|collation sequence|window|module): |has no column named |^ambiguous column name: |^duplicate column name: |^misuse of (?:aggregate|window function|aliased aggregate):? |^wrong number of arguments to function |^(?:table|view|index|trigger) |^there is already (?:an index|a table) named |^unknown column "")[""'`\[]?(?:\w+\.)*(?<name>\w+)")]
    private static partial Regex AboutAName();

    /// <summary>Whether SQLite got to the end of a statement and still waited for more.</summary>
    public static bool EndsTooEarly(SqliteStop stop) => stop.Message is "incomplete input" or "near \";\": syntax error";

    public static int Of(SqliteDatabase database, SqlScript script, SqlStatement statement, SqliteStop stop)
    {
        if (EndsTooEarly(stop)) return statement.Span.End - 1;
        if (stop.At is { } at) return Math.Min(statement.Span.Start + at, statement.Span.End - 1);
        if (stop.WhileRunning && statement is SqlInsert { Source.Body: SqlRows { Rows: { Count: > 1 } rows } } && RowRefused(database, script, statement, rows, stop) is { } row) return row.Span.Start;
        if (AboutAName().Match(stop.Message) is { Success: true } about && Named(script, statement.Span, about.Groups["name"].Value) is { } named) return named;
        return statement.Span.Start;
    }

    /// <summary>The first of the rows of one INSERT that is refused for the same reason when they are put in one at a time. What that puts in is taken out again.</summary>
    private static SqlRow? RowRefused(SqliteDatabase database, SqlScript script, SqlStatement statement, IReadOnlyList<SqlRow> rows, SqliteStop stop)
    {
        var (before, after) = (script.Text[statement.Span.Start..rows[0].Span.Start], script.Text[rows[^1].Span.End..statement.Span.End]);
        if (database.Run("SAVEPOINT axiom_rows").Stopped is not null) return null;
        try
        {
            return rows.FirstOrDefault(row => database.Run($"{before}{script.Written(row.Span)}{after}").Stopped is { } refused && refused.Code == stop.Code);
        }
        finally
        {
            database.Run("ROLLBACK TO axiom_rows");
            database.Run("RELEASE axiom_rows");
        }
    }

    /// <summary>The first place of a statement a name is written in, outside its texts and comments.</summary>
    private static int? Named(SqlScript script, SqlSpan within, string name)
    {
        var token = SqlLexer.Read(script.Written(within), script.Dialect).Where(token => token.Kind is SqlTokenKind.Word or SqlTokenKind.Name && token.Text.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return token.Count == 0 ? null : within.Start + token[0].Start;
    }
}
