using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace FixFinder.Core.Web;

/// <summary>
/// What Tailwind CSS's utility classes set, for those whose CSS its documentation gives - p-4 sets padding, text-center sets
/// text-align - and whether a file belongs to a project that uses Tailwind: a tailwind.config file, tailwindcss in its
/// package.json, a stylesheet that imports it, or a page that loads it from Tailwind's own CDN.
/// </summary>
/// <remarks>
/// A class is known here only when its whole name is one of Tailwind's own, as its documentation writes it for version 3
/// and version 4 alike: a name of a project's own, a plugin's, or one Tailwind reads by what its value is - text-[14px] and
/// text-[#333] set different properties - is not, and is never said to clash with anything.
/// </remarks>
public static partial class TailwindClasses
{
    /// <summary>Each class whose whole name sets one set of properties, by that set's name.</summary>
    private static readonly Dictionary<string, string> Keywords = Build(
        ("display", ["block", "inline-block", "inline", "flex", "inline-flex", "grid", "inline-grid", "hidden", "table", "inline-table",
            "table-row", "table-cell", "table-caption", "table-column", "table-column-group", "table-footer-group", "table-header-group",
            "table-row-group", "contents", "flow-root", "list-item"]),
        ("position", ["static", "fixed", "absolute", "relative", "sticky"]),
        ("visibility", ["visible", "invisible", "collapse"]),
        ("text-align", ["text-left", "text-center", "text-right", "text-justify", "text-start", "text-end"]),
        ("text-transform", ["uppercase", "lowercase", "capitalize", "normal-case"]),
        ("font-style", ["italic", "not-italic"]),
        ("font-weight", ["font-thin", "font-extralight", "font-light", "font-normal", "font-medium", "font-semibold", "font-bold", "font-extrabold", "font-black"]),
        ("font-family", ["font-sans", "font-serif", "font-mono"]),
        ("flex-direction", ["flex-row", "flex-row-reverse", "flex-col", "flex-col-reverse"]),
        ("flex-wrap", ["flex-wrap", "flex-wrap-reverse", "flex-nowrap"]),
        ("flex", ["flex-1", "flex-auto", "flex-initial", "flex-none"]),
        ("flex-grow", ["grow", "grow-0"]),
        ("flex-shrink", ["shrink", "shrink-0"]),
        ("justify-content", ["justify-start", "justify-end", "justify-center", "justify-between", "justify-around", "justify-evenly", "justify-stretch", "justify-normal"]),
        ("align-items", ["items-start", "items-end", "items-center", "items-baseline", "items-stretch"]),
        ("align-self", ["self-auto", "self-start", "self-end", "self-center", "self-stretch", "self-baseline"]),
        ("overflow", ["overflow-auto", "overflow-hidden", "overflow-clip", "overflow-visible", "overflow-scroll"]),
        ("overflow-x", ["overflow-x-auto", "overflow-x-hidden", "overflow-x-clip", "overflow-x-visible", "overflow-x-scroll"]),
        ("overflow-y", ["overflow-y-auto", "overflow-y-hidden", "overflow-y-clip", "overflow-y-visible", "overflow-y-scroll"]),
        ("white-space", ["whitespace-normal", "whitespace-nowrap", "whitespace-pre", "whitespace-pre-line", "whitespace-pre-wrap", "whitespace-break-spaces"]),
        ("text-decoration-line", ["underline", "overline", "line-through", "no-underline"]),
        ("pointer-events", ["pointer-events-none", "pointer-events-auto"]),
        ("user-select", ["select-none", "select-text", "select-all", "select-auto"]),
        ("box-sizing", ["box-border", "box-content"]),
        ("float", ["float-left", "float-right", "float-none", "float-start", "float-end"]),
        ("object-fit", ["object-contain", "object-cover", "object-fill", "object-none", "object-scale-down"]),
        ("border-style", ["border-solid", "border-dashed", "border-dotted", "border-double", "border-hidden", "border-none"]),
        ("border-width", ["border", "border-0", "border-2", "border-4", "border-8"]),
        ("border-radius", ["rounded", "rounded-none", "rounded-xs", "rounded-sm", "rounded-md", "rounded-lg", "rounded-xl", "rounded-2xl", "rounded-3xl",
            "rounded-4xl", "rounded-full"]),
        ("box-shadow", ["shadow", "shadow-2xs", "shadow-xs", "shadow-sm", "shadow-md", "shadow-lg", "shadow-xl", "shadow-2xl", "shadow-inner", "shadow-none"]),
        ("font-size line-height", ["text-xs", "text-sm", "text-base", "text-lg", "text-xl", "text-2xl", "text-3xl", "text-4xl", "text-5xl", "text-6xl",
            "text-7xl", "text-8xl", "text-9xl"]),
        ("aspect-ratio", ["aspect-auto", "aspect-square", "aspect-video"]));

