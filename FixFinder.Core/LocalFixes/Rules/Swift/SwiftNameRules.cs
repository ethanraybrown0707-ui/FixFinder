using System.Text.RegularExpressions;
using static FixFinder.Core.LocalFixes.Rules.SwiftCode;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>Names Swift does not find: spelt another way, or another language's word for what Swift calls something else.</summary>
internal static class SwiftNameRules
{
    private static SwiftRule Rule(string id, string said, Func<Match, Place, SwiftRule.Change?> change) => new(id, new Regex(said, RegexOptions.Compiled), change);

    private static readonly Dictionary<string, string> WordsOfOtherLanguages = new(StringComparer.Ordinal)
    {
        ["null"] = "nil", ["None"] = "nil", ["NULL"] = "nil", ["undefined"] = "nil", ["True"] = "true", ["False"] = "false", ["TRUE"] = "true", ["FALSE"] = "false", ["this"] = "self",
    };

    private static readonly Dictionary<string, string> TypesOfOtherLanguages = new(StringComparer.Ordinal)
    {
        ["string"] = "String", ["str"] = "String", ["int"] = "Int", ["Integer"] = "Int", ["integer"] = "Int", ["long"] = "Int", ["boolean"] = "Bool", ["Boolean"] = "Bool", ["bool"] = "Bool",
        ["double"] = "Double", ["float"] = "Float", ["char"] = "Character", ["Char"] = "Character", ["void"] = "Void",
    };

    /// <summary>What other languages call the parts of a text or a list that Swift has under another name, where nothing in brackets has to change.</summary>
    private static readonly Dictionary<string, string> PartsOfOtherLanguages = new(StringComparer.Ordinal)
    {
        ["length"] = "count", ["size"] = "count", ["toUpperCase"] = "uppercased", ["toLowerCase"] = "lowercased", ["upper"] = "uppercased", ["lower"] = "lowercased", ["uppercase"] = "uppercased",
        ["lowercase"] = "lowercased", ["push"] = "append", ["add"] = "append", ["pop"] = "popLast", ["includes"] = "contains", ["startsWith"] = "hasPrefix", ["endsWith"] = "hasSuffix",
        ["startswith"] = "hasPrefix", ["endswith"] = "hasSuffix", ["any"] = "contains", ["substring"] = "prefix",
    };

    /// <summary>What a beginner asks of a text, a list, a dictionary or a set.</summary>
    private static readonly string[] Parts =
    [
        "count", "isEmpty", "first", "last", "append", "insert", "remove", "removeFirst", "removeLast", "removeAll", "popLast", "contains", "sorted", "sort", "reversed", "reverse", "filter", "map",
        "compactMap", "flatMap", "reduce", "forEach", "enumerated", "joined", "split", "prefix", "suffix", "dropFirst", "dropLast", "min", "max", "firstIndex", "lastIndex", "indices", "keys",
        "values", "uppercased", "lowercased", "hasPrefix", "hasSuffix", "allSatisfy", "shuffled", "randomElement", "swapAt", "startIndex", "endIndex", "union", "intersection", "subtracting",
        "updateValue", "removeValue", "description",
    ];

    /// <summary>Names of Swift's own that a program uses by themselves.</summary>
    private static readonly string[] OfSwift =
    [
        "print", "readLine", "String", "Int", "Double", "Bool", "Float", "Character", "Array", "Dictionary", "Set", "max", "min", "abs", "zip", "stride", "fatalError", "precondition", "assert",
        "true", "false", "nil", "self", "Optional", "repeatElement", "swap", "type", "Error", "Equatable", "Hashable", "Comparable", "Codable", "CustomStringConvertible", "Any", "Void", "UInt", "Int8", "UInt8",
    ];

    /// <summary>What Foundation brings in of what a beginner's program uses.</summary>
    private static readonly HashSet<string> OfFoundation = new(StringComparer.Ordinal)
    {
        "sqrt", "pow", "floor", "ceil", "round", "sin", "cos", "tan", "log", "log2", "log10", "exp", "hypot", "atan2", "Date", "DateFormatter", "Calendar", "TimeInterval", "UUID", "URL", "Data", "Thread",
        "FileManager", "NumberFormatter", "JSONEncoder", "JSONDecoder", "ProcessInfo", "Timer", "Decimal", "exit", "arc4random_uniform", "NSRegularExpression", "CharacterSet", "Bundle", "DispatchQueue",
    };

