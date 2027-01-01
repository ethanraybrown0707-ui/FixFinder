using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Sql;

/// <summary>
/// Looks for what SQL runs without a word and its writer did not mean. Each check goes by what the script says of its tables and, where
/// SQLite can run the script, by the rows the tables hold when it gets to the statement. Every one was tried in SQLite and in PostgreSQL 19.
/// </summary>
internal static partial class SqlChecks
{
    private static readonly IReadOnlyList<Func<SqlCheckedPlace, IEnumerable<SqlClaim>>> OfAPlace =
    [
        EqualsNull, CaseWhenNull, NotInWithNull, ExistsOfAnAggregate, OuterJoinUndone, EmptyRowCounted, MissingInASum, JoinedByNothing, NaturalJoinOfOtherColumns, JoinedByTheWrongColumn, CountedManyTimes, AddedManyTimes,
        NothingPasses, EverythingPasses, BetweenBackwards, ConditionOfAValue, AndBeforeOr, ComparedWithItself, PatternSigns, BranchNeverReached, LastDayLeftOut, FractionLost, AverageOfWholes, TextsAdded,
        ColumnOfManyRows, OrderedByAText, CommaLeftOut, DistinctOfOneColumn, OneOfManyRows, ColumnFromOutside, NumbersAsTexts, DividedByZero, SignForOr, PageOfNoOrder, FirstOfNoOrder, TextInDoubleQuotes,
    ];

    public static IReadOnlyList<string> Ids { get; } =
    [
        "logic-sql-added-many-times", "logic-sql-and-before-or", "logic-sql-and-for-a-comma", "logic-sql-between-backwards", "logic-sql-case-never-reached", "logic-sql-case-when-null",
        "logic-sql-column-from-outside", "logic-sql-column-in-a-type", "logic-sql-column-of-many-rows", "logic-sql-comma-left-out", "logic-sql-compared-with-itself", "logic-sql-count-star-left-join",
        "logic-sql-counted-many-times", "logic-sql-date-written-another-way", "logic-sql-distinct-of-one-column", "logic-sql-divided-by-zero", "logic-sql-equals-null", "logic-sql-everything-passes", "logic-sql-exists-count",
        "logic-sql-first-of-no-order", "logic-sql-fraction-lost", "logic-sql-heading-imported", "logic-sql-join-on-wrong-column", "logic-sql-join-without-condition", "logic-sql-last-day-left-out", "logic-sql-left-join-undone",
        "logic-sql-missing-in-a-sum", "logic-sql-natural-join", "logic-sql-no-such-day", "logic-sql-not-in-null", "logic-sql-nothing-passes", "logic-sql-numbers-as-texts",
        "logic-sql-one-of-many-rows", "logic-sql-or-sign", "logic-sql-ordered-by-a-text", "logic-sql-page-of-no-order", "logic-sql-pattern-sign", "logic-sql-pattern-with-equals", "logic-sql-refers-to-no-row",
        "logic-sql-text-in-a-number", "logic-sql-text-in-double-quotes", "logic-sql-text-too-long", "logic-sql-texts-added", "logic-sql-value-alone",
    ];

    public static IReadOnlyList<SqlClaim> Find(SqlScript script) => Find(new SqlProgram(new SqlScriptFile("", script), [], []));

