using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes in a React component that React itself reports: a hook called where it is not called on every draw - the rules of
/// hooks, as React's own lint rule says them - state set while the component is drawn, which React stops with "Too many
/// re-renders", and the items of a list made with map given no key, which React warns of; and, in ReactLogicPatterns.Components,
/// what a component declares and never uses, and what has it drawn again for nothing. Read in the JavaScript a JSX file's JSX is
/// written as, with each line and column where it was.
/// </summary>
public static partial class ReactLogicPatterns
{
    private static readonly IReadOnlySet<string> JsxFiles = CodePattern.Files(".jsx", ".tsx");

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        new WebPattern("react-hook-not-called-every-time", JsxFiles, HooksNotCalledEveryTime, Severity.Error, Confidence.Certain),
        new WebPattern("react-state-set-while-drawing", JsxFiles, StateSetWhileDrawing, Severity.Error, Confidence.Certain),
        new WebPattern("react-list-item-without-key", JsxFiles, ListItemsWithoutKeys, Severity.Warning, Confidence.Certain),
        new WebPattern("react-component-never-used", JsxFiles, ComponentsNeverUsed, Severity.Warning, Confidence.Certain),
        new WebPattern("react-prop-never-used", JsxFiles, PropsNeverUsed, Severity.Warning, Confidence.Certain),
        new WebPattern("react-state-never-read", JsxFiles, (id, source) => StateNeverReadOrSet(id, source, read: true), Severity.Warning, Confidence.Certain),
        new WebPattern("react-state-never-set", JsxFiles, (id, source) => StateNeverReadOrSet(id, source, read: false), Severity.Suggestion, Confidence.Certain),
        new WebPattern("react-context-value-made-each-draw", JsxFiles, ContextValuesMadeOnEveryDraw, Severity.Warning, Confidence.Certain),
        new WebPattern("react-dependency-made-each-draw", JsxFiles, DependenciesMadeOnEveryDraw, Severity.Warning, Confidence.Certain),
        new WebPattern("react-effect-sets-state-every-draw", JsxFiles, EffectsSettingStateEveryDraw, Severity.Error, Confidence.Likely),
        new WebPattern("react-component-too-large", JsxFiles, ComponentsTooLarge, Severity.Suggestion, Confidence.Certain),
    ];

    private const string RulesOfHooks = "React's own lint rule for hooks, react-hooks/rules-of-hooks, reports it";

    // ---- hooks ----

    private static IEnumerable<LogicFinding> HooksNotCalledEveryTime(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (Match call in HookCall().Matches(code.Text))
        {
            if (IsDefinition(code.Text, call.Index)) continue;

            var at = call.Index;
            var hook = call.Groups["hook"].Value;
            var line = code.LineOf(at);
            if (IsSwitchedOff(source, line, "react-hooks/rules-of-hooks")) continue;

            var said = $"`{hook}` on line {line}";
            var function = code.FunctionAround(at);

            // A function with no name passed to another, at the file's top level, may be a component given to a function that
            // makes one - React's rule says nothing of it; inside a component or a hook, it is a callback.
            if (function is { IsComponentOrHook: false, Name: null } && !code.IsInsideComponentOrHook(function)) continue;

            string? message = function switch
            {
                null => $"{said} is called outside any component - a hook belongs to the component or hook that calls it, and React has " +
                        $"none to give it to - {Reported(hook, "cannot be called at the top level. React Hooks must be called in a React function component or a custom React Hook function.")}",
                { IsComponentOrHook: false, Name: null } =>
                        $"{said} is called inside a function passed to another - which may call it any number of times, or none, on each draw - " +
                        $"{Reported(hook, "cannot be called inside a callback. React Hooks must be called in a React function component or a custom React Hook function.")}",
                { IsComponentOrHook: false, Name: { } named } =>
                        $"{said} is called in `{named}`, which is neither a component - its name would start with a capital - nor a hook - it would " +
                        $"start with use - {Reported(hook, $"is called in function \"{named}\" that is neither a React function component nor a custom React Hook function. React component names must start with an uppercase letter. React Hook names must start with the word \"use\".")}",
                _ => WhyNotEveryTime(code, function, at, said, hook),
            };

            if (message is not null) yield return new LogicFinding(id, line, message, null);
        }
    }

    /// <summary>Why a hook in a component or a hook of its own is not called on every draw, in the same place - or null when it is.</summary>
    private static string? WhyNotEveryTime(ReactCode code, CodeRange function, int at, string said, string hook)
    {
        var around = code.BlocksAround(at, function);
        if (around.FirstOrDefault(block => block.Kind == RangeKind.Loop) is { } loop)
            return $"{said} is called inside the `{loop.Keyword}` loop on line {code.LineOf(loop.Start)} - once for each time round it, which can differ from " +
                   $"one draw to the next, while React matches each hook to what it holds by the order hooks are called in - " +
                   Reported(hook, "may be executed more than once. Possibly because it is called in a loop. React Hooks must be called in the exact same order in every component render.");

        const string Conditionally = "is called conditionally. React Hooks must be called in the exact same order in every component render.";
        if (around.FirstOrDefault(block => block.Kind == RangeKind.Conditional) is { } branch)
            return $"{said} is called inside the `{branch.Keyword}` on line {code.LineOf(branch.Start)}, so only on some draws - React matches each hook to what it " +
                   $"holds by the order hooks are called in, so one left out moves every hook after it onto another's - {Reported(hook, Conditionally)}";

        if (code.ChoiceBefore(at, function) is { } choice)
            return $"{said} is called only when the `{choice}` before it lets it be - React matches each hook to what it holds by the order hooks are " +
                   $"called in, so one left out moves every hook after it onto another's - {Reported(hook, Conditionally)}";

        if (code.ReturnBefore(at, function) is { } returned)
            return $"{said} comes after the `return` on line {code.LineOf(returned)}, so a draw that returns there never calls it - React matches each hook to " +
                   $"what it holds by the order hooks are called in - {Reported(hook, Conditionally + " Did you accidentally call a React Hook after an early return?")}";

        return null;
    }

    /// <summary>
    /// Whether the code's author has switched React's lint rule off for this line - an eslint-disable-next-line comment on the
    /// line above naming it, or none, an eslint-disable-line on the line itself, or an eslint-disable for the whole file - as
    /// what they have said is meant.
    /// </summary>
    private static bool IsSwitchedOff(SourceFile source, int line, string rule)
    {
        bool Names(Match comment) => comment.Groups["rules"].Value.Trim() is var rules && (rules.Length == 0 || rules.Contains(rule, StringComparison.Ordinal));

        var above = line >= 2 ? DisabledFor().Match(source.Lines[line - 2]) : Match.Empty;
        if (above.Success && above.Groups["which"].Value == "-next-line" && Names(above)) return true;

        var here = DisabledFor().Match(source.Lines[line - 1]);
        if (here.Success && here.Groups["which"].Value == "-line" && Names(here)) return true;

        // A whole file's is written only in /* */.
        return source.Lines.Select(written => DisabledFor().Match(written))
            .Any(comment => comment.Success && comment.Value.StartsWith("/*", StringComparison.Ordinal) && comment.Groups["which"].Value.Length == 0 && Names(comment));
    }

    [GeneratedRegex(@"(?://|/\*)\s*eslint-disable(?<which>-next-line|-line)?(?<rules>[^*\n]*)")]
    private static partial Regex DisabledFor();

    private static string Reported(string hook, string rest) => $"{RulesOfHooks}: \"React Hook \"{hook}\" {rest}\"";

    /// <summary>Whether the name at <paramref name="at"/> is a function's being defined - function useCounter( - not a call.</summary>
    private static bool IsDefinition(string text, int at) => FunctionKeywordBefore().IsMatch(text[Math.Max(0, at - 40)..at]);

    // ---- state ----

    private static IEnumerable<LogicFinding> StateSetWhileDrawing(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (var function in code.Functions.Where(function => function.IsComponentOrHook))
        {
            var setters = StateDeclared().Matches(code.Text[function.Start..function.End])
                .Where(declared => code.FunctionAround(function.Start + declared.Index) == function)
                .Select(declared => declared.Groups["setter"].Value).ToHashSet(StringComparer.Ordinal);
            if (setters.Count == 0) continue;

            foreach (Match call in NameCalled().Matches(code.Text, function.Start))
            {
                if (call.Index >= function.End) break;
                var setter = call.Groups["name"].Value;
                var at = call.Index;
                if (!setters.Contains(setter) || code.FunctionAround(at) != function) continue;
                if (code.BlocksAround(at, function).Count > 0 || code.ChoiceBefore(at, function) is not null || code.ReturnBefore(at, function) is not null) continue;

                var line = code.LineOf(at);
                if (IsSwitchedOff(source, line, "react-hooks/set-state-in-render")) continue;

                var column = at - code.LineStart(line);
                var written = source.Lines[line - 1];
                const string ReactSays = "React draws it again, which sets it again, until React stops with \"Too many re-renders. React limits the number of " +
                                         "renders to prevent an infinite loop.\" - and React's own lint rule, react-hooks/set-state-in-render, reports it: " +
                                         "\"Cannot call setState during render\"";

                if (EventAttributeBefore().Match(written[..column]) is { Success: true } attribute)
                {
                    var handler = attribute.Groups["event"].Value;
                    yield return new LogicFinding(id, line,
                        $"`{handler}={{{setter}(...)}}` on line {line} calls `{setter}` while the component is drawn, not when the event happens - " +
                        $"it is given what {setter} gives back - so each draw sets the state, and {ReactSays}.",
                        LocalFix.ReplaceLine(id, $"Give {handler} a function that calls {setter}",
                            $"{handler} needs a function to call when the event happens: () => {setter}(...) is one, and calls {setter} only then.",
                            source.Path, line, written[..column] + "() => " + written[column..]));
                }
                else
                {
                    yield return new LogicFinding(id, line,
                        $"`{setter}(...)` on line {line} sets the component's state each time it is drawn - and setting state draws it again - so {ReactSays}.",
                        null);
                }
            }
        }
    }

    // ---- keys ----

    private static IEnumerable<LogicFinding> ListItemsWithoutKeys(string id, SourceFile source)
    {
        if (ReactCode.Of(source) is not { } code) yield break;

        foreach (var element in code.Read.Expressions)
        {
            if (element.Attributes.Any(attribute => attribute.IsSpread || attribute.Name == "key")) continue;
            if (code.MapCallbackGiving(element.Start) is not { } map) continue;

            var tag = element.IsFragment ? "<>" : $"<{element.Name}>";
            var keyed = element.IsFragment ? "a <Fragment key={...}> in place of the <>, as a <> can have no key" : $"a key={{...}} in the <{element.Name}>";
            yield return new LogicFinding(id, element.Line,
                $"`{tag}` on line {element.Line} is what the `map` on line {code.LineOf(map)} gives back for each item, and has no `key` - React tells a " +
                $"list's items apart by their keys, to keep each one's state with it when the list changes, and warns: \"Each child in a list should " +
                $"have a unique \"key\" prop.\" Give it {keyed}, a value that differs from item to item and stays with its item.",
                null);
        }
    }

    [GeneratedRegex(@"(?<![\w$.])(?<hook>(?:[A-Z][\w$]*\.)?use[A-Z0-9][\w$]*)\s*\(")]
    private static partial Regex HookCall();

    [GeneratedRegex(@"\bfunction\s*\*?\s*$")]
    private static partial Regex FunctionKeywordBefore();

    [GeneratedRegex(@"\[\s*[\w$]*\s*,\s*(?<setter>[\w$]+)\s*\]\s*=\s*(?:React\s*\.\s*)?(?:useState|useReducer)\s*[(<]")]
    private static partial Regex StateDeclared();

    [GeneratedRegex(@"(?<![\w$.])(?<name>[\w$]+)\s*\(")]
    private static partial Regex NameCalled();

    [GeneratedRegex(@"\b(?<event>on[A-Z][\w]*)\s*=\s*\{\s*$")]
    private static partial Regex EventAttributeBefore();
}

