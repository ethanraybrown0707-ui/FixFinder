using System.Text.RegularExpressions;
using FixFinder.Core.Execution;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>
/// Reads a Kotlin program's crash. A Kotlin program runs on Java, so its crash is Java's stack trace - but the program's own frames
/// are in .kt files: <c>at MarksKt.average(marks.kt:2)</c>. It is read as Java's is, and called Kotlin's, so the report, the search
/// online and the fixes treat it as a crash of a Kotlin program.
/// </summary>
public sealed partial class KotlinRuntimeParser : IStackTraceParser
{
    private readonly JavaStackTraceParser _jvm = new();

    public string LanguageId => "kotlin";

    public string DisplayName => "Kotlin (JVM stack trace)";

    /// <summary>A frame of a stack trace that names its file: <c>at MarksKt.average(marks.kt:2)</c>, or <c>at java.base/java.lang.Thread.run(Thread.java:1583)</c>.</summary>
    [GeneratedRegex(@"^\s+at\s+(?<symbol>\S+)\([^():]+\.(?<kind>kt|kts|java|scala|groovy)(?::\d+)?\)")]
    private static partial Regex Frame();

    [GeneratedRegex(@"^(?:java\.base/|java\.|javax\.|jdk\.|sun\.|com\.sun\.)")]
    private static partial Regex OfJavaItself();

    /// <summary>java's words when the class Kotlin made of a file has no main: Main method not found in class MarksKt.</summary>
    [GeneratedRegex(@"Main method not found in class (?:\w+\.)*\w*Kt\b")]
    private static partial Regex NoMain();

    /// <summary>
    /// A trace is a Kotlin program's when what started it, the last frame that is not Java's own, is in a .kt file: a Java program can
    /// use libraries written in Kotlin, whose frames stand among its own.
    /// </summary>
    public int Detect(IReadOnlyList<string> lines)
    {
        var started = lines.Select(line => Frame().Match(line)).LastOrDefault(frame => frame.Success && !OfJavaItself().IsMatch(frame.Groups["symbol"].Value));
        return started?.Groups["kind"].Value.StartsWith("kt", StringComparison.Ordinal) == true || lines.Any(line => NoMain().IsMatch(line)) ? Math.Min(100, _jvm.Detect(lines) + 10) : 0;
    }

    public ParsedError? Parse(IReadOnlyList<CapturedLine> lines) => _jvm.Parse(lines) is { } jvm ? AsKotlin(jvm) : null;

    [GeneratedRegex(@"^lateinit property (?<name>\w+) has not been initialized$")]
    private static partial Regex ReadTooSoon();

    /// <summary>
    /// The frames, less the one Kotlin made for reading a lateinit property: it stands at the line that declares the property, and the
    /// line that read it too soon is the one below.
    /// </summary>
    private static IReadOnlyList<ErrorFrame> WithoutTheLateinitItself(ParsedError jvm)
    {
        if (ReadTooSoon().Match(jvm.Message ?? "") is not { Success: true } said) return jvm.Frames;

        var name = said.Groups["name"].Value;
        return [.. jvm.Frames.Where(frame => frame.Symbol?.EndsWith($".get{char.ToUpperInvariant(name[0])}{name[1..]}", StringComparison.Ordinal) != true)];
    }

    private static ParsedError AsKotlin(ParsedError jvm) => new()
    {
        LanguageId = "kotlin",
        Confidence = jvm.Confidence,
        RawText = jvm.RawText,
        FirstLineSequence = jvm.FirstLineSequence,
        ExceptionType = jvm.ExceptionType,
        ErrorCode = jvm.ErrorCode,
        Message = jvm.Message,
        Frames = WithoutTheLateinitItself(jvm),
        CulpritFrame = jvm.CulpritFrame,
        Causes = [.. jvm.Causes.Select(AsKotlin)],
    };
}
