using System.Text.RegularExpressions;
using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>What decides an if, a loop or an &amp;&amp;: whether a command succeeds.</summary>
internal sealed partial class BashReader
{
    // ---- whether a command succeeds ----

    /// <summary>
    /// Whether a command can be asked in the middle of a test: it is a test itself, or runs something without changing anything but the
    /// variables it is given to change.
    /// </summary>
    private bool CanBeAsked(BashStatement statement) => !statement.Background && statement.Command switch
    {
        BashSimple { Words.Count: 0 } => true,
        BashSimple simple => simple.Named is not ("exit" or "return" or "break" or "continue" or "exec" or "eval" or "source" or "." or "local" or "declare" or "typeset" or "export" or "readonly" or "let" or "shift" or "set" or "echo" or "printf") &&
                             (!IsFromElsewhere(simple) || AsksAFlag(simple) is not null),
        BashTestCommand or BashArithmeticCommand => true,
        BashAndOr either => CanBeAsked(either.Left) && CanBeAsked(either.Right),
        BashPipeline { Commands.Count: 1 } one => CanBeAsked(one.Commands[0]),
        BashPipeline => !_names.GivesTheLastOfAPipeItsVariables,
        BashGroup { ShellOfItsOwn: true } => true,
        BashGroup { Body: [var only] } => CanBeAsked(only),
        BashPrefixed { Word: "time", Of: { } timed } => CanBeAsked(timed),
        _ => false,
    };

    /// <summary>
    /// Whether a command succeeds, as a test. What cannot be asked in the middle of a test is run before it, where there is a place to
    /// run it, or else only the variables it changes are kept.
    /// </summary>
    private Expr Succeeds(BashStatement statement, List<Stmt>? before = null)
    {
        var span = Span(statement);
        if (!CanBeAsked(statement))
        {
            var ran = new List<Stmt>();
            Statement(statement with { Negated = false }, before ?? ran);
            if (before is not null) return Opaque.Of(span, BashForms.Worked);
            var changed = _names.InThisShell(statement).OfType<BashSimple>().Any(IsFromElsewhere) ? _names.Every : _names.ChangedIn([statement]);
            return Written(statement, new Opaque(span, BashForms.Worked, [.. changed.Order(StringComparer.Ordinal).Select(name => (Expr)new AssignValue(span, new Name(span, name), Opaque.Of(span, BashForms.Joined)))]));
        }

        var typed = _code.ReadsTheKeyboard;
        if (TakesItsInput(statement)) _code.ReadsTheKeyboard = false;
        var answer = Succeeds(statement.Command, statement, before);
        _code.ReadsTheKeyboard = typed;

        var parts = RedirectParts(statement);
        if (parts.Count > 0) answer = answer is Opaque { What: BashForms.Worked } worked ? Written(statement, worked with { Parts = [.. worked.Parts, .. parts] }) : new Binary(answer.Span, BinaryOperator.And, answer, new Opaque(span, BashForms.Worked, parts));
        return statement.Negated ? Written(statement, new Unary(span, UnaryOperator.Not, answer)) : answer;
    }

    private Expr Succeeds(BashCommand command, BashStatement statement, List<Stmt>? before)
    {
        var span = Span(command);
        switch (command)
        {
            case BashTestCommand test:
                return Whole(command, Holds(test.Test));

            case BashArithmeticCommand worked:
                return Whole(command, Succeeds(worked.Value));

            case BashAndOr { WhenItSucceeds: false } sure when DoesNothing(sure.Right):
                return Written(command, new Opaque(span, BashForms.Worked, [Succeeds(sure.Left, before)]));

            case BashAndOr either:
                return Written(command, new Binary(span, either.WhenItSucceeds ? BinaryOperator.And : BinaryOperator.Or, Succeeds(either.Left, before), Succeeds(either.Right)));

            case BashPipeline { Commands: [var only] }:
                return Succeeds(only, before);

            case BashPipeline pipeline:
                return Written(command, new Opaque(span, BashForms.Worked, PipeRead(pipeline)));

            case BashGroup { ShellOfItsOwn: true } group:
                return Written(command, new Opaque(span, BashForms.Worked, [OwnShell(group, group.Body)]));

            case BashGroup { Body: [var only] }:
                return Succeeds(only, before);

            case BashPrefixed { Of: { } timed }:
                return Succeeds(timed, before);

            case BashSimple simple:
                return Succeeds(simple, span);

            default:
                return Opaque.Of(span, BashForms.Worked);
        }
    }

