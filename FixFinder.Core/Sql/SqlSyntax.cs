namespace FixFinder.Core.Sql;

/// <summary>Where something stands in a script: from the character it starts at to the one after its last.</summary>
internal readonly record struct SqlSpan(int Start, int End)
{
    public SqlSpan To(SqlSpan last) => new(Start, last.End);

    public bool Holds(SqlSpan inner) => Start <= inner.Start && inner.End <= End;
}

internal abstract record SqlNode(SqlSpan Span);

// ---- Values ----

internal abstract record SqlExpr(SqlSpan Span) : SqlNode(Span)
{
    private readonly SqlSpan? _whole;

    /// <summary>Where it stands with the brackets written round it, or its own place where there are none.</summary>
    public SqlSpan Whole
    {
        get => _whole ?? Span;
        init => _whole = value;
    }

    public bool IsInBrackets => _whole is not null;
}

internal enum SqlConstantKind
{
    Null,
    Number,
    Text,
    True,
    False,

    /// <summary>A value of a type of its own: DATE '2026-01-05', x'ff', CURRENT_DATE.</summary>
    Other,
}

/// <param name="Value">A number as a double, a text as it reads once its quotes are off, or null.</param>
/// <param name="Written">As the script writes it.</param>
internal sealed record SqlConstant(SqlSpan Span, SqlConstantKind Kind, object? Value, string Written) : SqlExpr(Span)
{
    /// <summary>Whether it is a number written with no point and no exponent, which SQLite, PostgreSQL and SQL Server divide as whole.</summary>
    public bool IsWhole => Kind == SqlConstantKind.Number && Written.All(char.IsAsciiDigit);
}

/// <param name="Table">The table or alias written before the point, or null.</param>
/// <param name="InDoubleQuotes">Whether it stands in double quotes, which SQLite reads as text where no column has the name.</param>
internal sealed record SqlColumn(SqlSpan Span, string? Table, string Name, bool InDoubleQuotes) : SqlExpr(Span);

/// <summary>* or orders.*</summary>
internal sealed record SqlStar(SqlSpan Span, string? Table) : SqlExpr(Span);

/// <summary>A value the program that runs the script gives it: ?, :name, @name, $1.</summary>
internal sealed record SqlParameter(SqlSpan Span, string Name) : SqlExpr(Span);

/// <param name="Sign">-, +, ~ or NOT.</param>
internal sealed record SqlUnary(SqlSpan Span, string Sign, SqlExpr Operand) : SqlExpr(Span);

/// <param name="Sign">The sign between them, or the word in capitals: =, &lt;&gt;, +, ||, AND, OR.</param>
internal sealed record SqlBinary(SqlSpan Span, string Sign, SqlExpr Left, SqlExpr Right) : SqlExpr(Span)
{
    public bool IsComparison => Sign is "=" or "==" or "<>" or "!=" or "<" or ">" or "<=" or ">=";
}

internal sealed record SqlBetween(SqlSpan Span, SqlExpr Value, SqlExpr Low, SqlExpr High, bool Negated) : SqlExpr(Span)
{
    /// <summary>Whether its two ends may be written either way round: PostgreSQL's BETWEEN SYMMETRIC.</summary>
    public bool EitherWayRound { get; init; }
}

/// <param name="Items">What is written between the brackets, or null where a query or a table stands there.</param>
internal sealed record SqlIn(SqlSpan Span, SqlExpr Value, IReadOnlyList<SqlExpr>? Items, SqlQuery? Query, bool Negated) : SqlExpr(Span);

/// <param name="Word">LIKE, ILIKE, GLOB, REGEXP, MATCH or SIMILAR TO.</param>
internal sealed record SqlLike(SqlSpan Span, SqlExpr Value, string Word, SqlExpr Pattern, SqlExpr? Escape, bool Negated) : SqlExpr(Span);

/// <summary>IS NULL and IS NOT NULL, and what is written for them: ISNULL, NOTNULL.</summary>
internal sealed record SqlIsNull(SqlSpan Span, SqlExpr Value, bool Negated) : SqlExpr(Span);

