using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Sql;

/// <summary>
/// The changes that may put right a statement SQLite cannot read, each for one kind of slip. Every one is tried in SQLite on the script's own
/// tables, and one that SQLite does not take is never offered.
/// </summary>
internal static partial class SqlRepairs
{
    private static readonly string[] Words =
    [
        "SELECT", "FROM", "WHERE", "GROUP", "ORDER", "BY", "HAVING", "JOIN", "INNER", "LEFT", "RIGHT", "OUTER", "CROSS", "NATURAL", "ON", "USING", "AND", "OR", "NOT", "NULL", "INSERT", "INTO", "VALUES",
        "UPDATE", "SET", "DELETE", "CREATE", "TABLE", "VIEW", "INDEX", "TRIGGER", "DROP", "ALTER", "ADD", "COLUMN", "RENAME", "PRIMARY", "KEY", "FOREIGN", "REFERENCES", "UNIQUE", "CHECK", "DEFAULT", "AUTOINCREMENT",
        "CONSTRAINT", "DISTINCT", "ALL", "AS", "IN", "LIKE", "BETWEEN", "IS", "EXISTS", "UNION", "INTERSECT", "EXCEPT", "LIMIT", "OFFSET", "CASE", "WHEN", "THEN", "ELSE", "END", "ASC", "DESC", "WITH", "RECURSIVE",
        "BEGIN", "COMMIT", "ROLLBACK", "TRANSACTION", "OVER", "PARTITION", "CASCADE", "IF", "CAST", "COLLATE", "RETURNING", "REPLACE",
    ];

    /// <summary>Words that start a statement, so that one met in the middle of another says a ; is missing before it.</summary>
    private static readonly string[] StartAStatement = ["SELECT", "INSERT", "UPDATE", "DELETE", "CREATE", "DROP", "ALTER", "WITH", "BEGIN", "COMMIT", "PRAGMA"];

    private static readonly string[] ClausesInOrder = ["FROM", "WHERE", "GROUP", "HAVING", "ORDER", "LIMIT"];

    private static bool IsAWord(SqlToken token) => token.Kind == SqlTokenKind.Word;

    private static bool IsOneOf(SqlToken token, params string[] words) => IsAWord(token) && words.Contains(token.Text, StringComparer.OrdinalIgnoreCase);

    private static bool IsKeyword(SqlToken token) => IsOneOf(token, Words);

    private static bool IsKnownName(SqlRefused at, string name) => at.Catalog.Relations.Any(table => name.Equals(table.Name, StringComparison.OrdinalIgnoreCase) || table.Column(name) is not null);

    /// <summary>A change only where SQLite takes it.</summary>
    private static SqlChange? Taken(SqlRefused at, SqlChange? change) => change is not null && at.Takes(change.Edits) ? change : null;

    /// <summary>
    /// A change that SQLite takes, or that puts right the first of up to three mistakes in the statement: each of the others with a change of
    /// its own, until SQLite takes it with all of them.
    /// </summary>
    private static SqlChange? TakenWithTheRest(SqlRefused at, SqlChange? change)
    {
        if (change is null || Taken(at, change) is not null) return change;
        if (at.Changes == 2 || at.After(change.Edits) is not { } next) return null;
        if (All.Where(repair => repair.Id != "sql-word-too-many").Select(repair => repair.Change(next)).FirstOrDefault(each => each is not null) is not { } rest) return null;

        var whole = SqlChange.Made(next.Script.Text, 0, rest.Edits);
        return new SqlChange($"{change.Title}{(rest.Title.Contains(", and ", StringComparison.Ordinal) ? ", " : ", and ")}{char.ToLowerInvariant(rest.Title[0])}{rest.Title[1..]}", $"{change.Why} {rest.Why}", new SqlEdit(at.Statement.Span, whole));
    }

