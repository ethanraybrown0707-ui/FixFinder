using System.Text.RegularExpressions;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>
/// Leaves out what the Kotlin compiler says only because of a mistake it has already named. It goes on past a line it cannot read and
/// reports what follows from that as well: ten errors for one loop written as Java writes it, and one more for each later use of a name
/// the broken line was to make.
/// </summary>
/// <remarks>
/// An error is left out only when the compiler's own output shows what it follows from: another error on the same line, which is broken;
/// a name it says is missing that stands on a broken line above; or a choice between functions it could not make after a type went
/// missing. One left out that was a mistake of its own is still there when the program is built again. All of them stay in what the
/// compiler printed, which the report shows as it came.
/// </remarks>
internal static partial class KotlinFollowingErrors
{
    [GeneratedRegex(@"^syntax error: ")]
    private static partial Regex CannotBeRead();

    /// <summary>What says more of a line that cannot be read than the place the reading stopped: a word of another language, or a form of one.</summary>
    [GeneratedRegex(@"^unresolved reference '(?:int|double|float|long|boolean|char|bool|new|switch|case|elif|elsif|elseif|not|let|const)'|^only expressions are allowed here|^an explicit type is required on a value parameter")]
    private static partial Regex SaysMoreThanWhereItStopped();

    [GeneratedRegex(@"^syntax error: Expecting a top level declaration")]
    private static partial Regex OutsideEverything();

    [GeneratedRegex(@"^overload resolution ambiguity between candidates")]
    private static partial Regex CouldNotChoose();

    [GeneratedRegex(@"^(?:unresolved reference|no value passed for parameter) '(?<name>\w+)'")]
    private static partial Regex MissingName();

    [GeneratedRegex(@"^\s*import\s+(?:[\w`]+\.)*`?(?<last>\w+)`?(?:\s+as\s+(?<called>\w+))?\s*$")]
    private static partial Regex BringsIn();

    /// <summary>Two said of one mistake on the same line, and which of them says what is wrong: "(first) says less than (second)".</summary>
    private static readonly (Regex SaysLess, Regex SaysWhy)[] OnOneLine =
    [
        (new(@"^no value passed for parameter '"), new(@"^no parameter with name '")),
        (new(@"^variable expected"), new(@"^expression '.+' cannot be invoked as a function")),
        (new(@"^argument type mismatch"), new(@"^none of the following candidates is applicable")),
        (new(@"^(?:argument type mismatch|cannot infer type for)"), new(@"^unresolved reference 'it'")),
        (new(@"^return type mismatch"), new(@"^'return' is prohibited here")),
        (new(@"^'val' cannot be reassigned|^variable expected|^(?:assignment|condition) type mismatch"), new(@"^only expressions are allowed in this context")),
        (new(@"^array literals outside of annotations are unsupported"), new(@"^the feature ""collection literals""")),
    ];

    public static IReadOnlyList<ParsedError> LeftOut(IReadOnlyList<ParsedError> errors)
    {
        if (errors.Count < 2) return errors;

        var kept = new List<ParsedError>();
        var broken = new List<(string? File, string Code)>();
        foreach (var line in errors.GroupBy(error => (error.CulpritFrame?.File, error.CulpritFrame?.Line)))
        {
            var said = line.ToList();
            var isBroken = said.Any(error => CannotBeRead().IsMatch(error.Message ?? ""));

            // The line's own error first, so that one which only follows from a broken line above is not kept as this line's.
            var own = said.Where(error => !Follows(error, kept, broken)).ToList();
            if (own.Count > 0) kept.AddRange(isBroken ? [TheOneSaid(own)] : own.Where(error => !SaysLess(error, own)));
            if (isBroken) broken.Add((line.Key.File, CodeOf(said[0])));
        }

        return [.. WithoutTheFirstOfAPair(kept)];
    }

