using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>
/// Reads Bash's errors, as Bash 5.3 prints them. Bash gives its errors no types: a script it cannot read is a syntax error, and
/// what a command in it met is a runtime error, which Bash prints and goes on from.
/// </summary>
/// <remarks>
/// <para>
/// Every message starts with the script, as it was named, and the line: <c>marks.sh: line 4: total / count: division by 0 (error
/// token is "count")</c>. A command that is part of Bash names itself next - <c>marks.sh: line 3: [: seventy: integer expected</c>.
/// </para>
/// <para>
/// A syntax error is followed by the line it is on, in Bash's quotes, under the same place: <c>marks.sh: line 3: `if (mark > 50)
/// {'</c>. That second line is part of the error, not one of its own. Bash reads a script a command at a time, so what stands
/// above a syntax error has run by the time it is met.
/// </para>
/// <para>
/// A block never closed is met at the file's end, on the line after its last, and the message says where the block began: <c>line
/// 8: syntax error: unexpected end of file from `if' command on line 3</c>. The error is placed there.
/// </para>
/// <para>What a program the script started says - <c>cat: marks.txt: No such file or directory</c> - is that program's own, and names no line.</para>
/// </remarks>
public sealed partial class BashParser : IStackTraceParser
{
    /// <summary>What Bash could not read.</summary>
    public const string SyntaxError = "syntax error";

    /// <summary>What a command met as the script ran; Bash went on to the next.</summary>
    public const string RuntimeError = "runtime error";

    /// <summary>What Bash remarks on as it reads a script, and reads past: a here-document whose end never came.</summary>
    public const string Warning = "warning";

    public string LanguageId => "bash";
    public string DisplayName => "Bash";

    [GeneratedRegex(@"^(?<file>(?:[A-Za-z]:[\\/])?[^:\t]*?[^:\t\\/]\.(?:sh|bash)): (?:command substitution: )?line (?<line>\d+): (?<msg>.*\S)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex MessagePattern();

    [GeneratedRegex(@"^(?:syntax error\b|unexpected EOF while looking for matching\b)")]
    private static partial Regex CannotBeRead();

    [GeneratedRegex(@"^`.*'$")]
    private static partial Regex LineRepeated();

    /// <summary>Where the message itself says the mistake began: the command never closed, or the here-document never ended.</summary>
    [GeneratedRegex(@"(?:unexpected end of file from `[^']+' command on|^warning: here-document at) line (?<line>\d+)\b")]
    private static partial Regex BeganOn();

    /// <summary>What went wrong at a [[ ]], said before the syntax error it is part of, at the same line.</summary>
    private const string InATest = "syntax error in conditional expression";

    public int Detect(IReadOnlyList<string> lines) => lines.Any(line => MessagePattern().IsMatch(line)) ? 90 : 0;

    /// <summary>What Bash could not read, or what the script's last command to fail met.</summary>
    public ParsedError? Parse(IReadOnlyList<CapturedLine> lines)
    {
        var said = Said(lines);
        return said.FirstOrDefault(error => error.ExceptionType == SyntaxError) ?? said.LastOrDefault(error => error.ExceptionType == RuntimeError);
    }

    /// <summary>Every error a run printed as it went on, in order.</summary>
    public static IReadOnlyList<ParsedError> RunErrors(IReadOnlyList<CapturedLine> lines) =>
        [.. Said(lines).Where(error => error.ExceptionType is RuntimeError or Warning)];

    /// <summary>What Bash remarked on as it checked a script it could read.</summary>
    public static IReadOnlyList<ParsedError> CheckWarnings(IReadOnlyList<CapturedLine> lines) =>
        [.. Said(lines).Where(error => error.ExceptionType == Warning)];

    /// <summary>What the message was, in words, when the script went on after it; null for one that says the script could not be read.</summary>
    public static string? CarriedOnPast(ParsedError error) => error.LanguageId != "bash" ? null : error.ExceptionType switch
    {
        RuntimeError => "an error",
        Warning => "a warning",
        _ => null,
    };

    private static List<ParsedError> Said(IReadOnlyList<CapturedLine> captured)
    {
        // Bash says all of this on standard error, so a line a script prints that looks like one of its messages is not taken for one.
        var lines = captured.Where(line => line.Stream == StreamKind.StdErr).ToList();
        var said = new List<ParsedError>();

        for (var index = 0; index < lines.Count; index++)
        {
            if (MessagePattern().Match(lines[index].Text) is not { Success: true } match) continue;

            var message = match.Groups["msg"].Value;
            var cannotBeRead = CannotBeRead().IsMatch(message);
            var end = index + 1;

            // The rest of a syntax error is under the same place: for a [[ ]], where it was met again, and the line itself.
            while (cannotBeRead && end < lines.Count && MessagePattern().Match(lines[end].Text) is { Success: true } next &&
                   next.Groups["line"].Value == match.Groups["line"].Value && next.Groups["file"].Value == match.Groups["file"].Value &&
                   (LineRepeated().IsMatch(next.Groups["msg"].Value) || message.StartsWith(InATest, StringComparison.Ordinal) && CannotBeRead().IsMatch(next.Groups["msg"].Value)))
            {
                end++;
            }

            var began = BeganOn().Match(message);
            var frame = new ErrorFrame
            {
                Order = 0,
                File = BashPrograms.WindowsPath(ParserHelpers.CleanFilePath(match.Groups["file"].Value)),
                Line = int.Parse(began.Success ? began.Groups["line"].Value : match.Groups["line"].Value),
                RawLine = lines[index].Text,
            };

            said.Add(new ParsedError
            {
                LanguageId = "bash",
                Confidence = cannotBeRead ? 95 : 90,
                RawText = ParserHelpers.RawTextOf(lines, index, end),
                FirstLineSequence = lines[index].Sequence,
                ExceptionType = cannotBeRead ? SyntaxError : message.StartsWith("warning: ", StringComparison.Ordinal) ? Warning : RuntimeError,
                Message = message,
                Frames = [frame],
                CulpritFrame = frame,
            });
            index = end - 1;
        }

        return said;
    }
}
