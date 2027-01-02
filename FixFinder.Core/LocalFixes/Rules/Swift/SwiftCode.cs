using System.Text.RegularExpressions;
using FixFinder.Core.Execution;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>What the Swift rules share: what Swift said, and the place in a line it was said of.</summary>
internal static partial class SwiftCode
{
    /// <summary>The place an error is of.</summary>
    /// <param name="Start">Where in the line it is, counted from 0.</param>
    public sealed record Place(SourceFile Source, int Number, string Line, int Start)
    {
        /// <summary>The whole file with its text and comments replaced by spaces.</summary>
        public IReadOnlyList<string> Code { get; } = CodeText.MaskAll(Source.Lines, Syntax.Swift);

        public string Masked => Code[Number - 1];

        /// <summary>The line with a part of it written another way.</summary>
        public string With(int start, int length, string written) => Line[..start] + written + Line[(start + length)..];

        /// <summary>The name that starts at the place, or nothing when none does.</summary>
        public string Name => Leading().Match(Masked[Start..]).Value;

        /// <summary>The value that starts at the place: a name, a number, a text or something in brackets, with what is asked of it.</summary>
        public (int Start, int End) Value => (Start, KotlinCode.EndOfValue(Masked, Start));
    }

    [GeneratedRegex(@"^\w+")]
    private static partial Regex Leading();

    /// <summary>What a Swift compile error says, when it matches.</summary>
    public static Match? Said(LocalFixContext context, Regex message) =>
        context.Error is { LanguageId: "swift", ExceptionType: SwiftCompileParser.CompileError } error && message.Match(error.Message ?? "") is { Success: true } match ? match : null;

    /// <summary>Whether a Swift program stopped with a message that starts like one of these.</summary>
    public static bool StoppedWith(LocalFixContext context, params string[] messages) =>
        context.Error is { LanguageId: "swift" } error && error.ExceptionType is not (SwiftCompileParser.CompileError or SwiftCompileParser.CompileWarning) &&
        messages.Any(message => (error.Message ?? "").StartsWith(message, StringComparison.Ordinal));

    /// <summary>The place in a Swift file the error is of, or null when there is none that can be read.</summary>
    public static Place? Where(LocalFixContext context)
    {
        if (context.Frame is not { Line: { } number } frame || context.Read(frame.File) is not { } source) return null;
        if (!SwiftProgram.IsSwift(source.Path) || source.Line(number) is not { } line) return null;

        return new Place(source, number, line, SuggestedEdits.OffsetIn(line, frame.Column ?? 1, ColumnsOf.Bytes) ?? line.Length);
    }

    /// <summary>The heading of a function: its name, what it takes, and what comes after that.</summary>
    [GeneratedRegex(@"^\s*(?:@\w+\s+)*(?:(?:private|fileprivate|public|internal|open|final|static|class|override|mutating|nonisolated)\s+)*func\s+(?<name>\w+)\s*(?:<[^>]*>\s*)?(?<parameters>\((?:[^()]|\([^()]*\))*\))(?<after>.*)$")]
    public static partial Regex FunctionHeading();

    /// <summary>The line, counted from 0, of the heading of the function another line is in.</summary>
    public static int? HeadingAbove(Place at)
    {
        for (var index = at.Number - 1; index >= 0; index--)
            if (FunctionHeading().IsMatch(at.Code[index])) return index;

        return null;
    }

    /// <summary>How far in the lines of a block stand from its heading, in this file.</summary>
    public static string Step(SourceFile source) => Logic.BraceBlocks.IndentStep(source.Lines);
}

/// <summary>
/// One rule of Swift's: the compiler's own words, and the change to make where it said them. Each is offered only once a copy of the
/// program with it builds.
/// </summary>
internal sealed class SwiftRule(string id, Regex said, Func<Match, SwiftCode.Place, SwiftRule.Change?> change) : ILocalFixRule
{
    /// <summary>What to do about it: lines written another way, or - when none are taken away - put in before one.</summary>
    /// <param name="Written">The lines as they should be, parted by line ends.</param>
    /// <param name="Number">The line the change starts at, or null for the one the compiler named.</param>
    /// <param name="Replaces">How many lines it takes the place of.</param>
    public sealed record Change(string Title, string Why, string Written, int? Number = null, int Replaces = 1, bool OnlyStops = false);

    public string Id => id;

    public LocalFix? Propose(LocalFixContext context)
    {
        if (SwiftCode.Said(context, said) is not { } message || SwiftCode.Where(context) is not { } place || change(message, place) is not { } made) return null;

        var number = made.Number ?? place.Number;
        var written = made.Written.Split('\n');
        if (written.SequenceEqual(place.Source.Lines.Skip(number - 1).Take(made.Replaces))) return null;

        return new LocalFix
        {
            RuleId = id, Title = made.Title, Explanation = made.Why, File = place.Source.Path, StartLine = number, RemoveCount = made.Replaces, NewLines = written, OnlyStopsTheFailure = made.OnlyStops,
        };
    }
}
