using System.Text.RegularExpressions;
using static FixFinder.Core.LocalFixes.Rules.KotlinCode;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>The changes Kotlin's own messages point to: names, null, values given once, types, calls and classes.</summary>
internal static class KotlinRules
{
    private static KotlinRule Rule(string id, string said, Func<Match, Place, KotlinRule.Change?> change) => new(id, new Regex(said, RegexOptions.Compiled), change);

    /// <summary>What the types a beginner meets have, for a name asked of one of them.</summary>
    private static readonly Dictionary<string, string[]> Parts = new(StringComparer.Ordinal)
    {
        ["String"] =
        [
            "length", "uppercase", "lowercase", "trim", "split", "replace", "contains", "startsWith", "endsWith", "substring", "indexOf", "lastIndexOf", "isEmpty", "isNotEmpty", "isBlank",
            "isNotBlank", "first", "last", "reversed", "take", "drop", "toInt", "toDouble", "toLong", "toIntOrNull", "toDoubleOrNull", "filter", "map", "count", "repeat", "lines", "padStart",
            "padEnd", "removePrefix", "removeSuffix", "indices", "equals", "compareTo", "forEach", "any", "all", "none",
        ],
        ["List"] =
        [
            "size", "first", "last", "firstOrNull", "lastOrNull", "contains", "indexOf", "isEmpty", "isNotEmpty", "sorted", "sortedBy", "sortedDescending", "reversed", "filter", "map", "sum",
            "sumOf", "average", "max", "min", "maxOrNull", "minOrNull", "count", "forEach", "forEachIndexed", "joinToString", "indices", "lastIndex", "take", "drop", "distinct", "groupBy", "any",
            "all", "none", "find", "fold", "reduce", "toMutableList", "toList", "toSet", "getOrNull", "withIndex", "zip", "shuffled", "random", "subList", "containsAll",
        ],
        ["MutableList"] = ["add", "addAll", "remove", "removeAt", "removeAll", "removeFirst", "removeLast", "clear", "sort", "sortBy", "sortDescending", "reverse", "shuffle", "set"],
        ["Map"] =
        [
            "size", "keys", "values", "entries", "containsKey", "containsValue", "getOrDefault", "getValue", "isEmpty", "isNotEmpty", "forEach", "map", "filter", "toMutableMap", "toList", "count",
            "any", "all",
        ],
        ["MutableMap"] = ["put", "putAll", "remove", "clear", "getOrPut"],
    };

    /// <summary>Names of Kotlin's own that a program uses by themselves.</summary>
    private static readonly string[] OfKotlin =
    [
        "println", "print", "readln", "readlnOrNull", "listOf", "mutableListOf", "mapOf", "mutableMapOf", "setOf", "mutableSetOf", "arrayOf", "intArrayOf", "emptyList", "emptyMap", "maxOf", "minOf",
        "require", "check", "error", "repeat", "String", "Int", "Double", "Boolean", "Long", "Char", "List", "MutableList", "Map", "MutableMap", "Set", "MutableSet", "Array", "ArrayList", "HashMap",
        "true", "false", "null", "Pair", "Triple", "StringBuilder", "buildString",
    ];

    private static readonly Regex Defined = new(@"\b(?:val|var|class|interface|object|for\s*\()\s*(?<name>[A-Za-z_]\w*)|\bfun\s+(?:<[^>]*>\s*)?(?:\w+\.)?(?<name>[A-Za-z_]\w*)|(?<name>[A-Za-z_]\w*)\s*:\s*[A-Z]", RegexOptions.Compiled);

