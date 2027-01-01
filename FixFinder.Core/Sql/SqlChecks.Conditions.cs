using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Checking;

namespace FixFinder.Core.Sql;

/// <summary>Conditions that can never hold, always hold, or ask something other than they seem to.</summary>
internal static partial class SqlChecks
{
    /// <summary>The conditions of a place put together by one word, each run of them once: a, b and c of a AND b AND c.</summary>
    private static IEnumerable<(SqlBinary Whole, IReadOnlyList<SqlExpr> Parts)> Runs(SqlCheckedPlace at, string word)
    {
        var all = at.Place.Everything.OfType<SqlBinary>().Where(each => each.Sign == word).ToList();
        var inner = all.SelectMany(each => new[] { each.Left, each.Right }).ToHashSet();
        return all.Where(each => !inner.Contains(each)).Select(each => (each, (IReadOnlyList<SqlExpr>)[.. word == "AND" ? SqlQueries.Ands(each) : SqlQueries.Ors(each)]));
    }

    /// <summary>What an expression is known by: the column, with the table it is of where that is known, or its words.</summary>
    private static string NameOf(SqlCheckedPlace at, SqlExpr expression) =>
        expression is SqlColumn column && at.Place.Scope.TableOf(column) is { } of
            ? $"{of.Levels}.{of.Table.Name}.{column.Name}".ToLowerInvariant()
            : Regex.Replace(at.Script.Written(expression.Span), @"\s+", " ").ToLowerInvariant();

    /// <summary>Whether an expression is the same however often it is worked out for one row.</summary>
    private static bool IsSteady(SqlExpr expression) =>
        !SqlWalk.Within(expression, intoQueries: true).Any(part => part is SqlCall { Name: "random" or "rand" or "newid" or "uuid" or "gen_random_uuid" or "randomblob" or "nextval" } or SqlScalar or SqlParameter);

    private static IEnumerable<IReadOnlyList<SqlTest>> TestsOfOneThing(SqlCheckedPlace at, IReadOnlyList<SqlExpr> parts) =>
        parts.Select(SqlTest.Of).Where(test => test is not null && IsSteady(test.About)).Select(test => test!).GroupBy(test => NameOf(at, test.About)).Where(group => group.Count() > 1).Select(group => (IReadOnlyList<SqlTest>)[.. group]);

    private static bool IsWhole(SqlCheckedPlace at, SqlTest test) => at.Place.FactsOf(test.About).Kind == SqlKind.Whole;