/// <summary>a IS b, a IS NOT DISTINCT FROM b, a &lt;=&gt; b: the comparison that two missing values pass.</summary>
/// <param name="Negated">Whether it holds where they differ: IS NOT, IS DISTINCT FROM.</param>
internal sealed record SqlIs(SqlSpan Span, SqlExpr Left, SqlExpr Right, bool Negated) : SqlExpr(Span);

internal sealed record SqlWhen(SqlExpr Condition, SqlExpr Result);

/// <param name="Value">What each WHEN is compared with, or null where each asks a question of its own.</param>
internal sealed record SqlCase(SqlSpan Span, SqlExpr? Value, IReadOnlyList<SqlWhen> Branches, SqlExpr? Else) : SqlExpr(Span);

internal sealed record SqlCast(SqlSpan Span, SqlExpr Value, SqlType Type) : SqlExpr(Span);

internal sealed record SqlCollate(SqlSpan Span, SqlExpr Value, string Name) : SqlExpr(Span);

/// <param name="Name">In small letters, without the schema written before it.</param>
/// <param name="IsOfEveryRow">Whether it is asked of *, as COUNT(*) is.</param>
/// <param name="Over">The rows a window function looks at, or null for a function that is not one.</param>
internal sealed record SqlCall(SqlSpan Span, string Name, IReadOnlyList<SqlExpr> Arguments, bool Distinct, bool IsOfEveryRow) : SqlExpr(Span)
{
    public SqlSpan NameSpan { get; init; }

    public IReadOnlyList<SqlOrder> OrderBy { get; init; } = [];

    public SqlExpr? Filter { get; init; }

    public SqlWindow? Over { get; init; }
}

internal sealed record SqlWindow(SqlSpan Span, string? Name, IReadOnlyList<SqlExpr> PartitionBy, IReadOnlyList<SqlOrder> OrderBy, bool HasFrame);

internal sealed record SqlExists(SqlSpan Span, SqlQuery Query) : SqlExpr(Span);

/// <summary>A query in brackets that stands for one value.</summary>
internal sealed record SqlScalar(SqlSpan Span, SqlQuery Query) : SqlExpr(Span);

/// <summary>total > ALL (SELECT ...), id = ANY (...).</summary>
internal sealed record SqlQuantified(SqlSpan Span, SqlExpr Left, string Sign, string Word, SqlQuery? Query, SqlExpr? Of) : SqlExpr(Span);

/// <summary>Several values in brackets: (1, 2), ROW(1, 2).</summary>
internal sealed record SqlRow(SqlSpan Span, IReadOnlyList<SqlExpr> Items) : SqlExpr(Span);

/// <summary>A form only some databases have, kept with the values in it: EXTRACT(YEAR FROM placed), marks[1], x AT TIME ZONE 'UTC'.</summary>
internal sealed record SqlForm(SqlSpan Span, string Word, IReadOnlyList<SqlExpr> Parts) : SqlExpr(Span);

/// <param name="Name">In capitals, its words apart by one space: INTEGER, VARCHAR, DOUBLE PRECISION.</param>
/// <param name="Sizes">The numbers in its brackets: 10 and 2 of DECIMAL(10, 2).</param>
internal sealed record SqlType(SqlSpan Span, string Name, IReadOnlyList<int> Sizes);

// ---- Queries ----

internal sealed record SqlOrder(SqlExpr Value, bool Descending);

internal sealed record SqlCommonTable(SqlSpan Span, string Name, IReadOnlyList<string> Columns, SqlNode Body);

internal abstract record SqlQueryBody(SqlSpan Span) : SqlNode(Span);

/// <summary>A whole query: what WITH names before it, its rows, and the order and the number of them it gives.</summary>
internal sealed record SqlQuery(SqlSpan Span, IReadOnlyList<SqlCommonTable> With, bool Recursive, SqlQueryBody Body, IReadOnlyList<SqlOrder> OrderBy, SqlExpr? Limit,
    SqlExpr? Offset) : SqlNode(Span);

/// <param name="HasAs">Whether AS is written before its name. Without it, a comma left out makes the next column the name of this one.</param>
internal sealed record SqlResult(SqlSpan Span, SqlExpr Value, string? Name, bool HasAs);

