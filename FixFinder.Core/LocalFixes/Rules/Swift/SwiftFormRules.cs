using System.Text.RegularExpressions;
using static FixFinder.Core.LocalFixes.Rules.SwiftCode;

namespace FixFinder.Core.LocalFixes.Rules;

/// <summary>Lines written the way another language writes them, and blocks with their curly brackets left out.</summary>
internal static class SwiftFormRules
{
    private static SwiftRule Rule(string id, string said, Func<Match, Place, SwiftRule.Change?> change) => new(id, new Regex(said, RegexOptions.Compiled), change);

    private static readonly Dictionary<string, string> TypesOfC = new(StringComparer.Ordinal)
    {
        ["int"] = "Int", ["long"] = "Int", ["double"] = "Double", ["float"] = "Double", ["boolean"] = "Bool", ["bool"] = "Bool", ["char"] = "Character", ["string"] = "String", ["String"] = "String",
        ["Int"] = "Int", ["Double"] = "Double", ["Bool"] = "Bool",
    };

    private const string TwoOnALine = @"^consecutive statements on a line";

    private static string LetOrVar(Place at, string name) =>
        at.Code.Skip(at.Number).Any(line => Regex.IsMatch(line, $@"(?<![\w.]){Regex.Escape(name)}\s*(?:[-+*/%]?=(?!=)|\.\s*(?:append|insert|remove\w*|sort|reverse|popLast)\s*\()")) ? "var" : "let";

