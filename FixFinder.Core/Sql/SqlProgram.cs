using System.Text.RegularExpressions;

namespace FixFinder.Core.Sql;

/// <summary>A script file as it was read.</summary>
internal sealed record SqlScriptFile(string Path, SqlScript Script)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>For a file of values that a .import line names: where it comes from and where it goes.</summary>
    public SqlImport? Import { get; init; }

    /// <summary>The file another name stands for in this script, from the folder it is in. Null where there is none.</summary>
    public string? Beside(string name)
    {
        if (name.Length == 0 || name.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return null;
        var named = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!, name));
        return File.Exists(named) ? named : null;
    }
}

/// <summary>A script with those that have to be run before it for the tables it uses to be there: schema.sql before queries.sql.</summary>
/// <param name="Before">In the order they are run: the scripts of its folder that make the tables it uses and does not make, and those that fill them.</param>
/// <param name="NotMade">The tables it uses that no script of its folder makes, each at its first use.</param>
internal sealed partial record SqlProgram(SqlScriptFile Chosen, IReadOnlyList<SqlScriptFile> Before, IReadOnlyList<SqlTable> NotMade)
{
    private const int MostFilesLookedIn = 60;
    private const long LargestFileLookedIn = 4_000_000;

    [GeneratedRegex(@"^\s*CREATE\s+(?:(?:TEMP|TEMPORARY|VIRTUAL|UNLOGGED|MATERIALIZED|OR\s+REPLACE)\s+)*(?:TABLE|VIEW)\s+(?:IF\s+NOT\s+EXISTS\s+)?(?:\w+\s*\.\s*)?(?:""(?<name>[^""]+)""|`(?<name>[^`]+)`|\[(?<name>[^\]]+)\]|(?<name>\w+))", RegexOptions.IgnoreCase)]
    private static partial Regex Makes();

    public static bool IsSql(string file) => Path.GetExtension(file).Equals(".sql", StringComparison.OrdinalIgnoreCase);

    public IEnumerable<SqlScriptFile> All => [.. Before, Chosen];

    private readonly Lazy<SqlRunOrder> _order = new(() => SqlRunOrder.Of([.. Before, Chosen]));

    /// <summary>Every statement in the order they run, each with the script it is in.</summary>
    public IReadOnlyList<(SqlScriptFile File, SqlStatement Statement)> InOrder => _order.Value.All;

    /// <summary>Why the script is read and not run, or null where SQLite can run it.</summary>
    public string? NotRunBecause
    {
        get
        {
            if (SqliteDatabase.Version is null) return $"{Chosen.Name} was not run: Axiom runs SQL in {(OperatingSystem.IsWindows() ? "the SQLite that is a part of Windows 10 and later" : "this computer's own SQLite, libsqlite3")}, and there is none here.";
            if (All.FirstOrDefault(file => file.Script.NotInSqlite is not null) is { } other && other.Script.NotInSqlite is { } clue)
            {
                return $"{other.Name} is written for {SqlScript.NameOf(other.Script.Dialect)}: {clue.Word} on line {other.Script.LineOf(clue.At)} is not in SQLite, the one database Axiom runs " +
                       $"scripts in. So {Chosen.Name} was read, and not run.";
            }

            return _order.Value.NotFollowed is { } line ? $"{line} So {Chosen.Name} was read, and not run." : null;
        }
    }

    private readonly Lazy<IReadOnlyList<string>> _made = new(() => [.. SqlRunOrder.Of([.. Before, Chosen]).All.SelectMany(each => NamesMadeBy(each.File.Script, each.Statement)).Distinct(StringComparer.OrdinalIgnoreCase)]);

    /// <summary>Whether a table or a view has to be in a database the script is opened with: nothing here makes one of that name, nor of a name it could be a slip for.</summary>
    public bool IsKeptElsewhere(string name) => !_made.Value.Contains(name, StringComparer.OrdinalIgnoreCase) && SqlRepairs.Near(name, _made.Value) is null;

    /// <summary>
    /// Whether the scripts make tables of their own, with columns written out, that stay when they end. One that makes none, or only views and
    /// what it takes from other tables, is for a database that is there already.
    /// </summary>
    public bool MakesItsOwnTables => _makesItsOwn.Value;

    private readonly Lazy<bool> _makesItsOwn = new(() => Before.Append(Chosen).Any(file => file.Script.Statements.Any(statement => statement switch
    {
        SqlCreateTable { As: null } table => !MakesForNow().IsMatch(file.Script.Written(table.Span)),
        SqlUnread => Makes().IsMatch(file.Script.Written(statement.Span)) && !MakesForNow().IsMatch(file.Script.Written(statement.Span)),
        _ => false,
    })));

