using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Logic;

/// <summary>
/// React's components read for what they declare and never use - a component nothing draws, a prop it is given and never
/// reads, state never read or never set - for what has React draw them again for nothing - a context's value, or what an
/// effect depends on, made new on every draw, and an effect with no list of what it depends on that sets state - and for a
/// component grown past Axiom's line for one.
/// </summary>
public static partial class ReactLogicPatterns
{
    /// <summary>
    /// The lines a component can run to before it is said to be large: Axiom's own line - React's documentation gives none, and
    /// says only that a component should ideally do one thing, and be split into smaller ones as it grows.
    /// </summary>
    public const int LargestComponent = 300;

    // ---- the components a file declares ----

    /// <summary>
    /// The components the file declares at its top level: functions React takes for one - named with a capital, or given to
    /// memo or forwardRef - that give back JSX.
    /// </summary>
    private static IEnumerable<CodeRange> ComponentsOf(ReactCode code) =>
        code.Functions.Where(function => function.IsComponentOrHook && !IsHookName(function.Name) && code.FunctionAround(function.Begins) is null &&
                                         code.Read.Expressions.Any(element => element.Start >= function.Start && element.Start < function.End));

    private static bool IsHookName(string? name) =>
        name is { Length: >= 3 } named && named.StartsWith("use", StringComparison.Ordinal) && (named.Length == 3 || char.IsUpper(named[3]) || char.IsDigit(named[3]));

    [GeneratedRegex(@"\bclass\s+(?<name>[A-Z][\w$]*)\s+extends\s+(?:React\s*\.\s*)?(?:Pure)?Component\b[^{]*\{")]
    private static partial Regex ClassComponent();

    /// <summary>Where the bracket matching the one at <paramref name="open"/> is, or -1 when the code ends first.</summary>
    private static int Matching(string text, int open)
    {
        var depth = 0;
        for (var at = open; at < text.Length; at++)
        {
            if (text[at] is '{' or '(' or '[') depth++;
            else if (text[at] is '}' or ')' or ']' && --depth == 0) return at;
        }

        return -1;
    }

    /// <summary>Each place a name is used as itself - not after a dot, though after the three of ...name - and not where it is declared: const, let, var, function or class before it.</summary>
    private static IEnumerable<int> UsesOf(string text, string name, int from = 0, int to = int.MaxValue)
    {
        foreach (Match use in Regex.Matches(text, $@"(?<![\w$]|(?<!\.\.)\.){Regex.Escape(name)}(?![\w$])"))
        {
            if (use.Index < from || use.Index >= Math.Min(to, text.Length)) continue;
            if (Regex.IsMatch(text[Math.Max(0, use.Index - 12)..use.Index], @"\b(?:const|let|var|function|class)\s+$")) continue;
            yield return use.Index;
        }
    }

    [GeneratedRegex(@"module\s*\.\s*exports|\bexports\s*\.")]
    private static partial Regex CommonJsExport();

    /// <summary>Whether the file exports the name: export before its declaration, export default with it, or in an export { } list - or anything given to module.exports.</summary>
    private static bool IsExported(string text, string name) =>
        Regex.IsMatch(text, $@"\bexport\s+(?:default\s+)?(?:async\s+)?(?:function\s*\*?|class|const|let|var)\s+{Regex.Escape(name)}(?![\w$])") ||
        Regex.IsMatch(text, $@"\bexport\s+default\s+{Regex.Escape(name)}(?![\w$])") ||
        Regex.IsMatch(text, $@"\bexport\s*\{{[^}}]*(?<![\w$]){Regex.Escape(name)}(?![\w$])[^}}]*\}}") ||
        CommonJsExport().IsMatch(text);