/// <summary>What a range of a JSX file's JavaScript is: a function's body, a loop's, a branch's, or another block.</summary>
internal enum RangeKind
{
    Function,
    Loop,
    Conditional,
    Other,
}

/// <summary>
/// A range of the JavaScript, from its opening bracket - or, for an arrow function's expression, the start of it - to just
/// after its end; for a function, the name it is given and where it begins, and for a loop or a branch the keyword that opens it.
/// </summary>
internal sealed record CodeRange(RangeKind Kind, int Start, int End, string? Name, string? Keyword, int Begins, bool IsWrappedComponent)
{
    /// <summary>Whether React takes it for a component - its name starts with a capital, or memo or forwardRef is given it - or a hook, named use and a capital or a digit.</summary>
    public bool IsComponentOrHook =>
        IsWrappedComponent || (Name is { Length: > 0 } name && (char.IsUpper(name[0]) || name == "use" || (name.Length > 3 && name.StartsWith("use", StringComparison.Ordinal) && (char.IsUpper(name[3]) || char.IsDigit(name[3])))));
}

/// <summary>
/// A JSX file's JavaScript as the React checks read it - its JSX written as JavaScript, a .tsx file's types taken out, and its
/// strings, comments and template text blanked - with every function, loop, branch and block in it; read once for each file.
/// </summary>
internal sealed partial class ReactCode
{
    public required JsxRead Read { get; init; }
    public required string Text { get; init; }

