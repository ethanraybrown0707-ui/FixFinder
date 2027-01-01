namespace FixFinder.Core.Sql;

/// <summary>The database a script is written for. They share most of SQL, and each has words, types and functions the others refuse.</summary>
public enum SqlDialect
{
    /// <summary>Nothing in the script says: what it holds, every database has.</summary>
    Any,

    Sqlite,
    PostgreSql,
    MySql,
    SqlServer,
    Oracle,
}
