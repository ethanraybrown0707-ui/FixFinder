using System.Text.RegularExpressions;
using FixFinder.Core.Parsing;
using FixFinder.Core.Parsing.Parsers;

namespace FixFinder.Core.Execution;

/// <summary>
/// Finds the line of a Swift crash that Swift prints no line for: a cast that could not be made, and an error nothing caught at the top of
/// main.swift. The line is named only when one line of the program, and no other, could have stopped it that way.
/// </summary>
public static partial class SwiftCrashPlace
{
    /// <summary>The list of the files a program was built from, one to a line, which the build leaves beside the program.</summary>
    public const string FilesBuilt = "swift-files.txt";

    [GeneratedRegex(@"to '(?<type>[^']+)'$")]
    private static partial Regex CastTo();

    [GeneratedRegex(@"\bas!\s*(?<type>[\w.]+)?")]
    private static partial Regex ForcedCast();

    /// <summary>A try that passes its error on, which try? and try! do not.</summary>
    [GeneratedRegex(@"\btry\b(?![?!])")]
    private static partial Regex PassedOn();

    public static ParsedError Located(ParsedError error, TargetSpec run)
    {
        var files = FilesOf(run);
        if (error.Frames.Any(frame => frame.File is { } named && !Path.IsPathRooted(named))) return WithFrames(error, [.. error.Frames.Select(frame => InTheProgram(frame, files, run.WorkingDirectory))]);
        if (error is not { LanguageId: "swift", Message: { } message } || error.Frames.Any(frame => frame.File is not null) || LinesAsked(error.ExceptionType, message) is not { } asked) return error;

        var places = files.SelectMany(file => asked(file).Select(line => (File: file, Line: line))).Take(2).ToList();
        if (places is not [var (file, number)]) return error;

        return WithFrames(error, [new ErrorFrame { Order = 0, File = file, Line = number, RawLine = error.RawText.Split('\n')[0].TrimEnd('\r'), Origin = FrameOrigin.Unknown }, .. error.Frames]);
    }

    /// <summary>A call whose file Swift names from the folder the program was built in - Sources\Rules\Rules.swift - with the whole of its path, when it is a file of the program.</summary>
    private static ErrorFrame InTheProgram(ErrorFrame frame, IReadOnlyList<string> files, string? builtIn)
    {
        if (frame.File is not { } named || Path.IsPathRooted(named) || builtIn is null) return frame;

        var whole = Path.GetFullPath(Path.Combine(builtIn, named));
        return !files.Contains(whole, StringComparer.OrdinalIgnoreCase) ? frame : new ErrorFrame
        {
            Order = frame.Order, Symbol = frame.Symbol, File = whole, Line = frame.Line, Column = frame.Column, Module = frame.Module, Origin = FrameOrigin.FirstParty, RawLine = frame.RawLine,
        };
    }

    private static ParsedError WithFrames(ParsedError error, IReadOnlyList<ErrorFrame> frames) =>
        new()
        {
            LanguageId = error.LanguageId,
            Confidence = error.Confidence,
            RawText = error.RawText,
            FirstLineSequence = error.FirstLineSequence,
            ExceptionType = error.ExceptionType,
            Message = error.Message,
            Frames = frames,
        };

    /// <summary>What finds the lines of a file, counted from 1, that could stop a program this way; or null for a crash that is not one of these.</summary>
    private static Func<string, IEnumerable<int>>? LinesAsked(string? kind, string message)
    {
        if (kind == SwiftRuntimeParser.CannotCast && CastTo().Match(message) is { Success: true } cast)
        {
            // Swift.Int, or program.Dog: the code may name it with its module or without. [Int] is written in ways of its own.
            var type = cast.Groups["type"].Value.Split('.')[^1];
            return file => Lines(file).Where(line => ForcedCast().Matches(line.Code).Any(forced => !forced.Groups["type"].Success || !Regex.IsMatch(type, @"^\w+$") || forced.Groups["type"].Value.Split('.')[^1] == type)).Select(line => line.Number);
        }

        return message.StartsWith("Error raised at top level", StringComparison.Ordinal) ? file => Lines(file).Where(line => line.Depth == 0 && PassedOn().IsMatch(line.Code)).Select(line => line.Number) : null;
    }

    /// <summary>The lines of a file without its text and comments, and how many { are open where each starts.</summary>
    private static IEnumerable<(int Number, string Code, int Depth)> Lines(string file)
    {
        var (number, depth) = (0, 0);
        foreach (var line in SwiftProgram.Masked(SwiftProgram.TextOf(file)).Split('\n'))
        {
            yield return (++number, line, depth);
            depth += line.Count(letter => letter == '{') - line.Count(letter => letter == '}');
        }
    }

    private static IReadOnlyList<string> FilesOf(TargetSpec run)
    {
        try
        {
            return Path.GetDirectoryName(run.ExecutablePath) is { } folder && Path.Combine(folder, FilesBuilt) is var list && File.Exists(list) ? File.ReadAllLines(list) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
