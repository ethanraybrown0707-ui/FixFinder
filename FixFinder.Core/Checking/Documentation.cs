namespace FixFinder.Core.Checking;

/// <summary>Where to read more about what a finding is about, and what to call that place.</summary>
/// <param name="SiteName">The documentation being offered, named so the reader knows where they are being sent.</param>
/// <param name="Term">What will be searched for.</param>
public sealed record FurtherReading(string SiteName, string Term, string Url);

/// <summary>
/// Sends a reader to the official documentation for the language they are writing in.
/// </summary>
/// <remarks>
/// These are searches, never deep links to particular pages. A link to a specific page is a claim that the page exists
/// and says what it is being cited for, and pages move; a search on the official site cannot be wrong about anything,
/// and if it finds nothing then nothing false was said. Every address here was fetched and checked rather than
/// remembered - one that looked obvious turned out to be a 404 and is not in this list.
/// <para>
/// Only languages with a documentation search that was actually verified appear. A language missing from here gets no
/// link rather than a guessed one.
/// </para>
/// </remarks>
public static class Documentation
{
    private sealed record Site(string Name, string Before, string After = "");

    /// <summary>The official documentation search for each language, by the extension of the file being checked.</summary>
    private static readonly Dictionary<string, Site> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".py"] = new("the Python documentation", "https://docs.python.org/3/search.html?q="),
        [".pyw"] = new("the Python documentation", "https://docs.python.org/3/search.html?q="),

        [".js"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
        [".mjs"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
        [".cjs"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
        [".jsx"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),

        [".cs"] = new("Microsoft Learn", "https://learn.microsoft.com/en-us/search/?terms="),

        [".c"] = new("cppreference", "https://en.cppreference.com/w/index.php?search="),
        [".h"] = new("cppreference", "https://en.cppreference.com/w/index.php?search="),
        [".cpp"] = new("cppreference", "https://en.cppreference.com/w/index.php?search="),
        [".cc"] = new("cppreference", "https://en.cppreference.com/w/index.php?search="),
        [".cxx"] = new("cppreference", "https://en.cppreference.com/w/index.php?search="),
        [".hpp"] = new("cppreference", "https://en.cppreference.com/w/index.php?search="),

        [".go"] = new("the Go package documentation", "https://pkg.go.dev/search?q="),

        [".java"] = new("the Oracle Java documentation", "https://docs.oracle.com/search/?q="),

        [".html"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
        [".htm"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
        [".css"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
        [".scss"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
        [".vue"] = new("MDN Web Docs", "https://developer.mozilla.org/en-US/search?q="),
    };

    /// <summary>
    /// The kinds of file whose site documents only some of their findings - MDN documents a Sass stylesheet's CSS properties,
    /// and not Sass, whose own site has no search to send anybody to - so a finding there gets a link only when what it is
    /// about is looked up below.
    /// </summary>
    private static readonly HashSet<string> OnlyWhatIsLookedUp = new(StringComparer.OrdinalIgnoreCase) { ".scss" };

    /// <summary>
    /// A framework's own checks - JSX's, React's, Vue's, Angular's and Tailwind's, and those reading an app's components
    /// together - get no link: MDN documents the HTML, CSS and JavaScript the other findings in their files are about, and the
    /// frameworks' own sites have no search address to send anybody to - react.dev/search?q= is not there, and vuejs.org,
    /// angular.dev and tailwindcss.com search in the page.
    /// </summary>
    private static readonly string[] FrameworkPrefixes = ["jsx-", "react-", "vue-", "angular-", "tailwind-", "frontend-"];

    private static bool IsJsxsOwn(Finding finding) =>
        FrameworkPrefixes.Any(prefix => finding.RuleId.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>Where to read more about this finding, or null when there is nowhere reliable to send anybody.</summary>
    public static FurtherReading? For(Finding finding)
    {
        if (!ByExtension.TryGetValue(Path.GetExtension(finding.File), out var site)) return null;
        if (OnlyWhatIsLookedUp.Contains(Path.GetExtension(finding.File)) && !LookedUpAs.ContainsKey((finding.RuleId, Guides.Guidebook.LanguageName(finding.File)))) return null;
        if (IsJsxsOwn(finding)) return null;
        if (Subject(finding) is not { Length: > 0 } term) return null;

        return new FurtherReading(site.Name, term, site.Before + Uri.EscapeDataString(term) + site.After);
    }

    /// <summary>
    /// What this finding is about, in the words the documentation would use: what the language called the failure, or
    /// failing that, what the rule that found it is named after.
    /// </summary>
    private static string? Subject(Finding finding)
    {
        if (finding.Error?.ShortExceptionType is { Length: > 0 } thrown) return thrown;
        if (finding.Error?.ErrorCode is { Length: > 0 } code) return code;

        var rule = finding.RuleId;
        if (LookedUpAs.TryGetValue((rule, Guides.Guidebook.LanguageName(finding.File)), out var named)) return named;

        // Rule names read as what they are about once the language prefix is off: analysis-division-by-zero.
        if (rule.Length == 0) return null;

        var withoutPrefix = rule.Split('-', 2) is [var first, var rest] && Prefixes.Contains(first) ? rest : rule;
        var words = withoutPrefix.Replace('-', ' ').Trim();

        return words.Length < 3 ? null : words;
    }

    /// <summary>
    /// Where the useful thing to read about is what the fix uses rather than what the rule is called: a loop that searches
    /// a list is sped up with the language's set, so that is what is looked up.
    /// </summary>
    private static readonly Dictionary<(string Rule, string Language), string> LookedUpAs = new()
    {
        [("analysis-repeated-search", "Python")] = "set",
        [("efficiency-repeated-calls", "Python")] = "functools.cache",
        [("efficiency-repeated-calls", "JavaScript")] = "Map",
        [("analysis-repeated-search", "Java")] = "HashSet",
        [("analysis-repeated-search", "C#")] = "HashSet",
        [("analysis-repeated-search", "JavaScript")] = "Set",
        [("analysis-text-built-in-loop", "Java")] = "StringBuilder",
        [("analysis-text-built-in-loop", "C#")] = "StringBuilder",
        [("analysis-list-front-in-loop", "Python")] = "deque",
        [("analysis-sort-in-loop", "Python")] = "sorted",
        [("analysis-list-front-in-loop", "Java")] = "ArrayDeque",
        [("analysis-list-front-in-loop", "C#")] = "Queue",

        // A page's and a stylesheet's checks, each looked up as what MDN calls the thing it is about.
        [("css-unknown-property", "CSS")] = "CSS properties", [("css-unknown-property", "HTML")] = "CSS properties",
        [("scss-unknown-property", "SCSS")] = "CSS properties",
        [("css-no-colon", "CSS")] = "CSS syntax", [("css-no-colon", "HTML")] = "CSS syntax",
        [("css-length-without-unit", "CSS")] = "CSS length", [("css-length-without-unit", "HTML")] = "CSS length",
        [("css-hex-colour-wrong-length", "CSS")] = "hex-color", [("css-hex-colour-wrong-length", "HTML")] = "hex-color",
        [("css-unknown-colour", "CSS")] = "named-color", [("css-unknown-colour", "HTML")] = "named-color",
        [("css-missing-semicolon", "CSS")] = "CSS syntax", [("css-missing-semicolon", "HTML")] = "CSS syntax",
        [("css-block-never-closed", "CSS")] = "CSS syntax", [("css-block-never-closed", "HTML")] = "CSS syntax",
        [("css-brace-closes-nothing", "CSS")] = "CSS syntax", [("css-brace-closes-nothing", "HTML")] = "CSS syntax",
        [("css-property-set-twice", "CSS")] = "cascade", [("css-property-set-twice", "HTML")] = "cascade",
        [("css-rule-overridden-later", "CSS")] = "cascade", [("css-rule-overridden-later", "HTML")] = "cascade",
        [("css-wider-than-phone", "CSS")] = "media queries", [("css-wider-than-phone", "HTML")] = "media queries",
        [("css-z-index-unpositioned", "CSS")] = "z-index", [("css-z-index-unpositioned", "HTML")] = "z-index",
        [("css-z-index-far-above", "CSS")] = "stacking context", [("css-z-index-far-above", "HTML")] = "stacking context",
        [("css-moved-off-screen", "CSS")] = "display", [("css-moved-off-screen", "HTML")] = "display",
        [("css-fixed-height-clips", "CSS")] = "overflow", [("css-fixed-height-clips", "HTML")] = "overflow",
        [("css-low-contrast", "CSS")] = "color contrast", [("css-low-contrast", "HTML")] = "color contrast",
        [("html-never-closed", "HTML")] = "HTML elements reference", [("html-closes-nothing", "HTML")] = "HTML elements reference",
        [("html-slash-does-not-close", "HTML")] = "void element", [("html-block-inside-paragraph", "HTML")] = "p element", [("html-attribute-twice", "HTML")] = "HTML attribute",
        [("html-id-used-twice", "HTML")] = "id", [("html-label-for-nothing", "HTML")] = "label",
        [("html-control-inside-control", "HTML")] = "interactive content", [("html-list-item-outside-list", "HTML")] = "li",
        [("html-heading-level-skipped", "HTML")] = "heading elements", [("html-image-without-alt", "HTML")] = "img alt",
        [("html-control-without-label", "HTML")] = "label", [("html-button-without-text", "HTML")] = "button",
        [("html-link-without-text", "HTML")] = "a element", [("html-no-doctype", "HTML")] = "quirks mode",
        [("html-no-language", "HTML")] = "lang", [("html-no-title", "HTML")] = "title element",
        [("html-no-viewport", "HTML")] = "viewport meta tag",
        [("web-missing-file", "HTML")] = "URL", [("web-missing-file", "CSS")] = "url()",
        [("web-capitals-differ", "HTML")] = "URL", [("web-capitals-differ", "CSS")] = "url()",
        [("web-class-unused", "HTML")] = "class selectors", [("web-class-unused", "CSS")] = "class selectors",
        [("web-variable-not-defined", "HTML")] = "var()", [("web-variable-not-defined", "CSS")] = "var()",
        [("web-colour-near-a-variable", "HTML")] = "custom properties", [("web-colour-near-a-variable", "CSS")] = "custom properties",
        [("web-wider-than-screen", "HTML")] = "responsive design", [("web-control-out-of-reach", "HTML")] = "position",
        [("web-text-cut-off", "HTML")] = "text-overflow", [("web-controls-overlap", "HTML")] = "stacking context",
        [("web-contrast-too-low", "HTML")] = "color contrast", [("web-image-not-drawn", "HTML")] = "img element",
        [("web-focus-not-visible", "HTML")] = ":focus-visible", [("web-keyboard-trap", "HTML")] = "keyboard accessible",
        [("web-no-accessible-name", "HTML")] = "accessible name",
        [("html-aria-role-unknown", "HTML")] = "ARIA roles", [("html-aria-attribute-unknown", "HTML")] = "ARIA attributes",
        [("html-aria-points-to-nothing", "HTML")] = "aria-labelledby", [("html-aria-hidden-focusable", "HTML")] = "aria-hidden",
        [("html-tabindex-positive", "HTML")] = "tabindex", [("html-click-without-keyboard", "HTML")] = "keyboard accessible",
        [("css-focus-outline-removed", "CSS")] = ":focus-visible", [("css-focus-outline-removed", "HTML")] = ":focus-visible",
        [("web-page-orphaned", "HTML")] = "a element", [("web-page-unreachable", "HTML")] = "a element", [("web-page-deep", "HTML")] = "nav element",
        [("web-link-to-missing-part", "HTML")] = "URL fragment", [("web-link-goes-nowhere", "HTML")] = "a element",
        [("web-form-goes-nowhere", "HTML")] = "form action", [("web-nav-named-differently", "HTML")] = "nav element",
        [("web-page-dead-end", "HTML")] = "a element",
    };

    private static readonly HashSet<string> Prefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "analysis", "logic", "python", "java", "csharp", "c", "cpp", "js", "go", "local",
    };
}
