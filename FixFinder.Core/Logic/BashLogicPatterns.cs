using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Frontends;
using FixFinder.Core.Checking;
using FixFinder.Core.LocalFixes;
using static FixFinder.Core.Analysis.Frontends.BashScript;

namespace FixFinder.Core.Logic;

/// <summary>
/// Mistakes in Bash scripts that Bash says nothing of, found in the script's own tree. What each does was seen in Bash 5.3, and
/// what a script marked sh does without Bash in dash, the sh of Debian and Ubuntu.
/// </summary>
internal static partial class BashLogicPatterns
{
    private static readonly IReadOnlySet<string> Files = CodePattern.Files(".sh", ".bash");

    /// <summary>A check of a script's tree. One that cannot be read has no tree, and Bash's own check says why.</summary>
    private sealed class TreePattern(string id, Func<Reading, IEnumerable<LogicFinding>> find, Severity severity, Confidence confidence) : ILogicPattern
    {
        public string Id => id;

        public IReadOnlySet<string> Extensions => Files;

        public IEnumerable<LogicFinding> Find(SourceFile source) => BashScript.Of(source) is not { } script ? []
            : find(new Reading(id, script, source)).Select(finding => finding with { Severity = severity, Confidence = confidence });
    }

    /// <summary>One check reading one script.</summary>
    private sealed record Reading(string Id, BashScript Script, SourceFile Source)
    {
        private readonly Lazy<HashSet<string>> _lists = new(() => ListsOf(Script));
        private readonly Lazy<HashSet<string>> _numbers = new(() => NumbersOf(Script));

        /// <summary>The variables the script makes lists and never gives one plain value.</summary>
        public HashSet<string> Lists => _lists.Value;

        /// <summary>The variables the script uses as numbers: in arithmetic, or in a question about numbers.</summary>
        public HashSet<string> Numbers => _numbers.Value;

        public IEnumerable<T> Each<T>() where T : BashNode => Script.Everything.OfType<T>();

        public string Written(BashNode part) => Script.Written(part);

        public LogicFinding Found(BashNode at, string message, string? title = null, string? why = null, params (int Start, int End, string Text)[] change) =>
            new(Id, Script.LineOf(at.Start), message, title is null ? null : Script.Changed(Id, title, why ?? message, Source.Path, change));

        public string IndentAt(BashNode part) => CodeText.Indentation(Source.Lines[Script.LineOf(part.Start) - 1]);

        /// <summary>Whether nothing but blanks stands before a part on its line.</summary>
        public bool StartsItsLine(BashNode part) => Script.ColumnOf(part.Start) == IndentAt(part).Length;
    }

    private static ILogicPattern Pattern(string id, Func<Reading, IEnumerable<LogicFinding>> find, Severity severity = Severity.Warning, Confidence confidence = Confidence.Likely) =>
        new TreePattern(id, find, severity, confidence);

