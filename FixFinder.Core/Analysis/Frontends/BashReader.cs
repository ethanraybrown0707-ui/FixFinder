using FixFinder.Core.Analysis.Ir;

namespace FixFinder.Core.Analysis.Frontends;

/// <summary>
/// Turns a Bash script's tree into the IR: the script's own code, each function, and each piece that runs in a shell of its own.
/// </summary>
/// <remarks>
/// <para>
/// Every rule kept here was seen in Bash 5.3.15. A value is text, and a text that is a whole number as Bash itself would write it -
/// 5, not 05 - is read as that number. A variable never given a value is empty. A function gives back a status, from 0 to 255, and
/// what it prints is another matter: <c>answer=$(add 2 3)</c> is read as what a command prints, which is not followed.
/// </para>
/// <para>
/// What runs in a shell of its own - in ( ), as part of a pipe - loses what it changes, so it is read as a function by itself, and
/// nothing it does is said of the code after it.
/// </para>
/// </remarks>
internal sealed partial class BashReader(string file, BashScript script)
{
    /// <summary>The function, or the piece in a shell of its own, being read.</summary>
    private sealed class Code(bool isTheScript, bool leavesWithExit)
    {
        /// <summary>Whether return leaves nothing here: it is the script's own code.</summary>
        public bool IsTheScript => isTheScript;

        /// <summary>Whether exit leaves only this: it is a shell of its own.</summary>
        public bool LeavesWithExit => leavesWithExit;

        /// <summary>The loops around the command being read, the innermost first.</summary>
        public Stack<Round> Around { get; } = [];

        /// <summary>Whether what read takes is typed, rather than coming from a file or a pipe.</summary>
        public bool ReadsTheKeyboard { get; set; } = true;
    }

    /// <summary>A loop, and the name it is given when a break or continue from further in leaves it.</summary>
    private sealed class Round(string label)
    {
        public string Label => label;
        public bool IsNamed { get; set; }
    }

    private readonly BashNames _names = new(script);
    private readonly int _highestGiven = HighestGiven(script.Everything);
    private readonly List<IrFunction> _functions = [];
    private readonly Dictionary<string, int> _shellsOnLine = new(StringComparer.Ordinal);
    private Code _code = new(isTheScript: true, leavesWithExit: false);
    private int _subjects;
    private HashSet<string>? _made;

    /// <summary>The variables that are the own ones of the function being read.</summary>
    private IReadOnlyList<string> _own = [];

    public IReadOnlyList<IrFunction> Read()
    {
        var body = Statements(script.Statements);
        var changing = _names.NamedByFunctions.Order(StringComparer.Ordinal).ToList();
        var whole = Between(0, script.Text.Length);

        foreach (var function in script.Everything.OfType<BashFunction>()) _functions.Add(Function(function));
        return
        [
            new IrFunction(whole, IrFunction.ModuleBody, null, [], IrType.Unknown, body) { OuterNames = changing, AddressTaken = [.. _names.AtAnyTime] },
            .. _functions.Select(function => BashForms.IsAnOwnShell(function)
                ? function with { OuterNames = changing, AddressTaken = [.. _names.AtAnyTime] }
                : function),
        ];
    }

    private IrFunction Function(BashFunction function)
    {
        var alone = function.Body.Command as BashGroup;
        var own = new Code(isTheScript: false, leavesWithExit: alone is { ShellOfItsOwn: true });
        var statements = alone?.Body ?? [function.Body];

        _own = [.. _names.OwnOf(function).Order(StringComparer.Ordinal)];
        var body = In(own, () => Answering(statements));
        _own = [];
        var given = Enumerable.Range(1, HighestGiven(statements)).Select(place => new IrParameter(Span(function), "$" + place, IrType.Unknown, new Literal(Span(function), LiteralKind.Text, "")));
        return new IrFunction(Span(function), function.Name, null, [.. given, new IrParameter(Span(function), "$@", IrType.Unknown, null, ParameterKind.Rest)], IrType.Unknown, body)
        {
            OuterNames = _names.SharedBy(function),
            AddressTaken = [.. _names.AtAnyTime],
        };
    }

    /// <summary>The highest of $1, $2 and the rest that these commands name, which is how many values a function reads by their places.</summary>
    private static int HighestGiven(IEnumerable<BashNode> statements)
    {
        var waiting = new Stack<BashNode>(statements);
        var highest = 0;
        while (waiting.TryPop(out var part))
        {
            if (part is BashFunction) continue;
            if (part is BashParameter { Name: var name } && name.Length < 3 && int.TryParse(name, out var place)) highest = Math.Max(highest, place);
            foreach (var inside in BashScript.Inside(part)) waiting.Push(inside);
        }

        return highest;
    }