    /// <summary>Every change, in the order they are tried: those for one slip only before those that fit many.</summary>
    public static IReadOnlyList<(string Id, Func<SqlRefused, SqlChange?> Change)> All { get; } =
    [
        ("sql-nearest-table", NearestTable),
        ("sql-nearest-column", NearestColumn),
        ("sql-table-goes-by", NameTheTableGoesBy),
        ("sql-from-left-out", FromLeftOut),
        ("sql-text-in-quotes", TextInQuotes),
        ("sql-nearest-function", NearestFunction),
        ("sql-whose-column", SayWhoseColumn),
        ("sql-aggregate-in-having", AggregateInHaving),
        ("sql-having-without-groups", HavingWithoutGroups),
        ("sql-one-column-of-the-query", OneColumnOfTheQuery),
        ("sql-columns-named", ColumnsNamed),
        ("sql-columns-and-values", AsManyColumnsAsValues),
        ("sql-next-free-key", NextFreeKey),
        ("sql-drop-if-exists", DropWhereThereIsOne),
        ("sql-numbered-by-itself", NumberedByItself),
        ("sql-order-after-union", OrderAfterUnion),
        ("sql-apostrophe-in-text", ApostropheInAText),
        ("sql-quote-not-closed", QuoteNotClosed),
        ("sql-comment-of-another-language", CommentOfAnotherLanguage),
        ("sql-sign-of-another-language", SignOfAnotherLanguage),
        ("sql-comma-too-many", CommaTooMany),
        ("sql-statement-not-ended", StatementNotEnded),
        ("sql-ended-too-early", EndedTooEarly),
        ("sql-between-with-a-comma", BetweenWithAComma),
        ("sql-list-in-brackets", ListInBrackets),
        ("sql-distinct-first", DistinctFirst),
        ("sql-clauses-in-order", ClausesInTheirOrder),
        ("sql-misspelt-word", MisspeltWord),
        ("sql-word-for-a-name", WordForAName),
        ("sql-bracket", Bracket),
        ("sql-comma-left-out", MissingComma),
        ("sql-word-left-out", MissingWord),
        ("sql-word-too-many", WordTooMany),
    ];

    // ---- Words ----

    /// <summary>FORM for FROM, WHER for WHERE, SELCT for SELECT. What is said of it may come a word or two later, as SQLite takes the misspelt word for a name.</summary>
    public static SqlChange? MisspeltWord(SqlRefused at)
    {
        if (!at.IsSyntax) return null;
        for (var back = 0; back >= -2; back--)
        {
            var token = at.Token(back);
            if (!IsAWord(token) || IsKeyword(token) || IsKnownName(at, token.Text)) continue;
            foreach (var word in Words.Where(word => CloseTo(token.Text.ToUpperInvariant(), word)).OrderBy(word => CodeText.Distance(token.Text.ToUpperInvariant(), word)))
            {
                var put = token.Text.Any(char.IsUpper) ? word : word.ToLowerInvariant();
                if (TakenWithTheRest(at, new SqlChange($"Write {word}", $"`{token.Text}` is no word of SQL's, and {word} is the nearest that SQLite can read there.", new SqlEdit(token.Span, put))) is { } change) return change;
            }
        }

        return null;
    }

    private static bool CloseTo(string written, string word) => written.Length > 1 && CodeText.Distance(written, word) <= (Math.Min(written.Length, word.Length) <= 3 ? 1 : 2);

    /// <summary>INSERT customers, GROUP city, a CASE with no END: one word is missing, and only one of SQL's can stand there.</summary>
    public static SqlChange? MissingWord(SqlRefused at)
    {
        if (!at.IsSyntax || at.Message.StartsWith("unrecognized", StringComparison.Ordinal)) return null;
        string[] tried = ["INTO", "BY", "TABLE", "SET", "FROM", "ON", "WHERE", "AND", "THEN", "END", "VALUES", "KEY"];
        for (var back = 0; back >= -1; back--)
        {
            var token = at.Token(back);
            if (token.Kind == SqlTokenKind.End && !at.EndsTooEarly) continue;
            foreach (var word in tried)
            {
                // ON wants a join before it, and AND a condition: where either would be read as something else, it is not what was left out.
                if (word == "ON" && !at.Tokens.Take(at.Index).Any(each => each.Is("JOIN")) || word == "AND" && !at.Tokens.Take(at.Index).Any(each => IsOneOf(each, "WHERE", "ON", "HAVING"))) continue;
                var edit = token.Kind == SqlTokenKind.End ? new SqlEdit(new SqlSpan(at.Statement.Span.End, at.Statement.Span.End), $" {word}") : new SqlEdit(new SqlSpan(token.Start, token.Start), $"{word} ");
                if (Taken(at, new SqlChange($"Put {word} in", $"SQLite cannot read on from `{at.Written(at.Token())}`, and it can with {word} {(token.Kind == SqlTokenKind.End ? "at the end" : $"before `{at.Written(token)}`")}.", edit)) is { } change) return Worded(at, change);
            }
        }

        return null;
    }

