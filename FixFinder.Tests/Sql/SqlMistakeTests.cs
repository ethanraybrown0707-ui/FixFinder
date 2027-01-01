using FixFinder.Core.LocalFixes;
using FixFinder.Core.Parsing.Parsers;
using FixFinder.Core.Sql;

namespace FixFinder.Tests;

/// <summary>What a reader is told of each script of Fixtures/Sql, held to the told.txt beside it, and whether what is offered puts it right.</summary>
public class SqlMistakeTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose()
    {
        _temp.Dispose();
        GC.SuppressFinalize(this);
    }

    public static TheoryData<string> Mistakes => [.. SqlSamples.NamesIn("Mistakes")];

    public static TheoryData<string> Pairs => [.. SqlSamples.NamesIn("Pairs")];

    private static string Mistake(string name) => Path.Combine(SqlSamples.FolderOf("Mistakes", name), name + ".sql");

    private static string Wrong(string name) => Path.Combine(SqlSamples.FolderOf("Pairs", name), "wrong.sql");

    private static string Right(string name) => Path.Combine(SqlSamples.FolderOf("Pairs", name), "right.sql");

    private static string ToldBeside(string script) => File.ReadAllText(Path.Combine(Path.GetDirectoryName(script)!, "told.txt")).ReplaceLineEndings("\n");

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void EachMistakeIsToldAsExpected(string name) => Assert.Equal(ToldBeside(Mistake(name)), SqlSamples.ToldOf(Mistake(name)));

    [Theory]
    [MemberData(nameof(Pairs))]
    public void EachCheckSaysWhatIsWrongAndNothingOfTheRightOne(string name)
    {
        Assert.Equal(ToldBeside(Wrong(name)), SqlSamples.ToldOf(Wrong(name)));
        Assert.Equal("", SqlSamples.ToldOf(Right(name)));
    }

    /// <summary>With the change made, SQLite refuses one statement fewer - or can now read that one and run it, and meets what its rows break.</summary>
    [Theory]
    [MemberData(nameof(Mistakes))]
    public void WithItsChangeMadeTheStatementIsTaken(string name)
    {
        var script = Mistake(name);
        var refused = SqlSamples.RefusedIn(script).ToList();
        foreach (var (error, _, change) in refused.Where(each => each.Change is not null))
        {
            var left = SqlSamples.RefusedIn(Changed(script, change!)).ToList();
            var isReadNow = error.ExceptionType != SqlErrorParser.RuntimeError && left.Any(each => each.Error.ExceptionType == SqlErrorParser.RuntimeError && each.Error.Frames[0].Line == error.Frames[0].Line);
            Assert.True(left.Count < refused.Count || left.Count == refused.Count && isReadNow, $"{change!.RuleId}: {string.Join("; ", left.Select(each => each.Error.Message))}");
        }
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void WithItsChangeMadeTheCheckSaysNothingMore(string name)
    {
        var script = Wrong(name);
        foreach (var claim in SqlSamples.ClaimsIn(script).Where(claim => claim.Fix is not null))
        {
            var changed = Changed(script, claim.Fix!);
            Assert.Empty(SqlSamples.RefusedIn(changed));
            Assert.DoesNotContain(SqlSamples.ClaimsIn(changed), other => other.PatternId == claim.PatternId && other.Line == claim.Line && other.Message == claim.Message);
        }
    }

    /// <summary>A rule or a check that no script here brings out is held to nothing.</summary>
    [Fact]
    public void EveryRuleAndEveryCheckHasAScriptThatBringsItOut()
    {
        var used = SqlSamples.NamesIn("Mistakes").SelectMany(name => SqlSamples.RefusedIn(Mistake(name))).Select(each => each.Change?.RuleId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        Assert.Empty(SqlSamples.Rules.Select(rule => rule.Id).Where(id => !used.Contains(id)));

        var found = SqlSamples.NamesIn("Pairs").SelectMany(name => SqlSamples.ClaimsIn(Wrong(name))).Select(claim => claim.PatternId).ToHashSet(StringComparer.Ordinal);
        Assert.Empty(SqlChecks.Ids.Where(id => !found.Contains(id)));
        Assert.Equal(SqlChecks.Ids.Order(StringComparer.Ordinal), SqlSamples.Checks.Select(check => check.Id).Order(StringComparer.Ordinal));
    }

    /// <summary>A change is offered only where SQLite takes it, so one that would leave the statement refused is not.</summary>
    [Theory]
    [InlineData("SELECT name FROM nobodys;", "no such table: nobodys")]
    [InlineData("SELECT zzzzz FROM customers;", "no such column: zzzzz")]
    [InlineData("SELECT ((name FROM customers;", "near \"FROM\": syntax error")]
    public void WhereNothingFitsNoChangeIsOffered(string statement, string message)
    {
        var script = Written("none.sql", "CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);\n" + statement + "\n");
        var (error, _, change) = Assert.Single(SqlSamples.RefusedIn(script));
        Assert.Equal(message, error.Message);
        Assert.True(change is null || SqlSamples.RefusedIn(Changed(script, change)).Any() is false, change?.Title);
    }

    private const string EmptyTables = "CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT);\nCREATE TABLE orders (id INTEGER PRIMARY KEY, customer_id INTEGER, total INTEGER);\n";

    /// <summary>With no rows to ask about, what a query leaves out by its own conditions is read from them.</summary>
    [Theory]
    [InlineData("SELECT customer_id FROM orders WHERE customer_id IS NOT NULL")]
    [InlineData("SELECT customer_id FROM orders WHERE total > 3 AND customer_id IS NOT NULL")]
    [InlineData("SELECT customer_id FROM orders WHERE NOT (customer_id IS NULL)")]
    [InlineData("SELECT customer_id FROM orders WHERE customer_id > 3")]
    [InlineData("SELECT customer_id FROM orders WHERE customer_id = 3 OR customer_id BETWEEN 7 AND 9")]
    [InlineData("SELECT customer_id FROM orders WHERE customer_id NOT IN (4, 5)")]
    [InlineData("SELECT customer_id FROM orders GROUP BY customer_id HAVING customer_id IS NOT NULL")]
    [InlineData("SELECT MAX(customer_id) FROM orders WHERE customer_id > 0 GROUP BY total")]
    [InlineData("SELECT o.customer_id FROM orders o JOIN customers c ON c.id = o.customer_id")]
    [InlineData("SELECT o.customer_id FROM customers c LEFT JOIN orders o ON o.customer_id = c.id WHERE o.customer_id > 3")]
    [InlineData("SELECT customer_id FROM (SELECT customer_id, total FROM orders WHERE customer_id IS NOT NULL)")]
    public void WhatAQueryLeavesOutItselfIsInNoneOfItsRows(string inBrackets) =>
        Assert.DoesNotContain(SqlSamples.ClaimsIn(Written("names.sql", $"{EmptyTables}SELECT name FROM customers WHERE id NOT IN ({inBrackets});\n")), claim => claim.PatternId == "logic-sql-not-in-null");

    [Theory]
    [InlineData("SELECT customer_id FROM orders", "`customer_id` can be NULL, and with one NULL among the rows the query in brackets gives, NOT IN is never true")]
    [InlineData("SELECT customer_id FROM orders WHERE total > 3", "`customer_id` can be NULL, and with one NULL among the rows the query in brackets gives, NOT IN is never true")]
    [InlineData("SELECT customer_id FROM orders WHERE customer_id IS NOT NULL OR total > 3", "`customer_id` can be NULL, and with one NULL among the rows the query in brackets gives, NOT IN is never true")]
    [InlineData("SELECT o.customer_id FROM customers c LEFT JOIN orders o ON o.customer_id = c.id", "`o.customer_id` can be NULL, and with one NULL among the rows the query in brackets gives, NOT IN is never true")]
    [InlineData("SELECT MAX(customer_id) FROM orders", "`MAX(customer_id)` is NULL in the one row the query in brackets gives, so NOT IN is never true here: whether a value differs from NULL is not known")]
    public void WhatAQueryLeavesInIsSaidThoughItsTablesAreEmpty(string inBrackets, string said) =>
        Assert.Equal(said, Assert.Single(SqlSamples.ClaimsIn(Written("names.sql", $"{EmptyTables}SELECT name FROM customers WHERE id NOT IN ({inBrackets});\n")), claim => claim.PatternId == "logic-sql-not-in-null").Message);

    /// <summary>A check that asks how many rows there are says nothing false of a right script where there are none.</summary>
    [Theory]
    [MemberData(nameof(Pairs))]
    public void ARightScriptIsRightWithNothingInItsTables(string name)
    {
        var script = SqlScript.Read(File.ReadAllText(Right(name)));
        var emptied = script.Statements.OfType<SqlInsert>().Reverse().Aggregate(script.Text, (text, insert) => text.Remove(insert.Span.Start, insert.Span.End - insert.Span.Start));
        Assert.Empty(SqlSamples.ClaimsIn(Written("right.sql", emptied)).Select(claim => $"{claim.Line} {claim.PatternId}: {claim.Message}"));
    }

    /// <summary>A table made from a query that leaves NULL out may be given one later.</summary>
    [Fact]
    public void ATableFilledByAQueryMayBeGivenNullLater()
    {
        var script = Written("placed.sql", $"{EmptyTables}CREATE TABLE placed AS SELECT customer_id FROM orders WHERE customer_id IS NOT NULL;\nINSERT INTO placed (customer_id) VALUES (1), (NULL);\n" +
                                           "SELECT name FROM customers WHERE id NOT IN (SELECT customer_id FROM placed);\n");
        Assert.DoesNotContain(SqlSamples.ClaimsIn(script), claim => claim.PatternId == "logic-sql-not-in-null" && !claim.Message.Contains("is NULL in 1 of the 2 rows", StringComparison.Ordinal));
    }

    private string Written(string name, string text)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_temp.Path, Guid.NewGuid().ToString("N"))).FullName;
        var file = Path.Combine(folder, name);
        File.WriteAllText(file, text);
        return file;
    }

    /// <summary>A copy of a script with a change made in it, and the files of values beside it.</summary>
    private string Changed(string script, LocalFix change)
    {
        var copy = Written(Path.GetFileName(script), string.Join("\n", change.ApplyTo(SourceFile.ReadOnce(script)!)!));
        foreach (var values in Directory.EnumerateFiles(Path.GetDirectoryName(script)!, "*.csv")) File.Copy(values, Path.Combine(Path.GetDirectoryName(copy)!, Path.GetFileName(values)));
        return copy;
    }
}
