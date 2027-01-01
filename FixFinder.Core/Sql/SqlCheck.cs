using System.Text.RegularExpressions;

namespace FixFinder.Core.Sql;

/// <summary>What a check of a script's queries has to go by, where the script has got to a statement and not run it yet.</summary>
internal sealed record SqlCheckedPlace(SqlScript Script, SqlPlace Place, SqlRowsAsked Rows)
{
    public SqlSelect Select => Place.Select;

    public SqlDialect Dialect => Place.Dialect;

    /// <summary>Whether SQLite, or a database not known, reads the script: what only SQLite lets through is said of these.</summary>
    public bool MayBeSqlite => Dialect is SqlDialect.Any or SqlDialect.Sqlite;

    public string Written(SqlExpr expression) => Script.Written(expression.Whole);

    /// <summary>A piece of the script to put into a sentence: on one line, and cut short where it is long.</summary>
    public string Said(SqlExpr expression) => Said(expression.Whole);

    public string Said(SqlSpan span)
    {
        var written = Regex.Replace(Script.Written(span), @"\s+", " ");
        return written.Length <= 70 ? $"`{written}`" : $"`{written[..66]}...`";
    }

    /// <summary>The sign or the word between the two sides of a comparison or a condition.</summary>
    public SqlSpan SignOf(SqlBinary binary)
    {
        var start = binary.Left.Whole.End;
        var between = Script.Written(new SqlSpan(start, binary.Right.Whole.Start));
        var at = between.IndexOf(binary.Sign, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? new SqlSpan(start, binary.Right.Whole.Start) : new SqlSpan(start + at, start + at + binary.Sign.Length);
    }

    /// <summary>Writes one more condition into WHERE, which the rows must pass beside what is there.</summary>
    public IReadOnlyList<SqlEdit> AndAlso(SqlSelect select, string condition)
    {
        if (select.Where is not { } where) return [SqlEdit.After(select.From!.Span, $" WHERE {condition}")];
        return where is SqlBinary { Sign: "OR" or "XOR", IsInBrackets: false }
            ? [SqlEdit.Before(where.Whole, "("), SqlEdit.After(where.Whole, $") AND {condition}")]
            : [SqlEdit.After(where.Whole, $" AND {condition}")];
    }

    /// <summary>Takes one of WHERE's conditions out, and the word WHERE with it where it is the only one. Null where it is not one on its own.</summary>
    public SqlEdit? Without(SqlExpr where, SqlExpr part)
    {
        if (where == part)
        {
            var word = Script.Text.LastIndexOf("WHERE", where.Whole.Start, StringComparison.OrdinalIgnoreCase);
            if (word < 0) return null;
            while (word > 0 && char.IsWhiteSpace(Script.Text[word - 1])) word--;
            return new SqlEdit(new SqlSpan(word, where.Whole.End), "");
        }

        return SqlWalk.Within(where, intoQueries: false).OfType<SqlBinary>().Where(both => both.Sign == "AND").Select(both =>
            both.Right == part ? new SqlEdit(new SqlSpan(both.Left.Whole.End, part.Whole.End), "") : both.Left == part ? new SqlEdit(new SqlSpan(part.Whole.Start, both.Right.Whole.Start), "") : null).FirstOrDefault(edit => edit is not null);
    }

    public string NameFor(SqlVisible table, string column) => table.Name is { } name && Place.Scope.Tables.Count > 1 ? $"{Quoted(name)}.{Quoted(column)}" : Quoted(column);

    private static string Quoted(string name) => Regex.IsMatch(name, @"^[A-Za-z_]\w*$") ? name : $"\"{name}\"";

    /// <summary>A value of a row, as a sentence says it.</summary>
    public static string Shown(object? value) => value switch
    {
        null => "NULL",
        string text => $"'{text}'",
        double number => number.ToString(System.Globalization.CultureInfo.InvariantCulture),
        byte[] => "bytes",
        _ => $"{value}",
    };

    public static string RowsOf(long count) => count == 1 ? "1 row" : $"{count} rows";
}