    public static IReadOnlyList<ILogicPattern> All { get; } =
    [
        Pattern("logic-bash-greater-makes-file", GreaterMakesAFile, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-numbers-compared-as-text", NumbersComparedAsText, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-lost-in-pipe", LostInAPipe, Severity.Error),
        Pattern("logic-bash-lost-in-brackets", LostInBrackets, Severity.Error),
        Pattern("logic-bash-sum-kept-as-text", SumKeptAsText, Severity.Error),
        Pattern("logic-bash-plus-equals-joins", PlusEqualsJoins, Severity.Error),
        Pattern("logic-bash-range-with-variable", RangeWithAVariable, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-list-first-item", OnlyTheFirstItem, Severity.Error),
        Pattern("logic-bash-length-of-first-item", LengthOfTheFirstItem, Severity.Error),
        Pattern("logic-bash-added-to-first-item", AddedToTheFirstItem, Severity.Error),
        Pattern("logic-bash-list-with-commas", ListWithCommas, Severity.Warning),
        Pattern("logic-bash-test-of-one-word", TestOfOneWord, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-or-one-word", OrOneWord, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-not-empty-unquoted", NotEmptyUnquoted, Severity.Warning),
        Pattern("logic-bash-pattern-in-quotes", PatternInQuotes, Severity.Error),
        Pattern("logic-bash-assigns-in-condition", AssignsInACondition, Severity.Error),
        Pattern("logic-bash-file-written-over", FileWrittenOverEachTime, Severity.Error),
        Pattern("logic-bash-file-emptied-before-read", FileEmptiedBeforeItIsRead, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-status-of-another", StatusOfAnother, Severity.Error),
        Pattern("logic-bash-local-hides-status", LocalHidesTheStatus, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-name-in-single-quotes", NameInSingleQuotes, Severity.Error),
        Pattern("logic-bash-escape-printed", EscapePrinted, Severity.Warning, Confidence.Certain),
        Pattern("logic-bash-answer-returned-not-printed", AnswerReturnedNotPrinted, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-name-not-its-output", NameInPlaceOfItsOutput, Severity.Error),
        Pattern("logic-bash-misspelt-name", MisspeltName, Severity.Error),
        Pattern("logic-bash-name-runs-on", NameRunsOn, Severity.Error),
        Pattern("logic-bash-percent-divided-first", PercentDividedFirst, Severity.Error),
        Pattern("logic-bash-status-too-large", StatusTooLarge, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-removes-from-the-root", RemovesFromTheRoot, Severity.Error),
        Pattern("logic-bash-names-split-at-spaces", NamesSplitAtSpaces, Severity.Warning),
        Pattern("logic-bash-lines-read-as-words", LinesReadAsWords, Severity.Error),
        Pattern("logic-bash-case-never-reached", CaseNeverReached, Severity.Error, Confidence.Certain),
        Pattern("logic-bash-defined-twice", DefinedTwice, Severity.Warning, Confidence.Certain),
        Pattern("logic-bash-needs-bash", NeedsBash, Severity.Warning, Confidence.Certain),
    ];

    // ---- what a script's names hold ----

    private static HashSet<string> ListsOf(BashScript script)
    {
        var lists = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assignment in script.Everything.OfType<BashAssignment>().Where(assignment => assignment.Items is not null)) lists.Add(assignment.Name);
        foreach (var command in script.Everything.OfType<BashSimple>())
        {
            if (command.Named is "mapfile" or "readarray" || command.Named == "read" && command.Words.Any(word => word.Plain is { } option && option.StartsWith('-') && option.EndsWith('a')))
                foreach (var name in GivenBy(command)) lists.Add(name);
        }

        // A name given one value somewhere else is not a list everywhere it is read.
        lists.ExceptWith(script.Everything.OfType<BashAssignment>().Where(assignment => assignment is { Items: null, Item: null, Adds: false, Value: not null }).Select(assignment => assignment.Name));
        lists.ExceptWith(script.Everything.OfType<BashFor>().Select(loop => loop.Name));
        return lists;
    }

    private static readonly HashSet<string> AboutNumbers = new(StringComparer.Ordinal) { "-eq", "-ne", "-lt", "-le", "-gt", "-ge" };

    private static HashSet<string> NumbersOf(BashScript script)
    {
        var numbers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in script.Everything.OfType<BashArithmeticName>()) numbers.Add(name.Name);
        foreach (var word in script.Everything.OfType<BashArithmeticWord>())
            foreach (var parameter in Within(word).OfType<BashParameter>()) numbers.Add(parameter.Name);

        foreach (var command in script.Everything.OfType<BashSimple>().Where(command => command.Named is "[" or "test"))
        {
            for (var index = 2; index + 1 < command.Words.Count; index++)
            {
                if (command.Words[index].Plain is not { } asked || !AboutNumbers.Contains(asked)) continue;
                foreach (var side in new[] { command.Words[index - 1], command.Words[index + 1] })
                    if (OnlyParameter(side) is { } parameter) numbers.Add(parameter.Name);
            }
        }

        foreach (var test in script.Everything.OfType<BashTestTwo>().Where(test => AboutNumbers.Contains(test.Operator)))
            foreach (var side in new[] { test.Left, test.Right })
                if (OnlyParameter(side) is { } parameter) numbers.Add(parameter.Name);
        return numbers;
    }

    /// <summary>The variable a word is, and nothing besides: $mark, ${mark} or "$mark".</summary>
    private static BashParameter? OnlyParameter(BashWord word) => word.Parts switch
    {
        [BashParameter { Asked: BashAsked.Value, Operator: null, Item: null } alone] => alone,
        [BashDoubleQuoted { Parts: [BashParameter { Asked: BashAsked.Value, Operator: null, Item: null } quoted] }] => quoted,
        _ => null,
    };

    [GeneratedRegex(@"^-?\d+$")]
    private static partial Regex WholeNumber();

    /// <summary>A word that is written text alone, as Bash reads it without its quotes; null when anything is put into it.</summary>
    private static string? WrittenText(BashWord word) =>
        word.Parts.All(part => part is BashPlain or BashSingleQuoted { Dollar: false } || part is BashDoubleQuoted both && both.Parts.All(inside => inside is BashPlain))
            ? BashSyntaxParser.WithoutQuotes(word)
            : null;

    private static bool InQuotes(BashWord word) => word.Parts is [BashSingleQuoted { Dollar: false }] or [BashDoubleQuoted];

    private static bool IsWhole(this BashWord word) => WrittenText(word) is { } text && WholeNumber().IsMatch(text);

    /// <summary>The words of a [ ], without its brackets; null for any other command.</summary>
    private static IReadOnlyList<BashWord>? Asked(BashSimple command) =>
        command.Named == "[" && command.Words.Count > 1 && command.Words[^1].Plain == "]" ? [.. command.Words.Skip(1).Take(command.Words.Count - 2)]
        : command.Named == "test" ? [.. command.Words.Skip(1)]
        : null;

    /// <summary>The names a part of the script gives a value, those of functions only made in it left out: what they give is given when they are called.</summary>
    private static IEnumerable<(string Name, BashNode At)> GivenWithin(BashNode part)
    {
        var waiting = new Stack<BashNode>([part]);
        while (waiting.Count > 0)
        {
            var next = waiting.Pop();
            if (next is BashFunction or BashCommandOutput or BashProcessFile or BashGroup { ShellOfItsOwn: true } && !ReferenceEquals(next, part)) continue;
            foreach (var name in GivenBy(next)) yield return (name, next);
            foreach (var inside in Inside(next)) waiting.Push(inside);
        }
    }

    /// <summary>Each place the script reads a variable: by $ or, in arithmetic, by its name.</summary>
    private static IEnumerable<(string Name, BashNode At)> ReadIn(IEnumerable<BashNode> parts)
    {
        foreach (var part in parts)
        {
            if (part is BashParameter { Asked: not BashAsked.NamesStarting } parameter) yield return (parameter.Name, parameter);
            else if (part is BashArithmeticName name) yield return (name.Name, name);
        }
    }

    // ---- questions that do not ask what they seem to ----

    /// <summary>[ $mark > 50 ]: > is where output goes, so this asks only whether $mark is empty, and makes a file named 50.</summary>
    private static IEnumerable<LogicFinding> GreaterMakesAFile(Reading reading)
    {
        foreach (var statement in reading.Each<BashStatement>())
        {
            if (statement.Command is not BashSimple { Named: "[" } test || test.Words[^1].Plain != "]") continue;
            foreach (var redirect in statement.Redirects.Where(redirect => redirect.Operator is ">" or "<" && redirect.Stream is null && redirect.End < test.Words[^1].Start))
            {
                var target = reading.Written(redirect.Target);
                var meant = redirect.Operator == ">" ? "-gt" : "-lt";
                var what = redirect.Operator == ">" ? $"makes an empty file named {target}, and asks nothing about it" : $"reads the file {target}, and asks nothing about it";
                var number = redirect.Target.IsWhole() || OnlyParameter(redirect.Target) is { } name && reading.Numbers.Contains(name.Name);

                yield return number
                    ? reading.Found(redirect,
                        $"Inside [ ], {redirect.Operator} is not a comparison: it {what}. What is left asks only whether {reading.Written(test.Words[1])} is any text at all.",
                        $"Compare the numbers with {meant}",
                        $"[ ] is a command, so {redirect.Operator} in it says where its {(redirect.Operator == ">" ? "output goes" : "input comes from")}, as after any command. {meant} is how it is asked whether one whole number is {(meant == "-gt" ? "more" : "less")} than another.",
                        (redirect.Start, redirect.Start + 1, meant))
                    : reading.Found(redirect,
                        $"Inside [ ], {redirect.Operator} is not a comparison: it {what}. What is left asks only whether {reading.Written(test.Words[1])} is any text at all.");
            }
        }
    }

    /// <summary>[[ $mark > 50 ]]: inside [[ ]], > asks which text comes later in the alphabet, so 100 comes before 50.</summary>
    private static IEnumerable<LogicFinding> NumbersComparedAsText(Reading reading)
    {
        foreach (var test in reading.Each<BashTestTwo>())
        {
            if (test.Operator is not (">" or "<") || !test.Left.IsWhole() && !test.Right.IsWhole()) continue;

            var meant = test.Operator == ">" ? "-gt" : "-lt";
            var between = reading.Script.Text[test.Left.End..test.Right.Start];
            var at = test.Left.End + between.IndexOf(test.Operator, StringComparison.Ordinal);
            yield return reading.Found(test,
                $"`{reading.Written(test)}` compares two texts, letter by letter, not two numbers: 100 comes before 50, as 1 comes before 5.",
                $"Compare the numbers with {meant}",
                $"Inside [[ ]], {test.Operator} asks which text comes {(test.Operator == ">" ? "later" : "earlier")} in the alphabet. {meant} asks which whole number is {(meant == "-gt" ? "more" : "less")}.",
                (at, at + 1, meant));
        }
    }

    [GeneratedRegex(@"(?<![=!<>])(?:==?|!=)(?![=~])")]
    private static partial Regex Equals();

    /// <summary>[ $mark=70 ] and [ false ]: one word, and [ ] with one word asks only whether it is empty.</summary>
    private static IEnumerable<LogicFinding> TestOfOneWord(Reading reading)
    {
        var words = reading.Each<BashSimple>().Select(command => (At: (BashNode)command, Asked: Asked(command))).Where(test => test.Asked is { Count: 1 }).Select(test => (test.At, Word: test.Asked![0]))
            .Concat(reading.Each<BashTestCommand>().SelectMany(command => Within(command.Test).OfType<BashTestWord>().Select(test => (At: (BashNode)command, test.Word))));

        foreach (var (at, word) in words)
        {
            var written = reading.Written(word);
            if (WrittenText(word) is "false" or "0" or "no" && word.Plain is { } answer)
            {
                var whole = at is BashSimple || at is BashTestCommand { Test: BashTestWord };
                yield return whole && answer == "false"
                    ? reading.Found(word, $"This is always true: a [ ] with one word in it asks whether the word is empty, and \"{answer}\" is not.",
                        "Use false without the brackets", "false is a command that always fails, which is what an if or a while takes for no.", (at.Start, at.End, "false"))
                    : reading.Found(word, $"This is always true: a [ ] with one word in it asks whether the word is empty, and \"{answer}\" is not.");
                continue;
            }

            // The = has to be outside quotes, with something on both sides of it.
            if (word.Parts.OfType<BashPlain>().SelectMany(plain => Equals().Matches(plain.Text).Select(equals => (At: plain.Start + equals.Index, equals.Value)))
                    .FirstOrDefault(found => found.At > word.Start && found.At + found.Value.Length < word.End) is not { Value: { } comparison } place) continue;
            if (word.Parts.All(part => part is BashPlain)) continue;

            yield return reading.Found(word,
                $"This is always true: with no spaces round the {comparison}, `{written}` is one word, and a [ ] with one word in it asks only whether the word is empty.",
                $"Put a space on each side of the {comparison}",
                $"Bash tells words apart by the spaces between them, so {comparison} compares two values only when it stands on its own.",
                (place.At, place.At + comparison.Length, $" {comparison} "));
        }
    }

    /// <summary>[ "$answer" = "yes" -o "y" ]: the "y" is a question of its own - is it empty? - and it never is.</summary>
    private static IEnumerable<LogicFinding> OrOneWord(Reading reading)
    {
        foreach (var command in reading.Each<BashSimple>())
        {
            if (Asked(command) is not { Count: > 3 } asked) continue;
            var starts = new List<int> { 0 };
            for (var index = 0; index < asked.Count; index++)
                if (asked[index].Plain == "-o") starts.Add(index + 1);
            if (starts.Count < 2 || asked.Any(word => word.Plain is "-a" or "!" or "(" or "\\(")) continue;

            var first = asked.Take(starts[1] - 1).ToList();
            if (first is not [var compared, { Plain: "=" or "==" or "-eq" } comparison, _]) continue;
            foreach (var start in starts.Skip(1))
            {
                var next = starts.FirstOrDefault(other => other > start, asked.Count + 1) - 1;
                if (next - start != 1 || WrittenText(asked[start]) is not { Length: > 0 }) continue;
                yield return AlwaysTrue(asked[start], "-o", compared, comparison);
            }
        }

        foreach (var either in reading.Each<BashTestBoth>().Where(both => !both.And))
        {
            if (either is not { Left: BashTestTwo { Operator: "=" or "==" or "-eq" } compared, Right: BashTestWord { Word: var alone } } || WrittenText(alone) is not { Length: > 0 }) continue;
            yield return reading.Found(alone,
                $"This is always true: after ||, {reading.Written(alone)} is a question of its own, whether it is empty, and it is not.",
                $"Compare {reading.Written(compared.Left)} with {reading.Written(alone)} too",
                "Each side of || is a whole question. What the first compared is not carried over to the second.",
                (alone.Start, alone.End, $"{reading.Written(compared.Left)} {compared.Operator} {reading.Written(alone)}"));
        }

        yield break;

        LogicFinding AlwaysTrue(BashWord alone, string joined, BashWord compared, BashWord comparison) => reading.Found(alone,
            $"This is always true: after {joined}, {reading.Written(alone)} is a question of its own, whether it is empty, and it is not.",
            $"Compare {reading.Written(compared)} with {reading.Written(alone)} too",
            $"Each side of {joined} is a whole question. What the first compared is not carried over to the second.",
            (alone.Start, alone.End, $"{reading.Written(compared)} {reading.Written(comparison)} {reading.Written(alone)}"));
    }

    /// <summary>[ -n $name ]: with name empty there is no word there at all, and [ -n ] asks whether "-n" is empty.</summary>
    private static IEnumerable<LogicFinding> NotEmptyUnquoted(Reading reading)
    {
        foreach (var command in reading.Each<BashSimple>())
        {
            if (Asked(command) is not { } asked) continue;
            for (var index = 0; index + 1 < asked.Count; index++)
            {
                if (asked[index].Plain != "-n" || asked[index + 1].Parts is not [BashParameter or BashCommandOutput]) continue;
                if (index > 0 && asked[index - 1].Plain is not ("!" or "-a" or "-o")) continue;

                // Only the last question of a [ ] is left with one word when the value is empty.
                if (index + 2 < asked.Count) continue;

                var value = reading.Written(asked[index + 1]);
                yield return reading.Found(asked[index],
                    $"This is true even when {value} is empty: outside quotes an empty value is no word at all, and what is left, [ -n ], asks whether the text \"-n\" is empty.",
                    $"Put {value} in quotes",
                    "In double quotes a value is always one word, so an empty one is still there to be asked about.",
                    (asked[index + 1].Start, asked[index + 1].End, $"\"{value}\""));
            }
        }
    }

    [GeneratedRegex(@"[\^$\[\]*+?(){}|\\]")]
    private static partial Regex MeansMoreInAPattern();

    /// <summary>A star at the start, as in *.txt, or straight after a letter or digit, as in A*: 'lts/*' can be a name with a star in it.</summary>
    [GeneratedRegex(@"^\*.*\w|\w\*")]
    private static partial Regex StarForOtherText();

    /// <summary>[[ $mark =~ "^[0-9]+$" ]], [[ $file == "*.txt" ]] and "*.txt") : in quotes, a pattern is only the characters it is written with.</summary>
    private static IEnumerable<LogicFinding> PatternInQuotes(Reading reading)
    {
        foreach (var test in reading.Each<BashTestTwo>())
        {
            if (!InQuotes(test.Right) || WrittenText(test.Right) is not { Length: > 1 } pattern) continue;
            var matched = test.Operator == "=~";
            if (matched ? !MeansMoreInAPattern().IsMatch(pattern) : test.Operator is not ("=" or "==" or "!=") || !IsAPatternOfNames(pattern)) continue;

            yield return InQuotesFinding(test.Right, pattern, matched ? "=~" : test.Operator);
        }

        foreach (var pattern in reading.Each<BashChoice>().SelectMany(choice => choice.Patterns).Where(InQuotes))
        {
            if (WrittenText(pattern) is not { Length: > 1 } text || !IsAPatternOfNames(text)) continue;
            yield return InQuotesFinding(pattern, text, "case");
        }

        yield break;

        // A text the script also gives a variable, or prints, is one it means with the star in it.
        bool IsAPatternOfNames(string text) => StarForOtherText().IsMatch(text) &&
            !reading.Each<BashAssignment>().Any(assignment => assignment.Value is { } value && WrittenText(value) == text) &&
            !reading.Each<BashSimple>().Any(command => Asked(command) is null && command.Words.Any(word => WrittenText(word) == text));

        LogicFinding InQuotesFinding(BashWord written, string pattern, string where)
        {
            var message = $"In quotes, {pattern} is only those characters, and no pattern: " +
                          (where == "=~" ? "the text has to hold them exactly as they are written." : "the text has to be exactly that, with a star in it.");
            var plain = pattern.IndexOfAny([' ', '\t', ';', '&', '<', '>', '"', '\'', '`', '#']) < 0;
            return plain
                ? reading.Found(written, message, "Take the quotes off the pattern", "What is in quotes means itself to Bash, character by character. A pattern is written without them.",
                    (written.Start, written.End, pattern))
                : reading.Found(written, message);
        }
    }

    /// <summary>if (( mark = 0 )): = gives mark the value, and the answer is that value - the same whatever mark held.</summary>
    private static IEnumerable<LogicFinding> AssignsInACondition(Reading reading)
    {
        var asked = reading.Each<BashBranch>().SelectMany(branch => branch.Test).Concat(reading.Each<BashWhile>().SelectMany(loop => loop.Test));
        foreach (var command in asked.Select(statement => statement.Command).OfType<BashArithmeticCommand>())
        {
            if (command.Value is not BashArithmeticAssign { Operator: "=", Value: BashNumber number } assign) continue;

            var between = reading.Script.Text[assign.Target.End..assign.Value.Start];
            var at = assign.Target.End + between.IndexOf('=');
            var always = number.Text.All(digit => digit == '0') ? "always false" : "always true";
            yield return reading.Found(command,
                $"= gives {reading.Written(assign.Target)} the value {number.Text} here, and does not compare it, so this is {always}.",
                "Compare with ==",
                "In (( )), = stores a value and == asks whether two numbers are the same.",
                (at, at + 1, "=="));
        }
    }

    // ---- values that never arrive ----

    /// <summary>cat marks.txt | while read ...: each side of a | runs in a shell of its own, and what it gives a variable goes when that ends.</summary>
    private static IEnumerable<LogicFinding> LostInAPipe(Reading reading)
    {
        if (reading.Each<BashSimple>().Any(command => command.Named == "shopt" && command.Words.Any(word => word.Plain == "lastpipe"))) yield break;

        foreach (var statement in reading.Each<BashStatement>())
        {
            if (statement.Command is not BashPipeline pipeline) continue;
            foreach (var part in pipeline.Commands)
            {
                if (part.Command is not (BashWhile or BashFor or BashCountedFor or BashIf or BashGroup or BashSimple { Named: "read" or "mapfile" or "readarray" })) continue;
                if (FirstReadAfter(reading, part, statement) is not var (name, given, read)) continue;

                var message = $"{name} is given its value here in a part of a |, which Bash runs in a shell of its own, so line {reading.Script.LineOf(read.Start)} reads what it was before.";
                if (ReferenceEquals(part, pipeline.Commands[^1]) && pipeline.Commands is [{ Command: BashSimple { Assignments: [] } feeding, Redirects: [], Negated: false }, { Command: BashWhile, Redirects: [], Negated: false }] &&
                    !reading.Script.Text[pipeline.Start..part.Start].Contains('\n'))
                {
                    var feeds = feeding is { Named: "cat", Words: [_, var file] } ? reading.Written(file) : $"<({reading.Written(feeding)})";
                    yield return reading.Found(given, message, $"Read from {(feeds.StartsWith('<') ? "the command" : "the file")} after done, with no |",
                        "A loop that is not part of a | runs in the script's own shell, so what it gives a variable stays. What it reads is given after done, with <.",
                        (pipeline.Start, part.Start, ""), (part.End, part.End, $" < {feeds}"));
                }
                else
                {
                    yield return reading.Found(given, message);
                }

                break;
            }
        }
    }

    /// <summary>( total=5 ) and then $total: what ( ) runs is in a shell of its own.</summary>
    private static IEnumerable<LogicFinding> LostInBrackets(Reading reading)
    {
        foreach (var statement in reading.Each<BashStatement>())
        {
            if (statement.Command is not BashGroup { ShellOfItsOwn: true } group || FirstReadAfter(reading, group, statement) is not var (name, given, read)) continue;

            // Brackets are also how a script keeps its own value from being changed: only a name given nothing anywhere else is a mistake.
            if (reading.Each<BashNode>().Any(other => (other.Start < group.Start || other.End > group.End) && GivenBy(other).Contains(name))) continue;

            yield return reading.Found(given,
                $"{name} is given its value inside ( ), which Bash runs in a shell of its own, so it has none by line {reading.Script.LineOf(read.Start)}, which reads it.",
                "Use { } for the group",
                "{ } runs its commands in the script's own shell, so what they give a variable stays. The last command in it needs a ; or a new line before the }.",
                (group.Start, group.Start + 1, reading.Script.Text[group.Start + 1] is ' ' or '\n' or '\t' ? "{" : "{ "),
                (group.End - 1, group.End, reading.Script.Text[..(group.End - 1)].TrimEnd(' ', '\t').EndsWith('\n') ? "}" : reading.Script.Text[..(group.End - 1)].TrimEnd().EndsWith(';') ? " }" : "; }"));
        }
    }

    /// <summary>The first variable a part run in a shell of its own gives a value, that is read after the statement before it is given another.</summary>
    private static (string Name, BashNode Given, BashNode Read)? FirstReadAfter(Reading reading, BashNode part, BashStatement statement)
    {
        var scope = reading.Each<BashFunction>().LastOrDefault(function => function.Start < statement.Start && function.End >= statement.End);
        var after = (scope is null ? reading.Script.Everything : [.. Within(scope)])
            .Where(node => node.Start >= statement.End && (scope is not null || !reading.Each<BashFunction>().Any(function => node.Start >= function.Start && node.End <= function.End)))
            .ToList();
        var reads = ReadIn(after).ToList();

        foreach (var (name, given) in GivenWithin(part).DistinctBy(entry => entry.Name))
        {
            if (name is "IFS" or "REPLY" or "OPTARG" or "OPTIND" || reads.Where(read => read.Name == name).Select(read => read.At).FirstOrDefault() is not { } first) continue;
            var givenAgain = after.Where(node => GivenBy(node).Contains(name)).Select(node => node is BashAssignment ? node.End : node.Start).DefaultIfEmpty(int.MaxValue).Min();
            if (first.Start < givenAgain) return (name, given, first);
        }

        return null;
    }

    /// <summary>A function that hands its answer back with return, called with $( ), which takes what it prints: nothing.</summary>
    private static IEnumerable<LogicFinding> AnswerReturnedNotPrinted(Reading reading)
    {
        var told = new HashSet<string>(StringComparer.Ordinal);
        foreach (var output in reading.Each<BashCommandOutput>())
        {
            if (output.Body is not [{ Command: BashSimple { Named: { } called }, Redirects: [] }] || !reading.Script.Functions.TryGetValue(called, out var function) || told.Contains(called)) continue;

            var inside = Within(function.Body).ToList();
            if (inside.OfType<BashSimple>().Any(command => command.Words.Count > 0 && !PrintsNothing(command)) || inside.Any(node => node is BashPrefixed or BashProcessFile)) continue;
            if (inside.OfType<BashSimple>().LastOrDefault(command => command.Named == "return" && command.Words is [_, var answer] && !answer.IsWhole()) is not { } returned) continue;

            told.Add(called);
            var body = function.Body.Command is BashGroup group ? group.Body : [];
            var isLast = body.Count > 0 && ReferenceEquals(body[^1].Command, returned);
            var message = $"$({reading.Written(output.Body[0])}) on line {reading.Script.LineOf(output.Start)} is always empty: {called} prints nothing. return gives back only whether a function succeeded, as a number from 0 to 255 in $?.";
            yield return isLast
                ? reading.Found(returned, message, $"Print the answer with echo", "$( ) takes what a command prints. return says only whether it succeeded.",
                    (returned.Words[0].Start, returned.Words[0].End, "echo"))
                : reading.Found(returned, message);
        }
    }

    /// <summary>result=greet, where greet is a function: result is the word greet, and nothing was called.</summary>
    private static IEnumerable<LogicFinding> NameInPlaceOfItsOutput(Reading reading)
    {
        foreach (var assignment in reading.Each<BashAssignment>())
        {
            if (assignment is not { Adds: false, Items: null, Value.Plain: { } name } || !reading.Script.Functions.ContainsKey(name) || name == assignment.Name) continue;

            // A name kept to be called later, or compared with one, is meant as a name.
            if (reading.Each<BashSimple>().Any(command => command.Words.Count > 0 && Within(command.Words[0]).OfType<BashParameter>().Any(called => called.Name == assignment.Name))) continue;
            if (reading.Each<BashWord>().Any(word => !ReferenceEquals(word, assignment.Value) && word.Plain == name && !reading.Each<BashSimple>().Any(command => command.Words.Count > 0 && ReferenceEquals(command.Words[0], word)))) continue;

            yield return reading.Found(assignment,
                $"{assignment.Name} is the word {name} here, and not what the function {name} prints: nothing on this line calls it.",
                $"Take what it prints, with $({name})",
                "$( ) runs what is in it, and puts what that prints in its place.",
                (assignment.Value.Start, assignment.Value.End, $"$({name})"));
        }
    }

    private static readonly HashSet<string> Silent = new(StringComparer.Ordinal)
    {
        ":", "[", "test", "true", "false", "return", "local", "declare", "typeset", "readonly", "export", "let", "shift", "break", "continue", "read", "unset", "set",
    };

    /// <summary>Whether a command is one that prints nothing. One the script makes, or one named by a value, is not known to be.</summary>
    private static bool PrintsNothing(BashSimple command) =>
        command.Named is { } name && Silent.Contains(name) && !(name is "declare" or "typeset" or "export" or "readonly" or "local" && command.Words.Any(word => word.Plain == "-p"));

    // ---- sums that are not worked out ----

    private static readonly char[] SumOperators = ['+', '-', '*', '/', '%'];

    /// <summary>total=$total+$mark: nothing is worked out outside (( )), so total holds the text 0+70+80.</summary>
    private static IEnumerable<LogicFinding> SumKeptAsText(Reading reading)
    {
        var declaredWhole = DeclaredWhole(reading);
        foreach (var assignment in reading.Each<BashAssignment>())
        {
            if (assignment is not { Adds: false, Items: null, Value.Parts: { Count: > 1 } parts } || declaredWhole.Contains(assignment.Name)) continue;
            if (parts is [BashDoubleQuoted { Parts: var quoted }]) parts = quoted;
            if (!ReadsAsASum(parts, out var names) || names.Count == 0) continue;

            // $first-$second may be a name made of two: only a sum of the variable itself, or one used as a number, is meant to be worked out.
            var ofItself = names[0] == assignment.Name;
            if (!ofItself && !reading.Numbers.Contains(assignment.Name)) continue;
            if (ofItself && !reading.Numbers.Contains(assignment.Name) && !GivenANumber(reading, assignment.Name)) continue;

            var written = reading.Written(assignment.Value).Trim('"');
            var sum = Regex.Replace(written, @"\$\{?(\w+)\}?", "$1");
            sum = Regex.Replace(sum, @"\s*([-+*/%])\s*", " $1 ");
            yield return reading.Found(assignment,
                $"{assignment.Name} is given the text `{written}`, with each value put in and what stands between them left as it is, and not the sum: outside (( )), Bash works nothing out.",
                $"Work it out with $(( {sum} ))",
                "$(( )) works out whole numbers, and puts the answer in its place.",
                (assignment.Value.Start, assignment.Value.End, $"$(( {sum} ))"));
        }
    }

    /// <summary>Whether parts are values joined by + - * / or %, and nothing else.</summary>
    private static bool ReadsAsASum(IReadOnlyList<BashPart> parts, out List<string> names)
    {
        names = [];
        var wantsValue = true;
        foreach (var part in parts)
        {
            if (part is BashParameter { Asked: BashAsked.Value, Operator: null, Item: null } parameter)
            {
                if (!wantsValue || !parameter.Name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_')) return false;
                names.Add(parameter.Name);
                wantsValue = false;
                continue;
            }

            if (part is not BashPlain { Text: var text }) return false;
            for (var at = 0; at < text.Length; at++)
            {
                if (text[at] == ' ') continue;
                if (wantsValue)
                {
                    if (!char.IsAsciiDigit(text[at])) return false;
                    while (at + 1 < text.Length && char.IsAsciiDigit(text[at + 1])) at++;
                    wantsValue = false;
                }
                else if (SumOperators.Contains(text[at]))
                {
                    wantsValue = true;
                }
                else
                {
                    return false;
                }
            }
        }

        return !wantsValue && (names.Count > 1 || parts.Count > 1);
    }

    /// <summary>The names declare -i makes whole numbers, whose every value Bash works out as arithmetic.</summary>
    private static HashSet<string> DeclaredWhole(Reading reading) => reading.Each<BashSimple>()
        .Where(command => command.Named is "declare" or "local" or "typeset" or "readonly" && command.Words.Any(word => word.Plain is { } option && option.StartsWith('-') && option.Contains('i')))
        .SelectMany(command => command.Declared.Select(declared => declared.Name).Concat(command.Words.Skip(1).Select(word => word.Plain).OfType<string>()))
        .ToHashSet(StringComparer.Ordinal);

    private static bool GivenANumber(Reading reading, string name) => reading.Each<BashAssignment>()
        .Any(other => other.Name == name && other is { Adds: false, Value: { } value } && (value.IsWhole() || value.Parts is [BashWorkedOut]));

    /// <summary>total=0 and then total+=5: outside (( )), += joins texts, so total is 05.</summary>
    private static IEnumerable<LogicFinding> PlusEqualsJoins(Reading reading)
    {
        var declaredWhole = DeclaredWhole(reading);
        foreach (var assignment in reading.Each<BashAssignment>())
        {
            if (assignment is not { Adds: true, Items: null, Item: null, Value: { } value } || declaredWhole.Contains(assignment.Name) || reading.Lists.Contains(assignment.Name)) continue;
            if (!GivenANumber(reading, assignment.Name) || !value.IsWhole() && OnlyParameter(value) is null) continue;

            var added = OnlyParameter(value) is { } parameter ? parameter.Name : WrittenText(value)!;
            yield return reading.Found(assignment,
                $"+= joins two texts here and adds nothing up: {assignment.Name}=5 and then {assignment.Name}+=1 makes 51.",
                $"Add it up: {assignment.Name}=$(( {assignment.Name} + {added} ))",
                "Bash keeps a value as text, and works out sums only inside (( )) and $(( )).",
                (assignment.Start, assignment.End, $"{assignment.Name}=$(( {assignment.Name} + {added} ))"));
        }
    }

    /// <summary>$(( right / all * 100 )): a whole number divided by a larger one is 0, and 100 times that is 0.</summary>
    private static IEnumerable<LogicFinding> PercentDividedFirst(Reading reading)
    {
        foreach (var product in reading.Each<BashArithmeticBinary>())
        {
            if (product is not { Operator: "*", Left: BashArithmeticBinary { Operator: "/", Left: not BashNumber, Right: not BashNumber } division, Right: BashNumber { Text: "100" } hundred }) continue;
            if (reading.Written(product).Contains('(')) continue;

            var (part, whole) = (reading.Written(division.Left).Trim(), reading.Written(division.Right).Trim());
            yield return reading.Found(product,
                $"{part} / {whole} is worked out first, as a whole number, so it is 0 whenever {part} is the smaller, and 100 times that is still 0.",
                $"Multiply before dividing: {part} * 100 / {whole}",
                "Division in (( )) drops everything after the point, so it is done last: 45 * 100 / 60 is 75, and 45 / 60 * 100 is 0.",
                (division.Left.Start, hundred.End, $"{part} * 100 / {whole}"));
        }
    }

    // ---- loops and lists ----

    [GeneratedRegex(@"^\{(?<from>\$\{?\w+\}?|\d+)\.\.(?<to>\$\{?\w+\}?|\d+)\}$")]
    private static partial Regex CountedRange();

    /// <summary>for i in {1..$n}: { } is spread out before $n is put in, so the loop goes round once, with the text {1..3}.</summary>
    private static IEnumerable<LogicFinding> RangeWithAVariable(Reading reading)
    {
        foreach (var loop in reading.Each<BashFor>())
        {
            foreach (var word in loop.Words ?? [])
            {
                var written = reading.Written(word);
                if (!written.StartsWith('{') || !written.EndsWith('}') || !written.Contains("..", StringComparison.Ordinal) || !word.Parts.Any(part => part is BashParameter)) continue;

                var message = $"This loop goes round once, with {loop.Name} the text {written} and its value in it: {{ }} is spread out before a variable's value is put in, when it is no range yet.";
                if (loop.Words is { Count: 1 } && !loop.Asks && CountedRange().Match(written) is { Success: true } range)
                {
                    var (from, to) = (InSums(range.Groups["from"].Value), InSums(range.Groups["to"].Value));
                    yield return reading.Found(loop, message, $"Count with for (( {loop.Name} = {from}; {loop.Name} <= {to}; {loop.Name}++ ))",
                        "for (( )) works its numbers out as it goes, so either end can be a variable.",
                        (loop.Start, word.End, $"for (( {loop.Name} = {from}; {loop.Name} <= {to}; {loop.Name}++ ))"));
                }
                else
                {
                    yield return reading.Found(loop, message);
                }
            }
        }

        static string InSums(string value) => value.Trim('$', '{', '}');
    }

    /// <summary>for mark in $marks: $marks is a list's first item alone.</summary>
    private static IEnumerable<LogicFinding> OnlyTheFirstItem(Reading reading)
    {
        var words = reading.Each<BashFor>().SelectMany(loop => (loop.Words ?? []).Select(word => (Word: word, What: "This loop goes round once, for the first item")))
            .Concat(reading.Each<BashSimple>().Where(command => command.Named is "echo" or "printf").SelectMany(command => command.Words.Skip(1).Select(word => (Word: word, What: "This prints only the first item"))));

        foreach (var (word, what) in words)
        {
            if (OnlyParameter(word) is not { } parameter || !reading.Lists.Contains(parameter.Name)) continue;
            yield return reading.Found(word,
                $"{what}: ${parameter.Name} is the first item of {parameter.Name}, not all of them.",
                $"Take them all, with \"${{{parameter.Name}[@]}}\"",
                $"{parameter.Name} is a list. ${{{parameter.Name}[@]}} is every item of it, and in quotes each stays one word, whatever is in it.",
                (word.Start, word.End, $"\"${{{parameter.Name}[@]}}\""));
        }
    }

    /// <summary>${#marks}, where marks is a list: how many characters its first item has.</summary>
    private static IEnumerable<LogicFinding> LengthOfTheFirstItem(Reading reading)
    {
        foreach (var parameter in reading.Each<BashParameter>().Where(parameter => parameter is { Asked: BashAsked.Length, Item: null } && reading.Lists.Contains(parameter.Name)))
        {
            yield return reading.Found(parameter,
                $"${{#{parameter.Name}}} is how many characters the first item of {parameter.Name} has, not how many items there are.",
                $"Count the items with ${{#{parameter.Name}[@]}}",
                $"{parameter.Name} is a list, and its name alone means its first item. [@] means every item.",
                (parameter.Start, parameter.End, $"${{#{parameter.Name}[@]}}"));
        }
    }

    /// <summary>marks+=95, where marks is a list: 95 is joined on to the end of the first item.</summary>
    private static IEnumerable<LogicFinding> AddedToTheFirstItem(Reading reading)
    {
        foreach (var assignment in reading.Each<BashAssignment>().Where(assignment => assignment is { Adds: true, Items: null, Item: null, Value: not null } && reading.Lists.Contains(assignment.Name)))
        {
            var value = reading.Written(assignment.Value!);
            yield return reading.Found(assignment,
                $"This joins {value} on to the end of the first item of {assignment.Name}, and adds no item.",
                $"Add an item with {assignment.Name}+=({value})",
                $"{assignment.Name} is a list. An item is added to it in ( ).",
                (assignment.Value!.Start, assignment.Value.End, $"({value})"));
        }
    }

    /// <summary>marks=(70, 80, 90): a list's items have spaces between them, and each comma is part of the item before it.</summary>
    private static IEnumerable<LogicFinding> ListWithCommas(Reading reading)
    {
        foreach (var assignment in reading.Each<BashAssignment>())
        {
            if (assignment.Items is not { Count: > 1 } items || !items.SkipLast(1).All(item => item.Value.Parts[^1] is BashPlain { Text: var end } && end.EndsWith(',') && !end.EndsWith("\\,", StringComparison.Ordinal))) continue;
            if (items[^1].Value.Parts[^1] is BashPlain { Text: var last } && last.EndsWith(',')) continue;

            yield return reading.Found(assignment,
                $"Each comma is part of the item before it, so the first item is `{reading.Written(items[0].Value)}`: a list's items are told apart by the spaces between them.",
                "Take the commas out",
                "Items in ( ) have only spaces or new lines between them, so a comma beside one is part of it.",
                [.. items.SkipLast(1).Select(item => (item.End - 1, item.End, ""))]);
        }
    }

    /// <summary>for file in $(ls): what ls prints is cut up at every space, so a name with one in it comes as two.</summary>
    private static IEnumerable<LogicFinding> NamesSplitAtSpaces(Reading reading)
    {
        foreach (var loop in reading.Each<BashFor>())
        {
            if (loop.Words is not [{ Parts: [BashCommandOutput { Body: [{ Command: BashSimple { Named: "ls" } listing, Redirects: [] }] } output] } word]) continue;

            var given = listing.Words.Skip(1).ToList();
            var message = $"A name with a space in it comes to this loop as two: {reading.Written(output)} is text, which Bash cuts into words at every space.";
            var same = given.Count == 0 ? "*" : given is [{ Plain: { } pattern }] && pattern.Contains('*') && !pattern.StartsWith('-') ? pattern : null;
            yield return same is not null
                ? reading.Found(loop, message, $"Go through the names themselves: for {loop.Name} in {same}",
                    "A pattern in the loop is put in as the names it matches, each one word, whatever is in it.", (word.Start, word.End, same))
                : reading.Found(loop, message);
        }
    }

    [GeneratedRegex(@"^(?:line|row|record|entry)s?$", RegexOptions.IgnoreCase)]
    private static partial Regex NamedForALine();

    /// <summary>for line in $(cat marks.txt): the file's words, one at a time, and not its lines.</summary>
    private static IEnumerable<LogicFinding> LinesReadAsWords(Reading reading)
    {
        foreach (var loop in reading.Each<BashFor>())
        {
            if (!NamedForALine().IsMatch(loop.Name) || loop.Words is not [{ Parts: [BashCommandOutput { Body: [{ Command: BashSimple reads, Redirects: var redirects }] } output] } word]) continue;
            var file = reads is { Named: "cat", Words: [_, var named] } && redirects.Count == 0 ? named
                : reads.Words.Count == 0 && redirects is [{ Operator: "<", Target: var from }] ? from : null;
            if (file is null || reading.Each<BashSimple>().Any(command => command.Assignments.Any(assignment => assignment.Name == "IFS"))) continue;

            yield return reading.Found(loop,
                $"This goes through the words of {reading.Written(file)} and not its lines: what $( ) gives is cut up at every space as well as at the end of each line.",
                $"Read a line at a time, with while IFS= read -r {loop.Name}",
                $"read takes one line each time round, and fails at the end of the file, which ends the loop. IFS= keeps the spaces a line starts and ends with, and -r its backslashes.",
                (loop.Start, word.End, $"while IFS= read -r {loop.Name}"), (loop.End, loop.End, $" < {reading.Written(file)}"));
        }
    }

    // ---- files ----

    /// <summary>echo "$mark" > marks.txt inside a loop: each > empties the file first, so only the last line is left.</summary>
    private static IEnumerable<LogicFinding> FileWrittenOverEachTime(Reading reading)
    {
        var loops = reading.Each<BashCommand>().Where(command => command is BashFor or BashWhile or BashCountedFor).ToList();
        var told = new HashSet<int>();
        foreach (var loop in loops)
        {
            var body = loop switch { BashFor each => each.Body, BashWhile whileLoop => whileLoop.Body, BashCountedFor counted => counted.Body, _ => [] };
            foreach (var statement in body)
            {
                if (statement.Command is not BashSimple { Named: "echo" or "printf" } printing) continue;
                if (statement.Redirects is not [{ Operator: ">", Stream: null or "1", Target: var target } redirect] || WrittenText(target) is not { Length: > 0 } file || file.StartsWith("/dev/", StringComparison.Ordinal)) continue;

                // The same text written every time loses nothing.
                if (!Within(printing).Any(part => part is BashParameter or BashCommandOutput or BashWorkedOut)) continue;

                // A file used again inside the loop is one each time round has for itself.
                if (Within(loop).OfType<BashWord>().Count(word => WrittenText(word) == file) > 1 || body.Any(other => other.Command is BashSimple { Named: "break" or "exit" or "return" })) continue;
                if (!told.Add(redirect.Start)) continue;

                var isAllItPrints = body.Count == 1;
                var added = (redirect.Start, redirect.End, reading.Written(redirect).Replace(">", ">>", StringComparison.Ordinal));
                yield return isAllItPrints
                    ? reading.Found(statement,
                        $"Each time round, > empties {file} before it writes, so only what the last time round wrote is left.",
                        $"Send the whole loop to {file}, after done",
                        "A > after done opens the file once, for everything the loop prints.",
                        (LastNotBlank(reading, redirect.Start), redirect.End, ""), (loop.End, loop.End, $" > {reading.Written(target)}"))
                    : reading.Found(statement,
                        $"Each time round, > empties {file} before it writes, so only what the last time round wrote is left.",
                        reading.StartsItsLine(loop) ? "Empty the file once, before the loop, and add to it with >>" : "Add to the file with >>",
                        ">> writes after what the file already holds. " + (reading.StartsItsLine(loop)
                            ? $"The line before the loop empties {file}, as : prints nothing, so what an earlier run of the script left there is not kept."
                            : $"What an earlier run of the script left in {file} stays too, so empty it once before the loop if it should start afresh."),
                        reading.StartsItsLine(loop) ? [(loop.Start, loop.Start, $": > {reading.Written(target)}\n{reading.IndentAt(loop)}"), added] : [added]);
            }
        }
    }

    /// <summary>Where the blanks before a place start.</summary>
    private static int LastNotBlank(Reading reading, int place)
    {
        while (place > 0 && reading.Script.Text[place - 1] is ' ' or '\t') place--;
        return place;
    }

    private static readonly HashSet<string> ReadsAFile = new(StringComparer.Ordinal) { "sort", "grep", "sed", "awk", "cut", "tr", "uniq", "head", "tail", "cat", "wc", "tac", "rev", "nl", "paste", "column" };

    /// <summary>sort marks.txt > marks.txt: Bash empties the file before sort starts, so sort reads nothing.</summary>
    private static IEnumerable<LogicFinding> FileEmptiedBeforeItIsRead(Reading reading)
    {
        foreach (var statement in reading.Each<BashStatement>())
        {
            if (statement.Command is not BashSimple { Named: { } command } simple || !ReadsAFile.Contains(command)) continue;
            if (statement.Redirects.FirstOrDefault(redirect => redirect.Operator == ">" && redirect.Stream is null or "1") is not { } written) continue;

            var target = reading.Written(written.Target);
            if (written.Target.Parts.Any(part => part is BashCommandOutput or BashProcessFile) || target.StartsWith("/dev/", StringComparison.Ordinal)) continue;
            var read = simple.Words.Skip(1).Any(word => reading.Written(word) == target) || statement.Redirects.Any(redirect => redirect.Operator == "<" && reading.Written(redirect.Target) == target);
            if (!read) continue;

            var unquoted = target.Trim('"', '\'');
            var kept = target.StartsWith('"') ? $"\"{unquoted}.new\"" : $"{target}.new";
            yield return reading.Found(statement,
                $"{target} is emptied before {command} reads it: Bash opens the file a > names, and empties it, and only then starts the command. What was in it is lost.",
                $"Write to another file, then put it in {target}'s place",
                $"{command} reads all of {target} while its output goes to a second file, and mv puts that in its place only when {command} succeeded.",
                (written.Target.Start, written.Target.End, kept), (statement.End, statement.End, $" && mv {kept} {target}"));
        }
    }

    /// <summary>rm -r "$folder/"*, where folder can be empty: what is left is /*, everything the computer has.</summary>
    private static IEnumerable<LogicFinding> RemovesFromTheRoot(Reading reading)
    {
        if (reading.Each<BashSimple>().Any(StopsAtNoValue)) yield break;

        foreach (var command in reading.Each<BashSimple>())
        {
            if (command.Named != "rm" || !command.Words.Any(word => word.Plain is { } option && option.StartsWith('-') && !option.StartsWith("--", StringComparison.Ordinal) && option.IndexOfAny(['r', 'R']) > 0 || word.Plain == "--recursive")) continue;

            foreach (var word in command.Words.Skip(1))
            {
                var parts = word.Parts is [BashDoubleQuoted first, ..] ? [.. first.Parts, .. word.Parts.Skip(1)] : word.Parts;
                if (parts is not [BashParameter { Asked: BashAsked.Value, Operator: null, Item: null } folder, BashPlain { Text: var next }, ..] || !next.StartsWith('/')) continue;
                if (!CanBeEmpty(reading, folder.Name) || AskedAbout(reading, folder.Name)) continue;

                yield return reading.Found(command,
                    $"If {folder.Name} is empty, `{reading.Written(word)}` is `{reading.Written(word).Trim('"')[(reading.Written(folder).Length)..]}`, a path from the top of the disk, and rm removes that.",
                    $"Stop when {folder.Name} is empty, with ${{{folder.Name}:?}}",
                    $"${{{folder.Name}:?}} is {folder.Name}'s value, and stops the script with a message when it has none.",
                    (folder.Start, folder.End, $"${{{folder.Name}:?}}"));
            }
        }
    }

    /// <summary>set -u, or a set -euo: the script stops at a name that was never given anything.</summary>
    private static bool StopsAtNoValue(BashSimple command) =>
        command.Named == "set" && command.Words.Any(word => word.Plain is { } option && (option.StartsWith('-') && option.Contains('u') || option == "nounset"));

    /// <summary>Whether a variable can hold nothing, as far as the script shows: it is given what the script was, or what a command printed, or nothing at all.</summary>
    private static bool CanBeEmpty(Reading reading, string name)
    {
        var given = reading.Each<BashAssignment>().Where(assignment => assignment.Name == name).ToList();
        if (name.All(letter => char.IsAsciiDigit(letter))) return true;

        // A name in capitals the script never gives a value is set outside it.
        if (given.Count == 0) return name.Any(char.IsAsciiLetterLower) && !reading.Script.Given.Contains(name);
        return given.All(assignment => assignment.Value is null or { Parts.Count: 0 } || OnlyParameter(assignment.Value) is { } from && (char.IsAsciiDigit(from.Name[0]) || from.Name == name));
    }

    /// <summary>Whether the script asks anywhere about a variable in a test, or gives a value for when it has none.</summary>
    private static bool AskedAbout(Reading reading, string name) =>
        reading.Each<BashSimple>().Where(command => command.Named is "[" or "test").Any(test => Within(test).OfType<BashParameter>().Any(parameter => parameter.Name == name)) ||
        reading.Each<BashTestCommand>().Any(test => Within(test).OfType<BashParameter>().Any(parameter => parameter.Name == name)) ||
        reading.Each<BashParameter>().Any(parameter => parameter.Name == name && parameter.Operator is ":-" or ":=" or ":?" or "?" or "-" or "=");

    // ---- $? ----

    /// <summary>$? read after an echo, or by a second [ ]: it is the answer of the command just before it.</summary>
    private static IEnumerable<LogicFinding> StatusOfAnother(Reading reading)
    {
        foreach (var choice in reading.Each<BashIf>().Where(choice => choice.Branches.Count > 1))
        {
            // From the second branch on, $? is the answer of the question above it.
            var asking = choice.Branches.Select(branch => branch.Test.SelectMany(Within).OfType<BashParameter>().Where(parameter => parameter.Name == "?").ToList()).ToList();
            if (asking[0].Count == 0 || asking.Skip(1).All(reads => reads.Count == 0) || !reading.StartsItsLine(choice)) continue;

            var second = asking.Skip(1).First(reads => reads.Count > 0)[0];
            yield return reading.Found(second,
                $"By here $? is the answer of the test on line {reading.Script.LineOf(choice.Branches[0].Start)}, which is a command too, and not of what the script ran before it.",
                "Keep the answer in a variable first",
                "$? is the last command's answer, and every [ ] is a command. Kept in a variable, it can be asked about more than once.",
                [(choice.Start, choice.Start, $"status=$?\n{reading.IndentAt(choice)}"), .. asking.SelectMany(reads => reads).Select(read => (read.Start, read.End, "$status"))]);
        }

        foreach (var (before, printing, asking) in Lists(reading).SelectMany(InThrees))
        {
            if (printing.Command is not BashSimple { Named: "echo" or "printf" } || printing.Redirects.Count > 0 || Within(printing).OfType<BashParameter>().Any(parameter => parameter.Name == "?")) continue;
            if (FirstAsked(asking) is not { } asked || asked.OfType<BashParameter>().FirstOrDefault(parameter => parameter.Name == "?") is not { } read) continue;
            if (before?.Command is not (BashSimple { Words.Count: > 0 } or BashPipeline) || before.Command is BashSimple { Named: "echo" or "printf" } || !reading.StartsItsLine(printing)) continue;

            var command = ((BashSimple)printing.Command).Named;
            yield return reading.Found(read,
                $"$? is whether the {command} on line {reading.Script.LineOf(printing.Start)} succeeded, and not the command on line {reading.Script.LineOf(before.Start)}.",
                "Keep the answer in a variable first",
                $"$? is the last command's answer, whatever the command was. Kept in a variable before the {command}, it is still there after it.",
                (printing.Start, printing.Start, $"status=$?\n{reading.IndentAt(printing)}"), (read.Start, read.End, "$status"));
        }
    }

    /// <summary>The first question a statement asks: an if's test, or the [ ] it is.</summary>
    private static IEnumerable<BashNode>? FirstAsked(BashStatement statement) => statement.Command switch
    {
        BashIf { Branches: [var first, ..] } => first.Test.SelectMany(Within),
        BashSimple { Named: "[" or "test" } or BashTestCommand or BashArithmeticCommand => Within(statement.Command),
        BashAndOr { Left: var left } => FirstAsked(left),
        _ => null,
    };

    /// <summary>Every list of statements that run one after another: the script's own, and each block's.</summary>
    private static IEnumerable<IReadOnlyList<BashStatement>> Lists(Reading reading) =>
    [
        reading.Script.Statements,
        .. reading.Each<BashNode>().SelectMany<BashNode, IReadOnlyList<BashStatement>>(node => node switch
        {
            BashGroup group => [group.Body],
            BashBranch branch => [branch.Body],
            BashIf { Otherwise: { } otherwise } => [otherwise],
            BashWhile loop => [loop.Body],
            BashFor loop => [loop.Body],
            BashCountedFor loop => [loop.Body],
            BashChoice choice => [choice.Body],
            BashCommandOutput output => [output.Body],
            _ => [],
        }),
    ];

    private static IEnumerable<(BashStatement? Before, BashStatement At, BashStatement After)> InThrees(IReadOnlyList<BashStatement> list) =>
        Enumerable.Range(0, Math.Max(0, list.Count - 1)).Select(index => (index > 0 ? list[index - 1] : null, list[index], list[index + 1]));

    /// <summary>local answer=$(check), then $?: local is a command too, and it succeeded.</summary>
    private static IEnumerable<LogicFinding> LocalHidesTheStatus(Reading reading)
    {
        foreach (var (_, declaring, asking) in Lists(reading).SelectMany(InThrees))
        {
            if (Hiding(declaring) is not var (command, declared) || FirstAsked(asking) is not { } asked || !asked.OfType<BashParameter>().Any(parameter => parameter.Name == "?")) continue;
            yield return HidesFinding(command, declared, $"line {reading.Script.LineOf(asking.Start)} asks");
        }

        foreach (var either in reading.Each<BashAndOr>())
        {
            if (Hiding(either.Left) is not var (command, declared)) continue;
            yield return HidesFinding(command, declared, $"what follows {(either.WhenItSucceeds ? "&&" : "||")} asks");
        }

        yield break;

        static (BashSimple Command, BashAssignment Declared)? Hiding(BashStatement statement) =>
            statement.Command is BashSimple { Named: "local" or "declare" or "export" or "readonly" or "typeset", Declared: [{ Value.Parts: [BashCommandOutput or BashDoubleQuoted { Parts: [BashCommandOutput] }] } declared] } command
                ? (command, declared)
                : null;

        LogicFinding HidesFinding(BashSimple command, BashAssignment declared, string asks)
        {
            var word = command.Named!;
            var message = $"{asks[..1].ToUpperInvariant()}{asks[1..]} whether {word} succeeded, and it always does: {word} is a command too, and its answer takes the place of {reading.Written(declared.Value!)}'s.";
            if (word != "local" || command.Words.Count != 1 || !reading.StartsItsLine(command)) return reading.Found(command, message);

            return reading.Found(command, message, $"Give {declared.Name} its value on a line of its own",
                $"With local {declared.Name} on its own line first, the last command is the one in $( ), and $? is its answer.",
                (command.Words[0].End, declared.Start, $" {declared.Name}\n{reading.IndentAt(command)}"));
        }
    }

    /// <summary>return 256: an answer is a number from 0 to 255, so this is 0 - that it succeeded.</summary>
    private static IEnumerable<LogicFinding> StatusTooLarge(Reading reading)
    {
        foreach (var command in reading.Each<BashSimple>())
        {
            if (command.Named is not ("return" or "exit") || command.Words is not [_, var status] || !int.TryParse(WrittenText(status), out var number) || number <= 255) continue;
            yield return reading.Found(command,
                $"{command.Named} {number} gives {number % 256}: a command's answer is a number from 0 to 255, and counting starts again from 0 after that." +
                (number % 256 == 0 ? " And 0 is the answer that says it succeeded." : ""));
        }
    }

    // ---- text ----

    /// <summary>echo 'Hello $name': nothing is put into single quotes.</summary>
    private static IEnumerable<LogicFinding> NameInSingleQuotes(Reading reading)
    {
        foreach (var command in reading.Each<BashSimple>().Where(command => command.Named == "echo"))
        {
            foreach (var text in command.Words.Skip(1).SelectMany(word => word.Parts).OfType<BashSingleQuoted>().Where(text => !text.Dollar))
            {
                var named = Regex.Matches(text.Text, @"\$\{?(?<name>[A-Za-z_]\w*)\}?").Select(match => match.Groups["name"].Value).FirstOrDefault(reading.Script.Given.Contains);

                // Code to be printed as code - echo 'echo "$name"' - has quotes of its own round the name.
                if (named is null || text.Text.Contains("\"$", StringComparison.Ordinal)) continue;

                var message = $"This prints ${named} as it is written, and not what {named} holds: nothing is put into text in single quotes.";
                yield return text.Text.IndexOfAny(['"', '`', '\\', '!']) < 0
                    ? reading.Found(text, message, "Use double quotes", "In double quotes, $ and a name are what the variable holds. In single quotes, everything is as it is written.",
                        (text.Start, text.End, $"\"{text.Text}\""))
                    : reading.Found(text, message);
            }
        }
    }

    [GeneratedRegex(@"(?<!\\)\\[nt]")]
    private static partial Regex LineOrTab();

    /// <summary>echo "one\ntwo": Bash's echo prints the backslash and the n.</summary>
    private static IEnumerable<LogicFinding> EscapePrinted(Reading reading)
    {
        if (Execution.BashPrograms.AskedForAnotherShell(reading.Script.Text) is not null || reading.Each<BashSimple>().Any(command => command.Named == "shopt" && command.Words.Any(word => word.Plain == "xpg_echo"))) yield break;

        foreach (var command in reading.Each<BashSimple>().Where(command => command.Named == "echo"))
        {
            if (command.Words.Skip(1).TakeWhile(word => word.Plain is { } option && option.StartsWith('-')).Any(word => word.Plain!.Contains('e'))) continue;

            // Text on its way to another command is that command's to read: sed and awk have a \n of their own.
            if (reading.Each<BashPipeline>().Any(pipeline => pipeline.Commands.SkipLast(1).Any(part => ReferenceEquals(part.Command, command)))) continue;

            var texts = command.Words.Skip(1).SelectMany(word => word.Parts).SelectMany(part => part is BashDoubleQuoted both ? both.Parts.OfType<BashPlain>().Select(plain => plain.Text) : part is BashSingleQuoted { Dollar: false } single ? [single.Text] : []);
            if (texts.Select(text => LineOrTab().Match(text)).FirstOrDefault(match => match.Success) is not { } escape) continue;

            var means = escape.Value == "\\n" ? "a new line" : "a tab";
            yield return reading.Found(command,
                $"This prints {escape.Value} as it is written, a backslash and {(escape.Value == "\\n" ? "an n" : "a t")}, and not {means}.",
                "Use echo -e",
                $"echo prints its text as it is written. With -e it takes {escape.Value} for {means}.",
                (command.Words[0].End, command.Words[0].End, " -e"));
        }
    }

    // ---- names ----

    /// <summary>Whether the names a script gives values cannot all be told from it: it brings in another file, or makes names as it runs.</summary>
    private static bool NamesCannotBeTold(Reading reading) =>
        reading.Each<BashSimple>().Any(command => command.Words.Count > 0 && (command.Named is null or "source" or "." or "eval" ||
            command.Named is "read" or "declare" or "local" or "typeset" or "export" or "printf" or "mapfile" or "readarray" && command.Words.Skip(1).Any(word => word.Parts is [BashParameter, ..] or [BashDoubleQuoted { Parts: [BashParameter, ..] }] && command.Named != "printf")));

    private static IEnumerable<(BashNode At, string Name, int NameAt)> ReadButNeverGiven(Reading reading)
    {
        foreach (var (name, at) in ReadIn(reading.Script.Everything))
        {
            // Names in capitals are set outside a script as often as in it.
            if (!char.IsAsciiLetter(name[0]) && name[0] != '_' || !name.Any(char.IsAsciiLetterLower) || reading.Script.Given.Contains(name)) continue;
            if (at is BashParameter { Operator: ":-" or "-" or ":=" or "=" or ":+" or "+" or ":?" or "?" }) continue;
            yield return (at, name, reading.Script.Text.IndexOf(name, at.Start, StringComparison.Ordinal));
        }
    }

    /// <summary>$totl, where the script gives total a value and totl none: an empty text, with nothing said.</summary>
    private static IEnumerable<LogicFinding> MisspeltName(Reading reading)
    {
        if (NamesCannotBeTold(reading)) yield break;

        foreach (var (at, name, nameAt) in ReadButNeverGiven(reading).DistinctBy(read => read.Name))
        {
            if (LongestGivenStart(reading, name) is not null || CodeText.Nearest(name, reading.Script.Given) is not { } right) continue;
            yield return reading.Found(at,
                $"The script never gives {name} a value, so this is {(at is BashArithmeticName ? "0" : "empty")}, and Bash says nothing of it. It does give one to {right}.",
                $"Change {name} to {right}",
                $"{right} is the only name the script gives a value that is within a letter or two of {name}.",
                (nameAt, nameAt + name.Length, right));
        }
    }

    /// <summary>"$name_mark", where the script gives name a value and name_mark none: a name goes on through letters, digits and _.</summary>
    private static IEnumerable<LogicFinding> NameRunsOn(Reading reading)
    {
        if (NamesCannotBeTold(reading)) yield break;

        foreach (var (at, name, nameAt) in ReadButNeverGiven(reading))
        {
            if (at is not BashParameter { Braced: false } || LongestGivenStart(reading, name) is not { } meant) continue;
            var rest = name[meant.Length..];
            yield return reading.Found(at,
                $"${name} is a variable of its own to Bash, one the script never gives a value, so this is empty: a name goes on through every letter, digit and _.",
                $"Write ${{{meant}}}{rest}",
                $"{{ }} says where the name ends, so this is what {meant} holds, and then {rest}.",
                (at.Start, nameAt + name.Length, $"${{{meant}}}{rest}"));
        }
    }

    /// <summary>The name the script gives a value that another starts with, where the rest of it starts with _ or a digit.</summary>
    private static string? LongestGivenStart(Reading reading, string name) => reading.Script.Given
        .Where(given => given.Length < name.Length && name.StartsWith(given, StringComparison.Ordinal) && (name[given.Length] == '_' || char.IsAsciiDigit(name[given.Length])))
        .MaxBy(given => given.Length);

    // ---- code that never runs ----

    /// <summary>*) above another choice: it matches everything, so none below it is ever looked at.</summary>
    private static IEnumerable<LogicFinding> CaseNeverReached(Reading reading)
    {
        foreach (var choice in reading.Each<BashCase>())
        {
            var everything = choice.Choices.TakeWhile(one => !(one.Ending == ";;" && one.Patterns.Any(pattern => pattern.Plain == "*"))).Count();
            if (everything >= choice.Choices.Count - 1) continue;

            var below = choice.Choices[everything + 1];
            yield return reading.Found(below,
                $"This is never reached: the *) on line {reading.Script.LineOf(choice.Choices[everything].Start)} matches everything, and a case takes the first choice that matches.");
        }
    }

    /// <summary>A function made twice: the second takes the first's place, and nothing called it between the two.</summary>
    private static IEnumerable<LogicFinding> DefinedTwice(Reading reading)
    {
        var made = new Dictionary<string, BashFunction>(StringComparer.Ordinal);
        foreach (var statement in reading.Script.Statements)
        {
            if (statement.Command is BashFunction function)
            {
                if (made.TryGetValue(function.Name, out var first))
                {
                    yield return reading.Found(function,
                        $"{function.Name} is already made on line {reading.Script.LineOf(first.Start)}, and this takes its place before anything calls it, so the first is never run.");
                }

                made[function.Name] = function;
            }
            else if (made.Count > 0)
            {
                // Anything run between the two may call the first.
                made.Clear();
            }
        }
    }

    // ---- sh ----

    /// <summary>
    /// A script whose first line asks for sh, with something in it that only Bash has. Where sh is not Bash - in Debian and Ubuntu it is
    /// dash - that line fails.
    /// </summary>
    private static IEnumerable<LogicFinding> NeedsBash(Reading reading)
    {
        if (Execution.BashPrograms.AskedForAnotherShell(reading.Script.Text) != "sh") yield break;

        var first = reading.Script.Everything.Select(node => (Node: node, What: OnlyBashHas(reading, node))).FirstOrDefault(found => found.What is not null);
        if (first.What is null) yield break;

        var firstLine = reading.Source.Lines[0];
        var named = firstLine.LastIndexOf("sh", StringComparison.Ordinal);
        yield return reading.Found(first.Node,
            $"The first line asks for sh, and {first.What} is Bash's. Where sh is another shell - in Debian and Ubuntu it is dash - this does not work. Axiom reads it as Bash.",
            "Ask for Bash on the first line",
            "The first line names the program that runs the script. Naming bash there has it run by the shell it is written for.",
            (0, firstLine.Length, firstLine[..named] + "bash" + firstLine[(named + 2)..]));
    }

    private static string? OnlyBashHas(Reading reading, BashNode node) => node switch
    {
        BashTestCommand => "[[ ]]",
        BashArithmeticCommand => "(( )) on its own",
        BashCountedFor => "for (( ))",
        BashAssignment { Items: not null } => "a list, name=( ... ),",
        BashAssignment { Adds: true } => "+=",
        BashProcessFile => "<( )",
        BashRedirect { Operator: "<<<" } => "<<<",
        BashParameter { Item: not null } => "a list",
        BashParameter { Operator: "^" or "^^" or "," or ",," } => "changing a text's capitals with ^^ or ,,",
        BashParameter { Operator: "/" or "//" or "/#" or "/%" } => "${name/old/new}",
        BashParameter { From: not null } => "${name:from:count}",
        BashStep => "++ or --",
        BashSimple { Named: "source" } => "source",
        BashSimple { Named: "let" } => "let",
        BashSimple { Named: "[" } test when test.Words.Any(word => word.Plain == "==") => "== inside [ ]",
        BashFunction function when reading.Written(function).StartsWith("function", StringComparison.Ordinal) => "the word function",
        _ => null,
    };
}
