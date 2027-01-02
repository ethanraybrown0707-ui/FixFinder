using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes Swift programs make that still compile. Each was built with Swift 6.4.4, which said nothing of any of them, and run: a struct
/// taken out of an array and changed left the array as it was, Array(repeating: Seat(), count: 3) held one Seat three times,
/// Double(145 / 2) was 72.0, and a number read above the line that makes it was 0.
/// </summary>
public static partial class SwiftLogicPatterns
{
    private static readonly IReadOnlySet<string> SwiftFiles = CodePattern.Files(".swift");

    private static CodePattern Pattern(
        string id, Func<string, SourceFile, IReadOnlyList<string>, IEnumerable<LogicFinding>> find,
        Severity severity = Severity.Warning, Confidence confidence = Confidence.Likely) =>
        new(id, SwiftFiles, Syntax.Swift, find, severity, confidence);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Pattern("logic-swift-range-to-count", RangeToCount, Severity.Error),
        Pattern("logic-swift-copy-changed", CopyChanged, Severity.Error),
        Pattern("logic-swift-one-object-repeated", OneObjectRepeated, Severity.Error),
        Pattern("logic-swift-integer-average", IntegerAverage, Severity.Error),
        Pattern("logic-swift-read-before-made", ReadBeforeMade, Severity.Error),
        Pattern("logic-swift-float-equality", FloatEquality, Severity.Suggestion, Confidence.Possible),
    ];

    /// <summary>for i in 0...marks.count, and not 0...marks.count - 1, which stops in time.</summary>
    [GeneratedRegex(@"\bfor\s+(?<variable>[A-Za-z_]\w*)\s+in\s+\(?(?<range>0\s*(?<sign>\.\.\.)\s*(?<collection>[A-Za-z_]\w*(?:\.\w+)*)\.count)\)?\s*\{")]
    private static partial Regex ForToCount();

    /// <summary>A loop over 0...marks.count that uses its number as a position in marks: the last time round asks for one past the end.</summary>
    private static IEnumerable<LogicFinding> RangeToCount(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            if (ForToCount().Match(masked[index]) is not { Success: true } loop) continue;

            var (variable, collection) = (loop.Groups["variable"].Value, Regex.Escape(loop.Groups["collection"].Value));
            var end = Brackets.BlockEnd(masked, index) ?? index;
            var body = Enumerable.Range(index, end - index + 1).Select(at => at == index ? masked[at][(loop.Index + loop.Length)..] : masked[at]).ToList();
            if (!body.Any(line => Regex.IsMatch(line, $@"(?<![\w.]){collection}\s*\[\s*{variable}\s*\]"))) continue;

            // if i < marks.count inside the loop keeps the last time round from asking.
            if (body.Any(line => Regex.IsMatch(line, $@"(?<!\w){variable}\s*(?:<|!=|>=|==)\s*{collection}\."))) continue;

            var (line, sign) = (source.Lines[index], loop.Groups["sign"]);
            yield return new LogicFinding(id, index + 1,
                $"`{loop.Groups["range"].Value}` holds both of its ends, so the last time round `{variable}` is the count of `{loop.Groups["collection"].Value}` - one past its last position, as they are numbered from 0",
                LocalFix.ReplaceLine(id, "Stop before the count: ..<",
                    "..< leaves the end out, so the last number is the last position.",
                    source.Path, index + 1, line[..sign.Index] + "..<" + line[(sign.Index + sign.Length)..]));
        }
    }

    [GeneratedRegex(@"(?<![\w.])(?<kind>struct|class|actor|enum)\s+(?<name>[A-Z]\w*)")]
    private static partial Regex TypeMade();

    /// <summary>The names the file gives to types of one kind, and to no type of another.</summary>
    private static HashSet<string> TypesMade(IReadOnlyList<string> masked, string kind)
    {
        var made = masked.SelectMany(line => TypeMade().Matches(line)).ToLookup(match => match.Groups["name"].Value, match => match.Groups["kind"].Value);
        return made.Where(type => type.All(each => each == kind)).Select(type => type.Key).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>for var student in students, whose student is a copy of each item, or var first = students[0], a copy of one.</summary>
    [GeneratedRegex(@"^\s*(?:for\s+var\s+(?<copy>[A-Za-z_]\w*)\s+in\s+(?<items>[A-Za-z_]\w*)\s*\{\s*$|var\s+(?<copy>[A-Za-z_]\w*)\s*=\s*(?<items>[A-Za-z_]\w*)\[(?<place>[^\[\]]+)\]\s*$)")]
    private static partial Regex CopyMade();

    /// <summary>
    /// A struct taken out of an array into a name of its own and changed there, with nothing reading it afterwards: a struct is copied when
    /// it is given to a name, so the one in the array stays as it was. Said only when every mention of the copy changes a part of it.
    /// </summary>
    private static IEnumerable<LogicFinding> CopyChanged(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var structs = TypesMade(masked, "struct");
        if (structs.Count == 0) yield break;

        for (var index = 0; index < masked.Count; index++)
        {
            if (CopyMade().Match(masked[index]) is not { Success: true } made) continue;

            var (copy, items, place) = (made.Groups["copy"].Value, made.Groups["items"].Value, made.Groups["place"]);
            var holds = new Regex($@"(?<![\w.]){items}\s*(?::\s*(?:inout\s+)?\[\s*(?<type>[A-Z]\w*)\s*\]|=\s*\[\s*(?<type>[A-Z]\w*)\s*\(|=\s*\[\s*(?<type>[A-Z]\w*)\s*\]\s*\()");
            if (masked.Select(line => holds.Match(line)).FirstOrDefault(match => match.Success) is not { } held || !structs.Contains(held.Groups["type"].Value)) continue;

            var end = place.Success ? EndOfBlockAround(masked, index) : Brackets.BlockEnd(masked, index) ?? index;
            var mentions = new Regex($@"(?<![\w.]){copy}\b");
            var changes = new Regex($@"^\s*{copy}(?:\.\w+)+\s*(?:[-+*/%]?=)(?!=)(?<right>.*)$");
            var mentioned = Enumerable.Range(index + 1, Math.Max(0, end - index)).Where(at => mentions.IsMatch(masked[at])).ToList();
            if (mentioned.Count == 0 || !mentioned.All(at => changes.Match(masked[at]) is { Success: true } change && !Regex.IsMatch(change.Groups["right"].Value, $@"(?<![\w.]){copy}\b(?!\.)"))) continue;

            var first = mentioned[0];
            yield return new LogicFinding(id, first + 1,
                $"`{copy}` is a copy of what is in `{items}` - a struct is copied when it is given to a name - and nothing reads `{copy}` after this, so `{items}` stays as it was",
                InPlace(id, source, masked, index, end, copy, items, place.Success ? source.Lines[index].Substring(place.Index, place.Length).Trim() : null, mentioned));
        }
    }

    /// <summary>The same changes made to the items where they are, when the array is one this file makes with var or is handed as inout.</summary>
    private static LocalFix? InPlace(string id, SourceFile source, IReadOnlyList<string> masked, int index, int end, string copy, string items, string? place, IReadOnlyList<int> mentioned)
    {
        if (!masked.Any(line => Regex.IsMatch(line, $@"\bvar\s+{items}\b|(?<![\w.]){items}\s*:\s*inout\b")) || masked.Any(line => Regex.IsMatch(line, $@"\blet\s+{items}\b"))) return null;

        var position = place ?? "index";
        if (place is null && Enumerable.Range(index, end - index + 1).Any(at => Regex.IsMatch(masked[at], @"(?<![\w.])index\b"))) return null;

        // The place a name of its own was given for may have moved on by the time the copy is changed.
        if (place is not null && !Regex.IsMatch(place, @"^\d+$") && mentioned[^1] != index + mentioned.Count) return null;

        var changed = new List<string>();
        for (var at = place is null ? index : index + 1; at <= mentioned[^1]; at++)
        {
            var line = source.Lines[at];
            foreach (var mention in Regex.Matches(masked[at], $@"(?<![\w.]){copy}(?=\.)").Reverse()) line = line[..mention.Index] + $"{items}[{position}]" + line[(mention.Index + mention.Length)..];
            changed.Add(at == index ? Regex.Replace(line, @"\bfor\s+var\s+\w+\s+in\s+\w+", $"for index in {items}.indices") : line);
        }

        return new LocalFix
        {
            RuleId = id, Title = $"Change the item where it is: {items}[{position}]", File = source.Path, StartLine = index + 1,
            Explanation = $"{items}[{position}] is the item in the array itself and not a copy of it, so the change stays.",
            RemoveCount = mentioned[^1] - index + 1, NewLines = changed,
        };
    }

    /// <summary>The last line of the block a line stands in: the one before the } that closes it, or the file's last.</summary>
    private static int EndOfBlockAround(IReadOnlyList<string> masked, int line)
    {
        var depth = 0;
        for (var at = line + 1; at < masked.Count; at++)
        {
            foreach (var sign in masked[at])
            {
                if (sign == '{') depth++;
                if (sign == '}' && --depth < 0) return at - 1;
            }
        }

        return masked.Count - 1;
    }

    /// <summary>Array(repeating: Seat(), count: 3), read after the names of what it is given have been taken out.</summary>
    [GeneratedRegex(@"(?<![\w.])(?:Array|\[\s*(?<type>[A-Z]\w*)\s*\])\s*\(\s*(?:repeating:)?\s*(?<made>(?<class>[A-Z]\w*)\s*\([^()]*\))\s*,\s*(?:count:)?\s*(?<count>[^()\s](?:[^()]*[^()\s])?)\s*\)")]
    private static partial Regex Repeated();

    /// <summary>An array filled with one object of a class: Seat() is worked out once, and every place is given that same Seat.</summary>
    private static IEnumerable<LogicFinding> OneObjectRepeated(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var classes = TypesMade(masked, "class");
        if (classes.Count == 0) yield break;

        for (var index = 0; index < masked.Count; index++)
        {
            if (Repeated().Match(masked[index]) is not { Success: true } repeated || !classes.Contains(repeated.Groups["class"].Value)) continue;

            var (made, count, line) = (repeated.Groups["made"], repeated.Groups["count"], source.Lines[index]);
            if (count.Value is "0" or "1") continue;

            var each = $"(0..<{count.Value}).map {{ _ in {line.Substring(made.Index, made.Length)} }}";
            yield return new LogicFinding(id, index + 1,
                $"`{line.Substring(made.Index, made.Length)}` is made once and that one object is put in every place, so a change to one of them shows in all of them - {repeated.Groups["class"].Value} is a class",
                LocalFix.ReplaceLine(id, $"Make a new one for each place: {each}",
                    "What stands in { } is worked out again for each number, so each place gets an object of its own.",
                    source.Path, index + 1, line[..repeated.Index] + each + line[(repeated.Index + repeated.Length)..]));
        }
    }

    [GeneratedRegex(@"(?<![\w.])Double\s*\(\s*(?<first>[A-Za-z_][\w.]*)\s*/\s*(?<second>[A-Za-z_][\w.]*)\s*\)")]
    private static partial Regex DividedThenDouble();

    /// <summary>Double(total / marks.count): a division of whole numbers drops the fraction before Double( ) sees it.</summary>
    private static IEnumerable<LogicFinding> IntegerAverage(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            if (DividedThenDouble().Match(masked[index]) is not { Success: true } divided) continue;

            // Swift divides only two numbers of one type, so one that is an Int shows both are.
            var (first, second) = (divided.Groups["first"].Value, divided.Groups["second"].Value);
            if (!IsWhole(first) && !IsWhole(second)) continue;

            var line = source.Lines[index];
            var exact = $"Double({first}) / Double({second})";
            // Another operator that comes straight before or after works on the whole, which is then kept in brackets.
            var alone = !Regex.IsMatch(masked[index][(divided.Index + divided.Length)..], @"^\s*(?:[*/%]|\.[A-Za-z])") && !Regex.IsMatch(masked[index][..divided.Index], @"[*/%-]\s*$");
            yield return new LogicFinding(id, index + 1,
                $"`{first} / {second}` divides one whole number by another, which gives a whole number: the fraction is gone before Double( ) makes a decimal of it, so 7 / 2 comes out as 3.0",
                LocalFix.ReplaceLine(id, $"Divide as decimals: {exact}",
                    "With both numbers made a Double before the division, the division is one of decimals and keeps the fraction.",
                    source.Path, index + 1, line[..divided.Index] + (alone ? exact : $"({exact})") + line[(divided.Index + divided.Length)..]));
        }

        bool IsWhole(string value)
        {
            if (value.EndsWith(".count", StringComparison.Ordinal)) return true;
            if (!Regex.IsMatch(value, @"^\w+$")) return false;

            return masked.Any(line => Regex.IsMatch(line, $@"\b(?:let|var)\s+{value}\s*=\s*(?:-?\d+|[\w.]+\.count)\s*$|(?<![\w.]){value}\s*:\s*Int\b(?![?!])")) &&
                   !masked.Any(line => Regex.IsMatch(line, $@"(?<![\w.]){value}\s*:\s*(?:Double|Float|CGFloat)\b|\b(?:let|var)\s+{value}\s*=\s*(?:-?\d+\.\d|Double\b|Float\b)"));
        }
    }

    [GeneratedRegex(@"^(?:let|var)\s+(?<name>[A-Za-z_]\w*)\s*(?::\s*(?<type>[^=]+?)\s*)?=\s*(?<value>.*\S)\s*$")]
    private static partial Regex MadeAtTheMargin();

    [GeneratedRegex(@"^\s*(?:\}\s*)?(?:for|while|if|else|repeat|do|guard|switch)\b")]
    private static partial Regex RunsWhereItStands();

    /// <summary>
    /// A name of the program's own lines read above the line that gives it its value. Swift builds it without a word; the value read is then
    /// whatever empty memory holds - 0 for a whole number, while text or an array stops the program.
    /// </summary>
    private static IEnumerable<LogicFinding> ReadBeforeMade(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        if (!string.Equals(Path.GetFileName(source.Path), "main.swift", StringComparison.OrdinalIgnoreCase)) yield break;

        for (var index = 1; index < masked.Count; index++)
        {
            if (MadeAtTheMargin().Match(masked[index]) is not { Success: true } made) continue;

            var name = made.Groups["name"].Value;
            var mention = new Regex($@"(?<![\w.$]){name}\b(?!\s*:(?!:))");
            var madeElsewhere = new Regex($@"\b(?:let|var|for|case|func|class|struct|enum|import)\s+(?:\(.*)?{name}\b|[(,{{]\s*(?:\w+\s+)?{name}\s*(?::|,|\bin\b)");
            if (Enumerable.Range(0, index).Any(at => madeElsewhere.IsMatch(masked[at]))) continue;
            if (FirstRead(masked, index, mention) is not { } read) continue;

            var type = made.Groups["type"].Value;
            var value = source.Lines[index][made.Groups["value"].Index..].Trim();
            var became = type == "Int" || type.Length == 0 && Regex.IsMatch(value, @"^-?\d+$") ? "it is 0 there"
                : type is "String" || type.StartsWith('[') || type.Length == 0 && value.Length > 0 && value[0] is '"' or '[' ? "there is no text or list there yet, and the program stops"
                : "it has no value there yet";
            yield return new LogicFinding(id, read + 1,
                $"`{name}` is read here, above line {index + 1}, which gives it its value: {became}",
                MovedUp(id, source, masked, index, read, name, value));
        }
    }

    /// <summary>The first line above a name's own that reads it as the program runs down the file, leaving out what functions, types and closures hold.</summary>
    private static int? FirstRead(IReadOnlyList<string> masked, int made, Regex mention)
    {
        var heldBack = 0;
        for (var at = 0; at < made; at++)
        {
            var line = masked[at];
            if (heldBack == 0 && line.Contains('{') && !RunsWhereItStands().IsMatch(line))
            {
                if (mention.IsMatch(line[..line.IndexOf('{')])) return at;
                heldBack = Depth(line);
                continue;
            }

            if (heldBack > 0)
            {
                heldBack = Math.Max(0, heldBack + Depth(line));
                continue;
            }

            if (mention.IsMatch(line)) return at;
        }

        return null;

        static int Depth(string line) => line.Count(sign => sign == '{') - line.Count(sign => sign == '}');
    }

    /// <summary>The line moved above the one that reads the name, when what it gives names nothing else, so nothing it needs comes later.</summary>
    private static LocalFix? MovedUp(string id, SourceFile source, IReadOnlyList<string> masked, int made, int read, string name, string value)
    {
        if (Brackets.BlockEnd(masked, made) is { } end && end != made || Regex.IsMatch(masked[made][masked[made].IndexOf('=')..], "[A-Za-z_{(]") || char.IsWhiteSpace(source.Lines[read], 0)) return null;
        if (masked[made].Count(sign => sign == '[') != masked[made].Count(sign => sign == ']')) return null;

        return new LocalFix
        {
            RuleId = id, Title = $"Move the line that makes {name} up", File = source.Path, StartLine = read + 1,
            Explanation = $"The program runs from the top down, so {name} has its value, {value}, only after the line that gives it.",
            RemoveCount = made - read + 1, NewLines = [source.Lines[made], .. Enumerable.Range(read, made - read).Select(at => source.Lines[at])],
        };
    }

    [GeneratedRegex(@"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*(?<sign>==|!=)\s*(?<value>\d+\.\d*[1-9]\d*)(?![\w.])")]
    private static partial Regex DecimalCompared();

    /// <summary>A Double compared exactly with a decimal that is not whole.</summary>
    private static IEnumerable<LogicFinding> FloatEquality(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var decimals = masked.SelectMany(line => Regex.Matches(line, @"\b(?:let|var)\s+(?<name>[A-Za-z_]\w*)\s*(?::\s*Double\s*)?=\s*[^=\n]*\d\.\d|(?<![\w.])(?<name>[A-Za-z_]\w*)\s*:\s*Double\b"))
            .Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        if (decimals.Count == 0) yield break;

        for (var index = 0; index < masked.Count; index++)
        {
            if (DecimalCompared().Match(masked[index]) is not { Success: true } compared || !decimals.Contains(compared.Groups["name"].Value)) continue;

            var (name, value) = (compared.Groups["name"].Value, compared.Groups["value"].Value);
            var close = $"abs({name} - {value}) {(compared.Groups["sign"].Value == "==" ? "<" : ">=")} 1e-9";
            var line = source.Lines[index];
            yield return new LogicFinding(id, index + 1,
                $"`{name}` is a decimal number compared exactly with {value}, and decimal arithmetic is rarely exact - 0.1 + 0.2 is 0.30000000000000004",
                LocalFix.ReplaceLine(id, $"Compare within a small tolerance: {close}",
                    "Most decimals cannot be held exactly, so a sum lands a tiny amount away from the value expected. Asking whether the difference is tiny compares them as meant.",
                    source.Path, index + 1, line[..compared.Index] + close + line[(compared.Index + compared.Length)..]));
        }
    }
}
