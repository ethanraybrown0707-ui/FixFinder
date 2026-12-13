using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Web.Rendering;

/// <summary>
/// One declaration on the way to a style an element was drawn with: the file and line it is written on, the selector of its
/// rule - or the element's own style attribute - and the property and value written there.
/// </summary>
public sealed record StyleStep(string File, int Line, string Selector, string Property, string Value, bool InStyleAttribute = false)
{
    public string Said => InStyleAttribute
        ? $"the style attribute in `{System.IO.Path.GetFileName(File)}`, `{Property}: {Value}`"
        : $"`{System.IO.Path.GetFileName(File)}` line {Line}, `{Selector}` - `{Property}: {Value}`";
}

/// <summary>
/// Where the style an element was drawn with comes from: the declaration that set it, then, for a value written with var(),
/// each custom property it took its value from - or why it could not be followed.
/// </summary>
public sealed record StyleTraced(string Property, IReadOnlyList<StyleStep> Steps, string? NotFollowed = null)
{
    /// <summary>The declaration the value was in the end written in: the last custom property followed, or the declaration itself.</summary>
    public StyleStep? Origin => Steps.Count > 0 ? Steps[^1] : null;
}

/// <summary>
/// Follows a style an element was drawn with back to the declarations that gave it, by asking the browser which rules
/// matched the element (the DevTools protocol's CSS.getMatchedStylesForNode) and taking the one the cascade lets win: an
/// !important declaration over any other, then the element's own style attribute over rules, then the rule that comes
/// later. A value written with var() is followed to the custom property it names - declared on the element or on the
/// nearest element around it that declares it - up to <see cref="MostSteps"/> steps. Only rules the page's own stylesheets
/// hold are followed: a style the browser gives every page is said to be the browser's own.
/// </summary>
/// <remarks>
/// When any rule matching the element is in a cascade layer (@layer), the layers' own order decides first, which this does
/// not work out, so the style is not followed and that is said.
/// </remarks>
public sealed partial class StyleTrace
{
    /// <summary>The most declarations one style is followed through.</summary>
    public const int MostSteps = 5;

    private readonly DevToolsBrowser _browser;
    private readonly string _session;
    private readonly Dictionary<string, (string Address, int StartLine)> _sheets = new(StringComparer.Ordinal);

    private StyleTrace(DevToolsBrowser browser, string session)
    {
        _browser = browser;
        _session = session;
    }

    /// <summary>
    /// Starts following styles in a page's session: the browser's CSS domain is switched on, and every stylesheet it reads
    /// from then on is known by its address and the line it starts on - a style element's, in its page.
    /// </summary>
    public static async Task<StyleTrace> StartAsync(DevToolsBrowser browser, string session, CancellationToken cancellationToken)
    {
        var trace = new StyleTrace(browser, session);
        browser.EventSent += (method, from, sent) =>
        {
            if (from != session || method != "CSS.styleSheetAdded" || sent["header"] is not JsonObject header) return;
            if (header["styleSheetId"]?.GetValue<string>() is not { } id) return;
            lock (trace._sheets)
                trace._sheets[id] = (header["sourceURL"]?.GetValue<string>() ?? "", (int)(header["startLine"]?.GetValue<double>() ?? 0));
        };
        await browser.SendAsync("DOM.enable", session: session, cancellationToken: cancellationToken);
        await browser.SendAsync("CSS.enable", session: session, cancellationToken: cancellationToken);
        return trace;
    }

    /// <summary>The longhand properties a shorthand sets, for the properties <see cref="ElementSnapshot.Properties"/> keeps.</summary>
    private static IEnumerable<string> ShorthandsOf(string property)
    {
        var sides = BorderSide().Match(property);
        if (sides.Success)
        {
            yield return $"border-{sides.Groups["side"].Value}";
            yield return $"border-{sides.Groups["part"].Value}";
            yield return "border";
            yield break;
        }

        if (property.EndsWith("-radius", StringComparison.Ordinal)) yield return "border-radius";
        else if (property.StartsWith("margin-", StringComparison.Ordinal)) yield return "margin";
        else if (property.StartsWith("padding-", StringComparison.Ordinal)) yield return "padding";
        else if (property.StartsWith("background-", StringComparison.Ordinal)) yield return "background";
        else if (property.StartsWith("font-", StringComparison.Ordinal) || property == "line-height") yield return "font";
        else if (property.StartsWith("outline-", StringComparison.Ordinal)) yield return "outline";
        else if (property.StartsWith("text-decoration-", StringComparison.Ordinal)) yield return "text-decoration";
    }

