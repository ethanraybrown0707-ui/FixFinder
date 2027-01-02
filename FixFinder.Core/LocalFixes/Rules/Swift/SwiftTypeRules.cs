using System.Text.RegularExpressions;
using static FixFinder.Core.LocalFixes.Rules.SwiftCode;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>Values of one type where another is wanted, values that may not be there, and types that do not say what can be done with them.</summary>
internal static class SwiftTypeRules
{
    private static SwiftRule Rule(string id, string said, Func<Match, Place, SwiftRule.Change?> change) => new(id, new Regex(said, RegexOptions.Compiled), change);

    /// <summary>What stands for nothing in a type, for a value that may not be there.</summary>
    private static string? EmptyOf(string type) => type switch
    {
        "Int" or "Double" or "Float" or "UInt" => "0",
        "String" => "\"\"",
        "Bool" => "false",
        _ when type.StartsWith('[') && type.Contains(" : ", StringComparison.Ordinal) => "[:]",
        _ when type.StartsWith('[') => "[]",
        _ => null,
    };

    /// <summary>A value written as the type wanted, and what is said of it - or null when there is no plain way.</summary>
    private static (string Code, string Said)? Turned(string code, string actual, string wanted) => (actual, wanted) switch
    {
        ("String", "Int" or "Double") when Regex.IsMatch(code, wanted == "Int" ? "^\"-?\\d+\"$" : "^\"-?\\d+(?:\\.\\d+)?\"$") => (code.Trim('"'), "A number is written with no quotes: in quotes it is text."),
        ("String", "Int" or "Double") => ($"({wanted}({code}) ?? 0)", $"{wanted}( ) makes a number of text, and gives nil when the text is not one, so ?? says what to use then. Change the 0 to whatever suits."),
        ("String?", "Int" or "Double") => ($"({wanted}({code} ?? \"\") ?? 0)", $"readLine gives text, and nil at the end of the input. {wanted}( ) makes a number of text, or nil. Each ?? says what to use then: change the 0 to whatever suits."),
        ("Int", "Double" or "Float") => ($"{wanted}({code})", $"{wanted}( ) makes one of a whole number, with nothing lost. Swift never does it by itself."),
        ("Int" or "Double" or "Bool" or "Character" or "Substring" or "Float", "String") => ($"String({code})", "String( ) makes text of it."),
        _ => null,
    };

    /// <summary>The line of the program that declares a type, counted from 0.</summary>
    private static Match? DeclarationOf(Place at, string type, out int index)
    {
        for (index = 0; index < at.Code.Count; index++)
            if (Regex.Match(at.Code[index], $@"\b(?:struct|enum|class)\s+{Regex.Escape(type)}\b(?:\s*<[^>]*>)?(?<holds>\s*:\s*[^{{]+?)?(?<open>\s*\{{)") is { Success: true } declared) return declared;

        return null;
    }

    private static SwiftRule.Change? MadeToBe(Place at, string type, string protocol)
    {
        if (protocol is not ("Equatable" or "Hashable" or "Comparable") || DeclarationOf(at, type, out var index) is not { } declared) return null;

        var line = at.Source.Lines[index];
        var (holds, open) = (declared.Groups["holds"], declared.Groups["open"]);
        var does = protocol switch { "Equatable" => "compared with ==", "Hashable" => "kept in a Set or used as a dictionary's key", _ => "put in order" };
        return new($"Make {type} {protocol}", $"A value of a type of your own can only be {does} once the type says it is {protocol}. When every part of it is, Swift writes the rest itself.",
            line[..open.Index] + (holds.Success ? $", {protocol}" : $": {protocol}") + line[open.Index..], index + 1);
    }

    /// <summary>The operand on one side of an operator that stands at the place: where it starts and ends, and whether it is one value.</summary>
    private static (int Start, int End)? Operand(Place at, int sign, bool left)
    {
        var masked = at.Masked;
        if (left)
        {
            var end = masked[..at.Start].TrimEnd().Length;
            return KotlinCode.StartOfValue(masked, end) is >= 0 and var start && start < end ? (start, end) : null;
        }

        var from = at.Start + sign;
        while (from < masked.Length && masked[from] == ' ') from++;
        return KotlinCode.EndOfValue(masked, from) is var to && to > from ? (from, to) : null;
    }

