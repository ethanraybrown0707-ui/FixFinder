using System.Runtime.InteropServices;
using System.Text;

namespace FixFinder.Core.Sql;

/// <summary>Why SQLite stopped at a statement.</summary>
/// <param name="Message">In SQLite's own words: no such column: nme.</param>
/// <param name="Code">SQLite's extended result code: 1 for a statement it cannot read, 1555 for a key that is there already.</param>
/// <param name="At">The character of the statement it is about, counted from the statement's start, or null where SQLite does not say.</param>
/// <param name="WhileRunning">Whether the statement was read and had started to run.</param>
internal sealed record SqliteStop(string Message, int Code, int? At, bool WhileRunning)
{
    public bool WasInterrupted => (Code & 0xff) == SqliteLibrary.Interrupted;

    /// <summary>Whether it ran out of the memory Axiom lets SQLite have, which says nothing of the statement.</summary>
    public bool IsForWantOfRoom => (Code & 0xff) is SqliteLibrary.OutOfMemory or SqliteLibrary.Full;
}

/// <summary>What a statement gave: the names of its columns and its rows, or why it stopped.</summary>
/// <param name="Changed">How many rows it put in, changed or took out.</param>
internal sealed record SqliteAnswer(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows, int Changed, SqliteStop? Stopped)
{
    /// <summary>Whether there were more rows than were asked for.</summary>
    public bool HasMore { get; init; }
}

/// <summary>
/// A database kept in memory and gone when it is closed. A script run in it can open no file: what would - ATTACH, and VACUUM INTO - is
/// refused, and loading an extension is off in SQLite unless a program turns it on.
/// </summary>
internal sealed class SqliteDatabase : IDisposable
{
    /// <summary>How much memory SQLite may have for all the databases that are open at once, as it has one limit for the whole program.</summary>
    private const long MostMemory = MostGigabytes << 30;

    public const long MostGigabytes = 1;

    /// <summary>
    /// How many of its own steps SQLite may take for a question of Axiom's: one to three seconds of them where a computer is new. Steps are
    /// counted and not the time, so that an old computer, or a busy one, comes to the same answer.
    /// </summary>
    public const long MostStepsAsked = 100_000_000;

    private const int StepsToEachCount = 20_000;

    private readonly nint _database;
    private readonly SqliteLibrary.Authorizer _mayOpen;
    private readonly SqliteLibrary.Progress _mustStop;
    private readonly CancellationToken _cancelled;
    private long? _stepsLeft;
    private static readonly Lazy<string?> InstalledVersion = new(VersionHere);

    static SqliteDatabase() => SqliteLibrary.FindOnThisSystem();

    /// <param name="mostSteps">How many steps it may take before it is stopped, or null where only <paramref name="cancelled"/> stops it.</param>
    public SqliteDatabase(CancellationToken cancelled = default, long? mostSteps = null)
    {
        _cancelled = cancelled;
        _stepsLeft = mostSteps;
        var opened = SqliteLibrary.Open(Bytes(":memory:"), out _database, SqliteLibrary.OpenReadWrite | SqliteLibrary.OpenCreate | SqliteLibrary.OpenInMemory, 0);
        if (opened != SqliteLibrary.Ok) throw new InvalidOperationException($"SQLite did not open a database in memory: {opened}.");

        // Kept in fields, so that they are there for as long as SQLite may call them.
        _mayOpen = MayOpen;
        _mustStop = _ => _cancelled.IsCancellationRequested || (_stepsLeft -= StepsToEachCount) < 0 ? 1 : 0;
        SqliteLibrary.SetAuthorizer(_database, _mayOpen, 0);
        SqliteLibrary.SetProgress(_database, StepsToEachCount, _mustStop, 0);

        // A script that never stops making rows is stopped by SQLite for want of room, and not by the computer.
        Run($"PRAGMA hard_heap_limit = {MostMemory}");
        if (Read("SELECT sqrt(1)") is not null) SqliteExtras.AddMaths(_database);
    }

    /// <summary>Whether it was stopped for the steps it took, and does nothing more until it is given others.</summary>
    public bool IsOutOfSteps => _stepsLeft < 0;

    public void MayTake(long steps) => _stepsLeft = steps;

    /// <summary>The version of SQLite in this system - 3.53.4 - or null where there is none.</summary>
    public static string? Version => InstalledVersion.Value;