    /// <summary>city = 'Paris' || city = 'London': || joins texts, and before the comparisons beside it are made.</summary>
    private static IEnumerable<SqlClaim> SignForOr(SqlCheckedPlace at)
    {
        if (!at.MayBeSqlite) yield break;
        foreach (var outer in at.Place.Everything.OfType<SqlBinary>())
        {
            if (outer is not { IsComparison: true, Left: SqlBinary { IsComparison: true, IsInBrackets: false, Right: SqlBinary { Sign: "||", IsInBrackets: false } joined } first }) continue;
            yield return new SqlClaim("logic-sql-or-sign", outer.Span,
                $"|| joins two texts, and is worked out before = is: {at.Said(outer)} compares {at.Said(first.Left)} with {at.Said(joined)}, and the 1 or 0 of that with {at.Said(outer.Right)}",
                new SqlChange("Write OR", "OR is true where either of its two conditions is.", new SqlEdit(at.SignOf(joined), "OR")))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    private static IEnumerable<SqlClaim> NothingPasses(SqlCheckedPlace at)
    {
        foreach (var (whole, parts) in Runs(at, "AND"))
        {
            foreach (var tests in TestsOfOneThing(at, parts))
            {
                var pair = tests.SelectMany((first, index) => tests.Skip(index + 1).Select(second => (First: first, Second: second)))
                    .FirstOrDefault(each => SqlTest.Trials([each.First, each.Second], IsWhole(at, each.First)) is { } trials &&
                        trials.Any(each.First.Holds) && trials.Any(each.Second.Holds) && !trials.Any(value => each.First.Holds(value) && each.Second.Holds(value)));
                if (pair.First is null) continue;

                var about = at.Said(pair.First.About);
                var isPicked = pair.First.Written is SqlBinary { Sign: "=" or "==" } && pair.Second.Written is SqlBinary { Sign: "=" or "==" };
                var without = isPicked ? at.Without(whole, pair.Second.Written) : null;
                var change = isPicked && without is not null
                    ? new SqlChange("Ask for either of them", "IN is true for a row that has any one of the values.",
                        new SqlEdit(pair.First.Written.Span, $"{at.Written(pair.First.About)} IN ({at.Script.Written(ConstantOf(pair.First.Written).Whole)}, {at.Script.Written(ConstantOf(pair.Second.Written).Whole)})"), without)
                    : AsEither(at, whole, parts, pair.First, pair.Second);
                yield return new SqlClaim("logic-sql-nothing-passes", new SqlSpan(pair.First.Written.Whole.Start, pair.Second.Written.Whole.End),
                    $"No value passes both {at.Said(pair.First.Written)} and {at.Said(pair.Second.Written)}: both are asked of {about} in one row, which holds one value, so no row is ever found" +
                    (isPicked ? ". Rows that have one or the other are asked for with OR or IN" : ""), change)
                {
                    Severity = Severity.Error,
                    Confidence = Confidence.Certain,
                };
            }
        }
    }

    private static SqlExpr ConstantOf(SqlExpr comparison) => comparison is SqlBinary test ? SqlTest.ValueOf(test.Right) is not null ? test.Right : test.Left : comparison;

    /// <summary>OR in place of the AND between two conditions that stand side by side, in brackets where more is asked beside them.</summary>
    private static SqlChange? AsEither(SqlCheckedPlace at, SqlBinary whole, IReadOnlyList<SqlExpr> parts, SqlTest first, SqlTest second)
    {
        if (SqlWalk.Within(whole, intoQueries: false).OfType<SqlBinary>().FirstOrDefault(both => both.Sign == "AND" && both.Left == first.Written && both.Right == second.Written) is not { } beside) return null;
        IReadOnlyList<SqlEdit> edits = parts.Count == 2 ? [new SqlEdit(at.SignOf(beside), "OR")] : [SqlEdit.Before(first.Written.Whole, "("), new SqlEdit(at.SignOf(beside), "OR"), SqlEdit.After(second.Written.Whole, ")")];
        return new SqlChange("Ask for either of them", "A row then passes where one of the two is true.", edits);
    }

    private static IEnumerable<SqlClaim> EverythingPasses(SqlCheckedPlace at)
    {
        foreach (var (whole, parts) in Runs(at, "OR"))
        {
            foreach (var tests in TestsOfOneThing(at, parts))
            {
                var pair = tests.SelectMany((first, index) => tests.Skip(index + 1).Select(second => (First: first, Second: second)))
                    .FirstOrDefault(each => SqlTest.Trials([each.First, each.Second], IsWhole(at, each.First)) is { } trials && trials.All(value => each.First.Holds(value) || each.Second.Holds(value)));
                if (pair.First is null) continue;

                var beside = SqlWalk.Within(whole, intoQueries: false).OfType<SqlBinary>().FirstOrDefault(either => either.Sign == "OR" && either.Left == pair.First.Written && either.Right == pair.Second.Written);
                var value = SqlTest.Shown(pair.First.Values[0]);
                yield return new SqlClaim("logic-sql-everything-passes", new SqlSpan(pair.First.Written.Whole.Start, pair.Second.Written.Whole.End),
                    $"Every value passes {at.Said(pair.First.Written)} or {at.Said(pair.Second.Written)} - {value} passes the {(pair.First.Holds(pair.First.Values[0]) ? "first" : "second")} - so the two together leave out only rows where {at.Said(pair.First.About)} is NULL",
                    beside is not null && parts.Count == 2 ? new SqlChange("Ask for both", "A row then has to pass the two of them.", new SqlEdit(at.SignOf(beside), "AND")) : null)
                {
                    Severity = Severity.Error,
                    Confidence = Confidence.Certain,
                };
            }
        }
    }

    private static IEnumerable<SqlClaim> BetweenBackwards(SqlCheckedPlace at)
    {
        foreach (var between in at.Place.Everything.OfType<SqlBetween>())
        {
            if (SqlTest.Of(between) is not { Values: [var low, var high] } test || low.Equals(high) || SqlTest.Trials([test], isWhole: false) is not { } trials || trials.Any(value => test.Holds(value) != between.Negated)) continue;
            yield return new SqlClaim("logic-sql-between-backwards", between.Span,
                $"BETWEEN wants the lower end first: {at.Said(between)} asks for values from {SqlTest.Shown(low)} up to {SqlTest.Shown(high)}, and {SqlTest.Shown(high)} is the lower of the two, so {(between.Negated ? "every value passes" : "none does")}",
                new SqlChange("Put the lower end first", "BETWEEN takes both of its ends in.", new SqlEdit(between.Low.Whole, at.Written(between.High)), new SqlEdit(between.High.Whole, at.Written(between.Low))))
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    private static IEnumerable<SqlClaim> ConditionOfAValue(SqlCheckedPlace at)
    {
        foreach (var joined in at.Place.Everything.OfType<SqlBinary>().Where(each => each.Sign is "AND" or "OR"))
        {
            // city = ('London' OR 'Leeds')
            if (joined is { Sign: "OR" } && SqlQueries.Ors(joined).ToList() is var all && all.All(each => SqlTest.ValueOf(each) is string))
            {
                if (at.Place.Everything.OfType<SqlBinary>().FirstOrDefault(test => test.Sign is "=" or "==" && test.Right == joined) is not { } around) continue;
                yield return new SqlClaim("logic-sql-value-alone", joined.Span,
                    $"{at.Said(joined)} is one true or false, not a choice of texts, and {at.Said(around.Left)} is compared with that",
                    new SqlChange("Give the texts as a list", "IN is true for a row that has any one of them.", new SqlEdit(new SqlSpan(at.SignOf(around).Start, around.Right.Whole.End), $"IN ({string.Join(", ", all.Select(at.Written))})")))
                {
                    Severity = Severity.Error,
                    Confidence = Confidence.Certain,
                };
                continue;
            }

            if (SqlTest.ValueOf(joined.Right) is not { } alone || joined.Right is SqlConstant { Written: "0" or "1" } || LastComparison(joined.Left) is not { } before) continue;

            var counts = CountsAsTrue(alone);
            var result = (joined.Sign, counts) switch
            {
                ("OR", true) => "so every row passes",
                ("OR", false) => "so it adds no rows",
                ("AND", false) => "so no row passes",
                _ => "so it leaves nothing out",
            };
            var databases = at.Dialect is SqlDialect.MySql or SqlDialect.Sqlite ? SqlScript.NameOf(at.Dialect) : "SQLite";
            var about = SqlTest.ValueOf(before.Right) is not null ? before.Left : before.Right;
            var isSame = before.Sign is "=" or "==" or "<>" or "!=";
            yield return new SqlClaim("logic-sql-value-alone", joined.Right.Span,
                $"{at.Said(joined.Right)} stands on its own after {joined.Sign} and is not compared with {at.Said(about)}. " +
                (at.Dialect is SqlDialect.Any or SqlDialect.Sqlite or SqlDialect.MySql
                    ? $"{databases} takes {(alone is string ? counts ? "a text that starts with a number other than 0 for true" : "a text that does not start with a number for false" : "a number other than 0 for true")}, {result}"
                    : $"{SqlScript.NameOf(at.Dialect)} stops there, as it is neither true nor false"),
                isSame ? new SqlChange($"Compare it with `{at.Written(about)}` too", "Each side of AND and OR is a condition of its own.", SqlEdit.Before(joined.Right.Whole, $"{at.Written(about)} {before.Sign} ")) : null)
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    /// <summary>The comparison with a written value that stands last in some conditions, the one a value after them was most likely meant for.</summary>
    private static SqlBinary? LastComparison(SqlExpr expression) => expression switch
    {
        SqlBinary { Sign: "AND" or "OR" } joined => LastComparison(joined.Right) ?? LastComparison(joined.Left),
        SqlBinary { IsComparison: true } test when SqlTest.ValueOf(test.Left) is not null || SqlTest.ValueOf(test.Right) is not null => test,
        _ => null,
    };

    /// <summary>Whether SQLite and MySQL take a value on its own for true: a number that is not 0, or a text that starts with one.</summary>
    private static bool CountsAsTrue(object value) => value is double number
        ? number != 0
        : Regex.Match($"{value}", @"^\s*[-+]?(\d+(\.\d*)?|\.\d+)") is { Success: true } start && double.Parse(start.Value, CultureInfo.InvariantCulture) != 0;

    private static IEnumerable<SqlClaim> AndBeforeOr(SqlCheckedPlace at)
    {
        foreach (var (whole, parts) in Runs(at, "OR"))
        {
            // city = 'London' OR city = 'Leeds' AND credit > 50, with no brackets to say which two belong together.
            if (parts.Count(part => part is SqlBinary { Sign: "AND", IsInBrackets: false }) != 1 || parts.Any(part => part.IsInBrackets)) continue;
            var both = (SqlBinary)parts.First(part => part is SqlBinary { Sign: "AND" });
            var inner = SqlQueries.Ands(both).ToList();
            var isLast = parts[^1] == both;
            if (!isLast && parts[0] != both) continue;

            var others = (isLast ? parts.Take(parts.Count - 1) : parts.Skip(1)).ToList();
            var nearest = isLast ? inner[0] : inner[^1];
            var apart = isLast ? inner.Skip(1) : inner.Take(inner.Count - 1);
            var equal = others.Append(nearest).Select(part => part is SqlBinary { Sign: "=" or "==" } ? SqlTest.Of(part) : null).ToList();
            if (equal.Any(test => test is null) || equal.Select(test => NameOf(at, test!.About)).Distinct().Count() != 1) continue;
            if (apart.Any(part => SqlTest.Of(part) is { } test && NameOf(at, test.About) == NameOf(at, equal[0]!.About)) || SqlTest.Trials([.. equal.Select(test => test!)], false) is null) continue;

            var (from, to) = isLast ? (others[0], nearest) : (nearest, others[^1]);
            var change = new SqlChange("Put brackets round the OR", "What is in brackets is settled first, and the other condition is then asked of every row it leaves.", SqlEdit.Before(from.Whole, "("), SqlEdit.After(to.Whole, ")"));
            long? now = null, then = null;
            if (whole == at.Select.Where && at.Rows.QuestionOf(at.Place, "COUNT(*)") is { } asIs)
            {
                now = at.Rows.Number(asIs);
                then = at.Rows.Number(at.Rows.QuestionOf(at.Place, "COUNT(*)", SqlChange.Made(at.Script.Written(whole.Whole), whole.Whole.Start, change.Edits))!);
            }

            yield return new SqlClaim("logic-sql-and-before-or", whole.Span,
                $"AND is settled before OR, so {at.Said(apart.First())} is asked only beside {at.Said(nearest)}, and {at.Said(others[isLast ? ^1 : 0])} passes whatever the rest of the row holds" +
                (now is not null && now != then ? $": {SqlCheckedPlace.RowsOf(now.Value)} here, and {then} with the two in brackets" : ""), change)
            {
                Confidence = Confidence.Possible,
            };
        }
    }

    private static IEnumerable<SqlClaim> ComparedWithItself(SqlCheckedPlace at)
    {
        foreach (var test in at.Place.Everything.OfType<SqlBinary>().Where(each => each is { IsComparison: true, Left: SqlColumn, Right: SqlColumn }))
        {
            var (left, right) = ((SqlColumn)test.Left, (SqlColumn)test.Right);
            if (!left.Name.Equals(right.Name, StringComparison.OrdinalIgnoreCase) || at.Place.Scope.TableOf(left) is not { } one || at.Place.Scope.TableOf(right) is not { } other || one.Table != other.Table) continue;

            // Inside another query, the other side was most likely meant to be that query's: its own column of the name, or the key the column refers to.
            SqlChange? change = null;
            if (one.Levels == 0 && at.Place.Around is { } around && test.Sign is "=" or "==")
            {
                var outside = around.Scope.Tables.Select(table => (Table: table, Column: LinksBetween(one.Table, table).Where(link => link.Child == one.Table && link.Column.Equals(left.Name, StringComparison.OrdinalIgnoreCase)).Select(link => link.Key).FirstOrDefault() ??
                    table.Relation.Column(left.Name)?.Name)).Where(each => each is { Column: not null, Table.Name: not null }).ToList();
                if (outside is [var (of, name)] && one.Table.Name is { } mine && of.Name != mine)
                    change = new SqlChange($"Compare it with `{of.Name}.{name}`", $"A name with its table before it says which query's it is.", new SqlEdit(left.Span, $"{mine}.{left.Name}"), new SqlEdit(right.Span, $"{of.Name}.{name}"));
            }

            var isInside = at.Place.Around is not null && right.Table is null;
            yield return new SqlClaim("logic-sql-compared-with-itself", test.Span,
                $"{at.Said(test)} compares `{NameOf(one.Table)}.{left.Name}` with itself, so it {(test.Sign is "=" or "==" or "<=" or ">=" ? "holds for every row that has a value there" : "never holds")}" +
                (isInside ? ". Inside a query in brackets, a name is that query's own column where it has one" : ""), change)
            {
                Severity = Severity.Error,
                Confidence = Confidence.Certain,
            };
        }
    }

    private static IEnumerable<SqlClaim> PatternSigns(SqlCheckedPlace at)
    {
        foreach (var like in at.Place.Everything.OfType<SqlLike>())
        {
            if (like.Pattern is not SqlConstant { Kind: SqlConstantKind.Text, Value: string pattern } written || like.Escape is not null) continue;
            var (isLike, isGlob) = (like.Word is "LIKE" or "ILIKE", like.Word == "GLOB");
            var (wrong, right) = isLike && pattern.Contains('*') && !pattern.Contains('%') && !pattern.Contains('_') ? ('*', '%') : isGlob && pattern.Contains('%') && pattern.IndexOfAny(['*', '?', '[']) < 0 ? ('%', '*') : default;
            if (wrong == default) continue;
            yield return new SqlClaim("logic-sql-pattern-sign", like.Pattern.Span,
                $"In {like.Word}, {wrong} is an ordinary character: {at.Said(like)} finds only a text that is exactly {at.Said(like.Pattern)}. The sign that stands for any letters is {right}",
                new SqlChange($"Write {right} for any letters", isLike ? "% stands for any number of letters, and _ for one." : "* stands for any number of letters, and ? for one.", new SqlEdit(like.Pattern.Span, written.Written.Replace(wrong, right))))
            {
                Severity = Severity.Error,
            };
        }

        foreach (var test in at.Place.Everything.OfType<SqlBinary>().Where(each => each.Sign is "=" or "==" or "<>" or "!="))
        {
            if ((test.Right as SqlConstant ?? test.Left as SqlConstant) is not { Kind: SqlConstantKind.Text, Value: string pattern } written || !Regex.IsMatch(pattern, @"^%.*\p{L}|\p{L}.*%$") || Regex.IsMatch(pattern, @"\d\s*%$")) continue;
            var value = test.Right == written ? test.Left : test.Right;

            // A text that really holds the sign is one to ask for with =.
            if (value is SqlColumn && at.Rows.QuestionOf(at.Place, "COUNT(*)", $"{at.Written(value)} = {written.Written}") is { } asked && at.Rows.Number(asked) > 0) continue;
            var differs = test.Sign is "<>" or "!=";
            yield return new SqlClaim("logic-sql-pattern-with-equals", test.Span,
                $"`{test.Sign}` compares with the text as it stands, the % in it too: {at.Said(test)} {(differs ? "leaves out" : "finds")} only a text that is exactly {at.Said(written)}",
                test.Right == written ? new SqlChange($"Ask with {(differs ? "NOT LIKE" : "LIKE")}", "In LIKE's pattern, % stands for any letters.", new SqlEdit(at.SignOf(test), differs ? "NOT LIKE" : "LIKE")) : null)
            {
                Severity = Severity.Error,
            };
        }
    }

    private static IEnumerable<SqlClaim> BranchNeverReached(SqlCheckedPlace at)
    {
        foreach (var choice in at.Place.Everything.OfType<SqlCase>().Where(each => each.Branches.Count > 1))
        {
            // CASE city WHEN 'x' asks city = 'x'.
            var tests = choice.Branches.Select(branch => choice.Value is { } value
                ? SqlTest.ValueOf(branch.Condition) is null || !IsSteady(value) ? null : SqlTest.Of(new SqlBinary(branch.Condition.Span, "=", value, branch.Condition))
                : SqlTest.Of(branch.Condition) is { } test && IsSteady(test.About) ? test : null).ToList();
            for (var later = 1; later < tests.Count; later++)
            {
                if (tests[later] is not { } never) continue;
                var name = NameOf(at, never.About);
                var earlier = Enumerable.Range(0, later).Where(index => tests[index] is { } test && NameOf(at, test.About) == name).ToList();
                if (earlier.Count == 0 || SqlTest.Trials([never, .. earlier.Select(index => tests[index]!)], IsWhole(at, never)) is not { } trials || !trials.Any(never.Holds) || !trials.Where(never.Holds).All(value => earlier.Any(index => tests[index]!.Holds(value)))) continue;

                var taker = earlier.FirstOrDefault(index => trials.Where(never.Holds).All(tests[index]!.Holds), -1);
                var example = SqlTest.Shown(trials.First(never.Holds));
                yield return new SqlClaim("logic-sql-case-never-reached", choice.Branches[later].Condition.Span,
                    $"`WHEN {at.Written(choice.Branches[later].Condition)}` is never reached: CASE takes the first WHEN that is true, and " +
                    (taker >= 0 ? $"every value that passes this one passes {at.Said(choice.Branches[taker].Condition)} above it, as {example} does" : $"each value that passes this one passes one above it, as {example} does"),
                    InOrder(at, choice, tests))
                {
                    Severity = Severity.Error,
                    Confidence = Confidence.Certain,
                };
                break;
            }
        }
    }

    /// <summary>The branches from the narrowest to the widest, where each is one limit of the same number on the same side.</summary>
    private static SqlChange? InOrder(SqlCheckedPlace at, SqlCase choice, IReadOnlyList<SqlTest?> tests)
    {
        if (choice.Value is not null || tests.Any(test => test is not { Written: SqlBinary, Values: [double] }) || tests.Select(test => NameOf(at, test!.About)).Distinct().Count() > 1) return null;
        var isUpwards = tests.All(test => test!.Holds((double)test.Values[0] + 1) && !test.Holds((double)test.Values[0] - 1));
        var isDownwards = tests.All(test => !test!.Holds((double)test.Values[0] + 1) && test.Holds((double)test.Values[0] - 1));
        if (!isUpwards && !isDownwards || tests.Select(test => test!.Values[0]).Distinct().Count() < tests.Count) return null;

        SqlSpan SpanOf(SqlWhen branch) => branch.Condition.Whole.To(branch.Result.Whole);
        var order = Enumerable.Range(0, tests.Count).OrderBy(index => (isUpwards ? -1 : 1) * (double)tests[index]!.Values[0]).ToList();
        return new SqlChange($"Ask about the {(isUpwards ? "highest" : "lowest")} limit first", "Each value then meets the narrowest WHEN it passes before the wider ones.",
            [.. order.Select((from, to) => (from, to)).Where(each => each.from != each.to).Select(each => new SqlEdit(SpanOf(choice.Branches[each.to]), at.Script.Written(SpanOf(choice.Branches[each.from]))))]);
    }

    /// <summary>A day with a time after it is later than the day alone, which stands for its midnight.</summary>
    private static IEnumerable<SqlClaim> LastDayLeftOut(SqlCheckedPlace at)
    {
        foreach (var condition in at.Place.Everything)
        {
            var (value, high) = condition switch
            {
                SqlBetween { Negated: false, EitherWayRound: false } between => (between.Value, between.High),
                SqlBinary { Sign: "<=" } test => (test.Left, test.Right),
                _ => (null, null),
            };
            if (value is not SqlColumn column || high is not SqlConstant { Kind: SqlConstantKind.Text, Value: string day } || !DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)) continue;
            if (at.Place.Scope.One(column)?.Column.Made?.Type?.Name.Split(' ')[0] is not ("DATETIME" or "DATETIME2" or "TIMESTAMP" or "TIMESTAMPTZ" or "SMALLDATETIME")) continue;

            // Where the rows are known and none has a time, nothing is left out.
            var asked = at.Rows.QuestionOf(at.Place, "COUNT(*)", $"{at.Written(column)} LIKE '{day}_%'");
            var lost = asked is null ? null : at.Rows.Number(asked);
            if (lost == 0 && at.Rows.QuestionOf(at.Place, "COUNT(*)", $"length({at.Written(column)}) > 10") is { } timed && at.Rows.Number(timed) == 0) continue;

            var next = last.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var edit = condition is SqlBetween of
                ? new SqlEdit(condition.Span, $"{at.Written(column)} >= {at.Written(of.Low)} AND {at.Written(column)} < '{next}'")
                : new SqlEdit(new SqlSpan(at.SignOf((SqlBinary)condition).Start, high.Whole.End), $"< '{next}'");
            yield return new SqlClaim("logic-sql-last-day-left-out", condition.Span,
                $"{at.Said(column)} holds a time as well as a day, and '{day}' stands for the start of that day, so {at.Said(condition)} leaves out everything later on {day}" +
                (lost > 0 ? $": {SqlCheckedPlace.RowsOf(lost.Value)} here" : ""), new SqlChange("Ask for what is before the next day", $"Every time on {day} is before '{next}'.", edit))
            {
                Severity = lost == 0 ? Severity.Suggestion : Severity.Warning,
            };
        }
    }
}