    /// <summary>
    /// A component the file declares and never draws or uses, which it does not export either - so no file can: ESLint's
    /// no-unused-vars rule reports it. One used only inside its own code - drawing itself - is not used.
    /// </summary>
    private static IEnumerable<LogicFinding> ComponentsNeverUsed(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        var declared = ComponentsOf(code).Where(component => component.Name is not null && IsDeclared(code.Text, component))
            .Select(component => (Name: component.Name!, component.Begins, component.End, Assigned: IsAssigned(code.Text, component)))
            .ToList();
        foreach (Match classComponent in ClassComponent().Matches(code.Text))
        {
            var bodyClose = Matching(code.Text, classComponent.Index + classComponent.Length - 1);
            declared.Add((classComponent.Groups["name"].Value, classComponent.Index, bodyClose < 0 ? code.Text.Length : bodyClose + 1, false));
        }

        foreach (var (name, begins, end, assigned) in declared.DistinctBy(component => component.Name))
        {
            if (IsExported(code.Text, name)) continue;
            if (UsesOf(code.Text, name).Any(use => use < begins || use >= end)) continue;

            var line = code.LineOf(begins);
            if (IsSwitchedOff(source, line, "no-unused-vars")) continue;

            yield return new LogicFinding(id, line,
                $"`{name}`, the component on line {line}, is never drawn or used: no `<{name}>` is written in this file, and as it is not exported no other " +
                $"file can draw it - ESLint's no-unused-vars rule reports it, \"'{name}' is {(assigned ? "assigned a value" : "defined")} but never used.\" Draw it " +
                "where it is meant to be shown, export it for another file to, or take it out", null);
        }
    }

    /// <summary>
    /// Whether the component's name is one the file can use: declared as a function, or with const, let or var - not the name
    /// of a function written as a value, memo(function Card() { ... }), or of a method in an object, which no other line can.
    /// </summary>
    private static bool IsDeclared(string text, CodeRange component)
    {
        if (Regex.IsMatch(text, $@"\b(?:const|let|var)\s+{Regex.Escape(component.Name!)}(?![\w$])")) return true;

        return Regex.Matches(text, $@"\b(?:async\s+)?function\s*\*?\s*{Regex.Escape(component.Name!)}(?![\w$])")
            .Any(function => Regex.IsMatch(text[Math.Max(0, function.Index - 200)..function.Index], @"(?:^|[;{}\n]|\bexport(?:\s+default)?)\s*$") &&
                             !Regex.IsMatch(text[Math.Max(0, function.Index - 200)..function.Index], @"[(,:=?&|!\[]\s*$"));
    }

    /// <summary>Whether a component's function is given to a name - const Card = ... - rather than declared as one, function Card.</summary>
    private static bool IsAssigned(string text, CodeRange component) =>
        !Regex.IsMatch(text[component.Begins..Math.Min(text.Length, component.Begins + 9)], @"^(?:async\s+)?function\b") ||
        Regex.IsMatch(text[Math.Max(0, component.Begins - 80)..component.Begins], @"=\s*(?:(?:React\s*\.\s*)?(?:memo|forwardRef)\s*\(\s*)?$");

    // ---- props ----

    [GeneratedRegex(@"^\s*(?<key>[A-Za-z_$][\w$]*)\s*(?::\s*(?<local>[A-Za-z_$][\w$]*))?\s*(?:=[\s\S]*)?$")]
    private static partial Regex PropEntry();