    /// <summary>The same JavaScript with its strings, comments and template text left in, each character where <see cref="Text"/> has it.</summary>
    public required string Written { get; init; }

    public required IReadOnlyList<CodeRange> Ranges { get; init; }
    private readonly List<int> _lineStarts = [0];

    public IEnumerable<CodeRange> Functions => Ranges.Where(range => range.Kind == RangeKind.Function);

    private static readonly ConditionalWeakTable<SourceFile, ReactCode?> ReadBefore = new();

    public static ReactCode? Of(SourceFile source) => ReadBefore.GetValue(source, Reading);

    private static ReactCode? Reading(SourceFile source)
    {
        var read = JsxLogicPatterns.ReadOf(source);
        if (read.Expressions.Count == 0 || JsxLogicPatterns.AsJavaScript(source) is not { } javaScript || LogicLines.Of(javaScript) is not { } lines) return null;

        var text = string.Join("\n", CodeText.MaskAll(lines, Syntax.CLike, Backticks.TemplateStrings));
        var code = new ReactCode { Read = read, Text = text, Written = string.Join("\n", lines), Ranges = RangesOf(text) };
        for (var at = 0; at < text.Length; at++)
            if (text[at] == '\n') code._lineStarts.Add(at + 1);
        return code;
    }

    public int LineOf(int at)
    {
        var found = _lineStarts.BinarySearch(at);
        return (found >= 0 ? found : ~found - 1) + 1;
    }

