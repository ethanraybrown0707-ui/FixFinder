using System.Text.RegularExpressions;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;

namespace FixFinder.Core.Logic;

/// <summary>
/// The item matching a position from the other end, written word[len(word) - i] in a loop whose i starts at 0. Positions run
/// from 0 to one less than the length, so on the first pass it asks for the position the length itself names - one past the
/// end - and every pass after is one out: a palindrome check finds "level" is not one. Python, C#, Java, Go, Rust and Dart
/// stop with an index error; C reads the 0 that ends the text; JavaScript, Ruby, PHP, PowerShell and Perl carry on with
/// nothing there. The change counts from the other end with len(word) - 1 - i.
/// </summary>
/// <remarks>
/// Lua and Fortran count positions from 1, and there the same words are a different slip: with i from 1, #word - i is the one
/// before the last on the first pass, and 0 - before the first - once i reaches the length. Lua carries on with nothing there:
/// word:sub(0, 0) is "", so "hello" turned round comes out "lleh", and values[0] is nil. Fortran built as Axiom builds it
/// stops at values(0) - "Index '0' of dimension 1 of array 'values' below lower bound of 1" - and turns "hello" round as
/// "lleh " without stopping. Said there only when the loop counts from 1 and either runs to the length or sets the item at i
/// beside the one at length - i on the same line, and the list is not seen to start anywhere but 1. The change counts from
/// the other end with #word - i + 1.
/// </remarks>
public static partial class MirrorIndexPatterns
{
    // Set before All, which reads them: static fields are given their values in the order they are written.
    private static readonly CountedFromOne Lua = new(
        FromTheOtherEnd: [LuaItemFromTheOtherEnd(), LuaLetterFromTheOtherEnd(), LuaTextLetterFromTheOtherEnd()],
        TakesMoreThanOne: item => item.Groups["call"].Value == "sub" && !item.Groups["second"].Success,
        LengthOf: @"#\s*{items}(?![\w.:\[])|string\.len\(\s*{items}\s*\)|{items}:len\(\)",
        ItemAtIndex: @"(?<![\w.:]){items}\s*\[\s*{index}\s*\]|(?<![\w.:]){items}:(?:sub\(\s*{index}\s*,\s*{index}\s*\)|byte\(\s*{index}\s*\))|string\.(?:sub\(\s*{items}\s*,\s*{index}\s*,\s*{index}\s*\)|byte\(\s*{items}\s*,\s*{index}\s*\))",
        LoopsFromOne:
        [
            @"(?<![\w.:])for\s+{index}\s*=\s*1\s*,\s*(?<last>(?:[^,()]|\([^()]*\))+?)\s*(?:,\s*(?<step>[^,]+?)\s*)?\bdo\b",
            @"(?<![\w.:])for\s+{index}\s*,\s*[A-Za-z_]\w*\s+in\s+ipairs\s*\(\s*(?<list>[A-Za-z_]\w*)\s*\)",
        ],
        StartsElsewhere: @"(?<![\w.:]){items}\s*\[\s*0\s*\]|(?<![\w.:]){items}\s*=\s*\{.*\[\s*0\s*\]\s*=",
        Options: RegexOptions.None);