    private Expr Succeeds(BashSimple simple, SourceSpan span)
    {
        // if answer=$(command): the variable is given what it prints, and the test is whether it succeeded.
        if (simple.Words.Count == 0)
        {
            return Written(simple, new Opaque(span, BashForms.Worked, [.. simple.Assignments.Select(given =>
            {
                var target = new Name(Between(given.Start, given.Start + given.Name.Length), given.Name);
                return (Expr)new AssignValue(Span(given), target, GivenValue(given, Span(given), target));
            })]));
        }

        if (OwnFunctionCalled(simple)) return Written(simple, new Binary(span, BinaryOperator.Equal, OwnCall(simple), Whole(span, 0)));

        switch (simple.Named)
        {
            case "[" when simple.Words[^1].Plain == "]":
                return Whole(simple, Asked([.. simple.Words.Skip(1).Take(simple.Words.Count - 2)], span));
            case "test":
                return Whole(simple, Asked([.. simple.Words.Skip(1)], span));
            case "true" or ":" when simple.Words.Count == 1:
                return new Literal(span, LiteralKind.Boolean, true);
            case "false" when simple.Words.Count == 1:
                return new Literal(span, LiteralKind.Boolean, false);
        }

        if (AsksAFlag(simple) is { } flag) return Written(simple, new Opaque(span, BashForms.WhatItHoldsRun, [flag]));

        var parts = new List<Expr>();
        if (RunsTextGiven(simple) is { } run) parts.Add(run);
        foreach (var word in simple.Words) Kept(word, parts);
        foreach (var (name, value) in GivenByCommand(simple, span)) parts.Add(new AssignValue(span, new Name(span, name), value));
        return Written(simple, new Opaque(span, BashForms.Worked, parts));
    }

    /// <summary>The variable <c>if "$found"; then</c> runs what it holds of, where that is only ever true or false; null for any other command.</summary>
    private Name? AsksAFlag(BashSimple simple) =>
        simple is { Words: [var command], Named: null } && Value(command) is Name { Identifier: var held } flag && _names.IsTrueOrFalse(held) ? flag : null;

    /// <summary>Whether a command may be a function of a script that this one reads in, or is read into.</summary>
    private bool IsFromElsewhere(BashSimple simple) =>
        BashNames.IsFromElsewhere(simple, _made ??= script.Everything.OfType<BashFunction>().Select(function => function.Name).ToHashSet(StringComparer.Ordinal));

    /// <summary>A test with the brackets it is written in, which is how it is shown.</summary>
    private Expr Whole(BashNode brackets, Expr test) => test is Binary or Unary or Opaque ? Written(brackets, test with { Span = Span(brackets) }) : test;

    /// <summary>Whether (( )) succeeds: what it works out is not 0.</summary>
    private Expr Succeeds(BashArithmetic worked)
    {
        var value = Number(worked);
        return IsATest(value) ? value : Written(worked, new Binary(Span(worked), BinaryOperator.NotEqual, value, Whole(Span(worked), 0)));
    }

    private static bool IsATest(Expr value) => value is Unary { Operator: UnaryOperator.Not } or Binary
    {
        Operator: BinaryOperator.And or BinaryOperator.Or or BinaryOperator.Equal or BinaryOperator.NotEqual or BinaryOperator.Less or BinaryOperator.LessOrEqual
            or BinaryOperator.Greater or BinaryOperator.GreaterOrEqual,
    };

    /// <summary>
    /// A function's commands, ending by giving back how the last of them ended: is_even() { [ $(( $1 % 2 )) -eq 0 ]; } gives back whether its
    /// test succeeds.
    /// </summary>
    private List<Stmt> Answering(IReadOnlyList<BashStatement> statements)
    {
        if (statements.Count == 0) return [];

        var last = statements[^1];
        var span = Span(last);
        if (last is { Background: false, Command: BashTestCommand or BashArithmeticCommand or BashSimple { Named: "[" or "test" } } || last is { Background: false, Command: BashAndOr either } && IsAskedAlone(either))
        {
            var body = Statements([.. statements.Take(statements.Count - 1)]);
            body.Add(new Return(span, new Conditional(span, Succeeds(last), Whole(span, 0), Whole(span, 1))));
            return body;
        }

        var read = Statements(statements);
        if (last.Command is BashSimple { Named: "return" or "exit" }) return read;
        if (last is { Negated: false, Background: false, Command: BashSimple called } && OwnFunctionCalled(called) && read is [.., Evaluate { Value: Call own }]) read[^1] = new Return(span, own);
        else read.Add(new Return(span, Opaque.Of(span, BashForms.Status)));
        return read;
    }

