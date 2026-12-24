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

    public static readonly IReadOnlyList<string> All = [ComponentWrittenTwice, ImportsInACircle, SelectorUsedTwice];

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

    [GeneratedRegex(@"\b(?<keyword>import|export)\s+(?!type\b)(?:(?<names>[\w$*{}\s,]*?)\s*from\s*)?(?<quote>['""])(?<address>\.{1,2}/[^'""]+)\k<quote>")]
    private static partial Regex StaticImport();

    /// <summary>Each import a file makes that runs as the file is loaded - import ... from, export ... from - of another file read, with its line; import() waits, and is not one.</summary>
    private static IEnumerable<(string File, int Line)> ImportsOf(SourceFile source, IReadOnlyDictionary<string, SourceFile> readFiles)
    {
        var scripts = VueFile.IsVue(source.Path) ? VueFile.ScriptsOf(source).Select(script => script.Script) : [source];
        foreach (var script in scripts)
        {
            var written = string.Join("\n", script.Lines);
            var masked = string.Join("\n", CodeText.MaskAll(script.Lines, Syntax.CLike, Backticks.TemplateStrings));
            if (written.Length != masked.Length) continue;

            foreach (Match import in StaticImport().Matches(written))
            {
                // What the masking keeps is code: an import in a comment or a string is blanked.
                if (!masked.AsSpan(import.Index).StartsWith(import.Value.AsSpan(0, Math.Min(6, import.Value.Length)), StringComparison.Ordinal)) continue;
                if (Resolved(source.Path, import.Groups["address"].Value) is not { } file || !readFiles.TryGetValue(file, out var imported)) continue;
                if (TakesOnlyTypes(import.Groups["names"].Value, imported)) continue;
                yield return (imported.Path, AngularComponents.LineAt(written, import.Index));
            }
        }
    }

    /// <summary>
    /// Whether every name an import takes is a type - { type Task }, or one the file declares as an interface or a type and as
    /// nothing else: TypeScript takes such an import out, so nothing is loaded by it as the app runs.
    /// </summary>
    private static bool TakesOnlyTypes(string names, SourceFile from)
    {
        if (Regex.Match(names.Trim(), @"^\{(?<list>[^{}]*)\}$") is not { Success: true } braces) return false;
        var taken = braces.Groups["list"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (taken.Length == 0) return false;

        var isTypeScript = Path.GetExtension(from.Path).ToLowerInvariant() is ".ts" or ".mts" or ".tsx" or ".vue";
        return taken.All(name => Regex.IsMatch(name, @"^type\s+(?!as\b)") ||
                                 isTypeScript && IsDeclaredAsTypeOnly(Regex.Match(name, @"^[\w$]+").Value, from));
    }

    private static bool IsDeclaredAsTypeOnly(string name, SourceFile source)
    {
        var escaped = Regex.Escape(name);
        return source.Lines.Any(line => Regex.IsMatch(line, $@"^\s*(?:export\s+)?(?:declare\s+)?(?:interface\s+{escaped}(?![\w$])|type\s+{escaped}\s*(?:<[^=]*>)?\s*=)")) &&
               !source.Lines.Any(line => Regex.IsMatch(line, $@"\b(?:const|let|var|function\*?|class|enum|namespace)\s+{escaped}(?![\w$])"));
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
    /// Files that import each other in a circle - each one's import, followed from file to file, leads back to the first. Files
    /// whose circles share a file are one tangle, said once: its shortest circle, with every import on the way round, and the
    /// other files it holds.
    /// </summary>
    private static IEnumerable<AnalysisFinding> ImportsGoingInACircle(IReadOnlyList<SourceFile> code)
    {
        var readFiles = code.DistinctBy(source => source.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(source => source.Path, StringComparer.OrdinalIgnoreCase);
        var imports = readFiles.Values.ToDictionary(source => source.Path,
            source => ImportsOf(source, readFiles).DistinctBy(import => import.File, StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var tangle in Tangles([.. readFiles.Keys], imports))
        {
            var circle = tangle.Select(start => CircleFrom(start, imports, tangle)).OfType<List<Step>>().MinBy(steps => steps.Count);
            if (circle is null) continue;

            var inCircle = circle.Select(step => step.From).ToHashSet(StringComparer.OrdinalIgnoreCase);
            string Named(string file) => NameIn(file, inCircle);
            var steps = circle.Select(step => $"`{Named(step.From)}` imports `{Named(step.To)}` on line {step.Line}").ToList();
            var others = tangle.Where(file => !inCircle.Contains(file)).Select(file => $"`{NameIn(file, tangle)}`").ToList();
            yield return Finding(ImportsInACircle, circle[0].From, circle[0].Line, Severity.Warning, Confidence.Likely,
                $"{string.Join(", ", steps.Take(steps.Count - 1))}{(steps.Count > 1 ? ", and " : "")}{steps[^1]} - the files import each other in a circle" +
                (others.Count == 0 ? ". "
                    : $", and {others.Count} more {(others.Count == 1 ? "file is in a circle" : "files are in circles")} with them: {string.Join(", ", others.Take(OthersNamed))}" +
                      $"{(others.Count > OthersNamed ? $" and {others.Count - OthersNamed} more" : "")}. ") +
                "A build tool runs each file once, so one in the circle starts running before another it imports has finished: a value used while the " +
                "files are first run - a component given to memo, a constant worked out from another file's - can be read before it is set, which stops " +
                "the app with \"ReferenceError: Cannot access ... before initialization\". eslint-plugin-import's import/no-cycle rule reports it, " +
                (circle.Count == 2 ? "\"Dependency cycle detected.\"" : "\"Dependency cycle via\" the next file on the way round,") +
                " Move what the files in the circle share into a file of its own that none of them imports back");
        }
    }

    /// <summary>How many of a tangle's other files are named before the rest are counted.</summary>
    private const int OthersNamed = 4;

    /// <summary>A file by its name - with its folder's before it when the name is index, or another of the files has the same.</summary>
    private static string NameIn(string file, IEnumerable<string> files)
    {
        var name = Path.GetFileName(file);
        var isPlain = !name.StartsWith("index.", StringComparison.OrdinalIgnoreCase) &&
                      files.Count(other => string.Equals(Path.GetFileName(other), name, StringComparison.OrdinalIgnoreCase)) <= 1;
        return isPlain ? name : $"{Path.GetFileName(Path.GetDirectoryName(file))}/{name}";
    }

    /// <summary>
    /// The files that can each be reached from every other of their group by following imports, in the order they were read -
    /// only groups of more than one, or of a file that imports itself. Found by walking the imports, then walking them
    /// backwards from the file finished last.
    /// </summary>
    private static List<IReadOnlyList<string>> Tangles(IReadOnlyList<string> files, IReadOnlyDictionary<string, List<(string File, int Line)>> imports)
    {
        var importedBy = files.ToDictionary(file => file, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var (file, made) in imports)
            foreach (var (imported, _) in made) importedBy[imported].Add(file);

        var finished = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files) Walk(file, next => imports[next].Select(import => import.File), seen, finished);

        var tangles = new List<IReadOnlyList<string>>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var readOrder = files.Select((file, index) => (file, index)).ToDictionary(pair => pair.file, pair => pair.index, StringComparer.OrdinalIgnoreCase);
        foreach (var file in Enumerable.Reverse(finished))
        {
            var together = new List<string>();
            Walk(file, next => importedBy[next], placed, together);
            if (together.Count > 1 || together.Count == 1 && importedBy[file].Contains(file, StringComparer.OrdinalIgnoreCase))
                tangles.Add([.. together.OrderBy(each => readOrder[each])]);
        }

        return [.. tangles.OrderBy(tangle => readOrder[tangle[0]])];
    }

    /// <summary>Adds each file reached from <paramref name="start"/> and not seen before to <paramref name="finished"/>, once every file it leads to is there.</summary>
    private static void Walk(string start, Func<string, IEnumerable<string>> leadsTo, HashSet<string> seen, List<string> finished)
    {
        if (!seen.Add(start)) return;

        var open = new Stack<(string File, IEnumerator<string> Next)>();
        open.Push((start, leadsTo(start).GetEnumerator()));
        while (open.Count > 0)
        {
            var (file, next) = open.Peek();
            if (!next.MoveNext())
            {
                finished.Add(file);
                next.Dispose();
                open.Pop();
            }
            else if (seen.Add(next.Current)) open.Push((next.Current, leadsTo(next.Current).GetEnumerator()));
        }
    }

    private sealed record Step(string From, string To, int Line);

    /// <summary>The shortest way of imports from a file back to itself through the files given, step by step - or null when none leads back.</summary>
    private static List<Step>? CircleFrom(string start, IReadOnlyDictionary<string, List<(string File, int Line)>> imports, IReadOnlyList<string> through)
    {
        var allowed = through.ToHashSet(StringComparer.OrdinalIgnoreCase);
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

                if (!allowed.Contains(imported) || !reached.Add(imported)) continue;
                cameFrom[imported] = new Step(file, imported, line);
                waiting.Enqueue(imported);
            }
        }

        return null;
    }

    // ---- Angular's selectors ----

    [GeneratedRegex(@"\.(?:spec|test|stories)\.[a-z]+$", RegexOptions.IgnoreCase)]
    private static partial Regex TestFile();

    /// <summary>
    /// Two Angular components given the same selector: where both can be drawn, Angular finds two components for one element
    /// and stops - said on the later one, naming the first. A component a test file writes for its own tests is no part of the app.
    /// </summary>
    private static IEnumerable<AnalysisFinding> SelectorsUsedTwice(IReadOnlyList<SourceFile> code)
    {
        var components = code.Where(source => !TestFile().IsMatch(Path.GetFileName(source.Path))).SelectMany(AngularComponents.In).Where(component => component.Selector is { Length: > 0 }).ToList();
        foreach (var same in components.GroupBy(component => component.Selector!, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            var first = same.First();
            foreach (var later in same.Skip(1))
            {
                yield return Finding(SelectorUsedTwice, later.File, later.SelectorLine, Severity.Warning, Confidence.Likely,
                    $"`{later.ClassName}` is given the selector `{later.Selector}`, which `{first.ClassName}` in `{Path.GetFileName(first.File)}` is given on line " +
                    $"{first.SelectorLine} too - where both are available to a template, Angular finds two components for one `{later.Selector}` element: " +
                    $"its compiler stops with error NG8023, \"Multiple components match node with tagname {later.Selector}\". Give each component a selector of its own");
            }
        }
    }
}