    private List<Stmt> In(Code code, Func<List<Stmt>> read)
    {
        var (before, answer) = (_code, _answer);
        (_code, _answer) = (code, null);
        var body = read();
        (_code, _answer) = (before, answer);
        return body;
    }

    /// <summary>
    /// Commands run in a shell of their own, kept as a function by themselves, and what the code that runs them sees of it: that the
    /// variables they name are read, and none changed.
    /// </summary>
    private Opaque OwnShell(BashNode whole, IReadOnlyList<BashStatement> statements)
    {
        var span = Span(whole);
        var named = $"{BashForms.OwnShellName} {span.Line}";
        var others = _shellsOnLine[named] = _shellsOnLine.GetValueOrDefault(named) + 1;
        var own = new Code(isTheScript: false, leavesWithExit: true) { ReadsTheKeyboard = whole is not BashPipeline && _code.ReadsTheKeyboard };
        var body = In(own, () => Statements(statements));
        _functions.Add(new IrFunction(span, others == 1 ? named : $"{named}, {others}", null, [], IrType.Unknown, body));
        return new Opaque(span, BashForms.OwnShell, [.. _names.NamedIn(statements).Select(name => (Expr)new Name(span, name))]);
    }

    // ---- places ----

    private SourceSpan Span(BashNode part) => Between(part.Start, part.End);

    private SourceSpan Between(int start, int end) => new(file, script.LineOf(start), script.ColumnOf(start), script.LineOf(end), script.ColumnOf(end));

    /// <summary>The expression, which is shown as the script writes it.</summary>
    private Expr Written(BashNode part, Expr expression) => Written(part.Start, part.End, expression);

    private const int LongestShown = 160;

    private Expr Written(int start, int end, Expr expression) =>
        expression is not (Name or Literal) && end - start is > 0 and <= LongestShown && !script.Text.AsSpan(start, end - start).Contains('\n')
            ? IrText.Keeping(expression, script.Text[start..end]) : expression;

    // ---- commands ----

    private List<Stmt> Statements(IReadOnlyList<BashStatement> statements)
    {
        var read = new List<Stmt>();
        for (var at = 0; at < statements.Count; at++)
        {
            // average 5; if [ $? -eq 0 ]: how the function ended is kept, for the command after it to read.
            if (at + 1 < statements.Count && statements[at] is { Negated: false, Background: false, Command: BashSimple own } && OwnFunctionCalled(own) && ReadsTheAnswerFirst(statements[at + 1]))
            {
                RedirectsRead(statements[at], read);
                read.Add(new Assign(Span(statements[at]), new Name(Span(statements[at]), BashForms.Answer), OwnCall(own)));
                _answer = new Name(Span(statements[at]), BashForms.Answer);
                continue;
            }

            Statement(statements[at], read);
            _answer = null;
            _ranBefore = statements[at];
        }

        return read;
    }

    /// <summary>The command run before the one being read, which $? is the answer of.</summary>
    private BashStatement? _ranBefore;

    /// <summary>The name that holds how the command before this one ended, for the first command after it.</summary>
    private Name? _answer;

    private static bool ReadsTheAnswerFirst(BashStatement statement)
    {
        var first = statement.Command switch
        {
            BashIf { Branches: [{ Test: [var test, ..] }, ..] } => test,
            BashAndOr either => either.Left,
            BashCase => statement,
            BashSimple or BashTestCommand or BashArithmeticCommand => statement,
            _ => null,
        };
        return first?.Command switch
        {
            BashAndOr => ReadsTheAnswerFirst(first),
            BashCase choice => BashScript.Within(choice.Subject).Any(IsTheAnswer),
            BashSimple or BashTestCommand or BashArithmeticCommand => BashScript.Within(first).Any(IsTheAnswer) && !BashScript.Within(first).Any(part => part is BashCommandOutput),
            _ => false,
        };
    }

    private static bool IsTheAnswer(BashNode part) => part is BashParameter { Name: "?" };

    private void Statement(BashStatement statement, List<Stmt> into)
    {
        var span = Span(statement);
        if (statement.Background)
        {
            RedirectsRead(statement, into);
            into.Add(new Evaluate(span, OwnShell(statement, [statement with { Background = false }])));
            return;
        }

        if (statement.Command is not BashSimple) RedirectsRead(statement, into);
        var typed = _code.ReadsTheKeyboard;
        if (TakesItsInput(statement)) _code.ReadsTheKeyboard = false;
        Command(statement, span, into);
        _code.ReadsTheKeyboard = typed;
    }