    public int LineStart(int line) => _lineStarts[line - 1];

    /// <summary>The innermost function around <paramref name="at"/>, or null at the file's top level.</summary>
    public CodeRange? FunctionAround(int at) =>
        Ranges.Where(range => range.Kind == RangeKind.Function && range.Start <= at && at < range.End).MaxBy(range => range.Start);

    /// <summary>
    /// The component or hook that draws what is written at <paramref name="at"/> - the innermost one around it, through the
    /// functions it passes to others - or null when there is none, or when useMemo or useCallback is given the function there,
    /// and so keeps what it makes from draw to draw.
    /// </summary>
    public CodeRange? DrawnBy(int at)
    {
        foreach (var function in Functions.Where(range => range.Start <= at && at < range.End).OrderByDescending(range => range.Start))
        {
            if (function.IsComponentOrHook) return function;
            if (KeptCallOpen().IsMatch(Text[Math.Max(0, function.Begins - 40)..function.Begins])) return null;
        }

        return null;
    }

    [GeneratedRegex(@"\b(?:useMemo|useCallback)\s*\(\s*$")]
    private static partial Regex KeptCallOpen();

    /// <summary>Whether a component or a hook holds the function, however deep inside it.</summary>
    public bool IsInsideComponentOrHook(CodeRange function) =>
        Ranges.Any(range => range.Kind == RangeKind.Function && range.IsComponentOrHook && range.Start < function.Start && function.End <= range.End);

