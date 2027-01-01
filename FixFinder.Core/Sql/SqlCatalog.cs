namespace FixFinder.Core.Sql;

/// <summary>What sort of value something is, as far as the script shows.</summary>
internal enum SqlKind
{
    Unknown,
    Whole,

    /// <summary>DECIMAL and NUMERIC: exact, with digits after the point. SQLite keeps one that is whole as a whole number.</summary>
    Decimal,

    Fraction,
    Text,
    Date,
    Truth,
    Bytes,
}

/// <param name="MayBeMissing">Whether it can be NULL: null where the script does not show.</param>
internal readonly record struct SqlFacts(SqlKind Kind, bool? MayBeMissing)
{
    public static SqlFacts Unknown => new(SqlKind.Unknown, null);

    public bool IsNumber => Kind is SqlKind.Whole or SqlKind.Decimal or SqlKind.Fraction;
}

/// <param name="Made">Where the script makes it, or null for a column of a query.</param>
internal sealed record SqlKnownColumn(string Name, SqlFacts Facts, SqlColumnMade? Made = null);

/// <param name="Table">The table referred to, and the columns of it that are, empty for its primary key.</param>
internal sealed record SqlKnownReference(IReadOnlyList<string> Columns, string Table, IReadOnlyList<string> Referred);

/// <summary>A table, a view or what a query gives: its columns, and the sets of them no two rows share.</summary>
/// <param name="InFull">Whether these are all of its columns. Where they are not, a name that is not here may still be one of them.</param>
internal sealed record SqlRelation(string? Name, IReadOnlyList<SqlKnownColumn> Columns, bool InFull)
{
    public static SqlRelation NotKnown(string? name) => new(name, [], false);

    /// <summary>The sets of columns no two rows have the same values in, the primary key first.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Keys { get; init; } = [];

    public IReadOnlyList<string> PrimaryKey { get; init; } = [];

    public IReadOnlyList<SqlKnownReference> References { get; init; } = [];

    /// <summary>Whether it holds one row at most, whatever its tables hold.</summary>
    public bool IsOneRow { get; init; }

    /// <summary>Whether the script makes it with CREATE TABLE.</summary>
    public bool IsTable { get; init; }