    private static string? VersionHere()
    {
        try
        {
            return Marshal.PtrToStringUTF8(SqliteLibrary.Version());
        }
        catch (Exception missing) when (missing is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    private static int MayOpen(nint data, int action, nint first, nint second, nint database, nint trigger) =>
        action == SqliteLibrary.AskedToAttach && Marshal.PtrToStringUTF8(first) is not (null or "" or ":memory:") ? SqliteLibrary.Denied : SqliteLibrary.Allowed;

    /// <summary>Runs one statement to its end, keeping the first rows it gives.</summary>
    /// <param name="given">Told of each row as it comes, and null to keep them instead.</param>
    /// <param name="asTexts">Whether each value is given as the text SQLite itself makes of it: 45.0, 1.0e+20.</param>
    public SqliteAnswer Run(string statement, int mostRows = int.MaxValue, Action<IReadOnlyList<string>, IReadOnlyList<object?>>? given = null, bool asTexts = false)
    {
        var bytes = Bytes(statement);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        nint prepared = 0;
        try
        {
            if (SqliteLibrary.Prepare(_database, pinned.AddrOfPinnedObject(), bytes.Length, out prepared, out _) != SqliteLibrary.Ok)
                return new SqliteAnswer([], [], 0, Stopped(bytes, whileRunning: false));
            if (prepared == 0) return new SqliteAnswer([], [], 0, null);

            var columns = Enumerable.Range(0, SqliteLibrary.ColumnCount(prepared)).Select(at => Marshal.PtrToStringUTF8(SqliteLibrary.ColumnName(prepared, at)) ?? "").ToList();
            var rows = new List<IReadOnlyList<object?>>();
            var count = 0;
            while (true)
            {
                switch (SqliteLibrary.Step(prepared))
                {
                    case SqliteLibrary.Row when count == mostRows:
                        return new SqliteAnswer(columns, rows, 0, null) { HasMore = true };
                    case SqliteLibrary.Row:
                        count++;
                        IReadOnlyList<object?> row = [.. Enumerable.Range(0, columns.Count).Select(at => asTexts ? TextAt(prepared, at) : ValueAt(prepared, at))];
                        if (given is null) rows.Add(row);
                        else given(columns, row);
                        break;
                    case SqliteLibrary.Done:
                        return new SqliteAnswer(columns, rows, SqliteLibrary.ChangesNothing(prepared) != 0 ? 0 : SqliteLibrary.Changes(_database), null);
                    default:
                        return new SqliteAnswer(columns, rows, 0, Stopped(bytes, whileRunning: true));
                }
            }
        }
        finally
        {
            if (prepared != 0) SqliteLibrary.Finish(prepared);
            pinned.Free();
        }
    }

    /// <summary>Why SQLite will not read a statement, without running it, or null where it will.</summary>
    public SqliteStop? Read(string statement)
    {
        var bytes = Bytes(statement);
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var read = SqliteLibrary.Prepare(_database, pinned.AddrOfPinnedObject(), bytes.Length, out var prepared, out _);
            if (prepared != 0) SqliteLibrary.Finish(prepared);
            return read == SqliteLibrary.Ok ? null : Stopped(bytes, whileRunning: false);
        }
        finally
        {
            pinned.Free();
        }
    }

    private SqliteStop Stopped(byte[] statement, bool whileRunning) =>
        new(Marshal.PtrToStringUTF8(SqliteLibrary.Message(_database)) ?? "", SqliteLibrary.ExtendedCode(_database), whileRunning ? null : PlaceOfTheError(statement), whileRunning);

    /// <summary>SQLite counts in bytes, and a letter outside English is more than one.</summary>
    private int? PlaceOfTheError(byte[] statement)
    {
        try
        {
            var offset = SqliteLibrary.ErrorOffset(_database);
            return offset >= 0 && offset < statement.Length ? Encoding.UTF8.GetCharCount(statement, 0, offset) : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static string? TextAt(nint row, int column)
    {
        if (SqliteLibrary.ColumnType(row, column) == SqliteLibrary.TypeNull) return null;
        var text = SqliteLibrary.ColumnText(row, column);
        return Marshal.PtrToStringUTF8(text, SqliteLibrary.ColumnBytes(row, column));
    }

    private static object? ValueAt(nint row, int column)
    {
        switch (SqliteLibrary.ColumnType(row, column))
        {
            case SqliteLibrary.TypeInteger:
                return SqliteLibrary.ColumnInteger(row, column);
            case SqliteLibrary.TypeReal:
                return SqliteLibrary.ColumnReal(row, column);
            case SqliteLibrary.TypeText:
                var text = SqliteLibrary.ColumnText(row, column);
                return Marshal.PtrToStringUTF8(text, SqliteLibrary.ColumnBytes(row, column));
            case SqliteLibrary.TypeBlob:
                var blob = SqliteLibrary.ColumnBlob(row, column);
                var held = new byte[SqliteLibrary.ColumnBytes(row, column)];
                if (held.Length > 0) Marshal.Copy(blob, held, 0, held.Length);
                return held;
            default:
                return null;
        }
    }

    /// <summary>A text as SQLite takes it: UTF-8 with a zero after it.</summary>
    private static byte[] Bytes(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    public void Dispose()
    {
        SqliteLibrary.SetProgress(_database, 0, null, 0);
        SqliteLibrary.Close(_database);
        GC.KeepAlive(_mayOpen);
        GC.KeepAlive(_mustStop);
    }
}