    private static IEnumerable<string> OfTheProgram(Place at) =>
        CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin).SelectMany(line => Defined.Matches(line)).Select(match => match.Groups["name"].Value);

    private static readonly Dictionary<string, string> WordsOfOtherLanguages = new(StringComparer.Ordinal)
    {
        ["elif"] = "else if", ["elsif"] = "else if", ["elseif"] = "else if", ["None"] = "null", ["nil"] = "null", ["NULL"] = "null", ["undefined"] = "null", ["True"] = "true", ["False"] = "false",
        ["TRUE"] = "true", ["FALSE"] = "false",
    };

    private static readonly Dictionary<string, string> TypesOfJava = new(StringComparer.Ordinal)
    {
        ["int"] = "Int", ["long"] = "Long", ["double"] = "Double", ["float"] = "Float", ["boolean"] = "Boolean", ["bool"] = "Boolean", ["char"] = "Char", ["String"] = "String", ["string"] = "String",
    };

    /// <summary>Where the names a beginner meets that Kotlin does not bring in by itself come from.</summary>
    private static readonly Dictionary<string, string> BroughtInFrom = new(StringComparer.Ordinal)
    {
        ["Scanner"] = "java.util", ["PriorityQueue"] = "java.util", ["Stack"] = "java.util", ["LinkedList"] = "java.util", ["TreeMap"] = "java.util", ["UUID"] = "java.util",
        ["File"] = "java.io", ["BigDecimal"] = "java.math", ["BigInteger"] = "java.math", ["LocalDate"] = "java.time", ["LocalTime"] = "java.time", ["LocalDateTime"] = "java.time",
        ["Duration"] = "java.time", ["DateTimeFormatter"] = "java.time.format", ["Random"] = "kotlin.random", ["exitProcess"] = "kotlin.system", ["measureTimeMillis"] = "kotlin.system",
        ["thread"] = "kotlin.concurrent", ["PI"] = "kotlin.math", ["abs"] = "kotlin.math", ["ceil"] = "kotlin.math", ["floor"] = "kotlin.math", ["max"] = "kotlin.math", ["min"] = "kotlin.math",
        ["pow"] = "kotlin.math", ["round"] = "kotlin.math", ["roundToInt"] = "kotlin.math", ["sqrt"] = "kotlin.math", ["cos"] = "kotlin.math", ["sin"] = "kotlin.math", ["hypot"] = "kotlin.math",
    };

    /// <summary>Calls that are given what to do with each item, in braces.</summary>
    private static readonly Regex GivenWhatToDo = new(@"\.(?:map|filter|filterNot|forEach|any|all|none|count|sumOf|sortedBy|sortedByDescending|sortBy|sortByDescending|maxByOrNull|minByOrNull|maxBy|minBy|maxOf|minOf|find|first|last|firstOrNull|lastOrNull|groupBy|associateWith|associateBy|partition|takeWhile|dropWhile|removeAll|removeIf|flatMap|mapNotNull)\s*\(", RegexOptions.Compiled);

    /// <summary>The line that brings a name in, put after the last import, or after the package, or at the top of the file.</summary>
    private static KotlinRule.Change BroughtIn(Place at, string name, string package)
    {
        var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin).ToList();
        var why = $"`{name}` is in {package}, which Kotlin does not bring in by itself. An import at the top of the file does.";
        var import = $"import {package}.{name}";

        if (masked.FindLastIndex(line => Regex.IsMatch(line, @"^\s*import\s")) is >= 0 and var last) return new($"Import {name}", why, import, last + 2, Insert: true);
        if (masked.FindLastIndex(line => Regex.IsMatch(line, @"^\s*(?:package\s|@file\s*:)")) is >= 0 and var head) return new($"Import {name}", why, "\n" + import, head + 2, Insert: true);
        return new($"Import {name}", why, import + "\n", 1, Insert: true);
    }

    /// <summary>Java's parameters as Kotlin writes them - int[] marks is marks: IntArray - or null when one has a type that is not one of Java's own.</summary>
    private static string? Parameters(string written)
    {
        var parameters = new List<string>();
        foreach (var one in written.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Regex.Match(one, @"^(?:final\s+)?(?<type>\w+)(?<array>\s*\[\s*\])?\s+(?<name>\w+)$") is not { Success: true } parameter || !TypesOfJava.TryGetValue(parameter.Groups["type"].Value, out var type)) return null;

            var whole = !parameter.Groups["array"].Success ? type : type == "String" ? "Array<String>" : type + "Array";
            parameters.Add($"{parameter.Groups["name"].Value}: {whole}");
        }

        return string.Join(", ", parameters);
    }

    /// <summary>
    /// Where the left side of the + here starts: as far back on the line as its sums go, which + adds up before it reaches the text.
    /// </summary>
    private static int StartOfSum(string masked, int plus)
    {
        var depth = 0;
        for (var at = plus - 1; at >= 0; at--)
        {
            if (masked[at] is ')' or ']' or '}') depth++;
            else if (masked[at] is '(' or '[' or '{' && depth-- == 0) return at + 1;
            else if (depth == 0 && masked[at] is ',' or '=' or '<' or '>' or '&' or '|' or ';' or ':') return at + 1;
            else if (depth == 0 && masked[at] == ' ' && Regex.IsMatch(masked[..at], @"\b(?:return|else|in|to)$")) return at + 1;
        }

        return 0;
    }

    private static string A(string type) => type.StartsWith("Int", StringComparison.Ordinal) || type.StartsWith("Any", StringComparison.Ordinal) ? $"an {type}" : $"a {type}";

    /// <summary>The change from val to var where a name is made, for a line that gives it another value.</summary>
    private static KotlinRule.Change? MadeAVar(Place at, string name)
    {
        var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin);
        if (MadeAbove(masked, name, at.Number) is { } made)
        {
            if (made.Keyword.Value != "val") return null;

            var line = at.Source.Lines[made.Number - 1];
            return new($"Make {name} a var", $"`{name}` is made with val on line {made.Number}, and a val keeps the value it is first given - but line {at.Number} gives it another. A value that changes is a var.",
                line[..made.Keyword.Index] + "var" + line[(made.Keyword.Index + 3)..], made.Number);
        }

        // A parameter is a val too, so a var of the function's own takes its place from its first line on.
        for (var index = at.Number - 2; index >= 0; index--)
        {
            if (FunctionHeading().Match(masked[index]) is not { Success: true } heading) continue;
            if (!Regex.IsMatch(heading.Groups["parameters"].Value, $@"[(,]\s*{Regex.Escape(name)}\s*:") || !masked[index].TrimEnd().EndsWith('{')) return null;

            var inside = CodeText.Indentation(at.Source.Lines[index]) + Logic.BraceBlocks.IndentStep(at.Source.Lines);
            return new($"Make a var of {name} at the top of {heading.Groups["name"].Value}",
                $"`{name}` is a parameter, and a function cannot give its parameters new values. A var of the same name, made from it on the first line, can change - the caller's own value stays as it was.",
                $"{inside}var {name} = {name}", index + 2, Insert: true);
        }

        return null;
    }

    /// <summary>The value the marked place starts, turned into the type that is wanted - or null when there is no plain way.</summary>
    private static (string Code, string Said)? Turned(string code, string actual, string expected)
    {
        var isWritten = Regex.IsMatch(code, @"^-?\d+$");
        var simple = Regex.IsMatch(code, @"^[\w.()\[\]""?]+$");
        var whole = simple ? code : $"({code})";
        return (actual, expected) switch
        {
            ("Int" or "Long", "Double") when isWritten => ($"{code}.0", "A Double is written with a point."),
            ("Int" or "Long", "Float") when isWritten => ($"{code}f", "A Float is written with an f after it."),
            ("Double", "Float") when Regex.IsMatch(code, @"^-?\d+\.\d+$") => ($"{code}f", "A Float is written with an f after it: a number with a point and no f is a Double."),
            ("String", "Char") when Regex.IsMatch(code, "^\"[^\"\\\\$]\"$") => ($"'{code[1]}'", "One character goes between single quotes, and text between double ones."),
            ("Char", "String") when Regex.IsMatch(code, "^'[^'\\\\]'$") => ($"\"{code[1]}\"", "Text goes between double quotes, even when it is one letter: single quotes hold one character."),
            ("String", "Int" or "Long" or "Double" or "Float" or "Short" or "Byte") => ($"{whole}.to{expected}()", $"to{expected}() makes a number of text - and stops the program when the text is not one."),
            ("Int" or "Short" or "Byte" or "Long" or "Float", "Double") or ("Int" or "Short" or "Byte", "Long") or ("Int" or "Long", "Float") =>
                ($"{whole}.to{expected}()", $"to{expected}() makes {A(expected)} of it, with nothing lost."),
            ("Int" or "Long" or "Double" or "Float" or "Boolean" or "Char" or "Short" or "Byte", "String") => ($"{whole}.toString()", "toString() makes text of it."),
            _ => null,
        };
    }

    /// <summary>The value of the marked place: what the carets are under - or, where they are under an =, all that comes after it.</summary>
    private static (int Start, int End)? Value(Place at)
    {
        var masked = at.Masked;
        var start = at.Start;
        if (start < masked.Length && masked[start] == '=')
        {
            start++;
            while (start < masked.Length && masked[start] == ' ') start++;
            var end = masked.TrimEnd().Length;
            return end > start ? (start, end) : null;
        }

        // For a call the carets are under its name alone, and its value is that of the whole of it.
        if (at.Length > 0 && start + at.Length < masked.Length && masked[start + at.Length] == '(') return (start, EndOfValue(masked, start));
        return at.Length > 0 ? (start, start + at.Length) : null;
    }

    public static IReadOnlyList<ILocalFixRule> All { get; } =
    [
        // Words and forms of other languages.
        Rule("kotlin-other-languages-word", @"^unresolved reference '(?<word>elif|elsif|elseif|None|nil|NULL|undefined|True|False|TRUE|FALSE)'", (said, at) =>
        {
            var word = said.Groups["word"].Value;
            var right = WordsOfOtherLanguages[word];
            return at.Marked != word ? null : new($"Write {right}", $"`{word}` is another language's word. Kotlin's is `{right}`.", at.With(right));
        }),

        Rule("kotlin-new", @"^unresolved reference 'new'", (_, at) => at.Marked != "new" ? null
            : new("Take new out", "Kotlin has no word new: the class's name, with its values in brackets, makes the object.", at.Before + at.After.TrimStart())),

        Rule("kotlin-java-declaration", @"^unresolved reference|^syntax error: (?:Expecting an element|Unexpected tokens)", (_, at) =>
        {
            if (Regex.Match(at.Line, @"^(?<indent>\s*)(?<type>int|long|double|float|boolean|bool|char|[sS]tring)\s+(?<name>[A-Za-z_]\w*)\s*(?<value>=(?!=).*?);?\s*$") is not { Success: true } made) return null;

            var type = TypesOfJava[made.Groups["type"].Value];
            var name = made.Groups["name"].Value;
            return new($"Write it as var {name}: {type}", 
                "Kotlin starts with val or var and puts the type after the name." + (type == made.Groups["type"].Value ? "" : $" `{type}` is its name for `{made.Groups["type"].Value}`."),
                $"{made.Groups["indent"].Value}var {name}: {type} {made.Groups["value"].Value}");
        }),

        Rule("kotlin-let", @"^unresolved reference '(?:let|const|auto|dim)'|^syntax error: Expecting a top level declaration", (_, at) =>
        {
            if (Regex.Match(at.Line, @"^(?<indent>\s*)(?<word>let|const|auto|dim)\s+(?<rest>(?<name>[A-Za-z_]\w*)\s*(?::\s*[\w<>?]+\s*)?=(?!=).*)$") is not { Success: true } made || at.Start != made.Groups["word"].Index) return null;

            var name = made.Groups["name"].Value;
            var isChanged = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin).Skip(at.Number).Any(line => Regex.IsMatch(line, $@"(?<![\w.]){Regex.Escape(name)}\s*(?:[-+*/%]?=(?!=)|\+\+|--)|(?:\+\+|--)\s*{Regex.Escape(name)}\b"));
            var word = isChanged ? "var" : "val";
            return new($"Write {word} for {made.Groups["word"].Value}", $"Kotlin makes a variable with val, or with var when its value changes later{(isChanged ? $" - and `{name}` is given another below" : "")}. It has no word `{made.Groups["word"].Value}` for it.",
                $"{made.Groups["indent"].Value}{word} {made.Groups["rest"].Value}");
        }),

        Rule("kotlin-const-inside", @"^modifier 'const' is not applicable to 'local variable'", (_, at) => at.Marked != "const" ? null
            : new("Take const out", "const is only for a value outside every function, or in an object. In a function a val already keeps its value.", at.Before + at.After.TrimStart())),

        Rule("kotlin-java-method", @"^syntax error: Expecting a top level declaration", (_, at) =>
        {
            if (Regex.Match(at.Line, @"^(?:(?:public|private)\s+)?(?:static\s+)?(?:final\s+)?(?<type>void|int|long|double|float|boolean|char|String)\s+(?<name>\w+)\s*\((?<parameters>[^()]*)\)\s*(?<body>\{.*)?$") is not { Success: true } made) return null;
            if (Parameters(made.Groups["parameters"].Value) is not { } parameters) return null;

            var gives = made.Groups["type"].Value is "void" ? "" : ": " + TypesOfJava[made.Groups["type"].Value];
            var heading = $"fun {made.Groups["name"].Value}({parameters}){gives}";
            return new($"Write it as {heading}", "A function starts with fun in Kotlin. What it gives back comes last, after a colon, and is left out when it gives nothing back. Outside a class there is no static, as nothing there belongs to an object.",
                (heading + " " + made.Groups["body"].Value).TrimEnd());
        }),

        Rule("kotlin-number-and-text", @"^none of the following candidates is applicable:\s*fun plus\(other: (?:Int|Byte)\)[\s\S]*actual type is 'String'|^unresolved reference 'plus' for operator '\+' on receiver of type 'Boolean'", (_, at) =>
        {
            var masked = at.Masked;
            if (at.Start >= masked.Length || masked[at.Start] != '+') return null;

            var start = StartOfSum(masked, at.Start);
            while (start < at.Start && masked[start] == ' ') start++;
            var left = at.Line[start..at.Start].TrimEnd();
            if (left.Length == 0 || Regex.IsMatch(left, @"^(?:val|var|if|while|when)\b")) return null;

            var isOneValue = StartOfValue(masked, start + left.Length) == start;
            return new("Make text of what comes before the +", "A number can only have a number added to it. Text can have anything added, so what comes first is made text with toString().",
                $"{at.Line[..start]}{(isOneValue ? left : $"({left})")}.toString() {at.Line[at.Start..]}");
        }),

        Rule("kotlin-lambda-braces", @"^unresolved reference 'it'|^syntax error: Expecting '\)'", (_, at) =>
        {
            var masked = at.Masked;
            foreach (var call in GivenWhatToDo.Matches(masked).Reverse())
            {
                var open = call.Index + call.Length - 1;
                var close = Brackets.Closing(masked, open);
                if (close < 0 || at.Start <= open || at.Start >= close) continue;

                var inside = at.Line[(open + 1)..close].Trim();
                var named = Regex.Match(inside, @"^\(?\s*(?<name>[A-Za-z_]\w*)\s*\)?\s*(?:->|=>)\s*(?<work>.+)$");
                if (inside.Contains('{') || !named.Success && !Regex.IsMatch(masked[(open + 1)..close], @"(?<![\w.])it\b")) return null;

                return new("Put what to do with each item in braces", "What a call like this is to do with each item stands in { } in Kotlin, in place of the brackets. The item is called it, or the name before ->.",
                    at.Line[..open].TrimEnd() + " { " + (named.Success ? $"{named.Groups["name"].Value} -> {named.Groups["work"].Value}" : inside) + " }" + at.Line[(close + 1)..]);
            }

            return null;
        }),

        Rule("kotlin-java-for", @"^only expressions are allowed here|^syntax error: Expecting (?:'in'|'\)')|^method 'iterator\(\)' is ambiguous", (_, at) =>
        {
            if (Regex.Match(at.Line, @"^(?<before>\s*for\s*\()\s*(?:(?:int|val|var|let)\s+)?(?<name>\w+)\s*=\s*(?<from>[\w.]+)\s*;\s*\k<name>\s*(?<compare><=|<|>=|>)\s*(?<to>[\w.()]+?)\s*;\s*(?:\k<name>\s*(?<step>\+\+|--)|(?<step>\+\+|--)\s*\k<name>|\k<name>\s*(?<step>[+-]=)\s*(?<by>\w+))\s*\)(?<after>.*)$") is not { Success: true } loop)
                return null;

            var (name, from, to, compare, step) = (loop.Groups["name"].Value, loop.Groups["from"].Value, loop.Groups["to"].Value, loop.Groups["compare"].Value, loop.Groups["step"].Value);
            var isUp = step is "++" or "+=";
            if (isUp != compare is "<" or "<=") return null;

            var by = loop.Groups["by"].Success && loop.Groups["by"].Value != "1" ? $" step {loop.Groups["by"].Value}" : "";
            var range = (compare switch { "<" => $"{from} until {to}", "<=" => $"{from}..{to}", ">=" => $"{from} downTo {to}", _ => to == "0" ? $"{from} downTo 1" : $"{from} downTo {to} + 1" }) + by;
            return new($"Write it as for ({name} in {range})", "Kotlin's for goes through a range or a collection. `until` stops before the number after it, `..` includes it, and `downTo` counts down.",
                $"{loop.Groups["before"].Value}{name} in {range}){loop.Groups["after"].Value}");
        }),

        Rule("kotlin-for-in", @"^syntax error: Expecting 'in'", (_, at) => Regex.Match(at.Line, @"^(?<before>\s*for\s*\(\s*(?:val\s+|var\s+)?\w+)\s*(?::|=|of\b)\s*(?<rest>[^;]+)$") is { Success: true } loop
            ? new("Write in between the name and what to go through", "A Kotlin for loop is written with the word in: for (mark in marks).", $"{loop.Groups["before"].Value} in {loop.Groups["rest"].Value}") : null),

        Rule("kotlin-brackets-round-test", @"^syntax error: Expecting (?:a condition in parentheses|'\(' to open a loop range)", (_, at) =>
            Regex.Match(at.Line, @"^(?<before>.*?\b(?<word>if|while|for))\s+(?<test>[^{]+?)\s*(?<rest>\{.*)$") is { Success: true } header
                ? new($"Put the {(header.Groups["word"].Value == "for" ? "loop's range" : "test")} in brackets", $"What comes after `{header.Groups["word"].Value}` always stands in ( ) in Kotlin.",
                    $"{header.Groups["before"].Value} ({header.Groups["test"].Value}) {header.Groups["rest"].Value}") : null),

        Rule("kotlin-main-brackets", @"^syntax error: Expecting '\('", (_, at) => Regex.IsMatch(at.Before, @"\bfun\s+\w+\s*$")
            ? new("Add ( ) after the function's name", "A function has brackets after its name even when it takes nothing.", at.Before.TrimEnd() + "() " + at.Line[at.Start..].TrimStart()) : null),

        Rule("kotlin-ternary", @"^syntax error: Unexpected tokens", (_, at) =>
        {
            var masked = at.Masked;
            if (Regex.Match(masked, @"^(?<before>\s*(?:(?:(?:val|var)\s+)?[\w.]+(?:\s*:\s*[\w<>?]+)?\s*=(?!=)|return\b)\s*)(?<test>[^?:]+?)\s*\?\s*(?<yes>[^?:]+?)\s*:\s*(?<no>[^?:]+?)\s*;?\s*$") is not { Success: true } form) return null;

            string Of(string group) => at.Line.Substring(form.Groups[group].Index, form.Groups[group].Length);
            var test = Of("test");
            if (test.StartsWith('(') && Brackets.Closing(masked, form.Groups["test"].Index) == form.Groups["test"].Index + test.Length - 1) test = test[1..^1];
            return new("Write it with if and else", "Kotlin has no test ? a : b. Its if gives a value, so it does the same work.", $"{Of("before")}if ({test}) {Of("yes")} else {Of("no")}");
        }),

        Rule("kotlin-fun-word", @"^syntax error: Expecting a top level declaration", (_, at) => Regex.Match(at.Line, @"^\s*(?<word>function|def|func|fn|void|sub)\b") is { Success: true } start && at.Start == start.Groups["word"].Index
            ? new("Write fun", $"A function starts with the word fun in Kotlin, and not `{start.Groups["word"].Value}`.", at.Line[..start.Groups["word"].Index] + "fun" + at.Line[(start.Groups["word"].Index + start.Groups["word"].Length)..]) : null),

        Rule("kotlin-result-colon", @"^syntax error: Expecting a top level declaration|^function '\w+' must have a body", (_, at) => Regex.Match(at.Masked, @"^\s*(?:\w+\s+)*fun\b.*\)(?<arrow>\s*->\s*)\w") is { Success: true } heading
            ? new("Write : before the type it gives back", "What a function gives back stands after a colon in Kotlin: fun twice(n: Int): Int.",
                at.Line[..heading.Groups["arrow"].Index] + ": " + at.Line[(heading.Groups["arrow"].Index + heading.Groups["arrow"].Length)..]) : null),

        Rule("kotlin-java-parameter", @"^an explicit type is required on a value parameter", (_, at) =>
        {
            var changed = Regex.Replace(at.Line, @"(?<=[(,]\s*)(?<type>int|long|double|float|boolean|bool|char|String|string)\s+(?<name>[A-Za-z_]\w*)(?=\s*[,)])", each => $"{each.Groups["name"].Value}: {TypesOfJava[each.Groups["type"].Value]}");
            return changed == at.Line ? null : new("Write each parameter's type after its name", "Kotlin puts a parameter's name first, then a colon, then its type.", changed);
        }),

        Rule("kotlin-when-arrow", @"^syntax error: Expecting '->'", (_, at) => Regex.Match(at.Masked, @"^\s*(?:case\s+)?(?<value>[^:=]+?)\s*(?<sign>:|=(?!=)|=>)") is { Success: true } branch
            ? new("Write -> after the value", "Each branch of a when is a value, an arrow and what to do for it.",
                at.Line[..branch.Groups["value"].Index] + branch.Groups["value"].Value + " ->" + at.Line[(branch.Groups["sign"].Index + branch.Groups["sign"].Length)..]) : null),

        Rule("kotlin-not", @"^unresolved reference 'not'", (_, at) => at.Marked != "not" ? null
            : new("Write ! for not", "Kotlin turns a test round with !, straight before it.", at.Before + "!" + at.After.TrimStart())),

        Rule("kotlin-and-or", @"^argument type mismatch: actual type is '\w+', but 'Boolean' was expected|^operator call is prohibited", (_, at) =>
        {
            var changed = Regex.Replace(at.Masked, @"\b(?:and|or)\b", word => word.Value == "and" ? "&&" : "||");
            if (changed == at.Masked) return null;

            var line = new System.Text.StringBuilder(at.Line);
            foreach (var word in Regex.Matches(at.Masked, @"\b(?:and|or)\b").Reverse()) line.Remove(word.Index, word.Length).Insert(word.Index, word.Value == "and" ? "&&" : "||");
            return new("Write && and || between tests", "Kotlin's words and and or work before < and > do, so the number beside them is taken for the test. && and || come last, once both sides are worked out.", line.ToString());
        }),

        Rule("kotlin-list-of", @"^the feature ""collection literals""|^array literals outside of annotations", (_, at) => at.Marked is ['[', .. var held, ']']
            ? new("Write listOf(...)", "Square brackets do not make a list in Kotlin. listOf does, and mutableListOf makes one that can change.", at.With($"listOf({held})")) : null),

        Rule("kotlin-range-dots", @"^none of the following candidates is applicable|^unresolved reference|^syntax error", (_, at) => Regex.Match(at.Masked, @"(?<=\w\s*)\.\.\.(?=\s*[\w(])") is { Success: true } dots
            ? new("Write the range with two dots", "A range has two dots, 1..10, and holds both of its ends.", at.Line[..dots.Index] + ".." + at.Line[(dots.Index + 3)..]) : null),

        // Names.
        Rule("kotlin-import", @"^unresolved reference '(?<name>\w+)'", (said, at) =>
            BroughtInFrom.TryGetValue(said.Groups["name"].Value, out var package) && at.Marked == said.Groups["name"].Value ? BroughtIn(at, at.Marked, package) : null),

        Rule("kotlin-mutable-collection", @"^unresolved reference '(?:add|addAll|remove|removeAt|removeAll|removeFirst|removeLast|clear|put|putAll|sort|sortBy|sortDescending|reverse|shuffle|set)' on receiver of type '(?:List|Map|Set)<|^no 'set' operator method", (_, at) =>
        {
            var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin);
            var end = at.Before.TrimEnd().EndsWith('.') ? at.Before.TrimEnd().Length - 1 : at.Start;
            var start = StartOfValue(masked[at.Number - 1], end);
            var name = start < 0 ? "" : at.Line[start..end];
            if (!Regex.IsMatch(name, @"^\w+$") || MadeAbove(masked, name, at.Number) is not { } made) return null;

            var line = at.Source.Lines[made.Number - 1];
            var changed = Regex.Replace(line, @"(?<=[=\s:(])(?<kind>listOf|mapOf|setOf|emptyList|emptyMap|emptySet)(?=\s*[(<])", kind => "mutable" + char.ToUpperInvariant(kind.Value.Replace("empty", "")[0]) +
                kind.Value.Replace("empty", "")[1..] + (kind.Value.StartsWith("empty", StringComparison.Ordinal) ? "Of" : ""));
            changed = Regex.Replace(changed, $@"(?<=\b{Regex.Escape(name)}\s*:\s*)(?=(?:List|Map|Set)<)", "Mutable");
            return changed == line ? null : new($"Make {name} one that can change", $"listOf, mapOf and setOf make collections that are only for reading. `{name}` is made on line {made.Number}, and line {at.Number} changes it.", changed, made.Number);
        }),

        Rule("kotlin-nearest-part", @"^unresolved reference '(?<name>\w+)' on receiver of type '(?<type>\w+)", (said, at) =>
        {
            var (name, type) = (said.Groups["name"].Value, said.Groups["type"].Value);
            var has = (type switch { "MutableList" or "ArrayList" => [.. Parts["List"], .. Parts["MutableList"]], "MutableMap" or "HashMap" => [.. Parts["Map"], .. Parts["MutableMap"]], "Set" or "MutableSet" or "Array" => Parts["List"],
                _ => Parts.GetValueOrDefault(type) ?? [.. OfTheProgram(at)] }).ToList();
            var right = (type, name) switch { ("String", "size" or "count" or "len") => "length", ("List" or "MutableList" or "Array" or "Set" or "Map" or "MutableMap", "length" or "len") => "size", _ => CodeText.Nearest(name, has) };
            return right is null || at.Marked != name ? null
                : new($"Change {name} to {right}", $"{(char.IsUpper(type[0]) && "AEIOU".Contains(type[0]) ? "An" : "A")} {type} has nothing called `{name}`. It has `{right}`{(CodeText.Distance(name, right) <= 2 ? ", which is within a letter or two of it" : "")}.", at.With(right));
        }),

        Rule("kotlin-nearest-name", @"^unresolved reference '(?<name>\w+)'\.?$", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            if (at.Marked != name || CodeText.Nearest(name, OfTheProgram(at).Where(each => each != name).Concat(OfKotlin), OfKotlin) is not { } right) return null;
            return new($"Change {name} to {right}", $"`{name}` is not a name this line can see, and `{right}` is the only one within a letter or two of it.", at.With(right));
        }),

        Rule("kotlin-nearest-parameter", @"^no parameter with name '(?<name>\w+)' found", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            var parameters = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin).SelectMany(line => Regex.Matches(line, @"[(,]\s*(?:va[lr]\s+)?(?<name>\w+)\s*:")).Select(match => match.Groups["name"].Value);
            return at.Marked == name && CodeText.Nearest(name, parameters) is { } right ? new($"Change {name} to {right}", $"The function has no parameter called `{name}`. Its `{right}` is within a letter or two of it.", at.With(right)) : null;
        }),

        Rule("kotlin-nearest-override", @"^'(?<name>\w+)' overrides nothing", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            var open = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin).SelectMany(line => Regex.Matches(line, @"^\s*(?:(?:open|abstract)\s+)?(?:fun|val|var)\s+(?<name>\w+)")).Select(match => match.Groups["name"].Value);
            return CodeText.Nearest(name, open) is { } right && CodeText.ReplaceWord(at.Line, name, right, Syntax.Kotlin) is { } changed
                ? new($"Change {name} to {right}", $"override takes the place of something in the class above, which has no `{name}`. It has `{right}`.", changed) : null;
        }),

        Rule("kotlin-deprecated-name", @"^'(?:fun|val) (?:[\w<>]+\.)?(?<old>\w+)(?:\(\))?: \w+' is deprecated\. Use (?<new>\w+)(?<brackets>\(\))? instead", (said, at) =>
        {
            var (old, right) = (said.Groups["old"].Value, said.Groups["new"].Value);
            return at.Marked != old ? null : new($"Use {right} in place of {old}", $"Kotlin no longer takes `{old}`, and says `{right}` has taken its place.", at.With(right));
        }),

        // Null.
        Rule("kotlin-nullable-type", @"^null cannot be a value of a non-null type '(?<type>\w+)'", (said, at) =>
        {
            var type = said.Groups["type"].Value;
            if (Regex.Match(at.Line, $@"\b(?:val|var)\s+\w+\s*:\s*{type}(?<end>)\s*=\s*null\b") is { Success: true } made)
                return new($"Make its type {type}?", $"A {type} is always there. The ? after the type says that it can also be null.", at.Line[..made.Groups["end"].Index] + "?" + at.Line[made.Groups["end"].Index..]);

            if (Regex.Match(at.Masked, @"^\s*(?<name>\w+)\s*=\s*null\b") is { Success: true } given && MadeAbove(CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin), given.Groups["name"].Value, at.Number) is { } declared)
            {
                var (name, line) = (given.Groups["name"].Value, at.Source.Lines[declared.Number - 1]);
                if (Regex.Match(line, $@"\bvar\s+{Regex.Escape(name)}(?<end>)(?:\s*:\s*{type}(?<end>))?\s*=") is not { Success: true } first) return null;

                var end = first.Groups["end"].Index;
                return new($"Say that {name} can be null", $"`{name}` is made on line {declared.Number} as {A(type)}, which is always there, and line {at.Number} gives it null. The ? after its type says that it may be.",
                    $"{line[..end]}{(line[..end].EndsWith(name, StringComparison.Ordinal) ? $": {type}" : "")}?{line[end..]}", declared.Number);
            }

            if (!Regex.IsMatch(at.Masked, @"\breturn\s+null\b")) return null;

            for (var index = at.Number - 1; index >= 0; index--)
            {
                var line = at.Source.Lines[index];
                if (Regex.Match(line, $@"^\s*(?:\w+\s+)*fun\b.*\)\s*:\s*{type}(?<end>)\s*\{{\s*$") is { Success: true } heading)
                    return new($"Let it give back {type}?", $"The function says it always gives back {A(type)}, and line {at.Number} gives back null. The ? says that it may.", line[..heading.Groups["end"].Index] + "?" + line[heading.Groups["end"].Index..], index + 1);
            }

            return null;
        }),

        // Given to a name whose type has no ?, an answer that may be null does not fit either.
        Rule("kotlin-safe-call", @"^unsafe call on receiver of nullable type '(?<type>[^']+)'", (said, at) => at.Marked != "." || Regex.IsMatch(at.Masked, @"^\s*va[lr]\s+\w+\s*:\s*[\w<>, ]+=") ? null
            : new("Ask with ?. in place of .", $"This is a {said.Groups["type"].Value}, which can be null. With ?. the answer is null when it is, and the program goes on.", at.With("?."), OnlyStops: true)),

        Rule("kotlin-value-for-null", @"^unsafe operator call on receiver of nullable type '(?<type>Int|Double|Long|String)\?'", (said, at) =>
        {
            var end = at.Before.TrimEnd().Length;
            var start = StartOfValue(at.Masked, end);
            if (start < 0) return null;

            var instead = said.Groups["type"].Value switch { "Double" => "0.0", "Long" => "0L", "String" => "\"\"", _ => "0" };
            return new($"Use {instead} when it is null", $"`{at.Line[start..end]}` can be null, and there is no working with nothing. ?: gives a value for that case - change the {instead} to whatever a missing one should count as.",
                $"{at.Line[..start]}({at.Line[start..end]} ?: {instead}){at.Line[end..]}", OnlyStops: true);
        }),

        Rule("kotlin-argument-for-null", @"^argument type mismatch: actual type is '(?<type>String|Int|Double|Long)\?', but '\k<type>' was expected", (said, at) =>
        {
            var instead = said.Groups["type"].Value switch { "Double" => "0.0", "Long" => "0L", "String" => "\"\"", _ => "0" };
            return at.Length == 0 ? null : new($"Pass {instead} when it is null", $"The function needs a value that is there, and `{at.Marked}` can be null. ?: gives one for that case - change the {instead} to whatever a missing one should be.",
                at.With($"{at.Marked} ?: {instead}"), OnlyStops: true);
        }),

        // A value given once.
        // while ((line = readlnOrNull()) != null) as Java writes it: in Kotlin = is no value, so it is asked inside the loop.
        Rule("kotlin-assign-in-while", @"^only expressions are allowed in this context", (_, at) =>
        {
            if (Regex.Match(at.Masked, @"^(?<indent>\s*)while\s*\(\s*\(\s*(?<name>\w+)\s*=(?!=)(?<read>(?:[^()]|\((?:[^()]|\([^()]*\))*\))+)\)\s*!=\s*null\s*\)\s*(?<work>\{?[^{}]*)$") is not { Success: true } loop) return null;

            string Written(string group) => at.Line.Substring(loop.Groups[group].Index, loop.Groups[group].Length);
            var (indent, name, work) = (Written("indent"), Written("name"), Written("work").Trim());
            if (work.Length == 0 || work.StartsWith('{') && work.Length > 1) return null;

            var reading = $"{indent}while (true) {{\n{indent}    {name} = {Written("read").Trim()} ?: break";
            return new("Read it inside the loop", $"In Kotlin = is no value, so it cannot stand inside a test. ?: break leaves the loop when there is nothing more to read, and {name} is then never null below it.",
                work == "{" ? reading : $"{reading}\n{indent}    {work}\n{indent}}}");
        }),

        Rule("kotlin-double-equals", @"^only expressions are allowed in this context|^'val' cannot be reassigned", (_, at) =>
        {
            if (Regex.Match(at.Masked, @"^\s*(?:\}\s*)?(?:else\s+)?(?:if|while)\s*\((?:[^=()]|\([^()=]*\))*?(?<sign>(?<![=!<>])=(?!=))") is not { Success: true } test) return null;
            var sign = test.Groups["sign"].Index;
            return new("Compare with ==", "A single = gives a variable a value. == asks whether two are the same, which is what this test needs.", at.Line[..sign] + "==" + at.Line[(sign + 1)..]);
        }),

        Rule("kotlin-val-to-var", @"^'val' cannot be reassigned", (_, at) => Regex.IsMatch(at.Marked, @"^\w+$") ? MadeAVar(at, at.Marked) : null),

        // Types.
        Rule("kotlin-braces-after-equals", @"^\w+ type mismatch.*'\([^']*\) -> |^unresolved reference '\w+'(?: for operator '.+')? on receiver of type '\([^']*\) -> ", (_, at) =>
        {
            var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin);
            for (var index = 0; index < masked.Count; index++)
            {
                if (Regex.Match(masked[index], @"^\s*(?:\w+\s+)*fun\s+(?<name>\w+)\s*\([^)]*\)\s*(?::\s*[^={]+)?=\s*(?<braces>\{\s*(?<work>[^{}]*[^{}\s])\s*\})\s*$") is not { Success: true } heading) continue;
                if (index != at.Number - 1 && !Regex.IsMatch(at.Masked, $@"(?<![\w.]){heading.Groups["name"].Value}\s*\(")) continue;

                var (line, work, braces) = (at.Source.Lines[index], heading.Groups["work"], heading.Groups["braces"]);
                return new($"Take the braces off {heading.Groups["name"].Value}", $"After an = the braces make a lambda, so `{heading.Groups["name"].Value}` gives back a function in place of what it works out. Without them it gives back the value.",
                    line[..braces.Index] + line.Substring(work.Index, work.Length) + line[(braces.Index + braces.Length)..], index + 1);
            }

            return null;
        }),

        Rule("kotlin-declared-number-type", @"^initializer type mismatch: expected '(?<expected>\w+)', actual '(?<actual>\w+)'", (said, at) =>
        {
            var (expected, actual) = (said.Groups["expected"].Value, said.Groups["actual"].Value);
            if ((expected, actual) is not (("Int", "Long") or ("Int", "Double") or ("Int", "Float") or ("Long", "Double") or ("Float", "Double"))) return null;
            if (expected == "Float" && Regex.IsMatch(at.Masked, @"=\s*\d+\.\d+\s*$")) return null;
            if (Regex.Match(at.Line, $@"\b(?:val|var)\s+(?<name>\w+)\s*:\s*(?<type>{expected})\b(?=\s*=)") is not { Success: true } made) return null;
            return new($"Make {made.Groups["name"].Value} {A(actual)}", $"The value is {A(actual)}, and as {A(expected)} it would lose part of itself, so Kotlin does not turn one into the other. Made {A(actual)}, it keeps the whole value.",
                at.Line[..made.Groups["type"].Index] + actual + at.Line[(made.Groups["type"].Index + expected.Length)..]);
        }),

        Rule("kotlin-convert", @"^(?:initializer|return) type mismatch: expected '(?<expected>\w+)', actual '(?<actual>\w+)'|^(?:argument|assignment) type mismatch: actual type is '(?<actual>\w+)', but '(?<expected>\w+)' was expected", (said, at) =>
        {
            if (Value(at) is not var (start, end) || Turned(at.Line[start..end], said.Groups["actual"].Value, said.Groups["expected"].Value) is not var (code, why)) return null;
            return new($"Write {code}", $"{Capital(A(said.Groups["expected"].Value))} is needed here, and this is {A(said.Groups["actual"].Value)}. {why}", at.Line[..start] + code + at.Line[end..]);
        }),

        Rule("kotlin-compare-types", @"^operator '(?<sign>[!=]=)' cannot be applied to '(?<left>String|Int|Long|Double)' and '(?<right>String|Int|Long|Double)'|^none of the following candidates is applicable:[\s\S]*?fun compareTo\(other: (?<left>String)\)", (said, at) =>
        {
            var masked = at.Masked;
            var sign = said.Groups["sign"].Success ? masked.IndexOf(said.Groups["sign"].Value, at.Start, StringComparison.Ordinal) : at.Start;
            if (sign < 0) return null;

            var end = masked[..sign].TrimEnd().Length;
            var start = StartOfValue(masked, end);
            var right = sign + Regex.Match(masked[sign..], @"^[<>=!]+\s*").Length;
            var rightEnd = EndOfValue(masked, right);
            if (start < 0 || rightEnd <= right) return null;

            var other = said.Groups["right"].Success ? said.Groups["right"].Value : Regex.IsMatch(at.Line[right..rightEnd], @"^-?\d+$") ? "Int" : Regex.IsMatch(at.Line[right..rightEnd], @"^-?\d+\.\d+$") ? "Double" : null;
            if (said.Groups["left"].Value == "String" && other is not (null or "String"))
                return new($"Turn the text into {A(other)} first", $"`{at.Line[start..end]}` is text, and text is never a number, even when it looks like one. to{other}() makes a number of it - and stops the program when the text is not one.",
                    $"{at.Line[..end]}.to{other}(){at.Line[end..]}");
            return said.Groups["right"].Value == "String" && said.Groups["left"].Value is { } type and not "String"
                ? new($"Turn the text into {A(type)} first", $"`{at.Line[right..rightEnd]}` is text, and text is never a number, even when it looks like one.", $"{at.Line[..rightEnd]}.to{type}(){at.Line[rightEnd..]}") : null;
        }),

        Rule("kotlin-result-type", @"^return type mismatch: expected 'Unit', actual '(?<type>[\w<>, ?]+)'", (said, at) =>
        {
            for (var index = at.Number - 1; index >= 0; index--)
            {
                var masked = CodeText.Mask(at.Source.Lines[index], Syntax.Kotlin);
                if (FunctionHeading().Match(masked) is not { Success: true } heading) continue;
                if (!Regex.IsMatch(heading.Groups["after"].Value, @"^\s*\{")) return null;

                var end = heading.Groups["parameters"].Index + heading.Groups["parameters"].Length;
                var type = said.Groups["type"].Value;
                return new($"Say that {heading.Groups["name"].Value} gives back {A(type)}", $"With no type after its brackets a function gives back nothing. Line {at.Number} gives back {A(type)}, so its heading has to say so.",
                    at.Source.Lines[index][..end] + $": {type}" + at.Source.Lines[index][end..], index + 1);
            }

            return null;
        }),

        Rule("kotlin-condition", @"^condition type mismatch: inferred type is '(?<type>[\w<>, ]+\??)' but 'Boolean' was expected", (said, at) =>
        {
            var type = said.Groups["type"].Value;
            var asked = type.EndsWith('?') ? " != null" : type is "Int" or "Long" or "Short" or "Byte" ? " != 0" : type == "Double" ? " != 0.0" : type == "String" ? ".isNotEmpty()" : Regex.IsMatch(type, "^(?:Mutable)?(?:List|Map|Set)<") ? ".isNotEmpty()" : null;
            return asked is null || at.Length == 0 || !Regex.IsMatch(at.Marked, @"^[\w.()\[\]]+$") ? null
                : new($"Ask {at.Marked}{asked}", "Only true or false can be tested in Kotlin, so the question has to be written out.", at.With(at.Marked + asked));
        }),

        // Calls.
        Rule("kotlin-call-brackets", @"^function invocation '(?<name>\w+)\(\)' expected", (said, at) => at.Marked != said.Groups["name"].Value ? null
            : new("Add ( ) to call it", $"`{at.Marked}` is a function, and only does its work when it is called, with brackets after its name.", at.With(at.Marked + "()"))),

        Rule("kotlin-not-a-call", @"^expression '(?<name>\w+)' of type '\w+' cannot be invoked as a function", (_, at) => Regex.Match(at.After, @"^\s*\(\s*\)(?!\s*=(?!=))") is { Success: true } brackets
            ? new("Take the brackets off", $"`{at.Marked}` is a value and not a function, so there is nothing to call.", at.Before + at.Marked + at.After[brackets.Length..]) : null),

        Rule("kotlin-double-quotes", @"^too many characters in a character literal", (_, at) => at.Marked is ['\'', .. var text, '\''] && !text.Contains('"')
            ? new("Put it in double quotes", "Single quotes hold one character. Text goes between double ones.", at.With($"\"{text}\"")) : null),

        Rule("kotlin-lambda-return", @"^'return' is prohibited here", (_, at) => at.Marked != "return" ? null
            : new("Leave the word return out", "The value of a function written as { ... } is that of its last line, with no return.", at.Before + at.After.TrimStart())),

        Rule("kotlin-suspend", @"^suspend function '.*' can only be called from a coroutine", (_, at) =>
        {
            for (var index = at.Number - 1; index >= 0; index--)
            {
                var line = at.Source.Lines[index];
                if (FunctionHeading().Match(CodeText.Mask(line, Syntax.Kotlin)) is not { Success: true } heading) continue;

                var word = Regex.Match(line, @"\bfun\b").Index;
                return new($"Mark {heading.Groups["name"].Value} suspend", "A function that can wait is only called from another that can. main can be one.", line[..word] + "suspend " + line[word..], index + 1);
            }

            return null;
        }),

        // Classes.
        Rule("kotlin-add-override", @"^'\w+' hides member of supertype '.*' and needs an 'override' modifier", (_, at) => Regex.Match(at.Line, @"\b(?:fun|val|var)\b") is { Success: true } word
            ? new("Write override before it", "The class above has one of this name, and this takes its place. Kotlin wants that said, so that it is never done by accident.", at.Line[..word.Index] + "override " + at.Line[word.Index..]) : null),

        Rule("kotlin-open-member", @"^'(?<name>\w+)' in '(?<class>\w+)' is final and cannot be overridden", (said, at) => InClass(at, said.Groups["class"].Value, said.Groups["name"].Value) is var (number, line, word)
            ? new($"Mark {said.Groups["name"].Value} open in {said.Groups["class"].Value}", $"A class below can only take the place of something that says it may, with the word open. Line {number} does not.", line[..word] + "open " + line[word..], number) : null),

        Rule("kotlin-open-class", @"^this type is final, so it cannot be extended", (_, at) =>
        {
            for (var index = 0; index < at.Source.Lines.Count; index++)
            {
                var line = at.Source.Lines[index];
                if (Regex.Match(CodeText.Mask(line, Syntax.Kotlin), $@"^\s*(?<word>class)\s+{Regex.Escape(at.Marked)}\b") is not { Success: true } made) continue;
                return new($"Mark {at.Marked} open", "A class can only be built on when it says so, with the word open.", line[..made.Groups["word"].Index] + "open " + line[made.Groups["word"].Index..], index + 1);
            }

            return null;
        }),

        Rule("kotlin-super-brackets", @"^this type has a constructor, so it must be initialized here", (_, at) => at.Length == 0 ? null
            : new("Add ( ) after the class above", "Making one of these makes the part of it that is the class above too, and that is what the brackets do.", at.With(at.Marked + "()"))),

        Rule("kotlin-keep-parameter", @"^unresolved reference '(?<name>\w+)' on receiver of type '(?<class>\w+)'", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            for (var index = 0; index < at.Source.Lines.Count; index++)
            {
                var line = at.Source.Lines[index];
                if (Regex.Match(line, $@"\bclass\s+{Regex.Escape(said.Groups["class"].Value)}\s*\((?:[^()]*,)?\s*(?<name>{Regex.Escape(name)})\s*:") is not { Success: true } made) continue;
                return new($"Keep {name} with val", $"A name in a class's brackets is only handed to it as it is made. With val before it the class keeps it, and it can be asked for.", line[..made.Groups["name"].Index] + "val " + line[made.Groups["name"].Index..], index + 1);
            }

            return null;
        }),

        // The way it is written.
        Rule("kotlin-extra-brace", @"^syntax error: Expecting a top level declaration", (_, at) => at.Line.Trim() != "}" ? null
            : new("Take out the } that closes nothing", "Every { before this one is closed already, so this } has no partner.", "")),

        Rule("kotlin-two-statements", @"^syntax error: Unexpected tokens", (_, at) => Regex.IsMatch(at.Line[at.Start..], @"^\s*(?:val|var|println|print|return|if|for|while)\b") && at.Before.Trim().Length > 0
            ? new("Put a ; between the two statements", "Two statements on one line need a ; between them - or a line each.", at.Before.TrimEnd() + "; " + at.Line[at.Start..].TrimStart()) : null),

        Rule("kotlin-plain-quotes", @"^syntax error|^unresolved reference", (_, at) => Guards.StraightenTypography(at.Line) is { } plain
            ? new("Retype the curly quotes and dashes as plain ones", "The line has characters a word processor or a web page put in - curly quotes, a long dash or a hidden space. They look like code and are not. The plain keyboard ones are.", plain) : null),

        // What the compiler warns of.
        Rule("kotlin-needless-null-check", @"^unnecessary (?:safe call|non-null assertion)", (_, at) => at.Marked switch
        {
            "?." => new("Write a plain .", "The type here has no ?, so the value is never null.", at.With(".")),
            "!!" => new("Take !! out", "The type here has no ?, so the value is never null.", at.With("")),
            _ => null,
        }),

        Rule("kotlin-equal-not-same", @"^identity equality for arguments of types", (_, at) => at.Marked.Contains("===", StringComparison.Ordinal) || at.Marked.Contains("!==", StringComparison.Ordinal)
            ? new("Compare with ==", "=== asks whether two are the very same object. For numbers what matters is whether they are equal, which == asks.", at.With(at.Marked.Replace("!==", "!=", StringComparison.Ordinal).Replace("===", "==", StringComparison.Ordinal))) : null),
    ];

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>The line in a class of this file that makes a member of this name, and where the fun, val or var of it stands.</summary>
    private static (int Number, string Line, int Word)? InClass(Place at, string owner, string member)
    {
        var masked = CodeText.MaskAll(at.Source.Lines, Syntax.Kotlin);
        var from = masked.ToList().FindIndex(line => Regex.IsMatch(line, $@"\bclass\s+{Regex.Escape(owner)}\b"));
        if (from < 0 || Brackets.BlockEnd(masked, from) is not { } end) return null;

        for (var index = from + 1; index < end; index++)
            if (Regex.Match(masked[index], $@"\b(?<word>fun|val|var)\s+{Regex.Escape(member)}\b") is { Success: true } made) return (index + 1, at.Source.Lines[index], made.Groups["word"].Index);

        return null;
    }
}