    /// <summary>Whether something a command reads comes from a file, or from text given with it, rather than from the keyboard.</summary>
    private static bool TakesItsInput(BashStatement statement) => statement.Redirects.Any(redirect => redirect.Operator.StartsWith('<') && redirect.Stream is null or "0");

    private void Command(BashStatement statement, SourceSpan span, List<Stmt> into)
    {
        switch (statement.Command)
        {
            case BashSimple simple:
                Simple(statement, simple, span, into);
                break;

            case BashPipeline { Commands: [var only] }:
                Statement(only, into);
                break;

            case BashPipeline pipeline:
                into.Add(new Evaluate(span, new Opaque(span, BashForms.Command, PipeRead(pipeline))));
                if (_names.GivesTheLastOfAPipeItsVariables) Forgotten(span, BashForms.Command, _names.ChangedIn([pipeline.Commands[^1]]), into);
                break;

            case BashAndOr either:
                Either(either, span, into);
                break;

            case BashIf choice:
                If(choice, span, into);
                break;

            case BashWhile loop:
                While(loop, span, into);
                break;

            case BashFor loop:
                ForEach(loop, span, into);
                break;

            case BashCountedFor loop:
                Around(span, into, () =>
                {
                    List<Stmt> setup = [], step = [];
                    WorkOut(loop.First, setup);
                    WorkOut(loop.Step, step);
                    return new For(span, setup, loop.Test is { } test ? Succeeds(test) : null, step, Statements(loop.Body));
                });
                break;

            case BashCase choice:
                Case(choice, into);
                break;

            case BashGroup { ShellOfItsOwn: true } group:
                into.Add(new Evaluate(span, OwnShell(group, group.Body)));
                break;

            case BashGroup group:
                into.AddRange(Statements(group.Body));
                break;

            case BashArithmeticCommand worked:
                WorkOut(worked.Value, into);
                break;

            case BashTestCommand:
                into.Add(new Evaluate(span, Succeeds(statement)));
                break;

            case BashPrefixed { Of: { } timed, Word: "time" }:
                Statement(timed, into);
                break;

            case BashPrefixed { Of: { } beside } whole:
                into.Add(new Evaluate(span, OwnShell(whole, [beside])));
                break;
        }
    }

    /// <summary>What the words of a command's redirects put in: the files' names, and what is in the lines given with &lt;&lt;.</summary>
    private List<Expr> RedirectParts(BashStatement statement)
    {
        var parts = new List<Expr>();
        foreach (var redirect in statement.Redirects)
        {
            Kept(redirect.Target, parts);
            if (redirect.Lines is { } lines) Kept(lines, parts);
        }

        return parts;
    }

    private void RedirectsRead(BashStatement statement, List<Stmt> into)
    {
        var parts = RedirectParts(statement);
        if (parts.Count > 0) into.Add(new Evaluate(Span(statement), new Opaque(Span(statement), BashForms.Command, parts)));
    }

    /// <summary>What the commands of a pipe read, each in a shell of its own: those that only run a command are read here, and any other by itself.</summary>
    private List<Expr> PipeRead(BashPipeline pipeline)
    {
        var parts = new List<Expr>();
        for (var at = 0; at < pipeline.Commands.Count; at++)
        {
            var each = pipeline.Commands[at];
            if (each.Command is BashSimple { Assignments.Count: 0 } simple && !BashScript.GivenBy(simple).Any() && simple.Named is not ("eval" or "exit" or "return" or "exec" or "read"))
            {
                parts.AddRange(RedirectParts(each));
                CommandRead(simple, parts);
            }
            else
            {
                var typed = _code.ReadsTheKeyboard;
                if (at > 0) _code.ReadsTheKeyboard = false;
                parts.Add(OwnShell(at > 0 ? pipeline : each, [each]));
                _code.ReadsTheKeyboard = typed;
            }
        }

        return parts;
    }

    /// <summary>What a command that changes no variable reads: the call, where it is one of the script's own functions, or what its words put in.</summary>
    private void CommandRead(BashSimple simple, List<Expr> parts)
    {
        if (OwnFunctionCalled(simple)) parts.Add(OwnCall(simple));
        else foreach (var word in simple.Words) Kept(word, parts);
    }