    /// <summary>The loops and branches around <paramref name="at"/> inside the function, innermost first.</summary>
    public IReadOnlyList<CodeRange> BlocksAround(int at, CodeRange function) =>
        Ranges.Where(range => range.Kind is RangeKind.Loop or RangeKind.Conditional && range.Start > function.Start && range.Start <= at && at < range.End)
            .OrderByDescending(range => range.Start).ToList();

    /// <summary>
    /// The ?, &amp;&amp;, || or ?? before <paramref name="at"/> in the same expression - what decides whether the code there runs -
    /// or null when there is none.
    /// </summary>
    public string? ChoiceBefore(int at, CodeRange function)
    {
        var depth = 0;
        for (var before = at - 1; before > function.Start; before--)
        {
            var character = Text[before];
            if (character is ')' or ']' or '}') depth++;
            else if (character is '(' or '[' or '{')
            {
                if (depth == 0) return null;
                depth--;
            }
            else if (depth == 0 && character is ';' or ',') return null;
            else if (depth == 0 && character == '\n' && StatementEndsAt(before)) return null;
            else if (depth == 0 && character is '&' or '|' or '?' && Text[before - 1] == character) return new string(character, 2);
            else if (depth == 0 && character == '?' && Text[before + 1] is not ('.' or '?')) return "?";
        }

        return null;
    }

    private static readonly HashSet<string> WordsBeforeAValue = new(StringComparer.Ordinal)
        { "return", "typeof", "new", "await", "yield", "in", "of", "instanceof", "void", "delete", "case", "else", "do", "extends", "default", "as", "satisfies" };

    private static readonly HashSet<string> WordsBetweenValues = new(StringComparer.Ordinal) { "in", "of", "instanceof", "as", "satisfies" };

    /// <summary>
    /// Whether JavaScript ends a statement at the line's end at <paramref name="lineEnd"/> though no ; is written there: the
    /// line ends with a value, and the next begins with what cannot go on from one - a name, a string, a { or a !.
    /// </summary>
    private bool StatementEndsAt(int lineEnd)
    {
        var last = lineEnd;
        while (last >= 0 && char.IsWhiteSpace(Text[last])) last--;
        var next = lineEnd;
        while (next < Text.Length && char.IsWhiteSpace(Text[next])) next++;
        if (last < 0 || next >= Text.Length) return false;

        // Where Text has only blanks, what is written there says whether a regular expression is, rather than a comment.
        var blanked = Written[(last + 1)..lineEnd].TrimStart();
        var endsWithAPattern = blanked.StartsWith('/') && !blanked.StartsWith("//", StringComparison.Ordinal) && !blanked.StartsWith("/*", StringComparison.Ordinal);
        var endsWithAValue = endsWithAPattern || Text[last] switch
        {
            ')' or ']' or '}' or '"' or '\'' or '`' => true,
            '+' or '-' => last > 0 && Text[last - 1] == Text[last],
            var character => CodeText.IsWordChar(character) && !WordsBeforeAValue.Contains(WordAround(last)),
        };
        if (!endsWithAValue) return false;

        return Text[next] is '{' or '~' or '@' or '#' or '"' or '\'' || Text[next] == '!' && !Text.AsSpan(next).StartsWith("!=") ||
               CodeText.IsWordChar(Text[next]) && !WordsBetweenValues.Contains(WordAround(next));
    }