internal sealed record SqlSelect(SqlSpan Span, bool Distinct, IReadOnlyList<SqlResult> Results, SqlSource? From, SqlExpr? Where, IReadOnlyList<SqlExpr> GroupBy,
    SqlExpr? Having) : SqlQueryBody(Span)
{
    /// <summary>The expressions of PostgreSQL's DISTINCT ON (...).</summary>
    public IReadOnlyList<SqlExpr> DistinctOn { get; init; } = [];

    /// <summary>Whether its groups are of several kinds at once: ROLLUP, CUBE, GROUPING SETS.</summary>
    public bool HasGroupingSets { get; init; }

    public SqlSpan GroupBySpan { get; init; }
}

/// <param name="Word">UNION, UNION ALL, INTERSECT or EXCEPT.</param>
internal sealed record SqlCompound(SqlSpan Span, SqlQueryBody Left, string Word, SqlQueryBody Right) : SqlQueryBody(Span);

internal sealed record SqlRows(SqlSpan Span, IReadOnlyList<SqlRow> Rows) : SqlQueryBody(Span);

/// <summary>A query in brackets that is a part of a larger one: (SELECT ... LIMIT 1) UNION ...</summary>
internal sealed record SqlNested(SqlSpan Span, SqlQuery Query) : SqlQueryBody(Span);

// ---- Where the rows come from ----

internal abstract record SqlSource(SqlSpan Span) : SqlNode(Span);

internal sealed record SqlTable(SqlSpan Span, string? Schema, string Name, string? Alias) : SqlSource(Span)
{
    public SqlSpan NameSpan { get; init; }
}

internal sealed record SqlQuerySource(SqlSpan Span, SqlQuery Query, string? Alias, IReadOnlyList<string> Columns) : SqlSource(Span);

/// <summary>A function that gives rows: generate_series(1, 3), json_each(tags).</summary>
internal sealed record SqlFunctionSource(SqlSpan Span, SqlCall Call, string? Alias, IReadOnlyList<string> Columns) : SqlSource(Span);

internal enum SqlJoinKind
{
    Inner,
    Left,
    Right,
    Full,
    Cross,

    /// <summary>Two tables with a comma between them.</summary>
    Comma,
}

internal sealed record SqlJoin(SqlSpan Span, SqlSource Left, SqlSource Right, SqlJoinKind Kind, bool Natural, SqlExpr? On, IReadOnlyList<string> Using) : SqlSource(Span)
{
    public SqlSpan WordSpan { get; init; }
}

// ---- Statements ----

internal abstract record SqlStatement(SqlSpan Span) : SqlNode(Span);

internal sealed record SqlQueryStatement(SqlSpan Span, SqlQuery Query) : SqlStatement(Span);

internal sealed record SqlColumnChange(SqlSpan Span, IReadOnlyList<string> Columns, SqlExpr Value);

/// <param name="Columns">The columns named before VALUES, or none.</param>
/// <param name="Source">The rows put in, or null for DEFAULT VALUES.</param>
internal sealed record SqlInsert(SqlSpan Span, SqlTable Table, IReadOnlyList<string> Columns, SqlQuery? Source) : SqlStatement(Span)
{
    public IReadOnlyList<SqlCommonTable> With { get; init; } = [];

    /// <summary>What it does with a row whose key is there already: ON CONFLICT ... DO UPDATE SET, ON DUPLICATE KEY UPDATE.</summary>
    public IReadOnlyList<SqlColumnChange> OnConflict { get; init; } = [];

    /// <summary>Whether a row that breaks a rule is left out or put in another's place, and the script goes on: OR IGNORE, OR REPLACE, ON CONFLICT.</summary>
    public bool GoesOnPastAClash { get; init; }

    public IReadOnlyList<SqlResult> Returning { get; init; } = [];
}

internal sealed record SqlUpdate(SqlSpan Span, SqlTable Table, IReadOnlyList<SqlColumnChange> Changes, SqlSource? From, SqlExpr? Where) : SqlStatement(Span)
{
    public IReadOnlyList<SqlCommonTable> With { get; init; } = [];

    public IReadOnlyList<SqlResult> Returning { get; init; } = [];
}

