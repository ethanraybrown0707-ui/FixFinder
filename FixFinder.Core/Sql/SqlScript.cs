namespace FixFinder.Core.Sql;

/// <summary>A script read for the database it is written for, which what it uses says: :: is PostgreSQL's, AUTO_INCREMENT is MySQL's.</summary>
internal sealed class SqlScript
{
    private static readonly SqlDialect[] Databases = [SqlDialect.Sqlite, SqlDialect.PostgreSql, SqlDialect.MySql, SqlDialect.SqlServer, SqlDialect.Oracle];

    private readonly int[] _lineStarts;
    private readonly Lazy<int[]> _ends;

    private SqlScript(string text, SqlDialect dialect, IReadOnlyList<SqlStatement> statements, IReadOnlyList<SqlClue> clues)
    {
        (Text, Dialect, Statements, Clues) = (text, dialect, statements, clues);
        _ends = new(() => [.. SqlLexer.Read(text, dialect).Where(token => token is { Kind: SqlTokenKind.StatementEnd, Text: ";" }).Select(token => token.Start)]);
        _lineStarts = [0, .. text.Select((letter, at) => (letter, at)).Where(each => each.letter == '\n').Select(each => each.at + 1)];
    }

    public string Text { get; }

    /// <summary>The one database that has everything the script uses, or <see cref="SqlDialect.Any"/> where SQLite is one of several that do.</summary>
    public SqlDialect Dialect { get; }

    public IReadOnlyList<SqlStatement> Statements { get; }

    public IReadOnlyList<SqlClue> Clues { get; }

    /// <summary>The first thing in the script SQLite does not have, or null where there is none and it can be run there.</summary>
    public SqlClue? NotInSqlite => Dialect is SqlDialect.Any or SqlDialect.Sqlite ? null : Clues.FirstOrDefault(clue => !clue.Of.Contains(SqlDialect.Sqlite));

    public static SqlScript Read(string text)
    {
        var (statements, clues) = ReadFor(text, SqlDialect.Any);
        var dialect = Settled(clues);
        if (dialect == SqlDialect.Any) return new SqlScript(text, dialect, statements, clues);

        // Read again as that database reads it: how tightly signs hold, and what quotes hold, differ from one to another.
        (statements, clues) = ReadFor(text, dialect);
        return new SqlScript(text, dialect, statements, clues);
    }

    private static (IReadOnlyList<SqlStatement> Statements, IReadOnlyList<SqlClue> Clues) ReadFor(string text, SqlDialect dialect)
    {
        var parser = new SqlParser(text, dialect);
        var statements = parser.ReadAll();
        var called = statements.SelectMany(SqlWalk.ValuesOf).SelectMany(value => SqlWalk.Within(value, intoQueries: true)).OfType<SqlCall>()
            .Select(call => (Call: call, Of: SqlFunctions.DatabasesWith(call.Name))).Where(each => each.Of is not null).Select(each => new SqlClue(each.Call.Name.ToUpperInvariant(), each.Of!, each.Call.Span.Start));
        return (statements, [.. parser.Clues.Concat(called).DistinctBy(clue => (clue.Word, clue.At)).OrderBy(clue => clue.At)]);
    }

    private static SqlDialect Settled(IReadOnlyList<SqlClue> clues)
    {
        if (clues.Count == 0) return SqlDialect.Any;

        var refusedBy = Databases.ToDictionary(database => database, database => clues.Count(clue => !clue.Of.Contains(database)));
        var fewest = refusedBy.Values.Min();
        var left = Databases.Where(database => refusedBy[database] == fewest).ToList();
        return left.Contains(SqlDialect.Sqlite) ? left.Count == 1 ? SqlDialect.Sqlite : SqlDialect.Any : left[0];
    }

    /// <summary>The line a place is on, counted from 1.</summary>
    public int LineOf(int at)
    {
        var found = Array.BinarySearch(_lineStarts, at);
        return found >= 0 ? found + 1 : ~found;
    }

    public int StartOfLine(int line) => _lineStarts[line - 1];

    public string Written(SqlSpan span) => Text[span.Start..span.End];

    /// <summary>A statement as it is given to SQLite, with the ; that ends it, as SQLite's shell gives it: what SQLite says of one that ends too early names the ;.</summary>
    public string ToRun(SqlStatement statement)
    {
        var found = Array.BinarySearch(_ends.Value, statement.Span.End);
        var next = found >= 0 ? found : ~found;
        var end = next < _ends.Value.Length && Text[statement.Span.End..(_ends.Value[next])].All(char.IsWhiteSpace) ? _ends.Value[next] + 1 : statement.Span.End;
        return Text[statement.Span.Start..end];
    }

    /// <summary>What a database is called.</summary>
    public static string NameOf(SqlDialect dialect) => dialect switch
    {
        SqlDialect.Sqlite => "SQLite",
        SqlDialect.PostgreSql => "PostgreSQL",
        SqlDialect.MySql => "MySQL",
        SqlDialect.SqlServer => "SQL Server",
        SqlDialect.Oracle => "Oracle",
        _ => "SQL",
    };
}
