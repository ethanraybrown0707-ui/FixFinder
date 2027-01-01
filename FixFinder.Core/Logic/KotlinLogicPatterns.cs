using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using FixFinder.Core.LocalFixes.Rules;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes Kotlin programs make that still compile. Each was built with Kotlin 2.5.0, which said nothing of any of them, and run with
/// Java 21: "$word.length" printed abc.length, an array printed [I@ and a code, (7 / 2).toDouble() was 3.0, and one row put in every
/// place of a grid changed them all.
/// </summary>
public static partial class KotlinLogicPatterns
{
    private static readonly IReadOnlySet<string> KotlinFiles = CodePattern.Files(".kt");

    private static CodePattern Pattern(
        string id, Func<string, SourceFile, IReadOnlyList<string>, IEnumerable<LogicFinding>> find,
        Severity severity = Severity.Warning, Confidence confidence = Confidence.Likely) =>
        new(id, KotlinFiles, Syntax.Kotlin, find, severity, confidence);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Pattern("logic-kotlin-range-to-size", RangeToSize, Severity.Error),
        Pattern("logic-kotlin-part-outside-braces", PartOutsideBraces, Severity.Error),
        Pattern("logic-kotlin-array-printed", ArrayPrinted, Severity.Error, Confidence.Certain),
        Pattern("logic-kotlin-integer-average", IntegerAverage, Severity.Error),
        Pattern("logic-kotlin-text-identity", TextIdentity),
        Pattern("logic-kotlin-regex-as-text", RegexAsText, Severity.Error),
        Pattern("logic-kotlin-rows-shared", RowsShared, Severity.Error, Confidence.Certain),
        Pattern("logic-kotlin-char-as-number", CharAsNumber, Severity.Error),
        Pattern("logic-kotlin-float-equality", FloatEquality, Severity.Suggestion, Confidence.Possible),
    ];

    [GeneratedRegex(@"\bfor\s*\(\s*(?<variable>[A-Za-z_]\w*)\s+in\s+(?=0\s*\.\.)")]
    private static partial Regex ForFromZero();

    /// <summary>
    /// A loop over <c>0..marks.size</c> that uses its number as a position in marks: the range holds the size itself, so the last time
    /// round asks for a position one past the end. The last lines of the loop are found by its braces, or by how far they stand in.
    /// </summary>
    private static IEnumerable<LogicFinding> RangeToSize(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            if (ForFromZero().Match(masked[index]) is not { Success: true } loop) continue;
            if (KotlinLoops.RangeToSize().Match(masked[index], loop.Index + loop.Length) is not { Success: true } range || range.Index != loop.Index + loop.Length) continue;

            var (variable, collection) = (loop.Groups["variable"].Value, range.Groups["collection"].Value);
            var end = Brackets.BlockEnd(masked, index) ?? Math.Min(index + 1, masked.Count - 1);
            var asks = new Regex($@"(?<![\w.]){Regex.Escape(collection)}\s*(?:\[\s*{variable}\s*\]|\.\s*(?:get|elementAt)\s*\(\s*{variable}\s*\))");
            if (!Enumerable.Range(index, end - index + 1).Any(at => asks.IsMatch(masked[at]))) continue;

            // if (i < marks.size) inside the loop keeps the last time round from asking.
            var keepsOut = new Regex($@"(?<!\w){variable}\s*(?:<|!=)\s*{Regex.Escape(collection)}\.|(?<!\w){variable}\s*(?:>=|==)\s*{Regex.Escape(collection)}\.");
            if (Enumerable.Range(index + 1, Math.Max(0, end - index)).Any(at => keepsOut.IsMatch(masked[at]))) continue;

            yield return new LogicFinding(id, index + 1,
                $"`{range.Value}` holds both of its ends, so the last time round `{variable}` is the size of `{collection}` - one past its last position, as they are numbered from 0",
                KotlinLoops.IndicesFix(id, source, index + 1, range));
        }
    }

    /// <summary>A name put into text with $ and followed by a dot and another name: "$word.length".</summary>
    [GeneratedRegex(@"(?<!\\)\$(?<name>[A-Za-z_]\w*)\.(?<part>[A-Za-z_]\w*)(?<call>\(\))?")]
    private static partial Regex NameThenPart();

    /// <summary>Parts that text and collections have, whose names are not the ends of file names or addresses.</summary>
    private static readonly HashSet<string> PartsOfMany = new(StringComparer.Ordinal) { "length", "size", "uppercase", "lowercase", "trim", "first", "last", "sum", "average", "count", "isEmpty", "keys", "values", "sorted", "reversed" };

    [GeneratedRegex(@"\b(?:val|var)\s+(?<name>[A-Za-z_]\w*)")]
    private static partial Regex Named();

    [GeneratedRegex(@"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*(?::\s*(?:String|Int|Long|Double|Float|Short|Byte|Char|Boolean)\b|=\s*(?:""|-?\d|.*\.toString\(\)\s*$))")]
    private static partial Regex GivenTextOrANumber();

    [GeneratedRegex(@"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*(?::\s*String\b|=\s*""|=\s*[\w.]+\.toString\(\))")]
    private static partial Regex MadeAsText();

    [GeneratedRegex(@"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*(?::\s*String\s*)?=\s*(?:""\d+""|[\w.]+\.toString\(\))")]
    private static partial Regex GivenDigits();

    /// <summary>The names some line of a file gives what a pattern looks for, found by reading the file once, and not at all until they are asked for.</summary>
    private static Lazy<HashSet<string>> NamesIn(IReadOnlyList<string> lines, Regex pattern) =>
        new(() => lines.SelectMany(line => pattern.Matches(line)).Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal));

    /// <summary>
    /// "$word.length" in a text: only the name straight after the $ is put in, so this prints the value of word and then ".length" as it
    /// is written. The part has to be one that text or a collection has, or one that a class of this file has. The change puts both in { }.
    /// </summary>
    private static IEnumerable<LogicFinding> PartOutsideBraces(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var parts = NamesIn(masked, Named());

        // Text and numbers have none of the parts a class of the file has: "$name.total" is then text put before ".total".
        var plain = NamesIn(masked, GivenTextOrANumber());
        for (var index = 0; index < masked.Count; index++)
        {
            var line = source.Lines[index];
            foreach (Match found in NameThenPart().Matches(line))
            {
                var (name, part) = (found.Groups["name"].Value, found.Groups["part"].Value);
                // In the code of the line the name is there on its own: masking keeps what is put into text, and blanks the text after it.
                if (masked[index].Length <= found.Index + 1 || masked[index][found.Index + 1] != name[0] || masked[index][found.Groups["part"].Index] == part[0]) continue;
                if (found.Groups["call"].Success ? !PartsOfMany.Contains(part) : part is not ("length" or "size" or "keys" or "values") && !(parts.Value.Contains(part) && part != name && !plain.Value.Contains(name))) continue;

                var whole = $"${{{name}.{part}{found.Groups["call"].Value}}}";
                yield return new LogicFinding(id, index + 1,
                    $"Only `{name}` is put into this text: the `.{part}` after it is printed as it is written, dot and all",
                    LocalFix.ReplaceLine(id, $"Put it in curly brackets: {whole}",
                        $"After a $ comes one name. For anything longer, such as a part of it or a sum, the whole of it goes between ${{ and }}.",
                        source.Path, index + 1, line[..found.Index] + whole + line[(found.Index + found.Length)..]));
                break;
            }
        }
    }

    [GeneratedRegex(@"\b(?:val|var)\s+(?<name>[A-Za-z_]\w*)\s*(?::\s*(?:Array<[^=]*>|\w+Array)\s*)?=\s*(?:arrayOf|arrayOfNulls|\w+ArrayOf|\w*Array)\s*(?:<[^=()]*>)?\s*\(|(?<![\w.])(?<name>[A-Za-z_]\w*)\s*:\s*(?:Array<|(?:Int|Long|Double|Float|Char|Boolean|Byte|Short)Array\b)")]
    private static partial Regex ArrayMade();

    [GeneratedRegex(@"\bprint(?:ln)?\s*\(")]
    private static partial Regex PrintCall();

    /// <summary>
    /// An array printed as it is - println(marks), or "$marks" in a text: it has no text of its own for its items, so it is printed as its
    /// kind and a code, [I@4563e9ab. A name made a list anywhere in the file is left alone, as it can be that one.
    /// </summary>
    private static IEnumerable<LogicFinding> ArrayPrinted(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var arrays = masked.SelectMany(line => ArrayMade().Matches(line)).Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        arrays.RemoveWhere(name => masked.Any(line => Regex.IsMatch(line, $@"\b(?:val|var)\s+{name}\s*(?::(?!\s*\w*Array\b)[^=]+)?=(?!\s*(?:arrayOf|\w+ArrayOf|\w*Array)\s*[<(])|(?<![\w.]){name}\s*:(?!\s*\w*Array\b)")));
        if (arrays.Count == 0) yield break;

        for (var index = 0; index < masked.Count; index++)
        {
            if (PrintCall().Match(masked[index]) is not { Success: true } call || Brackets.ClosingParenthesis(masked[index], call.Index + call.Length - 1) is not { } close) continue;

            var line = source.Lines[index];
            var start = call.Index + call.Length;
            var given = line[start..close];
            var alone = Regex.Match(given, @"^\s*(?<name>[A-Za-z_]\w*)\s*$");
            var hole = Regex.Matches(given, @"(?<!\\)\$(?<name>[A-Za-z_]\w*)").FirstOrDefault(found => arrays.Contains(found.Groups["name"].Value));
            var name = alone.Success ? alone.Groups["name"] : hole?.Groups["name"];
            if (name is null || !arrays.Contains(name.Value)) continue;

            // $marks[0] and ${marks} are read by their own rules: only the first is one name and then text.
            var from = start + name.Index;
            var changed = alone.Success ? line[..from] + $"{name.Value}.joinToString()" + line[(from + name.Length)..] : line[..from] + $"{{{name.Value}.joinToString()}}" + line[(from + name.Length)..];
            yield return new LogicFinding(id, index + 1,
                $"`{name.Value}` is an array, and an array printed as it is shows its kind and a code, such as [I@4563e9ab - not its items",
                LocalFix.ReplaceLine(id, $"Print its items: {name.Value}.joinToString()",
                    "joinToString writes each item with a comma between them. A list does that by itself when it is printed, and an array does not.",
                    source.Path, index + 1, changed));
        }
    }

    /// <summary><c>(total / count).toDouble()</c>, with a name or a count of a collection on each side.</summary>
    [GeneratedRegex(@"\(\s*(?<first>[A-Za-z_][\w.]*(?:\(\))?)\s*/\s*(?<second>[A-Za-z_][\w.]*(?:\(\))?|\d+)\s*\)\s*\.\s*toDouble\s*\(\s*\)")]
    private static partial Regex DividedThenDouble();

    /// <summary>
    /// Two whole numbers divided and then made a Double: the division has dropped the fraction by then, so it comes out as 3.0 where 3.5 is
    /// right. Said only when both are seen to be whole - a val or var given a whole number, a name declared Int or Long, or a size.
    /// </summary>
    private static IEnumerable<LogicFinding> IntegerAverage(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        bool IsWhole(string value)
        {
            if (Regex.IsMatch(value, @"^\d+$|\.(?:size|length)$|\.count\(\)$")) return true;
            if (Regex.Match(value, @"^(?<list>\w+)\.sum\(\)$") is { Success: true } sum)
                return masked.Any(line => Regex.IsMatch(line, $@"(?<![\w.]){sum.Groups["list"].Value}\s*(?::\s*(?:Mutable)?(?:List|Set|Collection|Array)<(?:Int|Long)>|:\s*(?:Int|Long)Array\b|=\s*(?:\w*[lL]istOf|(?:int|long)ArrayOf|arrayOf)\(\s*-?\d+(?:\s*,\s*-?\d+)*\s*\))"));

            var name = Regex.Escape(value);
            return Regex.IsMatch(value, @"^\w+$") && masked.Any(line => Regex.IsMatch(line, $@"\b(?:val|var)\s+{name}\s*=\s*-?\d+L?\s*$|(?<![\w.]){name}\s*:\s*(?:Int|Long)\b(?!\?)")) &&
                   !masked.Any(line => Regex.IsMatch(line, $@"(?<![\w.]){name}\s*:\s*(?:Double|Float)\b|\b(?:val|var)\s+{name}\s*=\s*-?\d+\.\d"));
        }

        for (var index = 0; index < masked.Count; index++)
        {
            if (DividedThenDouble().Match(masked[index]) is not { Success: true } divided) continue;

            var (first, second) = (divided.Groups["first"].Value, divided.Groups["second"].Value);
            if (!IsWhole(first) || !IsWhole(second)) continue;

            var line = source.Lines[index];
            var exact = $"{first}.toDouble() / {second}";
            // A call or another operator that comes straight before or after works on the brackets, which are then kept.
            var alone = !Regex.IsMatch(masked[index][(divided.Index + divided.Length)..], @"^\s*[.*/%]") && !Regex.IsMatch(masked[index][..divided.Index], @"[*/%-]\s*$");
            yield return new LogicFinding(id, index + 1,
                $"`{first} / {second}` divides one whole number by another, which gives a whole number: the fraction is gone before toDouble() makes a Double of it, so 7 / 2 comes out as 3.0",
                LocalFix.ReplaceLine(id, $"Divide as decimals: {exact}",
                    "With the first number made a Double before the division, the division is one of decimals and keeps the fraction.",
                    source.Path, index + 1, line[..divided.Index] + (alone ? exact : $"({exact})") + line[(divided.Index + divided.Length)..]));
        }
    }

    [GeneratedRegex(@"(?<sign>[=!]==)(?=\s*"")|(?<="")(?:\s*)(?<sign>[=!]==)")]
    private static partial Regex SameAsText();

    /// <summary>
    /// Text compared with === or !==, which ask whether two are the very same object. Text that was put together, read or cut out of other
    /// text is another object than the one written in the code, so the answer is false for the same letters.
    /// </summary>
    private static IEnumerable<LogicFinding> TextIdentity(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            // A program made into JavaScript, which jsTypeOf is for, has text that === compares by its letters.
            if (SameAsText().Match(masked[index]) is not { Success: true } found || masked[index].Contains("jsTypeOf", StringComparison.Ordinal)) continue;

            var sign = found.Groups["sign"];
            var right = sign.Value == "===" ? "==" : "!=";
            var line = source.Lines[index];
            yield return new LogicFinding(id, index + 1,
                $"`{sign.Value}` asks whether the two are the very same object, not whether they hold the same letters - and text that was read or put together is another object than the text written here",
                LocalFix.ReplaceLine(id, $"Compare the letters with {right}",
                    $"{right} compares what the two texts say, whatever objects they are.", source.Path, index + 1, line[..sign.Index] + right + line[(sign.Index + sign.Length)..]));
        }
    }

    /// <summary><c>.split("\\s+")</c> or <c>.replace("[0-9]+", "")</c>: a text that only makes sense as a regular expression.</summary>
    [GeneratedRegex(@"\.\s*(?<method>split|replace|replaceFirst)\s*\(\s*(?<text>""(?:[^""\\$]|\\\\.)*"")\s*[,)]")]
    private static partial Regex GivenText();

    [GeneratedRegex(@"\\\\[sdwSDWb]|\[\^?(?:[^\]]*\w-\w[^\]]*|\^[^\]]+)\]|\[[^\]]+\][+*]")]
    private static partial Regex ReadsAsARegex();

    /// <summary>
    /// A regular expression given as plain text to split or replace. In Kotlin these look for the text as it is written, letter for letter,
    /// so "\\s+" is never found; a Regex is what they need to read it as one.
    /// </summary>
    private static IEnumerable<LogicFinding> RegexAsText(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            var line = source.Lines[index];
            foreach (Match call in GivenText().Matches(line))
            {
                var text = call.Groups["text"];
                if (!ReadsAsARegex().IsMatch(text.Value) || masked[index][call.Groups["method"].Index] != call.Groups["method"].Value[0]) continue;

                var method = call.Groups["method"].Value;
                yield return new LogicFinding(id, index + 1,
                    $"`{method}` looks for this text as it is written, letter for letter. {text.Value} is a regular expression, and those characters are not in the text one after another, so nothing is found",
                    LocalFix.ReplaceLine(id, $"Give it a Regex: Regex({text.Value})",
                        $"Given a Regex, `{method}` reads the pattern and finds what it describes.",
                        source.Path, index + 1, line[..text.Index] + $"Regex({text.Value})" + line[(text.Index + text.Length)..]));
                break;
            }
        }
    }

    [GeneratedRegex(@"(?<![\w.])(?<maker>Array|List|MutableList)\s*(?:<[^()]*>)?\s*\((?<count>[^()]*)\)\s*\{\s*(?<row>[A-Za-z_]\w*)\s*\}")]
    private static partial Regex FilledWithAName();

    /// <summary>
    /// MutableList(3) { row }, where row is one list or array made before it: each place holds that same one, so changing one row changes
    /// them all. The change makes a copy for each place.
    /// </summary>
    private static IEnumerable<LogicFinding> RowsShared(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var index = 0; index < masked.Count; index++)
        {
            foreach (Match filled in FilledWithAName().Matches(masked[index]))
            {
                var row = filled.Groups["row"].Value;
                var made = Enumerable.Range(0, index).Select(at => Regex.Match(masked[at], $@"\b(?:val|var)\s+{row}\s*(?::[^=]+)?=\s*(?<kind>mutableListOf|arrayListOf|MutableList|arrayOf|\w+ArrayOf|\w*Array)\s*[<(]"))
                    .LastOrDefault(match => match.Success);
                if (made is null) continue;

                var copy = made.Groups["kind"].Value.Contains("List", StringComparison.Ordinal) ? $"{row}.toMutableList()" : $"{row}.copyOf()";
                var line = source.Lines[index];
                var name = filled.Groups["row"];
                yield return new LogicFinding(id, index + 1,
                    $"Each place is given `{row}`, and `{row}` is one {(copy.EndsWith("copyOf()", StringComparison.Ordinal) ? "array" : "list")}, so every row is that same one: a change to one row shows in all of them",
                    LocalFix.ReplaceLine(id, $"Make each row its own: {copy}",
                        "What stands in { } is worked out once for each place, so a copy made there is a new one each time.",
                        source.Path, index + 1, line[..name.Index] + copy + line[(name.Index + name.Length)..]));
            }
        }
    }

    /// <summary>for (digit in "123") or for (c in number.toString()), whose name is each character in turn.</summary>
    [GeneratedRegex(@"\bfor\s*\(\s*(?<character>[A-Za-z_]\w*)\s+in\s+(?:""[^""]*""|[\w.]+\.toString\s*\(\s*\)|(?<text>[A-Za-z_]\w*))\s*\)")]
    private static partial Regex ForEachCharacter();

    /// <summary>
    /// total += digit.code in a loop over the characters of a text: code is the number the character is stored as, 53 for '5'. Said only
    /// when it is added up, and nothing on the line takes '0' away or turns it back into a character.
    /// </summary>
    private static IEnumerable<LogicFinding> CharAsNumber(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var texts = NamesIn(masked, MadeAsText());
        var digits = NamesIn(source.Lines, GivenDigits());
        for (var index = 0; index < masked.Count; index++)
        {
            if (ForEachCharacter().Match(masked[index]) is not { Success: true } loop) continue;

            // A name gone through is text when a quote or a String is seen where it was made.
            if (loop.Groups["text"] is { Success: true, Value: var text } && !texts.Value.Contains(text)) continue;

            // Text whose characters are digits: written as digits, made from a number, or named for them.
            var written = source.Lines[index][loop.Index..(loop.Index + loop.Length)];
            var ofDigits = Regex.IsMatch(written, @"""\d+""|toString") ||
                           loop.Groups["text"].Success && (Regex.IsMatch(loop.Groups["text"].Value + loop.Groups["character"].Value, "digit|number", RegexOptions.IgnoreCase) ||
                                                           digits.Value.Contains(loop.Groups["text"].Value));
            if (!ofDigits) continue;

            var end = Brackets.BlockEnd(masked, index) ?? Math.Min(index + 1, masked.Count - 1);
            var character = loop.Groups["character"].Value;
            for (var at = index; at <= end; at++)
            {
                var added = Regex.Match(masked[at], $@"\+=\s*(?<code>{character}\.(?:code|toInt\(\)))\s*(?:\}}\s*)?$");
                if (!added.Success) continue;

                var line = source.Lines[at];
                var code = added.Groups["code"];
                yield return new LogicFinding(id, at + 1,
                    $"`{code.Value}` is the number the character is stored as, not the digit it shows: for '5' it is 53, so the total comes out far too big",
                    LocalFix.ReplaceLine(id, $"Take the digit's value: {character}.digitToInt()",
                        "digitToInt gives the number a digit stands for: 5 for '5'.",
                        source.Path, at + 1, line[..code.Index] + $"{character}.digitToInt()" + line[(code.Index + code.Length)..]));
                break;
            }
        }
    }

    /// <summary>A name compared exactly with a decimal: <c>total == 0.3</c>, <c>total != 0.3</c>.</summary>
    [GeneratedRegex(@"(?<![\w.])(?<name>[A-Za-z_]\w*)\s*(?<sign>==|!=)\s*(?<value>\d*\.\d*[1-9]\d*)(?![\w.])")]
    private static partial Regex DecimalCompared();

    /// <summary>A Double that was worked out, compared exactly with a decimal: 0.1 + 0.2 == 0.3 is false.</summary>
    private static IEnumerable<LogicFinding> FloatEquality(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        var decimals = masked.SelectMany(line => Regex.Matches(line, @"\b(?:val|var)\s+(?<name>[A-Za-z_]\w*)\s*(?::\s*Double\s*)?=\s*[^=\n]*\d\.\d|(?<![\w.])(?<name>[A-Za-z_]\w*)\s*:\s*Double\b"))
            .Select(match => match.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        if (decimals.Count == 0) yield break;

        for (var index = 0; index < masked.Count; index++)
        {
            if (DecimalCompared().Match(masked[index]) is not { Success: true } compared || !decimals.Contains(compared.Groups["name"].Value)) continue;

            var (name, value) = (compared.Groups["name"].Value, compared.Groups["value"].Value);
            var close = $"kotlin.math.abs({name} - {value}) {(compared.Groups["sign"].Value == "==" ? "<" : ">=")} 1e-9";
            var line = source.Lines[index];
            yield return new LogicFinding(id, index + 1,
                $"`{name}` is a decimal number compared exactly with {value}, and decimal arithmetic is rarely exact - 0.1 + 0.2 is 0.30000000000000004",
                LocalFix.ReplaceLine(id, $"Compare within a small tolerance: {close}",
                    "Most decimals cannot be held exactly, so a sum lands a tiny amount away from the value expected. Asking whether the difference is tiny compares them as meant.",
                    source.Path, index + 1, line[..compared.Index] + close + line[(compared.Index + compared.Length)..]));
        }
    }
}
