namespace FixFinder.Core.Sql;

/// <summary>
/// The tables as they are where a script has got to, held in SQLite in memory, so that a check can ask how many rows something is
/// true of rather than guess. It takes so many steps and no more; past them, or where SQLite refuses a statement of its own, it knows nothing.
/// </summary>
internal sealed class SqlRowsAsked : IDisposable
{
    private readonly SqlScript _script;
    private readonly SqliteDatabase? _database;
    private bool _isLost;

    /// <param name="canBeRun">Whether SQLite can run the script, with what comes before it.</param>
    public SqlRowsAsked(SqlScript script, bool canBeRun)
    {
        _script = script;
        if (canBeRun && SqliteDatabase.Version is not null) _database = new SqliteDatabase(mostSteps: SqliteDatabase.MostStepsAsked);
    }

    /// <summary>Whether what the tables hold is known. It is not for a script that SQLite cannot run.</summary>
    public bool IsKnown => _database is { IsOutOfSteps: false } && !_isLost;

    /// <summary>Goes on past a statement, as SQLite's own shell does, whether it stops there or not.</summary>
    /// <param name="of">The script it is a statement of, where that is another one, run before this.</param>
    public SqliteAnswer? GoPast(SqlStatement statement, SqlScript? of = null)
    {
        if (!IsKnown || statement is SqlClientLine) return null;
        var answer = _database!.Run((of ?? _script).Written(statement.Span), 0);

        // What a statement that cannot be run here would have changed is not known, and so nor is what the tables hold from here on.
        if (answer.Stopped is { } stop && statement is not (SqlQueryStatement or SqlDrop) && (stop.IsForWantOfRoom || SqliteExtras.NotHere(stop.Message, (of ?? _script).Written(statement.Span), SqliteDatabase.Version!) is not null || SqlRun.NoTable().IsMatch(stop.Message))) _isLost = true;
        return answer;
    }

    /// <summary>The rows a question gives, or null where SQLite does not take it: it uses a column of the query around it, or its steps have run out.</summary>
    public IReadOnlyList<IReadOnlyList<object?>>? Ask(string question, int mostRows = 20)
    {
        if (!IsKnown) return null;
        var answer = _database!.Run(question, mostRows);
        return answer.Stopped is null ? answer.Rows : null;
    }

    public long? Number(string question) => Ask(question, 1) is [[long number, ..]] ? number : null;

    /// <summary>Asks something of the rows a place picks: SELECT what it asks for FROM the place's own tables WHERE its own condition.</summary>
    /// <param name="where">The condition in place of its own, or null to keep that.</param>
    /// <param name="after">What to write after the condition: GROUP BY ...</param>
    public string? QuestionOf(SqlPlace place, string results, string? where = null, string after = "")
    {
        if (place.Select.From is null) return null;

        // An UPDATE's or a DELETE's first table is not written after FROM, and the other ones are.
        var from = place.Query is not null ? _script.Written(place.Select.From.Span) : place.Select.From is SqlTable table ? _script.Written(table.Span) : null;
        if (from is null) return null;

        var condition = where ?? (place.Select.Where is { } own ? _script.Written(own.Whole) : null);
        return $"{Names(place)}SELECT {results} FROM {from}{(condition is null or "" ? "" : $" WHERE {condition}")}{(after.Length > 0 ? " " + after : "")}";
    }

    /// <summary>What WITH names where a place stands, to be written before a question about it.</summary>
    public string Names(SqlPlace place)
    {
        var names = new List<string>();
        for (var at = place; at is not null; at = at.Around)
        {
            if (at.Query is { With.Count: > 0 } query) names.InsertRange(0, query.With.Select(common => _script.Written(common.Span)));
        }

        return names.Count == 0 ? "" : $"WITH RECURSIVE {string.Join(", ", names)} ";
    }

    public void Dispose()
    {
        _database?.Dispose();
    }
}