    private static SqlChange Worded(SqlRefused at, SqlChange change) => at.EndsTooEarly ? change with { Why = "The statement ends before it is whole, and SQLite takes it with the word put in." } : change;

    /// <summary>DELETE * FROM, UPDATE FROM customers, FROM TABLE customers: a word or a sign that has no place there.</summary>
    public static SqlChange? WordTooMany(SqlRefused at)
    {
        if (!at.IsSyntax) return null;
        for (var back = 0; back >= -1; back--)
        {
            var token = at.Token(back);
            if (!IsKeyword(token) && token.Kind != SqlTokenKind.Sign || token.IsSign("(") || token.IsSign(")")) continue;
            var next = at.Token(back + 1);
            var until = next.Kind == SqlTokenKind.End ? token.End : next.Start;
            if (Taken(at, new SqlChange($"Take out {at.Written(token)}", $"`{at.Written(token)}` has no place there, and SQLite reads the statement without it.", new SqlEdit(new SqlSpan(token.Start, until), ""))) is { } change) return change;
        }

        return null;
    }

    /// <summary>order, group or index as the name of a table or a column: a word of SQL's own is a name only in double quotes.</summary>
    public static SqlChange? WordForAName(SqlRefused at)
    {
        var token = at.Token();
        if (!at.IsSyntax || !IsAWord(token)) return null;
        var made = at.Tokens.Count > 1 && at.Tokens[0].Is("CREATE") && (IsOneOf(at.Token(-1), "TABLE", "VIEW", "INDEX", "EXISTS") || at.Token(-1).IsSign("(") || at.Token(-1).IsSign(","));
        if (!made && !IsKnownName(at, token.Text)) return null;
        return Taken(at, new SqlChange($"Put {token.Text} in double quotes", $"{token.Text.ToUpperInvariant()} is a word of SQL's own, so it is taken for a name only in double quotes, and then wherever it is used. Another name needs none.",
            new SqlEdit(token.Span, $"\"{token.Text}\"")));
    }

    // ---- Commas, brackets, quotes and ends ----

    public static SqlChange? MissingComma(SqlRefused at)
    {
        if (!at.IsSyntax || at.Index == 0) return null;
        const string why = "SQLite reads a list up to where its next comma should be.";

        // SELECT id name city: each of them is a column, and only the last is what SQLite stops at.
        var run = new List<SqlToken>();
        for (var back = 0; IsAWord(at.Token(back)) && at.Catalog.Relations.Any(table => table.Column(at.Token(back).Text) is not null); back--) run.Insert(0, at.Token(back));
        if (run.Count > 2 && Taken(at, new SqlChange("Put the commas in", why, [.. run.SkipLast(1).Select(token => new SqlEdit(new SqlSpan(token.End, token.End), ","))])) is { } all) return all;

        for (var back = 0; back >= -1; back--)
        {
            var before = at.Token(back - 1);
            if (before.Kind == SqlTokenKind.End || before.IsSign(",") || before.IsSign("(")) continue;
            if (Taken(at, new SqlChange("Put the comma in", why, new SqlEdit(new SqlSpan(before.End, before.End), ","))) is { } one) return one;
        }

        return null;
    }

    /// <summary>name, FROM: a comma with nothing after it.</summary>
    public static SqlChange? CommaTooMany(SqlRefused at) =>
        at.IsSyntax && at.Token(-1).IsSign(",") ? TakenWithTheRest(at, new SqlChange("Take the last comma out", $"A comma says that one more follows, and `{at.Written(at.Token())}` comes after it.", new SqlEdit(at.Token(-1).Span, ""))) : null;