    public SqlKnownColumn? Column(string name) => Columns.FirstOrDefault(column => column.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The tables and views there are at one place in a script, as the statements before it leave them.</summary>
internal sealed class SqlCatalog(SqlDialect dialect)
{
    private readonly Dictionary<string, SqlRelation> _relations = new(StringComparer.OrdinalIgnoreCase);

    public SqlDialect Dialect => dialect;

    public IEnumerable<SqlRelation> Relations => _relations.Values;

    public SqlRelation? Find(string name) => _relations.GetValueOrDefault(name);

    /// <summary>Takes in what a statement makes, changes or takes away.</summary>
    public void Apply(SqlStatement statement)
    {
        switch (statement)
        {
            case SqlCreateTable made when !(made.IfNotExists && _relations.ContainsKey(made.Name)):
                _relations[made.Name] = made.As is { } query && made.Columns.Count == 0
                    ? TableFilledBy(new SqlQueries(this).RelationOf(query, null), made.Name)
                    : TableOf(made);
                break;
            case SqlCreateView view:
                var shown = new SqlQueries(this).RelationOf(view.Query, null) with { Name = view.Name };
                _relations[view.Name] = view.Columns.Count == 0 ? shown : SqlQueries.Renamed(shown, view.Columns);
                break;
            case SqlCreateIndex { IsUnique: true, Where: null } index when Find(index.Table) is { } table && index.Columns.All(column => column is SqlColumn):
                _relations[index.Table] = table with { Keys = [.. table.Keys, [.. index.Columns.Cast<SqlColumn>().Select(column => column.Name)]] };
                break;
            case SqlDrop { Kind: "TABLE" or "VIEW" } drop:
                foreach (var name in drop.Names) _relations.Remove(name);
                break;
            case SqlAlterTable altered when Find(altered.Table) is { } table:
                Alter(altered, table);
                break;

            // What a statement that was not read, or not read into, makes is not known, and what it changes no longer is.
            case SqlOtherStatement other when other.Words.StartsWith("CREATE TABLE ", StringComparison.Ordinal):
                _relations[other.Words["CREATE TABLE ".Length..]] = SqlRelation.NotKnown(other.Words["CREATE TABLE ".Length..]);
                break;
        }
    }

    /// <summary>Forgets what is known of a table, as where a statement about it could not be read.</summary>
    public void Doubt(string name)
    {
        if (Find(name) is { } table) _relations[name] = table with { InFull = false };
    }

    private void Alter(SqlAlterTable altered, SqlRelation table)
    {
        switch (altered.Alteration)
        {
            case SqlAlteration.AddColumn when altered.Column is { } column:
                _relations[altered.Table] = table with { Columns = [.. table.Columns, ColumnOf(column)], References = [.. table.References, .. ReferenceOf(column)] };
                break;
            case SqlAlteration.DropColumn:
                _relations[altered.Table] = table with { Columns = [.. table.Columns.Where(column => !column.Name.Equals(altered.From, StringComparison.OrdinalIgnoreCase))] };
                break;
            case SqlAlteration.RenameColumn when altered is { From: { } from, To: { } to }:
                _relations[altered.Table] = Renamed(table, from, to);
                break;
            case SqlAlteration.RenameTable when altered.To is { } name:
                _relations.Remove(altered.Table);
                _relations[name] = table with { Name = name };
                break;
            case SqlAlteration.AddRule when altered.Rule is { } rule:
                _relations[altered.Table] = WithRule(table, rule);
                break;
            case SqlAlteration.Other:
                // A rule of it may be gone, and a column that could not be NULL may be NULL now.
                _relations[altered.Table] = SqlRelation.NotKnown(table.Name) with { IsTable = table.IsTable };
                break;
        }
    }

    private static SqlRelation Renamed(SqlRelation table, string from, string to)
    {
        string New(string name) => name.Equals(from, StringComparison.OrdinalIgnoreCase) ? to : name;
        return table with
        {
            Columns = [.. table.Columns.Select(column => column with { Name = New(column.Name) })],
            Keys = [.. table.Keys.Select(key => (IReadOnlyList<string>)[.. key.Select(New)])],
            PrimaryKey = [.. table.PrimaryKey.Select(New)],
            References = [.. table.References.Select(reference => reference with { Columns = [.. reference.Columns.Select(New)] })],
        };
    }

    /// <summary>A table made AS a query: nothing keeps NULL out of it later, whatever the query it was filled by gave.</summary>
    private static SqlRelation TableFilledBy(SqlRelation given, string name) => given with
    {
        Name = name,
        Keys = [],
        IsTable = true,
        Columns = [.. given.Columns.Select(column => column.Facts.MayBeMissing == false ? column with { Facts = column.Facts with { MayBeMissing = null } } : column)],
    };

    private SqlRelation TableOf(SqlCreateTable made)
    {
        var table = new SqlRelation(made.Name, [.. made.Columns.Select(ColumnOf)], InFull: made.As is null)
        {
            IsTable = true,
            Keys = [.. made.Columns.Where(column => column.IsPrimaryKey || column.IsUnique).Select(column => (IReadOnlyList<string>)[column.Name])],
            PrimaryKey = [.. made.Columns.Where(column => column.IsPrimaryKey).Select(column => column.Name)],
            References = [.. made.Columns.SelectMany(ReferenceOf)],
        };
        return made.Rules.Aggregate(table, WithRule);
    }

    private static SqlRelation WithRule(SqlRelation table, SqlRule rule) => rule.Kind switch
    {
        SqlRuleKind.PrimaryKey => table with
        {
            Keys = [rule.Columns, .. table.Keys],
            PrimaryKey = rule.Columns,
            Columns = [.. table.Columns.Select(column => rule.Columns.Contains(column.Name, StringComparer.OrdinalIgnoreCase) ? column with { Facts = column.Facts with { MayBeMissing = false } } : column)],
        },
        SqlRuleKind.Unique => table with { Keys = [.. table.Keys, rule.Columns] },
        SqlRuleKind.ForeignKey when rule.References is { } to => table with { References = [.. table.References, new SqlKnownReference(rule.Columns, to.Table, to.Columns)] },
        _ => table,
    };

    private static IEnumerable<SqlKnownReference> ReferenceOf(SqlColumnMade column) =>
        column.References is { } to ? [new SqlKnownReference([column.Name], to.Table, to.Columns)] : [];

    private SqlKnownColumn ColumnOf(SqlColumnMade column) =>
        new(column.Name, new SqlFacts(KindOf(column.Type), column.NotNull || column.IsPrimaryKey ? false : column.IsGivenByTheDatabase ? null : true), column);

    /// <summary>What sort of value a type holds. A type no database has is one SQLite takes all the same, and nothing is said of it.</summary>
    public static SqlKind KindOf(SqlType? type)
    {
        if (type is null) return SqlKind.Unknown;
        var first = type.Name.Split(' ')[0];
        return first switch
        {
            _ when type.Name.EndsWith("[]", StringComparison.Ordinal) => SqlKind.Unknown,
            "INT" or "INTEGER" or "TINYINT" or "SMALLINT" or "MEDIUMINT" or "BIGINT" or "INT2" or "INT4" or "INT8" or "SERIAL" or "BIGSERIAL" or "SMALLSERIAL" or "UNSIGNED" => SqlKind.Whole,
            "NUMBER" when type.Sizes is [_] or [_, 0] => SqlKind.Whole,
            "DECIMAL" or "NUMERIC" or "DEC" or "NUMBER" or "MONEY" or "SMALLMONEY" => SqlKind.Decimal,
            "REAL" or "FLOAT" or "DOUBLE" or "FLOAT4" or "FLOAT8" or "BINARY_DOUBLE" or "BINARY_FLOAT" => SqlKind.Fraction,
            "CHAR" or "CHARACTER" or "VARCHAR" or "VARCHAR2" or "NVARCHAR" or "NVARCHAR2" or "NCHAR" or "TEXT" or "CLOB" or "NCLOB" or "TINYTEXT" or "MEDIUMTEXT" or "LONGTEXT" or "NTEXT" or "STRING" or "CITEXT" or "NATIONAL" =>
                SqlKind.Text,
            "DATE" or "DATETIME" or "TIMESTAMP" or "TIMESTAMPTZ" or "TIME" or "TIMETZ" or "DATETIME2" or "SMALLDATETIME" or "DATETIMEOFFSET" => SqlKind.Date,
            "BOOL" or "BOOLEAN" => SqlKind.Truth,
            "BLOB" or "BYTEA" or "BINARY" or "VARBINARY" or "RAW" => SqlKind.Bytes,
            _ => SqlKind.Unknown,
        };
    }
}
