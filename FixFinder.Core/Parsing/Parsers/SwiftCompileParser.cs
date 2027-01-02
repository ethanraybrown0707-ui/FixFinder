using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>Reads what the Swift compiler says of a program, in the words of Swift 6.4.</summary>
/// <remarks>
/// Every message starts with its file, line and column and says error or warning: <c>main.swift:2:7: error: cannot find 'totl' in scope</c>.
/// Under it come the line of the program, a caret, and the text it suggests. Its notes, each with a place of its own, follow it.
/// </remarks>
public sealed partial class SwiftCompileParser : IStackTraceParser, IMultiErrorParser
{
    public string LanguageId => "swift";

    public string DisplayName => "Swift compiler";

    public const string CompileError = "compile error";

    public const string CompileWarning = "compile warning";

    /// <summary>What is said of a program of several files that starts in none of them, in the words Windows' linker has for it.</summary>
    public const string NoStart = "entry point must be defined";

    [GeneratedRegex(@"^(?<file>(?:[A-Za-z]:)?[^:\r\n]*?\.swift):(?<line>\d+):(?<column>\d+): (?<severity>error|warning|note|remark): (?<message>.*)$")]
    private static partial Regex Heading();

    /// <summary>A message of no place in the program: about how the compiler was started, or what it is built with.</summary>
    [GeneratedRegex(@"^(?:<unknown>:0: )?(?<severity>error|warning): (?<message>.*)$|^LINK : |^\s+Creating library ")]
    private static partial Regex OfNoFile();

    [GeneratedRegex(@"\bLNK1561\b|undefined (?:reference to [`'‘]main['’]|symbol: main\b)|[Uu]ndefined symbols.*[""]_main[""]")]
    private static partial Regex HasNoStart();

    /// <summary>The name of the group a warning is in, which newer compilers print after it: [#DeprecatedDeclaration].</summary>
    [GeneratedRegex(@"\s*\[#\w+\]$")]
    private static partial Regex Group();

    public int Detect(IReadOnlyList<string> lines)
    {
        var errors = lines.Count(line => Heading().Match(line) is { Success: true } said && said.Groups["severity"].Value == "error");
        return errors > 0 ? 95 : SaysThereIsNoStart(lines) ? 90 : 0;
    }

    /// <summary>swiftc's own line that linking failed tells its builds from those of C and C++, which fail to link in the same words.</summary>
    private static bool SaysThereIsNoStart(IEnumerable<string> lines)
    {
        var said = lines as IReadOnlyCollection<string> ?? [.. lines];
        return said.Any(line => line.StartsWith("error: link command failed", StringComparison.Ordinal)) && said.Any(line => HasNoStart().IsMatch(line));
    }

    public ParsedError? Parse(IReadOnlyList<CapturedLine> lines) => ParseAll(lines).FirstOrDefault();

    /// <summary>The errors, less those that are there only because of another - <see cref="SwiftFollowingErrors"/>.</summary>
    public IReadOnlyList<ParsedError> ParseAll(IReadOnlyList<CapturedLine> lines)
    {
        var errors = SwiftFollowingErrors.LeftOut(Read(lines, "error"));
        if (errors.Count > 0 || !SaysThereIsNoStart(lines.Select(line => line.Text))) return errors;

        var said = lines.First(line => HasNoStart().IsMatch(line.Text));
        return
        [
            new ParsedError
            {
                LanguageId = "swift", Confidence = 90, RawText = said.Text, FirstLineSequence = said.Sequence, ExceptionType = CompileError, Message = NoStart, Frames = [],
            },
        ];
    }

    /// <summary>The warnings, less those of a line that has an error, whose meaning is not known until that is mended.</summary>
    public static IReadOnlyList<ParsedError> ParseWarnings(IReadOnlyList<CapturedLine> lines)
    {
        var refused = Read(lines, "error").Select(error => (error.CulpritFrame?.File, error.CulpritFrame?.Line)).ToHashSet();
        return [.. Read(lines, "warning").Where(warning => !refused.Contains((warning.CulpritFrame?.File, warning.CulpritFrame?.Line)))];
    }

    private static IReadOnlyList<ParsedError> Read(IReadOnlyList<CapturedLine> lines, string severity)
    {
        var found = new List<ParsedError>();
        for (var at = 0; at < lines.Count; at++)
        {
            if (Heading().Match(lines[at].Text) is not { Success: true } heading || heading.Groups["severity"].Value is "note" or "remark") continue;

            var end = at + 1;
            while (end < lines.Count && !OfNoFile().IsMatch(lines[end].Text) && (!Heading().Match(lines[end].Text).Success || Heading().Match(lines[end].Text).Groups["severity"].Value == "note")) end++;

            if (heading.Groups["severity"].Value == severity) found.Add(Message(lines, at, end, heading));
            at = end - 1;
        }

        return found;
    }

    private static ParsedError Message(IReadOnlyList<CapturedLine> lines, int heading, int end, Match match)
    {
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
            LanguageId = "swift",
            Confidence = 90,
            RawText = ParserHelpers.RawTextOf(lines, heading, end),
            FirstLineSequence = lines[heading].Sequence,
            ExceptionType = match.Groups["severity"].Value == "error" ? CompileError : CompileWarning,
            Message = Group().Replace(match.Groups["message"].Value.Trim(), ""),
            Frames = [frame],
            CulpritFrame = frame,
        };
    }

    /// <summary>What the notes under an error say, without their places.</summary>
    internal static IReadOnlyList<string> NotesOf(ParsedError error) =>
        [.. error.RawText.Split('\n').Select(line => Heading().Match(line.TrimEnd('\r'))).Where(said => said.Success && said.Groups["severity"].Value == "note").Select(said => said.Groups["message"].Value)];
}