    public static SqlChange? Bracket(SqlRefused at)
    {
        if (!at.IsSyntax) return null;
        if (at.Token().IsSign(")") && Taken(at, new SqlChange("Take out the ) that closes nothing", "Every ( before it is closed already.", new SqlEdit(at.Token().Span, ""))) is { } taken) return taken;

        var open = at.Tokens.Take(at.Index).Count(token => token.IsSign("(")) - at.Tokens.Take(at.Index).Count(token => token.IsSign(")"));
        if (open <= 0) return null;
        var end = at.Index == at.Tokens.Count ? at.Statement.Span.End : at.Token(-1).End;
        return Taken(at, new SqlChange("Close the bracket", "It is opened and never closed.", new SqlEdit(new SqlSpan(end, end), new string(')', open))))
            ?? Taken(at, new SqlChange("Close the bracket", "It is opened and not closed before the statement goes on.", new SqlEdit(new SqlSpan(end, end), ")")));
    }

    /// <summary>IN 1, 2: the values IN looks among are written in brackets.</summary>
    public static SqlChange? ListInBrackets(SqlRefused at)
    {
        if (!at.IsSyntax || !at.Token(-1).Is("IN")) return null;
        var last = at.Index;
        while (last + 2 < at.Tokens.Count && at.Tokens[last + 1].IsSign(",")) last += 2;
        return last >= at.Tokens.Count ? null : Taken(at, new SqlChange("Put the values in brackets", "IN looks for a value among those in the brackets after it.",
            new SqlEdit(new SqlSpan(at.Token().Start, at.Token().Start), "("), new SqlEdit(new SqlSpan(at.Tokens[last].End, at.Tokens[last].End), ")")));
    }

    /// <summary>'O'Brien': the apostrophe ends the text. Written twice, it is one in the text.</summary>
    public static SqlChange? ApostropheInAText(SqlRefused at)
    {
        if (!at.Message.EndsWith("syntax error", StringComparison.Ordinal) || at.Token(-1) is not { Kind: SqlTokenKind.Text, Quote: '\'' } text || at.Token().Start != text.End || !IsAWord(at.Token())) return null;
        return Taken(at, new SqlChange("Write the apostrophe twice", "A ' in a text in single quotes ends it. Two together are one apostrophe of the text.", new SqlEdit(new SqlSpan(text.End, text.End), "'")));
    }

    /// <summary>A quote opened and never closed, which takes in all that follows: it is closed where the line's text ends.</summary>
    public static SqlChange? QuoteNotClosed(SqlRefused at)
    {
        if (!at.Message.StartsWith("unrecognized token", StringComparison.Ordinal) || at.At >= at.Script.Text.Length || at.Script.Text[at.At] is not ('\'' or '"')) return null;
        var quote = at.Script.Text[at.At];
        var line = at.Script.Text.IndexOf('\n', at.At) is var found && found < 0 ? at.Script.Text.Length : found;
        var written = at.Script.Text[at.At..line];
        foreach (var end in new[] { written.TrimEnd().TrimEnd(';').TrimEnd(), written.TrimEnd().TrimEnd(';', ')', ',').TrimEnd() }.Where(each => each.Length > 1).Select(each => at.At + each.Length).Distinct())
        {
            if (Taken(at, new SqlChange("Close the quote", "It is opened and never closed, so all that follows is a part of the text.", new SqlEdit(new SqlSpan(end, end), $"{quote}"))) is { } change) return change;
        }

        return null;
    }

    public static SqlChange? StatementNotEnded(SqlRefused at) => at.IsSyntax && at.Index > 0 && IsOneOf(at.Token(), StartAStatement)
        ? Taken(at, new SqlChange("Put a ; after the statement before it", $"{at.Token().Text.ToUpperInvariant()} starts a statement of its own, and the one before it has no end.", new SqlEdit(new SqlSpan(at.Token(-1).End, at.Token(-1).End), ";")))
        : null;

    /// <summary>SELECT name FROM customers; WHERE ...: the ; ends the statement before it is whole.</summary>
    public static SqlChange? EndedTooEarly(SqlRefused at)
    {
        if (!at.IsSyntax || at.Index != 0 || !IsOneOf(at.Token(), "FROM", "WHERE", "GROUP", "HAVING", "ORDER", "LIMIT", "AND", "OR", "JOIN", "LEFT", "INNER", "ON", "SET", "VALUES", "UNION")) return null;
        var before = at.Script.Statements.LastOrDefault(each => each.Span.End <= at.Statement.Span.Start);
        if (before is null or SqlClientLine || at.Script.Text.IndexOf(';', before.Span.End) is var end && (end < 0 || end >= at.Statement.Span.Start)) return null;
        return new SqlChange("Take out the ; before it", $"The ; ends the statement, so {at.Token().Text.ToUpperInvariant()} is left without one. SQLite reads the two as one without it.", new SqlEdit(new SqlSpan(end, end + 1), "")) is var change && at.Takes(change.Edits, before)
            ? change : null;
    }