    public static IReadOnlyList<ILocalFixRule> All { get; } =
    [
        Rule("swift-number-and-text", @"^binary operator '\+' cannot be applied to operands of type '(?<left>String|Int|Double)' and '(?<right>String|Int|Double)'", (said, at) =>
        {
            var (left, right) = (said.Groups["left"].Value, said.Groups["right"].Value);
            if (left == "String" == (right == "String") || Operand(at, 1, left: left != "String") is not { } number) return null;

            var written = at.Line[number.Start..number.End];
            return new($"Write String({written})", "+ joins text to text or adds a number to a number, and does not mix the two. String( ) makes text of the number.",
                at.With(number.Start, number.End - number.Start, $"String({written})"));
        }),

        Rule("swift-whole-and-fraction", @"^binary operator '(?<sign>[-+*/<>]|[<>=!]=)' cannot be applied to operands of type '(?<left>Int|Double)' and '(?<right>Int|Double)'", (said, at) =>
        {
            var isLeft = said.Groups["left"].Value == "Int";
            if (said.Groups["left"].Value == said.Groups["right"].Value || Operand(at, said.Groups["sign"].Length, isLeft) is not { } whole) return null;

            var written = at.Line[whole.Start..whole.End];
            return new($"Write Double({written})", "Swift never mixes whole numbers with ones that have a fraction. Double( ) makes one of a whole number, with nothing lost.",
                at.With(whole.Start, whole.End - whole.Start, $"Double({written})"));
        }),

        Rule("swift-other-type", @"^cannot convert (?:value|return expression) of type '(?<actual>[^']+)' to (?:specified type|expected argument type|expected element type|return type) '(?<wanted>[^']+)'", (said, at) =>
        {
            var (start, end) = at.Value;
            if (end <= start || Regex.IsMatch(at.Masked[end..], @"^\s*(?:[-+*/%]|\?\?|\.)") || Turned(at.Line[start..end], said.Groups["actual"].Value, said.Groups["wanted"].Value) is not { } turned) return null;

            return new($"Write {turned.Code}", turned.Said, at.With(start, end - start, turned.Code));
        }),

        Rule("swift-text-and-number-compared", @"^binary operator '(?<sign>==|!=)' cannot be applied to operands of type '(?<left>String|Int)' and '(?<right>String|Int)'", (said, at) =>
        {
            var isLeft = said.Groups["left"].Value == "String";
            if (said.Groups["left"].Value == said.Groups["right"].Value || Operand(at, 2, isLeft) is not { } text) return null;

            var written = at.Line[text.Start..text.End];
            return new($"Write Int({written})", "A text and a number are never equal in Swift, whatever the text says. Int( ) gives the number a text says, or nil when it says none, and that can be compared.",
                at.With(text.Start, text.End - text.Start, $"Int({written})"));
        }),

        Rule("swift-text-repeated", @"^binary operator '\*' cannot be applied to operands of type 'String' and 'Int'", (_, at) =>
        {
            if (Operand(at, 1, left: true) is not { } text || Operand(at, 1, left: false) is not { } times) return null;

            var written = $"String(repeating: {at.Line[text.Start..text.End]}, count: {at.Line[times.Start..times.End]})";
            return new("Write String(repeating:count:)", "* multiplies numbers in Swift, and does not repeat text. String(repeating:count:) does.", at.With(text.Start, times.End - text.Start, written));
        }),

        Rule("swift-can-hold-nil", @"^'nil' cannot be assigned to type '(?<type>[^']+)'", (said, at) =>
        {
            if (Regex.Match(at.Masked[..at.Start], @"(?<![\w.])(?<name>\w+)\s*=\s*$") is not { Success: true } given) return null;

            var name = given.Groups["name"].Value;
            for (var index = at.Number - 2; index >= 0; index--)
            {
                if (Regex.Match(at.Code[index], $@"\bvar\s+{Regex.Escape(name)}\s*(?<type>:\s*{Regex.Escape(said.Groups["type"].Value)})?(?=\s*(?:=|$))") is not { Success: true } made) continue;

                var (line, end) = (at.Source.Lines[index], made.Index + made.Length);
                return new($"Let {name} hold nothing: {said.Groups["type"].Value}?", $"`{name}` always holds a {said.Groups["type"].Value}, and nil is none. A ? after the type says it may hold nothing - and then whoever uses it has to say what to do without one.",
                    line[..end] + (made.Groups["type"].Success ? "?" : $": {said.Groups["type"].Value}?") + line[end..], index + 1);
            }

            return null;
        }),

        Rule("swift-may-give-nil", @"^'nil' is incompatible with return type '(?<type>[^']+)'", (said, at) =>
        {
            if (HeadingAbove(at) is not { } heading || Regex.Match(at.Code[heading], $@"->\s*{Regex.Escape(said.Groups["type"].Value)}(?=\s*(?:\{{|$))") is not { Success: true } given) return null;

            var line = at.Source.Lines[heading];
            return new($"Write -> {said.Groups["type"].Value}? in the function's heading", $"The function says it always gives a {said.Groups["type"].Value}, and nil is none. A ? after the type says it may give nothing.",
                line.Insert(given.Index + given.Length, "?"), heading + 1);
        }),

        Rule("swift-start-value", @"^(?:variable|constant) '(?<name>\w+)' (?:used|passed by reference) before being initialized", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            for (var index = at.Number - 1; index >= 0; index--)
            {
                if (Regex.Match(at.Code[index], $@"^\s*var\s+{Regex.Escape(name)}\s*:\s*(?<type>[^=]+?)\s*$") is not { Success: true } made || EmptyOf(made.Groups["type"].Value) is not { } empty) continue;
                return new($"Start {name} at {empty}", $"`{name}` is given a type and no value, and Swift lets nothing read or add to it until it has one. {empty} is the usual start - change it to whatever suits.",
                    $"{at.Source.Lines[index].TrimEnd()} = {empty}", index + 1);
            }

            return null;
        }),