    /// <summary>What is wrong in the chosen script of a program, with the tables the others have made and filled by then.</summary>
    public static IReadOnlyList<SqlClaim> Find(SqlProgram program)
    {
        var script = program.Chosen.Script;
        var found = new List<SqlClaim>();
        var catalog = new SqlCatalog(script.Dialect);
        using var rows = new SqlRowsAsked(script, program.NotRunBecause is null);
        var broken = new HashSet<string>(StringComparer.Ordinal);
        var references = new List<(string Key, SqlClaim Claim)>();
        var hasOthersRows = false;
        foreach (var (file, statement) in program.InOrder)
        {
            if (!ReferenceEquals(file, program.Chosen))
            {
                var put = rows.GoPast(statement, file.Script);
                if (file.Import is { PutsItsHeadingIn: true } import && ReferenceEquals(import.From, program.Chosen) && ReferenceEquals(statement, file.Script.Statements[0])) found.Add(HeadingImported(import, put?.Stopped));
                if (put?.Stopped is null) catalog.Apply(statement);
                hasOthersRows = true;
                continue;
            }

            // A row another script put in, that refers to none, is that script's mistake.
            if (hasOthersRows) broken.UnionWith(Broken(rows)?.Select(each => each.Key) ?? []);
            hasOthersRows = false;
            foreach (var place in new SqlPlaces(catalog).Of(statement))
            {
                var at = new SqlCheckedPlace(script, place, rows);
                foreach (var check in OfAPlace) found.AddRange(check(at));
            }

            found.AddRange(OfAStatement(script, statement, catalog, rows));

            // What SQLite refuses made no table, and what is known of the others stays as it was.
            var answer = rows.GoPast(statement);
            if (answer?.Stopped is null) catalog.Apply(statement);
            if (statement is SqlInsert or SqlUpdate or SqlDelete && answer is { Stopped: null }) references.AddRange(BrokenReferences(script, statement, catalog, rows, broken));
        }

        // A row may be put in before the one it refers to: only what is still missing at the end is a mistake.
        if (references.Count > 0)
        {
            var left = StillBroken(rows);
            found.AddRange(references.Where(each => left is null || left.Contains(each.Key)).Select(each => each.Claim));
        }

        return [.. found.GroupBy(claim => claim.OnceFor is { } once ? (claim.Id, once) : (claim.Id, $"{claim.At}")).Select(Once).OrderBy(claim => claim.At.Start)];
    }

    /// <summary>The first of some claims that say the same of several rows, with how many more there are.</summary>
    private static SqlClaim Once(IEnumerable<SqlClaim> same)
    {
        var all = same.DistinctBy(claim => claim.At).ToList();
        if (all.Count == 1) return all[0];
        return all[0] with
        {
            Message = $"{all[0].Message}. So it is for {all.Count - 1} more {all[0].OfTheOthers}",
            Change = all.All(claim => claim.Change is not null) ? all[0].Change! with { Edits = [.. all.SelectMany(claim => claim.Change!.Edits)] } : all[0].Change,
        };
    }

    // ---- What statements put into tables ----

    private static IEnumerable<SqlClaim> OfAStatement(SqlScript script, SqlStatement statement, SqlCatalog catalog, SqlRowsAsked rows)
    {
        switch (statement)
        {
            case SqlUpdate update:
                foreach (var change in update.Changes) 
                {
                    if (AndForAComma(script, update, change, catalog) is { } claim) yield return claim;
                    else if (change is { Columns: [var name] } && catalog.Find(update.Table.Name)?.Column(name) is { } column && ValuePut(script, catalog, update.Table.Name, column, change.Value) is { } wrong) yield return wrong;
                }

                break;
            case SqlCreateTable made:
                foreach (var column in made.Columns)
                {
                    if (ColumnInAType(script, made, column) is { } claim) yield return claim;
                }

                break;
            case SqlInsert { Source.Body: SqlRows values } insert:
                // A row that is written out has no columns to name.
                if (script.Dialect is SqlDialect.Any or SqlDialect.Sqlite)
                {
                    foreach (var name in values.Rows.SelectMany(row => row.Items).OfType<SqlColumn>().Where(column => column is { InDoubleQuotes: true, Table: null })) yield return InDoubleQuotes(script, name);
                }

                if (catalog.Find(insert.Table.Name) is not { InFull: true } table) break;
                var columns = insert.Columns.Count > 0 ? insert.Columns.Select(table.Column).ToList() : [.. table.Columns];
                foreach (var row in values.Rows.Where(row => row.Items.Count == columns.Count))
                {
                    for (var index = 0; index < columns.Count; index++)
                    {
                        if (columns[index] is { } column && ValuePut(script, catalog, insert.Table.Name, column, row.Items[index]) is { } wrong) yield return wrong;
                    }
                }

                break;
        }
    }

