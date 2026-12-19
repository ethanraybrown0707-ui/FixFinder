using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.Web;

namespace FixFinder.Core.Logic;

/// <summary>
/// The mistakes in a Vue single-file component that Vue itself reports: an element its template never closes, which its
/// compiler stops at; a list drawn with v-for and given no key; a v-if that reads the v-for on its own element, which Vue 3
/// reads first; a prop the component changes, which Vue keeps read-only; data written as an object, not a function; and a
/// component registered and never drawn. Each is read from the file as saved, never compiled or run.
/// </summary>
public static partial class VueLogicPatterns
{
    private static readonly IReadOnlySet<string> VueFiles = CodePattern.Files(".vue");

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        new WebPattern("vue-element-not-closed", VueFiles, ElementsNotClosed, Severity.Error, Confidence.Certain),
        new WebPattern("vue-for-without-key", VueFiles, ListsWithoutKeys, Severity.Warning, Confidence.Certain),
        new WebPattern("vue-if-reads-for", VueFiles, ConditionsReadingTheLoop, Severity.Error, Confidence.Certain),
        new WebPattern("vue-prop-changed", VueFiles, PropsChanged, Severity.Error, Confidence.Certain),
        new WebPattern("vue-data-not-a-function", VueFiles, DataNotAFunction, Severity.Error, Confidence.Certain),
        new WebPattern("vue-component-not-used", VueFiles, ComponentsNotUsed, Severity.Suggestion, Confidence.Certain),
    ];

    /// <summary>
    /// The HTML checks that read a component's template as they read a page: those about one element and what is inside it.
    /// Those about a whole page, and those about elements around a component's own - a list item, a heading's level, a label
    /// or an ARIA attribute naming an id elsewhere - are not, as the component is drawn inside another's template; nor are those
    /// about which tag ends an element, as Vue's compiler closes elements by its own rule, which vue-element-not-closed reads.
    /// </summary>
    public static readonly IReadOnlySet<string> TemplateChecks = new HashSet<string>(StringComparer.Ordinal)
    {
        "html-attribute-twice", "html-id-used-twice", "html-control-inside-control", "html-image-without-alt", "html-control-without-label",
        "html-button-without-text", "html-link-without-text", "html-aria-role-unknown", "html-aria-attribute-unknown",
        "html-aria-hidden-focusable", "html-tabindex-positive", "html-click-without-keyboard",
    };

    // ---- the template's elements ----

    [GeneratedRegex(@"\G<(?<closing>/)?(?<name>[A-Za-z][\w.:-]*)(?<attributes>(?:\s+[^\s=>/""']+(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+))?|\s*/(?!>))*)\s*(?<selfClosing>/?)>", RegexOptions.Singleline)]
    private static partial Regex Tag();

    private sealed record OpenElement(string Name, int Line);

    /// <summary>
    /// An element the template never closes, as Vue's template compiler reads it: every element but HTML's void ones - img,
    /// br, input - is closed by its end tag or by /&gt;. An end tag of an element further out closes those inside it and is a
    /// missing end tag for the innermost; one that closes nothing open is an end tag Vue calls invalid.
    /// </summary>
    private static IEnumerable<LogicFinding> ElementsNotClosed(string id, SourceFile source)
    {
        if (VueFile.Template(source) is not { LoadsAnotherFile: false } template) yield break;

        var text = string.Join("\n", source.Lines);
        var open = new List<OpenElement>();
        var at = template.ContentStart;
        while (at < template.ContentEnd)
        {
            if (string.CompareOrdinal(text, at, "{{", 0, 2) == 0)
            {
                var interpolationEnd = text.IndexOf("}}", at + 2, StringComparison.Ordinal);
                at = interpolationEnd < 0 || interpolationEnd >= template.ContentEnd ? template.ContentEnd : interpolationEnd + 2;
                continue;
            }
            if (string.CompareOrdinal(text, at, "<!--", 0, 4) == 0)
            {
                var commentEnd = text.IndexOf("-->", at + 4, StringComparison.Ordinal);
                at = commentEnd < 0 || commentEnd >= template.ContentEnd ? template.ContentEnd : commentEnd + 3;
                continue;
            }
            if (text[at] != '<' || Tag().Match(text, at) is not { Success: true } tag || tag.Index + tag.Length > template.ContentEnd)
            {
                at++;
                continue;
            }

            at = tag.Index + tag.Length;
            var name = tag.Groups["name"].Value;
            var line = AngularComponents.LineAt(text, tag.Index);

            if (tag.Groups["closing"].Success)
            {
                if (HtmlPage.VoidElements.Contains(name.ToLowerInvariant())) continue;
                var matching = open.FindLastIndex(element => element.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (matching < 0)
                {
                    yield return new LogicFinding(id, line,
                        $"`</{name}>` on line {line} closes no element open there - {Compiler("Invalid end tag.")}", null);
                    continue;
                }

                if (matching < open.Count - 1)
                {
                    var innermost = open[^1];
                    yield return new LogicFinding(id, innermost.Line,
                        $"`<{innermost.Name}>` on line {innermost.Line} is never closed before `</{name}>` on line {line} closes the `<{open[matching].Name}>` " +
                        $"around it - {Compiler("Element is missing end tag.")}{WhatHtmlClosesItself(innermost.Name)}", null);
                }

                open.RemoveRange(matching, open.Count - matching);
                continue;
            }

            if (tag.Groups["selfClosing"].Value == "/" || HtmlPage.VoidElements.Contains(name.ToLowerInvariant())) continue;
            open.Add(new OpenElement(name, line));

            // A textarea's text, and a script's or a style's, is read as text up to its own end tag.
            if (name.ToLowerInvariant() is "textarea" or "script" or "style")
            {
                var end = text.IndexOf("</" + name, at, StringComparison.OrdinalIgnoreCase);
                at = end < 0 || end >= template.ContentEnd ? template.ContentEnd : end;
            }
        }

        foreach (var element in open)
        {
            yield return new LogicFinding(id, element.Line,
                $"`<{element.Name}>` on line {element.Line} is never closed before the template ends - {Compiler("Element is missing end tag.")}{WhatHtmlClosesItself(element.Name)}", null);
        }
    }

    private static string Compiler(string message) =>
        $"Vue's template compiler reports \"{message}\" there, and the component is not built";

    /// <summary>For an element HTML would close by itself - a p, an li - why that does not help in a Vue template.</summary>
    private static string WhatHtmlClosesItself(string name) =>
        name.ToLowerInvariant() is "p" or "li" or "dt" or "dd" or "option" or "tr" or "td" or "th"
            ? $"; a browser closes a `<{name}>` left open in a page, but Vue's compiler closes nothing for you"
            : "";

    /// <summary>An element drawn for each item of a list with v-for and given no key - :key, v-bind:key or key.</summary>
    private static IEnumerable<LogicFinding> ListsWithoutKeys(string id, SourceFile source)
    {
        if (VueFile.PageOf(source) is not { } page) yield break;

        foreach (var element in page.Elements.Where(element => element.Has("v-for") && element.Name is not ("template" or "slot")))
        {
            if (element.HasOrBinds("key")) continue;
            yield return new LogicFinding(id, element.Line,
                $"this `<{element.Name}>` is drawn once for each item of `{LoopedOver(element.Attribute("v-for"))}` and given no key - eslint-plugin-vue's " +
                "vue/require-v-for-key rule reports it, \"Elements in iteration expect to have 'v-bind:key' directives.\" - so Vue tells the items apart " +
                "by their places in the list, and when one is added or taken away what each holds - text typed into it, a box ticked - stays where it " +
                "was and ends up with another item", null);
        }
    }

    [GeneratedRegex(@"^\s*\(?\s*(?<variables>[^)]*?)\s*\)?\s+(?:in|of)\s+(?<list>.+?)\s*$", RegexOptions.Singleline)]
    private static partial Regex ForExpression();

    [GeneratedRegex(@"[A-Za-z_$][\w$]*")]
    private static partial Regex Word();

    private static string LoopedOver(string? forExpression) =>
        forExpression is not null && ForExpression().Match(forExpression) is { Success: true } loop ? loop.Groups["list"].Value : forExpression ?? "";

    /// <summary>
    /// A v-if on the element a v-for draws, reading a variable of that v-for: Vue 3 reads the v-if first, before the loop's
    /// variables are there.
    /// </summary>
    private static IEnumerable<LogicFinding> ConditionsReadingTheLoop(string id, SourceFile source)
    {
        if (VueFile.PageOf(source) is not { } page) yield break;

        foreach (var element in page.Elements.Where(element => element.Has("v-for") && element.Has("v-if")))
        {
            if (ForExpression().Match(element.Attribute("v-for") ?? "") is not { Success: true } loop) continue;

            var variables = Word().Matches(loop.Groups["variables"].Value).Select(word => word.Value).ToHashSet(StringComparer.Ordinal);
            var condition = element.Attribute("v-if") ?? "";
            var read = Word().Matches(condition).Where(word => word.Index == 0 || condition[word.Index - 1] != '.').Select(word => word.Value)
                .FirstOrDefault(variables.Contains);
            if (read is null) continue;

            yield return new LogicFinding(id, element.Line,
                $"`v-if=\"{condition.Trim()}\"` reads `{read}`, which the `v-for` on the same `<{element.Name}>` sets - and Vue 3 reads a v-if before a v-for on " +
                $"one element, so `{read}` is undefined in it: Vue warns \"Property \"{read}\" was accessed during render but is not defined on instance.\", and " +
                $"reading anything of `{read}` there stops the component with a TypeError. Vue's own guide says not to put the two on one element; filter " +
                "the list first, or put the v-for on a `<template>` around the element", null);
        }
    }

    // ---- the script ----

    /// <summary>A component's scripts, each as JavaScript with its strings and comments blanked, every line where it was.</summary>
    private static IEnumerable<(VueBlock Block, string Masked, string Original)> Scripts(SourceFile source) =>
        VueFile.ScriptsOf(source).Select(script => (script.Block,
            string.Join("\n", CodeText.MaskAll(script.Script.Lines, Syntax.CLike, Backticks.TemplateStrings)), string.Join("\n", script.Script.Lines)));

    [GeneratedRegex(@"\b(?:const|let|var)\s+(?<name>[A-Za-z_$][\w$]*)\s*=\s*(?:withDefaults\s*\(\s*)?defineProps\b")]
    private static partial Regex PropsNamed();

    [GeneratedRegex(@"\bdefineProps\s*(?<type><)?")]
    private static partial Regex DefineProps();

    [GeneratedRegex(@"\bprops\s*:\s*(?=[\[{])")]
    private static partial Regex PropsOption();

    /// <summary>The names of the props a component declares, from defineProps - its array, its object or its type - or from its props option.</summary>
    private static HashSet<string> PropsOf(string masked, string original)
    {
        var props = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match declared in DefineProps().Matches(masked))
        {
            var open = masked.IndexOf(declared.Groups["type"].Success ? '<' : '(', declared.Index);
            var listOpen = declared.Groups["type"].Success ? masked.IndexOf('{', open) : SkipSpace(masked, open + 1);
            if (listOpen < 0 || listOpen >= masked.Length) continue;
            props.UnionWith(NamesIn(masked, original, listOpen));
        }

        // The component's own props option: one written directly in its options, not in an object somewhere inside them.
        foreach (Match option in PropsOption().Matches(masked).Where(option => OptionsOpen(masked) is var open and >= 0 && DepthBetween(masked, open, option.Index) == 1))
            props.UnionWith(NamesIn(masked, original, option.Index + option.Length));

        return props;
    }

    [GeneratedRegex(@"\bexport\s+default\s*(?:(?:[A-Za-z_$][\w$.]*\s*)?\(\s*)?(?=\{)")]
    private static partial Regex OptionsExported();

    /// <summary>Where the object of a component's options opens - export default { or export default defineComponent({ - or -1 when there is none.</summary>
    private static int OptionsOpen(string masked) => OptionsExported().Match(masked) is { Success: true } exported ? exported.Index + exported.Length : -1;

    /// <summary>How many brackets opened from <paramref name="from"/> on are still open at <paramref name="to"/>: 0 when it is before them.</summary>
    private static int DepthBetween(string masked, int from, int to)
    {
        var depth = 0;
        for (var at = from; at < to; at++)
        {
            if (masked[at] is '{' or '(' or '[') depth++;
            else if (masked[at] is '}' or ')' or ']') depth--;
        }

        return depth;
    }

    /// <summary>The names a props list at <paramref name="open"/> gives: each string of ['title', 'count'], or each key of { title: String } or of a type's { title: string }.</summary>
    private static IEnumerable<string> NamesIn(string masked, string original, int open)
    {
        if (open >= masked.Length || masked[open] is not ('[' or '{')) yield break;
        var close = AngularComponents.Matching(masked, open);
        if (close < 0) yield break;

        if (masked[open] == '[')
        {
            foreach (Match quoted in Regex.Matches(original[open..close], @"(['""`])(?<name>[^'""`]+)\1")) yield return quoted.Groups["name"].Value;
            yield break;
        }

        foreach (var (key, _) in KeysOf(masked, original, open, close)) yield return key;
    }

    /// <summary>The keys written directly in an object or a type from <paramref name="open"/> to <paramref name="close"/>, each with where its value starts.</summary>
    private static IEnumerable<(string Key, int ValueStart)> KeysOf(string masked, string original, int open, int close)
    {
        var depth = 0;
        var entryStart = open + 1;
        for (var at = open + 1; at <= close; at++)
        {
            var character = masked[at];
            if (character is '{' or '(' or '[') depth++;
            else if (character is '}' or ')' or ']' && at < close) depth--;
            if (depth == 0 && (character is ',' or ';' || at == close || (character == '\n' && masked[entryStart..at].Contains(':'))))
            {
                var entry = Regex.Match(original[entryStart..at], @"^\s*(?:(['""])(?<key>[^'""]+)\1|(?<key>[A-Za-z_$][\w$]*))\s*\??\s*(?<colon>:)?");
                if (entry.Success && entry.Groups["key"].Value is { Length: > 0 } key)
                    yield return (key, entry.Groups["colon"].Success ? entryStart + entry.Index + entry.Length : -1);
                entryStart = at + 1;
            }
        }
    }

    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
        return at;
    }

    /// <summary>
    /// A prop the component changes: given a new value in its script - props.title = ..., or this.title = ... for a prop of
    /// its props option - or bound to v-model in its template, which writes to it whenever what is typed changes.
    /// </summary>
    private static IEnumerable<LogicFinding> PropsChanged(string id, SourceFile source)
    {
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var setupNames = new HashSet<string>(StringComparer.Ordinal);
        var isSetup = false;

        foreach (var (block, masked, original) in Scripts(source))
        {
            var props = PropsOf(masked, original);
            declared.UnionWith(props);
            if (block.IsSetup)
            {
                isSetup = true;
                foreach (Match local in Regex.Matches(masked, @"\b(?:const|let|var|function)\s+(?<name>[A-Za-z_$][\w$]*)")) setupNames.Add(local.Groups["name"].Value);
            }

            var holders = PropsNamed().Matches(masked).Select(named => named.Groups["name"].Value).ToList();
            if (!block.IsSetup && props.Count > 0) holders.Add("this");
            foreach (var holder in holders.Distinct())
            {
                foreach (Match changed in Regex.Matches(masked, $@"(?<![\w$.]){Regex.Escape(holder)}\s*\.\s*(?<prop>[A-Za-z_$][\w$]*)\s*(?:(?<operator>[-+*/%&|^]|\*\*|<<|>>|\?\?|&&|\|\|)?=(?!=)|\+\+|--)"))
                {
                    var prop = changed.Groups["prop"].Value;
                    if (holder == "this" && !props.Contains(prop)) continue;

                    var line = AngularComponents.LineAt(masked, changed.Index);
                    yield return new LogicFinding(id, line,
                        $"`{holder}.{prop}` is given a new value on line {line}, and `{prop}` is a prop - a value the parent component passes in, and " +
                        (holder == "this"
                            ? $"Vue refuses it: it warns \"Attempting to mutate prop \"{prop}\". Props are readonly.\" and the assignment stops with " +
                              $"\"TypeError: 'set' on proxy: trap returned falsish for property '{prop}'\" - in the built app too. "
                            : $"the props defineProps gives back are read-only while you develop: Vue warns \"Set operation on key \"{prop}\" failed: target is " +
                              $"readonly.\" and leaves it as it was, while the built app changes it in this component alone, until the parent's value changes. ") +
                        $"eslint-plugin-vue's vue/no-mutating-props rule reports it, \"Unexpected mutation of \"{prop}\" prop.\" Ask the parent to change it - " +
                        $"emit an event, such as `update:{prop}`, that it listens for - or copy it into state of the component's own with ref({holder}.{prop}) and change that", null);
                }
            }
        }

        if (declared.Count == 0 || VueFile.PageOf(source) is not { } page) yield break;

        foreach (var element in page.Elements)
        {
            if (element.Attributes.FirstOrDefault(attribute => attribute.Name == "v-model" || attribute.Name.StartsWith("v-model:", StringComparison.Ordinal)) is not
                { Value: { } bound } model) continue;

            var name = bound.Trim();
            if (!declared.Contains(name) || setupNames.Contains(name)) continue;

            yield return new LogicFinding(id, model.Line,
                $"`{model.Name}=\"{name}\"` binds `{name}`, a prop - a value the parent component passes in - and v-model writes to what it is bound to " +
                $"whenever what is typed changes, while Vue keeps a prop read-only" +
                (isSetup ? " - Vue's template compiler reports \"v-model cannot be used on a prop, because local prop bindings are not writable.\"" : "") +
                $". Bind it with `:{(model.Name == "v-model" ? "model-value" : model.Name["v-model:".Length..])}=\"{name}\"` and emit `update:{(model.Name == "v-model" ? "modelValue" : model.Name["v-model:".Length..])}` " +
                "for the parent to change it, or copy it into a ref of the component's own and bind that", null);
        }
    }

    [GeneratedRegex(@"\bexport\s+default\s+(?:defineComponent\s*\(\s*)?\{")]
    private static partial Regex ComponentOptions();

    /// <summary>The keys of a component's options object - export default { ... } or defineComponent({ ... }) - each with where its value starts.</summary>
    private static IEnumerable<(string Key, int ValueStart, string Masked, string Original)> OptionsOf(SourceFile source)
    {
        foreach (var (block, masked, original) in Scripts(source))
        {
            if (block.IsSetup || ComponentOptions().Match(masked) is not { Success: true } options) continue;
            var open = options.Index + options.Length - 1;
            var close = AngularComponents.Matching(masked, open);
            if (close < 0) continue;

            foreach (var (key, valueStart) in KeysOf(masked, original, open, close)) yield return (key, valueStart, masked, original);
        }
    }

    /// <summary>A component's data written as an object, data: { ... }, where Vue takes a function giving back a new object for each copy of the component.</summary>
    private static IEnumerable<LogicFinding> DataNotAFunction(string id, SourceFile source)
    {
        foreach (var (key, valueStart, masked, _) in OptionsOf(source))
        {
            if (key != "data" || valueStart < 0 || SkipSpace(masked, valueStart) is var value && (value >= masked.Length || masked[value] != '{')) continue;

            var line = AngularComponents.LineAt(masked, valueStart);
            yield return new LogicFinding(id, line,
                "`data` is written as an object, and Vue takes it only as a function that gives back a new object for each copy of the component - Vue 3 " +
                "warns \"The data option must be a function. Plain object usage is no longer supported.\" and stops with \"TypeError: dataOptions.call is not " +
                "a function\", so the component is not drawn. eslint-plugin-vue's vue/no-shared-component-data rule reports it, \"`data` property in component " +
                "must be a function.\" Write it `data() { return { ... }; }`", null);
        }
    }

    /// <summary>
    /// A component registered - in the components option, or imported from a .vue file in a script setup - that the template
    /// never draws: under its name, in PascalCase or kebab-case.
    /// </summary>
    private static IEnumerable<LogicFinding> ComponentsNotUsed(string id, SourceFile source)
    {
        if (VueFile.PageOf(source) is not { } page) yield break;
        var drawn = page.Elements.Select(element => Normalised(element.Name)).ToHashSet(StringComparer.Ordinal);
        // <component :is="..."> draws a component chosen as the page runs: any of those registered may be it.
        if (page.Elements.Any(element => element.Name == "component" && element.HasOrBinds("is"))) yield break;

        var templateText = VueFile.TemplateOf(source) is { } template ? string.Join("\n", template.Lines) : "";

        foreach (var (key, valueStart, masked, original) in OptionsOf(source))
        {
            if (key != "components" || valueStart < 0 || SkipSpace(masked, valueStart) is var open && (open >= masked.Length || masked[open] != '{')) continue;
            var close = AngularComponents.Matching(masked, open);
            if (close < 0) continue;

            foreach (var (registered, _) in KeysOf(masked, original, open, close))
            {
                if (drawn.Contains(Normalised(registered))) continue;
                var line = AngularComponents.LineAt(original, original.IndexOf(registered, open, StringComparison.Ordinal));
                yield return new LogicFinding(id, line,
                    $"`{registered}` is registered as one of the components this one draws, and the template never draws it - eslint-plugin-vue's " +
                    $"vue/no-unused-components rule reports it, \"The \"{registered}\" component has been registered but not used.\"", null);
            }
        }

        foreach (var (block, masked, original) in Scripts(source))
        {
            if (!block.IsSetup) continue;
            foreach (Match imported in Regex.Matches(original, @"\bimport\s+(?<name>[A-Za-z_$][\w$]*)\s+from\s+(?<quote>['""])[^'""]+\.vue\k<quote>"))
            {
                var name = imported.Groups["name"].Value;
                if (drawn.Contains(Normalised(name)) || Regex.IsMatch(templateText, $@"(?<![\w$.-]){Regex.Escape(name)}(?![\w$-])")) continue;
                var usesInScript = Regex.Matches(masked, $@"(?<![\w$.]){Regex.Escape(name)}(?![\w$])").Count;
                if (usesInScript > 1) continue;

                var line = AngularComponents.LineAt(original, imported.Index);
                yield return new LogicFinding(id, line,
                    $"`{name}` is imported from a .vue file on line {line} and never drawn: the template has no `<{name}>`, nor its kebab-case form, " +
                    $"and nothing else in the script uses it - ESLint's no-unused-vars rule reports it, \"'{name}' is defined but never used.\"", null);
            }
        }
    }

    /// <summary>A component's name as the template may write it, in lower case without its dashes: MyCard, my-card and mycard alike.</summary>
    private static string Normalised(string name) => name.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
}