    /// <summary>Properties an element takes from the element around it when nothing sets them on it - CSS's inherited ones, of those kept.</summary>
    private static bool IsInherited(string property) =>
        property.StartsWith("--", StringComparison.Ordinal) || property.StartsWith("font-", StringComparison.Ordinal)
        || property is "color" or "line-height" or "letter-spacing" or "text-transform" or "visibility";

    /// <summary>
    /// Where the style <paramref name="property"/> of the element <paramref name="findElement"/> - a script giving back the
    /// element - comes from, in the page <paramref name="page"/> as it is drawn now.
    /// </summary>
    public async Task<StyleTraced> FollowAsync(string findElement, string property, string page, CancellationToken cancellationToken)
    {
        try
        {
            var found = await _browser.SendAsync("Runtime.evaluate", new JsonObject { ["expression"] = findElement, ["returnByValue"] = false }, _session, cancellationToken);
            if (found["result"]?["objectId"]?.GetValue<string>() is not { } objectId)
                return new StyleTraced(property, [], "the element could not be found again in the page as drawn now");

            await _browser.SendAsync("DOM.getDocument", new JsonObject { ["depth"] = 0 }, _session, cancellationToken);
            var node = await _browser.SendAsync("DOM.requestNode", new JsonObject { ["objectId"] = objectId }, _session, cancellationToken);
            var nodeId = node["nodeId"]!.GetValue<int>();
            var matched = await _browser.SendAsync("CSS.getMatchedStylesForNode", new JsonObject { ["nodeId"] = nodeId }, _session, cancellationToken);

            var levels = new List<JsonObject> { matched };
            levels.AddRange((matched["inherited"] as JsonArray ?? []).OfType<JsonObject>());
            if (levels.Any(level => (level["matchedCSSRules"] as JsonArray ?? []).OfType<JsonObject>()
                    .Any(match => match["rule"]?["layers"] is JsonArray { Count: > 0 })))
                return new StyleTraced(property, [], "a rule matching it is in a cascade layer (@layer), whose order this does not work out");

            var steps = new List<StyleStep>();
            var wanted = property;
            for (var step = 0; step < MostSteps; step++)
            {
                var winner = Winner(levels, wanted, page);
                if (winner is null)
                {
                    var why = step == 0
                        ? "no rule of the page's own sets it, so it is the browser's own style, or what CSS starts every element with"
                        : $"nothing declares `{wanted}` on it or on an element around it, so the value given after it in var(), if any, is used";
                    return new StyleTraced(property, steps, why);
                }

                steps.Add(winner);
                if (VariableUsed().Match(winner.Value) is not { Success: true } used) break;
                wanted = used.Groups["name"].Value;
            }

            return new StyleTraced(property, steps);
        }
        catch (DevToolsException ex)
        {
            return new StyleTraced(property, [], $"the browser could not say ({ex.Message})");
        }
    }