    private static readonly CountedFromOne Fortran = new(
        FromTheOtherEnd: [FortranItemFromTheOtherEnd()],
        TakesMoreThanOne: _ => false,
        LengthOf: @"(?:len|len_trim|size)\s*\(\s*{items}\s*(?:,\s*(?:dim\s*=\s*)?1\s*)?\)",
        ItemAtIndex: @"(?<![\w%]){items}\s*\(\s*{index}\s*(?::\s*{index}\s*)?\)",
        LoopsFromOne:
        [
            @"(?<![\w%])do\s+(?:\d+\s*,?\s*)?{index}\s*=\s*1\s*,\s*(?<last>(?:[^,()]|\([^()]*\))+?)\s*(?:,\s*(?<step>.+?)\s*)?$",
            @"(?<![\w%])(?:do\s+concurrent|forall)\s*\(\s*{index}\s*=\s*1\s*:\s*(?<last>(?:[^:,()]|\([^()]*\))+?)\s*(?::\s*(?<step>[^,)]+?)\s*)?[,)]",
        ],
        StartsElsewhere: @"(?<![\w%])(?:integer|real|logical|character|complex|precision|type\s*\([^)]*\)|allocate)\b.*(?<![\w%]){items}\s*\(\s*(?!1\s*:)[^():,]+:" +
            @"|dimension\s*\(\s*(?!1\s*:)[^():,]+:.*::.*(?<![\w%]){items}(?!\w)",
        Options: RegexOptions.IgnoreCase);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Mirror("logic-mirror-index", CodePattern.Files(".c", ".cpp", ".cc", ".cxx", ".c++", ".java", ".cs", ".js", ".mjs", ".cjs"), Syntax.CLike),
        Mirror("logic-python-mirror-index", CodePattern.Files(".py", ".pyw"), Syntax.Python),
        Mirror("logic-go-mirror-index", CodePattern.Files(".go"), Syntax.CLike),
        Mirror("logic-rust-mirror-index", CodePattern.Files(".rs"), Syntax.CLike),
        Mirror("logic-ruby-mirror-index", CodePattern.Files(".rb"), Syntax.Python),
        Mirror("logic-php-mirror-index", CodePattern.Files(".php"), Syntax.CLike),
        Mirror("logic-perl-mirror-index", CodePattern.Files(".pl", ".pm"), Syntax.Perl),
        Mirror("logic-dart-mirror-index", CodePattern.Files(".dart"), Syntax.CLike),
        Mirror("logic-powershell-mirror-index", CodePattern.Files(".ps1"), Syntax.Python),
        Mirror("logic-fsharp-mirror-index", CodePattern.Files(".fsx", ".fs"), Syntax.FSharp),
        Mirror("logic-scala-mirror-index", CodePattern.Files(".scala", ".sc"), Syntax.Scala),
        Mirror("logic-kotlin-mirror-index", CodePattern.Files(".kt"), Syntax.Kotlin),
        Mirror("logic-swift-mirror-index", CodePattern.Files(".swift"), Syntax.Swift),
        Mirror("logic-elixir-mirror-index", CodePattern.Files(".exs", ".ex"), Syntax.Python),
        MirrorFromOne("logic-lua-mirror-index", CodePattern.Files(".lua"), Syntax.Lua, Lua),
        MirrorFromOne("logic-fortran-mirror-index", CodePattern.Files(".f90", ".f95", ".f03", ".f08", ".f"), Syntax.Fortran, Fortran),
    ];

    private static CodePattern Mirror(string id, IReadOnlySet<string> files, Syntax syntax) =>
        new(id, files, syntax, MirrorIndex, Severity.Warning, Confidence.Likely);

    private static CodePattern MirrorFromOne(string id, IReadOnlySet<string> files, Syntax syntax, CountedFromOne language) =>
        new(id, files, syntax, (patternId, source, masked) => MirrorIndexFromOne(patternId, source, masked, language), Severity.Warning, Confidence.Likely);

    /// <summary>How many lines above the item the loop that gives its position is looked for.</summary>
    private const int MostLinesToTheLoop = 10;

    /// <summary>
    /// An item taken from the other end: word[len(word) - i], word.charAt(word.length() - i), $word[strlen($word) - $i],
    /// word.[word.Length - i], word(word.length - i) - the length of the same list, or a name that holds it, then - and the position.
    /// </summary>
    [GeneratedRegex(@"(?<![\w$.])(?<items>\$?[A-Za-z_]\w*)(?:\.?\[|\(|\.charAt\(|\.at\(|\.get\()\s*(?<length>len\(\s*\k<items>\s*\)|\k<items>\.(?:len\(\)|length\(\)|size\(\)|(?:length|size|Length|Count|count(?!\s*\())\b)|(?:strlen|count|length)\(\s*\k<items>\s*\)|(?<lengthName>[A-Za-z_]\w*))\s*-\s*(?<index>\$?[A-Za-z_]\w*)\s*[\])]")]
    private static partial Regex FromTheOtherEnd();

    /// <summary>Perl's substr($word, length($word) - $i, 1) and Elixir's String.at(word, String.length(word) - i).</summary>
    [GeneratedRegex(@"(?:substr|String\.at)\(\s*(?<items>\$?[A-Za-z_]\w*)\s*,\s*(?<length>(?:length|String\.length)\(\s*\k<items>\s*\))\s*-\s*(?<index>\$?[A-Za-z_]\w*)\s*[,)]")]
    private static partial Regex TextFromTheOtherEnd();

    private static IEnumerable<LogicFinding> MirrorIndex(string id, SourceFile source, IReadOnlyList<string> masked)
    {
        for (var lineIndex = 0; lineIndex < masked.Count; lineIndex++)
        {
            var mirrored = FromTheOtherEnd().Matches(masked[lineIndex]).Concat(TextFromTheOtherEnd().Matches(masked[lineIndex])).ToList();

            foreach (var item in mirrored)
            {
                var (items, length, index) = (item.Groups["items"].Value, item.Groups["length"], item.Groups["index"].Value);

                // A name in place of the length has to hold the same list's length: int length = strlen(word);, n = len(word).
                if (item.Groups["lengthName"].Success && !HoldsLengthOf(masked, lineIndex, length.Value, items)) continue;
                if (!CountsFromZero(masked, lineIndex, index)) continue;

                var line = source.Lines[lineIndex];
                var afterLength = length.Index + length.Length;

                yield return new LogicFinding(id, lineIndex + 1,
                    $"`{length.Value} - {index}` is meant to be the position matching `{index}` from the other end of `{items}`, but positions " +
                    $"run from 0 to one less than the length - so on the first pass, when `{index}` is 0, it is `{length.Value}` itself: one past the end",
                    LocalFix.ReplaceLine(id, $"Count from the other end with {length.Value} - 1 - {index}",
                        $"The last position is {length.Value} - 1, so the position matching `{index}` from the other end is {length.Value} - 1 - {index}: " +
                        $"the last when `{index}` is 0, and the first when `{index}` is the last.",
                        source.Path, lineIndex + 1, line[..afterLength] + " - 1" + line[afterLength..]));
                break;
            }
        }
    }

    /// <summary>Whether a name was given the list's length above the line: int length = strlen(word);, n := len(word), my $n = length($word);.</summary>
    private static bool HoldsLengthOf(IReadOnlyList<string> masked, int usedOn, string name, string items)
    {
        var given = $@"(?<![\w$.]){Regex.Escape(name)}\s*(?::=|=)(?!=)\s*(?:\(\w+\)\s*)?(?:len\(\s*{Regex.Escape(items)}\s*\)|{Regex.Escape(items)}\.(?:len\(\)|length\(\)|size\(\)|(?:length|size|Length|Count|count(?!\s*\())\b)|(?:strlen|count|length)\(\s*{Regex.Escape(items)}\s*\))";

        return Enumerable.Range(0, usedOn).Any(lineIndex => Regex.IsMatch(masked[lineIndex], given));
    }

    /// <summary>
    /// Whether the position is a loop's, counted from 0, in a loop that starts above the line: for (int i = 0; ...), for i
    /// in range(len(word)), for i := 0; ..., for i in 0..n, (0...n).each do |i|, for my $i (0 .. ...), for i &lt;- 0 until n,
    /// Enum.all?(0..n, fn i -&gt;).
    /// </summary>
    private static bool CountsFromZero(IReadOnlyList<string> masked, int usedOn, string index)
    {
        var i = Regex.Escape(index);
        var fromZero = $@"(?<![\w$.]){i}\s*(?::=|=)\s*0\s*[;,]|(?<![\w$.]){i}\s+in\s+(?:range\(\s*(?:0\s*,\s*)?[^,)]*\)|0\s*\.\.|0\s+until\b)|(?<![\w$.]){i}\s*(?:\bin\b|<-)\s*[\w.]+\.indices\b|(?<![\w$.]){i}\s*<-\s*0\s+(?:until|to)\b" +
                       $@"|\(\s*0\s*\.{{2,3}}[^)]*\)\.each\s+do\s*\|\s*{i}\s*\||(?:for|foreach)\s+my\s+{i}\s*\(\s*0\s*\.\.|\(\s*0\s*\.\..*fn\s+{i}\s*->";

        return Enumerable.Range(Math.Max(0, usedOn - MostLinesToTheLoop), Math.Min(usedOn + 1, MostLinesToTheLoop + 1))
            .Any(lineIndex => Regex.IsMatch(masked[lineIndex], fromZero));
    }

    /// <summary>
    /// How a language whose positions start at 1 writes what the check reads. The patterns hold {items} for the list or text
    /// and {index} for the position, put in before each is used.
    /// </summary>
    /// <param name="FromTheOtherEnd">Where an item is taken at the length less the position, with the groups items, length, lengthName and index.</param>
    /// <param name="TakesMoreThanOne">Whether a match takes more than one letter - Lua's word:sub(#word - i), the end of the text from there - and is no mirror.</param>
    /// <param name="LengthOf">The list's length, written as the language writes it: #{items}, size({items}).</param>
    /// <param name="ItemAtIndex">The item at the position itself: {items}[{index}], {items}({index}:{index}).</param>
    /// <param name="LoopsFromOne">A loop whose position starts at 1, with the group last for where it stops - or list for the list it goes through - and step for a step it is given.</param>
    /// <param name="StartsElsewhere">A sign the list's positions start somewhere other than 1: {items}[0], a declaration's or allocate's values(0:4).</param>
    /// <param name="Options">IgnoreCase where the language's names are the same in either case.</param>
    private sealed record CountedFromOne(
        IReadOnlyList<Regex> FromTheOtherEnd,
        Func<Match, bool> TakesMoreThanOne,
        string LengthOf,
        string ItemAtIndex,
        IReadOnlyList<string> LoopsFromOne,
        string StartsElsewhere,
        RegexOptions Options);

    /// <summary>Lua's #word, string.len(word) and word:len(), or a name that holds one.</summary>
    private const string LuaLength = @"(?<length>#\s*\k<items>(?![\w.:\[])|string\.len\(\s*\k<items>\s*\)|\k<items>:len\(\)|(?<lengthName>[A-Za-z_]\w*))";

    /// <summary>Fortran's len(word), len_trim(word) and size(values) - or size(values, 1) - or a name that holds one.</summary>
    private const string FortranLength = @"(?<length>(?:len|len_trim|size)\s*\(\s*\k<items>\s*(?:,\s*(?:dim\s*=\s*)?1\s*)?\)|(?<lengthName>[A-Za-z_]\w*))";

    /// <summary>Lua's values[#values - i].</summary>
    [GeneratedRegex(@"(?<![\w.:])(?<items>[A-Za-z_]\w*)\s*\[\s*" + LuaLength + @"\s*-\s*(?<index>[A-Za-z_]\w*)\s*\]")]
    private static partial Regex LuaItemFromTheOtherEnd();

    /// <summary>Lua's word:sub(#word - i, #word - i) and word:byte(#word - i).</summary>
    [GeneratedRegex(@"(?<![\w.:])(?<items>[A-Za-z_]\w*):(?<call>sub|byte)\(\s*" + LuaLength + @"\s*-\s*(?<index>[A-Za-z_]\w*)\s*(?<second>,\s*\k<length>\s*-\s*\k<index>\s*)?\)")]
    private static partial Regex LuaLetterFromTheOtherEnd();

    /// <summary>Lua's string.sub(word, #word - i, #word - i) and string.byte(word, #word - i).</summary>
    [GeneratedRegex(@"(?<![\w.:])string\.(?<call>sub|byte)\(\s*(?<items>[A-Za-z_]\w*)\s*,\s*" + LuaLength + @"\s*-\s*(?<index>[A-Za-z_]\w*)\s*(?<second>,\s*\k<length>\s*-\s*\k<index>\s*)?\)")]
    private static partial Regex LuaTextLetterFromTheOtherEnd();

    /// <summary>Fortran's values(size(values) - i) and word(len(word) - i:len(word) - i), in either case.</summary>
    [GeneratedRegex(@"(?<![\w%])(?<items>[A-Za-z_]\w*)\s*\(\s*" + FortranLength + @"\s*-\s*(?<index>[A-Za-z_]\w*)\s*(?<second>:\s*\k<length>\s*-\s*\k<index>\s*)?\)", RegexOptions.IgnoreCase)]
    private static partial Regex FortranItemFromTheOtherEnd();

    private static IEnumerable<LogicFinding> MirrorIndexFromOne(string id, SourceFile source, IReadOnlyList<string> masked, CountedFromOne language)
    {
        for (var lineIndex = 0; lineIndex < masked.Count; lineIndex++)
        {
            var mirrored = language.FromTheOtherEnd.SelectMany(taken => taken.Matches(masked[lineIndex])).OrderBy(item => item.Index).ToList();

            foreach (var item in mirrored)
            {
                var (items, length, index) = (item.Groups["items"].Value, item.Groups["length"].Value, item.Groups["index"].Value);
                if (language.TakesMoreThanOne(item)) continue;

                // A name in place of the length has to hold the same list's length: local n = #word, n = size(values).
                if (item.Groups["lengthName"].Success && !NameHoldsLengthFromOne(masked, lineIndex, length, items, language)) continue;
                if (StartsSomewhereElse(masked, items, language)) continue;
                if (LoopFromOne(masked, lineIndex, index, items, language) is not { } loop) continue;

                // A loop that stops short of the length never reads position 0; there the item must be set beside the one at the position itself.
                var besideItsMatch = Regex.IsMatch(masked[lineIndex], Filled(language.ItemAtIndex, items, index), language.Options);
                if (!loop.ReachesTheLength && !besideItsMatch) continue;

                var told = $"`{length} - {index}` is meant to be the position matching `{index}` from the other end of `{items}`, but positions run " +
                           $"from 1 to the length - so on the first pass, when `{index}` is 1, it is the one before the last, and every pass after is one short";
                if (loop.ReachesTheLength) told += $": when `{index}` reaches the length it is 0, before the first";

                yield return new LogicFinding(id, lineIndex + 1, told,
                    LocalFix.ReplaceLine(id, $"Count from the other end with {length} - {index} + 1",
                        $"The last position is {length}, so the position matching `{index}` from the other end is {length} - {index} + 1: " +
                        $"the last when `{index}` is 1, and the first when `{index}` is the length.",
                        source.Path, lineIndex + 1, WithOneAdded(source.Lines[lineIndex], masked[lineIndex], item, length, index, language.Options)));
                break;
            }
        }
    }

    /// <summary>The pattern with the list and the position put in, each matched as written.</summary>
    private static string Filled(string pattern, string items, string index) =>
        pattern.Replace("{items}", Regex.Escape(items)).Replace("{index}", Regex.Escape(index) + @"(?![\w$%])");

    /// <summary>Whether a name was given the list's length above the line: local n = #word, n = size(values).</summary>
    private static bool NameHoldsLengthFromOne(IReadOnlyList<string> masked, int usedOn, string name, string items, CountedFromOne language)
    {
        var given = $@"(?<![\w.:%]){Regex.Escape(name)}\s*=(?!=)\s*(?:{Filled(language.LengthOf, items, "")})";

        return Enumerable.Range(0, usedOn).Any(lineIndex => Regex.IsMatch(masked[lineIndex], given, language.Options));
    }

    /// <summary>Whether the list is seen to have a position 0, or a declaration starting it anywhere but 1.</summary>
    private static bool StartsSomewhereElse(IReadOnlyList<string> masked, string items, CountedFromOne language) =>
        masked.Any(line => Regex.IsMatch(line, Filled(language.StartsElsewhere, items, ""), language.Options));

    /// <summary>The loop the position comes from, counted from 1, and whether it runs to the list's length.</summary>
    private sealed record LoopCountedFromOne(bool ReachesTheLength);

    /// <summary>
    /// The nearest loop above the line, or on it, whose position starts at 1: for i = 1, #word do, for i, v in ipairs(values) do,
    /// do i = 1, len(word), do concurrent (i = 1:n). It runs to the length when it stops at the list's length, with no step of
    /// its own, or goes through the list itself with ipairs.
    /// </summary>
    private static LoopCountedFromOne? LoopFromOne(IReadOnlyList<string> masked, int usedOn, string index, string items, CountedFromOne language)
    {
        for (var lineIndex = usedOn; lineIndex >= Math.Max(0, usedOn - MostLinesToTheLoop); lineIndex--)
        {
            foreach (var loopPattern in language.LoopsFromOne)
            {
                if (Regex.Match(masked[lineIndex], Filled(loopPattern, items, index), language.Options) is not { Success: true } loop) continue;

                if (loop.Groups["list"].Success)
                    return new LoopCountedFromOne(string.Equals(loop.Groups["list"].Value, items, StringComparison.Ordinal));

                var stepsByOne = !loop.Groups["step"].Success || loop.Groups["step"].Value.Trim() == "1";
                var last = loop.Groups["last"].Value.Trim();
                var stopsAtTheLength = Regex.IsMatch(last, $"^(?:{Filled(language.LengthOf, items, "")})$", language.Options)
                                       || (Regex.IsMatch(last, @"^[A-Za-z_]\w*$") && NameHoldsLengthFromOne(masked, lineIndex, last, items, language));
                return new LoopCountedFromOne(stepsByOne && stopsAtTheLength);
            }
        }

        return null;
    }

    /// <summary>The line with + 1 after each length less the position inside the item taken: word:sub(#word - i + 1, #word - i + 1).</summary>
    private static string WithOneAdded(string line, string maskedLine, Match item, string length, string index, RegexOptions options)
    {
        var lengthLessIndex = new Regex($@"{Regex.Escape(length)}\s*-\s*{Regex.Escape(index)}(?![\w$%])", options);
        var places = lengthLessIndex.Matches(maskedLine[..(item.Index + item.Length)], item.Index).Select(place => place.Index + place.Length).ToList();

        var changed = line;
        foreach (var end in places.OrderByDescending(end => end))
            changed = changed[..end] + " + 1" + changed[end..];
        return changed;
    }
}