    private static readonly Regex Defined = new(@"\b(?:let|var|func|class|struct|enum|protocol|actor|typealias|case|for)\s+(?<name>\w+)|[(,]\s*(?:\w+\s+)?(?<name>\w+)\s*:", RegexOptions.Compiled);

    private static IEnumerable<string> OfTheProgram(Place at) => at.Code.SelectMany(line => Defined.Matches(line)).Select(match => match.Groups["name"].Value);

    private static SwiftRule.Change? Renamed(Place at, string wrong, string right, string why) =>
        at.Name == wrong ? new($"Change {wrong} to {right}", why, at.With(at.Start, wrong.Length, right)) : null;

    /// <summary>Where a name stands on the line after a dot, from the place the error is of, which is the value it is asked of or the dot.</summary>
    private static Group? Asked(Place at, string name) =>
        Regex.Matches(at.Masked, $@"\.\s*(?<name>{Regex.Escape(name)})(?!\w)").Where(match => match.Index >= at.Start - 1).Select(match => match.Groups["name"]).FirstOrDefault();

    public static IReadOnlyList<ILocalFixRule> All { get; } =
    [
        Rule("swift-other-languages-word", @"^cannot find '(?<word>\w+)' in scope", (said, at) =>
            WordsOfOtherLanguages.TryGetValue(said.Groups["word"].Value, out var right)
                ? Renamed(at, said.Groups["word"].Value, right, $"`{said.Groups["word"].Value}` is another language's word. Swift's is `{right}`.") : null),

        Rule("swift-other-languages-type", @"^cannot find type '(?<type>\w+)' in scope", (said, at) =>
            TypesOfOtherLanguages.TryGetValue(said.Groups["type"].Value, out var right)
                ? Renamed(at, said.Groups["type"].Value, right, $"Swift's types start with a capital: what `{said.Groups["type"].Value}` is called elsewhere is `{right}` here.") : null),

        Rule("swift-print", @"^cannot find '(?<word>println|printf|puts|echo|console|System|fmt)' in scope", (_, at) =>
            Regex.Match(at.Masked[at.Start..], @"^(?:println|printf|puts|console\s*\.\s*log|System\s*\.\s*out\s*\.\s*print(?:ln)?|fmt\s*\.\s*Println)(?=\s*\()") is { Success: true } call
                ? new("Write print", "Swift shows something on the screen with print, which ends the line itself.", at.With(at.Start, call.Length, "print")) : null),

        Rule("swift-len", @"^cannot find '(?:len|strlen|count)' in scope", (_, at) =>
        {
            var open = at.Masked.IndexOf('(', at.Start);
            if (open < 0 || Brackets.Closing(at.Masked, open) is not (> 0 and var close) || KotlinCode.EndOfValue(at.Masked, open + 1) != close) return null;

            var of = at.Line[(open + 1)..close];
            return new($"Write {of}.count", "How many there are is asked of the list or the text itself in Swift: its count.", at.With(at.Start, close + 1 - at.Start, $"{of}.count"));
        }),

        Rule("swift-str", @"^cannot find '(?<word>str|int|float|parseInt|parseFloat)' in scope", (said, at) =>
        {
            var type = said.Groups["word"].Value switch { "str" => "String", "int" or "parseInt" => "Int", _ => "Double" };
            return Renamed(at, said.Groups["word"].Value, type, $"A value is turned into another type with the type's own name in Swift: {type}( ).");
        }),

        Rule("swift-math", @"^cannot find 'Math' in scope", (_, at) =>
            Regex.Match(at.Masked[at.Start..], @"^Math\s*\.\s*(?=(?:max|min|abs|sqrt|pow|floor|ceil|round)\s*\()") is { Success: true } prefix
                ? new("Take Math. out", "max, min and abs stand by themselves in Swift, and sqrt, pow, floor, ceil and round come with import Foundation.", at.With(at.Start, prefix.Length, "")) : null),

        Rule("swift-import-foundation", @"^cannot find (?:type )?'(?<name>\w+)' in scope", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            if (!OfFoundation.Contains(name) || at.Code.Any(line => Regex.IsMatch(line, @"^\s*import\s+Foundation\b"))) return null;

            var imports = at.Code.ToList().FindLastIndex(line => Regex.IsMatch(line, @"^\s*import\s"));
            return new("Import Foundation", $"`{name}` is in Foundation, which Swift does not bring in by itself. An import at the top of the file does.",
                imports >= 0 ? "import Foundation" : "import Foundation\n", imports + 2, Replaces: 0);
        }),

