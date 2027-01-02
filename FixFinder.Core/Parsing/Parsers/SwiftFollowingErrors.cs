using System.Text.RegularExpressions;

namespace FixFinder.Core.Parsing.Parsers;

/// <summary>
/// Leaves out the errors swiftc reports only because of another. It goes on past a line it cannot read and checks what it made of it, so
/// one missing word is reported several times over: the names on that line, and every later use of what the line was to make.
/// </summary>
internal static partial class SwiftFollowingErrors
{
    /// <summary>What swiftc says of code it cannot read, rather than of what the code means.</summary>
    [GeneratedRegex(@"^(?:expected |consecutive statements on a line|unterminated |unnamed parameters must|extraneous '|C-style for|'case' label |single-quoted string|unexpected |keyword '|found an unexpected)")]
    private static partial Regex IsUnreadable();

    /// <summary>A function's heading with the word func left out, which swiftc takes for a call: <c>greet(name: String) {</c>.</summary>
    [GeneratedRegex(@"^\s*\w+\s*\((?:\s*(?:\w+\s+)?\w+\s*:\s*[\[\]\w:?. ]+,?)+\)\s*(?:throws\s*)?(?:->\s*[^{]+)?\{\s*$")]
    private static partial Regex HeadingWithoutFunc();

    [GeneratedRegex(@"^cannot find (?:type )?'(?<name>[^']+)' in scope")]
    private static partial Regex NotFound();

    [GeneratedRegex(@"^class '(?<name>[^']+)' has no initializers")]
    private static partial Regex HasNoInitializers();

    [GeneratedRegex(@"^'(?<name>[^']+)' cannot be constructed because it has no accessible initializers")]
    private static partial Regex CannotBeMade();

    /// <summary>A name with no value yet, used: each use of it is reported.</summary>
    [GeneratedRegex(@"^(?:variable|constant) '(?<name>[^']+)' (?:used|passed by reference|captured by a closure|captured by a defer block|used in function argument) before being initialized")]
    private static partial Regex NotGivenAValue();

    /// <summary>A part of a class given its value after super.init, which is then said to have one already.</summary>
    [GeneratedRegex(@"^property '(?<part>self\.\w+)' not initialized at super\.init call")]
    private static partial Regex GivenTooLate();

    /// <summary>Whether an error is of code swiftc cannot read, so that what the rest of the program means is not known yet.</summary>
    public static bool CannotBeRead(ParsedError error) => IsUnreadable().IsMatch(error.Message ?? "");

    public static IReadOnlyList<ParsedError> LeftOut(IReadOnlyList<ParsedError> errors)
    {
        var unreadable = errors.Where(error => CannotBeRead(error) || NotFound().IsMatch(error.Message ?? "") && HeadingWithoutFunc().IsMatch(LineOf(error))).ToList();
        var notMade = errors.Select(error => HasNoInitializers().Match(error.Message ?? "")).Where(said => said.Success).Select(said => said.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        var tooLate = errors.Select(error => GivenTooLate().Match(error.Message ?? "")).Where(said => said.Success).Select(said => $"immutable value '{said.Groups["part"].Value}' may only be initialized once").ToHashSet(StringComparer.Ordinal);
        var (missing, notGiven) = (new HashSet<(string? File, string Name)>(), new HashSet<(string? File, string Name)>());

        return [.. errors.Where(error => !FollowsFromAnother(error))];

        bool FollowsFromAnother(ParsedError error)
        {
            var message = error.Message ?? "";

            // Of two on one unreadable line the first is the mistake, and what the line means cannot be told until it is mended.
            if (unreadable.Exists(other => other != error && IsSameLine(other, error) && (!unreadable.Contains(error) || errors.IndexOf(other) < errors.IndexOf(error)))) return true;
            if (message == "circular reference" && errors.Any(other => other != error && IsSameLine(other, error))) return true;
            if (CannotBeMade().Match(message) is { Success: true } made && notMade.Contains(made.Groups["name"].Value)) return true;

            if (tooLate.Contains(message)) return true;
            if (NotGivenAValue().Match(message) is { Success: true } unset) return !notGiven.Add((error.CulpritFrame?.File, unset.Groups["name"].Value));

            if (NotFound().Match(message) is not { Success: true } notFound) return false;

            // The line that was to make the name is the one that cannot be read; and a name missing once is missing everywhere.
            var name = notFound.Groups["name"].Value;
            return unreadable.Exists(other => IsSameFile(other, error) && other.CulpritFrame?.Line < error.CulpritFrame?.Line && Names(LineOf(other), name)) ||
                !missing.Add((error.CulpritFrame?.File, name));
        }
    }

    private static int IndexOf(this IReadOnlyList<ParsedError> errors, ParsedError error)
    {
        for (var index = 0; index < errors.Count; index++)
            if (ReferenceEquals(errors[index], error)) return index;

        return -1;
    }

    private static bool IsSameFile(ParsedError one, ParsedError other) => one.CulpritFrame?.File == other.CulpritFrame?.File;

    private static bool IsSameLine(ParsedError one, ParsedError other) => IsSameFile(one, other) && one.CulpritFrame?.Line == other.CulpritFrame?.Line;

    /// <summary>The line of the program an error shows, which stands under what it says.</summary>
    private static string LineOf(ParsedError error) => error.RawText.Split('\n').Skip(1).FirstOrDefault(line => line.Trim().Length > 0) ?? "";

    private static bool Names(string line, string name) => Regex.IsMatch(line, $@"(?<!\w){Regex.Escape(name)}(?!\w)");
}
