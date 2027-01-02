using FixFinder.Core.Checking;
using FixFinder.Core.Execution;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Logic;

/// <summary>A logic pattern made from a function that reads masked lines, rated once for everything it finds.</summary>
internal sealed class CodePattern(
    string id,
    IReadOnlySet<string> extensions,
    Syntax syntax,
    Func<string, SourceFile, IReadOnlyList<string>, IEnumerable<LogicFinding>> find,
    Severity severity = Severity.Warning,
    Confidence confidence = Confidence.Likely,
    FindingKind kind = FindingKind.Logic) : ILogicPattern
{
    public string Id => id;

    public IReadOnlySet<string> Extensions => extensions;

    public IEnumerable<LogicFinding> Find(SourceFile source) =>
        (LogicLines.Of(source) is { } lines ? find(id, source, LogicLines.Masked(lines, syntax, LogicLines.BackticksIn(source))) : [])
            .Select(finding => finding with
            {
                Severity = finding.Severity == Severity.Warning ? severity : finding.Severity,
                Confidence = finding.Confidence == Confidence.Likely ? confidence : finding.Confidence,
                Kind = finding.Kind == FindingKind.Logic ? kind : finding.Kind,
            });

    public static IReadOnlySet<string> Files(params string[] extensions) =>
        new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
}

/// <summary>The lines a logic check reads: a file's own - or, for TypeScript, the JavaScript Node.js runs once it has taken the types out.</summary>
internal static class LogicLines
{
    /// <summary>
    /// The file's lines as written - or, for a TypeScript file, its lines with every type replaced by spaces by Node.js itself, so
    /// each line and column is where it was and a check's change is cut from the lines as written; null when Node cannot do so,
    /// and nothing is read.
    /// </summary>
    public static IReadOnlyList<string>? Of(SourceFile source) =>
        TypeScriptCheck.IsTypeScript(source.Path) ? TypeScriptCheck.StrippedLines(source.Lines) : source.Lines;

    /// <summary>The lines masked last on this thread: every check of a file's language reads the same ones, one after another.</summary>
    [ThreadStatic]
    private static (IReadOnlyList<string> Lines, Syntax Syntax, Backticks Backticks, IReadOnlyList<string> Masked)? _maskedLast;

    /// <summary>
    /// The lines of files as read, each with its lines blanked for each way of reading them: lines nothing can change are
    /// blanked once for every check on every thread - a large file's checks run several at a time.
    /// </summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SourceFile.ReadLines,
        System.Collections.Concurrent.ConcurrentDictionary<(Syntax, Backticks), IReadOnlyList<string>>> MaskedRead = new();

    /// <summary>The lines with their text and comments blanked, worked out once for all the checks that read them in turn.</summary>
    public static IReadOnlyList<string> Masked(IReadOnlyList<string> lines, Syntax syntax, Backticks backticks)
    {
        if (lines is SourceFile.ReadLines read)
            return MaskedRead.GetOrCreateValue(read).GetOrAdd((syntax, backticks), way => WithoutLabels(CodeText.MaskAll(read, way.Item1, way.Item2), way.Item1));

        if (_maskedLast is { } last && ReferenceEquals(last.Lines, lines) && last.Syntax == syntax && last.Backticks == backticks) return last.Masked;

        var masked = WithoutLabels(CodeText.MaskAll(lines, syntax, backticks), syntax);
        _maskedLast = (lines, syntax, backticks, masked);
        return masked;
    }

    private static IReadOnlyList<string> WithoutLabels(IReadOnlyList<string> masked, Syntax syntax) => syntax == Syntax.Swift ? SwiftLabels.Blanked(masked) : masked;

    /// <summary>What text between backticks is in the file: a template string in JavaScript and TypeScript, a raw string in Go.</summary>
    public static Backticks BackticksIn(SourceFile source) => Path.GetExtension(source.Path).ToLowerInvariant() switch
    {
        ".js" or ".mjs" or ".cjs" => Backticks.TemplateStrings,
        ".go" => Backticks.RawStrings,
        _ => TypeScriptCheck.IsTypeScript(source.Path) ? Backticks.TemplateStrings : Backticks.NotText,
    };
}