        Rule("swift-range-call", @"^cannot find 'range' in scope", (_, at) =>
        {
            if (Regex.Match(at.Masked[at.Start..], @"^range\s*\(\s*(?:(?<from>[\w.]+)\s*,\s*)?(?<to>[\w.]+)\s*\)") is not { Success: true } range) return null;

            var written = $"{(range.Groups["from"].Success ? range.Groups["from"].Value : "0")}..<{range.Groups["to"].Value}";
            return new($"Write {written}", "Python's range is written with ..< in Swift: it starts at the first number and stops before the last.", at.With(at.Start, range.Length, written));
        }),

        Rule("swift-similar-name", @"^cannot find (?:type )?'(?<name>\w+)' in scope", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            var ofProgram = OfTheProgram(at).ToList();
            return CodeText.Nearest(name, ofProgram.Concat(OfSwift), ofProgram) is { } meant
                ? Renamed(at, name, meant, $"Nothing here is called `{name}`, and `{meant}` is, which is spelt nearly the same.") : null;
        }),

        Rule("swift-other-languages-part", @"^value of type '(?<type>[^']+)' has no member '(?<name>\w+)'", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            if (!PartsOfOtherLanguages.TryGetValue(name, out var right) || Asked(at, name) is not { } asked) return null;

            // A count is asked for with no brackets, and a changed text with them.
            var after = at.Masked[(asked.Index + name.Length)..];
            var brackets = Regex.Match(after, @"^\s*\(\s*\)");
            if (right == "count" && brackets.Success) return new("Write count, with no brackets", $"How many there are is `count` in Swift, and it is not called.", at.With(asked.Index, name.Length + brackets.Length, "count"));

            var needsBrackets = right is "uppercased" or "lowercased" && !after.TrimStart().StartsWith('(');
            return new($"Write {right}", $"What another language calls `{name}` is `{right}` in Swift.", at.With(asked.Index, name.Length, right + (needsBrackets ? "()" : "")));
        }),

        Rule("swift-similar-part", @"^(?:value of |static member of )?type '(?<type>[^']+)' has no member '(?<name>\w+)'", (said, at) =>
        {
            var name = said.Groups["name"].Value;
            if (Asked(at, name) is not { } asked) return null;

            var ofProgram = OfTheProgram(at).Concat(CasesOf(at)).ToList();
            return CodeText.Nearest(name, ofProgram.Concat(Parts), ofProgram) is { } meant
                ? new($"Change {name} to {meant}", $"`{said.Groups["type"].Value}` has nothing called `{name}`. `{meant}` is spelt nearly the same.", at.With(asked.Index, name.Length, meant)) : null;
        }),
    ];

    /// <summary>Every case of the file's enums, those after a comma too: case red, amber, green.</summary>
    private static IEnumerable<string> CasesOf(Place at) =>
        at.Code.Select(line => Regex.Match(line, @"^\s*(?:indirect\s+)?case\s+(?<names>\w+(?:\([^)]*\))?(?:\s*,\s*\w+(?:\([^)]*\))?)*)\s*(?:=.*)?$")).Where(line => line.Success)
            .SelectMany(line => Regex.Matches(line.Groups["names"].Value, @"(?:^|,)\s*(?<name>\w+)")).Select(name => name.Groups["name"].Value);
}