        Rule("swift-return-missing", @"^missing return in (?:global |instance |local |static )?(?:function|method) expected to return '(?<type>[^']+)'", (_, at) =>
        {
            // The error is at the function's last }. What it worked out is the one var it made, when it made one.
            if (at.Masked.Trim() != "}" || HeadingAbove(at) is not { } heading || Brackets.BlockEnd(at.Code, heading) != at.Number - 1) return null;

            var depths = Brackets.BraceDepths(at.Code);
            var made = Enumerable.Range(heading + 1, at.Number - 2 - heading).Where(index => depths[index] == depths[heading] + 1).Select(index => Regex.Match(at.Code[index], @"^\s*var\s+(?<name>\w+)")).Where(line => line.Success).ToList();
            if (made is not [var only] || at.Code.Skip(heading).Take(at.Number - heading).Any(line => Regex.IsMatch(line, @"\breturn\b"))) return null;

            var name = only.Groups["name"].Value;
            return new($"Give back {name} at the end", $"The function says it gives a value back, and reaches its end without doing so. `{name}` is the one it works out.",
                $"{CodeText.Indentation(at.Source.Lines[heading])}{Step(at.Source)}return {name}", at.Number, Replaces: 0);
        }),

        Rule("swift-super-init-last", @"^property 'self\.\w+' not initialized at super\.init call", (_, at) =>
        {
            // What the class has of its own is given before super.init, which then hands the whole object on.
            var end = at.Number;
            while (end < at.Code.Count && Regex.IsMatch(at.Code[end], @"^\s*self\.\w+\s*=(?!=)")) end++;
            return end > at.Number && Regex.IsMatch(at.Masked, @"^\s*super\.init\(.*\)\s*$")
                ? new("Call super.init after giving the class's own values", "A class gives every value of its own first, and only then calls super.init, which sets up the rest.",
                    string.Join("\n", [.. at.Source.Lines.Skip(at.Number).Take(end - at.Number), at.Line]), Replaces: end - at.Number + 1) : null;
        }),

