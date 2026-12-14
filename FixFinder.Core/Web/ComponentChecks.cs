using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Logic;

namespace FixFinder.Core.Web;

/// <summary>
/// An app's components read together, across its files: two React components written the same but for their own names, files
/// that import each other in a circle, and two Angular components given the same selector.
/// </summary>
public static partial class ComponentChecks
{
    public const string ComponentWrittenTwice = "react-component-written-twice";
    public const string ImportsInACircle = "frontend-imports-in-a-circle";
    public const string SelectorUsedTwice = "angular-selector-used-twice";

    public const string FoundBy = "reading the app's components together";

    /// <summary>The endings a build tool tries after an import's address, in Vite's order, with a Vue component's.</summary>
    private static readonly string[] BuildToolEndings = [".mjs", ".js", ".mts", ".ts", ".jsx", ".tsx", ".vue"];

    /// <summary>Every finding of the component checks over the files read: React's, Vue's and Angular's - the rest are passed over.</summary>
    public static IReadOnlyList<AnalysisFinding> Check(IReadOnlyList<SourceFile> read)
    {
        var code = read.Where(source => IsComponentCode(source.Path)).ToList();
        if (code.Count == 0) return [];

        // Imports in a circle are said of an app with components - React's, Vue's or Angular's. A Node.js program's requires in
        // a circle are played out from the file that is run, by the analysis of its own.
        var hasComponents = code.Any(source => VueFile.IsVue(source.Path) || JsxReader.IsJsx(source.Path) || JsxLogicPatterns.HoldsJsx(source) ||
                                               AngularComponents.In(source).Count > 0);
        return [.. ComponentsWrittenTwice(code), .. hasComponents ? ImportsGoingInACircle(code) : [], .. SelectorsUsedTwice(code)];
    }