    /// <summary>What a word puts in, kept where it is not only text written out.</summary>
    private void Kept(BashWord word, List<Expr> parts)
    {
        var value = Value(word);
        if (value is not Literal) parts.Add(value);
    }

    private void Forgotten(SourceSpan span, string what, IEnumerable<string> names, List<Stmt> into, params Expr[] parts)
    {
        var changed = names.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (changed.Count > 0 || parts.Length > 0) into.Add(new OpaqueStmt(span, what, changed, parts));
    }

    // ---- first && second, first || second ----

    /// <summary>Commands that succeed whatever they are given, so what follows an || after them runs only where they were not reached.</summary>
    private static readonly HashSet<string> AlwaysSucceed = new(StringComparer.Ordinal) { "echo", "printf", ":", "true", "local", "declare", "typeset", "export", "readonly", "shift", "set", "unset" };

    private void Either(BashAndOr either, SourceSpan span, List<Stmt> into)
    {
        // command || true only keeps set -e from ending the script: nothing hangs on how the command ends.
        if (!either.WhenItSucceeds && DoesNothing(either.Right))
        {
            Statement(either.Left, into);
            return;
        }

        if (either.WhenItSucceeds)
        {
            into.Add(new If(span, Succeeds(either.Left, into), Alone(either.Right), []));
            return;
        }

        // [ -f "$file" ] && first || second: the second runs where the test fails, and where the first does.
        if (either.Left is { Negated: false, Background: false, Command: BashAndOr { WhenItSucceeds: true } both } && !CanBeAsked(both.Right))
        {
            var test = Succeeds(both.Left, into);
            var first = Alone(both.Right);
            var second = Alone(either.Right);
            if (both.Right.Command is BashSimple { Named: { } named } && (AlwaysSucceed.Contains(named) || named is "return" or "exit" or "break" or "continue") ||
                both.Right.Command is BashSimple { Words.Count: 0 } given && !given.Assignments.Any(HoldsAnOutput))
            {
                into.Add(new If(span, test, first, second));
                return;
            }

            var label = $"line {span.Line}, column {span.Column + 1}, first or second";
            into.Add(new Labeled(span, label,
            [
                new If(span, test, [.. first, new If(Span(both.Right), Opaque.Of(Span(both.Right), BashForms.Worked), [new Break(span, label)], [])], []),
                .. second,
            ]));
            return;
        }

        into.Add(new If(span, Succeeds(either.Left, into), [], Alone(either.Right)));
    }

    private static bool DoesNothing(BashStatement statement) => statement is { Negated: false, Background: false, Command: BashSimple { Named: "true" or ":", Assignments.Count: 0 } };

    private static bool HoldsAnOutput(BashNode part) => BashScript.Within(part).Any(each => each is BashCommandOutput);

    private List<Stmt> Alone(BashStatement statement)
    {
        var read = new List<Stmt>();
        var before = _answer;
        _answer = null;
        Statement(statement, read);
        _answer = before;
        return read;
    }

    // ---- if, loops and case ----

    private void If(BashIf choice, SourceSpan span, List<Stmt> into)
    {
        var otherwise = into;
        for (var at = 0; at < choice.Branches.Count; at++)
        {
            var branch = choice.Branches[at];
            var test = Tested(branch.Test, otherwise);
            _answer = null;
            var next = new List<Stmt>();
            var body = Statements(branch.Body);
            otherwise.Add(new If(at == 0 ? span : Span(branch), test, body, next));
            otherwise = next;
        }

        if (choice.Otherwise is { } last) otherwise.AddRange(Statements(last));
    }

    /// <summary>What decides an if or a loop: whether the last of its commands succeeds, the ones before it having run.</summary>
    private Expr Tested(IReadOnlyList<BashStatement> test, List<Stmt> before)
    {
        if (test.Count > 1) before.AddRange(Statements([.. test.Take(test.Count - 1)]));
        return Succeeds(test[^1], before);
    }

    private void While(BashWhile loop, SourceSpan span, List<Stmt> into)
    {
        Around(span, into, () =>
        {
            Expr Turned(Expr test) => loop.Until ? new Unary(test.Span, UnaryOperator.Not, test) : test;
            if (loop.Test is [var only] && CanBeAsked(only)) return new While(span, Turned(Succeeds(only)), Statements(loop.Body), []);

            // while read -r line; [ -n "$line" ]; do: everything before the last command runs on each round, before it is asked.
            var round = new List<Stmt>();
            var goesOn = Turned(Tested(loop.Test, round));
            round.Add(new If(goesOn.Span, goesOn, [], [new Break(goesOn.Span)]));
            round.AddRange(Statements(loop.Body));
            return new While(span, new Literal(span, LiteralKind.Boolean, true), round, []);
        });
    }

