using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Benchmarking.GroundTruth;

/// <summary>
/// One change to a correct program: the operator changed, on which line, and the program it makes. It is a mistake for the
/// benchmark only once running it shows a difference - <see cref="Runner.MutantRuns"/> decides that.
/// </summary>
/// <param name="Program">The name the changed program is checked under: stats__m2.py.</param>
/// <param name="FromFile">The correct program it was made from, from the dataset's folder.</param>
public sealed record Mutant(string Program, string FromFile, int Line, string Operator, string Before, string After, IReadOnlyList<string> Lines);

/// <summary>
/// Makes changes to correct Python and JavaScript programs one operator at a time - a boundary moved, a comparison turned
/// round, a sign flipped, a constant one out - in the code only, never in a string or a comment, picked by a seeded order so
/// the same seed makes the same changes on every computer.
/// </summary>
public static partial class MutationGenerator
{
    /// <summary>The operators a change may make: what it looks for in the code, what it writes instead, and its name.</summary>
    private static readonly (Regex Pattern, Func<Match, string> Replacement, string Name, bool PythonOnly, bool ScriptOnly)[] Operators =
    [
        (LessThan(), _ => "<=", "boundary: < to <=", false, false),
        (LessOrEqual(), _ => "<", "boundary: <= to <", false, false),
        (GreaterThan(), _ => ">=", "boundary: > to >=", false, false),
        (GreaterOrEqual(), _ => ">", "boundary: >= to >", false, false),
        (Equal(), match => match.Value == "===" ? "!==" : "!=", "comparison: == to !=", false, false),
        (NotEqual(), match => match.Value == "!==" ? "===" : "==", "comparison: != to ==", false, false),
        (Plus(), _ => "-", "arithmetic: + to -", false, false),
        (Minus(), _ => "+", "arithmetic: - to +", false, false),
        (PythonAnd(), _ => "or", "logic: and to or", true, false),
        (PythonOr(), _ => "and", "logic: or to and", true, false),
        (ScriptAnd(), _ => "||", "logic: && to ||", false, true),
        (ScriptOr(), _ => "&&", "logic: || to &&", false, true),
        (OperandInteger(), match => (long.Parse(match.Value) + 1).ToString(), "constant: n to n + 1", false, false),
    ];

    /// <summary>
    /// Up to <paramref name="most"/> changes to the program, at most one a line, in the seeded order; more than will be kept
    /// are asked for by the caller, as a change that prints the same as the program is not a mistake and is let go.
    /// </summary>
    public static IReadOnlyList<Mutant> Of(string relativeFile, IReadOnlyList<string> lines, int most, int seed)
    {
        var extension = Path.GetExtension(relativeFile).ToLowerInvariant();
        var python = extension is ".py";
        if (!python && extension is not (".js" or ".mjs" or ".cjs")) return [];

        var masked = CodeText.MaskAll(lines, python ? Syntax.Python : Syntax.CLike);
        var places = new List<(int Line, int Start, int Length, string Replacement, string Name)>();
        for (var index = 0; index < masked.Count; index++)
        {
            var code = masked[index];
            if (code.TrimStart().StartsWith("import ", StringComparison.Ordinal) || code.TrimStart().StartsWith("from ", StringComparison.Ordinal)) continue;
            foreach (var (pattern, replacement, name, pythonOnly, scriptOnly) in Operators)
            {
                if ((pythonOnly && !python) || (scriptOnly && python)) continue;
                foreach (Match match in pattern.Matches(code)) places.Add((index + 1, match.Index, match.Length, replacement(match), name));
            }
        }

        var order = new Random(seed ^ StableHash(relativeFile));
        var stem = Path.GetFileNameWithoutExtension(relativeFile);
        var folder = Path.GetDirectoryName(relativeFile)?.Replace('\\', '/') is { Length: > 0 } inFolder ? inFolder + "/" : "";
        var mutants = new List<Mutant>();
        var linesUsed = new HashSet<int>();
        foreach (var place in places.OrderBy(_ => order.Next()))
        {
            if (mutants.Count >= most) break;
            if (!linesUsed.Add(place.Line)) continue;

            var before = lines[place.Line - 1];
            var after = before[..place.Start] + place.Replacement + before[(place.Start + place.Length)..];
            var changed = lines.ToArray();
            changed[place.Line - 1] = after;
            mutants.Add(new Mutant($"{folder}{stem}__m{mutants.Count + 1}{extension}", relativeFile, place.Line, place.Name, before.Trim(), after.Trim(), changed));
        }

        return mutants;
    }

    /// <summary>The same number for the same name on every computer and every run, unlike string.GetHashCode.</summary>
    private static int StableHash(string text)
    {
        unchecked
        {
            var hash = (int)2166136261;
            foreach (var character in text.Replace('\\', '/')) hash = (hash ^ character) * 16777619;
            return hash;
        }
    }

    [GeneratedRegex(@"(?<![<>=!\-])<(?![<=])")]
    private static partial Regex LessThan();

    [GeneratedRegex(@"(?<![<>=!])<=")]
    private static partial Regex LessOrEqual();

    [GeneratedRegex(@"(?<![<>=!\-])>(?![>=])")]
    private static partial Regex GreaterThan();

    [GeneratedRegex(@"(?<![<>=!])>=")]
    private static partial Regex GreaterOrEqual();

    [GeneratedRegex(@"(?<![<>=!])===?(?!=)")]
    private static partial Regex Equal();

    [GeneratedRegex(@"!==?(?!=)")]
    private static partial Regex NotEqual();

    [GeneratedRegex(@"(?<=\w\)?\]?\s)\+(?=\s)")]
    private static partial Regex Plus();

    [GeneratedRegex(@"(?<=\w\)?\]?\s)-(?=\s)")]
    private static partial Regex Minus();

    [GeneratedRegex(@"\band\b")]
    private static partial Regex PythonAnd();

    [GeneratedRegex(@"\bor\b")]
    private static partial Regex PythonOr();

    [GeneratedRegex(@"&&")]
    private static partial Regex ScriptAnd();

    [GeneratedRegex(@"\|\|")]
    private static partial Regex ScriptOr();

    /// <summary>
    /// A whole number compared or worked with - beside a comparison or an arithmetic operator - and never one that is only
    /// data, such as an item of a list or an argument printed: changing data changes the output, but no check could know the
    /// data was meant otherwise.
    /// </summary>
    [GeneratedRegex(@"(?<=(?:[<>]=?|[=!]==?|[+\-*/%])\s*)(?<![\w.])\d{1,6}(?![\w.])|(?<![\w.])\d{1,6}(?![\w.])(?=\s*(?:[<>]=?|[=!]==?|[+\-*/%](?!=)))")]
    private static partial Regex OperandInteger();
}