    /// <summary>The whole word the character at <paramref name="at"/> is in.</summary>
    private string WordAround(int at)
    {
        var (start, end) = (at, at + 1);
        while (start > 0 && CodeText.IsWordChar(Text[start - 1])) start--;
        while (end < Text.Length && CodeText.IsWordChar(Text[end])) end++;
        return Text[start..end];
    }

    /// <summary>
    /// Where a return of the function itself is that ends before <paramref name="at"/> - an early one - or null when none
    /// does: the return whose value holds <paramref name="at"/> is not one.
    /// </summary>
    public int? ReturnBefore(int at, CodeRange function)
    {
        foreach (Match returned in ReturnWord().Matches(Text[function.Start..at]))
        {
            var position = function.Start + returned.Index;
            if (FunctionAround(position) == function && EndsBefore(position + returned.Length, at)) return position;
        }

        return null;
    }

    /// <summary>Whether the statement going on at <paramref name="from"/> ends before <paramref name="at"/>: at a ;, a line's end or the block's }.</summary>
    private bool EndsBefore(int from, int at)
    {
        var depth = 0;
        for (var position = from; position < at; position++)
        {
            var character = Text[position];
            if (character is '(' or '[' or '{') depth++;
            else if (character is ')' or ']' or '}')
            {
                if (depth == 0) return true;
                depth--;
            }
            else if (depth == 0 && character is ';' or '\n' && Text[from..position].Trim().Length > 0) return true;
        }

        return false;
    }

    /// <summary>
    /// Where the map is whose function gives back what starts at <paramref name="at"/> - items.map(item =&gt; &lt;li&gt;...) or a
    /// return in its body - or null when it is not given back by one.
    /// </summary>
    public int? MapCallbackGiving(int at)
    {
        if (FunctionAround(at) is not { } function) return null;

        var before = at - 1;
        while (before >= function.Start && (char.IsWhiteSpace(Text[before]) || Text[before] == '(')) before--;

        // An arrow function's expression is what it gives back, from its start; a function's body gives back what its return does.
        var givenBack = Text[function.Start] != '{'
            ? before < function.Start
            : before >= function.Start + 6 && Text[(before - 5)..(before + 1)] == "return" && !CodeText.IsWordChar(Text[before - 6]) && FunctionAround(before) == function;
        if (!givenBack) return null;

        return MapCallOpen().Match(Text[..function.Begins].TrimEnd()) is { Success: true } map ? map.Index : null;
    }

    [GeneratedRegex(@"\breturn\b")]
    private static partial Regex ReturnWord();

    [GeneratedRegex(@"(?:\?\.|\.)\s*map\s*\($")]
    private static partial Regex MapCallOpen();

    // ---- reading the ranges ----

    private enum Opened
    {
        Paren,
        Bracket,
        Brace,
        ArrowExpression,

        /// <summary>The one statement an if, for or while written without braces runs.</summary>
        Statement,
    }

    private sealed record Open(Opened Kind, int Start, RangeKind? Range, string? Name, string? Keyword, int Begins, bool IsWrappedComponent);

    private static readonly HashSet<string> LoopKeywords = new(StringComparer.Ordinal) { "for", "while" };
    private static readonly HashSet<string> BranchKeywords = new(StringComparer.Ordinal) { "if", "switch" };

