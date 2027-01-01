using FixFinder.Core.Parsing.Parsers;
using FixFinder.Core.Sql;

namespace FixFinder.Tests;

/// <summary>SQL as it is read: which statements a script is made of, for which database it is written, and that no script, however broken, stops the reader.</summary>
public class SqlReaderTests
{
    public static TheoryData<string> Scripts => [.. Directory.EnumerateFiles(SqlSamples.Root, "*.sql", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(SqlSamples.Root, file)).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("SELECT 1; SELECT 2", 2)]
    [InlineData("SELECT ';'; -- a ; in a comment\nSELECT 2;", 2)]
    [InlineData("/* ; */ SELECT \"a;b\" FROM [c;d];", 1)]
    [InlineData("CREATE TRIGGER t AFTER INSERT ON a BEGIN UPDATE b SET n = n + 1; DELETE FROM c; END; SELECT 1;", 2)]
    [InlineData("BEGIN; INSERT INTO a VALUES (1); COMMIT;", 3)]
    [InlineData(".headers on\nSELECT 1;", 2)]
    [InlineData("SELECT CASE WHEN 1 THEN 2 END; SELECT 3;", 2)]
    [InlineData(";;  ;", 0)]
    public void AScriptIsTakenApartIntoItsStatements(string script, int statements) => Assert.Equal(statements, SqlScript.Read(script).Statements.Count);

    [Theory]
    [InlineData("SELECT a, COUNT(*) FROM t WHERE b IN (1, 2) GROUP BY a HAVING COUNT(*) > 1 ORDER BY 2 DESC LIMIT 5 OFFSET 2")]
    [InlineData("WITH RECURSIVE n (i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 9) SELECT i FROM n")]
    [InlineData("SELECT a, SUM(b) OVER (PARTITION BY c ORDER BY d ROWS BETWEEN 2 PRECEDING AND CURRENT ROW) FROM t")]
    [InlineData("INSERT INTO t (a, b) VALUES (1, 2), (3, 4) ON CONFLICT (a) DO UPDATE SET b = excluded.b RETURNING a")]
    [InlineData("UPDATE t SET a = (SELECT MAX(b) FROM u), c = c + 1 WHERE EXISTS (SELECT 1 FROM u WHERE u.a = t.a)")]
    [InlineData("CREATE TABLE t (a INTEGER PRIMARY KEY, b DECIMAL(10, 2) NOT NULL DEFAULT 0 CHECK (b >= 0), c TEXT REFERENCES u (c) ON DELETE CASCADE, UNIQUE (b, c))")]
    [InlineData("SELECT * FROM a LEFT JOIN b USING (c) CROSS JOIN d NATURAL JOIN e, f")]
    [InlineData("SELECT x FROM (SELECT 1 AS x EXCEPT SELECT 2 INTERSECT SELECT 3) AS y")]
    [InlineData("SELECT CAST(a AS REAL) || 'b' COLLATE NOCASE, a NOT BETWEEN 1 AND 2, b NOT LIKE '%x\\%' ESCAPE '\\', c IS NOT DISTINCT FROM d FROM t")]
    public void AWholeStatementIsRead(string statement) => Assert.IsNotType<SqlUnread>(Assert.Single(SqlScript.Read(statement).Statements));

    /// <summary>A word every database has says nothing, and a script with words of two databases is not taken for SQLite's.</summary>
    [Theory]
    [InlineData("SELECT COALESCE(a, 1) FROM t;", "Any")]
    [InlineData("SELECT DATE_TRUNC('day', a) FROM t;", "PostgreSql")]
    [InlineData("SELECT `a` FROM t ENGINE; CREATE TABLE t (a INT) ENGINE = InnoDB;", "MySql")]
    [InlineData("SELECT GETDATE();", "SqlServer")]
    [InlineData("SELECT a FROM t WHERE a = b(+);", "Oracle")]
    [InlineData("PRAGMA foreign_keys = ON;", "Sqlite")]
    public void TheDatabaseIsKnownByWhatOnlyItHas(string script, string dialect) => Assert.Equal(dialect, SqlScript.Read(script).Dialect.ToString());

    /// <summary>Each script is cut off at every place, and taken apart whatever is left of it, as one still being typed is.</summary>
    [Theory]
    [MemberData(nameof(Scripts))]
    public void AScriptCutOffAnywhereIsRead(string name)
    {
        var text = File.ReadAllText(Path.Combine(SqlSamples.Root, name));
        for (var end = 0; end <= text.Length; end += end < text.Length - 400 ? 7 : 1)
        {
            var script = SqlScript.Read(text[..end]);
            var last = 0;
            foreach (var statement in script.Statements)
            {
                Assert.True(statement.Span.Start >= last && statement.Span.End >= statement.Span.Start && statement.Span.End <= end, $"{statement.GetType().Name} at {statement.Span} of {end}");
                last = statement.Span.End;
                Assert.False(string.IsNullOrWhiteSpace(script.ToRun(statement)) && statement.Span.End > statement.Span.Start);
            }
        }
    }

    [Theory]
    [InlineData("Parse error near line 3: no such column: nme\n  SELECT nme FROM customers;\n         ^--- error here", "error", 3, null, "no such column: nme")]
    [InlineData("Parse error near line 3 of orders.sql: near \"FORM\": syntax error", "syntax error", 3, "orders.sql", "near \"FORM\": syntax error")]
    [InlineData("Runtime error near line 9: UNIQUE constraint failed: customers.id (19)", "runtime error", 9, null, "UNIQUE constraint failed: customers.id")]
    [InlineData("Runtime error near line 7: There is not that much left (19)", "raised by a trigger", 7, null, "There is not that much left")]
    [InlineData("Runtime error near line 7: cannot store TEXT value in INTEGER column marks.mark (19)", "runtime error", 7, null, "cannot store TEXT value in INTEGER column marks.mark")]
    [InlineData("Error: near line 4: near \"FORM\": syntax error", "syntax error", 4, null, "near \"FORM\": syntax error")]
    public void WhatSqlitesShellSaysIsRead(string said, string kind, int line, string? file, string message)
    {
        var error = Assert.Single(SqlErrorParser.ParseAll(Fixtures.FromText(said)));
        Assert.Equal((kind, line, file, message), (error.ExceptionType, error.CulpritFrame!.Line, error.CulpritFrame.File, error.Message));
    }

    /// <summary>A row that reads like an error is on the other stream, and is not one.</summary>
    [Fact]
    public void ARowThatReadsLikeAnErrorIsNone()
    {
        var folder = Directory.CreateTempSubdirectory("sql").FullName;
        var script = Path.Combine(folder, "said.sql");
        File.WriteAllText(script, "SELECT 'Parse error near line 3: no such column: nme';\nSELECT nme;\n");
        Assert.Equal(2, Assert.Single(SqlSamples.RefusedIn(script)).Error.CulpritFrame!.Line);
        Directory.Delete(folder, recursive: true);
    }
}
