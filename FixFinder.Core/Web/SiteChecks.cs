using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Checks;
using FixFinder.Core.Analysis.Ir;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web;

/// <summary>
/// What a site's pages and stylesheets show only read together: an address that names a file that is not there, or that is
/// there under other capitals; a class a stylesheet styles that no page read uses; and, in SiteChecks.Variables, a custom
/// property used that nothing defines, or a colour written out that all but matches one a custom property holds.
/// </summary>
public static partial class SiteChecks
{
    public const string MissingFile = "web-missing-file";
    public const string CapitalsDiffer = "web-capitals-differ";
    public const string ClassUnused = "web-class-unused";

    /// <summary>Every check of a site's pages and stylesheets read together: this file's, and SiteChecks.Variables'.</summary>
    public static readonly IReadOnlyList<string> All = [MissingFile, CapitalsDiffer, ClassUnused, VariableNotDefined, ColourNearAVariable];

    public const string FoundBy = "reading the site's pages and stylesheets together";

    /// <summary>Every finding of the site checks over the program's files - its pages and stylesheets; the rest are passed over.</summary>
    public static IReadOnlyList<AnalysisFinding> Check(IReadOnlyList<string> files) =>
        Check(files.Where(WebSources.IsWeb).Select(SourceFile.Read).OfType<SourceFile>().ToList());