    /// <summary>Whether both sides are tests and nothing more: [ "$1" -gt 0 ] &amp;&amp; [ "$1" -lt 9 ].</summary>
    private static bool IsAskedAlone(BashAndOr either) => new[] { either.Left, either.Right }.All(side => side is { Background: false, Redirects.Count: 0 } && side.Command switch
    {
        BashTestCommand or BashArithmeticCommand or BashSimple { Named: "[" or "test" } => true,
        BashAndOr further => IsAskedAlone(further),
        _ => false,
    });

    // ---- [ ... ] ----

    /// <summary>What [ asks of its words, which are only words to it: their number decides how they are read.</summary>
    private Expr Asked(List<BashWord> words, SourceSpan span)
    {
        var whole = words.Count == 0 ? span : Between(words[0].Start, words[^1].End);
        Expr NotFollowed() => WrittenBetween(words, new Opaque(span, BashForms.Worked, [.. words.Select(Value).Where(value => value is not Literal)]));

        switch (words)
        {
            case []:
                return new Literal(span, LiteralKind.Boolean, false);

            case [var alone]:
                return HasText(alone, whole);

            case [{ Plain: "!" }, ..]:
                return WrittenBetween(words, new Unary(whole, UnaryOperator.Not, Asked(words[1..], span)));

            case [{ Plain: { } asks }, var of]:
                return asks switch
                {
                    "-z" => WrittenBetween(words, new Binary(whole, BinaryOperator.Equal, Value(of), Empty(whole)) { Strict = true }),

                    // [ -n $name ] succeeds where name is empty, as [ is then given only -n.
                    "-n" when IsOneWord(of) => HasText(of, whole),
                    _ => NotFollowed(),
                };

            case [var left, { Plain: { } asked }, var right] when asked is not ("-a" or "-o"):
                return Compared(left, asked, right, whole, inDoubleBrackets: false) is { } compared ? WrittenBetween(words, compared) : NotFollowed();
        }

        // -o binds less than -a. With brackets of its own the words are left as they are.
        if (words.Any(word => word.Plain is "\\(" or "\\)" || BashSyntaxParser.WithoutQuotes(word) is "(" or ")")) return NotFollowed();
        foreach (var (joins, how) in new[] { ("-o", BinaryOperator.Or), ("-a", BinaryOperator.And) })
        {
            for (var at = words.Count - 2; at > 0; at--)
            {
                if (words[at].Plain != joins) continue;
                return WrittenBetween(words, new Binary(whole, how, Asked([.. words.Take(at)], span), Asked([.. words.Skip(at + 1)], span)));
            }
        }

        return NotFollowed();
    }

    private Expr WrittenBetween(IReadOnlyList<BashWord> words, Expr expression) => words.Count == 0 ? expression : Written(words[0].Start, words[^1].End, expression);

    private Expr HasText(BashWord word, SourceSpan span) => Value(word) is Literal { Value: var written } known
        ? new Literal(known.Span, LiteralKind.Boolean, written is not "")
        : Written(word, new Binary(span, BinaryOperator.NotEqual, Value(word), Empty(span)) { Strict = true });

    private static Literal Empty(SourceSpan span) => new(span, LiteralKind.Text, "");

    /// <summary>One value compared with another; null where the test is not one of those followed.</summary>
    private Expr? Compared(BashWord left, string asked, BashWord right, SourceSpan span, bool inDoubleBrackets)
    {
        if (NumbersCompared(asked) is { } numeric)
        {
            var (first, second) = (Counted(left, inDoubleBrackets), Counted(right, inDoubleBrackets));
            return first is null || second is null ? null : new Binary(span, numeric, first, second) { FailsForText = !inDoubleBrackets };
        }

        if (asked is not ("=" or "==" or "!=")) return null;
        var operation = asked == "!=" ? BinaryOperator.NotEqual : BinaryOperator.Equal;

        // [ $name != yes ] with nothing in name is given only != and yes, and fails with an error; with several words it does too.
        if (!inDoubleBrackets && (!IsOneWord(left) || !IsOneWord(right)) && (operation == BinaryOperator.NotEqual || Value(right) is Literal { Value: "" } || Value(left) is Literal { Value: "" })) return null;

        if (inDoubleBrackets && !IsTakenAsItIs(right))
        {
            var asks = OfThePattern(right, Value(left));
            return operation == BinaryOperator.NotEqual ? new Unary(span, UnaryOperator.Not, asks) : asks;
        }

        return new Binary(span, operation, Value(left), Value(right)) { Strict = true };
    }