    private static IReadOnlyList<CodeRange> RangesOf(string text)
    {
        var ranges = new List<CodeRange>();
        var open = new Stack<Open>();
        // Where each ) closed - and so where the ( it matched opened - for what comes after it.
        var parenOpenedAt = new Dictionary<int, int>();

        void Close(int end)
        {
            var closing = open.Pop();
            if (closing.Range is { } kind) ranges.Add(new CodeRange(kind, closing.Start, end, closing.Name, closing.Keyword, closing.Begins, closing.IsWrappedComponent));
        }

        // A , ends an arrow function's expression; a ; or a closing bracket ends a statement too.
        void CloseExpressions(int at, bool statements)
        {
            while (open.TryPeek(out var top) && (top.Kind == Opened.ArrowExpression || (statements && top.Kind == Opened.Statement))) Close(at);
        }

        for (var at = 0; at < text.Length; at++)
        {
            var character = text[at];
            switch (character)
            {
                case '(':
                    open.Push(new Open(Opened.Paren, at, null, null, null, at, false));
                    break;
                case '[':
                    open.Push(new Open(Opened.Bracket, at, null, null, null, at, false));
                    break;
                case '{':
                    open.Push(BraceAt(text, at, parenOpenedAt));
                    break;
                case ')' or ']' or '}':
                    CloseExpressions(at, statements: true);
                    if (open.Count == 0) break;
                    var closesParen = character == ')' && open.Peek().Kind == Opened.Paren;
                    if (closesParen) parenOpenedAt[at] = open.Peek().Start;
                    Close(at + 1);
                    if (closesParen && StatementAfter(text, at, parenOpenedAt[at]) is { } statement) open.Push(statement);
                    break;
                case ',':
                    CloseExpressions(at, statements: false);
                    break;
                case ';':
                    CloseExpressions(at, statements: true);
                    break;
                case '=' when at + 1 < text.Length && text[at + 1] == '>':
                    var body = SkipSpace(text, at + 2);
                    if (body < text.Length && text[body] != '{')
                    {
                        var (name, begins, wrapped) = ArrowNamed(text, at, parenOpenedAt);
                        open.Push(new Open(Opened.ArrowExpression, body, RangeKind.Function, name, null, begins, wrapped));
                    }

                    at++;
                    break;
            }
        }

        while (open.Count > 0) Close(text.Length);
        return ranges;
    }

    /// <summary>The statement an if, for or while closing its ( ) at <paramref name="closing"/> runs, when it is written without braces.</summary>
    private static Open? StatementAfter(string text, int closing, int opening)
    {
        var (word, _) = WordBefore(text, opening);
        var kind = BranchKeywords.Contains(word) ? RangeKind.Conditional : LoopKeywords.Contains(word) ? RangeKind.Loop : (RangeKind?)null;
        var body = SkipSpace(text, closing + 1);
        if (kind is null || body >= text.Length || text[body] is '{' or ';') return null;

        return new Open(Opened.Statement, body, kind, null, word, body, false);
    }

