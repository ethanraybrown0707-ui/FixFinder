using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes in a page's HTML, read without a browser: tags that are never closed, close nothing, close themselves only in
/// the writer's mind (&lt;div /&gt;), or say an attribute twice; ids used twice and labels for nothing; a link inside a link,
/// a list item outside a list, a heading level skipped; what a screen reader cannot say - an image with no alt text, a
/// control with no label, a button or a link with no text; and, for a whole page, a missing doctype, language, title or
/// viewport.
/// </summary>
/// <remarks>
/// Which tag ends an element is the HTML standard's own rule, as <see cref="HtmlPage"/> reads it. What a screen reader can
/// say is an element's accessible name as HTML gives it one: its text, its alt, a label, aria-label, aria-labelledby or title.
/// The checks of a whole page are made only of a file with an html, head or body tag - not of a part of a page, kept to be
/// put into another.
/// </remarks>
public static partial class HtmlLogicPatterns
{
    private static readonly IReadOnlySet<string> PageFiles = CodePattern.Files(".html", ".htm");

    private static WebPattern Pattern(string id, Func<string, SourceFile, IEnumerable<LogicFinding>> find, Severity severity, Confidence confidence = Confidence.Certain) =>
        new(id, PageFiles, find, severity, confidence);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Pattern("html-never-closed", NeverClosed, Severity.Error),
        Pattern("html-closes-nothing", ClosesNothing, Severity.Warning),
        Pattern("html-block-inside-paragraph", BlockInsideParagraph, Severity.Warning),
        Pattern("html-slash-does-not-close", SlashDoesNotClose, Severity.Error),
        Pattern("html-attribute-twice", AttributeTwice, Severity.Error),
        Pattern("html-id-used-twice", IdUsedTwice, Severity.Error),
        Pattern("html-label-for-nothing", LabelForNothing, Severity.Warning),
        Pattern("html-control-inside-control", ControlInsideControl, Severity.Error),
        Pattern("html-list-item-outside-list", ListItemOutsideList, Severity.Warning),
        Pattern("html-heading-level-skipped", HeadingLevelSkipped, Severity.Suggestion),
        Pattern("html-image-without-alt", ImageWithoutAlt, Severity.Warning),
        Pattern("html-control-without-label", ControlWithoutLabel, Severity.Warning),
        Pattern("html-button-without-text", ButtonWithoutText, Severity.Warning),
        Pattern("html-link-without-text", LinkWithoutText, Severity.Warning),
        Pattern("html-no-doctype", NoDoctype, Severity.Warning),
        Pattern("html-no-language", NoLanguage, Severity.Warning),
        Pattern("html-no-title", NoTitle, Severity.Warning),
        Pattern("html-no-viewport", NoViewport, Severity.Warning),
        Pattern("html-aria-role-unknown", AriaRoleUnknown, Severity.Warning),
        Pattern("html-aria-attribute-unknown", AriaAttributeUnknown, Severity.Warning),
        Pattern("html-aria-points-to-nothing", AriaPointsToNothing, Severity.Warning),
        Pattern("html-aria-hidden-focusable", AriaHiddenFocusable, Severity.Warning),
        Pattern("html-tabindex-positive", TabindexPositive, Severity.Suggestion),
        Pattern("html-click-without-keyboard", ClickWithoutKeyboard, Severity.Warning),
    ];

    /// <summary>
    /// The roles WAI-ARIA 1.2 defines that a page may use, with those WAI-ARIA 1.3's draft adds that browsers already know,
    /// the Digital Publishing roles (doc-) and the Graphics roles (graphics-).
    /// </summary>
    private static readonly HashSet<string> AriaRoles = new(StringComparer.Ordinal)
    {
        "alert", "alertdialog", "application", "article", "banner", "blockquote", "button", "caption", "cell", "checkbox", "code",
        "columnheader", "combobox", "complementary", "contentinfo", "definition", "deletion", "dialog", "directory", "document",
        "emphasis", "feed", "figure", "form", "generic", "grid", "gridcell", "group", "heading", "img", "insertion", "link", "list",
        "listbox", "listitem", "log", "main", "marquee", "math", "menu", "menubar", "menuitem", "menuitemcheckbox", "menuitemradio",
        "meter", "navigation", "none", "note", "option", "paragraph", "presentation", "progressbar", "radio", "radiogroup", "region",
        "row", "rowgroup", "rowheader", "scrollbar", "search", "searchbox", "separator", "slider", "spinbutton", "status", "strong",
        "subscript", "superscript", "switch", "tab", "table", "tablist", "tabpanel", "term", "textbox", "time", "timer", "toolbar",
        "tooltip", "tree", "treegrid", "treeitem",
        "image", "comment", "mark", "suggestion", "sectionheader", "sectionfooter",
        "graphics-document", "graphics-object", "graphics-symbol",
    };

    /// <summary>The abstract roles WAI-ARIA 1.2 defines only to describe others, which it says pages must not use.</summary>
    private static readonly HashSet<string> AbstractRoles = new(StringComparer.Ordinal)
    {
        "command", "composite", "input", "landmark", "range", "roletype", "section", "sectionhead", "select", "structure", "widget", "window",
    };

    /// <summary>The Digital Publishing WAI-ARIA 1.1 roles.</summary>
    private static readonly HashSet<string> PublishingRoles = new(StringComparer.Ordinal)
    {
        "doc-abstract", "doc-acknowledgments", "doc-afterword", "doc-appendix", "doc-backlink", "doc-biblioentry", "doc-bibliography",
        "doc-biblioref", "doc-chapter", "doc-colophon", "doc-conclusion", "doc-cover", "doc-credit", "doc-credits", "doc-dedication",
        "doc-endnote", "doc-endnotes", "doc-epigraph", "doc-epilogue", "doc-errata", "doc-example", "doc-footnote", "doc-foreword",
        "doc-glossary", "doc-glossref", "doc-index", "doc-introduction", "doc-noteref", "doc-notice", "doc-pagebreak", "doc-pagefooter",
        "doc-pageheader", "doc-pagelist", "doc-part", "doc-preface", "doc-prologue", "doc-pullquote", "doc-qna", "doc-subtitle", "doc-tip", "doc-toc",
    };

    /// <summary>The states and properties WAI-ARIA 1.2 defines, with the braille and index-text ones WAI-ARIA 1.3's draft adds.</summary>
    private static readonly HashSet<string> AriaAttributes = new(StringComparer.Ordinal)
    {
        "aria-activedescendant", "aria-atomic", "aria-autocomplete", "aria-busy", "aria-checked", "aria-colcount", "aria-colindex",
        "aria-colspan", "aria-controls", "aria-current", "aria-describedby", "aria-description", "aria-details", "aria-disabled",
        "aria-dropeffect", "aria-errormessage", "aria-expanded", "aria-flowto", "aria-grabbed", "aria-haspopup", "aria-hidden",
        "aria-invalid", "aria-keyshortcuts", "aria-label", "aria-labelledby", "aria-level", "aria-live", "aria-modal", "aria-multiline",
        "aria-multiselectable", "aria-orientation", "aria-owns", "aria-placeholder", "aria-posinset", "aria-pressed", "aria-readonly",
        "aria-relevant", "aria-required", "aria-roledescription", "aria-rowcount", "aria-rowindex", "aria-rowspan", "aria-selected",
        "aria-setsize", "aria-sort", "aria-valuemax", "aria-valuemin", "aria-valuenow", "aria-valuetext",
        "aria-braillelabel", "aria-brailleroledescription", "aria-colindextext", "aria-rowindextext",
    };

    /// <summary>The ARIA attributes whose value is the ids of other elements of the page.</summary>
    private static readonly string[] AriaPointing =
        ["aria-labelledby", "aria-describedby", "aria-controls", "aria-owns", "aria-flowto", "aria-details", "aria-errormessage", "aria-activedescendant"];

    private static HtmlPage? Page(SourceFile source) => WebSources.PageOf(source);

    /// <summary>An element whose end tag is missing - where the browser ended it instead - leaving out one written &lt;div /&gt;, which has a finding of its own.</summary>
    private static IEnumerable<LogicFinding> NeverClosed(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var missing in page.NeverClosedElements.Where(missing => !missing.Element.WrittenSelfClosing))
        {
            var ended = missing.EndedBy is null
                ? "so it runs on to the end of the file"
                : missing.EndedBy.StartsWith("</", StringComparison.Ordinal)
                    ? $"`{missing.EndedBy}` on line {missing.EndedOnLine} ends it instead"
                    : $"the `{missing.EndedBy}` on line {missing.EndedOnLine} ends it";
            yield return new LogicFinding(id, missing.Element.Line, $"`<{missing.Element.Name}>` here is never closed - {ended}", null);
        }
    }

    /// <summary>An end tag with no element of its name open - which browsers ignore, except a &lt;/p&gt;, for which they make an empty paragraph.</summary>
    private static IEnumerable<LogicFinding> ClosesNothing(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var stray in page.EndTagsClosingNothing)
        {
            var whatBrowsersDo = stray.Name == "p" ? "so browsers put an empty paragraph here, as if `<p></p>` were written" : "so browsers ignore it";
            yield return new LogicFinding(id, stray.Line, $"`</{stray.Name}>` closes nothing - no `<{stray.Name}>` is open here - {whatBrowsersDo}", null);
        }
    }

    /// <summary>
    /// A block written inside a paragraph - a div, a list, a table, another paragraph - which a p cannot hold: browsers end the
    /// paragraph where the block starts, and the &lt;/p&gt; written for it, finding no paragraph open, makes a second, empty one.
    /// </summary>
    private static IEnumerable<LogicFinding> BlockInsideParagraph(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var ended in page.ParagraphsEndedByABlock)
        {
            var block = ended.Block == "p" ? "another paragraph" : $"a `<{ended.Block}>`";
            yield return new LogicFinding(id, ended.BlockLine,
                $"`<{ended.Block}>` here ends the `<p>` on line {ended.Paragraph.Line} - a paragraph cannot hold {block}, so browsers close the " +
                $"paragraph before it, and the `</p>` on line {ended.EndTagLine} makes a second, empty paragraph", null);
        }
    }

    /// <summary>
    /// A start tag ended with /&gt; for an element that has an end tag - &lt;div /&gt; - which HTML does not close: it ignores
    /// the /, so the element takes in everything after it. Inside SVG or MathML the / does close it, and is left alone.
    /// </summary>
    private static IEnumerable<LogicFinding> SlashDoesNotClose(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            if (!element.WrittenSelfClosing || HtmlPage.VoidElements.Contains(element.Name) || element.Name is "svg" or "math") continue;
            if (page.LetsCloseItself(element.Name)) continue;
            if (element.Ancestors().Any(above => above.Name is "svg" or "math")) continue;

            yield return new LogicFinding(id, element.Line,
                $"`<{element.Name} />` is not closed by its / - HTML ignores a / at the end of a start tag that has an end tag, so the `<{element.Name}>` " +
                "stays open and takes in what comes after it", null);
        }
    }

    /// <summary>An attribute written twice on one tag: browsers keep the first, and ignore the second.</summary>
    private static IEnumerable<LogicFinding> AttributeTwice(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            foreach (var repeated in element.Attributes.GroupBy(attribute => attribute.Name).Where(group => group.Count() > 1))
            {
                var (kept, ignored) = (repeated.First(), repeated.Skip(1).First());
                yield return new LogicFinding(id, ignored.Line,
                    $"`{repeated.Key}` is written twice on this `<{element.Name}>` - browsers keep the first, {Written(kept)}, and ignore {Written(ignored)}", null);
            }
        }
    }

    private static string Written(HtmlAttribute attribute) => attribute.Value is null ? $"`{attribute.Name}`" : $"`{attribute.Name}=\"{attribute.Value}\"`";

    /// <summary>An id used on a second element: an id must be one element's alone, and what looks one up finds only the first.</summary>
    private static IEnumerable<LogicFinding> IdUsedTwice(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        var first = new Dictionary<string, HtmlElement>(StringComparer.Ordinal);
        foreach (var element in page.Elements)
        {
            if (element.Attribute("id") is not { Length: > 0 } name) continue;
            if (first.TryAdd(name, element)) continue;
            if (DrawnOneOrTheOther(page, first[name], element)) continue;

            yield return new LogicFinding(id, element.Line,
                $"the id `{name}` is already used on line {first[name].Line} - an id must belong to one element only, and getElementById, " +
                $"a <label for=\"{name}\"> and a link to #{name} find only the first", null);
        }
    }

    /// <summary>
    /// Whether a template may draw one of two elements without the other: each is in a part of its own with a condition on it -
    /// v-if, v-else, *ngIf, @if (...) { }, @else { } - that the other is not in.
    /// </summary>
    private static bool DrawnOneOrTheOther(HtmlPage page, HtmlElement one, HtmlElement other)
    {
        if (page.Syntax == TemplateSyntax.Html) return false;

        static bool HasACondition(HtmlElement element) => element.Attributes.Any(attribute => attribute.Name is "v-if" or "v-else-if" or "v-else" or "*ngif");
        static List<object> ConditionsOn(HtmlElement element) =>
            [.. element.Ancestors().Prepend(element).Where(HasACondition), .. element.BlocksOnACondition.Cast<object>()];
        var (onOne, onOther) = (ConditionsOn(one), ConditionsOn(other));
        return onOne.Except(onOther).Any() && onOther.Except(onOne).Any();
    }

    /// <summary>
    /// Whether an element may be given attributes not written on it: by Vue's v-bind="..." with a whole object of them, or, as
    /// the one element a Vue component's template holds, by the component's parent, whose attributes Vue passes on to it.
    /// </summary>
    private static bool MayBeGivenMore(HtmlPage page, HtmlElement element) =>
        page.Syntax == TemplateSyntax.Vue &&
        (element.Has("v-bind") || element.Parent is null && (element.Attributes.Any(attribute => attribute.Name is "v-if" or "v-else-if" or "v-else") ||
                                                              page.Elements.Count(each => each.Parent is null) == 1));

    /// <summary>
    /// A label whose for names an id no element in the page has, so it is joined to nothing. Only of a whole page: a part of
    /// one, put into another, can have its control in the other part.
    /// </summary>
    private static IEnumerable<LogicFinding> LabelForNothing(string id, SourceFile source)
    {
        if (Page(source) is not { IsWholePage: true } page) yield break;

        var ids = page.Elements.Select(element => element.Attribute("id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var label in page.ElementsNamed("label"))
        {
            if (label.Attribute("for") is not { Length: > 0 } named || ids.Contains(named)) continue;

            yield return new LogicFinding(id, label.Line,
                $"this label is for `{named}`, but no element in the page has the id `{named}`, so the label is joined to nothing" + UnlessAScript(page, "adds one"), null);
        }
    }

    /// <summary>What a page's script could change about a finding: said for a page that runs one, as the page is read here as written.</summary>
    private static string UnlessAScript(HtmlPage page, string doing) => page.RunsScripts ? $" - unless a script {doing}" : "";

    private static bool IsLink(HtmlElement element) => element.Name == "a" && element.Has("href");

    /// <summary>
    /// A link inside a link, or a button inside a button - which browsers end where the inner one starts - or a link and a
    /// button one inside the other, which HTML does not allow either.
    /// </summary>
    private static IEnumerable<LogicFinding> ControlInsideControl(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements.Where(element => IsLink(element) || element.Name == "button"))
        {
            if (element.Ancestors().FirstOrDefault(above => IsLink(above) || above.Name == "button") is not { } outer) continue;

            // An outer one written <a ... /> is open only because HTML ignores its / - which has a finding of its own.
            if (outer.WrittenSelfClosing) continue;

            var (inner, around) = (IsLink(element) ? "link" : "button", IsLink(outer) ? "link" : "button");
            yield return new LogicFinding(id, element.Line,
                inner == around
                    ? $"a {inner} inside another {around}, the one on line {outer.Line} - HTML does not allow it, and browsers end the outer {around} where this one starts"
                    : $"a {inner} inside a {around}, the one on line {outer.Line} - HTML does not allow a link and a button one inside the other", null);
        }
    }

    /// <summary>A list item whose element around it is not a list, so it is part of none.</summary>
    private static IEnumerable<LogicFinding> ListItemOutsideList(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var item in page.ElementsNamed("li"))
        {
            // Angular's ng-container and ng-template draw no element of their own: what is in one is drawn where it is.
            var parent = item.Parent;
            while (page.Syntax == TemplateSyntax.Angular && parent?.Name is "ng-container" or "ng-template") parent = parent.Parent;

            if (parent?.Name is "ul" or "ol" or "menu" or "template") continue;
            if (parent is null && !page.IsWholePage) continue;
            // A component, or a custom element with a shadow root, may put what is written in it inside a list of its own.
            if (parent is not null && IsComponent(parent)) continue;

            yield return new LogicFinding(id, item.Line,
                $"this list item is inside {(parent is null ? "no element at all" : $"a `<{parent.Name}>`")}, not a `<ul>` or an `<ol>`, " +
                "so it is part of no list - and screen readers are not told it is an item of one", null);
        }
    }

    /// <summary>A heading more than one level below the heading before it - h1 then h3 - so a level is missing.</summary>
    private static IEnumerable<LogicFinding> HeadingLevelSkipped(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        var before = 0;
        foreach (var heading in page.Elements.Where(element => element.Name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6"))
        {
            var level = heading.Name[1] - '0';
            if (before > 0 && level > before + 1)
                yield return new LogicFinding(id, heading.Line,
                    $"this `<h{level}>` comes after an `<h{before}>`, with no `<h{before + 1}>` between them, so a level of headings is skipped", null);
            before = level;
        }
    }

    /// <summary>An image - or an image button - with no alt attribute, so what it shows cannot be said. alt="" says it shows nothing to say, and is left alone.</summary>
    private static IEnumerable<LogicFinding> ImageWithoutAlt(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            var isImage = element.Name == "img" || element.Name == "input" && element.Attribute("type")?.Trim().Equals("image", StringComparison.OrdinalIgnoreCase) == true;
            if (!isImage || element.HasOrBinds("alt") || NamedOtherwise(element) || MayBeGivenMore(page, element)) continue;

            yield return new LogicFinding(id, element.Line,
                $"this {(element.Name == "img" ? "image" : "image button")} has no alt text, so a screen reader cannot say what it shows" + UnlessAScript(page, "gives it some"), null);
        }
    }

    /// <summary>
    /// Whether an element is given a name another way: aria-label, aria-labelledby or title, not empty - or one of them set by a
    /// framework's binding, :aria-label or [attr.aria-label], to what the page works out as it runs. A tooltip a directive puts on
    /// the element - Vue's v-tooltip, Angular Material's matTooltip - may be read out for it, and is taken to be.
    /// </summary>
    private static bool NamedOtherwise(HtmlElement element) =>
        element.Attribute("aria-label")?.Trim().Length > 0 || element.Attribute("aria-labelledby")?.Trim().Length > 0 || element.Attribute("title")?.Trim().Length > 0 ||
        element.Binds("aria-label") || element.Binds("aria-labelledby") || element.Binds("title") ||
        element.Attributes.Any(attribute => TooltipDirective().IsMatch(attribute.Name));

    [GeneratedRegex(@"^(?:v-(?:\w+-)?tooltip\b|\[?(?:mat|ngb|nz|p)-?tooltip\]?$)")]
    private static partial Regex TooltipDirective();

    /// <summary>
    /// A form control - a text box, a checkbox, a list, a text area - with no label: none around it, none for its id, and no
    /// aria-label, aria-labelledby or title. A placeholder is read out by screen readers when there is nothing else, but it is
    /// no label: it goes from the screen as soon as something is typed.
    /// </summary>
    private static IEnumerable<LogicFinding> ControlWithoutLabel(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        var labelled = page.ElementsNamed("label").Select(label => label.Attribute("for")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        // A label's for, or a control's id or type, set by a framework's binding is known only as the page runs.
        var labelsBound = page.ElementsNamed("label").Any(label => label.Binds("for"));

        foreach (var control in page.Elements)
        {
            if (Kind(control) is not { } kind || control.Binds("type")) continue;
            if (NamedOtherwise(control) || MayBeGivenMore(page, control) || control.Ancestors().Any(above => above.Name == "label" || LabelsWhatItHolds(above))) continue;
            if (control.Attribute("id") is { Length: > 0 } controlId && labelled.Contains(controlId)) continue;
            if (control.Binds("id") && labelled.Count > 0 || labelsBound && control.HasOrBinds("id")) continue;

            yield return new LogicFinding(id, control.Line,
                (control.Attribute("placeholder")?.Trim().Length > 0 || control.Binds("placeholder")
                    ? $"this {kind} has no label, only a placeholder - which goes from the screen as soon as something is typed, leaving nothing there to say what it is for"
                    : $"this {kind} has no label, so a screen reader cannot say what it is for") + UnlessAScript(page, "gives it one"), null);
        }
    }

    /// <summary>
    /// Whether a component labels the control written inside it: Angular Material's mat-form-field with a mat-label in it, or
    /// one that is given a label, or is named for one.
    /// </summary>
    private static bool LabelsWhatItHolds(HtmlElement element) =>
        IsComponent(element) && (element.HasOrBinds("label") || element.Name.Contains("label", StringComparison.OrdinalIgnoreCase) ||
                                 element.Name == "mat-form-field" && element.Descendants().Any(inside => inside.Name == "mat-label"));

    /// <summary>What a control is, said for someone new to it - or null for an element that is not a control a label is for.</summary>
    private static string? Kind(HtmlElement element) => element.Name switch
    {
        "select" => "drop-down list",
        "textarea" => "text area",
        "input" => (element.Attribute("type")?.Trim().ToLowerInvariant() ?? "text") switch
        {
            "hidden" or "submit" or "reset" or "button" or "image" => null,
            "checkbox" => "checkbox",
            "radio" => "radio button",
            "range" => "slider",
            "file" => "file chooser",
            "color" => "colour picker",
            "date" or "time" or "datetime-local" or "month" or "week" => "date box",
            "number" => "number box",
            _ => "text box",
        },
        _ => null,
    };

    /// <summary>
    /// Whether an element has something a screen reader can say for it: text, an image with alt text, an SVG with a title, or a
    /// name given another way. Text a framework puts in as the page runs - v-html, [innerHTML] - a slot, filled by whoever uses
    /// the component, and a component or a custom element inside it, which draws what is not written here, may give it one, and
    /// are taken to.
    /// </summary>
    private static bool HasName(HtmlElement element)
    {
        if (NamedOtherwise(element)) return true;
        if (element.Text.Trim().Length > 0) return true;
        if (FilledAsThePageRuns(element)) return true;

        return element.Descendants().Any(inside =>
            inside.Name == "img" && (inside.Attribute("alt")?.Trim().Length > 0 || inside.Binds("alt")) ||
            inside.Name == "svg" && (NamedOtherwise(inside) || inside.Children.Any(child => child.Name == "title" && child.Text.Trim().Length > 0)) ||
            inside.Name != "img" && NamedOtherwise(inside) ||
            FilledAsThePageRuns(inside) || inside.Name == "slot" || IsComponent(inside));
    }

    /// <summary>Whether a framework fills the element's text as the page runs: Vue's v-html and v-text, Angular's [innerHTML], [innerText] and [textContent].</summary>
    private static bool FilledAsThePageRuns(HtmlElement element) =>
        element.Has("v-html") || element.Has("v-text") || element.Binds("innerhtml") || element.Binds("innertext") || element.Binds("textcontent");

    /// <summary>
    /// Whether an element is a component or a custom element - a name HTML does not have, outside SVG and MathML - whose
    /// content is drawn from elsewhere, not written here.
    /// </summary>
    private static bool IsComponent(HtmlElement element) =>
        !HtmlPage.HtmlElementNames.Contains(element.Name) && !element.Ancestors().Any(above => above.Name is "svg" or "math") && element.Name is not ("svg" or "math");

    /// <summary>A button with nothing a screen reader can say for it - an icon button with no label - so all it can say is that it is a button.</summary>
    private static IEnumerable<LogicFinding> ButtonWithoutText(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            var isButton = element.Name == "button" ||
                           element.Name == "input" && element.Attribute("type")?.Trim().Equals("button", StringComparison.OrdinalIgnoreCase) == true &&
                           !(element.Attribute("value")?.Trim().Length > 0 || element.Binds("value"));
            if (!isButton || HasName(element) || MayBeGivenMore(page, element)) continue;

            yield return new LogicFinding(id, element.Line,
                "this button has no text, so a screen reader can say only that it is a button, not what it does" + UnlessAScript(page, "gives it some"), null);
        }
    }

    /// <summary>A link with nothing a screen reader can say for it, so where it goes cannot be told.</summary>
    private static IEnumerable<LogicFinding> LinkWithoutText(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var link in page.Elements.Where(IsLink))
        {
            if (HasName(link) || MayBeGivenMore(page, link)) continue;
            yield return new LogicFinding(id, link.Line, "this link has no text, so a screen reader cannot say where it goes" + UnlessAScript(page, "gives it some"), null);
        }
    }

    /// <summary>The line a whole page's own finding goes on: its head's, its html's, or its first line.</summary>
    private static int PageLine(HtmlPage page) =>
        page.ElementsNamed("head").FirstOrDefault()?.Line ?? page.ElementsNamed("html").FirstOrDefault()?.Line ?? 1;

    /// <summary>A whole page with no &lt;!DOCTYPE html&gt; before its first element, which browsers draw in quirks mode.</summary>
    private static IEnumerable<LogicFinding> NoDoctype(string id, SourceFile source)
    {
        if (Page(source) is not { IsWholePage: true, DoctypeLine: null } page) yield break;

        yield return new LogicFinding(id, page.Elements[0].Line,
            "this page does not start with <!DOCTYPE html>, so browsers draw it in quirks mode, copying the mistakes of browsers from the late 1990s so that pages made for them still look the same", null);
    }

    /// <summary>A whole page whose html element has no lang - or no html element at all - so which language it is in is not said.</summary>
    private static IEnumerable<LogicFinding> NoLanguage(string id, SourceFile source)
    {
        if (Page(source) is not { IsWholePage: true } page) yield break;

        var html = page.ElementsNamed("html").FirstOrDefault();
        if (html?.Attribute("lang")?.Trim().Length > 0) yield break;

        yield return new LogicFinding(id, html?.Line ?? page.Elements[0].Line,
            "the page does not say which language it is in - <html> has no lang - so a screen reader may read it out in the wrong one", null);
    }

    /// <summary>A whole page with no title, or an empty one: the browser's tab, a bookmark and a screen reader have no name for it.</summary>
    private static IEnumerable<LogicFinding> NoTitle(string id, SourceFile source)
    {
        if (Page(source) is not { IsWholePage: true } page) yield break;
        if (page.ElementsNamed("title").Any(title => title.Text.Trim().Length > 0)) yield break;

        yield return new LogicFinding(id, PageLine(page),
            "the page has no <title>, so its browser tab and a bookmark of it show its address instead of a name, and a screen reader has no name to say for it", null);
    }

    /// <summary>A whole page with no viewport meta tag: phone browsers lay it out 980 pixels wide and shrink it to fit the screen.</summary>
    private static IEnumerable<LogicFinding> NoViewport(string id, SourceFile source)
    {
        if (Page(source) is not { IsWholePage: true } page) yield break;
        if (page.ElementsNamed("meta").Any(meta => meta.Attribute("name")?.Trim().Equals("viewport", StringComparison.OrdinalIgnoreCase) == true)) yield break;

        yield return new LogicFinding(id, PageLine(page),
            "the page has no <meta name=\"viewport\">, so phone browsers lay it out 980 pixels wide and shrink it to fit the screen, and its text comes out small", null);
    }


    /// <summary>
    /// A role attribute naming no role a page may use - a misspelling, a made-up role, or one of the abstract roles ARIA keeps
    /// to describe others. Browsers take the first role they know of those written, and none here, so the element keeps the
    /// role its own name gives it.
    /// </summary>
    private static IEnumerable<LogicFinding> AriaRoleUnknown(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            if (element.Attribute("role") is not { } written) continue;
            var roles = written.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(role => role.ToLowerInvariant()).ToList();
            if (roles.Count == 0 || roles.Any(role => AriaRoles.Contains(role) || PublishingRoles.Contains(role))) continue;

            var first = roles[0];
            var why = AbstractRoles.Contains(first)
                ? $"`{first}` is one of the abstract roles WAI-ARIA keeps to describe other roles, which pages must not use"
                : Nearest(first, AriaRoles) is { } nearest
                    ? $"`{first}` is not a role WAI-ARIA defines - `{nearest}` is the nearest that is"
                    : $"`{first}` is not a role WAI-ARIA defines";
            yield return new LogicFinding(id, element.Line,
                $"{why}, so browsers ignore `role=\"{written.Trim()}\"` and a screen reader says this `<{element.Name}>` as it would without it", null);
        }
    }

    /// <summary>An aria- attribute WAI-ARIA does not define - aria-labeledby for aria-labelledby - which browsers ignore.</summary>
    private static IEnumerable<LogicFinding> AriaAttributeUnknown(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            foreach (var attribute in element.Attributes.Where(attribute => attribute.Name.StartsWith("aria-", StringComparison.Ordinal)))
            {
                if (AriaAttributes.Contains(attribute.Name)) continue;
                var nearest = Nearest(attribute.Name, AriaAttributes);
                yield return new LogicFinding(id, attribute.Line,
                    $"`{attribute.Name}` is not an attribute WAI-ARIA defines, so browsers ignore it and a screen reader never hears it" +
                    (nearest is null ? "" : $" - `{nearest}` is the nearest that is"), null);
            }
        }
    }

    /// <summary>
    /// An ARIA attribute naming, by id, an element the page does not have - aria-labelledby="name-label" with no element of
    /// that id - so it names nothing, and the label or description it was for is not said.
    /// </summary>
    private static IEnumerable<LogicFinding> AriaPointsToNothing(string id, SourceFile source)
    {
        if (Page(source) is not { IsWholePage: true } page) yield break;

        var ids = page.Elements.Select(element => element.Attribute("id")).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var element in page.Elements)
        {
            foreach (var attribute in element.Attributes.Where(attribute => AriaPointing.Contains(attribute.Name) && attribute.Value is not null))
            {
                foreach (var named in attribute.Value!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(named => !ids.Contains(named)))
                {
                    yield return new LogicFinding(id, attribute.Line,
                        $"`{attribute.Name}` names `{named}`, and no element in the page has the id `{named}` - so it names nothing" + UnlessAScript(page, "adds one"), null);
                }
            }
        }
    }

    /// <summary>
    /// aria-hidden="true" on an element the Tab key can reach, or around one: a screen reader is told it is not there, yet the
    /// keyboard still lands on it - on something that is said to be nothing.
    /// </summary>
    private static IEnumerable<LogicFinding> AriaHiddenFocusable(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var hidden in page.Elements.Where(element => element.Attribute("aria-hidden")?.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) == true))
        {
            var reached = Focusable(hidden) ? hidden : hidden.Descendants().FirstOrDefault(Focusable);
            if (reached is null) continue;

            var what = ReferenceEquals(reached, hidden) ? $"this `<{hidden.Name}>`" : $"the `<{reached.Name}>` on line {reached.Line} inside it";
            yield return new LogicFinding(id, hidden.Line,
                $"`aria-hidden=\"true\"` hides this from screen readers, but the Tab key still reaches {what} - so someone using one lands on something " +
                "they are told is not there; take it out of the Tab order with `tabindex=\"-1\"`, or leave aria-hidden off", null);
        }
    }

    /// <summary>Whether the Tab key reaches an element as written: a link, a field, a button or a summary not disabled, or anything with a tabindex of 0 or more.</summary>
    private static bool Focusable(HtmlElement element)
    {
        if (element.Attribute("tabindex") is { } index)
            return int.TryParse(index.Trim(), out var order) && order >= 0;
        if (element.Has("disabled")) return false;
        return element.Name switch
        {
            "a" or "area" => element.Has("href"),
            "button" or "select" or "textarea" or "summary" or "iframe" => true,
            "input" => element.Attribute("type")?.Trim().ToLowerInvariant() != "hidden",
            _ => element.Attribute("contenteditable") is { } editable && !editable.Trim().Equals("false", StringComparison.OrdinalIgnoreCase),
        };
    }

    /// <summary>A tabindex above 0, which puts the element before every other in the order the Tab key goes in, whatever comes first on the page.</summary>
    private static IEnumerable<LogicFinding> TabindexPositive(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            if (element.Attributes.FirstOrDefault(attribute => attribute.Name == "tabindex") is not { Value: { } written } attribute) continue;
            if (!int.TryParse(written.Trim(), out var order) || order <= 0) continue;

            yield return new LogicFinding(id, attribute.Line,
                $"`tabindex=\"{written.Trim()}\"` puts this `<{element.Name}>` ahead of every element with 0 or none in the order the Tab key goes in, " +
                "whatever comes first on the page - so the keyboard jumps about it; `tabindex=\"0\"` keeps it where it is written", null);
        }
    }

    /// <summary>
    /// An onclick on an element the keyboard cannot reach or press - a div, a span, an image - with no tabindex: a mouse can
    /// click it, but the Tab key never lands on it and Enter never presses it. A role alone does not change that - role="button"
    /// tells a screen reader it is a button, and the Tab key still passes it by. A click listened for in a template - Vue's
    /// @click, Angular's (click) - is one too; on a component, which may draw a button of its own, it is left alone.
    /// </summary>
    private static IEnumerable<LogicFinding> ClickWithoutKeyboard(string id, SourceFile source)
    {
        if (Page(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            if (element.Attributes.FirstOrDefault(attribute => (attribute.Name == "onclick" || attribute.Listens == "click") && !OnlyStopsTheClick(attribute)) is not { } clicked) continue;
            if (element.Name is "a" or "area" or "button" or "input" or "select" or "textarea" or "summary" or "details" or "label" or "option" or "body" or "html") continue;
            if (element.HasOrBinds("tabindex") || Focusable(element) || IsComponent(element)) continue;
            // One whose template listens for keys too may be given its tabindex by a directive on it, written elsewhere.
            if (element.Attributes.Any(attribute => attribute.Listens?.StartsWith("key", StringComparison.Ordinal) == true)) continue;

            yield return new LogicFinding(id, clicked.Line,
                $"this `<{element.Name}>` does something when clicked, but the Tab key never reaches it and Enter never presses it - someone using the " +
                $"keyboard cannot use it; a `<button>` can be clicked, reached and pressed, with nothing more written", null);
        }
    }

    /// <summary>Whether a click is listened for only to keep it from the elements around: Vue's @click.stop with nothing to do or a noop, or stopPropagation() alone.</summary>
    private static bool OnlyStopsTheClick(HtmlAttribute click) =>
        click.Listens is not null && string.IsNullOrWhiteSpace(click.Value) ||
        click.Value is { } action && StopsOnly().IsMatch(action);

    [GeneratedRegex(@"^\s*(?:noop|\$?event\s*\.\s*(?:stopPropagation|preventDefault)\s*\(\s*\))\s*;?\s*$")]
    private static partial Regex StopsOnly();

    /// <summary>The nearest name of a set to one written - by edits, one letter at a time - when it is within three edits.</summary>
    private static string? Nearest(string written, IEnumerable<string> names)
    {
        static int Edits(string from, string to)
        {
            var previous = Enumerable.Range(0, to.Length + 1).ToArray();
            for (var fromLength = 1; fromLength <= from.Length; fromLength++)
            {
                var current = new int[to.Length + 1];
                current[0] = fromLength;
                for (var toLength = 1; toLength <= to.Length; toLength++)
                    current[toLength] = Math.Min(Math.Min(current[toLength - 1] + 1, previous[toLength] + 1),
                        previous[toLength - 1] + (from[fromLength - 1] == to[toLength - 1] ? 0 : 1));
                previous = current;
            }

            return previous[to.Length];
        }

        return names.Select(name => (Name: name, Edits: Edits(written, name))).Where(each => each.Edits <= 3)
            .OrderBy(each => each.Edits).ThenBy(each => each.Name, StringComparer.Ordinal).Select(each => each.Name).FirstOrDefault();
    }
}