    private static BinaryOperator? NumbersCompared(string asked) => asked switch
    {
        "-eq" => BinaryOperator.Equal,
        "-ne" => BinaryOperator.NotEqual,
        "-lt" => BinaryOperator.Less,
        "-le" => BinaryOperator.LessOrEqual,
        "-gt" => BinaryOperator.Greater,
        "-ge" => BinaryOperator.GreaterOrEqual,
        _ => null,
    };

    /// <summary>A side of -gt and its kin: a number, or what may be one. In [[ ]] it is arithmetic, where a name alone is a variable.</summary>
    private Expr? Counted(BashWord word, bool inDoubleBrackets)
    {
        if (inDoubleBrackets && BashSyntaxParser.ArithmeticIn(script.Text, word.Start, word.End) is { } worked) return Number(worked);
        return Value(word) switch
        {
            Literal { Kind: LiteralKind.Integer } whole => whole,
            Literal { Value: string text } written => long.TryParse(text.Trim(), out var worth) ? Whole(written.Span, worth) : null,
            var value => value,
        };
    }

    /// <summary>Whether a word is certain to be one word: in quotes, or with nothing put in it that could be none or several.</summary>
    private bool IsOneWord(BashWord word) => Becomes(word) is (1, 1);

    // ---- [[ ... ]] ----

    private Expr Holds(BashTest test)
    {
        var span = Span(test);
        switch (test)
        {
            case BashTestWord word:
                return HasText(word.Word, span);

            case BashTestNot not:
                return Written(test, new Unary(span, UnaryOperator.Not, Holds(not.Of)));

            case BashTestBoth both:
                return Written(test, new Binary(span, both.And ? BinaryOperator.And : BinaryOperator.Or, Holds(both.Left), Holds(both.Right)));

            case BashTestOne { Operator: "-z", Of: var of }:
                return Written(test, new Binary(span, BinaryOperator.Equal, Value(of), Empty(span)) { Strict = true });

            case BashTestOne { Operator: "-n", Of: var of }:
                return HasText(of, span);

            case BashTestOne one:
                return Written(test, new Opaque(span, BashForms.Worked, Value(one.Of) is Literal ? [] : [Value(one.Of)]));

            case BashTestTwo { Operator: "=~" } matched:
                return Written(test, OfTheExpression(matched, span));

            case BashTestTwo two when Compared(two.Left, two.Operator, two.Right, span, inDoubleBrackets: true) is { } compared:
                return Written(test, compared);

            case BashTestTwo two:
                return Written(test, new Opaque(span, BashForms.Worked, [.. new[] { Value(two.Left), Value(two.Right) }.Where(value => value is not Literal)]));

            default:
                return Opaque.Of(span, BashForms.Worked);
        }
    }

    // ---- patterns ----

    /// <summary>Whether the right of = in [[ ]], or a case's pattern, is only the text it is written as: in quotes, or with no mark a pattern has.</summary>
    private bool IsTakenAsItIs(BashWord word) => word.Parts.All(part => part switch
    {
        BashPlain plain => plain.Text.AsSpan().IndexOfAny("*?[") < 0,
        BashSingleQuoted or BashDoubleQuoted or BashWorkedOut => true,
        BashParameter { Asked: BashAsked.Length } => true,
        BashParameter { Asked: BashAsked.Value, Item: null, Operator: null } parameter => _names.IsAlwaysANumber(parameter.Name),
        _ => false,
    });

    /// <summary>Whether a value is of a pattern: a case's choice, or the right of = in [[ ]].</summary>
    private Expr OfThePattern(BashWord pattern, Expr subject)
    {
        var span = Span(pattern);
        if (IsTakenAsItIs(pattern)) return Written(pattern, new Binary(span, BinaryOperator.Equal, subject, Value(pattern)) { Strict = true });
        return Written(pattern, Pattern(span, subject, ExpressionFor(pattern)));
    }

    /// <summary>[[ $n =~ ^[0-9]+$ ]].</summary>
    private Expr OfTheExpression(BashTestTwo matched, SourceSpan span)
    {
        var written = matched.Right.Parts.All(part => part is BashPlain or BashSingleQuoted) || matched.Right.Parts.All(part => part is BashPlain or BashPatternGroup)
            ? string.Concat(matched.Right.Parts.Select(part => part is BashSingleQuoted quoted ? Regex.Escape(quoted.Text) : script.Written(part))) : null;

        // number='^[0-9]+$'; [[ $n =~ $number ]]: the one text the script gives the variable.
        if (matched.Right.Parts is [BashParameter { Item: null, Operator: null, Asked: BashAsked.Value } held] && OnlyTextOf(held.Name) is { } only) written = only;
        return Pattern(span, Value(matched.Left), written);
    }

