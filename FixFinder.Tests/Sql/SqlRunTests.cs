using System.Globalization;
using FixFinder.Core;
using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.Http;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing.Parsers;
using FixFinder.Core.Sources;
using FixFinder.Core.Sql;

namespace FixFinder.Tests;

/// <summary>A script run in SQLite: what it prints, which scripts run before it, when it is not run, and what a check of it reports.</summary>
public class SqlRunTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    public static TheoryData<string> Runs => [.. SqlSamples.NamesIn("Runs")];

    private string Written(string name, string text)
    {
        var file = Path.Combine(_temp.Path, name);
        File.WriteAllText(file, text);
        return file;
    }

    /// <summary>Rows are printed in the shapes SQLite's shell has, and an error in its words, with the line the mistake is on.</summary>
    [Theory]
    [MemberData(nameof(Runs))]
    public void AScriptPrintsWhatSqlitesShellPrints(string name)
    {
        var folder = SqlSamples.FolderOf("Runs", name);
        var run = SqlSamples.Run(Path.Combine(folder, "run.sql"));
        var printed = string.Concat(run.Lines.Select(line => (line.IsError ? "! " : "  ") + line.Text).Select(line => line.TrimEnd() + "\n"));

        Assert.Equal(File.ReadAllText(Path.Combine(folder, "printed.txt")).ReplaceLineEndings("\n").Replace("that is a part of Windows", SqliteLibrary.Whose, StringComparison.Ordinal), printed);
        Assert.Equal(run.Lines.Any(line => line.IsError && line.Text.Contains(" error near line ", StringComparison.Ordinal)) ? RunOutcome.ExitedNonZero : RunOutcome.ExitedClean, run.Outcome);
    }

    /// <summary>The script that makes the tables runs first, then the one that fills them. One that makes other tables of the same names does not run.</summary>
    [Fact]
    public void TheScriptsThatMakeItsTablesRunBeforeIt()
    {
        var script = Path.Combine(SqlSamples.FolderOf("Runs", "tables-in-other-scripts"), "run.sql");
        Assert.Equal(["schema.sql", "data.sql"], SqlProgram.Of(script)!.Before.Select(before => before.Name));
    }

    [Fact]
    public void AScriptThatMakesTheSameTablesIsNotRunBeforeThisOne()
    {
        Written("other.sql", "CREATE TABLE customers (id INTEGER);\nCREATE TABLE orders (id INTEGER);\n");
        var script = Written("queries.sql", "CREATE TABLE customers (id INTEGER, name TEXT);\nSELECT id FROM orders;\n");

        Assert.Empty(SqlProgram.Of(script)!.Before);
        Assert.Equal("no such table: orders", Assert.Single(SqlSamples.RefusedIn(script)).Error.Message);
    }

    [Theory]
    [InlineData("SELECT name::TEXT FROM customers;\n", "PostgreSQL", "::")]
    [InlineData("CREATE TABLE pets (id INT AUTO_INCREMENT PRIMARY KEY);\n", "MySQL", "AUTO_INCREMENT")]
    [InlineData("UPDATE customers c SET city = 'Leeds';\n", "PostgreSQL", "c, a name for customers with no AS,")]
    [InlineData("SELECT name FROM customers WHERE name ~ '^A';\n", "PostgreSQL", "~")]
    [InlineData("SELECT HOUR(name) FROM customers;\n", "MySQL", "HOUR")]
    [InlineData("SELECT STUFF(name, 1, 1, 'a') FROM customers;\n", "SQL Server", "STUFF")]
    [InlineData("SELECT TOP 3 name FROM customers;\n", "SQL Server", "TOP")]
    [InlineData("SELECT NVL(city, 'nowhere') FROM customers;\n", "Oracle", "NVL")]
    public void AScriptForAnotherDatabaseIsReadAndNotRun(string statement, string database, string word)
    {
        var launch = TargetFactory.FromFile(Written("queries.sql", "CREATE TABLE customers (id INTEGER, name TEXT, city TEXT);\n" + statement));

        Assert.True(launch.OnlyRead);
        Assert.Contains($"is written for {database}: {word} on line 2 is not in SQLite", launch.NotRunBecause, StringComparison.Ordinal);
    }

    /// <summary>What a line for the shell does that is not done here may be what the rest of the script needs, so nothing is refused for want of it.</summary>
    [Theory]
    [InlineData(".import cities.csv cities", "Line 1 of queries.sql reads cities.csv, and there is no such file beside it. So queries.sql was read, and not run.")]
    [InlineData(".read tables.sql", "Line 1 of queries.sql reads tables.sql, and there is no such file beside it. So queries.sql was read, and not run.")]
    [InlineData(".restore shop.db", "Line 1 of queries.sql, .restore shop.db, is for SQLite's own shell. Axiom does not follow it, and what comes after it may need what it does. So queries.sql was read, and not run.")]
    [InlineData(".import \"|dir\" cities", "Line 1 of queries.sql, .import \"|dir\" cities, is for SQLite's own shell. Axiom does not follow it, and what comes after it may need what it does. So queries.sql was read, and not run.")]
    public void AScriptWithALineThatCannotBeFollowedIsNotRun(string line, string because)
    {
        var launch = TargetFactory.FromFile(Written("queries.sql", line + "\nSELECT name FROM cities;\n"));

        Assert.True(launch.OnlyRead);
        Assert.Equal(because, launch.NotRunBecause);
    }

    /// <summary>A script can neither open nor write a file, and is not told that it may not: it is only read.</summary>
    [Theory]
    [InlineData("ATTACH DATABASE 'shop.db' AS shop;", false)]
    [InlineData("vacuum into 'copy.db';", false)]
    [InlineData("ATTACH ':memory:' AS other;", true)]
    [InlineData("VACUUM;", true)]
    public void AScriptThatIsForADatabaseFileIsNotRun(string statement, bool isRun)
    {
        var script = Written("queries.sql", "CREATE TABLE pets (name TEXT);\n" + statement + "\n");

        Assert.Equal(isRun ? null : "Line 2 of queries.sql is for a database file on the disk, and Axiom runs a script only in an empty database of its own. So queries.sql was read, and not run.", SqlProgram.Of(script)!.NotRunBecause);
        if (isRun) Assert.Empty(SqlSamples.RefusedIn(script));
        Assert.Equal(["queries.sql"], Directory.EnumerateFiles(Path.GetDirectoryName(script)!).Select(Path.GetFileName));
    }

    /// <summary>A database file that is not there is made by .open, empty, and a script runs in an empty one here. One that is there may hold the tables.</summary>
    [Fact]
    public void AScriptThatOpensADatabaseRunsWhereThereIsNone()
    {
        var script = Written("queries.sql", ".open shop.db\nCREATE TABLE pets (name TEXT);\n");
        Assert.Null(SqlProgram.Of(script)!.NotRunBecause);

        Written("shop.db", "");
        Assert.StartsWith("Line 1 of queries.sql, .open shop.db,", SqlProgram.Of(script)!.NotRunBecause, StringComparison.Ordinal);
    }

    /// <summary>A query with no end to its rows is stopped when its time is up, and the program goes on.</summary>
    [Fact]
    public void AQueryThatNeverEndsIsStopped()
    {
        var script = Written("endless.sql", "WITH RECURSIVE counted (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM counted) SELECT COUNT(*) FROM counted;\n");
        var run = SqlSamples.Run(script, TimeSpan.FromSeconds(2));

        Assert.Equal(RunOutcome.TimedOut, run.Outcome);
        Assert.InRange(run.Duration.TotalSeconds, 1.5, 15);
    }

    /// <summary>A question of Axiom's own is stopped by the steps it takes, which are as many on a slow computer, and the next one is given its own.</summary>
    [Fact]
    public void AQuestionIsStoppedByItsSteps()
    {
        using var database = new SqliteDatabase(mostSteps: 1_000_000);
        const string count = "WITH RECURSIVE counted (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM counted WHERE n < {0}) SELECT MAX(n) FROM counted";
        Assert.Equal(1000L, Assert.Single(Assert.Single(database.Run(string.Format(CultureInfo.InvariantCulture, count, 1000)).Rows)));
        Assert.False(database.IsOutOfSteps);

        Assert.True(database.Run(string.Format(CultureInfo.InvariantCulture, count, 1_000_000)).Stopped!.WasInterrupted);
        Assert.True(database.IsOutOfSteps);

        database.MayTake(100_000_000);
        Assert.Equal(1_000_000L, Assert.Single(Assert.Single(database.Run(string.Format(CultureInfo.InvariantCulture, count, 1_000_000)).Rows)));
    }

    /// <summary>The memory SQLite may have is Axiom's own rule, so running out of it is no mistake of the script's.</summary>
    [Theory]
    [InlineData(7, true)]
    [InlineData(13, true)]
    [InlineData(1, false)]
    [InlineData(18, false)]
    public void OnlyAxiomsOwnLimitOfMemoryIsNoRefusal(int code, bool isAxioms) => Assert.Equal(isAxioms, new SqliteStop("stopped", code, null, true).IsForWantOfRoom);

    /// <summary>A right change is shown to be right though the script has other mistakes, and one that puts nothing right is not.</summary>
    [Fact]
    public async Task AChangeIsJudgedByItsOwnStatement()
    {
        var script = Written("queries.sql", "CREATE TABLE customers (id INTEGER, name TEXT);\nSELECT nme FROM customers;\nSELECT name FORM customers;\n");
        var (error, _, change) = SqlSamples.RefusedIn(script).First();
        var source = SourceFile.ReadOnce(script)!;

        var verified = await FixRun.CheckAsync(Verification.NotTested, source, change!, error, null, CancellationToken.None, carriedOn: true);
        Assert.Equal(StageResult.Passed, verified.ResultOf(VerificationStage.Ran));

        var wrong = new LocalFix { RuleId = "none", Title = "", Explanation = "", File = script, StartLine = 2, RemoveCount = 1, NewLines = ["SELECT nme  FROM customers;"] };
        var refused = await FixRun.CheckAsync(Verification.NotTested, source, wrong, error, null, CancellationToken.None, carriedOn: true);
        Assert.Equal(StageResult.Failed, refused.ResultOf(VerificationStage.Ran));
    }

    /// <summary>A mistake that could not be reached before the change is no failure of the change.</summary>
    [Fact]
    public async Task AMistakeMetOnlyAfterTheChangeIsSaidAsOne()
    {
        var script = Written("queries.sql", "CREATE TABLE customers (id INTEGER, name TEXT,);\nSELECT nme FROM customers;\n");
        var (error, _, change) = SqlSamples.RefusedIn(script).First();

        var verified = await FixRun.CheckAsync(Verification.NotTested, SourceFile.ReadOnce(script)!, change!, error, null, CancellationToken.None, carriedOn: true);
        Assert.Equal(StageResult.Inconclusive, verified.ResultOf(VerificationStage.Ran));
        Assert.Contains("It then refused one it could not get to before: no such column: nme", verified.Steps.Single(step => step.Stage == VerificationStage.Ran).Detail, StringComparison.Ordinal);
    }

    private async Task<CheckReport> CheckAsync(string script)
    {
        using var http = new FixFinderHttpClient();
        return await new ProgramChecker(http, new FixSourceRegistry()) { Language = CodeLanguage.Sql }.CheckAsync(TargetFactory.FromFile(script));
    }

    /// <summary>Each refused statement is a finding of its own, and one refused only for want of what another would have made is counted with that one.</summary>
    [Fact]
    public async Task ACheckReportsEachStatementThatIsRefused()
    {
        var script = Written("pets.sql", "CREATE TABLE pets (id INTEGER PRIMARY KEY, name TEXT,);\nINSERT INTO pets (id, name) VALUES (1, 'Rex');\nSELECT name FROM pets;\nSELECT COUNT(*) / 2.0 FORM sqlite_master;\n");
        var report = await CheckAsync(script);

        Assert.Equal(["SQLite cannot read it: near \")\": syntax error", "SQLite cannot read it: near \"sqlite_master\": syntax error"], report.Findings.OrderBy(finding => finding.Line).Select(finding => finding.Title));
        var first = report.Findings.Single(finding => finding.Line == 1);
        Assert.Equal("CREATE TABLE pets (id INTEGER PRIMARY KEY, name TEXT);", Assert.Single(first.Fix!.NewLines));
        Assert.Equal("SQLite refused 4 of its statements and ran the others", report.SyntaxSummary);
        Assert.EndsWith(" Lines 2 and 3 were refused only because of it.", first.Explanation, StringComparison.Ordinal);
    }

    /// <summary>Queries for a database that is there already: its tables are not here, which is no mistake, and what cannot be read still is one and is put right.</summary>
    [Fact]
    public async Task TablesOfAnotherDatabaseAreNoMistake()
    {
        var script = Written("answers.sql", "SELECT CompanyName FROM Customers;\nSELCT CompanyName FROM Customers;\nCREATE VIEW UkOrders AS SELECT o.OrderID FROM Orders o;\nSELECT COUNT(*) FROM UkOrders;\n");
        var report = await CheckAsync(script);

        var found = Assert.Single(report.Findings);
        Assert.Equal((2, "sql-misspelt-word", StageResult.Passed), (found.Line, found.Fix?.RuleId, found.Verified.ResultOf(VerificationStage.Ran)));
        Assert.Contains(report.Notes, note => note.StartsWith("Axiom did not run lines 1 and 4 of answers.sql. The tables Customers and Orders are made by no script here,", StringComparison.Ordinal));
    }

    [Fact]
    public void WhatOnlyTheShellHasIsNoTableOfAnotherDatabaseAndManyLinesAreCounted()
    {
        var script = Written("answers.sql", "SELECT value FROM generate_series(1, 3);\n" + string.Concat(Enumerable.Repeat("SELECT CompanyName FROM Customers;\n", 20)));
        var said = SqlSamples.Run(script).Lines.Where(line => line.IsError).Select(line => line.Text).ToList();

        Assert.Equal(2, said.Count);
        Assert.StartsWith("Axiom did not run line 1 of answers.sql: it needs generate_series, ", said[0], StringComparison.Ordinal);
        Assert.StartsWith("Axiom did not run 20 statements of answers.sql, the first on line 2. The table Customers is made by no script here,", said[1], StringComparison.Ordinal);
    }

    /// <summary>A script that makes its own tables and uses one it does not make: its CREATE TABLE may be missing, or the table may be in a database. Both are said, once.</summary>
    [Fact]
    public async Task ATableNobodyMakesIsSaidOnceAndAsAPossibility()
    {
        var script = Written("shop.sql", "CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);\nINSERT INTO customers VALUES (1, 'Ada');\nINSERT INTO payments (customer_id, total) VALUES (1, 30);\nSELECT SUM(total) FROM payments;\n");
        var found = Assert.Single((await CheckAsync(script)).Findings);

        Assert.Equal((3, Severity.Warning, Confidence.Possible), (found.Line, found.Severity, found.Confidence));
        Assert.StartsWith("No script here makes a table or a view named `payments`", found.Explanation, StringComparison.Ordinal);
        Assert.EndsWith("Line 4 was refused only because of it.", found.Explanation, StringComparison.Ordinal);
    }

    /// <summary>customers of one exercise is not Customers of another's database: none of the columns asked for is there.</summary>
    [Theory]
    [InlineData("SELECT CompanyName, Country FROM Customers ORDER BY CompanyName;", false)]
    [InlineData("SELECT name, city FROM customers ORDER BY name;", true)]
    [InlineData("SELECT nme FROM customers;", true)]
    [InlineData("SELECT COUNT(*) AS many FROM customers ORDER BY many;", true)]
    [InlineData("INSERT INTO customers (CustomerID, CompanyName) VALUES ('ALFKI', 'Alfreds');", false)]
    public void AScriptBesideItIsRunFirstOnlyWhereItsColumnsFit(string query, bool fits)
    {
        Written("week1.sql", "CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT, city TEXT);\n");
        var script = Written("week2.sql", query + "\n");

        Assert.Equal(fits ? ["week1.sql"] : [], SqlProgram.Of(script)!.Before.Select(file => file.Name));
    }

    /// <summary>What SQLite 3.28.0 - Windows 10 has one nearly as old - says of each of these, which later versions take: none is a mistake of the script's.</summary>
    [Theory]
    [InlineData("near \"RETURNING\": syntax error", "INSERT INTO t (a) VALUES (1) RETURNING a", "RETURNING")]
    [InlineData("near \"STRICT\": syntax error", "CREATE TABLE s (a INTEGER) STRICT", "STRICT")]
    [InlineData("near \",\": syntax error", "CREATE TABLE s2 (a INTEGER PRIMARY KEY) WITHOUT ROWID, STRICT", "STRICT")]
    [InlineData("near \">\": syntax error", "SELECT note -> 'a' FROM t", "->")]
    [InlineData("near \">>\": syntax error", "SELECT note ->> 'a' FROM t", "->>")]
    [InlineData("RIGHT and FULL OUTER JOINs are not currently supported", "SELECT * FROM t FULL OUTER JOIN u ON t.a = u.a", "RIGHT JOIN and FULL JOIN")]
    [InlineData("near \"DISTINCT\": syntax error", "SELECT a FROM t WHERE a IS NOT DISTINCT FROM 1", "IS DISTINCT FROM")]
    [InlineData("near \"DROP\": syntax error", "ALTER TABLE t DROP COLUMN b", "ALTER TABLE ... DROP COLUMN")]
    [InlineData("near \"FROM\": syntax error", "UPDATE t SET a = u.a FROM u WHERE t.a = u.a", "UPDATE ... FROM")]
    [InlineData("near \"MATERIALIZED\": syntax error", "WITH x AS MATERIALIZED (SELECT 1) SELECT * FROM x", "AS MATERIALIZED")]
    [InlineData("near \"NOT\": syntax error", "WITH x AS NOT MATERIALIZED (SELECT 1) SELECT * FROM x", "AS NOT MATERIALIZED")]
    [InlineData("near \"AS\": syntax error", "CREATE TABLE g (a INTEGER, b INTEGER GENERATED ALWAYS AS (a * 2) VIRTUAL)", "a column worked out from others")]
    [InlineData("near \"FROM\": syntax error", "SELECT SUM(a) FILTER (WHERE a > 1) FROM t", "FILTER after COUNT or SUM")]
    [InlineData("near \"ORDER\": syntax error", "SELECT group_concat(a ORDER BY a) FROM t", "ORDER BY inside the brackets of a function")]
    [InlineData("near \"NULLS\": syntax error", "SELECT a FROM t ORDER BY a NULLS LAST", "NULLS FIRST or NULLS LAST")]
    [InlineData("near \"UPDATE\": syntax error", "INSERT INTO t (a) VALUES (1) ON CONFLICT DO UPDATE SET a = 2", "ON CONFLICT DO UPDATE with no column named")]
    [InlineData("near \"ALTER\": syntax error", "ALTER TABLE t ALTER COLUMN b DROP NOT NULL", "ALTER TABLE ... ALTER COLUMN")]
    [InlineData("near \"CONSTRAINT\": syntax error", "ALTER TABLE t ADD CONSTRAINT k CHECK (a > 0)", "ALTER TABLE ... CONSTRAINT")]
    [InlineData("near \"DROP\": syntax error", "ALTER TABLE t DROP CONSTRAINT k", "ALTER TABLE ... DROP CONSTRAINT")]
    [InlineData("no such function: iif", "SELECT iif(a, 2, 3) FROM t", "iif")]
    public void WhatAnOlderSqliteCannotReadYetIsNoMistake(string said, string statement, string needed)
    {
        Assert.StartsWith($"{needed}, which later versions of SQLite have, and the one {(OperatingSystem.IsWindows() ? "that is a part of this Windows" : SqliteLibrary.Whose)}, 3.28.0, has not", SqliteExtras.NotHere(said, statement, "3.28.0"), StringComparison.Ordinal);
        if (!said.StartsWith("no such", StringComparison.Ordinal)) Assert.Null(SqliteExtras.NotHere(said, statement, "3.53.4"));
        Assert.Null(SqliteExtras.NotHere(said.Replace("near \"", "near \"x", StringComparison.Ordinal).Replace("RIGHT", "LEFT", StringComparison.Ordinal).Replace("iif", "iiff", StringComparison.Ordinal), statement, "3.28.0"));
    }

    /// <summary>This SQLite, of 2026, adds and takes away a rule and lets a column be NULL or not, and no other change of a table's rules.</summary>
    [Theory]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT named CHECK (name <> '');", true)]
    [InlineData("ALTER TABLE customers DROP CONSTRAINT named;", true)]
    [InlineData("ALTER TABLE customers ALTER COLUMN name DROP NOT NULL;", true)]
    [InlineData("ALTER TABLE customers ALTER name SET NOT NULL;", true)]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT once UNIQUE (name);", false)]
    [InlineData("ALTER TABLE customers ALTER COLUMN name TYPE TEXT;", false)]
    public void WhatSqliteChangesOfATableIsReadAsIts(string change, bool isSqlites) => Assert.Equal(isSqlites, SqlScript.Read(change).NotInSqlite is null);

    /// <summary>SQLite's own shell has REGEXP and median, and the SQLite of Windows was built without them: a script that uses them is not wrong, and is told what was not run.</summary>
    [Fact]
    public async Task WhatOnlyThisSqliteLacksIsNoMistakeAndIsSaid()
    {
        var script = Written("marks.sql", "CREATE TABLE marks (name TEXT, mark INTEGER);\nINSERT INTO marks VALUES ('Ada', 90), ('Alan', 41);\nCREATE TABLE middle AS SELECT median(mark) AS mark FROM marks;\nSELECT mark FROM middle;\nSELECT name FROM marks WHERE name REGEXP '^A' ORDER BY name;\n");
        var report = await CheckAsync(script);

        Assert.Empty(report.Findings);
        Assert.Equal([3, 4, 5], report.Notes.Where(note => note.StartsWith("Axiom did not run line ", StringComparison.Ordinal)).Select(note => int.Parse(note.Split(' ')[5], System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Contains(report.Notes, note => note.StartsWith("Axiom did not run line 5 of marks.sql: it needs REGEXP, ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACheckOfARightScriptFindsNothing()
    {
        var script = Written("right.sql", "CREATE TABLE pets (id INTEGER PRIMARY KEY, name TEXT);\nINSERT INTO pets (id, name) VALUES (1, 'Rex');\nSELECT name FROM pets ORDER BY name;\n");
        var report = await CheckAsync(script);

        Assert.Empty(report.Findings);
        Assert.Equal("SQLite ran every statement", report.SyntaxSummary);
    }
}