    /// <summary>The declaration the cascade lets win for a property, on the element or - for an inherited one - the nearest element around it that has one.</summary>
    private StyleStep? Winner(IReadOnlyList<JsonObject> levels, string property, string page)
    {
        var names = new HashSet<string>(ShorthandsOf(property).Prepend(property), StringComparer.Ordinal);
        for (var level = 0; level < levels.Count; level++)
        {
            if (level > 0 && !IsInherited(property)) break;

            var candidates = new List<(bool Important, int Order, int Place, StyleStep Step)>();
            var rules = (levels[level]["matchedCSSRules"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            for (var order = 0; order < rules.Count; order++)
            {
                var rule = rules[order]["rule"] as JsonObject;
                if (rule?["origin"]?.GetValue<string>() != "regular") continue;
                var selector = rule["selectorList"]?["text"]?.GetValue<string>() ?? "";
                var sheet = rule["styleSheetId"]?.GetValue<string>();
                candidates.AddRange(Declared(rule["style"] as JsonObject, names, order).Select(found =>
                    (found.Important, found.Order, found.Place, Step(sheet, found.Line, selector, found.Name, found.Value, page))));
            }

            if (levels[level]["inlineStyle"] is JsonObject inline)
                candidates.AddRange(Declared(inline, names, int.MaxValue).Select(found =>
                    (found.Important, found.Order, found.Place, new StyleStep(page, 0, "", found.Name, found.Value, InStyleAttribute: true))));

            if (candidates.Count > 0)
                return candidates.OrderBy(candidate => candidate.Important).ThenBy(candidate => candidate.Order).ThenBy(candidate => candidate.Place).Last().Step;
        }

        return null;
    }

    /// <summary>The declarations written in a style - not those a shorthand stands for, which have no place of their own - that set one of the properties.</summary>
    private static IEnumerable<(string Name, string Value, bool Important, int Order, int Place, int Line)> Declared(JsonObject? style, HashSet<string> names, int order)
    {
        var properties = (style?["cssProperties"] as JsonArray ?? []).OfType<JsonObject>().ToList();
        for (var place = 0; place < properties.Count; place++)
        {
            var declared = properties[place];
            if (declared["range"] is not JsonObject range) continue;
            if (declared["disabled"]?.GetValue<bool>() == true || declared["parsedOk"]?.GetValue<bool>() == false) continue;
            var name = declared["name"]?.GetValue<string>() ?? "";
            if (!names.Contains(name)) continue;

            yield return (name, (declared["value"]?.GetValue<string>() ?? "").Trim(), declared["important"]?.GetValue<bool>() == true, order, place,
                (int)(range["startLine"]?.GetValue<double>() ?? 0));
        }
    }

    /// <summary>A declaration of a stylesheet as a step: its file - the page, for a style element in it - and its line, from 1.</summary>
    private StyleStep Step(string? sheet, int lineInSheet, string selector, string property, string value, string page)
    {
        (string Address, int StartLine) header;
        lock (_sheets) header = sheet is not null && _sheets.TryGetValue(sheet, out var known) ? known : ("", 0);
        var file = Uri.TryCreate(header.Address, UriKind.Absolute, out var address) && address.IsFile ? address.LocalPath : page;
        return new StyleStep(file, header.StartLine + lineInSheet + 1, Regex.Replace(selector, @"\s+", " ").Trim(), property, value);
    }

    /// <summary>
    /// The value a declaration had in a copy of its file kept at the last check: the last declaration of the property in a
    /// rule of the same selector - or null when the copy had no such rule, or no copy was kept.
    /// </summary>
    public static string? ValueIn(string? keptCopy, StyleStep step)
    {
        if (keptCopy is null || step.InStyleAttribute) return null;

        IEnumerable<StyleSheet> sheets = WebSources.IsHtml(step.File)
            ? HtmlPage.Read(keptCopy.Split('\n').Select(line => line.TrimEnd('\r')).ToList()).StyleSheets.Select(style => StyleSheet.Read(style.Css, style.Line))
            : [StyleSheet.Read(keptCopy)];

        var selector = Regex.Replace(step.Selector, @"\s+", " ").Trim();
        return sheets.SelectMany(sheet => sheet.StyleDeclarations)
            .Where(pair => Regex.Replace(pair.Rule.Selector, @"\s+", " ").Trim() == selector && pair.Declaration.Property == step.Property)
            .Select(pair => pair.Declaration.Value.Trim())
            .LastOrDefault();
    }

    /// <summary>The script that gives back the element a snapshot keeps: the one of its name, id and classes that comes at its place among those written so.</summary>
    public static string FindingScript(SnappedElement element)
    {
        static string Quoted(string? text) => text is null ? "null" : System.Text.Json.JsonSerializer.Serialize(text);
        return $$"""
            (() => {
              const classes = {{Quoted(string.Join(' ', element.Classes.Order(StringComparer.Ordinal)))}};
              let count = 0;
              for (const candidate of document.getElementsByTagName({{Quoted(element.Tag)}})) {
                if ((candidate.id || null) !== {{Quoted(element.Id)}}) continue;
                if ([...candidate.classList].sort().join(' ') !== classes) continue;
                if (++count === {{element.Occurrence}}) return candidate;
              }
              return null;
            })()
            """;
    }

    [GeneratedRegex(@"^border-(?<side>top|right|bottom|left)-(?<part>color|width|style)$")]
    private static partial Regex BorderSide();

    [GeneratedRegex(@"var\(\s*(?<name>--[A-Za-z0-9_-]+)")]
    private static partial Regex VariableUsed();
}