    /// <summary>.import into a table that is there already: every line of the file is then a row of it, the first one too.</summary>
    private static SqlClaim HeadingImported(SqlImport import, SqliteStop? refused)
    {
        var heading = string.Join(", ", import.FirstRow.Take(import.IntoATable!.Columns.Count).Select(value => SqlCheckedPlace.Shown(value)));
        var (line, command) = (import.Line, Regex.Match(import.Line.Written, @"^\s*\.\w+"));
        return new SqlClaim("logic-sql-heading-imported", line.Span,
            $"`{import.Table}` is there already, so every line of the file goes in as a row, and the first one is the columns' names. " + (refused is null ? $"`{import.Table}` then has a row that says {heading}" : $"SQLite refuses {heading} as a row: {refused.Message}"))
        {
            Severity = Severity.Error,
            Confidence = Confidence.Certain,
            Change = new SqlChange("Leave the first line out", "--skip 1 goes past one line of the file. The shell has it since SQLite 3.32.", SqlEdit.After(new SqlSpan(line.Span.Start, line.Span.Start + command.Length), " --skip 1")),
        };
    }

    /// <summary>SET name = 'Ada' AND city = 'Paris': one value made of two conditions, where two columns were meant.</summary>
    private static SqlClaim? AndForAComma(SqlScript script, SqlUpdate update, SqlColumnChange change, SqlCatalog catalog)
    {
        if (change.Value is not SqlBinary { Sign: "AND", IsInBrackets: false } both) return null;
        var parts = SqlQueries.Ands(both).ToList();
        var table = catalog.Find(update.Table.Name);
        if (parts[0] is SqlBinary { IsComparison: true } or SqlIsNull or SqlIn or SqlLike or SqlBetween || change.Columns is [var name] && table?.Column(name)?.Facts.Kind == SqlKind.Truth && SqlTest.ValueOf(parts[0]) is null) return null;
        if (parts.Skip(1).Any(part => part is not SqlBinary { Sign: "=", Left: SqlColumn { Table: null } other } || table is { InFull: true } && table.Column(other.Name) is null)) return null;

        var others = parts.Skip(1).Select(part => ((SqlColumn)((SqlBinary)part).Left).Name).ToList();
        var signs = parts.Skip(1).Select((part, index) => new SqlSpan(parts[index].Whole.End, part.Whole.Start)).ToList();
        string Said(SqlSpan span) => $"`{Regex.Replace(script.Written(span), @"\s+", " ")}`";
        return new SqlClaim("logic-sql-and-for-a-comma", change.Span,
            $"`{change.Columns[0]}` is set to one value, the true or false of {Said(change.Value.Span)}, and {string.Join(" and ", others.Select(other => $"`{other}`"))} {(others.Count == 1 ? "is" : "are")} only compared, never changed",
            new SqlChange("Put a comma between the columns", "SET takes a list of columns, each with its new value.", [.. signs.Select(span => new SqlEdit(span, ", "))]))
        {
            Severity = Severity.Error,
            Confidence = Confidence.Certain,
        };
    }

    [GeneratedRegex(@"^(?<type>\w+)\s+(?<name>\w+)\s+(?<next>\w+)(?:\s*\([^()]*\))?$")]
    private static partial Regex TwoTypes();

    private static readonly HashSet<string> TypesOfOneWord = new(StringComparer.OrdinalIgnoreCase)
    {
        "INTEGER", "INT", "SMALLINT", "BIGINT", "TINYINT", "TEXT", "VARCHAR", "CHAR", "NVARCHAR", "REAL", "FLOAT", "DOUBLE", "DECIMAL", "NUMERIC", "DATE", "DATETIME", "TIMESTAMP", "TIME", "BOOLEAN", "BOOL", "BLOB",
    };

