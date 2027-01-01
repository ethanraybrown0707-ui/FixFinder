using System.Globalization;
using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>Reads what SQLite's shell prints of a statement SQLite would not take.</summary>
/// <remarks>
/// The shell says <c>Parse error near line 3: no such column: nme</c> of a statement it could not make sense of and <c>Runtime error
/// near line 9: UNIQUE constraint failed: customers.id (19)</c> of one that failed as it ran, with the line the statement starts on. Later ones
/// name the script too, <c>near line 3 of orders.sql</c>, and earlier ones say <c>Error: near line 3:</c>. Axiom's own run says it in the same
/// words, and gives the line the mistake is on.
/// </remarks>
public sealed partial class SqlErrorParser : IStackTraceParser
{
    public const string Id = "sql";

    /// <summary>What the database could not read as SQL.</summary>
    public const string SyntaxError = "syntax error";

    /// <summary>A statement that reads, and asks for what is not there.</summary>
    public const string Refused = "error";

    /// <summary>A statement that had started to run.</summary>
    public const string RuntimeError = "runtime error";

    /// <summary>A statement that a trigger of the script's own refused, with RAISE and a message written there.</summary>
    public const string RaisedByATrigger = "raised by a trigger";

    private const string ConstraintBroken = "19";

    public string LanguageId => Id;
    public string DisplayName => "SQL";

    [GeneratedRegex(@"^(?:(?<kind>Parse|Runtime) error|Error:?) near line (?<line>\d+)(?: of (?<file>.+?\.sql))?: (?<said>.*?)(?: \((?<code>\d+)\))?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex OfSqlite();

    /// <summary>The code and the mark SQLite puts under an error, and the end of a message about a text that goes on over a line's end.</summary>
    [GeneratedRegex(@"^(?:  |""$)")]
    private static partial Regex GoesOn();

    [GeneratedRegex(@": syntax error$|^incomplete input$|^unrecognized token")]
    private static partial Regex CannotBeRead();

    /// <summary>What SQLite says itself of a row that breaks a rule. Any other message with that number is one a trigger gives.</summary>
    [GeneratedRegex(@"constraint failed|^cannot store ")]
    private static partial Regex SaidBySqlite();

    public int Detect(IReadOnlyList<string> lines) => lines.Any(line => OfSqlite().IsMatch(line)) ? 90 : 0;

    public ParsedError? Parse(IReadOnlyList<CapturedLine> lines) => ParseAll(lines).FirstOrDefault();

    /// <summary>Every statement that was refused, in the order they are in the script.</summary>
    public static IReadOnlyList<ParsedError> ParseAll(IReadOnlyList<CapturedLine> captured)
    {
        // What the script prints is on the other stream, so a text in it that reads like an error is not taken for one. Output that was pasted has one stream.
        var lines = captured.Any(line => line.Stream == StreamKind.StdErr) ? captured.Where(line => line.Stream == StreamKind.StdErr).ToList() : captured.ToList();
        var found = new List<ParsedError>();
        for (var index = 0; index < lines.Count; index++)
        {
            if (OfSqlite().Match(lines[index].Text) is not { Success: true } match) continue;

            var end = index + 1;
            while (end < lines.Count && GoesOn().IsMatch(lines[end].Text)) end++;

            var message = match.Groups["said"].Value;
            var frame = new ErrorFrame
            {
                Order = 0,
                File = match.Groups["file"] is { Success: true, Value: var file } ? ParserHelpers.CleanFilePath(file) : null,
                Line = int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture),
                RawLine = lines[index].Text,
            };
            found.Add(new ParsedError
            {
                LanguageId = Id,
                Confidence = 90,
                RawText = ParserHelpers.RawTextOf(lines, index, end),
                FirstLineSequence = lines[index].Sequence,
                ExceptionType = match.Groups["code"].Value == ConstraintBroken && !SaidBySqlite().IsMatch(message) ? RaisedByATrigger
                    : CannotBeRead().IsMatch(message) ? SyntaxError
                    : match.Groups["kind"].Value.Equals("Runtime", StringComparison.OrdinalIgnoreCase) ? RuntimeError
                    : Refused,
                Message = message,
                Frames = [frame],
                CulpritFrame = frame,
            });
        }

        return found;
    }
}