    // ---- Forms of other languages, and words in another order ----

    public static SqlChange? SignOfAnotherLanguage(SqlRefused at)
    {
        if (!at.IsSyntax) return null;
        var (here, before) = (at.Token(), at.Token(-1));
        SqlChange? change = null;
        if (here.IsSign("&&") || here.IsSign("&") && at.Token(1).IsSign("&"))
        {
            var end = here.IsSign("&&") ? here.End : at.Token(1).End;
            change = new SqlChange("Write AND", "SQL joins two conditions with the word AND. && is another language's sign.", new SqlEdit(new SqlSpan(here.Start, end), "AND"));
        }
        else if (before.IsSign("&") && here.IsSign("&"))
        {
            change = new SqlChange("Write AND", "SQL joins two conditions with the word AND. && is another language's sign.", new SqlEdit(new SqlSpan(before.Start, here.End), "AND"));
        }
        else if (before.IsSign("=") && (here.IsSign("<") || here.IsSign(">")) || before.IsSign("=<") || here.IsSign("=>"))
        {
            var (start, end) = before.IsSign("=") ? (before.Start, here.End) : before.IsSign("=<") ? (before.Start, before.End) : (here.Start, here.End);
            var sign = at.Script.Text[start..end].Contains('<') ? "<=" : ">=";
            change = new SqlChange($"Write {sign}", "The = stands last in SQL's signs: <= and >=.", new SqlEdit(new SqlSpan(start, end), sign));
        }
        else if (before.Is("IS") && here.IsSign("="))
        {
            change = new SqlChange("Write IS without the =", "IS is the whole of the comparison with NULL: IS NULL, IS NOT NULL.", new SqlEdit(new SqlSpan(here.Start, at.Token(1).Start), ""));
        }
        else if (here.IsSign("!"))
        {
            change = new SqlChange("Write NOT", "SQL turns a condition round with the word NOT.", new SqlEdit(here.Span, "NOT "));
        }

        // Whoever writes && writes || for OR, which SQL has for joining texts.
        if (change is { Title: "Write AND" })
        {
            var others = at.Tokens.Skip(2).SkipLast(2).Index().Where(each => each.Item.IsSign("||") && ComparesAt(each.Index) && ComparesAt(each.Index + 4)).Select(each => new SqlEdit(each.Item.Span, "OR")).ToList();
            if (others.Count > 0) change = new SqlChange("Write AND and OR", "SQL joins two conditions with the words AND and OR. && is no sign of its, and || joins two texts.", [.. change.Edits, .. others]);
        }

        return TakenWithTheRest(at, change);

        bool ComparesAt(int index) => at.Tokens[index] is { Kind: SqlTokenKind.Sign, Text: "=" or "==" or "<>" or "!=" or "<" or ">" or "<=" or ">=" };
    }

    public static SqlChange? CommentOfAnotherLanguage(SqlRefused at)
    {
        var text = at.Script.Text;
        var opens = text.AsSpan(at.At).StartsWith("//", StringComparison.Ordinal) ? 2 : text[at.At] == '#' ? 1 : 0;
        if (opens == 0) return null;
        return new SqlChange("Write the comment with --", "SQLite reads a comment after --, or between /* and */.", new SqlEdit(new SqlSpan(at.At, at.At + opens), "--")) is var change && at.Takes(change.Edits) ? change : null;
    }

    public static SqlChange? BetweenWithAComma(SqlRefused at)
    {
        if (!at.IsSyntax || !at.Token().IsSign(",") || !at.Tokens.Take(at.Index).Any(token => token.Is("BETWEEN"))) return null;
        var until = at.Token(1).Start;
        return Taken(at, new SqlChange("Write AND between the two ends", "BETWEEN takes its two ends with AND between them: BETWEEN 1 AND 2.", new SqlEdit(new SqlSpan(at.Token(-1).End, until), " AND ")));
    }