    private void Around(SourceSpan span, List<Stmt> into, Func<Stmt> read)
    {
        var round = new Round($"line {span.Line}, column {span.Column + 1}");
        _code.Around.Push(round);
        var statement = read();
        _code.Around.Pop();
        into.Add(round.IsNamed ? new Labeled(span, round.Label, [statement]) : statement);
    }

    private void ForEach(BashFor loop, SourceSpan span, List<Stmt> into)
    {
        // The words are worked out once, before the first round.
        var items = loop.Words is { } words ? Items(loop, words) : new Opaque(span, BashForms.Words, [Whole(span, 0), Whole(span, -1)]);

        // select asks again and again, until something leaves it.
        if (loop.Asks)
        {
            into.Add(new Evaluate(span, new Opaque(span, BashForms.Command, [items])));
            Around(span, into, () => new While(span, new Opaque(span, BashForms.Worked,
                [new AssignValue(span, new Name(span, loop.Name), Opaque.Of(span, BashForms.ReadText)), new AssignValue(span, new Name(span, "REPLY"), Opaque.Of(span, BashForms.ReadText))]), Statements(loop.Body), []));
            return;
        }

        Around(span, into, () => new ForEach(span, new Name(span, loop.Name), items, Statements(loop.Body), []));
    }

    private void Case(BashCase choice, List<Stmt> into)
    {
        var subject = Value(choice.Subject);
        _answer = null;
        if (subject is not (Name or Literal))
        {
            var held = new Name(subject.Span, MadeNames.For("subject", _subjects++));
            into.Add(new Assign(subject.Span, held, subject));
            subject = held;
        }

        Choices(choice.Choices, 0, subject, into);
    }

    private void Choices(IReadOnlyList<BashChoice> choices, int at, Expr subject, List<Stmt> into)
    {
        if (at == choices.Count) return;

        var chosen = choices[at];
        var body = Statements(chosen.Body);
        for (var next = at; next + 1 < choices.Count && choices[next].Ending == ";&"; next++) body.AddRange(Statements(choices[next + 1].Body));

        if (chosen.Patterns.Any(pattern => pattern.Plain == "*"))
        {
            into.AddRange(body);
            return;
        }

        var span = Span(chosen);
        var test = chosen.Patterns.Select(pattern => OfThePattern(pattern, subject)).Aggregate((left, right) => new Binary(Between(chosen.Patterns[0].Start, chosen.Patterns[^1].End), BinaryOperator.Or, left, right));
        var otherwise = new List<Stmt>();
        into.Add(new If(span, test, body, otherwise) { TestsACase = true });

        // ;;& goes on to ask the choices after it, whether or not this one was taken.
        Choices(choices, at + 1, subject, chosen.Ending == ";;&" ? into : otherwise);
    }

    // ---- one command ----

