using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Sql;

/// <summary>A piece of a script and what to write in its place. An empty piece is a place to write something in.</summary>
internal sealed record SqlEdit(SqlSpan Span, string Text)
{
    public static SqlEdit Before(SqlSpan span, string text) => new(new SqlSpan(span.Start, span.Start), text);

    public static SqlEdit After(SqlSpan span, string text) => new(new SqlSpan(span.End, span.End), text);
}

/// <param name="Title">What the change is, in a few words.</param>
/// <param name="Why">What it puts right.</param>
internal sealed record SqlChange(string Title, string Why, params IReadOnlyList<SqlEdit> Edits)
{
    /// <summary>A piece of a script as it reads with the change made.</summary>
    /// <param name="from">Where in the script the piece starts.</param>
    public static string Made(string piece, int from, IReadOnlyList<SqlEdit> edits)
    {
        // From the last to the first, so that each is where it was; and where one starts at the place another writes something in, it goes first.
        foreach (var edit in edits.OrderByDescending(each => each.Span.Start).ThenByDescending(each => each.Span.End)) piece = piece[..(edit.Span.Start - from)] + edit.Text + piece[(edit.Span.End - from)..];
        return piece;
    }

    /// <summary>The change as whole lines of the file.</summary>
    public LocalFix In(SqlScript script, string file, string ruleId)
    {
        var (first, last) = (script.LineOf(Edits.Min(edit => edit.Span.Start)), script.LineOf(Edits.Max(edit => edit.Span.End)));
        var from = script.StartOfLine(first);
        var end = script.Text.IndexOf('\n', Edits.Max(edit => edit.Span.End));
        return new LocalFix
        {
            RuleId = ruleId, Title = Title, Explanation = Why, File = file, StartLine = first, RemoveCount = last - first + 1,
            NewLines = Made(script.Text[from..(end < 0 ? script.Text.Length : end)], from, Edits).Split('\n'),
        };
    }
}

/// <summary>A mistake found in a script.</summary>
internal sealed record SqlClaim(string Id, SqlSpan At, string Message, SqlChange? Change = null)
{
    public Severity Severity { get; init; } = Severity.Warning;

    public Confidence Confidence { get; init; } = Confidence.Likely;

    public FindingKind Kind { get; init; } = FindingKind.Logic;

    /// <summary>What it is said once of, however many rows of the script show it: a column with a text in every row that wants a number.</summary>
    public string? OnceFor { get; init; }

    /// <summary>What to call the others it is said once for, as "So it is for 3 more ..." goes on.</summary>
    public string OfTheOthers { get; init; } = "of the values the script puts there";
}
