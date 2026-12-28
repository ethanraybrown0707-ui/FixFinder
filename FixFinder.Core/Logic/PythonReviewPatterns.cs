using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;
using static FixFinder.Core.Logic.PythonBlocks;

namespace FixFinder.Core.Logic;

/// <summary>More of the mistakes Python programs make without failing: conditions that are always true, results thrown away,
/// loops that skip items.</summary>
public static partial class PythonReviewPatterns
{
    private static readonly IReadOnlySet<string> Python = CodePattern.Files(".py", ".pyw");

    private static CodePattern Pattern(
        string id, Func<string, SourceFile, IReadOnlyList<string>, IEnumerable<LogicFinding>> find,
        Severity severity = Severity.Warning, Confidence confidence = Confidence.Likely, FindingKind kind = FindingKind.Logic) =>
        new(id, Python, Syntax.Python, find, severity, confidence, kind);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Pattern("logic-python-or-constant", OrConstant, Severity.Error, Confidence.Certain),
        Pattern("logic-python-none-returned-assigned", NoneReturnedAssigned, Severity.Error, Confidence.Certain),
        Pattern("logic-python-missing-f-prefix", MissingFPrefix),
        Pattern("logic-python-method-not-called", MethodNotCalled, Severity.Error),
        Pattern("logic-python-modified-while-looping", ModifiedWhileLooping, Severity.Error),
        Pattern("logic-python-input-used-as-number", InputUsedAsNumber, Severity.Error),
        Pattern("logic-python-print-instead-of-return", PrintInsteadOfReturn, Severity.Error),
        Pattern("logic-python-returns-nothing-sometimes", ReturnsNothingSometimes),
        Pattern("logic-python-floor-division-average", FloorDivisionAverage),
        Pattern("logic-python-attribute-not-set", AttributeNotSet),
        Pattern("logic-python-return-print", ReturnPrint),
        Pattern("logic-python-statement-has-no-effect", StatementHasNoEffect, confidence: Confidence.Certain),
        Pattern("logic-python-shadowed-builtin", ShadowedBuiltin),
        Pattern("logic-python-unreachable-code", UnreachableCode, confidence: Confidence.Certain),
        Pattern("logic-python-duplicate-condition", DuplicateCondition),
        Pattern("logic-python-endless-while-true", EndlessWhileTrue, confidence: Confidence.Possible),
        Pattern("logic-python-range-skips-last", RangeSkipsLast, confidence: Confidence.Possible),
        Pattern("logic-python-bare-except", BareExcept),
        Pattern("logic-python-silent-except", SilentExcept, confidence: Confidence.Possible),
        Pattern("logic-python-shared-class-list", SharedClassList),
        Pattern("logic-python-none-comparison", NoneComparison, Severity.Suggestion, Confidence.Certain, FindingKind.Style),
        Pattern("logic-python-bool-comparison", BoolComparison, Severity.Suggestion, Confidence.Likely, FindingKind.Style),
        Pattern("logic-python-type-comparison", TypeComparison, Severity.Suggestion, Confidence.Likely, FindingKind.Style),
        Pattern("logic-python-range-len-loop", RangeLenLoop, Severity.Suggestion, Confidence.Likely, FindingKind.Style),
        Pattern("logic-python-file-not-closed", FileNotClosed, Severity.Suggestion, Confidence.Likely, FindingKind.Style),
        Pattern("logic-python-except-or", ExceptOr, Severity.Error, Confidence.Certain),
        Pattern("logic-python-main-never-called", MainNeverCalled, Severity.Error),
        Pattern("logic-python-or-before-in", OrBeforeIn, Severity.Error, Confidence.Certain),
    ];

    /// <summary><c>"a" or "e" in word</c> - two or more pieces of text joined with or, then in and what they are looked for in.</summary>
    [GeneratedRegex(@"(?<![\w.])(?<texts>(?:""[^""]*""|'[^']*')(?:\s+or\s+(?:""[^""]*""|'[^']*'))+)\s+(?<negated>not\s+)?in\s+(?<container>[A-Za-z_][\w.]*(?:\[[^\[\]]*\]|\(\))?)")]
    private static partial Regex OrBeforeInRegex();

    /// <summary>
    /// <c>if "a" or "e" in word:</c>: or is worked out last, so this is "a" or ("e" in word) - and "a", text that is not empty,
    /// counts as true by itself, so the condition is always true: "sky" was said to have a vowel. The change looks each one
    /// up in turn.
    /// </summary>
    private static IEnumerable<LogicFinding> OrBeforeIn(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            foreach (Match match in OrBeforeInRegex().Matches(source.Lines[i]))
            {
                // Read from the line as written, as masking blanks text; the match must start in code, not inside text or a comment.
                if (match.Index >= masked[i].Length || masked[i][match.Index] is not ('"' or '\'')) continue;

                // Compared, joined or turned round first - kind == "a" or "e" in word - the first text is not a condition by itself.
                if (Regex.IsMatch(masked[i][..match.Index], @"(?:[=!<>]=|[<>+*/%,&|^-]|\b(?:in|is|not|and))\s*$")) continue;

                var texts = Regex.Split(match.Groups["texts"].Value, @"\s+or\s+");
                var container = match.Groups["container"].Value;
                var negated = match.Groups["negated"].Success;
                var line = source.Lines[i];
                var each = string.Join(negated ? " and " : " or ", texts.Select(text => $"{text}{(negated ? " not" : "")} in {container}"));

                yield return new LogicFinding(id, i + 1,
                    $"or is worked out last, so this is {texts[0]} or ({string.Join(" or ", texts[1..])}{(negated ? " not" : "")} in {container}) - and " +
                    $"{texts[0]}, text that is not empty, counts as true by itself, so the condition is true whatever {container} holds",
                    Replace(id, $"Look each one up: {each}",
                        $"in looks up one value at a time, so each piece of text gets an in {container} of its own.",
                        source, i + 1, line[..match.Index] + each + line[(match.Index + match.Length)..]));
            }
        }
    }

    /// <summary><c>except ValueError or TypeError:</c> - two or more kinds of error joined with or, with as and a name or not.</summary>
    [GeneratedRegex(@"^(?<indent>\s*)except\s+(?<kinds>[A-Z]\w*(?:\.\w+)*(?:\s+or\s+[A-Z]\w*(?:\.\w+)*)+)\s*(?<name>as\s+[A-Za-z_]\w*\s*)?:(?<rest>.*)$")]
    private static partial Regex ExceptOrRegex();

    /// <summary>
    /// <c>except ValueError or TypeError:</c>: <c>ValueError or TypeError</c> is worked out first, as a value - or gives back the
    /// first of the two that counts as true, and every kind of error does - so the except catches ValueError alone, and a
    /// TypeError stopped the program. The change gives the kinds in brackets, which catches each.
    /// </summary>
    private static IEnumerable<LogicFinding> ExceptOr(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            if (ExceptOrRegex().Match(masked[i]) is not { Success: true } except) continue;

            var kinds = Regex.Split(except.Groups["kinds"].Value, @"\s+or\s+");
            var name = except.Groups["name"].Value.TrimEnd();
            var line = source.Lines[i];
            var caught = $"({string.Join(", ", kinds)})";

            yield return new LogicFinding(id, i + 1,
                $"`{except.Groups["kinds"].Value}` is worked out first, as a value, and or gives back the first that counts as true - {kinds[0]} - " +
                $"so the except catches {kinds[0]} alone, and {Listed(kinds[1..])} {(kinds.Length > 2 ? "are" : "is")} not caught",
                Replace(id, $"Catch each kind: except {caught}",
                    "except catches every kind of error in a bracketed list, so each of them is caught.",
                    source, i + 1, $"{except.Groups["indent"].Value}except {caught}{(name.Length > 0 ? " " + name : "")}:{line[(except.Groups["rest"].Index)..]}"));
        }
    }

    private static string Listed(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

    [GeneratedRegex(@"^def\s+main\s*\(\s*\)\s*(?:->\s*[^:]+)?:")]
    private static partial Regex MainDefined();

    /// <summary>
    /// A file that defines main() and never calls it: a def only makes the function, so the program runs to its end having
    /// done nothing - it printed nothing at all. Left alone wherever main is called - on a line of its own, under
    /// if __name__ == "__main__":, or anywhere outside main itself. The change calls it at the end of the file, under
    /// if __name__ == "__main__":, which is true when the file is the one run.
    /// </summary>
    private static IEnumerable<LogicFinding> MainNeverCalled(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var defined = Enumerable.Range(0, masked.Count).FirstOrDefault(i => MainDefined().IsMatch(masked[i]), -1);
        if (defined < 0) yield break;

        var (first, end) = Body(masked, defined);
        var called = Enumerable.Range(0, masked.Count).Any(i => (i < first || i >= end) && i != defined && Regex.IsMatch(masked[i], @"(?<![\w.])main\s*\("));
        if (called) yield break;

        yield return new LogicFinding(id, defined + 1,
            "main is made here and never called - a def only makes a function, and nothing runs it - so the program ends having done nothing",
            LocalFix.Insert(id, "Call main at the end: if __name__ == \"__main__\": main()",
                "Python runs a file from top to bottom, and a def only makes the function. Calling main at the end runs it; under " +
                "if __name__ == \"__main__\": it runs when the file is the one run, and not when another file imports it.",
                source.Path, source.Count + 1, ["", "", "if __name__ == \"__main__\":", "    main()"]))
        {
            NamedOnNoOtherLine = ["main"],
        };
    }

    private static LocalFix Replace(string id, string title, string explanation, SourceFile source, int line, string text) =>
        LocalFix.ReplaceLine(id, title, explanation, source.Path, line, text);

    private static string Original(SourceFile source, int line, Group group) => source.Lines[line].Substring(group.Index, group.Length);

    private const string Literal = @"(?:""[^""]*""|'[^']*'|-?\d+(?:\.\d+)?)";

    [GeneratedRegex(@"(?<![\w.])(?<left>[A-Za-z_][\w.]*(?:\[[^\]]*\])?(?:\(\))?)\s*(?<op>==|!=)\s*(?<first>" + Literal + @")(?<rest>(?:\s+(?<join>or|and)\s+" + Literal + @")+)(?=\s*(?:[:)]|$|\s+(?:or|and|if|else)\b))")]
    private static partial Regex OrConstantRegex();

    private static IEnumerable<LogicFinding> OrConstant(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            if (OrConstantRegex().Match(masked[i]) is not { Success: true } match) continue;

            // n != 1 and "s" or "" chooses between two values, as "s" if n != 1 else "" does: nothing is compared with "s".
            if (Regex.IsMatch(match.Groups["rest"].Value, @"^\s+and\b") && Regex.IsMatch(masked[i][(match.Index + match.Length)..], @"^\s*or\b")) continue;

            var joins = match.Groups["join"].Captures.Select(c => c.Value).Distinct().ToList();
            var op = match.Groups["op"].Value;
            if (joins.Count != 1 || (op == "==" && joins[0] == "and")) continue;

            var line = source.Lines[i];
            var left = Original(source, i, match.Groups["left"]);
            var restText = Original(source, i, match.Groups["rest"]);
            var values = new[] { Original(source, i, match.Groups["first"]) }
                .Concat(Regex.Matches(restText, @"(?:or|and)\s+(?<value>" + Literal + ")").Select(m => m.Groups["value"].Value))
                .ToList();

            var membership = op == "==" ? "in" : "not in";
            var replacement = $"{left} {membership} ({string.Join(", ", values)})";
            var written = line.Substring(match.Index, match.Length);
            var second = values[1];

            var consequence = joins[0] == "or"
                ? $"{second} on its own is a value that always counts as true, so the whole condition is always true"
                : $"{second} on its own always counts as true, so `{left}` is never compared with it";

            yield return new LogicFinding(id, i + 1,
                $"`{written}` does not compare `{left}` with {second} - {consequence}",
                Replace(id, $"Compare {left} with every value: {replacement}",
                    $"Python reads `{written}` as `({left} {op} {values[0]}) {joins[0]} {second}`, and a non-empty string or a non-zero " +
                    $"number on its own is always true. `{left} {membership} (...)` checks `{left}` against every value in the brackets.",
                    source, i + 1, line[..match.Index] + replacement + line[(match.Index + match.Length)..]));
        }
    }

    [GeneratedRegex(@"^(?<lead>\s*)(?<target>[A-Za-z_][\w.]*)\s*=\s*(?<object>[A-Za-z_][\w.]*)\.(?<method>sort|reverse|append|extend|insert|remove|clear|add|update)\((?<arguments>.*)\)\s*$")]
    private static partial Regex InPlaceAssigned();

    [GeneratedRegex(@"^(?<lead>\s*)(?<target>[A-Za-z_][\w.]*)\s*=\s*random\.shuffle\((?<object>[A-Za-z_][\w.]*)\)\s*$")]
    private static partial Regex ShuffleAssigned();

    private static IEnumerable<LogicFinding> NoneReturnedAssigned(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var ownMethods = masked.SelectMany(l => Regex.Matches(l, @"\bdef\s+(?<name>\w+)")).Select(m => m.Groups["name"].Value).ToHashSet();
        var setsOrDicts = masked.SelectMany(l => Regex.Matches(l, @"^\s*(?<name>[A-Za-z_]\w*)\s*=\s*(?:set\(|dict\(|\{)")).Select(m => m.Groups["name"].Value).ToHashSet();

        for (var i = 0; i < masked.Count; i++)
        {
            var line = source.Lines[i];
            string lead, target, obj, method, arguments;

            if (InPlaceAssigned().Match(masked[i]) is { Success: true } call)
            {
                (lead, target, obj, method) = (call.Groups["lead"].Value, call.Groups["target"].Value, call.Groups["object"].Value, call.Groups["method"].Value);
                arguments = Original(source, i, call.Groups["arguments"]);

                if (ownMethods.Contains(method)) continue;
                if (method is "add" or "update" && !setsOrDicts.Contains(obj)) continue;
            }
            else if (ShuffleAssigned().Match(masked[i]) is { Success: true } shuffle)
            {
                (lead, target, obj, method, arguments) = (shuffle.Groups["lead"].Value, shuffle.Groups["target"].Value, shuffle.Groups["object"].Value, "shuffle", "");
            }
            else
            {
                continue;
            }

            var callText = method == "shuffle" ? $"random.shuffle({obj})" : $"{obj}.{method}({arguments})";

            IReadOnlyList<string> corrected = (method, target == obj) switch
            {
                (_, true) => [$"{lead}{callText}"],
                ("sort", false) => [$"{lead}{target} = sorted({obj}{(arguments.Length > 0 ? ", " + arguments : "")})"],
                ("reverse", false) => [$"{lead}{target} = list(reversed({obj}))"],
                _ => [$"{lead}{callText}", $"{lead}{target} = {obj}"],
            };

            yield return new LogicFinding(id, i + 1,
                $"`{callText}` changes `{obj}` where it is and gives back None, so `{target}` is set to None",
                new LocalFix
                {
                    RuleId = id,
                    Title = target == obj ? $"Call {method} on its own line, without assigning the result" : $"Keep the change and set {target} to the list itself",
                    Explanation =
                        $"Methods that change a list, set or dictionary in place - sort, append, remove and the rest - return None rather than the " +
                        $"changed collection. Assigning that result throws away the only name for it and leaves `{target}` holding None, so the " +
                        $"next line that uses `{target}` fails or prints None.",
                    File = source.Path, StartLine = i + 1, RemoveCount = 1, NewLines = corrected,
                })
            {
                // A class with an append of its own may give back something else.
                NamedOnNoOtherLine = method == "shuffle" ? [] : ["def " + method],
            };
        }
    }

    [GeneratedRegex(@"\{(?<name>[A-Za-z_]\w*)(?:\.\w+|\[[^\]{}'""\s]+\]|\(\))*(?:![rsa])?(?::[^{}'""\s]*)?\}")]
    private static partial Regex Placeholder();

    private static IEnumerable<LogicFinding> MissingFPrefix(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var formatted = masked.SelectMany(l => Regex.Matches(l, @"(?<!\w)(?<name>[A-Za-z_]\w*)\.format(?:_map)?\b")).Select(m => m.Groups["name"].Value).ToHashSet();
        var open = OpenBrackets(masked);
        HashSet<string>? outside = null;

        for (var i = 0; i < masked.Count; i++)
        {
            if (!source.Lines[i].Contains('{')) continue;
            var line = source.Lines[i];
            var code = masked[i];

            for (var at = 0; at < code.Length; at++)
            {
                if (code[at] is not ('"' or '\'')) continue;

                var quote = code[at];
                var close = code.IndexOf(quote, at + 1);
                if (close < 0) break;

                var start = at;
                at = close;

                var prefixStart = start;
                while (prefixStart > 0 && char.IsLetter(code[prefixStart - 1])) prefixStart--;
                var prefix = code[prefixStart..start];

                if (prefix.Contains('f', StringComparison.OrdinalIgnoreCase) || prefix.Contains('b', StringComparison.OrdinalIgnoreCase) || prefix.Length > 2) continue;
                if (prefixStart > 0 && CodeText.IsWordChar(code[prefixStart - 1])) continue;

                var text = line[(start + 1)..close];
                var names = Placeholder().Matches(text).Select(m => m.Groups["name"].Value).ToList();
                if (names.Count == 0) continue;

                // Named in the braces is what this line can read: a name only another function has is a place kept for a value.
                outside ??= PythonScopes.GivenOutsideFunctions(masked);
                var readHere = PythonScopes.NamesWithin(masked, i, outside);
                if (!names.All(readHere.Contains)) continue;

                // Filled in by the statement it is in - .format() or % after it, or a line of it further on - or handed to a
                // function, which may fill it in: only what prints, writes or raises shows it as it is written.
                var statement = string.Join('\n', Enumerable.Range(i, PythonScopes.EndOfStatement(masked, open, i) - i + 1).Select(inside => masked[inside]))[(start + 1)..];
                if (Regex.IsMatch(statement, @"\.[\s\\]*format(?:_map)?\s*\(") || code[(close + 1)..].TrimStart().StartsWith('%')) continue;
                if (PythonScopes.CallAround(masked, open, i, prefixStart) is { } handedTo && !ShowsWhatItIsHanded().IsMatch(handedTo)) continue;

                var keptAs = Regex.Match(code, @"^\s*(?<name>[A-Za-z_]\w*)\s*=") is { Success: true } assigned ? assigned.Groups["name"].Value : null;
                if (keptAs is not null && formatted.Contains(keptAs)) continue;

                yield return new LogicFinding(id, i + 1,
                    $"the string {quote}{Shorten(text)}{quote} has `{{{names[0]}}}` in it but no `f` in front, so it prints the braces and the name instead of the value",
                    Replace(id, "Make it an f-string: put f before the quote",
                        $"Only an f-string fills in `{{...}}` with the value of what is inside. Without the `f`, `{{{names[0]}}}` is just text and is " +
                        "printed exactly as it is written.",
                        source, i + 1, line[..prefixStart] + "f" + line[prefixStart..]))
                {
                    NamedOnNoOtherLine = keptAs is null || IsTheFunctionsOwn(masked, i, keptAs) ? [] : [keptAs],
                };

                break;
            }
        }
    }

    /// <summary>What shows, writes or keeps a text as it is handed it: print, input, file.write, lines.append, ValueError.</summary>
    [GeneratedRegex(@"^(?:print|input|exit|sys\.exit|[\w.]*\.(?:write|append)|\w*(?:Error|Exception))$")]
    private static partial Regex ShowsWhatItIsHanded();

    private static string Shorten(string text) => text.Length <= 40 ? text : text[..37] + "...";

    [GeneratedRegex(@"(?<![\w.])(?<object>(?!(?:str|bytes|dict|list|set|self)\b(?!\())[A-Za-z_]\w*(?:\[[^\]]*\]|\([^()]*\))?)\.(?<method>upper|lower|strip|lstrip|rstrip|title|capitalize|swapcase|split|isdigit|isalpha|isalnum|isupper|islower|isspace|isnumeric|isdecimal|istitle)\b(?!\s*\()")]
    private static partial Regex UncalledMethod();

    /// <summary>The methods of text whose names objects give their own fields too: a book's title, a range's upper and lower.</summary>
    [GeneratedRegex(@"^(?:title|upper|lower|split|strip)$")]
    private static partial Regex MayBeAFieldsName();

    /// <summary>
    /// Whether the code shows that a name holds text where a line reads it: it is given text, input() or str(), said to be a
    /// str, taken from a split, or has a method only text has called on it.
    /// </summary>
    private static bool IsShownToBeText(IReadOnlyList<string> masked, int line, string written)
    {
        if (Regex.IsMatch(written, @"^(?:input|str)\s*\(")) return true;
        var name = Regex.Match(written, @"^\w+").Value;
        var n = Regex.Escape(name);
        var showsText = new Regex($@"^\s*{n}\s*=\s*(?:[rRfFuU]{{0,2}}[""']|input\s*\(|str\s*\(|.*\.(?:strip|lower|upper|title|read|readline|replace|join|format|capitalize)\s*\([^()]*\)\s*$)|" +
                                  $@"(?<![\w.]){n}(?:\[[^\]]*\])?\.(?:strip|lower|upper|split|startswith|endswith|isdigit|isalpha|isalnum|isspace|splitlines|capitalize)\s*\(|" +
                                  $@"(?<![\w.]){n}\s*:\s*str\b|\bfor\s+{n}\s+in\s+(?:input\s*\(|.*\.split(?:lines)?\s*\()");
        var (first, end) = PythonScopes.FunctionAround(masked, line) is { } function ? (function.Header, function.End) : (0, masked.Count);
        return Enumerable.Range(first, end - first).Any(inside => showsText.IsMatch(masked[inside]));
    }

    private static IEnumerable<LogicFinding> MethodNotCalled(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            foreach (Match call in UncalledMethod().Matches(masked[i]))
            {
                var before = masked[i][..call.Index];
                if (Regex.IsMatch(before, @"(?:key\s*=|map\(|filter\(|sorted\([^)]*,)\s*$")) continue;

                // An object may have a title, or an upper bound, of its own: those are text's methods only where the code shows it is text.
                var isText = IsShownToBeText(masked, i, call.Groups["object"].Value);
                if (!isText && MayBeAFieldsName().IsMatch(call.Groups["method"].Value)) continue;

                var line = source.Lines[i];
                var end = call.Index + call.Length;
                var name = $"{call.Groups["object"].Value}.{call.Groups["method"].Value}";
                var inCondition = Regex.IsMatch(masked[i], @"^\s*(?:if|elif|while)\b");

                yield return new LogicFinding(id, i + 1,
                    inCondition
                        ? $"`{name}` without brackets is the method itself, not its answer, and a method always counts as true - so this condition is always true"
                        : $"`{name}` without brackets is the method itself, not the result of calling it",
                    Replace(id, $"Call it: {name}()",
                        $"A method only runs when it is called with brackets. `{name}` names the method; `{name}()` runs it and gives its result.",
                        source, i + 1, line[..end] + "()" + line[end..]))
                {
                    Confidence = inCondition && isText ? Confidence.Certain : Confidence.Likely,
                };

                break;
            }
        }
    }

    [GeneratedRegex(@"^(?<lead>\s*)for\s+(?<variables>[\w\s,()]+?)\s+in\s+(?<collection>[A-Za-z_][\w.]*)\s*:\s*$")]
    private static partial Regex ForOverName();

    private static IEnumerable<LogicFinding> ModifiedWhileLooping(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;

        for (var header = 0; header < masked.Count; header++)
        {
            if (ForOverName().Match(masked[header]) is not { Success: true } loop) continue;

            var collection = loop.Groups["collection"].Value;
            var c = Regex.Escape(collection);
            var (first, end) = Body(masked, header);
            var statements = Statements(masked, first, end).ToList();

            var changing = statements.FirstOrDefault(s => Regex.IsMatch(masked[s], $@"(?<![\w.]){c}\s*\.\s*(?:remove|pop|append|insert|extend|clear|popitem)\s*\(|^\s*del\s+{c}\s*\["), -1);
            if (changing < 0) continue;

            // self.clear(...) is the class's own method, and a name given another list first is no longer what the loop goes over.
            if (collection == "self" || statements.TakeWhile(s => s < changing).Any(s => Regex.IsMatch(masked[s], $@"^\s*{c}\s*=(?!=)"))) continue;

            var nextStatement = statements.SkipWhile(s => s <= changing).FirstOrDefault(-1);
            if (nextStatement >= 0 && Indent(lines[nextStatement]).Length >= Indent(lines[changing]).Length &&
                Regex.IsMatch(masked[nextStatement], @"^\s*(?:break|return)\b")) continue;

            var growing = Regex.IsMatch(masked[changing], @"\.\s*(?:append|insert|extend)\s*\(");
            var line = lines[header];
            var at = loop.Groups["collection"].Index;

            yield return new LogicFinding(id, changing + 1,
                // Only the name is known here, not whether it is a list, a dictionary or a set - and they go wrong differently.
                growing
                    ? $"the loop adds to `{collection}` while it is looping over it - a list keeps giving the loop new items, so it may never finish, and a dictionary or set stops it with RuntimeError"
                    : $"the loop removes from `{collection}` while it is looping over it - a list then skips the item after each one removed, and a dictionary or set stops the loop with RuntimeError",
                Replace(id, $"Loop over a copy: for ... in list({collection}):",
                    $"A for loop walks through `{collection}` by position. Removing an item moves every later item back one place, so the loop " +
                    $"steps over the one that moved into the gap; adding items gives it more to walk through. Looping over `list({collection})`, " +
                    $"a copy made before the loop starts, lets the loop change `{collection}` itself safely.",
                    source, header + 1, line[..at] + $"list({collection})" + line[(at + collection.Length)..]));
        }
    }

    [GeneratedRegex(@"^(?<lead>\s*)(?<name>[A-Za-z_]\w*)\s*=\s*(?<call>input\s*\((?<prompt>.*)\))\s*$")]
    private static partial Regex InputAssignment();

    private static IEnumerable<LogicFinding> InputUsedAsNumber(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            if (InputAssignment().Match(masked[i]) is not { Success: true } input) continue;

            var name = input.Groups["name"].Value;
            var n = Regex.Escape(name);
            var number = @"-?\d+(?:\.\d+)?";
            var numeric = new Regex(
                $@"(?<![\w.""']){n}\s*(?:[-*/%]|\*\*|//|[<>]=?)\s*(?:{number}|[A-Za-z_]\w*\b(?!\s*\())|(?<![\w.]){number}\s*(?:[-+*/%]|\*\*|//|[<>]=?)\s*{n}(?![\w.])|" +
                $@"\brange\(\s*(?:[^,()]*,\s*)?{n}\s*[,)]|(?<![\w.]){n}\s*\+\s*{number}(?![\w.])|(?<![\w.]){n}\s*==\s*{number}(?![\w.])");

            int? use = null;

            for (var k = i + 1; k < masked.Count; k++)
            {
                if (Regex.IsMatch(masked[k], $@"^\s*{n}\s*=(?!=)")) break;
                if (Regex.IsMatch(masked[k], $@"\b(?:int|float)\s*\(\s*{n}\s*\)")) break;

                if (numeric.IsMatch(masked[k]))
                {
                    use = k;
                    break;
                }
            }

            if (use is not { } at) continue;

            var real = Regex.IsMatch(masked[at], $@"\d+\.\d+") || Regex.IsMatch(masked[at], $@"(?<![\w.]){n}\s*/(?!/)|/(?!/)\s*{n}(?![\w.])");
            var type = real ? "float" : "int";
            var line = source.Lines[i];
            var call = input.Groups["call"];

            yield return new LogicFinding(id, i + 1,
                $"`input()` always gives back text, and line {at + 1} uses `{name}` as a number - so it either crashes or, for `*`, repeats the text",
                Replace(id, $"Turn the answer into a number: {type}(input(...))",
                    $"Whatever is typed, `input()` returns it as a string: typing 5 gives \"5\", not 5. Comparing \"5\" with a number or adding a " +
                    $"number to it raises a TypeError, and `\"5\" * 2` is \"55\". Wrapping the call in `{type}()` turns the text into a number " +
                    "as soon as it is read.",
                    source, i + 1, line[..call.Index] + $"{type}({line.Substring(call.Index, call.Length)})" + line[(call.Index + call.Length)..]));
        }
    }

    [GeneratedRegex(@"^(?<lead>\s*)def\s+(?<name>[A-Za-z_]\w*)\s*\(")]
    private static partial Regex FunctionHeader();

    /// <summary>
    /// Whether a call by a function's name, or by self and a method's, runs the one written at a line: the method is its class's
    /// own and the class has no other of its name, or the function is all its name stands for where the call is written.
    /// </summary>
    private static bool RunsTheFunctionAt(IReadOnlyList<string> masked, int header, bool ofAClass, int call, string name)
    {
        if (!ofAClass) return PythonScopes.WhereGiven(masked, call, name) is { HandedIn: false, Lines: [var only] } && only == header;

        var itsClass = PythonScopes.ClassOf(masked, header);
        return PythonScopes.HeadersAround(masked, call).FirstOrDefault(around => masked[around].TrimStart().StartsWith("class", StringComparison.Ordinal), -1) == itsClass &&
               LocalFixes.WordLines.Holding(masked, name).Count(line => Regex.IsMatch(masked[line], $@"^\s*(?:async\s+)?def\s+{Regex.Escape(name)}\s*\(") &&
                                                                        PythonScopes.ClassOf(masked, line) == itsClass) == 1;
    }

    private static IEnumerable<LogicFinding> PrintInsteadOfReturn(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;

        for (var header = 0; header < masked.Count; header++)
        {
            if (FunctionHeader().Match(masked[header]) is not { Success: true } def) continue;

            var name = def.Groups["name"].Value;
            if (name.StartsWith("__", StringComparison.Ordinal)) continue;

            var (first, end) = Body(masked, header);
            var body = Statements(masked, first, end).ToList();

            if (body.Any(s => Regex.IsMatch(masked[s], @"^\s*(?:return\s+\S|yield\b)|\bawait\b"))) continue;

            var prints = body.Where(s => Regex.IsMatch(masked[s], @"^\s*print\s*\(")).ToList();
            if (prints.Count == 0) continue;

            // A method is called through its object - self.total() - and total() alone is something else, Python's own list() among them.
            var ofAClass = PythonScopes.IsInAClassItself(masked, header);
            var f = (ofAClass ? @"self\." : "") + Regex.Escape(name);
            var usedAsValue = LocalFixes.WordLines.Holding(masked, name)
                .FirstOrDefault(use => use != header &&
                                       Regex.IsMatch(masked[use], $@"(?:[=+\-*/%<>,(\[]|\breturn|\bif|\bwhile|\band|\bor|\bnot|\bin)\s*(?<![\w.]){f}\s*\(") &&
                                       !Regex.IsMatch(masked[use], @"^\s*def\s") && RunsTheFunctionAt(masked, header, ofAClass, use, name), -1);

            if (usedAsValue < 0) continue;

            LocalFix? fix = null;

            if (prints.Count == 1 && prints[0] == body[^1] && Regex.Match(lines[prints[0]], @"^(?<lead>\s*)print\((?<value>[^,]*)\)\s*$") is { Success: true } single &&
                !Regex.IsMatch(masked[prints[0]], @"\bsep\s*=|\bend\s*="))
            {
                fix = Replace(id, $"Return the value instead of printing it: return {single.Groups["value"].Value.Trim()}",
                    $"`{name}` prints its answer and then returns nothing, which in Python means it returns None. The code that calls it and " +
                    $"uses the result gets None. Returning the value hands it back to the caller, which can print it or use it.",
                    source, prints[0] + 1, $"{single.Groups["lead"].Value}return {single.Groups["value"].Value.Trim()}");
            }

            yield return new LogicFinding(id, header + 1,
                $"`{name}` prints its answer but never returns it, and line {usedAsValue + 1} uses what it returns - which is None",
                fix);
        }
    }

    private static IEnumerable<LogicFinding> ReturnsNothingSometimes(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;

        // A line inside brackets left open above it - the ) closing a return written over several lines - goes on that
        // statement; it is not a statement of its own, so it is never taken for the last one.
        var open = OpenBrackets(masked);

        for (var header = 0; header < masked.Count; header++)
        {
            if (FunctionHeader().Match(masked[header]) is not { Success: true } def) continue;

            var (first, end) = Body(masked, header);
            var body = Statements(masked, first, end).Where(k => open[k] == 0).ToList();
            if (body.Count == 0) continue;

            if (body.Any(k => Regex.IsMatch(masked[k], @"^\s*(?:async\s+)?def\s|\byield\b"))) continue;
            if (!body.Any(k => Regex.IsMatch(masked[k], @"^\s*return\s+(?!None\s*$)\S"))) continue;
            if (PythonScopes.AlwaysLeaves(masked, open, first, end)) continue;

            var indent = Indent(lines[body[0]]).Length;
            var top = body.Where(k => Indent(lines[k]).Length == indent).ToList();
            var last = top[^1];
            var text = masked[last];

            if (Regex.IsMatch(text, @"^\s*(?:return|raise)\b|^\s*(?:sys\.)?exit\s*\(|^\s*while\s+(?:True|1)\s*:")) continue;
            if (Regex.IsMatch(text, @"^\s*(?:try|except|finally|with|match|case)\b")) continue;

            string when;

            if (Regex.IsMatch(text, @"^\s*(?:if|elif|else)\b"))
            {
                // The if the last branch belongs to: the else of a try, or of a loop, is not one of an if's branches.
                var start = top.FindLastIndex(k => !Regex.IsMatch(masked[k], @"^\s*(?:elif|else)\b"));
                if (start < 0 || !Regex.IsMatch(masked[top[start]], @"^\s*if\b")) continue;

                var branches = top.Skip(start).ToList();
                var hasElse = Regex.IsMatch(masked[branches[^1]], @"^\s*else\s*:");
                var allReturn = branches.All(b => PythonScopes.AlwaysLeaves(masked, open, Body(masked, b).First, Body(masked, b).End));

                if (hasElse && allReturn) continue;
                when = hasElse ? "one of its branches finishes without a return" : "none of the `if` branches matches";
            }
            else if (Regex.IsMatch(text, @"^\s*(?:for|while)\b"))
            {
                when = "the loop finishes without returning";
            }
            else
            {
                when = "it reaches its last line";
            }

            yield return new LogicFinding(id, header + 1,
                $"`{def.Groups["name"].Value}` returns a value on some paths, but when {when} it gives back None",
                null)
            {
                Confidence = when.StartsWith("the loop", StringComparison.Ordinal) ? Confidence.Possible : Confidence.Likely,
            };
        }
    }

    private static IEnumerable<LogicFinding> FloorDivisionAverage(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        string? function = null;

        for (var i = 0; i < masked.Count; i++)
        {
            if (FunctionHeader().Match(masked[i]) is { Success: true } def) function = def.Groups["name"].Value;
            else if (Indent(masked[i]).Length == 0 && masked[i].Trim().Length > 0) function = null;

            var at = masked[i].IndexOf("//", StringComparison.Ordinal);
            if (at < 0) continue;

            var assigned = Regex.Match(masked[i], @"^\s*(?<target>[A-Za-z_]\w*)\s*=");
            var named = assigned.Success ? assigned.Groups["target"].Value : Regex.IsMatch(masked[i], @"^\s*return\b") ? function ?? "" : "";

            if (!Regex.IsMatch(named, @"average|mean|avg", RegexOptions.IgnoreCase)) continue;

            var line = source.Lines[i];

            yield return new LogicFinding(id, i + 1,
                "`//` divides and rounds down to a whole number, so the average loses its fraction - 7 // 2 is 3, not 3.5",
                Replace(id, "Divide with / to keep the fraction",
                    "In Python 3 `/` always gives the exact answer, fraction and all, and `//` rounds it down. An average usually needs the fraction.",
                    source, i + 1, line[..at] + "/" + line[(at + 2)..]));
        }
    }

    private static IEnumerable<LogicFinding> AttributeNotSet(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;
        var attributes = masked.SelectMany(l => Regex.Matches(l, @"\bself\.(?<name>[A-Za-z_]\w*)\s*(?:[-+*/]|//)?=(?!=)")).Select(m => m.Groups["name"].Value).ToHashSet();
        var open = OpenBrackets(masked);

        for (var header = 0; header < masked.Count; header++)
        {
            if (!Regex.IsMatch(masked[header], @"^\s*def\s+\w+\s*\(\s*self\b")) continue;

            var (first, end) = Body(masked, header);

            for (var k = first; k < end; k++)
            {
                var assignment = Regex.Match(masked[k], @"^(?<lead>\s*)(?<name>[A-Za-z_]\w*)\s*=(?!=)\s*(?<value>.*\bself\.\k<name>\b.*)$");
                if (!assignment.Success) continue;

                // Inside a call's brackets, title=self.title, hands the call a title: it makes no variable.
                var name = assignment.Groups["name"].Value;
                if (open[k] != 0 || !attributes.Contains(name)) continue;

                // memo = self.memo only gives it a shorter name, and memo = self.memo = {} does set the object's own.
                if (Regex.IsMatch(assignment.Groups["value"].Value, $@"^self\.{name}\s*(?:=(?!=).*)?$")) continue;

                var n = Regex.Escape(name);
                if (Enumerable.Range(k + 1, end - k - 1).Any(later => Regex.IsMatch(masked[later], $@"(?<![\w.]){n}(?!\w)"))) continue;

                var line = lines[k];
                var at = assignment.Groups["name"].Index;

                yield return new LogicFinding(id, k + 1,
                    $"`{name} = ...` makes a new local variable that is thrown away when the method returns, so `self.{name}` is never changed",
                    Replace(id, $"Store it on the object: self.{name} = ...",
                        $"Inside a method, a bare name is a local variable. `self.{name}` is the object's own value, and only assigning to `self.{name}` " +
                        "changes it.",
                        source, k + 1, line[..at] + "self." + line[at..]));
            }
        }
    }

    private static IEnumerable<LogicFinding> ReturnPrint(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            if (Regex.Match(source.Lines[i], @"^(?<lead>\s*)return\s+print\((?<value>[^,]+)\)\s*$") is not { Success: true } match) continue;
            if (!Regex.IsMatch(masked[i], @"^\s*return\s+print\(")) continue;

            var lead = match.Groups["lead"].Value;
            var value = match.Groups["value"].Value.Trim();

            yield return new LogicFinding(id, i + 1,
                "`return print(...)` returns what print gives back, which is always None - not the value printed",
                new LocalFix
                {
                    RuleId = id,
                    Title = $"Print the value, then return it: return {value}",
                    Explanation = "print shows a value and returns None. Returning its result hands None to the caller. Printing and returning as two " +
                                  "statements does both.",
                    File = source.Path, StartLine = i + 1, RemoveCount = 1,
                    NewLines = [$"{lead}print({value})", $"{lead}return {value}"],
                });
        }
    }

    private static IEnumerable<LogicFinding> StatementHasNoEffect(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var open = OpenBrackets(masked);

        for (var i = 0; i < masked.Count; i++)
        {
            if (open[i] != 0 || (i > 0 && source.Lines[i - 1].TrimEnd().EndsWith('\\'))) continue;
            if (Regex.Match(masked[i], @"^(?<lead>\s*)(?!(?:return|yield|await|raise|del|assert|not|lambda|print|else|elif|if|while|for|in|is|and|or)\b)(?<target>[A-Za-z_][\w.]*(?:\[[^\]]*\])?)\s*(?<op>[-+*/]|//)\s*(?<value>[\w.]+)\s*$") is not { Success: true } statement) continue;

            var line = source.Lines[i];
            var target = statement.Groups["target"].Value;
            var op = statement.Groups["op"].Value;
            var value = Original(source, i, statement.Groups["value"]);

            yield return new LogicFinding(id, i + 1,
                $"`{target} {op} {value}` works out a new value and throws it away, so `{target}` does not change",
                Replace(id, $"Store the result: {target} {op}= {value}",
                    $"On a line of its own `{target} {op} {value}` calculates an answer that nothing keeps. `{target} {op}= {value}` changes " +
                    $"`{target}` itself.",
                    source, i + 1, $"{statement.Groups["lead"].Value}{target} {op}= {value}{CodeText.SplitComment(line, Syntax.Python).Tail}"));
        }
    }

    private static readonly string[] Builtins =
    [
        "list", "dict", "str", "int", "float", "sum", "max", "min", "len", "input", "print", "set", "tuple", "type", "range",
        "sorted", "open", "id", "map", "filter", "zip", "any", "all", "abs", "round", "next", "iter", "format", "bool", "chr", "ord",
    ];

    /// <summary>A value that is not a function: a number, text, a list, a dictionary, what a built-in works out, or arithmetic.</summary>
    [GeneratedRegex(@"^(?![^""']*\blambda\b)(?:[-+]?\d|[rRbBfFuU]{0,2}[""']|(?:True|False|None)\b|(?:\[|\{|\()(?!.*[\]})]\s*[\[.(])|(?:input|int|float|str|len|sum|list|dict|set|tuple|sorted|range|open|round|abs|bool|ord|chr)\s*\(.*\)\s*$|.*[\w\])]\s*(?:[-+*/%]|//)\s*[\w(""'])")]
    private static partial Regex HoldsNoFunction();

    /// <summary>Whether the lines use a name as a value, not a function: read an item or a part of it, work with it, or go through it.</summary>
    private static bool IsUsedAsAValue(IReadOnlyList<string> masked, int from, int to, string name)
    {
        var n = Regex.Escape(name);
        var used = new Regex($@"(?<![\w.]){n}\s*(?:\[|\.[a-z]|[-+*/%<>]|==|!=)|(?:[-+*/%<>]|==|!=|\bin)\s*{n}(?!\w|\s*\()|\blen\s*\(\s*{n}\s*\)");
        return Enumerable.Range(from, Math.Max(0, to - from)).Any(line => used.IsMatch(masked[line]));
    }

    private static IEnumerable<LogicFinding> ShadowedBuiltin(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var builtins = Builtins.ToHashSet(StringComparer.Ordinal);
        var reported = new HashSet<(string Name, bool Fails)>();
        var open = OpenBrackets(masked);

        for (var i = 0; i < masked.Count; i++)
        {
            var given = Regex.Match(masked[i], @"^\s*(?<name>[A-Za-z_]\w*)\s*(?:(?<adds>[-+*/]|//)?=(?!=)\s*(?<value>.*)$)|^\s*for\s+(?<name>[A-Za-z_]\w*)\s+in\b");

            // type="text" inside a call's brackets is what the call is handed, and a name in a class is the class's own field.
            if (given.Success && builtins.Contains(given.Groups["name"].Value) && open[i] == 0 && !PythonScopes.IsInAClassItself(masked, i))
            {
                var name = given.Groups["name"].Value;
                var function = IsTheFunctionsOwn(masked, i, name) ? PythonScopes.FunctionAround(masked, i) : null;
                var to = function?.End ?? masked.Count;
                var called = CallOf(name, i + 1, to);

                // Whether calling it fails is known only where what it holds is: every value it is given up to the call.
                var fails = called >= 0 && Enumerable.Range(i, called - i)
                    .Select(line => Regex.Match(masked[line], $@"^\s*(?:{name}\s*(?<adds>[-+*/]|//)?=(?!=)\s*(?<value>.*)$|for\s+{name}\s+in\b)"))
                    .Where(each => each.Success)
                    .All(each => each.Groups["adds"].Success || (each.Groups["value"].Success ? HoldsNoFunction().IsMatch(each.Groups["value"].Value) : IsUsedAsAValue(masked, i + 1, to, name)));
                if (!reported.Add((name, fails))) continue;

                yield return Hides(name, i, called, fails, function is null ? "program" : "function", Rename(id, source, masked, name, i, to));
            }

            if (Regex.Match(masked[i], @"^\s*(?:async\s+)?def\s+\w+\s*\((?<parameters>[^)]*)\)") is not { Success: true } def) continue;
            foreach (var parameter in def.Groups["parameters"].Value.Split(','))
            {
                var name = parameter.Split('=', ':')[0].Trim().TrimStart('*');
                if (!builtins.Contains(name)) continue;

                // A function can be handed another to call - def keep(filter, items) - so what is called is taken for a value only
                // where the function uses it as one, or its header says it is.
                var (from, to) = Body(masked, i);
                var called = CallOf(name, from, to);
                var isAValue = IsUsedAsAValue(masked, from, to, name) || Regex.IsMatch(parameter, @"[:=]\s*(?:(?:int|str|float|bool|list|dict|set|tuple)\b|[\d""'\[{])");
                if (called < 0 || !isAValue || !reported.Add((name, true))) continue;

                yield return Hides(name, i, called, true, "function", null);
            }
        }

        int CallOf(string name, int from, int to) => Enumerable.Range(from, Math.Max(0, to - from))
            .FirstOrDefault(k => Regex.IsMatch(masked[k], $@"(?<![\w.]){name}\s*\(") && !Regex.IsMatch(masked[k], @"^\s*(?:async\s+)?def\s"), -1);

        LogicFinding Hides(string name, int line, int called, bool fails, string where, LocalFix? fix) =>
            new(id, line + 1,
                fails
                    ? $"`{name}` is also the name of Python's own `{name}()`, and this line replaces it - so calling `{name}(...)` on line {called + 1} fails"
                    : $"`{name}` is also the name of Python's own `{name}()`, and this line hides it for the rest of the {where}",
                fix)
            {
                Severity = fails ? Severity.Error : Severity.Suggestion,
                Confidence = fails ? Confidence.Certain : Confidence.Likely,
                Kind = fails ? FindingKind.Logic : FindingKind.Style,
            };
    }

    private static readonly Dictionary<string, string> NewNames = new()
    {
        ["list"] = "items", ["dict"] = "table", ["str"] = "text", ["sum"] = "total", ["max"] = "largest", ["min"] = "smallest",
        ["input"] = "answer", ["len"] = "length", ["type"] = "kind", ["id"] = "identifier", ["set"] = "values", ["tuple"] = "pair",
        ["map"] = "mapping", ["filter"] = "chosen", ["open"] = "opened", ["format"] = "layout", ["next"] = "following",
        ["iter"] = "iterator", ["round"] = "rounded", ["abs"] = "size", ["all"] = "everything", ["any"] = "something", ["zip"] = "pairs",
        ["chr"] = "character", ["ord"] = "code", ["bool"] = "flag", ["int"] = "number", ["float"] = "real", ["print"] = "printer",
        ["range"] = "span", ["sorted"] = "ordered",
    };

    private static LocalFix? Rename(string id, SourceFile source, IReadOnlyList<string> masked, string name, int from, int to)
    {
        if (!NewNames.TryGetValue(name, out var replacement) || DefinedNames(masked).Contains(replacement)) return null;

        var use = new Regex($@"(?<![\w.]){Regex.Escape(name)}(?![\w(])(?!\s*\()");
        var last = Enumerable.Range(from, to - from).LastOrDefault(k => use.IsMatch(masked[k]), -1);
        if (last < 0) return null;

        var open = OpenBrackets(masked);
        var renamed = Enumerable.Range(from, last - from + 1).Select(k =>
        {
            var line = source.Lines[k];

            // show(type=type): the name before the = is the call's own, and stays as the call has it.
            foreach (var hit in use.Matches(masked[k]).Reverse().Where(hit =>
                         !Regex.IsMatch(masked[k][(hit.Index + hit.Length)..], @"^\s*=(?!=)") || PythonScopes.CallAround(masked, open, k, hit.Index) is null))
                line = line[..hit.Index] + replacement + line[(hit.Index + hit.Length)..];
            return line;
        }).ToList();

        return new LocalFix
        {
            RuleId = id,
            Title = $"Rename the variable to {replacement}",
            Explanation = $"Giving the variable a name of its own - `{replacement}` - leaves Python's `{name}()` working for the rest of the program. " +
                          $"Every use of the variable is renamed; every call of `{name}(...)` is left as it was.",
            File = source.Path, StartLine = from + 1, RemoveCount = last - from + 1, NewLines = renamed,
        };
    }

    private static IEnumerable<LogicFinding> UnreachableCode(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;
        var open = OpenBrackets(masked);

        for (var i = 0; i < masked.Count; i++)
        {
            if (open[i] != 0 || !Regex.IsMatch(masked[i], @"^\s*(?:return\b|break\s*$|continue\s*$|raise\b|sys\.exit\s*\(|exit\s*\(|quit\s*\()")) continue;
            if (Indent(lines[i]).Length == 0 && Regex.IsMatch(masked[i], @"^(?:return|break|continue)\b")) continue;
            if (PythonScopes.EndOfStatement(masked, open, i) != i) continue;

            var next = i + 1;
            while (next < masked.Count && masked[next].Trim().Length == 0) next++;
            // What follows a text of many lines goes on with the statement: return """...""" % (title,).
            if (next >= masked.Count || CodeText.GoesOnWithAStatement(masked[next].AsSpan().TrimStart())) continue;

            if (Indent(lines[next]).Length != Indent(lines[i]).Length) continue;
            if (Regex.IsMatch(masked[next], @"^\s*(?:else|elif|except|finally|case)\b|^\s*(?:def|class|@)")) continue;

            yield return new LogicFinding(id, next + 1,
                $"this line comes straight after `{lines[i].Trim()}` in the same block, so it can never run",
                null);
        }
    }

    private static IEnumerable<LogicFinding> DuplicateCondition(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;

        for (var i = 0; i < masked.Count; i++)
        {
            if (Regex.Match(masked[i], @"^(?<lead>\s*)if\s+(?<condition>.+):\s*$") is not { Success: true } first) continue;

            var indent = first.Groups["lead"].Value.Length;
            var seen = new Dictionary<string, int> { [Normalise(lines[i], first.Groups["condition"])] = i };

            for (var k = Body(masked, i).End; k < masked.Count; k = Body(masked, k).End)
            {
                while (k < masked.Count && masked[k].Trim().Length == 0) k++;
                if (k >= masked.Count || Indent(lines[k]).Length != indent) break;

                if (Regex.Match(masked[k], @"^\s*elif\s+(?<condition>.+):\s*$") is not { Success: true } elif) break;

                var condition = Normalise(lines[k], elif.Groups["condition"]);

                if (seen.TryGetValue(condition, out var earlier))
                {
                    yield return new LogicFinding(id, k + 1,
                        $"this `elif` checks the same thing as line {earlier + 1}, so whenever it is true the earlier branch has already run and this one never does",
                        null);
                }
                else
                {
                    seen[condition] = k;
                }
            }
        }
    }

    private static string Normalise(string line, Group condition) =>
        Regex.Replace(line.Substring(condition.Index, condition.Length), @"\s+", "");

    private static IEnumerable<LogicFinding> EndlessWhileTrue(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var header = 0; header < masked.Count; header++)
        {
            if (!Regex.IsMatch(masked[header], @"^\s*while\s+(?:True|1)\s*:\s*$")) continue;

            var (first, end) = Body(masked, header);
            var body = Enumerable.Range(first, Math.Max(0, end - first)).Select(k => masked[k]);

            // A generator gives each value as it is asked for, and stops when nothing asks; a loop in a try ends when a line of it fails.
            if (body.Any(l => Regex.IsMatch(l, @"\b(?:break|return|raise|exit|quit|os\._exit|yield)\b"))) continue;
            if (PythonScopes.HeadersAround(masked, header).TakeWhile(around => !Regex.IsMatch(masked[around], @"^\s*(?:async\s+)?def\b"))
                .Any(around => Regex.IsMatch(masked[around], @"^\s*try\b"))) continue;

            yield return new LogicFinding(id, header + 1,
                "nothing inside this `while True` loop can end it - there is no break, return, raise or exit - so the program never gets past it",
                null);
        }
    }

    private static IEnumerable<LogicFinding> RangeSkipsLast(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var header = 0; header < masked.Count; header++)
        {
            var loop = Regex.Match(masked[header], @"^\s*for\s+(?<index>[A-Za-z_]\w*)\s+in\s+range\(\s*len\(\s*(?<collection>[A-Za-z_][\w.]*)\s*\)\s*(?<minus>-\s*1)\s*\)\s*:\s*$");
            if (!loop.Success) continue;

            var index = Regex.Escape(loop.Groups["index"].Value);
            var collection = Regex.Escape(loop.Groups["collection"].Value);
            var (first, end) = Body(masked, header);
            var body = string.Join("\n", Enumerable.Range(first, Math.Max(0, end - first)).Select(k => masked[k]));

            if (!Regex.IsMatch(body, $@"{collection}\s*\[\s*{index}\s*\]")) continue;
            if (Regex.IsMatch(body, $@"\[\s*{index}\s*[-+]\s*1\s*\]|\[\s*1\s*\+\s*{index}\s*\]")) continue;

            var line = source.Lines[header];
            var minus = loop.Groups["minus"];

            yield return new LogicFinding(id, header + 1,
                $"`range(len({loop.Groups["collection"].Value}) - 1)` stops one short, so the last item is never looked at",
                Replace(id, "Loop over every index: remove the - 1",
                    "`range(n)` already stops before n, so `range(len(items))` gives every index from the first to the last. Taking one more " +
                    "away skips the last item - only needed when the loop also reads the item after the current one.",
                    source, header + 1, (line[..minus.Index].TrimEnd() + line[(minus.Index + minus.Length)..])));
        }
    }

    private static IEnumerable<LogicFinding> BareExcept(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            if (Regex.Match(masked[i], @"^(?<lead>\s*)except\s*:") is not { Success: true } match) continue;

            var line = source.Lines[i];
            var colon = line.IndexOf(':', match.Groups["lead"].Length);

            yield return new LogicFinding(id, i + 1,
                "a bare `except:` catches every error - a misspelt name, a wrong type, even Ctrl+C - so real mistakes are hidden behind whatever the handler does",
                Replace(id, "Catch only real errors: except Exception:",
                    "`except:` with nothing after it also catches KeyboardInterrupt and SystemExit, and every programming mistake in the try " +
                    "block. `except Exception:` still catches errors but lets the program be stopped; naming the error you expect, such as " +
                    "`except ValueError:`, is better still.",
                    source, i + 1, line[..colon].TrimEnd() + " Exception" + line[colon..]));
        }
    }

    private static IEnumerable<LogicFinding> SilentExcept(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;

        for (var i = 0; i < masked.Count; i++)
        {
            if (Regex.Match(masked[i], @"^(?<lead>\s*)except\b(?<what>[^:]*):\s*$") is not { Success: true } handler) continue;

            var (first, end) = Body(masked, i);
            var body = Statements(masked, first, end).ToList();
            if (body is not [var only] || masked[only].Trim() != "pass") continue;

            var what = handler.Groups["what"].Value.Trim();
            var variable = Regex.Match(what, @"\bas\s+(?<name>\w+)$") is { Success: true } named ? named.Groups["name"].Value : "error";
            var header = Regex.IsMatch(what, @"\bas\s+\w+$") ? lines[i] : $"{handler.Groups["lead"].Value}except {(what.Length > 0 ? what : "Exception")} as {variable}:";

            yield return new LogicFinding(id, i + 1,
                "this handler catches an error and does nothing with it, so when something goes wrong the program carries on as if it had not",
                new LocalFix
                {
                    RuleId = id,
                    Title = "Say what went wrong instead of passing",
                    Explanation = "An `except` block that only says `pass` hides the error completely - the program goes on with whatever values it " +
                                  "had, and nothing tells you why the result is wrong. Printing the error at least shows that it happened and what it was.",
                    File = source.Path, StartLine = i + 1, RemoveCount = only - i + 1,
                    NewLines = [header, .. lines.Skip(i + 1).Take(only - i - 1), $"{Indent(lines[only])}print(\"Something went wrong:\", {variable})"],
                });
        }
    }

    private static IEnumerable<LogicFinding> SharedClassList(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;

        for (var header = 0; header < masked.Count; header++)
        {
            if (!Regex.IsMatch(masked[header], @"^\s*class\s+\w+")) continue;

            var (first, end) = Body(masked, header);
            var memberIndent = first < end ? Indent(lines[Statements(masked, first, end).FirstOrDefault(first)]).Length : -1;
            var body = string.Join("\n", Enumerable.Range(first, Math.Max(0, end - first)).Select(k => masked[k]));

            foreach (var k in Statements(masked, first, end))
            {
                if (Indent(lines[k]).Length != memberIndent) continue;
                if (Regex.Match(masked[k], @"^\s*(?<name>[A-Za-z_]\w*)\s*=\s*(?:\[\s*\]|\{\s*\}|list\(\s*\)|dict\(\s*\)|set\(\s*\))\s*$") is not { Success: true } shared) continue;

                var name = Regex.Escape(shared.Groups["name"].Value);
                if (!Regex.IsMatch(body, $@"self\.{name}\s*(?:\.\s*(?:append|extend|insert|add|update|pop|remove|clear|setdefault)\s*\(|\[[^\]]*\]\s*=(?!=))")) continue;
                if (Regex.IsMatch(body, $@"self\.{name}\s*=(?!=)")) continue;

                var hasInit = Regex.IsMatch(body, @"\bdef\s+__init__\s*\(");
                var lead = Indent(lines[k]);
                var step = PythonCode.IndentUnit(lines);

                yield return new LogicFinding(id, k + 1,
                    $"`{shared.Groups["name"].Value}` belongs to the class, not to each object, so every object adds to the same one",
                    hasInit
                        ? null
                        : new LocalFix
                        {
                            RuleId = id,
                            Title = $"Give each object its own: self.{shared.Groups["name"].Value} in __init__",
                            Explanation = "A value written in the class body is made once and shared by every object of the class. Made in " +
                                          "`__init__`, which runs once for each new object, every object gets a list of its own.",
                            File = source.Path, StartLine = k + 1, RemoveCount = 1,
                            NewLines = [$"{lead}def __init__(self):", $"{lead}{step}self.{lines[k].Trim()}"],
                        });
            }
        }
    }

    private static IEnumerable<LogicFinding> NoneComparison(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            var matches = Regex.Matches(masked[i], @"\s*(?<op>==|!=)\s*(?=None\b)").ToList();
            if (matches.Count == 0) continue;

            var line = source.Lines[i];
            var corrected = matches.OrderByDescending(m => m.Index)
                .Aggregate(line, (text, m) => text[..m.Index] + (m.Groups["op"].Value == "==" ? " is " : " is not ") + text[(m.Index + m.Length)..]);

            yield return new LogicFinding(id, i + 1,
                "`None` is compared with `==`, which a class can change the meaning of; `is None` checks for None itself",
                Replace(id, "Compare with None using is", "There is only one None, so `is None` asks exactly the right question and cannot be fooled by a class's own `==`.",
                    source, i + 1, corrected));
        }
    }

    private static IEnumerable<LogicFinding> BoolComparison(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            var match = Regex.Match(masked[i], @"^(?<lead>\s*(?:if|elif|while)\s+)(?<value>[^=!:]+?)\s*(?<op>==|!=)\s*(?<bool>True|False)\s*:");
            if (!match.Success) continue;

            var line = source.Lines[i];
            var value = Original(source, i, match.Groups["value"]).Trim();
            var positive = (match.Groups["op"].Value == "==") == (match.Groups["bool"].Value == "True");
            var condition = positive ? value : $"not {value}";
            var colon = line.IndexOf(':', match.Groups["bool"].Index);

            yield return new LogicFinding(id, i + 1,
                $"comparing with `{match.Groups["bool"].Value}` is not needed - `{value}` is already true or false",
                Replace(id, $"Use the value itself: {match.Groups["lead"].Value.Trim()} {condition}:",
                    $"`if {value}:` already asks whether `{value}` is true. Adding `== True` repeats the question, and fails for values that " +
                    "count as true without being exactly True, such as a non-empty list.",
                    source, i + 1, match.Groups["lead"].Value + condition + line[colon..]));
        }
    }

    private static IEnumerable<LogicFinding> TypeComparison(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            var match = Regex.Match(masked[i], @"\btype\((?<value>[^()]+)\)\s*(?<op>==|!=|is not|is)\s*(?<type>int|str|float|list|dict|tuple|set|bool)\b");
            if (!match.Success) continue;

            var line = source.Lines[i];
            var value = Original(source, i, match.Groups["value"]).Trim();
            var type = match.Groups["type"].Value;
            var negated = match.Groups["op"].Value is "!=" or "is not";
            var check = $"{(negated ? "not " : "")}isinstance({value}, {type})";

            yield return new LogicFinding(id, i + 1,
                $"`type({value}) {match.Groups["op"].Value} {type}` is false for anything built on {type}; `isinstance` is the usual check",
                Replace(id, $"Check the type with isinstance: {check}",
                    $"`isinstance({value}, {type})` is true for a {type} and for anything that is a kind of {type} - True is an int, for example " +
                    "- and reads more plainly.",
                    source, i + 1, line[..match.Index] + check + line[(match.Index + match.Length)..]));
        }
    }

    /// <summary>Whether a loop's variable is read outside the loop, where it is the same variable - other loops over the name, and lines that only give it a value, aside.</summary>
    private static bool IsReadOutside(IReadOnlyList<string> masked, int header, int end, string name)
    {
        var n = Regex.Escape(name);
        var loopsOverIt = new Regex($@"\bfor\s+(?:[^:]*(?<!\w))?{n}(?!\w)[^:]*?\bin\b");
        var onlyGivesIt = new Regex($@"^\s*{n}\s*=(?!=)(?!.*(?<![\w.]){n}(?!\w))");
        var reads = new Regex($@"(?<![\w.]){n}(?!\w)");
        var function = PythonScopes.FunctionAround(masked, header);
        var (first, last) = function is { } own ? (own.First, own.End) : (0, masked.Count);

        for (var line = first; line < last; line++)
        {
            if (line == header) line = end;
            if (line >= last) break;
            if (!reads.IsMatch(masked[line]) || onlyGivesIt.IsMatch(masked[line])) continue;
            if (function is null && IsTheFunctionsOwn(masked, line, name)) continue;
            if (!loopsOverIt.IsMatch(masked[line])) return true;
            if (Regex.IsMatch(masked[line], @"^\s*for\b")) line = Body(masked, line).End - 1;
        }

        return false;
    }

    private static IEnumerable<LogicFinding> RangeLenLoop(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var lines = source.Lines;
        var defined = DefinedNames(masked);

        for (var header = 0; header < masked.Count; header++)
        {
            var loop = Regex.Match(masked[header], @"^(?<lead>\s*)for\s+(?<index>[A-Za-z_]\w*)\s+in\s+range\(\s*len\(\s*(?<collection>[A-Za-z_]\w*)\s*\)\s*\)\s*:\s*$");
            if (!loop.Success) continue;

            var index = loop.Groups["index"].Value;
            var collection = loop.Groups["collection"].Value;
            var (first, end) = Body(masked, header);
            if (end <= first) continue;

            var bodyText = string.Join("\n", Enumerable.Range(first, end - first).Select(k => masked[k]));
            var i = Regex.Escape(index);
            var c = Regex.Escape(collection);

            var uses = Regex.Matches(bodyText, $@"(?<![\w.]){i}(?!\w)").Count;
            var itemUses = Regex.Matches(bodyText, $@"(?<![\w.]){c}\s*\[\s*{i}\s*\]").Count;

            if (uses == 0 || uses != itemUses || Regex.IsMatch(bodyText, $@"{c}\s*\[\s*{i}\s*\]\s*(?:[-+*/]|//)?=(?!=)")) continue;

            // The position the loop stopped at, read outside it, is what looping over the items would not have.
            if (IsReadOutside(masked, header, end, index)) continue;

            // In a function, a name none of its lines has is free, whatever the rest of the file calls by it.
            var function = PythonScopes.FunctionAround(masked, header);
            bool IsTaken(string name) => function is not { } own ? defined.Contains(name)
                : Enumerable.Range(own.Header, own.End - own.Header).Any(line => Regex.IsMatch(masked[line], $@"(?<![\w.]){name}(?!\w)"));

            var item = Singular(collection);
            if (item == collection || IsTaken(item)) item = "item";
            if (IsTaken(item)) continue;

            var rewritten = Enumerable.Range(first, end - first)
                .Select(k => Regex.Replace(lines[k], $@"(?<![\w.]){c}\s*\[\s*{i}\s*\]", item))
                .ToList();

            yield return new LogicFinding(id, header + 1,
                $"the loop counts through the positions of `{collection}` only to read `{collection}[{index}]` - it can loop over the items themselves",
                new LocalFix
                {
                    RuleId = id,
                    Title = $"Loop over the items: for {item} in {collection}:",
                    Explanation = $"`for {item} in {collection}:` gives each item in turn, so there is no index to get wrong and no `{collection}[{index}]` to " +
                                  "read. It is the usual way to loop in Python.",
                    File = source.Path, StartLine = header + 1, RemoveCount = end - header,
                    NewLines = [$"{loop.Groups["lead"].Value}for {item} in {collection}:", .. rewritten],
                })
            {
                NamedOnNoOtherLine = IsTheFunctionsOwn(masked, header, index) ? [] : [index, item],
            };
        }
    }

    private static string Singular(string name) =>
        name.EndsWith("ies", StringComparison.Ordinal) && name.Length > 4 ? name[..^3] + "y"
        : name.EndsWith('s') && !name.EndsWith("ss", StringComparison.Ordinal) && name.Length > 3 ? name[..^1]
        : name;

    private static IEnumerable<LogicFinding> FileNotClosed(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var i = 0; i < masked.Count; i++)
        {
            if (Regex.Match(masked[i], @"^\s*(?<name>[A-Za-z_]\w*)\s*=\s*open\(") is not { Success: true } opened) continue;

            var open = masked[i].IndexOf("open(", StringComparison.Ordinal) + 4;
            if (LocalFixes.Rules.Brackets.ClosingParenthesis(masked[i], open) is not { } close || masked[i][(close + 1)..].Trim().Length > 0) continue;

            var name = Regex.Escape(opened.Groups["name"].Value);

            // A function's own variable is closed or handed on in that function, whatever another does with one of the same name.
            var isTheFunctionsOwn = IsTheFunctionsOwn(masked, i, opened.Groups["name"].Value);
            var seenBy = isTheFunctionsOwn && PythonScopes.FunctionAround(masked, i) is { } own ? (own.First, own.End) : (First: 0, End: masked.Count);
            if (Enumerable.Range(seenBy.First, seenBy.End - seenBy.First).Any(line => Regex.IsMatch(masked[line], $@"(?<![\w.]){name}\s*\.\s*close\s*\(|\bwith\s+{name}\b"))) continue;
            if (FileHandedOn(masked, seenBy, i, name)) continue;

            yield return new LogicFinding(id, i + 1,
                $"`{opened.Groups["name"].Value}` is opened and never closed, so what was written may not be saved and the file stays locked",
                null)
            {
                NamedOnNoOtherLine = isTheFunctionsOwn ? [] : [opened.Groups["name"].Value],
            };
        }
    }

    /// <summary>
    /// Whether a file opened into a variable is handed to other code, which owns it from then on: returned or yielded -
    /// alone, in a tuple, list or dictionary, or inside a call to a class, which PEP 8 names in CapWords, as the standard
    /// library's mailbox returns _ProxyFile(f) - given whole to another name, an attribute or an item, as self.file = f,
    /// or added to a collection. Passed to a function that only uses it, as json.dump(data, f), it is still the code's
    /// own to close.
    /// </summary>
    /// <param name="escapedName">The variable's name, escaped for a regular expression.</param>
    private static bool FileHandedOn(IReadOnlyList<string> masked, (int First, int End) seenBy, int openedOn, string escapedName)
    {
        for (var lineIndex = seenBy.First; lineIndex < seenBy.End; lineIndex++)
        {
            if (lineIndex == openedOn) continue;
            var line = masked[lineIndex];

            // Handed to a function named for closing it: _sync_close(f).
            if (Regex.IsMatch(line, $@"(?i:close)\w*\s*\(\s*{escapedName}\s*[,)]")) return true;

            if (Regex.IsMatch(line, $@"(?<![=!<>])=\s*{escapedName}\s*$")) return true;
            if (Regex.IsMatch(line, $@"\.(?:append|appendleft|add|insert|extend|put|push|set\w*)\((?:[^()]*,)?\s*{escapedName}\s*\)")) return true;

            if (Regex.Match(line, @"^\s*(?:return|yield)\b(?<returned>.*)$") is not { Success: true } statement) continue;
            var returned = statement.Groups["returned"].Value;
            foreach (Match use in Regex.Matches(returned, $@"(?<![\w.]){escapedName}\b(?!\s*[.\[(])"))
                if (ReturnedWhole(masked, returned, use.Index)) return true;
        }

        return false;
    }

    /// <summary>The words that can stand before a bracket in a Python expression without calling anything.</summary>
    private static readonly IReadOnlySet<string> WordsBeforeAGroup = new HashSet<string>(StringComparer.Ordinal) { "and", "or", "not", "in", "is", "if", "else", "lambda", "await" };

    /// <summary>
    /// Whether the name at a place in what a return gives back is given back itself - alone, or in a tuple, list,
    /// dictionary or object of a class around it - rather than passed to a function or used as an index.
    /// </summary>
    /// <summary>A function that reads a file it is handed and leaves it open: json.load, csv.reader, list, len, sum.</summary>
    [GeneratedRegex(@"^(?:\w*load|reader|len|list|tuple|set|dict|sum|max|min|any|all|sorted|str|enumerate|map|filter|zip|next|iter)$")]
    private static partial Regex OnlyReadsAFile();

    private static bool ReturnedWhole(IReadOnlyList<string> masked, string returned, int nameAt)
    {
        var bracketsSkipped = 0;
        for (var position = nameAt - 1; position >= 0; position--)
        {
            var character = returned[position];
            if (character is ')' or ']' or '}') { bracketsSkipped++; continue; }
            if (character is not ('(' or '[' or '{')) continue;
            if (bracketsSkipped > 0) { bracketsSkipped--; continue; }

            var before = returned[..position];
            if (character == '[' && Regex.IsMatch(before, @"[\w)\]]\s*$")) return false;
            if (character != '(' || Regex.Match(before, @"(?<callee>[A-Za-z_][\w.]*)\s*$") is not { Success: true } called) continue;

            var calleeName = called.Groups["callee"].Value.Split('.')[^1];
            if (WordsBeforeAGroup.Contains(calleeName)) continue;

            // An object made from it keeps it, and a function this file does not show may; one that reads it does not.
            if (OnlyReadsAFile().IsMatch(calleeName) || masked.Any(line => Regex.IsMatch(line, $@"^\s*(?:async\s+)?def\s+{Regex.Escape(calleeName)}\s*\("))) return false;
        }

        return true;
    }
}