    [GeneratedRegex(@"^\s*CREATE\s+(?:TEMP|TEMPORARY|VIEW|OR|MATERIALIZED)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MakesForNow();

    private static IEnumerable<string> NamesMadeBy(SqlScript script, SqlStatement statement)
    {
        if (NameMadeBy(script, statement) is { } name) yield return name;
        if (statement is SqlAlterTable { Alteration: SqlAlteration.RenameTable, To: { } renamed }) yield return renamed;
    }

    /// <summary>The table or the view a statement makes, whether or not the rest of it can be read; null where it makes none.</summary>
    public static string? NameMadeBy(SqlScript script, SqlStatement statement) => statement switch
    {
        SqlCreateTable table => table.Name,
        SqlCreateView view => view.Name,
        SqlUnread or SqlOtherStatement => Makes().Match(script.Written(statement.Span)) is { Success: true } made ? made.Groups["name"].Value : null,
        _ => null,
    };

    public static SqlProgram? Of(string file) => Read(file) is { } chosen ? Of(chosen) : null;

    /// <param name="chosen">The script as it is to be run: a copy of one, where a change is tried in it.</param>
    /// <param name="folder">Where the scripts beside it are, or null for its own folder.</param>
    public static SqlProgram Of(SqlScriptFile chosen, string? folder = null)
    {
        var notMade = UsedAndNotMade([chosen]);
        if (notMade.Count == 0) return new SqlProgram(chosen, [], []);

        // A script that makes a table this one makes too is another program, not the one that comes before it.
        var own = SqlRunOrder.Of([chosen]).All.Select(each => NameMadeBy(each.File.Script, each.Statement)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        own.ExceptWith(chosen.Script.Statements.OfType<SqlDrop>().SelectMany(drop => drop.Names));
        var beside = Beside(chosen, folder ?? Path.GetDirectoryName(Path.GetFullPath(chosen.Path))!).Where(file => !own.Overlaps(TablesMade(file))).ToList();
        var before = new List<SqlScriptFile>();

        // A script that makes a table may itself need one another makes.
        while (UsedAndNotMade([.. before, chosen]) is { Count: > 0 } missing)
        {
            var makers = beside.Except(before).Select(file => (File: file, Makes: TablesMade(file), Columns: ColumnsHeld(file, before.Prepend(chosen)))).Where(each => each.Columns is not 0 && missing.Any(table => each.Makes.Contains(table.Name)))
                .OrderByDescending(each => missing.Count(table => each.Makes.Contains(table.Name))).ThenByDescending(each => each.Columns).ThenBy(each => each.File.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (makers.Count == 0) break;
            before.Insert(0, makers[0].File);
        }

        if (before.Count == 0) return new SqlProgram(chosen, [], notMade);

        var made = before.SelectMany(TablesMade).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filled = before.Append(chosen).SelectMany(TablesFilled).ToHashSet(StringComparer.OrdinalIgnoreCase);
        before.AddRange(beside.Except(before).Where(file => OnlyFills(file) && TablesFilled(file).All(made.Contains) && !TablesFilled(file).Any(filled.Contains)).OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase));
        return new SqlProgram(chosen, before, UsedAndNotMade([.. before, chosen]));
    }

    /// <summary>The other scripts a script is run with: those before it, and those its .read lines name.</summary>
    public static IEnumerable<string> FilesWith(string file) =>
        Of(file) is { } program ? program.InOrder.Select(each => each.File.Path).Distinct(StringComparer.OrdinalIgnoreCase).Where(path => !path.Equals(program.Chosen.Path, StringComparison.OrdinalIgnoreCase)) : [];

    public static SqlScriptFile? Read(string file)
    {
        try
        {
            return new SqlScriptFile(file, SqlScript.Read(File.ReadAllText(file)));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IReadOnlyList<SqlScriptFile> Beside(SqlScriptFile chosen, string folder)
    {
        try
        {
            return [.. new DirectoryInfo(folder).EnumerateFiles("*.sql").Where(file => file.Length <= LargestFileLookedIn && !file.Name.Equals(chosen.Name, StringComparison.OrdinalIgnoreCase))
                .Take(MostFilesLookedIn).Select(file => Read(file.FullName)).OfType<SqlScriptFile>()];
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static HashSet<string> TablesMade(SqlScriptFile file) =>
        file.Script.Statements.Select(statement => NameMadeBy(file.Script, statement)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> TablesFilled(SqlScriptFile file) => file.Script.Statements.OfType<SqlInsert>().Select(insert => insert.Table.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How many of the columns some scripts take from the tables another makes are there, one written a little wrong too, or null where they take
    /// none of theirs. With none there, the customers of one exercise are not the Customers of another's database.
    /// </summary>
    private static int? ColumnsHeld(SqlScriptFile maker, IEnumerable<SqlScriptFile> users)
    {
        var catalog = new SqlCatalog(maker.Script.Dialect);
        foreach (var statement in maker.Script.Statements) catalog.Apply(statement);
        var taken = users.SelectMany(user => user.Script.Statements).SelectMany(statement => ColumnsTaken(catalog, statement)).ToList();
        return taken.Count == 0 ? null : taken.Count(each => !each.Table.InFull || each.Table.Column(each.Column) is not null || SqlRepairs.Near(each.Column, each.Table.Columns.Select(column => column.Name)) is not null);
    }

    /// <summary>The columns a statement takes from tables that are known, where it is plain which table each is of.</summary>
    private static IEnumerable<(SqlRelation Table, string Column)> ColumnsTaken(SqlCatalog catalog, SqlStatement statement)
    {
        if (statement is SqlInsert insert && catalog.Find(insert.Table.Name) is { } into)
        {
            foreach (var column in insert.Columns) yield return (into, column);
        }

        foreach (var place in new SqlPlaces(catalog).Of(statement))
        {
            foreach (var column in place.Everything.OfType<SqlColumn>().Where(column => !column.InDoubleQuotes && !place.Select.Results.Any(result => column.Name.Equals(result.Name, StringComparison.OrdinalIgnoreCase))))
            {
                var tables = place.Scope.Tables.Where(table => column.Table is null || column.Table.Equals(table.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (tables is [{ Relation.IsTable: true } only]) yield return (only.Relation, column.Name);
            }
        }
    }

    /// <summary>Whether a script does nothing but put rows into tables: data.sql beside schema.sql.</summary>
    private static bool OnlyFills(SqlScriptFile file) =>
        file.Script.Statements.Any(statement => statement is SqlInsert) &&
        file.Script.Statements.All(statement => statement is SqlInsert or SqlClientLine || statement is SqlOtherStatement other && other.Words.Split(' ')[0] is "BEGIN" or "COMMIT" or "END" or "PRAGMA" or "START");

    /// <summary>The tables some scripts, run one after another, use before any of them makes them: each at the first place the last one uses it.</summary>
    private static IReadOnlyList<SqlTable> UsedAndNotMade(IReadOnlyList<SqlScriptFile> files)
    {
        var missing = new List<SqlTable>();
        var made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var catalog = new SqlCatalog(files[^1].Script.Dialect);
        foreach (var (file, statement) in SqlRunOrder.Of(files).All)
        {
            foreach (var table in file.Import is null ? TablesUsed(catalog, statement) : [])
            {
                // SQLite keeps tables of its own, whose names start so.
                if (made.Contains(table.Name) || table.Name.StartsWith("sqlite_", StringComparison.OrdinalIgnoreCase) || table.Name.StartsWith("pragma_", StringComparison.OrdinalIgnoreCase)) continue;
                if (!missing.Any(known => known.Name.Equals(table.Name, StringComparison.OrdinalIgnoreCase))) missing.Add(table);
            }

            catalog.Apply(statement);
            made.UnionWith(NamesMadeBy(file.Script, statement));
        }

        return missing;
    }

    private static IEnumerable<SqlTable> TablesUsed(SqlCatalog catalog, SqlStatement statement)
    {
        var named = statement switch
        {
            SqlInsert insert => insert.Table,
            SqlCreateIndex index => new SqlTable(index.Span, null, index.Table, null),
            SqlAlterTable altered => new SqlTable(altered.Span, null, altered.Table, null),
            _ => null,
        };
        var read = new SqlPlaces(catalog).Of(statement).SelectMany(place => place.Scope.Tables.Where(table => place.Scope.Common(table.Relation.Name ?? "") is null)).Select(table => table.Source).OfType<SqlTable>();
        return named is null ? read : read.Prepend(named);
    }

    internal static string Listed(IEnumerable<string> names)
    {
        var all = names.ToList();
        return all.Count == 1 ? all[0] : $"{string.Join(", ", all.SkipLast(1))} and {all[^1]}";
    }
}