    /// <summary>Every finding of the site checks over files already read - each page read once, however many checks read it.</summary>
    public static IReadOnlyList<AnalysisFinding> Check(IReadOnlyList<SourceFile> read)
    {
        var sources = read.Where(source => WebSources.IsWeb(source.Path)).ToList();
        if (sources.Count == 0) return [];

        var findings = new List<AnalysisFinding>();
        var entriesOfFolders = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources) findings.AddRange(AddressesOf(source, entriesOfFolders));
        findings.AddRange(ClassesNoPageUses(sources));
        findings.AddRange(VariablesNotDefined(sources));
        findings.AddRange(ColoursNearAVariable(sources));
        return findings;
    }

    /// <summary>What a missing file means for the page, by what names it.</summary>
    private static string WhatGoes(string element, string attribute) => (element, attribute) switch
    {
        ("link", _) => "the browser loads nothing for it",
        ("script", _) => "its script never runs",
        ("img" or "input" or "source", _) => "the image is missing from the page",
        ("a" or "area", _) => "following the link leads to a page saying the file was not found",
        _ => "the browser loads nothing for it",
    };

    /// <summary>Each address in a page or stylesheet that names a file not there - or there under other capitals.</summary>
    /// <summary>
    /// Each address in a page or stylesheet that names a file not there - or there under other capitals. Of several a browser
    /// chooses between - a font's files in turn, image-set()'s images, a video's or a sound's sources, tried until one loads -
    /// a missing one is said only when none of them is there.
    /// </summary>
    private static IEnumerable<AnalysisFinding> AddressesOf(SourceFile source, Dictionary<string, string[]> entriesOfFolders)
    {
        var folder = Path.GetDirectoryName(source.Path)!;
        var named = new List<(string Element, string Attribute, string Address, int Line, object? Alternatives)>();

        if (WebSources.PageOf(source) is { } page)
            named.AddRange(WebSources.AddressesIn(page).Select(each => (each.Element.Name, each.Attribute, each.Address, each.Line,
                each.Element.Name == "source" && each.Element.Parent?.Name is "video" or "audio" ? (object?)each.Element.Parent : null)));
        foreach (var sheet in WebSources.StyleSheetsOf(source))
            named.AddRange(sheet.References.Select(reference => ("css", "url", reference.Address, reference.Line,
                reference.Alternatives is { } group ? (object?)(sheet, group) : null)));

        // A group with one file there - or one that names no file here to look for, as another site's - loads that one.
        var groupsThatLoad = named
            .Where(each => each.Alternatives is not null && (WebSources.FileNamed(each.Address, source.Path) is not { } file || File.Exists(file)))
            .Select(each => each.Alternatives!)
            .ToHashSet();
        var groupsSaid = new HashSet<object>();

        foreach (var (element, attribute, address, line, alternatives) in named)
        {
            if (WebSources.FileNamed(address, source.Path) is not { } file) continue;

            var shown = Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/');

            var onDisk = WebSources.NamedOtherwiseOnDisk(file, folder, entriesOfFolders);

            if (!File.Exists(file))
            {
                // Linux tells capitals apart itself: the file is there, and is not found.
                if (onDisk is not null)
                {
                    yield return Finding(CapitalsDiffer, source.Path, line, Severity.Error,
                        $"`{address.Trim()}` is named {onDisk} on disk - this computer tells capitals apart, as a web server on Linux does, and finds no such file, " +
                        $"so {WhatGoes(element, attribute)}");
                }
                else if (alternatives is null)
                {
                    yield return Finding(MissingFile, source.Path, line, Severity.Error,
                        $"`{address.Trim()}` names {shown}, which is not there, so {WhatGoes(element, attribute)}");
                }
                else if (!groupsThatLoad.Contains(alternatives) && groupsSaid.Add(alternatives))
                {
                    var choices = named.Where(each => Equals(each.Alternatives, alternatives)).Select(each => $"`{each.Address.Trim()}`").ToList();
                    yield return Finding(MissingFile, source.Path, line, Severity.Error,
                        $"none of the {choices.Count} files the browser can choose between here is there - {string.Join(", ", choices)} - so it loads none of them");
                }

                continue;
            }

            if (onDisk is not null)
                yield return Finding(CapitalsDiffer, source.Path, line, Severity.Warning,
                    $"`{address.Trim()}` is named {onDisk} on disk - {(OperatingSystem.IsWindows() ? "Windows" : "this computer")} does not mind the different capitals, but a web server that tells " +
                    "capitals apart, as Linux ones do, finds no such file");
        }
    }

    [GeneratedRegex(@"\.(?<name>-?[_a-zA-Z][_a-zA-Z0-9-]*)")]
    private static partial Regex ClassInSelector();

    [GeneratedRegex(@":(?:not|is|where|has|matches|-webkit-any|-moz-any)\(", RegexOptions.IgnoreCase)]
    private static partial Regex SelectorFunction();

    /// <summary>
    /// The classes a selector needs an element to have: those outside :not(), :is(), :where() and :has() - which a rule can
    /// match without - and outside [attribute] tests and quotes.
    /// </summary>
    private static IEnumerable<string> ClassesNeeded(string selector)
    {
        var outside = new char[selector.Length];
        var depth = 0;
        var inBrackets = false;
        var inside = SelectorFunction().Matches(selector).Select(match => match.Index + match.Length - 1).ToHashSet();

        for (var index = 0; index < selector.Length; index++)
        {
            var character = selector[index];
            if (character == '[') inBrackets = true;
            if (character == '(' && (depth > 0 || inside.Contains(index))) depth++;
            outside[index] = depth > 0 || inBrackets ? ' ' : character;
            if (character == ')' && depth > 0) depth--;
            if (character == ']') inBrackets = false;
        }

        return ClassInSelector().Matches(new string(outside)).Select(match => match.Groups["name"].Value);
    }

    /// <summary>
    /// Each class a stylesheet the pages load styles that no page read has on an element - said only when pages were read,
    /// none runs a script that could give an element the class, and none is a template that could write it.
    /// </summary>
    private static IEnumerable<AnalysisFinding> ClassesNoPageUses(IReadOnlyList<SourceFile> sources)
    {
        var pages = sources.Select(source => (Source: source, Page: WebSources.PageOf(source))).Where(each => each.Page is not null).ToList();
        if (pages.Count == 0) yield break;
        // A script - or an onclick="..." on an element - can give an element a class, and a template can write one in.
        var classesCanBeAdded = pages.Any(each => each.Page!.RunsScripts ||
                                                  each.Page.Elements.Any(element => element.Attributes.Any(attribute => attribute.Name.StartsWith("on", StringComparison.Ordinal))) ||
                                                  each.Source.Lines.Any(line => line.Contains("{{") || line.Contains("{%") || line.Contains("<?")));
        if (classesCanBeAdded) yield break;

        var used = pages
            .SelectMany(each => each.Page!.Elements)
            .SelectMany(element => (element.Attribute("class") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.Ordinal);
        var pageNames = string.Join(", ", pages.Select(each => Path.GetFileName(each.Source.Path)).Take(5)) + (pages.Count > 5 ? $" and {pages.Count - 5} more" : "");
        var loaded = Loaded(pages.Select(each => each.Source), sources);

        foreach (var source in sources.Where(source => WebSources.IsHtml(source.Path) || loaded.Contains(source.Path)))
        {
            var unused = new List<(string Name, int Line)>();
            var alreadyUnused = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in WebSources.StyleSheetsOf(source).SelectMany(sheet => sheet.Rules))
            {
                // A selector with an escaped character - .md\:flex - names a class this reading would cut short.
                if (rule.Kind != CssRuleKind.Style || rule.Selector.StartsWith('<') || rule.Selector.StartsWith('@') || rule.Selector.Contains('\\')) continue;

                foreach (var name in ClassesNeeded(rule.Selector))
                    if (!used.Contains(name) && alreadyUnused.Add(name))
                        unused.Add((name, rule.Line));
            }

            // A few are said one by one; many - a framework's stylesheet, made for every page that might use it - once, together.
            if (unused.Count <= MostUnusedClassesSaidOneByOne)
            {
                foreach (var (name, line) in unused)
                    yield return Finding(ClassUnused, source.Path, line, Severity.Suggestion,
                        $"`.{name}` is styled here, but no element in the pages read - {pageNames} - has the class {name}", Confidence.Likely);
                continue;
            }

            var named = string.Join(", ", unused.Take(MostUnusedClassesSaidOneByOne).Select(each => $"`.{each.Name}`"));
            var where = WebSources.IsHtml(source.Path) ? "this page's style elements" : "this stylesheet";
            yield return Finding(ClassUnused, source.Path, unused[0].Line, Severity.Suggestion,
                $"{unused.Count} classes styled in {where} are on no element in the pages read - {pageNames}: {named} and {unused.Count - MostUnusedClassesSaidOneByOne} more",
                Confidence.Likely);
        }
    }

    /// <summary>How many classes no page uses are said one by one, at their own lines, before they are said together.</summary>
    public const int MostUnusedClassesSaidOneByOne = 3;

    /// <summary>The stylesheets the pages load, and those they import in turn - each read from the files already read, when it is one of them.</summary>
    private static HashSet<string> Loaded(IEnumerable<SourceFile> pages, IReadOnlyList<SourceFile> read)
    {
        var readByPath = read.GroupBy(source => source.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var waiting = new Queue<SourceFile>(pages);
        while (waiting.Count > 0)
        {
            foreach (var linked in WebSources.LinkedWebFiles(waiting.Dequeue()).Where(WebSources.IsCss))
            {
                if (!loaded.Add(linked)) continue;
                if ((readByPath.GetValueOrDefault(linked) ?? SourceFile.Read(linked)) is { } stylesheet) waiting.Enqueue(stylesheet);
            }
        }

        return loaded;
    }

    private static AnalysisFinding Finding(string checkId, string file, int line, Severity severity, string message, Confidence confidence = Confidence.Certain) =>
        new(checkId, new SourceSpan(file, line), message, severity, confidence, FindingKind.Logic, FoundBy);
}
