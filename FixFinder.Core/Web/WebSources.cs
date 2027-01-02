using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web;

/// <summary>
/// A page's or a stylesheet's files read once, however many checks read them: the page's elements, and every stylesheet in
/// it - each style element, and each style attribute - or the stylesheet the file is.
/// </summary>
public static partial class WebSources
{
    private static readonly ConditionalWeakTable<SourceFile, HtmlPage> Pages = new();
    private static readonly ConditionalWeakTable<SourceFile, IReadOnlyList<StyleSheet>> Sheets = new();

    public static bool IsHtml(string path) => Path.GetExtension(path).ToLowerInvariant() is ".html" or ".htm";

    public static bool IsCss(string path) => Path.GetExtension(path).Equals(".css", StringComparison.OrdinalIgnoreCase);

    public static bool IsWeb(string path) => IsHtml(path) || IsCss(path);

    /// <summary>
    /// The page a file holds, or null for a file that is not HTML: read as a Vue component's template when it is one, as an
    /// Angular component's when it is one, and otherwise as a browser reads a page.
    /// </summary>
    public static HtmlPage? PageOf(SourceFile source) => IsHtml(source.Path) ? Pages.GetValue(source, read => HtmlPage.Read(read.Lines, SyntaxOf(read))) : null;

    private static TemplateSyntax SyntaxOf(SourceFile page) =>
        VueFile.IsTemplateOfAComponent(page.Path) ? TemplateSyntax.Vue : AngularComponents.IsTemplate(page) ? TemplateSyntax.Angular : TemplateSyntax.Html;

    /// <summary>
    /// Every stylesheet in the file: the whole of a .css file; for a page, each style element's CSS and each style attribute,
    /// read as a rule whose selector is the element it is on.
    /// </summary>
    public static IReadOnlyList<StyleSheet> StyleSheetsOf(SourceFile source) => Sheets.GetValue(source, read =>
    {
        if (IsCss(read.Path)) return [StyleSheet.Read(string.Join("\n", read.Lines))];
        if (PageOf(read) is not { } page) return [];

        var sheets = page.StyleSheets.Select(block => StyleSheet.Read(block.Css, block.Line)).ToList();
        foreach (var element in page.Elements)
            foreach (var style in element.Attributes.Where(attribute => attribute.Name == "style" && attribute.Value is { Length: > 0 }))
                sheets.Add(StyleSheet.ReadDeclarations(style.Value!, style.Line, $"<{element.Name}>"));

        return sheets;
    });

    /// <summary>A scheme - https:, mailto:, data: - at the start of an address.</summary>
    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.-]*:")]
    private static partial Regex Scheme();

    /// <summary>
    /// The file an address in a page or a stylesheet names on this computer: relative to the file it is in, with its ?query and
    /// #part taken off. Null for an address that names no file here to look for - another site, an email, data, a part of the
    /// same page, a folder, one starting at the site's own top (/), whose folder is not known here, or one made by a template
    /// ({{ }}, {% %}, ${ }).
    /// </summary>
    public static string? FileNamed(string address, string inFile)
    {
        var written = address.Trim();
        if (written.Length == 0 || written.StartsWith('#') || written.StartsWith('/') || written.StartsWith('\\') || Scheme().IsMatch(written)) return null;
        if (written.IndexOfAny(['{', '}', '<', '>', '$']) >= 0) return null;

        var cut = written.IndexOfAny(['?', '#']);
        var path = cut >= 0 ? written[..cut] : written;
        if (path.Length == 0 || path.EndsWith('/')) return null;

        try
        {
            path = Uri.UnescapeDataString(path);
            var full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(inFile)!, path.Replace('/', Path.DirectorySeparatorChar)));
            return Directory.Exists(full) ? null : full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or UriFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// The name a file has on disk, folder by folder from <paramref name="from"/>, where that differs from how the address writes
    /// it only in capitals - or null when it does not, or there is no such file.
    /// </summary>
    /// <param name="entriesOfFolders">What each folder holds, kept between calls so a folder is listed once however many addresses name a file in it.</param>
    public static string? NamedOtherwiseOnDisk(string file, string from, Dictionary<string, string[]>? entriesOfFolders = null)
    {
        if (OperatingSystem.IsWindows() && !File.Exists(file)) return null;

        var relative = Path.GetRelativePath(from, file);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return null;

        var folder = from;
        var actual = new List<string>();
        foreach (var part in relative.Split(Path.DirectorySeparatorChar))
        {
            entriesOfFolders ??= [];
            if (!entriesOfFolders.TryGetValue(folder, out var entries))
                entriesOfFolders[folder] = entries = Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().ToArray();

            var match = entries.Contains(part) ? part : entries.FirstOrDefault(entry => string.Equals(entry, part, StringComparison.OrdinalIgnoreCase));
            if (match is null) return null;
            actual.Add(match);
            folder = Path.Combine(folder, match);
        }

        if (!File.Exists(folder)) return null;

        var onDisk = string.Join('/', actual);
        return string.Equals(onDisk, relative.Replace(Path.DirectorySeparatorChar, '/'), StringComparison.Ordinal) ? null : onDisk;
    }

    /// <summary>Each address a page names, with the element and attribute that name it and its line.</summary>
    public static IEnumerable<(HtmlElement Element, string Attribute, string Address, int Line)> AddressesIn(HtmlPage page)
    {
        foreach (var element in page.Elements)
        {
            foreach (var attribute in element.Attributes)
            {
                if (attribute.Value is not { } value) continue;

                var names = (element.Name, attribute.Name) switch
                {
                    ("link" or "a" or "area", "href") => true,
                    ("script" or "img" or "iframe" or "embed" or "audio" or "video" or "source" or "track", "src") => true,
                    ("input", "src") => element.Attribute("type")?.Trim().Equals("image", StringComparison.OrdinalIgnoreCase) == true,
                    ("video", "poster") or ("object", "data") => true,
                    ("img" or "source", "srcset") => true,
                    _ => false,
                };
                if (!names) continue;

                if (attribute.Name == "srcset")
                {
                    foreach (var candidate in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        yield return (element, attribute.Name, candidate.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0], attribute.Line);
                    continue;
                }

                yield return (element, attribute.Name, value, attribute.Line);
            }
        }
    }

    /// <summary>The pages and stylesheets of a site a page or stylesheet leads to: the stylesheets it loads, the pages it links to, and those a stylesheet imports.</summary>
    public static IEnumerable<string> LinkedWebFiles(string file) =>
        SourceFile.Read(file) is { } source ? LinkedWebFiles(source) : [];

    /// <summary>The pages and stylesheets a page or stylesheet already read leads to.</summary>
    public static IEnumerable<string> LinkedWebFiles(SourceFile source)
    {
        var file = source.Path;

        IEnumerable<string> addresses = PageOf(source) is { } page
            ? AddressesIn(page).Where(each => each.Element.Name is "link" or "a" or "area" or "iframe").Select(each => each.Address)
                .Concat(StyleSheetsOf(source).SelectMany(sheet => sheet.References).Select(reference => reference.Address))
            : StyleSheetsOf(source).SelectMany(sheet => sheet.References).Select(reference => reference.Address);

        foreach (var address in addresses)
            if (FileNamed(address, file) is { } named && IsWeb(named) && File.Exists(named))
                yield return named;
    }
}