    private static Dictionary<string, string> Build(params (string Properties, string[] Classes)[] groups)
    {
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (properties, classes) in groups)
            foreach (var name in classes) known[name] = properties;
        return known;
    }

    /// <summary>
    /// The spacing scale Tailwind's documentation gives for version 3, which version 4 makes too - p-4, mt-0.5, gap-px - each a
    /// value a class with a size after it can end in.
    /// </summary>
    private const string Spacing = "0|0.5|1|1.5|2|2.5|3|3.5|4|5|6|7|8|9|10|11|12|14|16|20|24|28|32|36|40|44|48|52|56|60|64|72|80|96|px";

    /// <summary>The fractions of version 3's scale - w-1/2, basis-3/4 - which version 4 makes too.</summary>
    private const string Fractions = "1/2|1/3|2/3|1/4|2/4|3/4|1/5|2/5|3/5|4/5|1/6|2/6|3/6|4/6|5/6|1/12|2/12|3/12|4/12|5/12|6/12|7/12|8/12|9/12|10/12|11/12";

    private const string OneToTwelve = "1|2|3|4|5|6|7|8|9|10|11|12";

    /// <summary>
    /// The start of each class whose value comes after it - p-4, -mt-2, w-1/2, gap-x-[3px] - the properties it sets, and the
    /// values Tailwind's documentation gives it, besides one of its own written in [ ].
    /// </summary>
    private static readonly (string Prefix, string Properties, Regex Values)[] Valued =
    [
        Of("p", "padding-top padding-right padding-bottom padding-left", Spacing), Of("px", "padding-left padding-right", Spacing),
        Of("py", "padding-top padding-bottom", Spacing), Of("pt", "padding-top", Spacing), Of("pr", "padding-right", Spacing),
        Of("pb", "padding-bottom", Spacing), Of("pl", "padding-left", Spacing), Of("ps", "padding-inline-start", Spacing), Of("pe", "padding-inline-end", Spacing),
        Of("m", "margin-top margin-right margin-bottom margin-left", Spacing + "|auto"), Of("mx", "margin-left margin-right", Spacing + "|auto"),
        Of("my", "margin-top margin-bottom", Spacing + "|auto"), Of("mt", "margin-top", Spacing + "|auto"), Of("mr", "margin-right", Spacing + "|auto"),
        Of("mb", "margin-bottom", Spacing + "|auto"), Of("ml", "margin-left", Spacing + "|auto"), Of("ms", "margin-inline-start", Spacing + "|auto"),
        Of("me", "margin-inline-end", Spacing + "|auto"),
        Of("w", "width", Spacing + "|" + Fractions + "|auto|full|screen|svw|lvw|dvw|min|max|fit"),
        Of("h", "height", Spacing + "|" + Fractions + "|auto|full|screen|svh|lvh|dvh|min|max|fit"),
        Of("min-w", "min-width", Spacing + "|full|min|max|fit"),
        Of("max-w", "max-width", "none|xs|sm|md|lg|xl|2xl|3xl|4xl|5xl|6xl|7xl|full|min|max|fit|prose|screen-sm|screen-md|screen-lg|screen-xl|screen-2xl"),
        Of("min-h", "min-height", Spacing + "|full|screen|svh|lvh|dvh|min|max|fit"),
        Of("max-h", "max-height", Spacing + "|none|full|screen|svh|lvh|dvh|min|max|fit"),
        Of("size", "width height", Spacing + "|" + Fractions + "|auto|full|min|max|fit"),
        Of("gap", "gap", Spacing), Of("gap-x", "column-gap", Spacing), Of("gap-y", "row-gap", Spacing),
        Of("inset", "top right bottom left", Spacing + "|auto|full|1/2|1/3|2/3|1/4|2/4|3/4"), Of("inset-x", "left right", Spacing + "|auto|full|1/2|1/3|2/3|1/4|2/4|3/4"),
        Of("inset-y", "top bottom", Spacing + "|auto|full|1/2|1/3|2/3|1/4|2/4|3/4"), Of("top", "top", Spacing + "|auto|full|1/2|1/3|2/3|1/4|2/4|3/4"),
        Of("right", "right", Spacing + "|auto|full|1/2|1/3|2/3|1/4|2/4|3/4"), Of("bottom", "bottom", Spacing + "|auto|full|1/2|1/3|2/3|1/4|2/4|3/4"),
        Of("left", "left", Spacing + "|auto|full|1/2|1/3|2/3|1/4|2/4|3/4"),
        Of("z", "z-index", "0|10|20|30|40|50|auto"), Of("order", "order", OneToTwelve + "|first|last|none"),
        Of("opacity", "opacity", "0|5|10|15|20|25|30|35|40|45|50|55|60|65|70|75|80|85|90|95|100"),
        Of("leading", "line-height", "3|4|5|6|7|8|9|10|none|tight|snug|normal|relaxed|loose"),
        Of("tracking", "letter-spacing", "tighter|tight|normal|wide|wider|widest"),
        Of("grid-cols", "grid-template-columns", OneToTwelve + "|none|subgrid"), Of("grid-rows", "grid-template-rows", OneToTwelve + "|none|subgrid"),
        Of("col-span", "grid-column", OneToTwelve + "|full"), Of("row-span", "grid-row", OneToTwelve + "|full"),
        Of("basis", "flex-basis", Spacing + "|" + Fractions + "|auto|full"),
    ];

    private static (string, string, Regex) Of(string prefix, string properties, string values) =>
        (prefix, properties, new Regex($@"^(?:{values.Replace(".", @"\.", StringComparison.Ordinal)}|\[[^\]\s]+\])$", RegexOptions.CultureInvariant));

    /// <summary>Tailwind's colours that come in shades - red-500 - as its documentation lists them for version 3 and version 4.</summary>
    private static readonly HashSet<string> ColourNames = new(StringComparer.Ordinal)
    {
        "slate", "gray", "zinc", "neutral", "stone", "red", "orange", "amber", "yellow", "lime", "green", "emerald", "teal", "cyan", "sky", "blue",
        "indigo", "violet", "purple", "fuchsia", "pink", "rose",
    };

    [GeneratedRegex(@"^(?:(?<colour>[a-z]+)-(?:50|100|200|300|400|500|600|700|800|900|950)|(?<plain>white|black|transparent|current|inherit))(?:/\d+)?$")]
    private static partial Regex Colour();

    /// <summary>
    /// The properties a class sets, as Tailwind's documentation says - "padding-top padding-right padding-bottom padding-left" for
    /// p-4 - or null for a class not known here. A variant before it - md:, hover: - and a ! that makes it important are kept
    /// apart in <paramref name="variants"/>: two classes clash only under the same ones.
    /// </summary>
    public static string? PropertiesOf(string written, out string variants)
    {
        var lastColon = LastColonOutsideBrackets(written);
        variants = lastColon < 0 ? "" : written[..(lastColon + 1)];
        var name = written[(lastColon + 1)..];
        if (name.StartsWith('!') || name.EndsWith('!'))
        {
            variants += "!";
            name = name.Trim('!');
        }

        if (Keywords.TryGetValue(name, out var properties)) return properties;

        var negative = name.StartsWith('-');
        var unsigned = negative ? name[1..] : name;
        foreach (var (prefix, valued, values) in Valued.OrderByDescending(each => each.Prefix.Length))
        {
            if (!unsigned.StartsWith(prefix + "-", StringComparison.Ordinal)) continue;
            // Only margins, insets, z-index and order are made with a - before them: -mt-2, -top-4.
            if (negative && !(prefix.StartsWith('m') && prefix.Length <= 2 || prefix.StartsWith("inset", StringComparison.Ordinal) ||
                              prefix is "top" or "right" or "bottom" or "left" or "z" or "order")) return null;
            if (values.IsMatch(unsigned[(prefix.Length + 1)..])) return valued;
        }

        if (negative) return null;
        if (name.StartsWith("text-", StringComparison.Ordinal) && IsColour(name["text-".Length..])) return "color";
        if (name.StartsWith("bg-", StringComparison.Ordinal) && IsColour(name["bg-".Length..])) return "background-color";
        if (name.StartsWith("border-", StringComparison.Ordinal) && IsColour(name["border-".Length..])) return "border-color";
        return null;
    }

    private static bool IsColour(string value) =>
        Colour().Match(value) is { Success: true } colour && (colour.Groups["plain"].Success || ColourNames.Contains(colour.Groups["colour"].Value));

    private static int LastColonOutsideBrackets(string written)
    {
        var depth = 0;
        var last = -1;
        for (var at = 0; at < written.Length; at++)
        {
            if (written[at] is '[' or '(') depth++;
            else if (written[at] is ']' or ')') depth--;
            else if (written[at] == ':' && depth == 0) last = at;
        }

        return last;
    }

    /// <summary>Whether a class name is one of Tailwind's own, as far as is known here.</summary>
    public static bool IsKnown(string written) => PropertiesOf(written, out _) is not null;

    // ---- whether a project uses Tailwind ----

    private static readonly ConcurrentDictionary<string, (bool Uses, bool Safelists)> FoldersBefore = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"""(?:tailwindcss|@tailwindcss/[\w-]+)""\s*:")]
    private static partial Regex TailwindInPackage();

    [GeneratedRegex(@"@import\s+(?:url\()?\s*[""']tailwindcss(?:/[\w./-]+)?[""']|@tailwind\s+(?:base|components|utilities)\b")]
    private static partial Regex TailwindInStylesheet();

    /// <summary>
    /// Whether the file belongs to a project that uses Tailwind: in its folder or one above it, up to the folder of its
    /// package.json, a tailwind.config file, a package.json naming tailwindcss, or a stylesheet that imports it.
    /// </summary>
    public static bool UsesTailwind(string file) => ProjectOf(file).Uses;

    /// <summary>
    /// Whether the project's Tailwind may be told to make classes no file writes whole: a safelist in its tailwind.config, or a
    /// stylesheet's @source inline(...).
    /// </summary>
    public static bool MayMakeClassesNotWritten(string file) => ProjectOf(file).Safelists;

    private static (bool Uses, bool Safelists) ProjectOf(string file)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(file));
        return folder is null ? (false, false) : FoldersBefore.GetOrAdd(folder, Looking);
    }

    private static (bool Uses, bool Safelists) Looking(string folder)
    {
        var uses = false;
        var safelists = false;
        for (var (current, depth) = (new DirectoryInfo(folder), 0); current is not null && depth < 8; current = current.Parent, depth++)
        {
            try
            {
                foreach (var config in current.EnumerateFiles("tailwind.config.*"))
                {
                    uses = true;
                    if (ReadSmall(config.FullName) is { } text && text.Contains("safelist", StringComparison.Ordinal)) safelists = true;
                }

                foreach (var stylesheet in current.EnumerateFiles("*.css").Take(50))
                {
                    if (ReadSmall(stylesheet.FullName) is not { } text || !TailwindInStylesheet().IsMatch(text)) continue;
                    uses = true;
                    if (text.Contains("@source inline(", StringComparison.Ordinal)) safelists = true;
                }

                var package = Path.Combine(current.FullName, "package.json");
                if (File.Exists(package))
                {
                    if (ReadSmall(package) is { } text && TailwindInPackage().IsMatch(text)) uses = true;
                    break;
                }

                if (Directory.Exists(Path.Combine(current.FullName, ".git"))) break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                break;
            }
        }

        return (uses, safelists);
    }

    private static string? ReadSmall(string file)
    {
        try
        {
            return new FileInfo(file).Length <= 512 * 1024 ? File.ReadAllText(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether a page loads Tailwind from its own CDN - the Play CDN, or @tailwindcss/browser - which makes the classes as the page runs.</summary>
    public static bool LoadsTailwind(HtmlPage page) =>
        page.ElementsNamed("script").Any(script => script.Attribute("src") is { } address &&
            (address.Contains("cdn.tailwindcss.com", StringComparison.OrdinalIgnoreCase) || address.Contains("@tailwindcss/browser", StringComparison.OrdinalIgnoreCase)));
}