        Rule("swift-protocol-part-misspelt", @"^type '(?<type>\w+)' does not conform to protocol '(?<protocol>\w+)'", (said, at) =>
        {
            if (FunctionsOf(at, "protocol", said.Groups["protocol"].Value) is not { Count: > 0 } asked || FunctionsOf(at, @"(?:struct|class|enum)", said.Groups["type"].Value) is not { } has) return null;

            foreach (var (name, _) in asked.Where(each => has.All(mine => mine.Name != each.Name)))
            {
                if (CodeText.Nearest(name, has.Select(mine => mine.Name).Where(mine => asked.All(each => each.Name != mine))) is not { } near) continue;

                var line = has.First(mine => mine.Name == near).Line;
                if (CodeText.ReplaceWord(at.Source.Lines[line], near, name, Syntax.Swift) is { } written)
                    return new($"Change {near} to {name}", $"`{said.Groups["protocol"].Value}` asks for a function called `{name}`, and `{near}` is spelt nearly the same.", written, line + 1);
            }

            return null;
        }),

        Rule("swift-value-when-missing", @"^value of optional type '(?<type>[^']+)\?' must be unwrapped to a value of type", (said, at) =>
        {
            // ages["Ada"] is named at its bracket, and starts at ages.
            var (start, end) = at.Value;
            if (at.Start < at.Masked.Length && at.Masked[at.Start] == '[' && at.Start > 0 && Regex.IsMatch(at.Masked[at.Start - 1].ToString(), @"[\w)\]]") && Brackets.Closing(at.Masked, at.Start) is > 0 and var close)
                (start, end) = (KotlinCode.StartOfValue(at.Masked, close + 1), close + 1);
            if (EmptyOf(said.Groups["type"].Value) is not { } empty || end <= start) return null;

            var value = at.Line[start..end];
            return new($"Say what to use when it is nil: {value} ?? {empty}", $"`{value}` can be nil, which is no value at all. ?? gives what comes after it then - change the {empty} to whatever suits.",
                at.With(start, end - start, $"({value} ?? {empty})"), OnlyStops: true);
        }),

        Rule("swift-optional-test", @"^optional type '[^']+\?' cannot be used as a boolean", (_, at) => at.Value is var (start, end) && end > start
            ? new("Compare it with nil", "Only true or false can be tested. Whether there is a value at all is asked with != nil.", at.With(start, end - start, $"{at.Line[start..end]} != nil")) : null),

        Rule("swift-binding-not-optional", @"^initializer for conditional binding must have Optional type", (_, at) =>
            Regex.Match(at.Line, @"^(?<indent>\s*)if\s+(?:let|var)\s+(?<name>\w+)\s*=\s*(?<value>[\w.]+)\s*\{\s*(?<work>.*\S)\s*\}\s*$") is { Success: true } test
                ? new("Take the test out", "if let asks whether there is a value, and here there always is one.",
                    $"{test.Groups["indent"].Value}let {test.Groups["name"].Value} = {test.Groups["value"].Value}\n{test.Groups["indent"].Value}{test.Groups["work"].Value}") : null),

        Rule("swift-own-type-compared", @"requires that '(?<type>\w+)' conform to '(?<protocol>Equatable|Hashable|Comparable)'|^type '(?<type>\w+)' does not conform to protocol '(?<protocol>Equatable|Hashable)'$", (said, at) =>
        {
            var (type, protocol) = (said.Groups["type"].Value, said.Groups["protocol"].Value);
            if (MadeToBe(at, type, protocol) is { } made) return made;

            // A type a function is written for, T, says so in the function's own <T>.
            for (var index = at.Number - 1; index >= 0; index--)
            {
                if (Regex.Match(at.Code[index], $@"\bfunc\s+\w+\s*<(?:[^>]*,\s*)?(?<name>{Regex.Escape(type)})\s*(?=[,>])") is not { Success: true } function) continue;
                var (line, name) = (at.Source.Lines[index], function.Groups["name"]);
                return new($"Write <{type}: {protocol}>", $"`{type}` stands for any type at all, and not every type can be compared. : {protocol} says it is only for those that can.",
                    line[..(name.Index + name.Length)] + $": {protocol}" + line[(name.Index + name.Length)..], index + 1);
            }

            return null;
        }),

