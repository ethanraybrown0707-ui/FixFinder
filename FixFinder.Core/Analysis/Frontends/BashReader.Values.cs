using System.Globalization;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>What the words of a Bash script are worth, and what its arithmetic works out.</summary>
internal sealed partial class BashReader
{
    // ---- words ----

    private static Literal Whole(SourceSpan span, long number) => new(span, LiteralKind.Integer, number);

    /// <summary>The whole number a word is, as Bash itself would write it: 70 and -3, but not 05 or +3. Null for any other word.</summary>
    internal static long? WholeNumberIn(BashWord word) =>
        word.Parts.All(part => part is BashPlain or BashSingleQuoted or BashDoubleQuoted { Parts: [] or [BashPlain] }) ? WholeNumberIn(BashSyntaxParser.WithoutQuotes(word)) : null;

    private static long? WholeNumberIn(string text) =>
        text.Length > 0 && (char.IsAsciiDigit(text[0]) || text[0] == '-') && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) &&
        number.ToString(CultureInfo.InvariantCulture) == text ? number : null;

    /// <summary>What {1..5} counts from and to, and by how many, when both are written out.</summary>
    internal static (long First, long Last, long Step)? NumbersBetween(BashWord word)
    {
        if (word.Plain is not ['{', .., '}'] plain || plain[1..^1].Split("..") is not { Length: 2 or 3 } ends) return null;
        if (WholeNumberIn(ends[0]) is not { } first || WholeNumberIn(ends[1]) is not { } last) return null;
        var step = ends.Length == 3 ? WholeNumberIn(ends[2]) : 1;
        return step is null or 0 ? null : (first, last, Math.Abs(step.Value));
    }

    /// <summary>Whether a text has a letter or a mark in it that no whole number has: [ ] takes +5 and " 5" for one.</summary>
    private static bool IsNeverInANumber(string text) => text.Any(character => !char.IsAsciiDigit(character) && character is not ('-' or '+') && !char.IsWhiteSpace(character));

    /// <summary>The value of a word: a text, or the number it is where it is one Bash would write so.</summary>
    private Expr Value(BashWord word)
    {
        var span = Span(word);
        if (word.Parts.Count == 0) return Empty(span);

        var parts = word.Parts is [BashDoubleQuoted { Parts: var quoted }] ? quoted : word.Parts;
        if (parts.Count == 0) return Empty(span);
        if (parts is [var only] && Part(only, parts != word.Parts) is { } value) return value;

        if (word.Parts.All(part => part is BashPlain or BashSingleQuoted { Dollar: false } or BashDoubleQuoted { Parts: [] or [BashPlain] }))
            return Text(span, BashSyntaxParser.WithoutQuotes(word));

        var (put, written) = (new List<Expr>(), new List<string>());
        foreach (var part in word.Parts.SelectMany(part => part is BashDoubleQuoted both ? both.Parts : [part]))
        {
            if (part is BashPlain plain) written.Add(plain.Text);
            else if (part is BashSingleQuoted single) written.Add(single.Text);
            else if (Part(part, true) is { } inside and not Literal) put.Add(inside);
        }

        return Written(word, new Opaque(span, written.Any(IsNeverInANumber) ? BashForms.NoNumber : BashForms.Joined, put));
    }

    private static Literal Text(SourceSpan span, string text) =>
        WholeNumberIn(text) is { } number ? Whole(span, number) : new Literal(span, LiteralKind.Text, text);

    /// <summary>What one part of a word is worth by itself; null for text that is only a piece of a longer one.</summary>
    private Expr? Part(BashPart part, bool inQuotes)
    {
        var span = Span(part);
        switch (part)
        {
            // ~ and *.txt become something else as the script runs.
            case BashPlain plain:
                return !inQuotes && (plain.Text.StartsWith('~') || plain.Text.AsSpan().IndexOfAny("*?[{") >= 0) ? Opaque.Of(span, BashForms.Joined)
                    : Text(span, inQuotes ? plain.Text : BashSyntaxParser.WithoutQuotes(new BashWord(plain.Start, plain.End, [plain])));

            case BashSingleQuoted { Dollar: false } single:
                return Text(span, single.Text);

            case BashSingleQuoted:
                return Opaque.Of(span, BashForms.Joined);

            case BashDoubleQuoted both:
                return Value(new BashWord(both.Start, both.End, [both]));

            case BashParameter parameter:
                return Variable(parameter);

            case BashWorkedOut worked:
                return Number(worked.Value);

            case BashCommandOutput output:
                return Printed(output);

            case BashProcessFile beside:
                return Written(part, new Opaque(span, BashForms.NoNumber, [OwnShell(beside, beside.Body)]));

            default:
                return Opaque.Of(span, BashForms.Joined);
        }
    }

    /// <summary>
    /// How many words a word becomes: the fewest, and the most or null where there is no limit. $names in no quotes becomes as many as it
    /// holds, and none where it is empty; "$names" is always one; *.txt is the files of that name or, where there are none, itself.
    /// </summary>
    private (int Fewest, int? Most) Becomes(BashWord word)
    {
        var (written, open, several) = (false, false, false);
        foreach (var part in word.Parts)
        {
            switch (part)
            {
                case BashPlain plain:
                    if (plain.Text.AsSpan().IndexOfAny("*?[") >= 0)
                    {
                        if (_leavesOutWhatIsNotThere) return (0, null);
                        open = true;
                    }

                    if (plain.Text.Contains('{') && plain.Text.IndexOfAny([',', '.']) >= 0) open = true;
                    written = true;
                    break;
                case BashSingleQuoted or BashWorkedOut or BashPatternGroup or BashProcessFile:
                    written = true;
                    break;
                case BashDoubleQuoted both:
                    if (both.Parts.OfType<BashParameter>().Any(IsEveryOne)) several = true;
                    else written = true;
                    break;
                case BashParameter { Asked: BashAsked.Length } or BashParameter { Name: "#" or "?" or "$" }:
                    written = true;
                    break;
                case BashParameter { Asked: BashAsked.Value, Item: null, Operator: null } parameter when _names.IsAlwaysANumber(parameter.Name):
                    written = true;
                    break;
                default:
                    several = true;
                    break;
            }
        }

        return several ? (written ? 1 : 0, null) : (1, open ? null : 1);
    }

    /// <summary>shopt -s nullglob, with which a pattern no file is of becomes no word at all.</summary>
    private readonly bool _leavesOutWhatIsNotThere = script.Everything.OfType<BashSimple>().Any(command => command.Named == "shopt" && command.Words.Any(word => word.Plain is "nullglob" or "failglob"));

    /// <summary>"$@" and "${names[@]}", which become a word for each.</summary>
    private static bool IsEveryOne(BashParameter parameter) => parameter.Name == "@" || parameter.Item is { Text: "@" };

    /// <summary>The words of a for, or of names=( ... ), as what they become: the items themselves where each is certain to be one.</summary>
    private Expr Items(BashNode whole, IReadOnlyList<BashWord> words)
    {
        var span = words.Count == 0 ? Span(whole) : Between(words[0].Start, words[^1].End);

        if (words is [var only])
        {
            if (NumbersBetween(only) is var (first, last, step))
            {
                return step == 1 ? Written(only, new Opaque(span, BashForms.Range, [Whole(span, first), Whole(span, last)]))
                    : Written(only, new Opaque(span, BashForms.Words, [Whole(span, Math.Abs(last - first) / step + 1), Whole(span, Math.Abs(last - first) / step + 1)]));
            }

            if (only.Parts is [BashCommandOutput { Body: [{ Command: BashSimple { Named: "seq" } counted, Redirects.Count: 0 }] }] && UpTo(counted, span) is { } numbers) return Written(only, numbers);

            // for name in "${names[@]}": the array itself, where the loop does not change it.
            if (only.Parts is [BashDoubleQuoted { Parts: [BashParameter { Item.Text: "@", Operator: null, Asked: BashAsked.Value } every] }] && whole is BashFor loop && !_names.ChangedIn(loop.Body).Contains(every.Name))
                return new Name(Span(every), every.Name);
        }

        var many = words.Select(Becomes).ToList();
        if (many.All(each => each is (1, 1))) return new CollectionLiteral(span, CollectionKind.List, [.. words.Select(Value)]);

        var fewest = many.Sum(each => each.Fewest);
        var most = many.Any(each => each.Most is null) ? -1 : many.Sum(each => each.Most!.Value);
        return new Opaque(span, BashForms.Words, [Whole(span, fewest), Whole(span, most), .. words.Select(Value).Where(value => value is not Literal)]);
    }

    /// <summary>seq 5, seq 1 5: the numbers from the first up to the last.</summary>
    private Opaque? UpTo(BashSimple counted, SourceSpan span)
    {
        var ends = counted.Words.Skip(1).ToList();
        if (ends.Count is not (1 or 2) || ends.Any(end => end.Plain is ['-', ..]) || !ends.All(end => IsOneWord(end) || end.Parts is [BashParameter { Operator: null }])) return null;
        return new Opaque(span, BashForms.Upward, [ends.Count == 1 ? Whole(span, 1) : Value(ends[0]), Value(ends[^1])]);
    }

    // ---- $name ----

    private Expr Variable(BashParameter parameter)
    {
        var span = Span(parameter);
        Expr Unknown(string what, params Expr[] parts) => Written(parameter, new Opaque(span, what, parts));

        // ${!#} is the last of what was given: what the variable, or the place, that $# names holds.
        if (parameter.Asked is BashAsked.Indirect or BashAsked.NamesStarting && !char.IsAsciiLetter(parameter.Name[0]) && parameter.Name[0] != '_') return Unknown(BashForms.Joined);

        switch (parameter.Name)
        {
            case "#":
                return new Name(span, BashForms.HowManyGiven);
            case "?":
                return _answer is not null ? new Name(span, BashForms.Answer)
                    : Unknown(BashForms.Status, _ranBefore is null ? [] : [.. _names.NamedIn([_ranBefore]).Select(asked => (Expr)new Name(span, asked))]);
            case "@" or "*":
                return parameter.Asked == BashAsked.Length ? new Name(span, BashForms.HowManyGiven) : Unknown(parameter is { Asked: BashAsked.Value, Operator: null } ? BashForms.EveryGiven : BashForms.Joined);
            case "$" or "!":
                return Unknown(BashForms.NeverBelowZero);
            case "-" or "_" or "0":
                return Unknown(BashForms.Joined);
        }

        if (!_names.ChangedByFunctions.Contains(parameter.Name) && !script.Given.Contains(parameter.Name) && parameter is { Asked: BashAsked.Value, Item: null, Operator: null })
        {
            switch (parameter.Name)
            {
                case "RANDOM":
                    return Unknown(BashForms.Random);
                case "SECONDS" or "LINENO" or "UID" or "EUID" or "PPID" or "BASHPID" or "EPOCHSECONDS" or "SRANDOM":
                    return Unknown(BashForms.NeverBelowZero);
            }
        }

        var name = new Name(span, char.IsAsciiDigit(parameter.Name[0]) ? "$" + parameter.Name.TrimStart('0') : parameter.Name);
        Expr held = parameter.Item switch
        {
            { All: true } => Unknown(BashForms.Joined, name),
            { } item => Written(parameter, new ElementAccess(span, name, Key(item))),
            null when _names.Arrays.Contains(parameter.Name) && parameter.Asked != BashAsked.Length => Written(parameter, new ElementAccess(span, name, Whole(span, 0))),
            null => name,
        };

        switch (parameter.Asked)
        {
            case BashAsked.Length:
                return Written(parameter, new Member(span, parameter.Item is { All: true } ? name : held, parameter.Item is { All: true } ? BashForms.Items : BashForms.Characters));
            case BashAsked.Indirect when parameter.Item is { All: true }:
                return Unknown(BashForms.Joined, name);
            case BashAsked.Indirect or BashAsked.NamesStarting:
                return Unknown(BashForms.Joined);
        }

        if (parameter.Operator is not { } done) return held;
        var other = parameter.First is { } word ? Value(word) : Empty(span);
        if (parameter.Item is { All: true }) return Unknown(BashForms.Joined, name, other);
        var hasText = new Binary(span, BinaryOperator.NotEqual, held, Empty(span)) { Strict = true };

        return done switch
        {
            ":-" => Written(parameter, new Conditional(span, hasText, held, other)),
            ":=" => Written(parameter, new AssignValue(span, name, new Conditional(span, hasText, held, other))),
            ":+" => Written(parameter, new Conditional(span, hasText, other, Empty(span))),

            // Past ${1:?a file is needed} the value is there, and is itself.
            ":?" or "?" => held,
            "=" => Written(parameter, new AssignValue(span, name, Unknown(BashForms.Joined, held, other))),
            "-" => Unknown(BashForms.Joined, held, other),
            ['/' or '@', ..] => Unknown(BashForms.Replaced, [held, .. PutIn(parameter)]),
            _ => Unknown(BashForms.Joined, [held, .. PutIn(parameter)]),
        };
    }

    private IEnumerable<Expr> PutIn(BashParameter parameter)
    {
        foreach (var word in new[] { parameter.First, parameter.Second }.OfType<BashWord>()) if (Value(word) is not Literal and var value) yield return value;
        foreach (var place in new[] { parameter.From, parameter.Count }.OfType<BashArithmetic>()) if (Number(place) is not Literal and var number) yield return number;
    }

    private Expr Key(BashSubscript item) => item.Worked is { } worked ? Number(worked) : Value(item.Word);

    // ---- $( ... ) ----

    private Expr Printed(BashCommandOutput output)
    {
        var span = Span(output);
        if (output.Body.Count == 0) return Empty(span);

        if (output.Body is [{ Background: false } alone])
        {
            var parts = RedirectParts(alone);
            switch (alone.Command)
            {
                case BashSimple simple when OwnFunctionCalled(simple) && parts.Count == 0:
                    return Written(output, new Call(span, new Name(span, BashForms.OutputOf), [new Argument(null, OwnCall(simple))]));

                case BashSimple { Named: "expr", Words: [_, var left, var by, var right] } when SumBy(BashSyntaxParser.WithoutQuotes(by)) is { } operation && HoldsANumber(left) && HoldsANumber(right):
                    return Written(output, new Binary(span, operation, Value(left), Value(right)));

                case BashSimple { Assignments.Count: 0 } simple when !BashScript.GivenBy(simple).Any() && simple.Named is not ("eval" or "exit" or "exec"):
                    CommandRead(simple, parts);
                    return Written(output, new Opaque(span, Counts(simple) ? BashForms.Count : BashForms.Printed, parts));

                case BashPipeline { Commands.Count: > 1 } pipeline:
                    parts.AddRange(PipeRead(pipeline));
                    return Written(output, new Opaque(span, pipeline.Commands[^1].Command is BashSimple last && Counts(last) ? BashForms.Count : BashForms.Printed, parts));
            }
        }

        return Written(output, new Opaque(span, BashForms.Printed, [OwnShell(output, output.Body)]));
    }

    private bool HoldsANumber(BashWord word) =>
        WholeNumberIn(word) is not null || (word.Parts is [BashDoubleQuoted { Parts: [var inside] }] ? inside : word.Parts is [var alone] ? alone : null) is BashParameter { Asked: BashAsked.Value, Item: null, Operator: null } parameter && _names.IsAlwaysANumber(parameter.Name);

    private static BinaryOperator? SumBy(string written) => written switch { "+" => BinaryOperator.Add, "-" => BinaryOperator.Subtract, "*" => BinaryOperator.Multiply, _ => null };

    /// <summary>Whether a command prints a count and nothing else: wc -l given no file, whose name it would print too, and grep -c of one file or none.</summary>
    private static bool Counts(BashSimple command)
    {
        var words = command.Words.Skip(1).ToList();
        return command.Named switch
        {
            "wc" => words is [{ Plain: "-l" or "-w" or "-c" or "-m" }],
            "grep" or "egrep" or "fgrep" => words is [{ Plain: ['-', not '-', ..] options }, ..] && words.Count is 2 or 3 && options.Contains('c') && options.IndexOfAny(['r', 'R', 'e', 'f', 'H']) < 0 &&
                                            words.Skip(1).All(word => word.Plain is not ['-', ..]),
            _ => false,
        };
    }

    // ---- calls ----

    private bool OwnFunctionCalled(BashSimple simple) => simple.Named is { } name && script.Functions.ContainsKey(name);

    /// <summary>
    /// A call of one of the script's own functions. A word that may become none or several puts every one after it out of its place, so
    /// from there on what the function is given is not known.
    /// </summary>
    private Call OwnCall(BashSimple simple)
    {
        var arguments = new List<Argument>();
        var inPlace = true;
        foreach (var word in simple.Words.Skip(1))
        {
            var value = Value(word);
            inPlace &= IsOneWord(word);
            arguments.Add(new Argument(null, inPlace ? value : Written(word, new Opaque(Span(word), BashForms.Joined, [value]))));
        }

        // average with no value: $1 is empty.
        return (Call)Written(simple, new Call(Span(simple), new Name(Span(simple.Words[0]), simple.Named!), arguments));
    }

    /// <summary>eval "$command": the text that is run as Bash.</summary>
    private Call RunsText(BashSimple simple)
    {
        var span = Span(simple);
        var words = simple.Words.Skip(1).Select(Value).ToList();
        return (Call)Written(simple, new Call(span, new Name(Span(simple.Words[0]), "eval"), [new Argument(null, words is [var only] ? only : new Opaque(span, BashForms.Joined, words))]));
    }

    /// <summary>
    /// bash -c "$command", whose text is run as a script of its own, and sqlite3 shop.db "SELECT ...", mysql -e and psql -c, whose text is run
    /// as SQL; null for any other command.
    /// </summary>
    private Call? RunsTextGiven(BashSimple simple)
    {
        var (asks, after) = simple.Named switch
        {
            "bash" or "sh" or "dash" or "zsh" or "ksh" => (BashForms.RunsACommand, AfterTheOption(simple, 'c')),
            "mysql" or "mariadb" => (BashForms.RunsAQuery, AfterTheOption(simple, 'e')),
            "psql" => (BashForms.RunsAQuery, AfterTheOption(simple, 'c')),

            // sqlite3 -csv shop.db "SELECT ...": the database, and then the query.
            "sqlite3" => (BashForms.RunsAQuery, simple.Words.Skip(1).Where(word => word.Plain is not ['-', ..]).Skip(1).FirstOrDefault()),
            _ => ("", null),
        };
        return after is null ? null : (Call)Written(simple, new Call(Span(simple), new Name(Span(simple.Words[0]), simple.Named + asks), [new Argument(null, Value(after))]));
    }

    private static BashWord? AfterTheOption(BashSimple simple, char option)
    {
        var at = simple.Words.ToList().FindIndex(word => word.Plain is ['-', not '-', ..] options && options.EndsWith(option));
        return at < 0 ? null : simple.Words.ElementAtOrDefault(at + 1);
    }

    // ---- arithmetic ----

    private static BinaryOperator? OperatorOf(string written) => written switch
    {
        "+" => BinaryOperator.Add,
        "-" => BinaryOperator.Subtract,
        "*" => BinaryOperator.Multiply,
        "/" => BinaryOperator.Divide,
        "%" => BinaryOperator.Modulo,
        "**" => BinaryOperator.Power,
        "<<" => BinaryOperator.ShiftLeft,
        ">>" => BinaryOperator.ShiftRight,
        "&" => BinaryOperator.BitAnd,
        "|" => BinaryOperator.BitOr,
        "^" => BinaryOperator.BitXor,
        "==" => BinaryOperator.Equal,
        "!=" => BinaryOperator.NotEqual,
        "<" => BinaryOperator.Less,
        "<=" => BinaryOperator.LessOrEqual,
        ">" => BinaryOperator.Greater,
        ">=" => BinaryOperator.GreaterOrEqual,
        _ => null,
    };

    /// <summary>What arithmetic works out. A variable in it that is empty, or was never given a value, counts as 0.</summary>
    private Expr Number(BashArithmetic worked)
    {
        var span = Span(worked);
        switch (worked)
        {
            case BashNumber number:
                return Worth(number.Text) is { } worth ? Whole(span, worth) : Opaque.Of(span, BashForms.WholeNumber);

            case BashArithmeticName { Item: { } item } name:
                return Written(worked, new ElementAccess(span, new Name(span, name.Name), Key(item)));

            case BashArithmeticName name:
                return Variable(new BashParameter(name.Start, name.End, name.Name, false));

            case BashArithmeticWord { Word: var word }:
                return Value(word) is Literal { Kind: LiteralKind.Text } text ? Worth((string)text.Value!) is { } comesTo ? Whole(span, comesTo) : Opaque.Of(span, BashForms.WholeNumber) : Value(word);

            case BashArithmeticUnary { Operator: "!" } not:
                return Written(worked, new Unary(span, UnaryOperator.Not, Succeeds(not.Operand)));

            case BashArithmeticUnary sign:
                var operand = Number(sign.Operand);
                return sign.Operator == "-" && operand is Literal { Value: long positive } ? Whole(span, -positive)
                    : Written(worked, new Unary(span, sign.Operator switch { "-" => UnaryOperator.Negate, "~" => UnaryOperator.BitNot, _ => UnaryOperator.Plus }, operand));

            case BashStep step:
                var stepped = Number(step.Target);
                return Written(worked, new AssignValue(span, stepped, Written(worked, new Binary(span, step.Up ? BinaryOperator.Add : BinaryOperator.Subtract, stepped, Whole(span, 1))), step.ValueBefore));

            case BashArithmeticAssign given:
                var target = Number(given.Target);
                var value = Number(given.Value);
                if (given.Operator != "=" && OperatorOf(given.Operator[..^1]) is { } by) value = Written(worked, new Binary(span, by, target, value));
                return target is Name or ElementAccess ? Written(worked, new AssignValue(span, target, value)) : Written(worked, new Opaque(span, BashForms.WholeNumber, [value]));

            case BashArithmeticBinary { Operator: "&&" or "||" } both:
                return Written(worked, new Binary(span, both.Operator == "&&" ? BinaryOperator.And : BinaryOperator.Or, Succeeds(both.Left), Succeeds(both.Right)));

            case BashArithmeticBinary both when OperatorOf(both.Operator) is { } operation:
                return Written(worked, new Binary(span, operation, Number(both.Left), Number(both.Right)));

            case BashArithmeticBinary both:
                return Written(worked, new Opaque(span, BashForms.WholeNumber, [Number(both.Left), Number(both.Right)]));

            case BashArithmeticChoice choice:
                return Written(worked, new Conditional(span, Succeeds(choice.Test), Number(choice.Then), Number(choice.Otherwise)));

            case BashArithmeticUnread unread:
                return Written(worked, new Opaque(span, BashForms.WholeNumber, [.. unread.Parts.Where(part => part is not BashPlain).Select(part => Part(part, true)).OfType<Expr>().Where(part => part is not Literal)]));

            default:
                return Opaque.Of(span, BashForms.WholeNumber);
        }
    }

    /// <summary>What a number is worth in arithmetic: 010 is 8, 0x1f is 31 and 2#101 is 5. Null for 08, which Bash refuses.</summary>
    private static long? Worth(string written)
    {
        if (written.Length == 0) return 0;
        var (digits, radix) = written switch
        {
            ['0', 'x' or 'X', .. var hex] => (hex, 16),
            ['0', _, ..] => (written[1..], 8),
            _ when written.IndexOf('#') is var mark and > 0 && int.TryParse(written[..mark], out var given) => (written[(mark + 1)..], given),
            _ => (written, 10),
        };
        if (radix is < 2 or > 36 || digits.Length == 0) return null;

        var worth = 0L;
        foreach (var letter in digits.ToLowerInvariant())
        {
            var digit = char.IsAsciiDigit(letter) ? letter - '0' : char.IsAsciiLetterLower(letter) ? letter - 'a' + 10 : int.MaxValue;
            if (digit >= radix) return null;
            try
            {
                worth = checked(worth * radix + digit);
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        return worth;
    }
}
