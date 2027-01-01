using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>Reads what the Kotlin compiler says of a program, in the words of Kotlin 2.5.</summary>
/// <remarks>
/// <para>
/// Every message starts with its file, line and column, and says error or warning: <c>marks.kt:3:13: error: unresolved reference
/// 'totl'.</c> What more it has to say - the functions that could have been meant, the member not written - is on the lines under it.
/// Then comes the line of the program, and carets under the whole part the message is of.
/// </para>
/// <para>
/// A message about the compiler itself, or about how it was started, names no file: <c>error: source file or directory not found</c>.
/// </para>
/// </remarks>
public sealed partial class KotlinCompileParser : IStackTraceParser, IMultiErrorParser
{
    public string LanguageId => "kotlin";

    public string DisplayName => "Kotlin compiler";

    public const string CompileError = "compile error";

    public const string CompileWarning = "compile warning";

    [GeneratedRegex(@"^(?<file>(?:[A-Za-z]:)?[^:\r\n]*?\.kts?):(?<line>\d+):(?<column>\d+): (?<severity>error|warning): (?<message>.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s*\^+\s*$")]
    private static partial Regex Carets();

    /// <summary>A message with no file, a remark on what is experimental, or what java says of its own options.</summary>
    [GeneratedRegex(@"^(?:error|warning|info|exception|logging): |^OpenJDK .+ warning: |^Picked up JAVA_TOOL_OPTIONS")]
    private static partial Regex OfNoFile();

    public int Detect(IReadOnlyList<string> lines) => Math.Min(100, lines.Count(line => Heading().Match(line) is { Success: true } said && said.Groups["severity"].Value == "error") * 90);

    public ParsedError? Parse(IReadOnlyList<CapturedLine> lines) => ParseAll(lines).FirstOrDefault();

    /// <summary>The errors, less those that are there only because of another - <see cref="KotlinFollowingErrors"/>.</summary>
    public IReadOnlyList<ParsedError> ParseAll(IReadOnlyList<CapturedLine> lines) => KotlinFollowingErrors.LeftOut(Read(lines, "error"));

    public static IReadOnlyList<ParsedError> ParseWarnings(IReadOnlyList<CapturedLine> lines) => Read(lines, "warning");

    private static IReadOnlyList<ParsedError> Read(IReadOnlyList<CapturedLine> lines, string severity)
    {
        var found = new List<ParsedError>();
        for (var at = 0; at < lines.Count; at++)
        {
            if (Heading().Match(lines[at].Text) is not { Success: true } heading) continue;

            var end = at + 1;
            while (end < lines.Count && !Heading().IsMatch(lines[end].Text) && !OfNoFile().IsMatch(lines[end].Text) && !Carets().IsMatch(lines[end - 1].Text)) end++;

            if (heading.Groups["severity"].Value == severity) found.Add(Message(lines, at, end, heading));
            at = end - 1;
        }

        return found;
    }

    private static ParsedError Message(IReadOnlyList<CapturedLine> lines, int heading, int end, Match match)
    {
        // The line of the program stands over the carets, and what comes before it is more of the message.
        var hasCarets = end - heading > 2 && Carets().IsMatch(lines[end - 1].Text);
        var said = lines.Skip(heading + 1).Take(end - heading - 1 - (hasCarets ? 2 : 0)).Select(line => line.Text.TrimEnd()).Where(line => line.Trim().Length > 0);

        var frame = new ErrorFrame
        {
            Order = 0,
            File = ParserHelpers.CleanFilePath(match.Groups["file"].Value),
            Line = int.Parse(match.Groups["line"].Value),
            Column = int.Parse(match.Groups["column"].Value),
            RawLine = lines[heading].Text,
            Origin = FrameOrigin.FirstParty,
        };

        return new ParsedError
        {
            LanguageId = "kotlin",
            Confidence = 90,
            RawText = ParserHelpers.RawTextOf(lines, heading, end),
            FirstLineSequence = lines[heading].Sequence,
            ExceptionType = match.Groups["severity"].Value == "error" ? CompileError : CompileWarning,
            Message = string.Join("\n", said.Prepend(match.Groups["message"].Value.Trim())),
            Frames = [frame],
            CulpritFrame = frame,
        };
    }
}