    public static IReadOnlyList<ILocalFixRule> All { get; } =
    [
        Rule("swift-java-declaration", TwoOnALine, (_, at) =>
        {
            if (Regex.Match(at.Line, @"^(?<indent>\s*)(?<type>\w+)\s+(?<name>[A-Za-z_]\w*)\s*=(?!=)\s*(?<value>.*?);?\s*$") is not { Success: true } made ||
                !TypesOfC.TryGetValue(made.Groups["type"].Value, out var type)) return null;

            var name = made.Groups["name"].Value;
            var written = $"{LetOrVar(at, name)} {name}: {type}";
            return new($"Write it as {written}", "Swift starts with let, for a value given once, or var, for one that changes, and puts the type after the name.",
                $"{made.Groups["indent"].Value}{written} = {made.Groups["value"].Value}");
        }),

        Rule("swift-other-let", TwoOnALine, (_, at) =>
        {
            if (Regex.Match(at.Line, @"^(?<indent>\s*)(?<word>const|val|auto|final|dim|local|my)\s+(?<rest>(?<name>[A-Za-z_]\w*)\s*(?::\s*[\w<>?\[\]: ]+\s*)?=(?!=).*?);?\s*$") is not { Success: true } made) return null;

            var word = LetOrVar(at, made.Groups["name"].Value);
            return new($"Write {word} for {made.Groups["word"].Value}", "Swift makes a name with let, for a value given once, or var, for one that changes.", $"{made.Groups["indent"].Value}{word} {made.Groups["rest"].Value}");
        }),

        Rule("swift-func-word", TwoOnALine, (_, at) =>
            Regex.Match(at.Line, @"^(?<before>\s*(?:(?:private|public|static)\s+)*)(?<word>def|function|fun|fn|sub)\s+(?<rest>\w+\s*\(.*)$") is { Success: true } made
                ? new("Write func", $"A function starts with the word func in Swift, where another language has `{made.Groups["word"].Value}`.", $"{made.Groups["before"].Value}func {made.Groups["rest"].Value}") : null),

        Rule("swift-func-left-out", @"^cannot find '(?<name>\w+)' in scope", (said, at) =>
            Regex.IsMatch(at.Masked, $@"^\s*{Regex.Escape(said.Groups["name"].Value)}\s*\((?:\s*(?:\w+\s+)?\w+\s*:\s*[\[\]\w:?. ]+,?)*\)\s*(?:throws\s*)?(?:->\s*[^{{]+)?\{{\s*$")
                ? new("Write func before the name", "This line has a function's name, what it takes and a { for what it does, but not the word that makes a function of them.",
                    at.Line[..at.Start] + "func " + at.Line[at.Start..]) : null),

        Rule("swift-new", TwoOnALine, (_, at) =>
            Regex.Match(at.Masked[..at.Start], @"\bnew$") is { Success: true } word
                ? new("Take new out", "Swift has no word new: the type's name, with its values in brackets, makes the object.", at.Line[..word.Index] + at.Line[at.Start..].TrimStart()) : null),

        Rule("swift-else-if", TwoOnALine, (_, at) =>
            Regex.Match(at.Masked, @"(?:^|\})\s*(?<word>elif|elsif|elseif|elseIf)\b") is { Success: true } made
                ? new("Write else if", $"`{made.Groups["word"].Value}` is two words in Swift: else if.", at.With(made.Groups["word"].Index, made.Groups["word"].Length, "else if")) : null),

        Rule("swift-sign-spaces", TwoOnALine, (_, at) =>
        {
            // a -2 is a and then -2, and count? "a" : "b" asks count itself: both signs need a space on each side.
            var before = at.Masked[..at.Start].TrimEnd();
            if (Regex.Match(at.Masked[before.Length..], @"^\s+(?<sign>[-+*/])(?=[\w(])") is { Success: true } after && after.Groups["sign"] is var sign && Regex.IsMatch(before, @"[\w)\]]$"))
                return new($"Put a space on each side of {sign.Value}", $"A {sign.Value} with a space on one side only belongs to what it touches, so Swift read two things here with nothing between them.", at.Line.Insert(before.Length + sign.Index + 1, " "));

            var question = Regex.Match(at.Masked, @"(?<=[\w)\]])\?\s*(?=[^.?].*\s:)");
            return question.Success
                ? new("Put a space before the ?", "A ? that touches what is before it asks whether that is nil. The ? that chooses between two values has a space on each side.",
                    $"{at.Line[..question.Index]} ? {at.Line[(question.Index + question.Length)..].TrimStart()}") : null;
        }),

        Rule("swift-else-braces", @"^expected '\{' or 'if' after 'else'", (_, at) =>
            Regex.Match(at.Line, @"^(?<before>.*\belse)\s+(?<work>[A-Za-z_].*?);?\s*$") is { Success: true } other
                ? new("Put what else does in { }", "What an else does stands between { and } in Swift, even when it is one line.", $"{other.Groups["before"].Value} {{ {other.Groups["work"].Value} }}") : null),

        Rule("swift-c-style-for", @"^C-style for statement", (_, at) =>
        {
            if (Regex.Match(at.Line, @"^(?<before>\s*for\s*)\(?\s*(?:(?:var|let|int)\s+)?(?<name>\w+)\s*(?::\s*Int\s*)?=\s*(?<from>[\w.]+)\s*;\s*\k<name>\s*(?<compare><=|<|>=|>)\s*(?<to>[\w.]+(?:\(\))?(?:\s*[-+]\s*\w+)?)\s*;\s*(?:\k<name>\s*(?<step>\+\+|--)|(?<step>\+\+|--)\s*\k<name>|\k<name>\s*(?<step>\+=|-=)\s*(?<by>\d+))\s*\)?\s*(?<after>\{.*)?$")
                is not { Success: true } loop) return null;

            var (from, to, compare, step) = (loop.Groups["from"].Value, loop.Groups["to"].Value, loop.Groups["compare"].Value, loop.Groups["step"].Value);
            var isUp = step is "++" or "+=";
            if (isUp != compare is "<" or "<=") return null;

            var by = loop.Groups["by"].Success ? loop.Groups["by"].Value : "1";
            var range = isUp && by == "1" ? $"{from}{(compare == "<" ? "..<" : "...")}{to}"
                : $"stride(from: {from}, {(compare is "<" or ">" ? "to" : "through")}: {to}, by: {(isUp ? "" : "-")}{by})";
            return new($"Write it as for {loop.Groups["name"].Value} in {range}", "Swift's for goes through a range or a list. ..< stops before the number after it, ... includes it, and stride counts down or in steps.",
                $"{loop.Groups["before"].Value.TrimEnd()} {loop.Groups["name"].Value} in {range} {loop.Groups["after"].Value}".TrimEnd());
        }),

        Rule("swift-for-in", @"^expected 'in' after for-each pattern|^found an unexpected second identifier", (_, at) =>
            Regex.Match(at.Line, @"^(?<before>\s*for\s*)\(?\s*(?:(?:let|var)\s+)?(?<name>\w+)\s*(?:of\b|:|=)\s*(?<rest>[^){]+?)\s*\)?\s*(?<after>\{.*)?$") is { Success: true } loop
                ? new("Write in between the name and what to go through", "A Swift for loop is written with the word in: for mark in marks.",
                    $"{loop.Groups["before"].Value.TrimEnd()} {loop.Groups["name"].Value} in {loop.Groups["rest"].Value} {loop.Groups["after"].Value}".TrimEnd()) : null),

        Rule("swift-in-left-out", @"^expected 'in' after for-each pattern", (_, at) =>
            Regex.Match(at.Line, @"^(?<before>\s*for\s+\w+)\s+(?<rest>[\w(][^{]*\{.*)$") is { Success: true } loop && !Regex.IsMatch(loop.Groups["rest"].Value, @"^(?:in|of)\b")
                ? new("Write in after the name", "A Swift for loop is written with the word in: for mark in marks.", $"{loop.Groups["before"].Value} in {loop.Groups["rest"].Value}") : null),

        Rule("swift-foreach", @"^expected ',' separator|^expected '\{'|^cannot find 'foreach' in scope", (_, at) =>
            Regex.Match(at.Line, @"^(?<indent>\s*)foreach\s*\(\s*(?:(?:let|var)\s+)?(?<name>\w+)\s+in\s+(?<all>.+)\)\s*(?<after>\{.*)$") is { Success: true } loop
                ? new("Write for", "Swift's loop over a list starts with for, and needs no brackets.", $"{loop.Groups["indent"].Value}for {loop.Groups["name"].Value} in {loop.Groups["all"].Value} {loop.Groups["after"].Value}") : null),

        Rule("swift-words-for-signs", @"^expected '\{' after '(?:if|while|guard)' condition|^consecutive statements", (_, at) =>
        {
            if (Regex.Match(at.Masked, @"^\s*(?:\}\s*)?(?:else\s+)?(?:if|while|guard)\b") is not { Success: true } || !Regex.IsMatch(at.Masked, @"\b(?:and|or|not)\b")) return null;

            var line = at.Line;
            foreach (var word in Regex.Matches(at.Masked, @"\b(?:and|or|not\s+)(?=[\s(\w])").Reverse())
                line = line[..word.Index] + word.Value.Trim() switch { "and" => "&&", "or" => "||", _ => "!" } + line[(word.Index + word.Length)..];
            return new("Write && for and, || for or, ! for not", "Swift joins two tests with && when both have to be true and with || when one is enough, and turns one round with a ! before it.", line);
        }),

        Rule("swift-block-braces", @"^expected '\{' after '(?:if|while)' condition", (_, at) =>
        {
            // One line under a test, or a block set further in, as Python has it: both go between { and }.
            var lines = at.Source.Lines;
            var header = at.Line.TrimEnd();
            var indent = CodeText.Indentation(at.Line);
            var (withWork, work) = (Regex.Match(header, @"^(?<test>\s*(?:if|while)\s*\(.*?\))\s+(?<work>[A-Za-z_].*)$"), new List<string>());
            if (withWork.Success && Brackets.Closing(at.Masked, at.Masked.IndexOf('(', StringComparison.Ordinal)) == withWork.Groups["test"].Length - 1)
                return new("Put what the test guards in { }", "What an if or a while does stands between { and } in Swift, even when it is one line.", $"{withWork.Groups["test"].Value} {{ {withWork.Groups["work"].Value.TrimEnd(';')} }}");

            for (var next = at.Number; next < lines.Count && lines[next].Trim().Length > 0 && CodeText.Indentation(lines[next]).Length > indent.Length; next++) work.Add(lines[next]);
            if (work.Count == 0 || at.Number + work.Count < lines.Count && Regex.IsMatch(at.Code[at.Number + work.Count], @"^\s*(?:else|elif)\b")) return null;

            return new("Put what the test guards in { }", "What an if or a while does stands between { and } in Swift. How far in the lines are is only for people to read.",
                string.Join("\n", [header.TrimEnd(':', ' ') + " {", .. work, indent + "}"]), Replaces: work.Count + 1);
        }),

        Rule("swift-increment", @"^cannot find operator '(?<sign>\+\+|--)' in scope", (said, at) =>
        {
            var sign = said.Groups["sign"].Value;
            return Regex.Match(at.Line, $@"^(?<before>.*?)(?:(?<name>[A-Za-z_][\w.\[\]]*)\s*{Regex.Escape(sign)}|{Regex.Escape(sign)}\s*(?<name>[A-Za-z_][\w.\[\]]*))\s*;?\s*(?<after>\}}?)\s*$") is { Success: true } step &&
                Regex.IsMatch(step.Groups["before"].Value, @"^\s*$|\{\s*$")
                ? new($"Write {step.Groups["name"].Value} {sign[0]}= 1", $"Swift has no {sign}. {sign[0]}= 1 does the same.", $"{step.Groups["before"].Value}{step.Groups["name"].Value} {sign[0]}= 1 {step.Groups["after"].Value}".TrimEnd()) : null;
        }),

        Rule("swift-at-least", @"^cannot find operator '(?<sign>=>|=<|<>|!==)' in scope", (said, at) =>
        {
            var (wrong, right) = (said.Groups["sign"].Value, said.Groups["sign"].Value switch { "=>" => ">=", "=<" => "<=", _ => "!=" });
            return at.Masked[at.Start..].StartsWith(wrong, StringComparison.Ordinal) ? new($"Write {right}", $"The sign is written {right} in Swift.", at.With(at.Start, wrong.Length, right)) : null;
        }),

        Rule("swift-same-object", @"expected to be an instance of a class or class-constrained type", (_, at) =>
            Regex.Matches(at.Masked, @"(?<==\s*|[\w)\]""]\s*)(?:===|!==)") is [var same]
                ? new($"Write {same.Value[..2]}", $"{same.Value} asks whether two names hold the very same object, which only objects of a class can be asked. {same.Value[..2]} compares what they hold.",
                    at.With(same.Index, 3, same.Value[..2])) : null),

        Rule("swift-cases-together", @"^'case' label in a 'switch' must have at least one executable statement", (_, at) =>
        {
            // In C and Java a case with nothing in it goes on into the next: here the two are written as one.
            var next = Enumerable.Range(at.Number, Math.Max(0, at.Code.Count - at.Number)).FirstOrDefault(index => at.Code[index].Trim().Length > 0, -1);
            if (next < 0 || Regex.Match(at.Line, @"^(?<before>\s*case\s+[^:]+):\s*$") is not { Success: true } empty ||
                Regex.Match(at.Source.Lines[next], @"^\s*case\s+(?<rest>.+)$") is not { Success: true } following) return null;

            return new("Write the two cases as one", "A case with nothing in it does not go on into the next one in Swift. Two values that share what they do are written in one case, with a comma.",
                $"{empty.Groups["before"].Value}, {following.Groups["rest"].Value}", Replaces: next + 2 - at.Number);
        }),
    ];
}
