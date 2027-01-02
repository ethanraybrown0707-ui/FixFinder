using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>Reads what a Swift program prints when it stops itself, and the calls Swift lists under that.</summary>
/// <remarks>
/// <para>
/// A check of Swift's own names a line of Swift's library - <c>Swift/ContiguousArrayBuffer.swift:695: Fatal error: Index out of range</c>
/// - so where the program was is read from the calls under <c>Thread 0 crashed:</c>. A whole number that no longer fits has no line of its
/// own to say so, only <c>*** Swift runtime failure: arithmetic overflow ***</c> above those calls.
/// </para>
/// <para>
/// A few things stop a program with no list of calls: a cast that cannot be made, and a value used after it was let go.
/// </para>
/// </remarks>
public sealed partial class SwiftRuntimeParser : IStackTraceParser
{
    public string LanguageId => "swift";

    public string DisplayName => "Swift";

    public const string FatalError = "Fatal error", RuntimeFailure = "Swift runtime failure", StackOverflow = "Stack overflow", CannotCast = "Could not cast", AccessConflict = "Fatal access conflict";

    [GeneratedRegex(@"^(?:(?<module>\w+)/)?(?<file>[^:/\\]+\.swift):(?<line>\d+): (?<kind>Fatal error|Precondition failed|Assertion failed)(?:: (?<message>.*))?$")]
    private static partial Regex Checked();

    [GeneratedRegex(@"^Fatal error: (?<message>Attempted to (?:read|retain) an unowned reference but .*)$")]
    private static partial Regex Gone();

    [GeneratedRegex(@"^Could not cast value of type '(?<from>[^']+)' \([^)]*\) to '(?<to>[^']+)' \([^)]*\)\.$")]
    private static partial Regex Cast();

    [GeneratedRegex(@"^Simultaneous accesses to 0x[0-9a-fA-F]+, but modification requires exclusive access\.$")]
    private static partial Regex Conflict();

    [GeneratedRegex(@"^\*\*\* (?:(?<runtime>Swift runtime failure): (?<message>.+?)|Program crashed: (?<crash>.+?) at 0x[0-9a-fA-F]+) \*\*\*$")]
    private static partial Regex Crashed();

    [GeneratedRegex(@"^Thread \d+(?: ""[^""]*"")? crashed:$")]
    private static partial Regex CrashedThread();

    /// <summary>A call: its number, its name, the program or library it is in, and its line where that is known.</summary>
    [GeneratedRegex(@"^\s*\d+\s+(?:\[[^\]]+\]\s*)*0x[0-9a-fA-F]+\s+(?<symbol>.+?)(?: \+ \d+)? in (?<module>\S+)(?: at (?<file>.+?\.swift):(?<line>\d+)(?::(?<column>\d+))?| at .*)?$")]
    private static partial Regex Call();

    [GeneratedRegex(@"\b(?:0x)?[0-9A-Fa-f]{12,16}\b")]
    private static partial Regex Address();

    /// <summary>A program that fell over on an address of its own, which in Swift happens only in code marked unsafe or in C's.</summary>
    private const string Crash = "crash";

    public int Detect(IReadOnlyList<string> lines) =>
        lines.Any(line => Checked().IsMatch(line) || Cast().IsMatch(line) || Gone().IsMatch(line) || Conflict().IsMatch(line)) ? 95
        : lines.Any(line => Crashed().Match(line) is { Success: true } said && (said.Groups["runtime"].Success || said.Groups["crash"].Value != "Illegal instruction")) ? 90
        : 0;

    public ParsedError? Parse(IReadOnlyList<CapturedLine> lines)
    {
        for (var at = lines.Count - 1; at >= 0; at--)
        {
            if (Said(lines[at].Text) is not { } said) continue;

            // What is printed on the other stream meanwhile is the program's own.
            var report = lines.Skip(at).Where(line => line.Stream == lines[at].Stream).ToList();
            var calls = CallsIn(report, out var length);
            IReadOnlyList<ErrorFrame> frames = calls.Exists(call => call.File is not null) ? calls : said.Own is { } own ? [own, .. calls] : calls;

            return new ParsedError
            {
                LanguageId = LanguageId,
                Confidence = frames.Count > 0 ? 95 : 85,
                RawText = ParserHelpers.RawTextOf(report, 0, Math.Max(1, length)),
                FirstLineSequence = lines[at].Sequence,
                ExceptionType = said.Kind,
                Message = said.Message,
                Frames = frames,
            };
        }

        return null;
    }

    private static (string Kind, string? Message, ErrorFrame? Own)? Said(string line)
    {
        if (Checked().Match(line) is { Success: true } check)
        {
            var isSwifts = check.Groups["module"].Value is "Swift" or "Foundation" or "FoundationEssentials" or "Dispatch" or "_Concurrency";
            var own = isSwifts ? null : new ErrorFrame { Order = 0, File = check.Groups["file"].Value, Line = int.Parse(check.Groups["line"].Value), RawLine = line };
            return (check.Groups["kind"].Value, check.Groups["message"] is { Success: true, Value.Length: > 0 } message ? message.Value : null, own);
        }

        if (Gone().Match(line) is { Success: true } gone) return (FatalError, Address().Replace(gone.Groups["message"].Value, "").Replace("  ", " "), null);
        if (Cast().Match(line) is { Success: true } cast) return (CannotCast, $"a value of type '{cast.Groups["from"].Value}' to '{cast.Groups["to"].Value}'", null);
        if (Conflict().IsMatch(line)) return (AccessConflict, "a value was read or changed while something else was changing it", null);

        // An illegal instruction is how a check stops the program, and the check has said why above it.
        if (Crashed().Match(line) is not { Success: true } crashed || crashed.Groups["crash"].Value == "Illegal instruction") return null;
        if (crashed.Groups["runtime"].Success) return (RuntimeFailure, crashed.Groups["message"].Value, null);
        return crashed.Groups["crash"].Value == StackOverflow ? (StackOverflow, "the calls used up the stack", null) : (Crash, crashed.Groups["crash"].Value, null);
    }

    private static List<ErrorFrame> CallsIn(IReadOnlyList<CapturedLine> report, out int length)
    {
        var calls = new List<ErrorFrame>();
        length = 1;

        var start = Enumerable.Range(0, report.Count).FirstOrDefault(at => CrashedThread().IsMatch(report[at].Text), -1);
        if (start < 0) return calls;

        for (var at = start + 1; at < report.Count; at++)
        {
            var text = report[at].Text;
            if (Call().Match(text) is not { Success: true } call)
            {
                if (text.Trim() is "" or "...") continue;
                break;
            }

            length = at + 1;

            // A stack that is used up is used up at the start of a function, before its first line: the call that led there is the next.
            if (calls.Count == 0 && call.Groups["line"].Success && !call.Groups["column"].Success) continue;

            var file = call.Groups["file"].Success ? ParserHelpers.CleanFilePath(call.Groups["file"].Value) : null;
            calls.Add(new ErrorFrame
            {
                Order = calls.Count,
                Symbol = call.Groups["symbol"].Value,
                File = file,
                Line = call.Groups["line"].Success ? int.Parse(call.Groups["line"].Value) : null,
                Column = call.Groups["column"].Success ? int.Parse(call.Groups["column"].Value) : null,
                Module = call.Groups["module"].Value,
                Origin = file is null ? FrameOrigin.Runtime : FrameOrigin.Unknown,
                RawLine = text,
            });
        }

        return calls;
    }
}