internal sealed record SqlDelete(SqlSpan Span, SqlTable Table, SqlSource? Using, SqlExpr? Where) : SqlStatement(Span)
{
    public IReadOnlyList<SqlCommonTable> With { get; init; } = [];

    public IReadOnlyList<SqlResult> Returning { get; init; } = [];
}

/// <param name="Type">As written, or null: SQLite takes a column with none.</param>
internal sealed record SqlColumnMade(SqlSpan Span, string Name, SqlType? Type)
{
    public bool NotNull { get; init; }

    public bool IsPrimaryKey { get; init; }

    public bool IsUnique { get; init; }

    /// <summary>Whether the database gives it a value where the script gives none: AUTOINCREMENT, SERIAL, IDENTITY, GENERATED.</summary>
    public bool IsGivenByTheDatabase { get; init; }

    public SqlExpr? Default { get; init; }

    public SqlExpr? Check { get; init; }

    public SqlReference? References { get; init; }

    public string? Collation { get; init; }
}

internal sealed record SqlReference(SqlSpan Span, string Table, IReadOnlyList<string> Columns);

internal enum SqlRuleKind
{
    PrimaryKey,
    Unique,
    ForeignKey,
    Check,
}

/// <summary>A rule written after a table's columns: PRIMARY KEY (a, b), FOREIGN KEY (a) REFERENCES b (c).</summary>
internal sealed record SqlRule(SqlSpan Span, SqlRuleKind Kind, IReadOnlyList<string> Columns, SqlReference? References, SqlExpr? Check);

internal sealed record SqlCreateTable(SqlSpan Span, string Name, IReadOnlyList<SqlColumnMade> Columns, IReadOnlyList<SqlRule> Rules, SqlQuery? As, bool IfNotExists) : SqlStatement(Span)
{
    public SqlSpan NameSpan { get; init; }

    /// <summary>Whether SQLite keeps its columns to the types they are given.</summary>
    public bool IsStrict { get; init; }
}

internal sealed record SqlCreateView(SqlSpan Span, string Name, IReadOnlyList<string> Columns, SqlQuery Query) : SqlStatement(Span);

internal sealed record SqlCreateIndex(SqlSpan Span, string? Name, string Table, IReadOnlyList<SqlExpr> Columns, bool IsUnique, SqlExpr? Where) : SqlStatement(Span);

/// <param name="Body">The statements it runs, where they are written in the script.</param>
internal sealed record SqlCreateTrigger(SqlSpan Span, string Name, string Table, SqlExpr? When, IReadOnlyList<SqlStatement> Body) : SqlStatement(Span);

/// <param name="Kind">TABLE, VIEW, INDEX or TRIGGER.</param>
internal sealed record SqlDrop(SqlSpan Span, string Kind, IReadOnlyList<string> Names, bool IfExists) : SqlStatement(Span);

internal enum SqlAlteration
{
    AddColumn,
    DropColumn,
    RenameColumn,
    RenameTable,
    AddRule,
    Other,
}

internal sealed record SqlAlterTable(SqlSpan Span, string Table, SqlAlteration Alteration) : SqlStatement(Span)
{
    public SqlColumnMade? Column { get; init; }

    public SqlRule? Rule { get; init; }

    public string? From { get; init; }

    public string? To { get; init; }
}

/// <summary>A statement that is known for what it is and not read into: BEGIN, PRAGMA foreign_keys = ON, GRANT ...</summary>
/// <param name="Words">Its first words in capitals, a space between them.</param>
internal sealed record SqlOtherStatement(SqlSpan Span, string Words) : SqlStatement(Span);

/// <summary>A line meant for the program that sends the script, not for the database: .mode csv, \c shop, GO, DELIMITER //.</summary>
internal sealed record SqlClientLine(SqlSpan Span, string Written) : SqlStatement(Span);

/// <summary>A statement Axiom's reader could not read, with where it got to. Whether it is wrong is for the database to say.</summary>
/// <param name="At">The first token it could not take.</param>
/// <param name="Expected">What could have stood there, in words, or null.</param>
internal sealed record SqlUnread(SqlSpan Span, SqlToken At, string? Expected) : SqlStatement(Span);
