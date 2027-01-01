using System.Runtime.CompilerServices;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Sql;

/// <summary>
/// A statement SQLite refused, with its database as the script had made it by then - so that a change can be tried on the same tables, with the
/// same rows in them, before it is offered.
/// </summary>
internal sealed class SqlRefused
{
    private static readonly ConditionalWeakTable<ParsedError, SqlRefused?[]> Known = [];

    private readonly SqliteDatabase _database;
    private readonly SqlProgram _program;

    private SqlRefused(SqliteDatabase database, SqlProgram program, SqlScript script, SqlStatement statement, SqliteStop stop, int at, SqlCatalog catalog)
    {
        (_database, _program, Script, Statement, Stop, At, Catalog) = (database, program, script, statement, stop, at, catalog);
        Tokens = [.. SqlLexer.Read(script.Written(statement.Span), SqlDialect.Sqlite).Where(token => token.Kind != SqlTokenKind.End).Select(token => token with { Start = token.Start + statement.Span.Start, End = token.End + statement.Span.Start })];
        var index = Tokens.TakeWhile(token => token.End <= at).Count();
        Index = EndsTooEarly ? Tokens.Count : index;
    }

    /// <summary>It is kept for as long as the error it is about, and its database with it.</summary>
    ~SqlRefused()
    {
        if (Changes == 0) _database.Dispose();
    }

    /// <summary>
    /// The statement with some changes made that SQLite still does not take, as a script of its own: with what it says of it now, where that is
    /// another mistake than before. Null where the changes got nowhere.
    /// </summary>
    public SqlRefused? After(IReadOnlyList<SqlEdit> edits)
    {
        if (edits.Any(edit => edit.Span.Start < Statement.Span.Start || edit.Span.End > Statement.Span.End)) return null;
        var script = SqlScript.Read(SqlChange.Made(Script.Written(Statement.Span), Statement.Span.Start, edits));
        if (script.Statements is not [var statement] || Asked(() => _database.Read(script.Text)) is not { } stop || stop.Message == Message) return null;
        var after = new SqlRefused(_database, _program, script, statement, stop, SqlErrorPlace.Of(_database, script, statement, stop), Catalog) { Changes = Changes + 1 };

        // What cannot be read has to be read further than before: another message about the same place is no way on.
        return after.IsSyntax && (!IsSyntax || after.Tokens.Count - after.Index >= Tokens.Count - Index) ? null : after;
    }

    public SqlScript Script { get; }

    /// <summary>How many changes have been made to the statement already, each putting right one of several mistakes.</summary>
    public int Changes { get; private init; }

    public SqlStatement Statement { get; }

    public SqliteStop Stop { get; }

    public string Message => Stop.Message;

    public int At { get; }

    /// <summary>The tables there were when the script got to it.</summary>
    public SqlCatalog Catalog { get; }

    public IReadOnlyList<SqlToken> Tokens { get; }

    /// <summary>Which of its tokens the error is at, or how many there are where it ends too early.</summary>
    public int Index { get; }

    public bool EndsTooEarly => SqlErrorPlace.EndsTooEarly(Stop);

    public bool IsSyntax => Message.EndsWith(": syntax error", StringComparison.Ordinal) || EndsTooEarly || Message.StartsWith("unrecognized token", StringComparison.Ordinal);

    /// <summary>The token so many from the one the error is at, or an empty one past either end.</summary>
    public SqlToken Token(int from = 0) => Index + from >= 0 && Index + from < Tokens.Count ? Tokens[Index + from] : new SqlToken(SqlTokenKind.End, "", Statement.Span.End, Statement.Span.End);

    public string Written(SqlToken token) => Script.Text[token.Start..token.End];

    /// <summary>The statement an error read from a run's output is about, found by running the script again up to it.</summary>
    /// <param name="script">The script as the file now holds it.</param>
    public static SqlRefused? Of(ParsedError error, string file, string script, int line) =>
        Known.GetValue(error, _ => [Find(new SqlScriptFile(file, SqlScript.Read(script)), line, error.Message ?? "")])[0];

    private static SqlRefused? Find(SqlScriptFile file, int line, string message)
    {
        var program = SqlProgram.Of(file);
        if (program.NotRunBecause is not null) return null;

        var database = new SqliteDatabase(mostSteps: SqliteDatabase.MostStepsAsked);
        var catalog = new SqlCatalog(file.Script.Dialect);
        foreach (var (of, statement) in program.InOrder.Where(each => each.Statement is not SqlClientLine))
        {
            if (database.Run(of.Script.ToRun(statement), 0).Stopped is not { } stop)
            {
                catalog.Apply(statement);
                continue;
            }

            if (!ReferenceEquals(of, program.Chosen)) continue;
            var at = SqlErrorPlace.Of(database, file.Script, statement, stop);
            if (file.Script.LineOf(at) == line && message.StartsWith(stop.Message.Split('\n')[0].TrimEnd('"'), StringComparison.Ordinal))
                return new SqlRefused(database, program, file.Script, statement, stop, at, catalog);
        }

        database.Dispose();
        return null;
    }

    /// <summary>Whether SQLite takes the statement with some changes made, on the tables as they were: and where they make two of it, both.</summary>
    /// <param name="with">The statement before it, where a change makes one of the two.</param>
    public bool Takes(IReadOnlyList<SqlEdit> edits, SqlStatement? with = null)
    {
        var from = Math.Min((with ?? Statement).Span.Start, edits.Min(edit => edit.Span.Start));
        var last = Math.Max(At, edits.Max(edit => edit.Span.End));
        var changed = SqlChange.Made(Script.Text[from..], from, edits);
        var until = last - from + edits.Sum(edit => edit.Text.Length - (edit.Span.End - edit.Span.Start));
        var parts = new SqlParser(changed, SqlDialect.Any).ReadAll().TakeWhile(part => part.Span.Start <= until).Select(part => changed[part.Span.Start..part.Span.End]).ToList();
        if (parts.Count == 0) return edits.All(edit => edit.Text == "--");
        return Asked(() =>
        {
            if (!Stop.WhileRunning && parts.Count == 1) return IsTaken(_database.Read(parts[0]));

            if (_database.Run("SAVEPOINT axiom_trial").Stopped is not null) return false;
            try
            {
                return parts.All(part => IsTaken(_database.Run(part, 0).Stopped));
            }
            finally
            {
                _database.Run("ROLLBACK TO axiom_trial");
                _database.Run("RELEASE axiom_trial");
            }
        });
    }

    /// <summary>Whether nothing is said of a statement, or only, of one that could not be read before, that a table of another database is not here: it can be read now.</summary>
    private bool IsTaken(SqliteStop? stop) =>
        stop is null || IsSyntax && SqlRun.NoTable().Match(stop.Message) is { Success: true } missing && _program.IsKeptElsewhere(missing.Groups["name"].Value);

    /// <summary>The rows a question gives on the tables as they were, or null where it is not taken.</summary>
    public IReadOnlyList<IReadOnlyList<object?>>? Ask(string question) => Asked(() => _database.Run(question, 1000) is { Stopped: null } answer ? answer.Rows : null);

    /// <summary>Asks one thing at a time of the database, each with steps of its own.</summary>
    private T Asked<T>(Func<T> ask)
    {
        lock (_database)
        {
            _database.MayTake(SqliteDatabase.MostStepsAsked);
            return ask();
        }
    }
}
