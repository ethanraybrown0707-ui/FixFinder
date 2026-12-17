using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;

namespace FixFinder.Core.Logic;

/// <summary>
/// The mistakes in Tailwind CSS's utility classes that Tailwind's documentation describes, in a project that uses Tailwind:
/// two classes on one element that set the same properties, of which only one applies; a class's name built from parts, which
/// Tailwind cannot find to make; and a space in a value written in [ ], which splits the class in two. Read from the classes
/// written in a page, a JSX file or a Vue component - class, className and :class - as saved.
/// </summary>
public static partial class TailwindLogicPatterns
{
    private static readonly IReadOnlySet<string> ClassFiles = CodePattern.Files(".html", ".htm", ".jsx", ".tsx", ".vue");

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        new WebPattern("tailwind-classes-clash", ClassFiles, ClassesThatClash, Severity.Warning, Confidence.Certain),
        new WebPattern("tailwind-space-in-value", ClassFiles, SpacesInValues, Severity.Error, Confidence.Certain),
        new WebPattern("tailwind-class-built-from-parts", ClassFiles, ClassesBuiltFromParts, Severity.Warning, Confidence.Likely),
    ];

    /// <summary>The classes written on one element, as written - each by itself, none built as the page runs - with the line they are on and the element's name.</summary>
    private sealed record ClassList(string Written, int Line, string Element);

    /// <summary>Whether the file belongs to a project that uses Tailwind, or is a page that loads it from Tailwind's CDN.</summary>
    private static bool UsesTailwind(SourceFile source) =>
        TailwindClasses.UsesTailwind(source.Path) || WebSources.PageOf(source) is { } page && TailwindClasses.LoadsTailwind(page);

    /// <summary>Each class list the file writes out whole: class="..." in a page or a Vue template, className="..." - or className={"..."} - in JSX.</summary>
    private static IEnumerable<ClassList> ClassListsOf(SourceFile source)
    {
        var page = VueFile.IsVue(source.Path) ? VueFile.PageOf(source) : WebSources.PageOf(source);
        if (page is not null)
        {
            foreach (var element in page.Elements)
                foreach (var attribute in element.Attributes.Where(attribute => attribute.Name == "class" && attribute.Value is { Length: > 0 }))
                    yield return new ClassList(attribute.Value!, attribute.Line, element.Name);
            yield break;
        }

        foreach (var element in JsxLogicPatterns.ReadOf(source).Expressions.SelectMany(Within))
        {
            foreach (var attribute in element.Attributes.Where(attribute => attribute.Name is "className" or "class"))
            {
                if (attribute.QuotedValue is { } quoted) yield return new ClassList(quoted, attribute.Line, element.Name);
                else if (attribute.HasExpression && StringIn(source, attribute) is { } written) yield return new ClassList(written, attribute.Line, element.Name);
            }
        }
    }

    /// <summary>An element and every element written inside it.</summary>
    private static IEnumerable<JsxElement> Within(JsxElement element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var inside in Within(child)) yield return inside;
    }

    /// <summary>
    /// The string a JSX attribute's braces hold, when that is all they hold: {"..."}, {'...'}, or a template string on one line,
    /// whose ${...} are left out - what is between them is written whole.
    /// </summary>
    private static string? StringIn(SourceFile source, JsxAttribute attribute)
    {
        var line = source.Line(attribute.Line) ?? "";
        var equals = line.IndexOf('=', Math.Max(0, attribute.Column - 1));
        if (equals < 0) return null;
        var open = line.IndexOf('{', equals);
        if (open < 0) return null;
        var start = open + 1;
        while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
        if (start >= line.Length || line[start] is not ('"' or '\'' or '`')) return null;

        var quote = line[start];
        var end = line.IndexOf(quote, start + 1);
        if (end < 0) return null;
        var after = end + 1;
        while (after < line.Length && char.IsWhiteSpace(line[after])) after++;
        if (after >= line.Length || line[after] != '}') return null;

        var written = line[(start + 1)..end];
        return quote == '`' ? Regex.Replace(written, @"\$\{[^}]*\}", " ") : written;
    }

    /// <summary>
    /// Two classes on one element, under the same variants - md:, hover: - that set the same properties: only one of them
    /// applies, chosen by where Tailwind writes each in its stylesheet, not by their order in the class.
    /// </summary>
    private static IEnumerable<LogicFinding> ClassesThatClash(string id, SourceFile source)
    {
        if (!UsesTailwind(source)) yield break;

        foreach (var list in ClassListsOf(source))
        {
            var known = list.Written.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.Ordinal)
                .Select(written => (Written: written, Properties: TailwindClasses.PropertiesOf(written, out var variants), Variants: variants))
                .Where(each => each.Properties is not null);

            foreach (var clash in known.GroupBy(each => (each.Variants, each.Properties)).Where(group => group.Count() > 1))
            {
                var classes = clash.Select(each => $"`{each.Written}`").ToList();
                var others = clash.Skip(1).Select(each => $"'{each.Written}'").ToList();
                var under = clash.Key.Variants.Length == 0 ? "" : $", under the same `{clash.Key.Variants.TrimEnd('!')}`{(clash.Key.Variants.EndsWith('!') ? " and !" : "")},";
                var properties = clash.Key.Properties!.Split(' ');
                yield return new LogicFinding(id, list.Line,
                    $"{Listed(classes)} are all on this `<{list.Element}>`{under} and each sets {Listed(properties)} - so only one of them applies, and " +
                    "which one is decided by where Tailwind writes each in its stylesheet, not by their order here: moving one to the end of the class " +
                    "changes nothing. Tailwind CSS IntelliSense's cssConflict check reports it: " +
                    $"\"'{clash.First().Written}' applies the same CSS properties as {Listed(others)}.\" Keep the one that is meant", null);
            }
        }
    }

    private static string Listed(IReadOnlyList<string> items) =>
        items.Count switch
        {
            1 => items[0],
            2 => $"{items[0]} and {items[1]}",
            _ => $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}",
        };

    /// <summary>
    /// A value written in [ ] with a space in it - w-[calc(100% - 2rem)] - which the class attribute splits at the space into
    /// names of which none is a class; Tailwind takes an _ for each space.
    /// </summary>
    private static IEnumerable<LogicFinding> SpacesInValues(string id, SourceFile source)
    {
        if (!UsesTailwind(source)) yield break;

        foreach (var list in ClassListsOf(source))
        {
            var parts = list.Written.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            for (var at = 0; at < parts.Length; at++)
            {
                if (Depth(parts[at]) <= 0) continue;

                var depth = Depth(parts[at]);
                var last = at;
                while (depth > 0 && last + 1 < parts.Length) depth += Depth(parts[++last]);
                if (depth != 0) break;

                var pieces = parts[at..(last + 1)];
                var meant = string.Join("_", pieces);
                yield return new LogicFinding(id, list.Line,
                    $"{Listed(pieces.Select(piece => $"`{piece}`").ToList())}, on this `<{list.Element}>`, are one value written in [ ] with " +
                    $"{(pieces.Length == 2 ? "a space" : "spaces")} in it - and a class is split at every space, so they are {pieces.Length} class names, none " +
                    $"of them one Tailwind makes, and none applies. Tailwind's documentation says to write each space in such a value as an underscore: " +
                    $"`{meant}`", null);
                at = last;
            }
        }
    }

    /// <summary>How many more [ than ] a piece of a class has.</summary>
    private static int Depth(string piece) => piece.Count(character => character == '[') - piece.Count(character => character == ']');

    /// <summary>The starts of Tailwind's classes that take a value after them: bg-, text-, p-, w-, grid-cols-...</summary>
    private const string ValuedStarts =
        "bg|text|border|border-[trblxy]|p|px|py|pt|pr|pb|pl|m|mx|my|mt|mr|mb|ml|w|h|min-w|max-w|min-h|max-h|size|gap|gap-x|gap-y|grid-cols|grid-rows|" +
        "col-span|row-span|rounded|shadow|font|from|via|to|ring|fill|stroke|outline|divide|decoration|placeholder|accent|caret|opacity|z|top|left|" +
        "right|bottom|inset|space-x|space-y|leading|tracking|basis|order|columns|translate-x|translate-y|scale|rotate|duration|delay";

    [GeneratedRegex(@"(?<![\w-])(?<start>(?:" + ValuedStarts + @")-)\$\{")]
    private static partial Regex TemplatePart();

    [GeneratedRegex(@"(?<quote>['""])(?:[^'""]*\s)?(?<start>(?:" + ValuedStarts + @")-)\k<quote>\s*\+")]
    private static partial Regex JoinedPart();

    [GeneratedRegex(@"class|\bclsx\s*\(|\bcn\s*\(|\btw(?:Merge|Join)\s*\(|\bcva\s*\(", RegexOptions.IgnoreCase)]
    private static partial Regex ClassesWritten();

    /// <summary>
    /// A class's name built from parts as the page runs - `bg-${colour}-500`, or "text-" + size - in code that makes classes:
    /// Tailwind makes the CSS of a class only when it finds its whole name written in a file it reads, so a name built so has
    /// none, unless written whole somewhere else, or kept by a safelist.
    /// </summary>
    private static IEnumerable<LogicFinding> ClassesBuiltFromParts(string id, SourceFile source)
    {
        if (!UsesTailwind(source) || TailwindClasses.MayMakeClassesNotWritten(source.Path)) yield break;

        foreach (var (line, written) in CodeThatMakesClasses(source))
        {
            var masked = written.Masked;
            foreach (var part in TemplatePart().Matches(written.Original).Cast<Match>().Concat(JoinedPart().Matches(written.Original)))
            {
                // A ${ of a template string is kept where the masking blanks the text around it, and a + is code: neither is in a comment.
                var codeAt = part.Index + part.Length - 1;
                if (codeAt >= masked.Length || masked[codeAt] is not ('{' or '+')) continue;

                var start = part.Groups["start"].Value;
                var joinedTo = JoinedTo(written.Original, part);
                var value = joinedTo is null ? "a value" : $"`{joinedTo}`";
                yield return new LogicFinding(id, line,
                    $"`{start}` is joined to {value} on line {line}, so the class's name is built from parts as the page runs - and Tailwind makes the CSS " +
                    "of a class only when it finds its whole name written in the files it reads, so the class built here gets none unless the whole name " +
                    "is written somewhere else. Tailwind's documentation, under dynamic class names, says to write each class's whole name in a string of its " +
                    $"own - `{start}` with the rest of the name after it - and choose between those whole names{(joinedTo is null ? "" : $" by {value}")}", null);
                break;
            }
        }
    }

    /// <summary>The code a class's start is joined to: what the ${...} after it holds, or what follows the + - none when that is not one name.</summary>
    private static string? JoinedTo(string line, Match part)
    {
        var after = part.Index + part.Length;
        if (part.Value.EndsWith('{'))
        {
            var close = line.IndexOf('}', after);
            return close > after ? line[after..close].Trim() is { Length: > 0 and <= 60 } inside ? inside : null : null;
        }

        return Regex.Match(line[after..], @"^\s*(?<name>[A-Za-z_$][\w$]*(?:\??\.[A-Za-z_$][\w$]*)*)") is { Success: true } named ? named.Groups["name"].Value : null;
    }

    /// <summary>Each line of code that writes classes, with its text and its text with strings and comments blanked: a JSX file's own, a Vue component's scripts and :class bindings.</summary>
    private static IEnumerable<(int Line, (string Original, string Masked) Written)> CodeThatMakesClasses(SourceFile source)
    {
        if (VueFile.IsVue(source.Path))
        {
            foreach (var (_, script) in VueFile.ScriptsOf(source))
                foreach (var each in Lines(script)) yield return each;

            if (VueFile.PageOf(source) is { } template)
            {
                foreach (var attribute in template.Elements.SelectMany(element => element.Attributes)
                             .Where(attribute => attribute is { Bound: "class", Value: { Length: > 0 } }))
                {
                    var masked = CodeText.MaskAll([attribute.Value!], Syntax.CLike, Backticks.TemplateStrings)[0];
                    yield return (attribute.Line, ("class " + attribute.Value!, "      " + masked));
                }
            }

            yield break;
        }

        if (WebSources.IsHtml(source.Path)) yield break;
        foreach (var each in Lines(source)) yield return each;

        static IEnumerable<(int, (string, string))> Lines(SourceFile code)
        {
            var masked = CodeText.MaskAll(code.Lines, Syntax.CLike, Backticks.TemplateStrings);
            for (var index = 0; index < code.Lines.Count; index++)
                if (ClassesWritten().IsMatch(code.Lines[index])) yield return (index + 1, (code.Lines[index], masked[index]));
        }
    }
}