    private void Simple(BashStatement statement, BashSimple simple, SourceSpan span, List<Stmt> into)
    {
        var parts = RedirectParts(statement);

        if (simple.Words.Count == 0)
        {
            foreach (var given in simple.Assignments) Give(given, into);
            if (parts.Count > 0) into.Add(new Evaluate(span, new Opaque(span, BashForms.Command, parts)));
            return;
        }

        // LC_ALL=C sort: what is given before a command is for that command alone.
        foreach (var given in simple.Assignments) if (given.Value is { } value) Kept(value, parts);

        if (OwnFunctionCalled(simple))
        {
            if (parts.Count > 0) into.Add(new Evaluate(span, new Opaque(span, BashForms.Command, parts)));
            into.Add(new Evaluate(span, OwnCall(simple)));

            // check_args may leave the script for what the code before it found, so nothing is said to happen for certain after it.
            if (_names.MayLeaveTheScript(simple.Named!)) into.Add(new OpaqueStmt(span, BashForms.Command, [], []));
            return;
        }

        var words = simple.Words;
        switch (simple.Named)
        {
            case "exit":
                Leave(span, words, exits: true, into);
                return;

            case "return":
                Leave(span, words, exits: _code.IsTheScript, into);
                return;

            case "exec" when words.Skip(1).Any(word => word.Plain is not ['-', ..]):
                foreach (var word in words.Skip(1)) Kept(word, parts);
                into.Add(new Evaluate(span, new Opaque(span, BashForms.Command, parts)));
                Leave(span, [words[0]], exits: true, into);
                return;

            case "break" or "continue":
                LeaveRound(span, words, simple.Named == "continue", into);
                return;

            case "local" or "declare" or "typeset" or "export" or "readonly":
                foreach (var given in simple.Declared) Give(given, into, BashNames.Options(simple).Contains('i'));
                Declared(simple, span, into);
                return;

            case "let":
                foreach (var word in words.Skip(1)) Let(word, into);
                return;

            case "shift" or "set" when simple.Named == "shift" || words.Skip(1).Any(word => word.Plain is null or "--" || word.Plain is not ['-' or '+', ..]) && !IsAnOption(words):
                foreach (var word in words.Skip(1)) Kept(word, parts);
                if (parts.Count > 0) into.Add(new Evaluate(span, new Opaque(span, BashForms.Command, parts)));
                foreach (var place in Enumerable.Range(1, _highestGiven)) into.Add(new Assign(span, new Name(span, "$" + place), Opaque.Of(span, BashForms.Joined)));
                into.Add(new Assign(span, new Name(span, BashForms.HowManyGiven), Opaque.Of(span, BashForms.NeverBelowZero)));
                return;

            case "read" or "mapfile" or "readarray" or "getopts" or "printf" or "unset" when BashScript.GivenBy(simple).Any():
                foreach (var word in words.Skip(1)) Kept(word, parts);
                if (parts.Count > 0) into.Add(new Evaluate(span, new Opaque(span, BashForms.Command, parts)));
                foreach (var (name, value) in GivenByCommand(simple, span)) into.Add(new Assign(span, new Name(span, name), value));
                if (words.Skip(1).Any(word => word.Plain is null && BashScript.Within(word).Any(part => part is BashParameter))) ChangesWhatIsNamed(simple, span, into);
                return;

            case "eval" or "source" or ".":
                foreach (var word in words.Skip(1)) Kept(word, parts);
                if (simple.Named == "eval") into.Add(new Evaluate(span, RunsText(simple)));
                Forgotten(span, BashForms.Command, _names.Every.Concat(Given()), into, [.. parts]);
                return;

            case "trap":
                return;
        }

        if (RunsTextGiven(simple) is { } run) into.Add(new Evaluate(span, run));
        foreach (var word in words) Kept(word, parts);

        // A command that may be a function of another script sees the variables of the function that calls it, can change any, and may leave the script.
        var isFromElsewhere = IsFromElsewhere(simple);
        if (isFromElsewhere) parts.AddRange(_own.Select(name => new Name(span, name)));
        into.Add(new Evaluate(span, new Opaque(span, isFromElsewhere ? BashForms.CommandFromElsewhere : BashForms.Command, parts)));

        if (isFromElsewhere) Forgotten(span, BashForms.Command, _names.Every, into);
    }

    /// <summary>set -e and set +x: options alone, which leave the script's values as they are.</summary>
    private static bool IsAnOption(IReadOnlyList<BashWord> words) =>
        words.Skip(1).All(word => word.Plain is ['-' or '+', not '-', ..] || word.Plain is "pipefail" or "errexit" or "nounset" or "xtrace" or "posix" or "noglob" or "noclobber" or "allexport" or "verbose" or "monitor" or "errtrace" or "functrace" or "braceexpand" or "histexpand" or "history" or "vi" or "emacs");

    private static IEnumerable<string> Given() => ["$1", "$2", "$3", "$4", "$5", "$6", "$7", "$8", "$9", BashForms.HowManyGiven];

    /// <summary>A command whose variable is named as the script runs - read "$name" - may give any of them a value.</summary>
    private void ChangesWhatIsNamed(BashSimple simple, SourceSpan span, List<Stmt> into)
    {
        if (simple.Named is "read" or "mapfile" or "readarray" or "getopts" or "unset" && _names.ChangedIn([new BashStatement(simple.Start, simple.End, simple, [])]).Count() == _names.Every.Count)
            Forgotten(span, BashForms.Command, _names.Every, into);
    }