    private static readonly HashSet<string> WordsInsideATypesName = new(StringComparer.OrdinalIgnoreCase) { "UNSIGNED", "SIGNED", "BIG", "LONG", "SMALL", "MEDIUM", "TINY", "WITH", "WITHOUT", "VARYING", "PRECISION", "NATIONAL", "NATIVE", "CHARACTER", "SUB_TYPE" };

    /// <summary>id INTEGER name TEXT: with no comma after INTEGER, SQLite takes the three words for the type of id, and there is no column name.</summary>
    private static SqlClaim? ColumnInAType(SqlScript script, SqlCreateTable made, SqlColumnMade column)
    {
        if (script.Dialect is not (SqlDialect.Any or SqlDialect.Sqlite) || column.Type is not { } type || TwoTypes().Match(script.Written(type.Span)) is not { Success: true } words) return null;
        var (first, name, next) = (words.Groups["type"].Value, words.Groups["name"].Value, words.Groups["next"].Value);
        if (!TypesOfOneWord.Contains(first) || !TypesOfOneWord.Contains(next) || TypesOfOneWord.Contains(name) || WordsInsideATypesName.Contains(name) || made.Columns.Any(other => other.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return null;
        return new SqlClaim("logic-sql-column-in-a-type", type.Span, $"With no comma after {first}, SQLite takes `{script.Written(type.Span)}` for the type of `{column.Name}`. `{made.Name}` has no column `{name}`",
            new SqlChange("Put the comma in", $"`{name}` is then a column of its own.", new SqlEdit(new SqlSpan(type.Span.Start + first.Length, type.Span.Start + first.Length), ",")))
        {
            Severity = Severity.Error,
            Confidence = Confidence.Certain,
        };
    }

    /// <summary>A written value that a column takes, and that is not one of the values its type is for.</summary>
    private static SqlClaim? ValuePut(SqlScript script, SqlCatalog catalog, string table, SqlKnownColumn column, SqlExpr value)
    {
        if (value is not SqlConstant { Kind: SqlConstantKind.Text, Value: string text } || column.Made?.Type is not { } type) return null;
        var at = $"`{table}.{column.Name}`";
        var refuses = catalog.Dialect is SqlDialect.Any or SqlDialect.Sqlite ? "SQLite keeps it all the same" : $"{SqlScript.NameOf(catalog.Dialect)} refuses it";

        // PostgreSQL has numbers that are written with letters, and its MONEY takes the sign of the currency.
        if (column.Facts.IsNumber && !type.Name.Contains("MONEY", StringComparison.Ordinal) && !Regex.IsMatch(text, @"^\s*[-+]?(\d[\d_]*\.?\d*|\.\d+)([eE][-+]?\d+)?\s*$") &&
            !(catalog.Dialect == SqlDialect.PostgreSql && Regex.IsMatch(text, @"^\s*([-+]?inf(inity)?|nan|[-+]?0[xob][\da-f_]+)\s*$", RegexOptions.IgnoreCase)))
        {
            return new SqlClaim("logic-sql-text-in-a-number", value.Span,
                $"{at} is made for numbers, as {type.Name}, and `{script.Written(value.Span)}` is a text that is none. {refuses}{(catalog.Dialect is SqlDialect.Any or SqlDialect.Sqlite ? ", and SUM then counts it as 0" : "")}")
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
                OnceFor = at,
            };
        }

        if (column.Facts.Kind == SqlKind.Date && type.Name.Split(' ')[0] is "DATE" or "DATETIME" or "TIMESTAMP" or "DATETIME2" or "SMALLDATETIME" && Regex.Match(text, @"^(\d{4})-(\d\d?)-(\d\d?)") is var iso)
        {
            if (iso.Success && !IsADay(int.Parse(iso.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(iso.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(iso.Groups[3].Value, CultureInfo.InvariantCulture)))
            {
                return new SqlClaim("logic-sql-no-such-day", value.Span, $"There is no such day as {iso.Value}, and {at} is made for dates. {refuses}")
                {
                    Severity = Severity.Error,
                    Confidence = Confidence.Certain,
                    OnceFor = at,
                };
            }

            if (catalog.Dialect is SqlDialect.Any or SqlDialect.Sqlite && (iso.Success && iso.Groups[2].Length + iso.Groups[3].Length < 4 || !iso.Success && Regex.IsMatch(text, @"^\d{1,4}[/.-]\d{1,2}[/.-]\d{1,4}")))
            {
                return new SqlClaim("logic-sql-date-written-another-way", value.Span,
                    $"SQLite keeps a date as the text it is given, and its own functions read only 2026-01-05, the year first and two digits each for the month and the day: for `{script.Written(value.Span)}` they give NULL, and it sorts as a text")
                {
                    Severity = Severity.Warning,
                    Confidence = Confidence.Certain,
                    OnceFor = at,
                };
            }
        }

        if (column.Facts.Kind == SqlKind.Text && type.Sizes is [var size] && size > 0 && text.TrimEnd().Length > size && type.Name.Contains("CHAR", StringComparison.Ordinal))
        {
            return new SqlClaim("logic-sql-text-too-long", value.Span,
                $"`{script.Written(value.Span)}` is {text.TrimEnd().Length} letters long, and {at} is made for {size}, as {type.Name}({size}). " +
                (catalog.Dialect is SqlDialect.Any or SqlDialect.Sqlite ? "SQLite does not hold a column to its length and keeps all of it, and PostgreSQL refuses the row" : refuses))
            {
                Severity = Severity.Warning,
                Confidence = Confidence.Certain,
                OnceFor = at,
            };
        }

        return null;
    }

    private static bool IsADay(int year, int month, int day) => year is > 0 and < 10000 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    // ---- Rows that refer to none ----

    private static IReadOnlyList<(string Key, string Table, long Row, string Parent, int Which)>? Broken(SqlRowsAsked rows) => rows.Ask("PRAGMA foreign_key_check", 200)?
        .Where(row => row is [string, long, string, long]).Select(row => (Key: string.Join('\u0001', row), (string)row[0]!, (long)row[1]!, (string)row[2]!, (int)(long)row[3]!)).ToList();

    private static HashSet<string>? StillBroken(SqlRowsAsked rows) => Broken(rows)?.Select(each => each.Key).ToHashSet();

    private static IEnumerable<(string Key, SqlClaim Claim)> BrokenReferences(SqlScript script, SqlStatement statement, SqlCatalog catalog, SqlRowsAsked rows, HashSet<string> known)
    {
        if (!catalog.Relations.Any(relation => relation.References.Count > 0) || Broken(rows) is not { } broken) yield break;
        foreach (var (key, table, row, parent, which) in broken.Where(each => known.Add(each.Key)))
        {
            // SQLite numbers a table's references from the last one written.
            if (rows.Ask($"PRAGMA foreign_key_list({ColumnNamed(table)})")?.FirstOrDefault(each => each is [long id, ..] && id == which) is not [_, _, _, string column, ..]) continue;
            var value = rows.Ask($"SELECT {ColumnNamed(column)} FROM {ColumnNamed(table)} WHERE rowid = {row}", 1) is [[var held]] ? SqlCheckedPlace.Shown(held) : null;
            if (value is null) continue;
            yield return (key, new SqlClaim("logic-sql-refers-to-no-row", PlaceOf(script, statement, value),
                $"`{column}` of `{table}` refers to a row of `{parent}`, and `{parent}` has none for {value}. SQLite keeps the row all the same, as it checks references only once `PRAGMA foreign_keys = ON` is given; PostgreSQL refuses it")
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            });
        }
    }

    /// <summary>The row of an INSERT that holds a value, or the whole statement.</summary>
    private static SqlSpan PlaceOf(SqlScript script, SqlStatement statement, string value) =>
        statement is SqlInsert { Source.Body: SqlRows values } && values.Rows.Where(row => row.Items.Any(item => script.Written(item.Whole) == value)).ToList() is [var only] ? only.Span : statement.Span;
}