    private string? OnlyTextOf(string name) => script.Everything.OfType<BashAssignment>().Where(given => given.Name == name).Take(2).ToList() is
        [{ Items: null, Item: null, Adds: false, Value.Parts: [BashSingleQuoted { Dollar: false } text] }] && script.Everything.Count(part => BashScript.GivenBy(part).Contains(name)) == 1 ? text.Text : null;

    private static readonly string[] NumbersAboveZero = [.. Enumerable.Range(1, 21).Concat([42, 99, 100, 101, 250, 999, 1000, 12345, 6789012]).Select(number => number.ToString(System.Globalization.CultureInfo.InvariantCulture))];

    private static readonly string[] NumbersBelowZero = [.. NumbersAboveZero.Select(number => "-" + number)];

    /// <summary>
    /// A test of a pattern, kept with which numbers are of it where that can be said: past [[ $n =~ ^[1-9][0-9]*$ ]] a number is above 0, and past
    /// [[ $n =~ ^[0-9]+$ ]] it can be 0. A pattern that takes some of the numbers above 0 and not others, as ^[1-5]$ does, says neither.
    /// </summary>
    private static Opaque Pattern(SourceSpan span, Expr subject, string? expression)
    {
        if (expression is not null)
        {
            try
            {
                var pattern = new Regex(InDotNet(expression), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
                if (AllOrNone(NumbersAboveZero) is { } above && AllOrNone(NumbersBelowZero) is { } below)
                    return new Opaque(span, BashForms.OfAPattern, [subject, Answer(above), Answer(pattern.IsMatch("0")), Answer(below)]);

                bool? AllOrNone(string[] numbers) => numbers.Count(pattern.IsMatch) is var taken && taken == numbers.Length ? true : taken == 0 ? false : null;
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                // One .NET reads otherwise than Bash does is left as not known.
            }
        }

        return new Opaque(span, BashForms.OfAPattern, [subject]);

        Literal Answer(bool isOfIt) => new(span, LiteralKind.Boolean, isOfIt);
    }

    /// <summary>The classes of characters both Bash's patterns and its regular expressions name, by the ranges .NET knows.</summary>
    private static string InDotNet(string expression) => expression.Replace("[:digit:]", "0-9").Replace("[:alpha:]", "a-zA-Z").Replace("[:alnum:]", "a-zA-Z0-9").Replace("[:space:]", "\\s")
        .Replace("[:upper:]", "A-Z").Replace("[:lower:]", "a-z").Replace("[:xdigit:]", "0-9a-fA-F").Replace("[:blank:]", " \\t").Replace("[:punct:]", "!-/:-@\\[-`{-~");

    /// <summary>A pattern of a file's or a case's kind as a regular expression; null where it holds what is only known as the script runs.</summary>
    private string? ExpressionFor(BashWord pattern)
    {
        var expression = new System.Text.StringBuilder("^");
        foreach (var part in pattern.Parts)
        {
            switch (part)
            {
                case BashSingleQuoted { Dollar: false } quoted:
                    expression.Append(Regex.Escape(quoted.Text));
                    break;
                case BashDoubleQuoted { Parts: [BashPlain text] }:
                    expression.Append(Regex.Escape(text.Text));
                    break;
                case BashDoubleQuoted { Parts: [] }:
                    break;
                case BashPlain plain:
                    for (var at = 0; at < plain.Text.Length; at++)
                    {
                        var mark = plain.Text[at];
                        if (mark == '\\' && at + 1 < plain.Text.Length) expression.Append(Regex.Escape(plain.Text[++at].ToString()));
                        else if (mark == '[' && plain.Text.IndexOf(']', Math.Min(at + 2, plain.Text.Length)) is var closes and > 0)
                        {
                            // [!0-9] and [[:digit:]] are the classes they are in a regular expression, but for ! in place of ^.
                            if (plain.Text.AsSpan(at).StartsWith("[[:") || plain.Text.AsSpan(at).StartsWith("[![:") || plain.Text.AsSpan(at).StartsWith("[^[:")) closes = plain.Text.IndexOf("]]", at, StringComparison.Ordinal) + 1;
                            if (closes <= at) return null;
                            var inside = plain.Text[(at + 1)..closes];
                            expression.Append('[').Append(inside.StartsWith('!') ? "^" + inside[1..] : inside).Append(']');
                            at = closes;
                        }
                        else
                        {
                            expression.Append(mark switch { '*' => ".*", '?' => ".", _ => Regex.Escape(mark.ToString()) });
                        }
                    }

                    break;
                default:
                    return null;
            }
        }

        return expression.Append('$').ToString();
    }
}