    private void Leave(SourceSpan span, IReadOnlyList<BashWord> words, bool exits, List<Stmt> into)
    {
        var answer = words.Count > 1 ? Value(words[1]) : _answer ?? (Expr)Opaque.Of(span, BashForms.Status);
        if (answer is Literal { Value: long whole }) answer = Whole(answer.Span, whole & 255);
        else if (answer is not (Opaque or Name { Identifier: BashForms.Answer })) answer = Opaque.Of(answer.Span, BashForms.Status, answer);

        // exit ends the script, but only its own shell where it is in one.
        if (exits && !_code.LeavesWithExit) into.Add(new Throw(span, new NewObject(span, IrType.Named("exit"), [new Argument(null, answer)])));
        else into.Add(new Return(span, answer));
    }

    /// <summary><c>break 2</c> leaves two loops at once. In a shell of its own no loop outside it is there to leave.</summary>
    private void LeaveRound(SourceSpan span, IReadOnlyList<BashWord> words, bool goesOn, List<Stmt> into)
    {
        var levels = words.Count > 1 && WholeNumberIn(words[1]) is { } many ? (int)Math.Clamp(many, 1, 1000) : 1;
        if (_code.Around.Count == 0) return;

        var round = _code.Around.ElementAt(Math.Min(levels, _code.Around.Count) - 1);
        var label = levels > 1 ? round.Label : null;
        round.IsNamed |= label is not null;
        into.Add(goesOn ? new Continue(span, label) : new Break(span, label));
    }

    /// <summary>local count, which makes an empty variable, and declare -a names, an array with nothing in it.</summary>
    private void Declared(BashSimple simple, SourceSpan span, List<Stmt> into)
    {
        var options = BashNames.Options(simple);
        foreach (var word in simple.Words.Skip(1))
        {
            if (word.Plain is not { } name || name is ['-' or '+', ..] || name.Length == 0 || !(char.IsAsciiLetter(name[0]) || name[0] == '_')) continue;

            // Outside a function declare count leaves what count holds, and so does export count everywhere.
            var isNew = simple.Named is "local" or "declare" or "typeset" && !options.Contains('g') && !_code.IsTheScript || IsFirstOf(simple, name);
            if (options.Contains('n')) into.Add(new Assign(span, new Name(Span(word), name), Opaque.Of(span, BashForms.Joined)));
            else if (options.IndexOfAny(['a', 'A']) >= 0 && isNew) into.Add(new Assign(span, new Name(Span(word), name), new CollectionLiteral(span, CollectionKind.List, [])));
            else if (simple.Named is "local" or "declare" or "typeset" && isNew) into.Add(new Assign(span, new Name(Span(word), name), new Literal(span, LiteralKind.Text, "")));
        }
    }

    /// <summary>Whether nothing before this command gives a variable a value: declare -a names, written once at a script's start.</summary>
    private bool IsFirstOf(BashSimple command, string name) =>
        _code.IsTheScript && _code.Around.Count == 0 && command.Named is "declare" or "typeset" && !_names.ChangedByFunctions.Contains(name) &&
        !script.Everything.Any(part => part.Start < command.Start && BashScript.GivenBy(part).Contains(name)) && char.IsAsciiLetterLower(name[0]);

    // ---- giving variables values ----

    private void Give(BashAssignment given, List<Stmt> into, bool isWhole = false)
    {
        var span = Span(given);
        var target = new Name(Between(given.Start, given.Start + given.Name.Length), given.Name);
        into.Add(new Assign(span, target, GivenValue(given, span, target, isWhole)));
    }

    private Expr GivenValue(BashAssignment given, SourceSpan span, Name target, bool isWhole = false)
    {
        if (given.Items is { } items)
        {
            Expr listed = given.Items.Any(item => item.Key is not null) ? new Opaque(span, BashForms.Words, [Whole(span, 0), Whole(span, items.Count), .. items.Select(item => Value(item.Value))])
                : Items(given, [.. items.Select(item => item.Value)]);
            return Written(given, given.Adds ? new Opaque(span, BashForms.WithMore, [target, listed]) : listed);
        }

        var value = given.Value is { } word ? Value(word) : new Literal(span, LiteralKind.Text, "");
        if (given.Item is { } place) return Written(given, new Opaque(span, BashForms.WithAnItem, [target, Key(place), value]));
        if (_names.Arrays.Contains(given.Name)) return Written(given, new Opaque(span, BashForms.WithAnItem, [target, Whole(span, 0), value]));

        // declare -i count: what it is given is worked out as arithmetic.
        if (isWhole || IsDeclaredWhole(given.Name)) return value is Literal { Kind: LiteralKind.Integer } && !given.Adds ? value : Written(given, new Opaque(span, BashForms.WholeNumber, [value]));
        return given.Adds ? Written(given, new Opaque(span, value is Literal { Value: string text } && IsNeverInANumber(text) ? BashForms.NoNumber : BashForms.Joined, [target, value])) : value;
    }

