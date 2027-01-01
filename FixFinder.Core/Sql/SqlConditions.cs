namespace FixFinder.Core.Sql;

/// <summary>What a condition says of the rows that pass it: which columns hold something in every one of them.</summary>
/// <remarks>A comparison with NULL is not known, and a row passes only where its condition is true: total &gt; 3 leaves out the rows with no total.</remarks>
internal static class SqlConditions
{
    /// <summary>Functions that give NULL where what they are given is NULL.</summary>
    private static readonly HashSet<string> PassNullOn = new(StringComparer.Ordinal)
    {
        "lower", "upper", "trim", "ltrim", "rtrim", "substr", "substring", "length", "char_length", "abs", "round", "date", "datetime", "strftime", "year", "month", "day", "floor", "ceil", "ceiling",
    };

    /// <summary>The columns each of which makes an expression NULL by being NULL: total and paid in total - ABS(paid).</summary>
    public static IEnumerable<SqlColumn> MakingNull(SqlExpr expression) => expression switch
    {
        SqlColumn column => [column],
        SqlUnary { Sign: "-" or "+" } signed => MakingNull(signed.Operand),
        SqlBinary { Sign: "+" or "-" or "*" or "/" or "%" } sum => MakingNull(sum.Left).Concat(MakingNull(sum.Right)),
        SqlCast cast => MakingNull(cast.Value),
        SqlCollate collated => MakingNull(collated.Value),
        SqlCall { Over: null, Arguments.Count: > 0 } call when PassNullOn.Contains(call.Name) => call.Arguments.SelectMany(MakingNull),
        _ => [],
    };

    /// <summary>The columns that are not NULL in any row a condition is true for.</summary>
    public static IEnumerable<SqlColumn> HeldWhere(SqlExpr condition) => condition switch
    {
        SqlBinary { Sign: "AND" } both => HeldWhere(both.Left).Concat(HeldWhere(both.Right)),
        SqlBinary { Sign: "OR" } either => InBoth(HeldWhere(either.Left), HeldWhere(either.Right)),
        SqlBinary { IsComparison: true } test => MakingNull(test.Left).Concat(MakingNull(test.Right)),
        SqlUnary { Sign: "NOT" } denied => HeldWhereNot(denied.Operand),
        SqlBetween between => MakingNull(between.Value),
        SqlLike like => MakingNull(like.Value),
        SqlQuantified { Word: not "ALL" } any => MakingNull(any.Left),

        // NULL NOT IN a query is true in one case, where the query gives no row at all, and that is not what the query is there for.
        SqlIn among => MakingNull(among.Value),
        SqlIsNull missing => missing.Negated ? MakingNull(missing.Value) : [],
        SqlIs same => same switch
        {
            { Negated: false, Right: SqlConstant { Kind: not SqlConstantKind.Null } } => MakingNull(same.Left),
            { Negated: false, Left: SqlConstant { Kind: not SqlConstantKind.Null } } => MakingNull(same.Right),
            _ => [],
        },
        _ => MakingNull(condition),
    };

    /// <summary>The columns that are not NULL in any row a condition is false for.</summary>
    private static IEnumerable<SqlColumn> HeldWhereNot(SqlExpr condition) => condition switch
    {
        SqlBinary { Sign: "AND" } both => InBoth(HeldWhereNot(both.Left), HeldWhereNot(both.Right)),
        SqlBinary { Sign: "OR" } either => HeldWhereNot(either.Left).Concat(HeldWhereNot(either.Right)),
        SqlUnary { Sign: "NOT" } denied => HeldWhere(denied.Operand),
        SqlIsNull missing => missing.Negated ? [] : MakingNull(missing.Value),
        SqlIs or SqlQuantified => [],
        _ => HeldWhere(condition),
    };

    private static IEnumerable<SqlColumn> InBoth(IEnumerable<SqlColumn> one, IEnumerable<SqlColumn> other)
    {
        var others = other.ToList();
        return one.Where(column => others.Any(each => each.Name.Equals(column.Name, StringComparison.OrdinalIgnoreCase) && string.Equals(each.Table, column.Table, StringComparison.OrdinalIgnoreCase)));
    }
}