    private static bool IsComponentCode(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".js" or ".mjs" or ".jsx" or ".ts" or ".mts" or ".tsx" or ".vue";

    private static AnalysisFinding Finding(string checkId, string file, int line, Severity severity, Confidence confidence, string message) =>
        new(checkId, new SourceSpan(file, line), message, severity, confidence, FindingKind.Logic, FoundBy);

    // ---- copies ----

    /// <summary>
    /// React components written the same, but for their own names: said on each one after the first, naming the first. A copy
    /// in a file of the same name in another folder is a copy of the whole file, not a component written twice, and is not.
    /// </summary>
    private static IEnumerable<AnalysisFinding> ComponentsWrittenTwice(IReadOnlyList<SourceFile> code)
    {
        var components = code.Where(source => JsxReader.IsJsx(source.Path) || JsxLogicPatterns.HoldsJsx(source))
            .SelectMany(source => ReactLogicPatterns.ComponentShapes(source).Select(component => (Source: source, component.Name, component.Line, component.Lines, component.Shape)))
            .ToList();

        foreach (var alike in components.GroupBy(component => component.Shape, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            var first = alike.First();
            foreach (var copy in alike.Skip(1))
            {
                var sameFileName = !string.Equals(copy.Source.Path, first.Source.Path, StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(Path.GetFileName(copy.Source.Path), Path.GetFileName(first.Source.Path), StringComparison.OrdinalIgnoreCase);
                if (sameFileName) continue;

                var where = string.Equals(copy.Source.Path, first.Source.Path, StringComparison.OrdinalIgnoreCase)
                    ? $"`{first.Name}` on line {first.Line}"
                    : $"`{first.Name}` in `{Path.GetFileName(first.Source.Path)}` on line {first.Line}";
                yield return Finding(ComponentWrittenTwice, copy.Source.Path, copy.Line, Severity.Suggestion, Confidence.Certain,
                    $"`{copy.Name}`, the component on line {copy.Line}, is written the same as {where} - all {copy.Lines} lines - but for their own names, " +
                    "so a mistake put right in one stays in the other. Keep one, and give it as a prop what the two would differ in");
            }
        }
    }

    // ---- imports in a circle ----

    [GeneratedRegex(@"\b(?<keyword>import|export)\s+(?!type\b)(?:[\w$*{}\s,]*?\s*from\s*)?(?<quote>['""])(?<address>\.{1,2}/[^'""]+)\k<quote>")]
    private static partial Regex StaticImport();

    /// <summary>Each import a file makes that runs as the file is loaded - import ... from, export ... from - of another file read, with its line; import() waits, and is not one.</summary>
    private static IEnumerable<(string File, int Line)> ImportsOf(SourceFile source, IReadOnlySet<string> readFiles)
    {
        var scripts = VueFile.IsVue(source.Path) ? VueFile.ScriptsOf(source).Select(script => script.Script) : [source];
        foreach (var script in scripts)
        {
            var written = string.Join("\n", script.Lines);
            var masked = string.Join("\n", CodeText.MaskAll(script.Lines, Syntax.CLike, templateStrings: true));
            if (written.Length != masked.Length) continue;

            foreach (Match import in StaticImport().Matches(written))
            {
                // What the masking keeps is code: an import in a comment or a string is blanked.
                if (!masked.AsSpan(import.Index).StartsWith(import.Value.AsSpan(0, Math.Min(6, import.Value.Length)), StringComparison.Ordinal)) continue;
                if (Resolved(source.Path, import.Groups["address"].Value) is { } file && readFiles.Contains(file))
                    yield return (file, AngularComponents.LineAt(written, import.Index));
            }
        }
    }

    /// <summary>The file an import's address names, as a build tool finds it: by its whole name, with one of the endings it tries, or a folder's index file.</summary>
    private static string? Resolved(string fromFile, string address)
    {
        try
        {
            var target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(fromFile)!, address.Replace('/', Path.DirectorySeparatorChar)));
            var candidates = new[] { target }
                .Concat(BuildToolEndings.Select(ending => target + ending))
                .Concat(BuildToolEndings.Select(ending => Path.Combine(target, "index" + ending)));
            return candidates.FirstOrDefault(candidate => File.Exists(candidate) && IsComponentCode(candidate));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// Files that import each other in a circle - each one's import, followed from file to file, leads back to the first - said
    /// once for each circle, on the first file read that is in it, with every import on the way round.
    /// </summary>
    private static IEnumerable<AnalysisFinding> ImportsGoingInACircle(IReadOnlyList<SourceFile> code)
    {
        var readFiles = code.Select(source => source.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var imports = code.ToDictionary(source => source.Path, source => ImportsOf(source, readFiles).DistinctBy(import => import.File, StringComparer.OrdinalIgnoreCase).ToList(),
            StringComparer.OrdinalIgnoreCase);
        var inACircleSaid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var start in code.Select(source => source.Path))
        {
            if (inACircleSaid.Contains(start) || CircleFrom(start, imports) is not { } circle) continue;
            inACircleSaid.UnionWith(circle.Select(step => step.From));

            var steps = circle.Select(step => $"`{Path.GetFileName(step.From)}` imports `{Path.GetFileName(step.To)}` on line {step.Line}").ToList();
            yield return Finding(ImportsInACircle, start, circle[0].Line, Severity.Warning, Confidence.Likely,
                $"{string.Join(", ", steps.Take(steps.Count - 1))}{(steps.Count > 1 ? ", and " : "")}{steps[^1]} - the files import each other in a circle. " +
                "A build tool runs each file once, so one in the circle starts running before another it imports has finished: a value used while the " +
                "files are first run - a component given to memo, a constant worked out from another file's - can be read before it is set, which stops " +
                "the app with \"ReferenceError: Cannot access ... before initialization\". eslint-plugin-import's import/no-cycle rule reports it, " +
                "\"Dependency cycle detected.\" Move what both files use into a file of its own that neither imports back");
        }
    }

    private sealed record Step(string From, string To, int Line);

    /// <summary>The shortest way of imports from a file back to itself, step by step - or null when none leads back.</summary>
    private static List<Step>? CircleFrom(string start, IReadOnlyDictionary<string, List<(string File, int Line)>> imports)
    {
        var cameFrom = new Dictionary<string, Step>(StringComparer.OrdinalIgnoreCase);
        var waiting = new Queue<string>();
        waiting.Enqueue(start);
        var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { start };

        while (waiting.Count > 0)
        {
            var file = waiting.Dequeue();
            foreach (var (imported, line) in imports.GetValueOrDefault(file) ?? [])
            {
                if (string.Equals(imported, start, StringComparison.OrdinalIgnoreCase))
                {
                    var steps = new List<Step> { new(file, imported, line) };
                    for (var back = file; !string.Equals(back, start, StringComparison.OrdinalIgnoreCase); back = cameFrom[back].From)
                        steps.Insert(0, cameFrom[back]);
                    return steps;
                }

                if (!reached.Add(imported)) continue;
                cameFrom[imported] = new Step(file, imported, line);
                waiting.Enqueue(imported);
            }
        }

        return null;
    }

    // ---- Angular's selectors ----

    /// <summary>
    /// Two Angular components given the same selector: where both can be drawn, Angular finds two components for one element
    /// and stops - said on the later one, naming the first.
    /// </summary>
    private static IEnumerable<AnalysisFinding> SelectorsUsedTwice(IReadOnlyList<SourceFile> code)
    {
        var components = code.SelectMany(AngularComponents.In).Where(component => component.Selector is { Length: > 0 }).ToList();
        foreach (var same in components.GroupBy(component => component.Selector!, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            var first = same.First();
            foreach (var later in same.Skip(1))
            {
                yield return Finding(SelectorUsedTwice, later.File, later.SelectorLine, Severity.Warning, Confidence.Likely,
                    $"`{later.ClassName}` is given the selector `{later.Selector}`, which `{first.ClassName}` in `{Path.GetFileName(first.File)}` is given on line " +
                    $"{first.SelectorLine} too - where both are available to a template, Angular finds two components for one `{later.Selector}` element " +
                    "and stops with error NG0300, that multiple components match it. Give each component a selector of its own");
            }
        }
    }
}