    private HashSet<string>? _declaredWhole;

    private bool IsDeclaredWhole(string name) => (_declaredWhole ??= script.Everything.OfType<BashSimple>()
        .Where(command => command.Named is "local" or "declare" or "typeset" && BashNames.Options(command).Contains('i'))
        .SelectMany(command => command.Declared.Select(each => each.Name).Concat(command.Words.Skip(1).Select(word => word.Plain).OfType<string>())).ToHashSet(StringComparer.Ordinal)).Contains(name);

    /// <summary>What read, mapfile, getopts, printf -v and unset give each of their variables.</summary>
    private IEnumerable<(string Name, Expr Value)> GivenByCommand(BashSimple simple, SourceSpan span)
    {
        var names = BashScript.GivenBy(simple).Distinct(StringComparer.Ordinal).ToList();
        foreach (var name in names)
        {
            Expr value = simple.Named switch
            {
                "read" when !_names.Arrays.Contains(name) => Opaque.Of(span, _code.ReadsTheKeyboard && names.Count == 1 && !BashNames.Options(simple).Contains('u') ? BashForms.TypedText : BashForms.ReadText),
                "read" or "mapfile" or "readarray" => new Opaque(span, BashForms.Words, [Whole(span, 0), Whole(span, -1)]),
                "getopts" when name == "OPTIND" => Opaque.Of(span, BashForms.NeverBelowZero),
                "unset" when _names.Arrays.Contains(name) && simple.Words.Skip(1).Any(word => BashSyntaxParser.WithoutQuotes(word).Contains('[')) => Opaque.Of(span, BashForms.WithoutAnItem, new Name(span, name)),
                "unset" when _names.Arrays.Contains(name) => new CollectionLiteral(span, CollectionKind.List, []),
                "unset" => new Literal(span, LiteralKind.Text, ""),
                _ => Opaque.Of(span, BashForms.Joined),
            };
            yield return (name, value);
        }

        // unset 'names[2]' names its array in quotes.
        if (simple.Named == "unset")
            foreach (var quoted in simple.Words.Skip(1).Where(word => word.Plain is null).Select(BashSyntaxParser.WithoutQuotes).Where(word => word.IndexOf('[') > 0).Select(word => word[..word.IndexOf('[')]))
                if (_names.Arrays.Contains(quoted)) yield return (quoted, Opaque.Of(span, BashForms.WithoutAnItem, new Name(span, quoted)));
    }

    /// <summary>let "count = count + 1", and let count++.</summary>
    private void Let(BashWord word, List<Stmt> into)
    {
        var (from, to) = word.Parts switch
        {
            [BashPlain] => (word.Start, word.End),
            [BashDoubleQuoted or BashSingleQuoted { Dollar: false }] => (word.Start + 1, word.End - 1),
            _ => (0, 0),
        };
        if (to > from && BashSyntaxParser.ArithmeticIn(script.Text, from, to) is { } worked)
        {
            WorkOut(worked, into);
            return;
        }

        var command = new BashSimple(word.Start, word.End, [], [new BashWord(word.Start, word.Start, [new BashPlain(word.Start, word.Start, "let")]), word]);
        foreach (var name in BashScript.GivenBy(command)) into.Add(new Assign(Span(word), new Name(Span(word), name), Opaque.Of(Span(word), BashForms.WholeNumber)));
    }

    /// <summary>Arithmetic run for what it changes: (( count++ )), and the parts of for (( ; ; )).</summary>
    private void WorkOut(BashArithmetic? worked, List<Stmt> into)
    {
        switch (worked)
        {
            case null or BashArithmeticUnread { Parts.Count: 0 }:
                break;

            case BashArithmeticBinary { Operator: "," } both:
                WorkOut(both.Left, into);
                WorkOut(both.Right, into);
                break;

            case BashStep { Target: BashArithmeticName { Item: null } name } step:
                into.Add(new Assign(Span(step), Number(name), Whole(Span(step), 1), step.Up ? BinaryOperator.Add : BinaryOperator.Subtract));
                break;

            case BashArithmeticAssign { Target: BashArithmeticName { Item: null } name } given:
                into.Add(new Assign(Span(given), Number(name), Number(given.Value), given.Operator == "=" ? null : OperatorOf(given.Operator[..^1])));
                break;

            default:
                into.Add(new Evaluate(Span(worked), Number(worked)));
                break;
        }
    }
}