/// <summary>Reading Python's indented blocks from masked lines.</summary>
internal static class PythonBlocks
{
    public static string Indent(string line) => CodeText.Indentation(line);

    /// <summary>The lines of the block a header heads, read from the masked lines: a comment, or a text's own lines, at the margin does not end it.</summary>
    public static (int First, int End) Body(IReadOnlyList<string> masked, int header)
    {
        var indent = Indent(masked[header]).Length;
        var end = header + 1;

        while (end < masked.Count && !CodeText.EndsBlock(masked[end], indent)) end++;
        while (end > header + 1 && masked[end - 1].Trim().Length == 0) end--;

        return (header + 1, end);
    }

    /// <summary>
    /// Whether a line of Python is in a function, where a name given a value is the function's own: another function's name
    /// spelt the same is another name. One that the function takes from outside, with global or nonlocal, is not its own.
    /// </summary>
    public static bool IsTheFunctionsOwn(IReadOnlyList<string> masked, int line, string name)
    {
        var indent = Indent(masked[line]).Length;
        for (var above = line - 1; above >= 0 && indent > 0; above--)
        {
            if (masked[above].Trim().Length == 0 || Indent(masked[above]).Length >= indent) continue;
            indent = Indent(masked[above]).Length;
            if (!System.Text.RegularExpressions.Regex.IsMatch(masked[above], @"^\s*(?:async\s+)?def\b")) continue;

            var (first, end) = Body(masked, above);
            return !Enumerable.Range(first, end - first).Any(inside => System.Text.RegularExpressions.Regex.IsMatch(masked[inside],
                $@"^\s*(?:global|nonlocal)\b.*(?<!\w){System.Text.RegularExpressions.Regex.Escape(name)}(?!\w)"));
        }

        return false;
    }

    /// <summary>The lines of a block that hold code: not blank, not a comment, and not one that only goes on with a statement above it.</summary>
    public static IEnumerable<int> Statements(IReadOnlyList<string> masked, int first, int end) =>
        Enumerable.Range(first, Math.Max(0, end - first)).Where(i => masked[i].Trim().Length > 0 && !CodeText.GoesOnWithAStatement(masked[i].AsSpan().TrimStart()) &&
                                                                       !(i > 0 && masked[i - 1].TrimEnd().EndsWith('\\')));

    /// <summary>How many brackets are open as each line starts, counted once for a file's lines and kept while they are.</summary>
    public static int[] OpenBrackets(IReadOnlyList<string> masked) => BracketsCounted.GetValue(masked, CountOpenBrackets);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<string>, int[]> BracketsCounted = new();

    private static int[] CountOpenBrackets(IReadOnlyList<string> masked)
    {
        var open = new int[masked.Count];
        var depth = 0;

        for (var i = 0; i < masked.Count; i++)
        {
            open[i] = depth;
            depth = Math.Max(0, depth + masked[i].Count(c => c is '(' or '[' or '{') - masked[i].Count(c => c is ')' or ']' or '}'));
        }

        return open;
    }

    public static HashSet<string> DefinedNames(IReadOnlyList<string> masked)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in masked)
        {
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(line,
                         @"^\s*(?<names>[A-Za-z_]\w*(?:\s*,\s*[A-Za-z_]\w*)*)\s*(?:[-+*/%]|//)?=(?!=)|\bfor\s+(?<names>[A-Za-z_]\w*(?:\s*,\s*[A-Za-z_]\w*)*)\s+in\b|\b(?:def|class)\s+(?<names>[A-Za-z_]\w*)|\bas\s+(?<names>[A-Za-z_]\w*)"))
            {
                foreach (var name in m.Groups["names"].Value.Split(',')) names.Add(name.Trim());
            }

            if (System.Text.RegularExpressions.Regex.Match(line, @"\bdef\s+\w+\s*\((?<parameters>[^)]*)\)") is { Success: true } def)
            {
                foreach (var parameter in def.Groups["parameters"].Value.Split(','))
                {
                    var name = parameter.Split('=', ':')[0].Trim().TrimStart('*');
                    if (name.Length > 0) names.Add(name);
                }
            }
        }

        return names;
    }
}