    /// <summary>What the { at <paramref name="at"/> opens, from what comes before it.</summary>
    private static Open BraceAt(string text, int at, Dictionary<int, int> parenOpenedAt)
    {
        var before = SkipSpaceBack(text, at - 1);
        if (before < 0) return new Open(Opened.Brace, at, RangeKind.Other, null, null, at, false);

        if (before >= 1 && text[before] == '>' && text[before - 1] == '=')
        {
            var (name, begins, wrapped) = ArrowNamed(text, before - 1, parenOpenedAt);
            return new Open(Opened.Brace, at, RangeKind.Function, name, null, begins, wrapped);
        }

        if (text[before] == ')' && parenOpenedAt.TryGetValue(before, out var paren))
        {
            var (word, wordStart) = WordBefore(text, paren);
            if (BranchKeywords.Contains(word)) return new Open(Opened.Brace, at, RangeKind.Conditional, null, word, at, false);
            if (LoopKeywords.Contains(word)) return new Open(Opened.Brace, at, RangeKind.Loop, null, word, at, false);
            if (word is "catch" or "with") return new Open(Opened.Brace, at, RangeKind.Other, null, word, at, false);

            if (word == "function") return Function(AssignedName(text, wordStart, parenOpenedAt), wordStart);
            if (word.Length > 0 && WordBefore(text, wordStart) is ("function", var keywordStart)) return Function((word, false), keywordStart);
            // A method written in an object or a class: render() { ... }.
            if (word.Length > 0) return Function((word, false), wordStart);

            return new Open(Opened.Brace, at, RangeKind.Other, null, null, at, false);

            Open Function((string? Name, bool Wrapped) named, int begins) => new(Opened.Brace, at, RangeKind.Function, named.Name, null, begins, named.Wrapped);
        }

        var (keyword, _) = WordBefore(text, before + 1);
        return keyword switch
        {
            "else" => new Open(Opened.Brace, at, RangeKind.Conditional, null, "else", at, false),
            "do" => new Open(Opened.Brace, at, RangeKind.Loop, null, "do", at, false),
            _ => new Open(Opened.Brace, at, RangeKind.Other, null, keyword.Length > 0 ? keyword : null, at, false),
        };
    }

    /// <summary>The name an arrow function at <paramref name="arrow"/> is given, where it begins, and whether memo or forwardRef makes it a component.</summary>
    private static (string? Name, int Begins, bool Wrapped) ArrowNamed(string text, int arrow, Dictionary<int, int> parenOpenedAt)
    {
        var before = SkipSpaceBack(text, arrow - 1);
        int begins;
        if (before >= 0 && text[before] == ')' && parenOpenedAt.TryGetValue(before, out var paren)) begins = paren;
        else
        {
            begins = before;
            while (begins > 0 && CodeText.IsWordChar(text[begins - 1])) begins--;
        }

        var (word, wordStart) = WordBefore(text, begins);
        if (word == "async") begins = wordStart;

        var (name, wrapped) = AssignedName(text, begins, parenOpenedAt);
        return (name, begins, wrapped);
    }

    /// <summary>
    /// The name a function beginning at <paramref name="begins"/> is given - const Card = ..., Card: ... - and whether it is
    /// given to memo or forwardRef, which makes it a component.
    /// </summary>
    private static (string? Name, bool Wrapped) AssignedName(string text, int begins, Dictionary<int, int> parenOpenedAt)
    {
        var before = SkipSpaceBack(text, begins - 1);
        var wrapped = false;
        if (before >= 0 && text[before] == '(' && WordBefore(text, before) is ("memo" or "forwardRef", var wrapperStart))
        {
            wrapped = true;
            before = SkipSpaceBack(text, wrapperStart - 1);
            if (before >= 0 && text[before] == '.') before = SkipSpaceBack(text, WordBefore(text, before).Start - 1);
        }

        var assigned = before >= 1 && (text[before] == ':' || (text[before] == '=' && text[before - 1] is not ('=' or '!' or '<' or '>')));
        if (!assigned) return (null, wrapped);

        var (name, _) = WordBefore(text, before);
        return (name.Length > 0 ? name : null, wrapped);
    }

    /// <summary>The word that ends just before <paramref name="end"/>, skipping space, and where it starts; empty when there is none.</summary>
    private static (string Word, int Start) WordBefore(string text, int end)
    {
        var last = SkipSpaceBack(text, end - 1);
        var start = last + 1;
        while (start > 0 && CodeText.IsWordChar(text[start - 1])) start--;
        return start <= last ? (text[start..(last + 1)], start) : ("", end);
    }

    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
        return at;
    }

    private static int SkipSpaceBack(string text, int at)
    {
        while (at >= 0 && char.IsWhiteSpace(text[at])) at--;
        return at;
    }
}