    /// <summary>SELECT name, DISTINCT city: DISTINCT is said of the whole row, and so stands once, after SELECT.</summary>
    public static SqlChange? DistinctFirst(SqlRefused at)
    {
        if (!at.IsSyntax || !at.Token().Is("DISTINCT")) return null;
        var select = at.Tokens.Take(at.Index).LastOrDefault(token => token.Is("SELECT"));
        return select.Text is null or "" ? null : Taken(at, new SqlChange("Put DISTINCT after SELECT", "DISTINCT leaves out rows that are the same in every column, so it is said once, before the first of them.",
            new SqlEdit(new SqlSpan(select.End, select.End), " DISTINCT"), new SqlEdit(new SqlSpan(at.Token().Start, at.Token(1).Start), "")));
    }

    /// <summary>GROUP BY ... WHERE ...: the parts of a query stand in one order, and are put in it.</summary>
    public static SqlChange? ClausesInTheirOrder(SqlRefused at)
    {
        if (!at.IsSyntax || !IsOneOf(at.Token(), ClausesInOrder)) return null;

        int DepthAt(int index) => at.Tokens.Take(index).Count(token => token.IsSign("(")) - at.Tokens.Take(index).Count(token => token.IsSign(")"));
        var depth = DepthAt(at.Index);
        var first = at.Index;
        while (first > 0 && !(at.Tokens[first - 1].Is("SELECT") && DepthAt(first - 1) == depth)) first--;
        var starts = Enumerable.Range(first, at.Tokens.Count - first).TakeWhile(index => DepthAt(index) >= depth && !(at.Tokens[index].IsSign(")") && DepthAt(index) == depth) && !IsOneOf(at.Tokens[index], "UNION", "INTERSECT", "EXCEPT"))
            .Where(index => DepthAt(index) == depth && IsOneOf(at.Tokens[index], ClausesInOrder)).ToList();
        if (starts.Count < 2) return null;

        var last = starts[^1];
        var end = last;
        while (end + 1 < at.Tokens.Count && !(DepthAt(end + 1) == depth && (at.Tokens[end + 1].IsSign(")") || IsOneOf(at.Tokens[end + 1], "UNION", "INTERSECT", "EXCEPT")))) end++;

        int RankOf(int index) => Array.FindIndex(ClausesInOrder, word => at.Tokens[index].Is(word));
        var parts = starts.Select((start, each) => (Rank: RankOf(start), Text: at.Script.Text[at.Tokens[start].Start..(each + 1 < starts.Count ? at.Tokens[starts[each + 1] - 1].End : at.Tokens[end].End)])).ToList();
        if (parts.Select(part => part.Rank).Distinct().Count() < parts.Count) return null;

        var between = at.Script.Text[at.Tokens[starts[1] - 1].End..at.Tokens[starts[1]].Start];
        var moved = at.Token().Text.ToUpperInvariant();
        return Taken(at, new SqlChange("Put the parts of the query in their order", $"They stand in this order, and {moved} came too late: FROM, WHERE, GROUP BY, HAVING, ORDER BY, LIMIT.",
            new SqlEdit(new SqlSpan(at.Tokens[starts[0]].Start, at.Tokens[end].End), string.Join(between, parts.OrderBy(part => part.Rank).Select(part => part.Text)))));
    }

    [GeneratedRegex(@"^ORDER BY clause should come after (?<word>UNION ALL|UNION|INTERSECT|EXCEPT) not before$")]
    private static partial Regex OrderedTooEarly();

    public static SqlChange? OrderAfterUnion(SqlRefused at)
    {
        if (!OrderedTooEarly().IsMatch(at.Message)) return null;
        var order = at.Tokens.ToList().FindIndex(token => token.Is("ORDER"));
        var union = at.Tokens.ToList().FindIndex(Math.Max(order, 0), token => IsOneOf(token, "UNION", "INTERSECT", "EXCEPT"));
        if (order < 1 || union < 0) return null;
        var clause = at.Script.Text[at.Tokens[order].Start..at.Tokens[union - 1].End];
        var end = at.Statement.Span.End;
        return Taken(at, new SqlChange("Put ORDER BY at the end", "ORDER BY is said of the rows of both queries together, so it stands after the last of them.",
            new SqlEdit(new SqlSpan(at.Tokens[order].Start, at.Tokens[union].Start), ""), new SqlEdit(new SqlSpan(end, end), $" {clause}")));
    }
}