    private static ParsedError TheOneSaid(IReadOnlyList<ParsedError> own) =>
        own.FirstOrDefault(error => SaysMoreThanWhereItStopped().IsMatch(error.Message ?? "")) ?? own.FirstOrDefault(error => CannotBeRead().IsMatch(error.Message ?? "")) ?? own[0];

    private static bool SaysLess(ParsedError error, IReadOnlyList<ParsedError> own) =>
        OnOneLine.Any(pair => pair.SaysLess.IsMatch(error.Message ?? "") && own.Any(other => pair.SaysWhy.IsMatch(other.Message ?? "")));

    private static bool Follows(ParsedError error, IReadOnlyList<ParsedError> kept, IReadOnlyList<(string? File, string Code)> broken)
    {
        var message = error.Message ?? "";
        var file = error.CulpritFrame?.File;
        if (OutsideEverything().IsMatch(message) && kept.Any(other => other.CulpritFrame?.File == file && OutsideEverything().IsMatch(other.Message ?? ""))) return true;
        if (CouldNotChoose().IsMatch(message) && kept.Any(other => other.CulpritFrame?.File == file)) return true;
        if (MissingName().Match(message) is not { Success: true } missing) return false;

        if (broken.Any(line => line.File == file && Names(line.Code, missing.Groups["name"].Value))) return true;

        // sqrt(9.0), where the line that was to bring sqrt in could not: it was said of that line already.
        if (kept.Any(other => other.CulpritFrame?.File == file && BroughtInBy(CodeOf(other)) == missing.Groups["name"].Value)) return true;

        // of.size, where of is made with a type Kotlin does not know: it was said of the type already.
        return OwnerOf(error) is { } owner && kept.Any(other => other.CulpritFrame?.File == file && MissingName().IsMatch(other.Message ?? "") && Names(CodeOf(other), owner));
    }

    /// <summary>The name a line brings in: sqrt, for import kotlin.math.sqrt. Null for a line that is no import, or that brings in everything.</summary>
    private static string? BroughtInBy(string line) =>
        BringsIn().Match(line) is { Success: true } import ? import.Groups[import.Groups["called"].Success ? "called" : "last"].Value : null;

    /// <summary>The name a missing part was asked of - of, in of.size - when the compiler does not say what type that is.</summary>
    private static string? OwnerOf(ParsedError error)
    {
        if ((error.Message ?? "").Contains("on receiver of type", StringComparison.Ordinal) || error.CulpritFrame?.Column is not { } column) return null;
        if (CodeOf(error).TrimStart().StartsWith("import ", StringComparison.Ordinal)) return null;

        var code = CodeOf(error);
        return column - 1 <= code.Length && Regex.Match(code[..(column - 1)], @"(?<owner>\w+)\??\.$") is { Success: true } asked ? asked.Groups["owner"].Value : null;
    }

    private static bool Names(string code, string name) => Regex.IsMatch(code, $@"(?<!\w){Regex.Escape(name)}(?!\w)");

    /// <summary>The line of the program the compiler repeated over its carets.</summary>
    private static string CodeOf(ParsedError error)
    {
        var lines = error.RawText.ReplaceLineEndings("\n").Split('\n');
        var carets = Array.FindIndex(lines, line => line.TrimEnd().EndsWith('^') && line.Trim().All(mark => mark == '^'));
        return carets > 0 ? lines[carets - 1] : "";
    }

    /// <summary>Two of one name are said at each of them. The second is the one to change, so the first is left out.</summary>
    private static IEnumerable<ParsedError> WithoutTheFirstOfAPair(IReadOnlyList<ParsedError> kept)
    {
        for (var at = 0; at < kept.Count; at++)
        {
            var message = kept[at].Message ?? "";
            if (message.StartsWith("conflicting ", StringComparison.Ordinal) && kept.Skip(at + 1).Any(other => other.Message == message && other.CulpritFrame?.File == kept[at].CulpritFrame?.File)) continue;
            yield return kept[at];
        }
    }
}
