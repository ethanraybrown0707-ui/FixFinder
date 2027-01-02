using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FixFinder.Core.Parsing;

namespace FixFinder.Core.Execution;

/// <summary>
/// Gives each line of a Kotlin crash the place it was written. The code of an inline function - first, forEach, or one of the
/// program's own - is copied into whatever calls it, and Java's trace numbers those copies from past the end of the file:
/// <c>marks.kt:23</c> of a file of 17 lines. The class Kotlin built keeps a map of them, in the form Java's own notes for tools give
/// (JSR 45), which says both where a copied line was written and which line of the program called for it.
/// </summary>
public static partial class KotlinInlined
{
    [GeneratedRegex(@"-cp ""(?<all>[^""]+)")]
    private static partial Regex ClassPath();

    [GeneratedRegex(@"^""?@(?<file>[^""]+)""?$")]
    private static partial Regex ArgumentsFile();

    [GeneratedRegex(@"^\+ (?<id>\d+) (?<name>.+)\n(?<path>.+)$", RegexOptions.Multiline)]
    private static partial Regex FileNamed();

    /// <summary>4#2,4:18 - four lines from 18 on are line 4 and those after it of file 2 - and 12#1:18,4, where all four are line 12 of file 1.</summary>
    [GeneratedRegex(@"^(?<line>\d+)(?:#(?<file>\d+))?(?:,(?<count>\d+))?:(?<numbered>\d+)(?:,(?<each>\d+))?$", RegexOptions.Multiline)]
    private static partial Regex Mapped();

    /// <summary>One line of the map: so many lines from one the trace names, and the file and line they stand for.</summary>
    private sealed record Range(int NumberedFrom, int Lines, int File, int Line, bool AllOne)
    {
        public int? Of(int numbered) => numbered < NumberedFrom || numbered >= NumberedFrom + Lines ? null : AllOne ? Line : Line + numbered - NumberedFrom;
    }

    /// <summary>What a class says of its lines: the files they were written in, where each was written, and which line called for the copied ones.</summary>
    private sealed record Map(IReadOnlyDictionary<int, (string Name, string Path)> Files, IReadOnlyList<Range> Written, IReadOnlyList<Range> CalledFrom);

    /// <summary>The error with each of its lines put where it was written, from the classes the run used.</summary>
    public static ParsedError Placed(ParsedError error, TargetSpec run)
    {
        if (ClassesOf(run) is not { } classes) return error;

        var maps = new Dictionary<string, Map?>(StringComparer.Ordinal);
        return Placed(error, frame =>
        {
            if (frame.Symbol is not { } symbol || symbol.LastIndexOf('.') is not (> 0 and var end)) return null;

            var name = symbol[..end];
            if (!maps.TryGetValue(name, out var map)) maps[name] = map = MapIn(Path.Combine(classes, name.Replace('.', Path.DirectorySeparatorChar) + ".class"));
            return map;
        });
    }

    private static ParsedError Placed(ParsedError error, Func<ErrorFrame, Map?> mapOf)
    {
        var frames = new List<ErrorFrame>();
        foreach (var frame in error.Frames) frames.AddRange(Placed(frame, mapOf(frame), frames.Count));

        return new ParsedError
        {
            LanguageId = error.LanguageId,
            Confidence = error.Confidence,
            RawText = error.RawText,
            FirstLineSequence = error.FirstLineSequence,
            ExceptionType = error.ExceptionType,
            ErrorCode = error.ErrorCode,
            Message = error.Message,
            Frames = frames,
            Causes = [.. error.Causes.Select(cause => Placed(cause, mapOf))],
        };
    }

    private static IEnumerable<ErrorFrame> Placed(ErrorFrame frame, Map? map, int order)
    {
        ErrorFrame At(string? symbol, string? file, int? line, int place) =>
            new() { Order = place, Symbol = symbol, File = file, Line = line, Column = frame.Column, Module = frame.Module, Origin = frame.Origin, RawLine = frame.RawLine };

        var called = map is null || frame.Line is not { } numbered ? null : map.CalledFrom.Select(range => range.Of(numbered)).FirstOrDefault(line => line is not null);
        if (called is null || map is null || frame.Line is not { } copied)
        {
            yield return At(frame.Symbol, frame.File, frame.Line, order);
            yield break;
        }

        // The function's own line, when the program wrote it: one of Kotlin's library is not in any file a reader has.
        if (map.Written.FirstOrDefault(range => range.Of(copied) is not null) is { } written && map.Files.TryGetValue(written.File, out var file) &&
            !file.Path.StartsWith("kotlin/", StringComparison.Ordinal))
            yield return At(file.Path.Replace('/', '.'), file.Name, written.Of(copied), order++);

        yield return At(frame.Symbol, frame.File, called, order);
    }

    /// <summary>The folder the classes of the program itself are in: the first the run's java was given.</summary>
    private static string? ClassesOf(TargetSpec run)
    {
        var arguments = run.Arguments;
        try
        {
            if (ArgumentsFile().Match(arguments) is { Success: true } kept) arguments = File.ReadAllText(kept.Groups["file"].Value).Replace("\\\\", "\\", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return ClassPath().Match(arguments) is { Success: true } path ? path.Groups["all"].Value.Split(Path.PathSeparator)[0] : null;
    }

    /// <summary>The map a class holds, read from where it starts in the class's file to its end mark; none, when Kotlin gave the class none.</summary>
    private static Map? MapIn(string classFile)
    {
        try
        {
            if (!File.Exists(classFile)) return null;

            var held = Encoding.UTF8.GetString(File.ReadAllBytes(classFile));
            var from = held.LastIndexOf("SMAP\n", StringComparison.Ordinal);
            var to = from < 0 ? -1 : held.IndexOf("\n*E", from, StringComparison.Ordinal);
            return to < 0 ? null : Read(held[from..to]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Map? Read(string text)
    {
        var parts = text.Split("\n*S ");
        if (parts.FirstOrDefault(part => part.StartsWith("Kotlin\n", StringComparison.Ordinal)) is not { } written ||
            parts.FirstOrDefault(part => part.StartsWith("KotlinDebug\n", StringComparison.Ordinal)) is not { } calls)
            return null;

        var files = FileNamed().Matches(written).ToDictionary(file => Number(file.Groups["id"]), file => (file.Groups["name"].Value, file.Groups["path"].Value));
        return new Map(files, Ranges(written), Ranges(calls));
    }

    private static List<Range> Ranges(string part)
    {
        var found = new List<Range>();
        var file = 1;
        foreach (Match line in Mapped().Matches(part[Math.Max(0, part.IndexOf("\n*L\n", StringComparison.Ordinal))..]))
        {
            // A line that names no file is of the one before's.
            if (line.Groups["file"].Success) file = Number(line.Groups["file"]);

            var each = line.Groups["each"].Success ? Number(line.Groups["each"]) : 1;
            var count = line.Groups["count"].Success ? Number(line.Groups["count"]) : 1;
            found.Add(new Range(Number(line.Groups["numbered"]), count * each, file, Number(line.Groups["line"]), AllOne: each > 1 && count == 1));
        }

        return found;
    }

    private static int Number(Group digits) => int.Parse(digits.Value, CultureInfo.InvariantCulture);
}