    /// <summary>
    /// A prop a component takes from its props - function Card({ title, subtitle }) - and never reads. A component that also
    /// keeps the rest - { onClose, ...rest } - may take one only to leave it out of the rest, and is left alone.
    /// </summary>
    private static IEnumerable<LogicFinding> PropsNeverUsed(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (var component in ComponentsOf(code))
        {
            var parametersOpen = code.Text.IndexOf('(', component.Begins);
            if (parametersOpen < 0 || parametersOpen >= component.Start) continue;
            var patternOpen = SkipSpace(code.Text, parametersOpen + 1);
            if (patternOpen >= code.Text.Length || code.Text[patternOpen] != '{') continue;
            var patternClose = Matching(code.Text, patternOpen);
            if (patternClose < 0 || patternClose > component.Start) continue;

            var entries = Entries(code.Text, patternOpen + 1, patternClose).ToList();
            if (entries.Any(entry => entry.Text.TrimStart().StartsWith("...", StringComparison.Ordinal))) continue;

            foreach (var (text, start) in entries)
            {
                if (PropEntry().Match(text) is not { Success: true } entry) continue;
                var key = entry.Groups["key"].Value;
                var local = entry.Groups["local"].Success ? entry.Groups["local"].Value : key;
                var declaredAt = start + (entry.Groups["local"].Success ? entry.Groups["local"].Index : entry.Groups["key"].Index);
                if (UsesOf(code.Text, local, component.Begins, component.End).Any(use => use != declaredAt)) continue;

                var line = code.LineOf(declaredAt);
                if (IsSwitchedOff(source, line, "no-unused-vars")) continue;
                var name = component.Name is { } named ? $"`{named}`" : "The component";
                var renamed = local == key ? "" : $" as `{local}`";
                yield return new LogicFinding(id, line,
                    $"{name} takes `{key}` from its props{renamed} on line {line} and never uses it, so whatever a parent passes as `{key}` changes nothing " +
                    $"it draws or does - a name written differently where it is used, or a prop left over, are the usual causes", null);
            }
        }
    }

    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
        return at;
    }

    /// <summary>The entries of a list or a pattern between its brackets, split at the commas written directly in it, each with where it starts.</summary>
    private static IEnumerable<(string Text, int Start)> Entries(string text, int from, int to)
    {
        var depth = 0;
        var start = from;
        for (var at = from; at < to; at++)
        {
            if (text[at] is '{' or '(' or '[') depth++;
            else if (text[at] is '}' or ')' or ']') depth--;
            else if (text[at] == ',' && depth == 0)
            {
                if (text[start..at].Trim().Length > 0) yield return (text[start..at], start);
                start = at + 1;
            }
        }

        if (text[start..to].Trim().Length > 0) yield return (text[start..to], start);
    }

    // ---- state ----

    [GeneratedRegex(@"\[\s*(?<value>[A-Za-z_$][\w$]*)\s*,\s*(?<setter>[A-Za-z_$][\w$]*)\s*\]\s*=\s*(?:React\s*\.\s*)?(?<hook>useState|useReducer)\s*[(<]")]
    private static partial Regex StateWithBoth();

    /// <summary>
    /// State a component declares and never reads - each set draws the component again for nothing - or never sets, so it is
    /// a constant kept as state: ESLint's no-unused-vars rule reports either name.
    /// </summary>
    private static IEnumerable<LogicFinding> StateNeverReadOrSet(string id, SourceFile source, bool read)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (Match declared in StateWithBoth().Matches(code.Text))
        {
            if (code.FunctionAround(declared.Index) is not { IsComponentOrHook: true } owner) continue;

            var (value, setter, hook) = (declared.Groups["value"].Value, declared.Groups["setter"].Value, declared.Groups["hook"].Value);
            var line = code.LineOf(declared.Index);
            var ownerName = owner.Name is { } named ? $"`{named}`" : "the component";
            var checkedName = read ? value : setter;
            var checkedAt = declared.Groups[read ? "value" : "setter"].Index;
            if (UsesOf(code.Text, checkedName, owner.Begins, owner.End).Any(use => use != checkedAt)) continue;
            if (IsSwitchedOff(source, line, "no-unused-vars")) continue;

            yield return read
                ? new LogicFinding(id, line,
                    $"`{value}`, the state `{hook}` gives {ownerName} on line {line}, is never read - nothing drawn or worked out uses it - yet each call of " +
                    $"`{setter}` changes it and has React draw {ownerName} again, for nothing that shows it. ESLint's no-unused-vars rule reports it, " +
                    $"\"'{value}' is assigned a value but never used.\" Use it where it is meant to show, or take the state out", null)
                : new LogicFinding(id, line,
                    $"`{setter}`, on line {line}, is never called nor passed on, so `{value}` stays what `{hook}` starts it as and never changes - a constant " +
                    $"would do the same without being state. ESLint's no-unused-vars rule reports it, \"'{setter}' is assigned a value but never used.\"", null);
        }
    }

    // ---- what is made new on every draw ----

    [GeneratedRegex(@"\b(?:const|let|var)\s+(?<name>[A-Z][\w$]*)\s*=\s*(?:React\s*\.\s*)?createContext\s*[(<]")]
    private static partial Regex ContextCreated();

    /// <summary>
    /// What a name the component declares directly holds when it is made new on every draw - an object, an array or a function
    /// written there - or null when it is anything else, such as what useMemo or useCallback gives back.
    /// </summary>
    private static (string Kind, int Line, bool IsDeclaration)? MadeOnEveryDraw(ReactCode code, CodeRange component, string name)
    {
        foreach (Match declared in Regex.Matches(code.Text, $@"\b(?:const|let|var)\s+{Regex.Escape(name)}\s*=\s*|\bfunction\s+{Regex.Escape(name)}\s*\("))
        {
            if (declared.Index < component.Start || declared.Index >= component.End || code.FunctionAround(declared.Index) != component) continue;
            if (declared.Value.StartsWith("function", StringComparison.Ordinal)) return ("function", code.LineOf(declared.Index), true);
            if (WrittenKind(code.Text, declared.Index + declared.Length) is { } kind) return (kind, code.LineOf(declared.Index), false);
        }

        return null;
    }

    /// <summary>What eslint-plugin-react's rule calls a value made new on every draw: an object, an array, a function expression or declaration.</summary>
    private static string LintKind(string kind, bool isDeclaration) =>
        kind != "function" ? kind : isDeclaration ? "function declaration" : "function expression";

    /// <summary>What the value written at <paramref name="at"/> makes: an object, an array or a function - null for anything else.</summary>
    private static string? WrittenKind(string text, int at)
    {
        at = SkipSpace(text, at);
        if (at >= text.Length) return null;
        if (text[at] == '{') return "object";
        if (text[at] == '[') return "array";
        if (Regex.IsMatch(text[at..Math.Min(text.Length, at + 20)], @"^(?:async\s+)?function\b")) return "function";
        if (Regex.IsMatch(text[at..Math.Min(text.Length, at + 60)], @"^(?:async\s+)?[A-Za-z_$][\w$]*\s*=>")) return "function";

        var parenthesis = text[at] == '(' ? at : Regex.Match(text[at..Math.Min(text.Length, at + 8)], @"^async\s*\(") is { Success: true } async ? at + async.Length - 1 : -1;
        if (parenthesis < 0) return null;
        var close = Matching(text, parenthesis);
        return close > 0 && Regex.IsMatch(text[(close + 1)..Math.Min(text.Length, close + 8)], @"^\s*=>") ? "function" : null;
    }

    private static string Article(string kind) => kind == "array" ? "an array" : kind == "object" ? "an object" : "a function";

    /// <summary>
    /// A context's value written in the component that gives it - value={{ ... }}, or a name it declares as one - which is a
    /// new object each time the component is drawn, so every component that reads the context is drawn again.
    /// </summary>
    private static IEnumerable<LogicFinding> ContextValuesMadeOnEveryDraw(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;
        var contexts = ContextCreated().Matches(code.Text).Select(created => created.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);

        foreach (var element in code.Read.Expressions.SelectMany(InsideOf))
        {
            var context = element.Name.EndsWith(".Provider", StringComparison.Ordinal) ? element.Name[..^".Provider".Length]
                : contexts.Contains(element.Name) ? element.Name : null;
            if (context is null || element.Attributes.FirstOrDefault(attribute => attribute is { Name: "value", HasExpression: true }) is not { } value) continue;
            if (code.DrawnBy(element.Start) is not { } component) continue;

            var at = ValueStart(code, source, value);
            if (at < 0) continue;
            string? kind;
            var written = $"`value` given to `<{element.Name}>` on line {value.Line}";
            var line = value.Line;
            string lintSays;
            if (WrittenKind(code.Text, at) is { } literal)
            {
                kind = literal;
                lintSays = $"The {LintKind(kind, false)} passed as the value prop to the Context provider (at line {value.Line}) changes every render.";
            }
            else if (Regex.Match(code.Text[at..], @"^([A-Za-z_$][\w$]*)\s*[,}\]]") is { Success: true } named && MadeOnEveryDraw(code, component, named.Groups[1].Value) is { } made)
            {
                // Said where it is made, as eslint-plugin-react says it: that is the line to change.
                kind = made.Kind;
                line = made.Line;
                written = $"`{named.Groups[1].Value}`, made on line {made.Line} and given as the `value` of `<{element.Name}>` on line {value.Line},";
                lintSays = $"The '{named.Groups[1].Value}' {LintKind(kind, made.IsDeclaration)} (at line {made.Line}) passed as the value prop to the Context provider (at line {value.Line}) changes every render.";
            }
            else continue;
            if (IsSwitchedOff(source, line, "react/jsx-no-constructed-context-values")) continue;

            var owner = component.Name is { } ownerName ? $"`{ownerName}`" : "the component";
            var keptWith = kind == "function" ? "useCallback" : "useMemo";
            yield return new LogicFinding(id, line,
                $"The {written} is {Article(kind)} written in {owner}, so each time {owner} is drawn it is a new {kind}, and React draws again every " +
                $"component that reads `{context}` with useContext - even when nothing in it has changed. eslint-plugin-react's " +
                $"react/jsx-no-constructed-context-values rule reports it, \"{lintSays}\" Keep it the same from draw to draw with {keptWith}, as React's " +
                "documentation for useContext says under optimizing re-renders when passing objects and functions", null);
        }
    }

    /// <summary>An element and every element written inside it.</summary>
    private static IEnumerable<JsxElement> InsideOf(JsxElement element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var inside in InsideOf(child)) yield return inside;
    }

    /// <summary>
    /// Where the code in an attribute's braces starts, in the component's JavaScript - found on the attribute's line of the file
    /// as written, where every column is the same - or -1 when its braces do not start on that line.
    /// </summary>
    private static int ValueStart(ReactCode code, SourceFile source, JsxAttribute attribute)
    {
        if (source.Line(attribute.Line) is not { } written) return -1;
        var equals = written.IndexOf('=', Math.Max(0, attribute.Column - 1));
        var brace = equals < 0 ? -1 : written.IndexOf('{', equals);
        return brace < 0 ? -1 : SkipSpace(code.Text, code.LineStart(attribute.Line) + brace + 1);
    }

    [GeneratedRegex(@"(?<![\w$.])(?:React\s*\.\s*)?(?<hook>useEffect|useLayoutEffect|useInsertionEffect|useMemo|useCallback)\s*\(")]
    private static partial Regex HookWithDependencies();

    /// <summary>
    /// A name in the list of what an effect, useMemo or useCallback depends on, which the component makes new on every draw -
    /// an object, an array or a function it writes - so the list differs every time, and the effect runs after every draw.
    /// </summary>
    private static IEnumerable<LogicFinding> DependenciesMadeOnEveryDraw(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (Match call in HookWithDependencies().Matches(code.Text))
        {
            if (code.FunctionAround(call.Index) is not { IsComponentOrHook: true } component) continue;
            var open = call.Index + call.Length - 1;
            var close = Matching(code.Text, open);
            if (close < 0) continue;

            var arguments = Entries(code.Text, open + 1, close).ToList();
            if (arguments.Count < 2) continue;
            var listOpen = SkipSpace(code.Text, arguments[1].Start);
            if (listOpen >= close || code.Text[listOpen] != '[') continue;
            var listClose = Matching(code.Text, listOpen);
            if (listClose < 0) continue;

            var hook = call.Groups["hook"].Value;
            var hookLine = code.LineOf(call.Index);
            var listLine = code.LineOf(listOpen);
            if (IsSwitchedOff(source, hookLine, "react-hooks/exhaustive-deps")) continue;
            foreach (var (written, _) in Entries(code.Text, listOpen + 1, listClose))
            {
                var name = written.Trim();
                if (!Regex.IsMatch(name, @"^[A-Za-z_$][\w$]*$") || MadeOnEveryDraw(code, component, name) is not { } made) continue;
                if (IsSwitchedOff(source, made.Line, "react-hooks/exhaustive-deps")) continue;

                // Said where it is made, as React's rule says it: that is the line to change.
                var owner = component.Name is { } ownerName ? $"`{ownerName}`" : "the component";
                var effect = hook is "useMemo" or "useCallback";
                yield return new LogicFinding(id, made.Line,
                    $"`{name}`, {Article(made.Kind)} {owner} makes on line {made.Line}, is in the list of what `{hook}` on line {hookLine} depends on - a new " +
                    $"one each time {owner} is drawn - so the list differs on every draw, and " +
                    (effect ? $"`{hook}` works its value out again every time, keeping nothing. " : "the effect runs after every draw, not only when what it depends on changes. ") +
                    $"React's own lint rule for hooks, react-hooks/exhaustive-deps, reports it: \"The '{name}' {made.Kind} makes the dependencies of {hook} Hook " +
                    $"(at line {listLine}) change on every render.\" Write `{name}` inside the {(effect ? hook : "effect")}'s own function, or keep it the same with " +
                    $"{(made.Kind == "function" ? "useCallback" : "useMemo")}", null);
            }
        }
    }

    [GeneratedRegex(@"(?<![\w$.])(?:React\s*\.\s*)?(?<hook>useEffect|useLayoutEffect)\s*\(")]
    private static partial Regex EffectCall();

    [GeneratedRegex(@"^\s*(?:true|false|null|undefined|-?\d+(?:\.\d+)?|(?<quote>[""'`])\s*\k<quote>)\s*$")]
    private static partial Regex Constant();

    /// <summary>
    /// An effect given no list of what it depends on - so it runs after every draw - that sets the component's state each
    /// time it runs, to a value that is not one constant: setting it draws the component again, which runs the effect again.
    /// </summary>
    private static IEnumerable<LogicFinding> EffectsSettingStateEveryDraw(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (Match call in EffectCall().Matches(code.Text))
        {
            if (code.FunctionAround(call.Index) is not { IsComponentOrHook: true } component) continue;
            var open = call.Index + call.Length - 1;
            var close = Matching(code.Text, open);
            if (close < 0 || Entries(code.Text, open + 1, close).Count() != 1) continue;
            if (code.Functions.Where(function => function.Start > open && function.End <= close + 1).MinBy(function => function.Start) is not { } effect) continue;

            var setters = StateDeclared().Matches(code.Text[component.Start..component.End])
                .Where(declared => code.FunctionAround(component.Start + declared.Index) == component)
                .Select(declared => declared.Groups["setter"].Value).ToHashSet(StringComparer.Ordinal);

            foreach (Match set in NameCalled().Matches(code.Text[..effect.End], effect.Start))
            {
                var at = set.Index;
                if (!setters.Contains(set.Groups["name"].Value) || code.FunctionAround(at) != effect) continue;
                if (code.BlocksAround(at, effect).Count > 0 || code.ChoiceBefore(at, effect) is not null || code.ReturnBefore(at, effect) is not null) continue;

                var argumentsOpen = at + set.Length - 1;
                var argumentsClose = Matching(code.Text, argumentsOpen);
                if (argumentsClose < 0 || Constant().IsMatch(code.Text[(argumentsOpen + 1)..argumentsClose])) continue;

                var line = code.LineOf(at);
                var effectLine = code.LineOf(call.Index);
                if (IsSwitchedOff(source, effectLine, "react-hooks/exhaustive-deps")) continue;
                var owner = component.Name is { } ownerName ? $"`{ownerName}`" : "the component";
                var setter = set.Groups["name"].Value;
                var hook = call.Groups["hook"].Value;
                // Said at the effect, as React's rule says it: its missing list is what to change.
                yield return new LogicFinding(id, effectLine,
                    $"`{setter}(...)` on line {line} sets state each time the `{hook}` on line {effectLine} runs, and that effect is given no " +
                    $"list of what it depends on, so it runs after every draw of {owner} - setting the state draws {owner} again, which runs the effect " +
                    $"again, without end: React keeps drawing it and warns \"Maximum update depth exceeded.\" React's own lint rule for hooks, " +
                    $"react-hooks/exhaustive-deps, reports it: \"React Hook {hook} contains a call to '{setter}'. Without a list of dependencies, this can lead " +
                    "to an infinite chain of updates.\" Give the effect the list of values it depends on - `[]` to run it once - or work the value out while " +
                    "drawing, with no state for it", null);
                break;
            }
        }
    }

    // ---- copies ----

    /// <summary>The fewest lines, and the fewest characters of code not counting spaces, a component needs to be compared for a copy.</summary>
    private const int FewestLinesCompared = 5;

    private const int FewestCharactersCompared = 60;

    [GeneratedRegex(@"\b(?:const|let|var)\s+(?<pattern>[A-Za-z_$][\w$]*|\{[^}]*\}|\[[^\]]*\])|\bfunction\s+(?<pattern>[A-Za-z_$][\w$]*)")]
    private static partial Regex OwnNameDeclared();

    [GeneratedRegex(@"[A-Za-z_$][\w$]*|\s+|.", RegexOptions.Singleline)]
    private static partial Regex Token();

    /// <summary>
    /// Each component a file declares at its top level, with its name, its first line, how many lines it runs to, and its code
    /// as written - its strings and its JSX's text kept - with every space run made one and its own names set aside in the
    /// order it first uses them: its name, its parameters', and those it declares. Two components with the same are written
    /// the same, but for their own names. A name that is also what something else goes by - a JSX attribute's, an object's
    /// key - or a word of its text is kept as written: those are not its own to change. One too small to say anything by being
    /// alike - under five lines, or sixty characters - is left out.
    /// </summary>
    internal static IEnumerable<(string Name, int Line, int Lines, string Shape)> ComponentShapes(SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;
        var written = string.Join("\n", source.Lines);
        if (written.Length != code.Text.Length) yield break;

        foreach (var component in ComponentsOf(code))
        {
            if (component.Name is not { } name) continue;
            var (first, last) = (code.LineOf(component.Begins), code.LineOf(Math.Max(component.Begins, component.End - 1)));
            var text = written[component.Begins..component.End];
            if (last - first + 1 < FewestLinesCompared || text.Count(character => !char.IsWhiteSpace(character)) < FewestCharactersCompared) continue;

            // Its own names: its name, its parameters' - the first ( ) after where it begins - and each it declares.
            var masked = code.Text[component.Begins..component.End];
            var own = new HashSet<string>(StringComparer.Ordinal) { name };
            var parametersOpen = masked.IndexOf('(');
            var parametersClose = parametersOpen < 0 ? -1 : Matching(masked, parametersOpen);
            if (parametersClose > 0) own.UnionWith(Regex.Matches(masked[parametersOpen..parametersClose], @"[A-Za-z_$][\w$]*").Select(word => word.Value));
            foreach (Match declared in OwnNameDeclared().Matches(masked))
                own.UnionWith(Regex.Matches(declared.Groups["pattern"].Value, @"[A-Za-z_$][\w$]*").Select(word => word.Value));

            var placeholders = new Dictionary<string, int>(StringComparer.Ordinal);
            var shape = new System.Text.StringBuilder();
            foreach (Match token in Token().Matches(text))
            {
                if (char.IsWhiteSpace(token.Value[0])) shape.Append(' ');
                else if (own.Contains(token.Value) && masked[token.Index] == token.Value[0] && (token.Index <= parametersClose || IsItsOwnToName(masked, token)))
                {
                    if (!placeholders.TryGetValue(token.Value, out var number)) placeholders[token.Value] = number = placeholders.Count;
                    shape.Append('\u0001').Append(number).Append('\u0001');
                }
                else shape.Append(token.Value);
            }

            yield return (name, first, last - first + 1, shape.ToString());
        }
    }

    /// <summary>
    /// Whether a component could call what a word stands for anything else and stay the same: not after a dot, nor a JSX
    /// attribute's name, nor an object's key - a: 1, or the a of { a, b }, which is one as well.
    /// </summary>
    private static bool IsItsOwnToName(string text, Match word)
    {
        var after = text[(word.Index + word.Length)..Math.Min(text.Length, word.Index + word.Length + 40)];
        if (word.Index > 0 && text[word.Index - 1] == '.' && !text[..word.Index].EndsWith("...", StringComparison.Ordinal)) return false;
        if (Regex.IsMatch(after, @"^(?:\s*:|=\s*[{""'])")) return false;

        var depth = 0;
        for (var before = word.Index - 1; before >= 0; before--)
        {
            if (text[before] is '}' or ')' or ']') depth++;
            else if (text[before] is '{' or '(' or '[' && --depth < 0)
                return text[before] != '{' || !Regex.IsMatch(after, @"^\s*[,}]") || !Regex.IsMatch(text[..before], @"(?:[(,:\[?]|\s=|\b(?:const|let|var|return))\s*$");
        }

        return true;
    }

    // ---- size ----

    /// <summary>A component longer than <see cref="LargestComponent"/> lines, from where it begins to its end.</summary>
    private static IEnumerable<LogicFinding> ComponentsTooLarge(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (var component in ComponentsOf(code))
        {
            var (first, last) = (code.LineOf(component.Begins), code.LineOf(Math.Max(component.Begins, component.End - 1)));
            var lines = last - first + 1;
            if (lines <= LargestComponent) continue;

            var name = component.Name is { } named ? $"`{named}`" : "This component";
            yield return new LogicFinding(id, first,
                $"{name}, from line {first} to line {last}, is {lines} lines long - more than the {LargestComponent} Axiom takes as its line for one component; " +
                "React's documentation gives no number, and says that a component should ideally do one thing, and be split into smaller ones as it " +
                "grows. Draw each part it shows - a list, a form, a header - in a component of its own", null);
        }
    }
}
