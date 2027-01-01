using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Sql;

/// <summary>A statement SQLite refused.</summary>
/// <param name="Because">The refusal it comes from, where it was refused only for want of what that statement would have made.</param>
/// <param name="KeptElsewhere">The table it was refused for want of, where no script here makes one of that name or of one like it.</param>
internal sealed record SqlRefusal(ParsedError Error, ParsedError? Because, string? KeptElsewhere = null);

internal static partial class SqlRefusals
{
    [GeneratedRegex(@"^cannot (?:commit|rollback) - no transaction is active$")]
    private static partial Regex NoTransaction();

    /// <summary>What a run of a script was refused, each of its errors with the file it is in, by its full path.</summary>
    public static IReadOnlyList<SqlRefusal> In(IReadOnlyList<CapturedLine> lines, string chosen)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(chosen))!;
        var errors = SqlErrorParser.ParseAll(lines).Select(error => WithItsFile(error, folder, chosen)).ToList();
        if (SqlProgram.Of(chosen) is not { } program) return [.. errors.Select(error => new SqlRefusal(error, null))];

        var found = new List<SqlRefusal>();
        var notMade = new Dictionary<string, ParsedError>(StringComparer.OrdinalIgnoreCase);
        ParsedError? notBegun = null;
        foreach (var error in errors.Where(error => !IsOfAHeading(program, error)))
        {
            var message = error.Message ?? "";
            var because = SqlRun.NoTable().Match(message) is { Success: true } missing ? notMade.GetValueOrDefault(missing.Groups["name"].Value)
                : NoTransaction().IsMatch(message) ? notBegun
                : null;
            var elsewhere = because is null && SqlRun.NoTable().Match(message) is { Success: true } unknown && program.IsKeptElsewhere(unknown.Groups["name"].Value) ? unknown.Groups["name"].Value : null;
            found.Add(new SqlRefusal(error, because, elsewhere));
            if (elsewhere is not null) notMade.TryAdd(elsewhere, error);

            // What a statement refused for another's sake would have made is missing for the same reason.
            if (StatementAt(program, error) is not var (script, statement)) continue;
            if (SqlProgram.NameMadeBy(script, statement) is { } name) notMade.TryAdd(name, because ?? error);
            if (because is null && script.Written(statement.Span).StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase) && !message.StartsWith("cannot start", StringComparison.Ordinal)) notBegun = error;
        }

        return found;
    }

    /// <summary>Whether all that was refused of a file is its heading, which the check of a heading taken for a row says with what to do about it.</summary>
    private static bool IsOfAHeading(SqlProgram program, ParsedError error) =>
        program.InOrder.FirstOrDefault(each => each.File.Import is { PutsItsHeadingIn: true } import && ReferenceEquals(import.From, program.Chosen) && import.From.Script.LineOf(import.Line.Span.Start) == error.Frames[0].Line) is ({ } file, { } heading)
        && error.RawText.TrimEnd().EndsWith($"  {file.Name}, line {file.Script.LineOf(heading.Span.Start)}", StringComparison.Ordinal);

    private static (SqlScript Script, SqlStatement Statement)? StatementAt(SqlProgram program, ParsedError error)
    {
        if (error.Frames is not [{ File: { } file, Line: { } line }] || program.InOrder.Select(each => each.File).FirstOrDefault(each => Path.GetFullPath(each.Path).Equals(file, StringComparison.OrdinalIgnoreCase)) is not { Script: { } script }) return null;
        return script.Statements.LastOrDefault(statement => script.LineOf(statement.Span.Start) <= line) is { } at and not SqlClientLine ? (script, at) : null;
    }

    private static ParsedError WithItsFile(ParsedError error, string folder, string chosen)
    {
        var frame = error.Frames[0];
        var beside = frame.File is { } name ? Path.Combine(folder, name) : chosen;
        var whole = new ErrorFrame { Order = 0, File = File.Exists(beside) ? Path.GetFullPath(beside) : Path.GetFullPath(chosen), Line = frame.Line, RawLine = frame.RawLine };
        return new ParsedError
        {
            LanguageId = error.LanguageId, Confidence = error.Confidence, RawText = error.RawText, FirstLineSequence = error.FirstLineSequence,
            ExceptionType = error.ExceptionType, Message = error.Message, Frames = [whole], CulpritFrame = whole,
        };
    }
}