        Rule("swift-changed-parameter", @"'(?<name>\w+)' is a 'let' constant", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            if (HeadingAbove(at) is not { } heading || !at.Code[heading].TrimEnd().EndsWith('{') || at.Code.Skip(heading + 1).Take(at.Number - heading - 1).Any(line => Regex.IsMatch(line, $@"\b(?:let|var)\s+{Regex.Escape(name)}\b"))) return null;
            if (!Regex.IsMatch(FunctionHeading().Match(at.Code[heading]).Groups["parameters"].Value, $@"[(,]\s*(?:\w+\s+)?{Regex.Escape(name)}\s*:")) return null;

            return new($"Make a var of {name} at the top of the function", $"`{name}` is a parameter, and a function cannot give its parameters new values. A var of the same name, made from it on the first line, can change - the caller's own value stays as it was.",
                $"{CodeText.Indentation(at.Source.Lines[heading])}{Step(at.Source)}var {name} = {name}", heading + 2, Replaces: 0);
        }),

        Rule("swift-says-it-throws-once", @"^errors thrown from here are not handled|^error is not handled because the enclosing function is not declared 'throws'", (_, at) =>
        {
            // The function says it throws, and its calls at the top of the file say try: one change, from the first to the last of them.
            if (HeadingAbove(at) is not { } heading || FunctionHeading().Match(at.Code[heading]) is not { Success: true } function || function.Groups["after"].Value.Contains("throws", StringComparison.Ordinal)) return null;

            var (depths, called) = (Brackets.BraceDepths(at.Code), new Regex($@"(?<![\w.]){Regex.Escape(function.Groups["name"].Value)}\s*\("));
            var calls = Enumerable.Range(0, at.Code.Count).Where(index => index != heading && called.IsMatch(at.Code[index])).ToList();
            if (calls.Count == 0 || calls.Exists(index => index < heading || depths[index] != 0 || called.Matches(at.Code[index]).Count != 1)) return null;

            var written = at.Source.Lines.Skip(heading).Take(calls[^1] - heading + 1).ToList();
            var after = function.Groups["after"].Index;
            written[0] = $"{written[0][..after].TrimEnd()} throws {written[0][after..].TrimStart()}";
            foreach (var index in calls) written[index - heading] = written[index - heading].Insert(called.Match(at.Code[index]).Index, "try ");
            return new("Write throws in the function's heading, and try where it is called", "A function that an error can leave has to say so, with throws after its brackets, and each call of it says try.",
                string.Join("\n", written), heading + 1, written.Count);
        }),

        Rule("swift-says-it-throws", @"^errors thrown from here are not handled|^error is not handled because the enclosing function is not declared 'throws'", (_, at) =>
        {
            if (HeadingAbove(at) is not { } heading || FunctionHeading().Match(at.Code[heading]).Groups["after"] is not { Success: true } after || after.Value.Contains("throws", StringComparison.Ordinal)) return null;

            var line = at.Source.Lines[heading];
            return new("Write throws in the function's heading", "A function that an error can leave has to say so, with throws after its brackets. Whoever calls it then writes try.",
                $"{line[..after.Index].TrimEnd()} throws {line[after.Index..].TrimStart()}", heading + 1);
        }),

        Rule("swift-gives-back", @"^unexpected non-void return value in void function", (_, at) =>
        {
            if (HeadingAbove(at) is not { } heading || FunctionHeading().Match(at.Code[heading]) is not { Success: true } function || Regex.Match(at.Line, @"\breturn\s+(?<value>.+?)\s*\}?\s*$") is not { Success: true } given) return null;
            if (TypeOf(given.Groups["value"].Value, function.Groups["parameters"].Value) is not { } type) return null;

            var (line, after) = (at.Source.Lines[heading], function.Groups["after"]);
            return new($"Write -> {type} in the function's heading", $"A function that gives a value back says what kind it is, after an arrow. This one gives back a value of type {type}.",
                $"{line[..after.Index].TrimEnd()} -> {type} {line[after.Index..].TrimStart()}", heading + 1);
        }),

        Rule("swift-remainder-of-fraction", @"^'%' is unavailable", (_, at) =>
        {
            if (Operand(at, 1, left: true) is not { } left || Operand(at, 1, left: false) is not { } right) return null;

            var written = $"{at.Line[left.Start..left.End]}.truncatingRemainder(dividingBy: {at.Line[right.Start..right.End]})";
            return new("Write truncatingRemainder(dividingBy:)", "% is for whole numbers in Swift. What is left over of a number with a fraction is asked of the number itself.", at.With(left.Start, right.End - left.Start, written));
        }),

        Rule("swift-letter-of-text", @"^'subscript\(_:\)' is unavailable: cannot subscript String with an Int", (_, at) =>
        {
            var (start, end) = at.Value;
            if (end <= start || at.Masked[end - 1] != ']' || Brackets.Opening(at.Masked, end - 1) is not (> 0 and var open)) return null;

            var (text, position) = (at.Line[start..open], at.Line[(open + 1)..(end - 1)]);
            return new("Count from the text's own start", "A text's letters are not all the same size, so Swift has no number for the place of one. The place is counted from the text's start, with index(_:offsetBy:).",
                at.With(start, end - start, $"{text}[{text}.index({text}.startIndex, offsetBy: {position})]"));
        }),

        Rule("swift-switch-default", @"^switch must be exhaustive", (_, at) =>
        {
            if (Brackets.BlockEnd(at.Code, at.Number - 1) is not { } end || end <= at.Number - 1 || at.Code[end].Trim() != "}") return null;

            var indent = CodeText.Indentation(at.Source.Lines[end]);
            return new("Add a default case", "A switch has to say what to do for every value there can be. default is for all those no case names, and break does nothing for them - put what should happen there instead.",
                $"{indent}default:\n{indent}{Step(at.Source)}break", end + 1, Replaces: 0);
        }),
    ];

    /// <summary>The functions a type or a protocol declares itself, and the line of each counted from 0; or null when the file has no such type.</summary>
    private static List<(string Name, int Line)>? FunctionsOf(Place at, string kind, string type)
    {
        for (var index = 0; index < at.Code.Count; index++)
        {
            if (!Regex.IsMatch(at.Code[index], $@"\b{kind}\s+{Regex.Escape(type)}\b") || Brackets.BlockEnd(at.Code, index) is not { } end) continue;
            return [.. Enumerable.Range(index + 1, Math.Max(0, end - index - 1)).Select(line => (Found: Regex.Match(at.Code[line], @"\bfunc\s+(?<name>\w+)"), Line: line)).Where(each => each.Found.Success).Select(each => (each.Found.Groups["name"].Value, each.Line))];
        }

        return null;
    }

    /// <summary>The type of a value given back, where it can be told from how it is written: a number, a text, or sums of a parameter.</summary>
    private static string? TypeOf(string value, string parameters)
    {
        if (Regex.IsMatch(value, @"^-?\d+$")) return "Int";
        if (Regex.IsMatch(value, @"^-?\d+\.\d+$")) return "Double";
        if (Regex.IsMatch(value, "^\"[^\"]*\"$")) return "String";
        if (Regex.IsMatch(value, @"^(?:true|false)$|(?:[<>=!]=|[<>]|&&|\|\|)")) return "Bool";
        if (!Regex.IsMatch(value, @"^[\w\s+*/%()-]+$")) return null;

        var types = Regex.Matches(value, @"[A-Za-z_]\w*").Select(name => Regex.Match(parameters, $@"[(,]\s*(?:\w+\s+)?{name.Value}\s*:\s*(?<type>\w+)\s*[,)]").Groups["type"].Value).Distinct().ToList();
        return types is [{ Length: > 0 } only] ? only : null;
    }
}
